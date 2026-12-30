"""Pixel-art vectorizer after Kopf & Lischinski, "Depixelizing Pixel Art" (SIGGRAPH 2011).

Steps (paper section numbers in brackets):
  1. similarity graph over the 8-neighbourhood; pixels are similar when they have the same palette index (3.1)
  2. crossing diagonals in 2x2 blocks are resolved with the curves / sparse-pixels / islands heuristics (3.2)
  3. pixel cells are reshaped (generalized Voronoi on a quarter-pixel lattice) so that diagonally connected
     pixels share an edge (3.3)
  4. edges between cells of different colour are collected into chains between junctions and smoothed as
     quadratic B-splines (4.1); long straight runs and real corners are kept (pixel-art friendly variant of
     the paper's corner handling, without the energy optimisation of 4.3)

All geometry lives on an integer lattice of 1/4 pixel (coordinates x4) so shared edges match exactly; the
smoothed chains are computed once and reused by both neighbouring regions, so there are no gaps or overlaps.
The result is a list of regions (colour key + closed loops of line/quad segments) in pixel units, where the
image box is exactly (0,0)-(W,H).
"""
from __future__ import annotations

from collections import defaultdict
from dataclasses import dataclass, field

Q = 4  # lattice units per pixel

# 8 neighbours (dx, dy)
N8 = [(-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)]


@dataclass
class Options:
    # segments of the simplified boundary longer than this (pixels) keep straight middles; the curve may only
    # bend within `bend` pixels of their ends
    long_run: float = 2.0
    bend: float = 0.75
    # a turn of >= 90 degrees between two segments both at least this long (pixels) stays a sharp corner
    corner_run: float = 2.0
    # fully-smooth mode (paper look): no corner preservation, no straight-run clamping
    smooth_all: bool = False
    # crossings inside checkerboard dithering (>= dither_neighbours of the 8 surrounding 2x2 blocks are
    # crossings too) are left unconnected, so dither stays a pattern of squares instead of zig-zag blobs
    dither_squares: bool = True
    # a diagonal whose pixels are already joined through a shared 4-neighbour (L-shaped corner) is dropped, so
    # the fourth pixel keeps its square corner: rectangles, bevels and frames stay crisp. Staircases are still
    # smoothed by the spline stage. False = the paper's behaviour (every such corner is chamfered)
    prune_redundant: bool = True
    # Taubin smoothing of the spline control points (0 = off) and how far a point may move (pixels)
    relax_iterations: int = 6
    relax_max_shift: float = 0.3
    dither_neighbours: int = 4


@dataclass
class Region:
    key: int                       # colour key (palette index; for fonts 1 = ink)
    pixels: list                   # [(x, y)]
    loops: list = field(default_factory=list)  # each loop: list of segments ('L', p1) | ('Q', c, p1), start = loops' first point


