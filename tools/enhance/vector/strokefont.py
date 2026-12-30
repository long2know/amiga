"""Smooth outlines for 1-pixel-stroke bitmap fonts (used by vectorize.py for the Amiga fonts).

Region tracing (depixelize.py) suits filled art, but on 1-px strokes it gives uneven stroke widths and notches.
This module treats the glyph as a skeleton through the pixel centres instead:
  * Edges join orthogonal neighbours. Diagonal neighbours are joined only when they share no orthogonal ink
    neighbour; this keeps L corners square. Pixels in a 4x4 checkerboard (dither) stay separate squares.
  * The graph is split into chains at endpoints and junctions. Each chain becomes a quadratic B-spline through
    the pixel centres. Vertices with a turn of 90 degrees or more stay sharp, so stems, bars and corners keep their
    shape, while 45-degree steps (diagonals, rounds) become curves.
  * Each chain is stroked 1 px wide with mitre joins. Ends get the original pixel square (orthogonal ends) or a
    round cap (diagonal ends), and the strokes are unioned.
The result keeps the original stroke positions and widths, so glyphs stay inside their bitmap cells.
"""
from __future__ import annotations

from shapely import unary_union
from shapely.geometry import LinearRing, LineString, Point, box
from shapely.geometry.polygon import orient

ORTH = ((1, 0), (-1, 0), (0, 1), (0, -1))
DIAG = ((1, 1), (-1, 1), (1, -1), (-1, -1))
SAMPLES = 6  # line segments per quadratic arc


def _graph(ink):
    adj = {p: set() for p in ink}
    for (x, y) in ink:
        for dx, dy in ORTH:
            q = (x + dx, y + dy)
            if q in ink:
                adj[(x, y)].add(q)
        for dx, dy in DIAG:
            q = (x + dx, y + dy)
            if q not in ink or (x + dx, y) in ink or (x, y + dy) in ink:
                continue
            if _in_checker(ink, (x, y), q):
                continue
            adj[(x, y)].add(q)
    return adj


def _in_checker(ink, p, q):
    """True when both pixels lie in a 4x4 checkerboard (a dither, not a stroke; e.g. the Amiga missing glyph)."""
    par = (p[0] + p[1]) & 1
    for ox in range(max(p[0], q[0]) - 3, min(p[0], q[0]) + 1):
        for oy in range(max(p[1], q[1]) - 3, min(p[1], q[1]) + 1):
            if all(((x, y) in ink) == (((x + y) & 1) == par) for x in range(ox, ox + 4) for y in range(oy, oy + 4)):
                return True
    return False


def _chains(adj):
    seen = set()
    chains = []

    def walk(a, b):
        path = [a, b]
        seen.add(frozenset((a, b)))
        while len(adj[path[-1]]) == 2 and path[-1] != path[0]:
            nxt = [q for q in adj[path[-1]] if frozenset((path[-1], q)) not in seen]
            if not nxt:
                break
            seen.add(frozenset((path[-1], nxt[0])))
            path.append(nxt[0])
        return path

    for p in sorted(adj):
        if len(adj[p]) != 2:
            for q in sorted(adj[p]):
                if frozenset((p, q)) not in seen:
                    chains.append(walk(p, q))
    for p in sorted(adj):  # pure cycles
        for q in sorted(adj[p]):
            if frozenset((p, q)) not in seen:
                chains.append(walk(p, q))
    return chains


def _sharp(a, v, b):
    return (v[0] - a[0]) * (b[0] - v[0]) + (v[1] - a[1]) * (b[1] - v[1]) <= 0


