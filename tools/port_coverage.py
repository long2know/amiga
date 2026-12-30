#!/usr/bin/env python3
"""Port coverage audit.

Extracts every original-program address cited in comments under src/** and maps it to the
functions of analysis/functions.csv. Writes analysis/PORT_COVERAGE.md.

Citation forms recognised (in comments only):
  FUN_0005f834, 0x5F834, 0x0005f834, bare 8-digit 0005f834, bare 5/6-digit hex with a letter (1a984),
  ranges A..B / A-B / A–B / A to B (B may omit 0x).
Status per function:
  ported   - its entry address is cited (FUN_xxxxxxxx or exact address)
  covered  - an address inside the function, or a cited range overlapping it, is cited
  replaced - not referenced, but classified in tools/port_coverage_notes.tsv as platform-replaced
             (AmigaOS/runtime/graphics/audio/file IO) with a justification
  equivalent - not referenced by address, but notes name the port code implementing the behaviour
  missing  - not referenced and not classified (or classified as a gap)
"""
import csv, glob, os, re, sys
from collections import defaultdict, Counter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CODE_LO, CODE_HI = 0x10000, 0x732D8

def load_functions():
    funcs = []
    with open(os.path.join(ROOT, 'analysis/functions.csv')) as f:
        for r in csv.DictReader(f):
            a = int(r['address'], 16)
            funcs.append(dict(addr=a, hunk=r['hunk'], name=r['name'], size=int(r['size_bytes']),
                              callers=int(r['callers']), callees=int(r['callees']), strings=r['strings']))
    funcs.sort(key=lambda x: x['addr'])
    return funcs

def comment_text(src):
    """Return only the comment parts of a C# file (// ..., /* ... */), keeping line structure."""
    out, i, n = [], 0, len(src)
    in_block = False
    for line in src.split('\n'):
        buf = []
        j = 0
        in_str = False
        while j < len(line):
            if in_block:
                k = line.find('*/', j)
                if k < 0:
                    buf.append(line[j:]); j = len(line)
                else:
                    buf.append(line[j:k]); j = k + 2; in_block = False
                continue
            ch = line[j]
            if in_str:
                if ch == '\\': j += 2; continue
                if ch == '"': in_str = False
                j += 1; continue
            if ch == '"': in_str = True; j += 1; continue
            if line.startswith('//', j):
                buf.append(line[j + 2:]); break
            if line.startswith('/*', j):
                in_block = True; j += 2; continue
            j += 1
        out.append(' '.join(buf))
    return out

HEX = r'(?:0x|\$)?[0-9a-fA-F]{4,8}'
RANGE = re.compile(r'(?<![0-9A-Za-z_])(0x[0-9a-fA-F]{4,8}|FUN_[0-9a-fA-F]{8})\s*(?:\.\.\.?|–|—|-|to)\s*((?:0x)?[0-9a-fA-F]{4,8}|FUN_[0-9a-fA-F]{8})(?![0-9A-Za-z_])')
FUN = re.compile(r'FUN_([0-9a-fA-F]{8})')
PREF = re.compile(r'(?<![0-9A-Za-z_])0x([0-9a-fA-F]{4,8})(?![0-9A-Za-z_])')
BARE8 = re.compile(r'(?<![0-9A-Za-z_])(000[0-9a-fA-F]{5})(?![0-9A-Za-z_])')
BARE5 = re.compile(r'(?<![0-9A-Za-z_$#.])([0-9a-fA-F]{5,6})(?![0-9A-Za-z_])')

def parse_val(s):
    s = s.replace('FUN_', '').replace('0x', '')
    return int(s, 16)

HUNK_START = re.compile(r'(?<![0-9A-Za-z_])(hunk\d\d_start)(?![0-9A-Za-z_])')
NAMES = {}