class Depixelizer:
    def __init__(self, keys, width, height, opts: Options | None = None):
        """keys: flat row-major list of colour keys (ints)."""
        self.w, self.h = width, height
        self.k = list(keys)
        self.o = opts or Options()
        self._similarity()
        self._resolve_crossings()
        self._cells()
        self._regions()
        self._chains()

    # ---------------------------------------------------------------- 1. similarity graph
    def key(self, x, y):
        return self.k[y * self.w + x]

    def _similarity(self):
        w, h = self.w, self.h
        self.adj = [set() for _ in range(w * h)]
        for y in range(h):
            for x in range(w):
                i = y * w + x
                for dx, dy in N8:
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < w and 0 <= ny < h and self.k[ny * w + nx] == self.k[i]:
                        self.adj[i].add(ny * w + nx)

    def _cut(self, i, j):
        self.adj[i].discard(j)
        self.adj[j].discard(i)

    # ---------------------------------------------------------------- 2. crossings
    def _resolve_crossings(self):
        w, h = self.w, self.h
        # diag[(cx, cy)] for interior lattice corners: 0 none, 1 = TL-BR connected, 2 = TR-BL connected
        self.diag = {}
        conflicts = []
        for cy in range(1, h):
            for cx in range(1, w):
                a, b = (cy - 1) * w + cx - 1, (cy - 1) * w + cx
                c, d = cy * w + cx - 1, cy * w + cx
                d1, d2 = d in self.adj[a], c in self.adj[b]
                if d1 and d2:
                    if b in self.adj[a]:  # fully connected block: diagonals carry no information
                        self._cut(a, d)
                        self._cut(b, c)
                        self.diag[(cx, cy)] = 0
                    else:
                        conflicts.append((cx, cy, a, b, c, d))
                else:
                    if self.o.prune_redundant and d1 and (b in self.adj[a] and b in self.adj[d] or c in self.adj[a] and c in self.adj[d]):
                        self._cut(a, d)
                        d1 = False
                    if self.o.prune_redundant and d2 and (a in self.adj[b] and a in self.adj[c] or d in self.adj[b] and d in self.adj[c]):
                        self._cut(b, c)
                        d2 = False
                    self.diag[(cx, cy)] = 1 if d1 else 2 if d2 else 0
        cset = {(c[0], c[1]) for c in conflicts}

        def dithered(cx, cy):
            n = sum((cx + dx, cy + dy) in cset for dx, dy in N8)
            return self.o.dither_squares and n >= self.o.dither_neighbours

        # weigh on the same graph, then apply; checkerboard dithering keeps square pixels (tie)
        decisions = [(c, (0, 0) if dithered(c[0], c[1]) else self._weights(*c)) for c in conflicts]
        for (cx, cy, a, b, c, d), (w1, w2) in decisions:
            if w1 > w2:
                self._cut(b, c)
                self.diag[(cx, cy)] = 1
            elif w2 > w1:
                self._cut(a, d)
                self.diag[(cx, cy)] = 2
            else:
                self._cut(a, d)
                self._cut(b, c)
                self.diag[(cx, cy)] = 0

    def _curve_len(self, i, j):
        """Length of the curve of valence-2 nodes through edge i-j."""
        n = 1
        seen = {i, j}
        for start, prev in ((i, j), (j, i)):
            cur = start
            while len(self.adj[cur]) == 2:
                nxt = next(iter(self.adj[cur] - {prev}), None)
                if nxt is None or nxt in seen:
                    break
                seen.add(nxt)
                n += 1
                prev, cur = cur, nxt
        return n

    def _component_in_window(self, i, x0, y0, x1, y1):
        w = self.w
        stack, seen = [i], {i}
        while stack:
            p = stack.pop()
            for q in self.adj[p]:
                qx, qy = q % w, q // w
                if q not in seen and x0 <= qx < x1 and y0 <= qy < y1:
                    seen.add(q)
                    stack.append(q)
        return len(seen)

    def _weights(self, cx, cy, a, b, c, d):
        w1 = w2 = 0
        l1, l2 = self._curve_len(a, d), self._curve_len(b, c)
        if l1 > l2:
            w1 += l1 - l2
        else:
            w2 += l2 - l1
        x0, y0, x1, y1 = cx - 4, cy - 4, cx + 4, cy + 4
        s1 = self._component_in_window(a, x0, y0, x1, y1)
        s2 = self._component_in_window(b, x0, y0, x1, y1)
        if s1 < s2:
            w1 += s2 - s1
        else:
            w2 += s1 - s2
        if len(self.adj[a]) == 1 or len(self.adj[d]) == 1:
            w1 += 5
        if len(self.adj[b]) == 1 or len(self.adj[c]) == 1:
            w2 += 5
        return w1, w2

    # ---------------------------------------------------------------- 3. reshaped cells
    def _corner(self, x, y, cx, cy):
        """Vertices replacing corner (cx, cy) of pixel (x, y), in lattice units (unordered)."""
        s = self.diag.get((cx, cy), 0)
        X, Y = cx * Q, cy * Q
        if s == 0:
            return [(X, Y)]
        tl_br = (x == cx - 1 and y == cy - 1) or (x == cx and y == cy)
        if s == 1:
            if tl_br:
                return [(X - 1, Y + 1), (X + 1, Y - 1)]
        else:
            if not tl_br:
                return [(X - 1, Y - 1), (X + 1, Y + 1)]
        # this pixel is cut: quarter point inside it
        return [(X + (1 if x == cx else -1), Y + (1 if y == cy else -1))]

    def _cells(self):
        w, h = self.w, self.h
        self.cells = []
        for y in range(h):
            for x in range(w):
                X, Y = x * Q, y * Q
                ring = [
                    ("c", x, y), (X + 2, Y),
                    ("c", x + 1, y), (X + 4, Y + 2),
                    ("c", x + 1, y + 1), (X + 2, Y + 4),
                    ("c", x, y + 1), (X, Y + 2),
                ]
                poly = []
                for k, v in enumerate(ring):
                    if v[0] != "c":
                        poly.append(v)
                        continue
                    pts = self._corner(x, y, v[1], v[2])
                    if len(pts) == 2:
                        prev = ring[k - 1]
                        pts.sort(key=lambda p: (p[0] - prev[0]) ** 2 + (p[1] - prev[1]) ** 2)
                    poly.extend(pts)
                self.cells.append(poly)
        # undirected edge -> owning cells
        self.edge_cells = defaultdict(list)
        for i, poly in enumerate(self.cells):
            for a, b in zip(poly, poly[1:] + poly[:1]):
                self.edge_cells[(a, b) if a < b else (b, a)].append(i)

    # ---------------------------------------------------------------- regions
    def _regions(self):
        n = self.w * self.h
        self.region_of = [-1] * n
        self.regions = []
        for i in range(n):
            if self.region_of[i] >= 0:
                continue
            r = len(self.regions)
            stack, px = [i], []
            self.region_of[i] = r
            while stack:
                p = stack.pop()
                px.append((p % self.w, p // self.w))
                for q in self.adj[p]:
                    if self.region_of[q] < 0:
                        self.region_of[q] = r
                        stack.append(q)
            self.regions.append(Region(self.k[i], px))

    def _is_boundary(self, e):
        cs = self.edge_cells[e]
        return len(cs) == 1 or self.k[cs[0]] != self.k[cs[1]]

    # ---------------------------------------------------------------- 4. chains + smoothing
    def _on_border(self, v):
        return v[0] == 0 or v[1] == 0 or v[0] == self.w * Q or v[1] == self.h * Q

    def _chains(self):
        bedges = [e for e in self.edge_cells if self._is_boundary(e)]
        nbr = defaultdict(list)
        for a, b in bedges:
            nbr[a].append(b)
            nbr[b].append(a)
        fixed = {v for v, ns in nbr.items() if len(ns) != 2 or self._on_border(v)}
        self.edge_chain = {}  # directed edge (a, b) -> (chain id, forward?)
        self.chains = []      # list of vertex lists
        used = set()

        def walk(start, nxt):
            pts = [start, nxt]
            prev, cur = start, nxt
            while cur not in fixed and cur != start:
                a, b = nbr[cur]
                prev, cur = cur, (b if a == prev else a)
                pts.append(cur)
            return pts

        def register(pts):
            cid = len(self.chains)
            self.chains.append(pts)
            for a, b in zip(pts, pts[1:]):
                used.add((a, b) if a < b else (b, a))
                self.edge_chain[(a, b)] = (cid, True)
                self.edge_chain[(b, a)] = (cid, False)

        for v in sorted(fixed):
            for n in nbr[v]:
                e = (v, n) if v < n else (n, v)
                if e not in used:
                    register(walk(v, n))
        for e in bedges:  # closed loops without junctions
            if e not in used:
                register(walk(e[0], e[1]))
        self.curves = [self._smooth(p) for p in self.chains]

    def _smooth(self, pts):
        """Chain (lattice points) -> list of segments in pixel units: [start, ('L', p) | ('Q', c, p) ...]."""
        closed = pts[0] == pts[-1] and len(pts) > 2
        on_border = all(self._on_border(p) for p in pts) and all(
            len(self.edge_cells[(a, b) if a < b else (b, a)]) == 1 for a, b in zip(pts, pts[1:]))
        P = [(x / Q, y / Q) for x, y in pts]
        if on_border:
            return [P[0]] + [("L", p) for p in P[1:]]
        # drop collinear points
        core = P[:-1] if closed else P
        simp = []
        m = len(core)
        for i, p in enumerate(core):
            if not closed and (i == 0 or i == m - 1):
                simp.append(p)
                continue
            a, b = core[i - 1], core[(i + 1) % m]
            if (p[0] - a[0]) * (b[1] - p[1]) - (p[1] - a[1]) * (b[0] - p[0]) != 0:
                simp.append(p)
        if closed and len(simp) < 3:
            simp = core
        o = self.o
        n = len(simp)
        sharp = [False] * n

        def seglen(p, q):
            return ((p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2) ** 0.5

        if not o.smooth_all:
            for i in range(n):
                if not closed and (i == 0 or i == n - 1):
                    continue
                a, p, b = simp[i - 1], simp[i], simp[(i + 1) % n]
                u = (p[0] - a[0], p[1] - a[1])
                v = (b[0] - p[0], b[1] - p[1])
                if u[0] * v[0] + u[1] * v[1] <= 0 and seglen(a, p) >= o.corner_run and seglen(p, b) >= o.corner_run:
                    sharp[i] = True
        # densify: long runs get extra control points near their ends so they stay straight
        ctl, sh, anchors = [], [], []
        cnt = n if closed else n - 1
        for i in range(cnt):
            p, q = simp[i], simp[(i + 1) % n]
            ctl.append(p)
            sh.append(sharp[i])
            anchors.append(False)
            L = seglen(p, q)
            if not o.smooth_all and L > o.long_run:
                t = o.bend / L
                ctl.append((p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t))
                ctl.append((q[0] + (p[0] - q[0]) * t, q[1] + (p[1] - q[1]) * t))
                sh += [False, False]
                anchors += [True, True]
        if not closed:
            ctl.append(simp[-1])
            sh.append(False)
            anchors.append(True)
            sh[0] = sh[-1] = True
        if o.relax_iterations and len(ctl) > 2:
            ctl = _relax(ctl, sh, anchors, closed, o)
        return _bspline(ctl, sh, closed)

    # ---------------------------------------------------------------- loops
    def loops_for(self, member):
        """Closed boundary loops of the set of cells for which member(cell index) is true, as segment lists."""
        out_edges = defaultdict(list)  # vertex -> [(next vertex, cell)]
        for i, poly in enumerate(self.cells):
            if not member(i):
                continue
            for a, b in zip(poly, poly[1:] + poly[:1]):
                cs = self.edge_cells[(a, b) if a < b else (b, a)]
                other = [c for c in cs if c != i]
                if other and member(other[0]):
                    continue
                out_edges[a].append((b, i))
        loops = []
        while out_edges:
            start = next(iter(out_edges))
            seq = []
            v, cell = start, None
            while True:
                outs = out_edges[v]
                # where the set touches itself at a single point, stay on the incoming cell's side
                k = next((j for j, (_, c) in enumerate(outs) if c == cell), 0)
                nb, cell = outs.pop(k)
                if not outs:
                    del out_edges[v]
                seq.append((v, nb))
                v = nb
                if v == start:
                    break
            loops.append(self._loop_segments(seq))
        return loops

    def _loop_segments(self, edges):
        # rotate so the loop starts at a chain boundary
        k = 0
        for k in range(len(edges)):
            cid, fwd = self.edge_chain[edges[k]]
            pts = self.chains[cid]
            if edges[k][0] == (pts[0] if fwd else pts[-1]):
                break
        edges = edges[k:] + edges[:k]
        segs = []
        start = None
        i = 0
        while i < len(edges):
            cid, fwd = self.edge_chain[edges[i]]
            n = len(self.chains[cid]) - 1
            curve = self.curves[cid] if fwd else _reverse(self.curves[cid])
            if start is None:
                start = curve[0]
            segs.extend(curve[1:])
            i += n
        return [start] + segs

    def region_loops(self, r):
        return self.loops_for(lambda i: self.region_of[i] == r)


def _relax(ctl, sharp, anchors, closed, o):
    """Taubin (lambda/mu) smoothing of the free control points, a cheap stand-in for the paper's smoothness energy:
    irregular staircases (2:1, 3:2 ...) straighten instead of wobbling, without shrinking small shapes. Each point
    stays within relax_max_shift pixels of its pixel-grid position (the paper's positional energy)."""
    n = len(ctl)
    free = [not (sharp[i] or anchors[i]) and (closed or 0 < i < n - 1) for i in range(n)]
    pts = [list(p) for p in ctl]
    lim = o.relax_max_shift
    for it in range(o.relax_iterations * 2):
        f = 0.5 if it % 2 == 0 else -0.53
        new = [p[:] for p in pts]
        for i in range(n):
            if not free[i]:
                continue
            a, b = pts[i - 1], pts[(i + 1) % n]
            for k in (0, 1):
                v = pts[i][k] + f * ((a[k] + b[k]) / 2 - pts[i][k])
                new[i][k] = min(max(v, ctl[i][k] - lim), ctl[i][k] + lim)
        pts = new
    return [(round(p[0] * 64) / 64, round(p[1] * 64) / 64) for p in pts]


def _bspline(ctl, sharp, closed):
    """Quadratic B-spline through control points; sharp control points are interpolated."""
    n = len(ctl)

    def mid(a, b):
        return ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)

    if not closed:
        segs = [ctl[0]]
        if n == 2:
            return segs + [("L", ctl[1])]
        cur = ctl[0]
        for i in range(1, n - 1):
            if sharp[i]:
                if cur != ctl[i]:
                    segs.append(("L", ctl[i]))
                cur = ctl[i]
                continue
            end = ctl[i + 1] if sharp[i + 1] else mid(ctl[i], ctl[i + 1])
            segs.append(("Q", ctl[i], end))
            cur = end
        if cur != ctl[-1]:
            segs.append(("L", ctl[-1]))
        return segs
    # closed: start at a sharp point if any, else at a midpoint
    if any(sharp):
        s = sharp.index(True)
        rot = ctl[s:] + ctl[:s] + [ctl[s]]
        rsh = sharp[s:] + sharp[:s] + [True]
        return _bspline(rot, rsh, False)
    start = mid(ctl[-1], ctl[0])
    segs = [start]
    for i in range(n):
        segs.append(("Q", ctl[i], mid(ctl[i], ctl[(i + 1) % n])))
    return segs


def _reverse(curve):
    pts = [curve[0]]
    out = []
    for s in curve[1:]:
        pts.append(s[-1])
    # walk backwards
    res = [pts[-1]]
    for j in range(len(curve) - 1, 0, -1):
        s = curve[j]
        if s[0] == "L":
            res.append(("L", pts[j - 1]))
        else:
            res.append(("Q", s[1], pts[j - 1]))
    return res


def path_d(loops, fmt="{:.4g}"):
    f = lambda p: fmt.format(p[0]) + " " + fmt.format(p[1])
    parts = []
    for lp in loops:
        parts.append("M" + f(lp[0]))
        for s in lp[1:]:
            parts.append(("L" + f(s[1])) if s[0] == "L" else ("Q" + f(s[1]) + " " + f(s[2])))
        parts.append("Z")
    return "".join(parts)