def _curve(pts, closed):
    """Quadratic B-spline through pixel centres; sharp vertices are interpolated."""
    if closed:
        pts = pts[:-1]
        n = len(pts)
        sharp = [_sharp(pts[i - 1], pts[i], pts[(i + 1) % n]) for i in range(n)]
        if any(sharp):
            s = sharp.index(True)
            pts = pts[s:] + pts[:s + 1]
            return _curve_open(pts, [True] + [_sharp(pts[i - 1], pts[i], pts[i + 1]) for i in range(1, len(pts) - 1)] + [True])
        out = []
        for i in range(n):
            out += _arc(_mid(pts[i - 1], pts[i]), pts[i], _mid(pts[i], pts[(i + 1) % n]))
        return out + [out[0]]
    sharp = [True] + [_sharp(pts[i - 1], pts[i], pts[i + 1]) for i in range(1, len(pts) - 1)] + [True]
    return _curve_open(pts, sharp)


def _curve_open(pts, sharp):
    out = [pts[0]]
    for i in range(1, len(pts) - 1):
        if sharp[i]:
            out.append(pts[i])
        else:
            out += _arc(_mid(pts[i - 1], pts[i]), pts[i], _mid(pts[i], pts[i + 1]))
    out.append(pts[-1])
    dedup = [out[0]]
    for p in out[1:]:
        if abs(p[0] - dedup[-1][0]) > 1e-9 or abs(p[1] - dedup[-1][1]) > 1e-9:
            dedup.append(p)
    return dedup


def _mid(a, b):
    return ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)


def _arc(p0, c, p1):
    out = []
    for k in range(SAMPLES + 1):
        t = k / SAMPLES
        u = 1 - t
        out.append((u * u * p0[0] + 2 * u * t * c[0] + t * t * p1[0], u * u * p0[1] + 2 * u * t * c[1] + t * t * p1[1]))
    return out


def glyph_geometry(ink: set[tuple[int, int]], width: float = 1.0):
    """Union of the stroked skeleton of the ink pixels, in pixel units (y down, pixel (x, y) covers [x, x+1])."""
    if not ink:
        return None
    adj = _graph(ink)
    hw = width / 2
    parts = []
    for p, ns in adj.items():
        if not ns:
            parts.append(box(p[0], p[1], p[0] + 1, p[1] + 1))
        elif len(ns) != 2:
            orth = any(abs(q[0] - p[0]) + abs(q[1] - p[1]) == 1 for q in ns)
            c = (p[0] + 0.5, p[1] + 0.5)
            parts.append(box(p[0], p[1], p[0] + 1, p[1] + 1) if orth else Point(c).buffer(hw, quad_segs=8))
    for ch in _chains(adj):
        pts = [(x + 0.5, y + 0.5) for x, y in ch]
        closed = len(pts) > 2 and ch[0] == ch[-1]
        line = _curve(pts, closed)
        geom = LinearRing(line) if closed else LineString(line)
        parts.append(geom.buffer(hw, cap_style="flat", join_style="mitre", mitre_limit=2.0))
    g = unary_union(parts).simplify(0.01)
    return g


def polygons(geom):
    if geom is None or geom.is_empty:
        return []
    return list(geom.geoms) if hasattr(geom, "geoms") else [geom]


def contours(ink, to_font):
    """TrueType contours (clockwise outer, counter-clockwise holes, in y-up font units) as lists of int points.
    to_font maps a pixel-space point (y down) to font units (y up)."""
    from shapely.geometry import Polygon
    out = []
    for poly in polygons(glyph_geometry(ink)):
        fp = Polygon([to_font(p) for p in poly.exterior.coords], [[to_font(p) for p in r.coords] for r in poly.interiors])
        fp = orient(fp, sign=-1.0)
        for ring in [fp.exterior, *fp.interiors]:
            pts = []
            for x, y in list(ring.coords)[:-1]:
                q = (round(x), round(y))
                if not pts or q != pts[-1]:
                    pts.append(q)
            if len(pts) > 1 and pts[0] == pts[-1]:
                pts.pop()
            if len(pts) >= 3:
                out.append(pts)
    return out


def svg_path(ink):
    d = []
    for poly in polygons(glyph_geometry(ink)):
        for ring in [poly.exterior, *poly.interiors]:
            c = list(ring.coords)[:-1]
            d.append("M" + " L".join(f"{x:.3f} {y:.3f}" for x, y in c) + "Z")
    return " ".join(d)