def extract(files):
    """Returns (points, ranges): points = {addr: [(file,line)]}, ranges = [(lo,hi,file,line)]."""
    points, ranges = defaultdict(list), []
    for path in files:
        rel = os.path.relpath(path, ROOT)
        with open(path, encoding='utf-8', errors='replace') as f:
            lines = comment_text(f.read())
        for ln, text in enumerate(lines, 1):
            if not text.strip(): continue
            consumed = []
            for m in RANGE.finditer(text):
                lo, hi = parse_val(m.group(1)), parse_val(m.group(2))
                if not m.group(2).startswith(('0x', 'FUN_')) and hi < lo:
                    # e.g. 0x48142-290 shorthand: take the low part from lo
                    digits = len(m.group(2))
                    hi = (lo >> (4 * digits) << (4 * digits)) | hi
                if CODE_LO <= lo < CODE_HI and lo < hi < CODE_HI and hi - lo < 0x10000:
                    ranges.append((lo, hi, rel, ln))
                    consumed.append(m.span())
            def in_range_span(pos):
                return any(a <= pos < b for a, b in consumed)
            seen = set()
            for rx in (FUN, PREF, BARE8):
                for m in rx.finditer(text):
                    if in_range_span(m.start()) and rx is not FUN: continue
                    v = int(m.group(1), 16)
                    if CODE_LO <= v < CODE_HI and v not in seen:
                        seen.add(v); points[v].append((rel, ln))
            for m in HUNK_START.finditer(text):
                v = NAMES.get(m.group(1))
                if v is not None and v not in seen:
                    seen.add(v); points[v].append((rel, ln))
            for m in BARE5.finditer(text):
                g = m.group(1)
                if not re.search('[a-fA-F]', g) or not re.search('[0-9]', g): continue
                v = int(g, 16)
                if CODE_LO <= v < CODE_HI and v not in seen and not in_range_span(m.start()):
                    seen.add(v); points[v].append((rel, ln))
    return points, ranges

def load_notes():
    notes = {}
    p = os.path.join(ROOT, 'tools/port_coverage_notes.tsv')
    if os.path.exists(p):
        with open(p, encoding='utf-8') as f:
            for line in f:
                line = line.rstrip('\n')
                if not line or line.startswith('#'): continue
                parts = line.split('\t')
                if len(parts) < 3: continue
                notes[int(parts[0], 16)] = (parts[1].strip(), parts[2].strip())
    return notes

# Notes status keywords: replaced | equivalent | gap | data | dead
CATEGORY_NAMES = {
    'amiga': 'AmigaOS/runtime/platform-replaced',
    'gfx': 'graphics primitive replaced by Surface',
    'audio': 'audio replaced',
    'fileio': 'file IO replaced',
    'logic': 'game logic',
    'ui': 'UI',
}

def main():
    funcs = load_functions()
    NAMES.update({f['name']: f['addr'] for f in funcs})
    files = [p for p in glob.glob(os.path.join(ROOT, 'src/**/*.cs'), recursive=True)
             if '/obj/' not in p and '/bin/' not in p]
    points, ranges = extract(files)
    notes = load_notes()

    starts = [f['addr'] for f in funcs]
    import bisect
    def containing(a):
        i = bisect.bisect_right(starts, a) - 1
        if i < 0: return None
        f = funcs[i]
        return f if a < f['addr'] + max(f['size'], 1) else None

    status = {}
    cites = defaultdict(set)
    for a, locs in points.items():
        f = containing(a)
        if f is None: continue
        if a == f['addr']:
            status[f['addr']] = 'ported'
        else:
            status.setdefault(f['addr'], 'covered')
        for fl in locs: cites[f['addr']].add(fl[0])
    for lo, hi, rel, ln in ranges:
        for f in funcs:
            if f['addr'] < hi and lo < f['addr'] + f['size']:
                if lo == f['addr']:
                    status[f['addr']] = 'ported'
                else:
                    status.setdefault(f['addr'], 'covered')
                cites[f['addr']].add(rel)

    rows = []
    for f in funcs:
        st = status.get(f['addr'])
        cat, note = '', ''
        if f['addr'] in notes:
            kind, note = notes[f['addr']]
            k, _, cat = kind.partition(':')
            if st is None:
                st = {'replaced': 'replaced', 'equivalent': 'equivalent', 'gap': 'missing',
                      'data': 'replaced', 'dead': 'dead'}.get(k, 'missing')
        if st is None: st = 'missing'
        rows.append((f, st, cat, note, sorted(cites.get(f['addr'], []))))

    write_report(rows, funcs)
    c = Counter(st for _, st, *_ in rows)
    print('functions:', len(rows), dict(c))
    miss = [r for r in rows if r[1] == 'missing']
    if '--dump' in sys.argv:
        import json
        json.dump({f"{f['addr']}": st for f, st, *_ in rows}, open(sys.argv[sys.argv.index('--dump') + 1], 'w'))
    if '--list-missing' in sys.argv:
        for f, st, cat, note, _ in miss:
            print(f"{f['addr']:08x}\t{f['hunk']}\t{f['size']}\t{f['callers']}\t{f['strings'][:60]}")

KNOWN_DEVIATIONS = []

def hunk_category(hunk):
    n = int(hunk[4:6])
    if n in (0, 1, 2, 3, 4, 5, 8, 10, 11, 44): return 'amiga'
    if n in (6, 7, 43): return 'fileio'
    if n == 9: return 'audio'
    return ''

def write_report(rows, funcs):
    out = []
    w = out.append
    w('# Port coverage audit\n')
    w('Generated by `tools/port_coverage.py` (do not edit by hand; classifications live in '
      '`tools/port_coverage_notes.tsv`).\n')
    w('Every function of `analysis/functions.csv` is matched against the original addresses cited in '
      'comments under `src/**` (`FUN_xxxxxxxx`, `0xXXXXX`, bare `000xxxxx`, and ranges such as '
      '`0x48142..0x48290`).\n')
    w('Status: **ported** = entry address cited; **covered** = an address inside the function or a cited '
      'range overlapping it; **replaced** = not referenced, platform-level code replaced by .NET/Formats/'
      'Surface/host (justified); **equivalent** = not referenced by address but its behaviour is implemented '
      'in the named port code; **dead** = no callers in the original executable (unreachable); **missing** = gap.\n')
    w('Categories: AmigaOS/runtime/platform-replaced, graphics primitive replaced by Surface, audio replaced, '
      'file IO replaced, game logic, UI.\n')
    by_hunk = defaultdict(list)
    for r in rows: by_hunk[r[0]['hunk']].append(r)
    totals = defaultdict(lambda: Counter())
    for hunk in sorted(by_hunk):
        rs = by_hunk[hunk]
        c = Counter(st for _, st, *_ in rs)
        w(f'\n## {hunk} ({len(rs)} functions: ' + ', '.join(f'{k} {v}' for k, v in sorted(c.items())) + ')\n')
        w('| Address | Size | Status | Category | Notes / cited in |')
        w('|---|---|---|---|---|')
        for f, st, cat, note, cites in rs:
            catn = CATEGORY_NAMES.get(cat or hunk_category(hunk), cat or '')
            if not catn:
                catn = 'game logic/UI'
            where = note
            if cites:
                short = ', '.join(os.path.basename(c) for c in cites[:3]) + (f' (+{len(cites)-3})' if len(cites) > 3 else '')
                where = (note + '; ' if note else '') + short
            w(f"| {f['addr']:08x} | {f['size']} | {st} | {catn} | {where.replace('|', '/')} |")
            totals[hunk][st] += 1
    # Summary
    w('\n## Summary\n')
    allc = Counter(st for _, st, *_ in rows)
    sizes = Counter()
    for f, st, *_ in rows: sizes[st] += f['size']
    total_size = sum(f['size'] for f in funcs)
    w('| Status | Functions | Bytes | % of code bytes |')
    w('|---|---|---|---|')
    for st in ('ported', 'covered', 'equivalent', 'replaced', 'dead', 'missing'):
        w(f'| {st} | {allc[st]} | {sizes[st]} | {100.0 * sizes[st] / total_size:.1f}% |')
    w(f'| **total** | {len(rows)} | {total_size} | 100% |')
    w('\n## Remaining gaps\n')
    miss = [r for r in rows if r[1] == 'missing']
    if not miss:
        w('None: every function is ported, covered, equivalent, dead in the original, or justified as platform-replaced.')
    else:
        for f, st, cat, note, _ in miss:
            w(f"- `{f['addr']:08x}` ({f['hunk']}, {f['size']} bytes){': ' + note if note else ''}")
    w('\n## Known deviations in ported behaviour\n')
    for d in KNOWN_DEVIATIONS:
        w(f'- {d}')
    if not KNOWN_DEVIATIONS:
        w('None.')
    with open(os.path.join(ROOT, 'analysis/PORT_COVERAGE.md'), 'w', encoding='utf-8') as fh:
        fh.write('\n'.join(out) + '\n')

if __name__ == '__main__':
    main()
