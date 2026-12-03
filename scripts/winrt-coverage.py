#!/usr/bin/env python3
"""Count how much of the Windows Runtime API a Wine source tree implements.

Usage: winrt-coverage.py WINDOWS.WINMD WINE_SOURCE_DIR [--json] [--by-namespace] [--by-class [PREFIX]] [--svg FILE]

--by-class lists the runtime classes that are partly implemented (their interfaces, statics and factories), the
most complete first, with the methods still missing; PREFIX limits it to classes whose name starts with it.
--svg FILE writes the count as the card README.md shows (.github/winrt-methods.svg).

Known: every method of every non-generic WinRT interface under Windows.* in the metadata (Windows.winmd from
github.com/microsoft/windows-rs, crates/libs/default/Windows.winmd). The six IUnknown and IInspectable methods every
interface starts with are not counted.
Implemented: methods of those interfaces that have a vtable in the tree's dlls/ (written in C, as Wine's own code is;
an untyped table of function pointers is tied to its interface by an IID used beside it, or by a comment
"/* implements Namespace.IInterface */" on the line before it)
whose function does something: a function that returns E_NOTIMPL, or is only a "stub!" FIXME, does not count.
"""
import collections, json, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from winmd2idl import Metadata, WinRT   # noqa: E402


def known_interfaces(path):
    md = Metadata(path)
    w = WinRT(md)
    out = {}   # full name -> method count
    for full, idx in w.types.items():
        if not full.startswith('Windows.') or '`' in full: continue
        if w.kind(idx) != 'interface': continue
        out[full] = len(w.methods(idx))
    return out


VTBL = re.compile(r'\b(?:static\s+)?(?:const\s+)?(?:struct\s+)?(\w+?)Vtbl\s+(\w+)\s*=\s*\{(.*?)\}\s*;', re.S)
ARRAY = re.compile(r'\b(?:static\s+)?(?:const\s+)?void\s*\*\s*(?:const\s+)?(\w+)\s*\[\s*\]\s*=\s*\{(.*?)\}\s*;', re.S)
DEFINE = re.compile(r'^#define\s+(\w+)\s+([^\n]*,[^\n]*)$', re.M)
COMMENT = re.compile(r'/\*.*?\*/|//[^\n]*', re.S)


def expand(body, defines):
    """The entries of a table, with the file's list macros (#define BASE a, b, c) expanded."""
    out = []
    for e in COMMENT.sub('', body).split(','):
        e = e.strip()
        if not e: continue
        if e in defines: out.extend(expand(defines[e], defines))
        else: out.append(e)
    return out


def full_name(c_name):
    """__x_ABI_CWindows_CUI_CCore_CICoreWindow -> Windows.UI.Core.ICoreWindow; ICoreWindow stays short."""
    if c_name.startswith('__x_ABI_C'): return c_name[len('__x_ABI_C'):].replace('_C', '.')
    return c_name


def function_bodies(text):
    """name -> body of every function defined in a C file."""
    bodies = {}
    for m in re.finditer(r'\b(\w+)\s*\(([^;{}()]|\([^()]*\))*\)\s*\{', text):
        name, start, depth, i = m.group(1), m.end(), 1, m.end()
        if name in ('if', 'for', 'while', 'switch', 'return', 'sizeof'): continue
        while depth and i < len(text):
            c = text[i]
            if c == '{': depth += 1
            elif c == '}': depth -= 1
            i += 1
        bodies[name] = text[start:i - 1]
    return bodies


def is_stub(body):
    if body is None: return False   # made by a macro (or another file): assume it does something
    if 'E_NOTIMPL' in body: return True
    statements = body.count(';')
    return bool(re.search(r'(?<!semi-)stub', body)) and statements <= 2


def scan(tree, known):
    by_short = collections.defaultdict(list)
    for full in known: by_short[full.rsplit('.', 1)[1]].append(full)
    implemented = {}   # full interface name -> set of implemented method slots
    # list macros of the headers (a DLL's private.h: ANIM_HEAD, GENERIC_HEAD; Wine's own: BAG_HEAD), with line breaks joined
    def header_defines(paths):
        out = {}
        for path in paths:
            try:
                text = open(path, encoding='utf-8', errors='replace').read().replace('\\\n', ' ')
            except OSError:
                continue
            out.update({d.group(1): d.group(2) for d in DEFINE.finditer(text)})
        return out
    wine_include = os.path.join(tree, 'include', 'wine')
    common = header_defines(os.path.join(wine_include, f) for f in os.listdir(wine_include) if f.endswith('.h')) \
        if os.path.isdir(wine_include) else {}
    for root, _, files in os.walk(os.path.join(tree, 'dlls')):
        if os.sep + 'tests' in root: continue
        dir_defines = dict(common)
        dir_defines.update(header_defines(os.path.join(root, f) for f in files if f.endswith('.h')))
        for f in files:
            if not f.endswith('.c'): continue
            text = open(os.path.join(root, f), encoding='utf-8', errors='replace').read()
            if 'Vtbl' not in text and 'void *' not in text: continue
            bodies = None
            defines = dict(dir_defines)
            defines.update({d.group(1): d.group(2) for d in DEFINE.finditer(text)})
            tables = []   # (interface name, entries): typed vtables, then untyped tables of function pointers
            for m in VTBL.finditer(text):
                tables.append((full_name(m.group(1)), m.group(3)))
            arrays = list(ARRAY.finditer(text))
            if arrays:
                # an untyped table is tied to an interface by the IID beside it where it is used: the lines naming an
                # IID, by the identifiers on them
                iid_lines = collections.defaultdict(list)
                for line in re.finditer(r'[^\n]*&IID_\w+[^\n]*', text):
                    for word in set(re.findall(r'\w+', line.group(0))): iid_lines[word].append(line)
            for m in arrays:
                # or by a comment on the line before it: /* implements Windows.Services.Store.IStoreProduct */
                note = re.search(r'/\*\s*implements\s+([\w.]+)\s*\*/\s*$', text[max(0, m.start() - 200):m.start()])
                if note: tables.append((note.group(1), m.group(2)))
                for use in iid_lines.get(m.group(1), ()):
                    iid = re.search(r'&IID_(\w+)', use.group(0))
                    if iid and use.start() != m.start():
                        tables.append((full_name(iid.group(1)), m.group(2)))
            for name, body in tables:
                entries = expand(body, defines)
                if '.' in name: candidates = [name] if name in known else []
                else: candidates = by_short.get(name, [])
                methods = entries[6:]
                cands = [c for c in candidates if known[c] == len(methods)]
                if not cands: continue
                if bodies is None: bodies = function_bodies(text)
                slots = implemented.setdefault(cands[0], set())
                for i, e in enumerate(methods):
                    fn = re.sub(r'^\(.*?\)\s*', '', e)   # a cast in front of the function
                    if fn == 'NULL' or not re.match(r'^\w+$', fn): continue
                    if not is_stub(bodies.get(fn)): slots.add(i)
    return implemented


def write_svg(path, done, total):
    """The README's card: the count, a bar and the share, in its own colours (it reads the same in light and dark)."""
    pct = 100 * done / total
    x0, x1 = 48, 752
    width = max(8, (x1 - x0) * done / total)
    ticks = "".join('<rect x="%.1f" y="150" width="1.5" height="14" fill="#0b1020" opacity=".55"/>' % (x0 + (x1 - x0) * i / 20)
                    for i in range(1, 20))
    svg = f'''<svg xmlns="http://www.w3.org/2000/svg" width="800" height="224" viewBox="0 0 800 224" role="img"
     aria-label="{done:,} of {total:,} Windows Runtime methods implemented ({pct:.1f}%)">
  <defs>
    <linearGradient id="bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="#0b1020"/><stop offset=".55" stop-color="#141634"/><stop offset="1" stop-color="#22123f"/>
    </linearGradient>
    <radialGradient id="glowA" cx="0" cy="0" r="1" gradientUnits="userSpaceOnUse" gradientTransform="translate(120 20) scale(320 200)">
      <stop offset="0" stop-color="#22d3ee" stop-opacity=".28"/><stop offset="1" stop-color="#22d3ee" stop-opacity="0"/>
    </radialGradient>
    <radialGradient id="glowB" cx="0" cy="0" r="1" gradientUnits="userSpaceOnUse" gradientTransform="translate(720 220) scale(360 220)">
      <stop offset="0" stop-color="#a855f7" stop-opacity=".32"/><stop offset="1" stop-color="#a855f7" stop-opacity="0"/>
    </radialGradient>
    <linearGradient id="ink" x1="0" y1="0" x2="1" y2="0">
      <stop offset="0" stop-color="#67e8f9"/><stop offset=".5" stop-color="#a5b4fc"/><stop offset="1" stop-color="#f0abfc"/>
    </linearGradient>
    <linearGradient id="fill" x1="{x0}" y1="0" x2="{x0 + width:.1f}" y2="0" gradientUnits="userSpaceOnUse">
      <stop offset="0" stop-color="#22d3ee"/><stop offset=".6" stop-color="#818cf8"/><stop offset="1" stop-color="#e879f9"/>
    </linearGradient>
    <filter id="blur" x="-20%" y="-200%" width="140%" height="500%"><feGaussianBlur stdDeviation="7"/></filter>
    <clipPath id="card"><rect width="800" height="224" rx="22"/></clipPath>
  </defs>
  <g clip-path="url(#card)">
    <rect width="800" height="224" fill="url(#bg)"/>
    <rect width="800" height="224" fill="url(#glowA)"/>
    <rect width="800" height="224" fill="url(#glowB)"/>
  </g>
  <rect x=".5" y=".5" width="799" height="223" rx="21.5" fill="none" stroke="#ffffff" stroke-opacity=".10"/>
  <g font-family="'Segoe UI','Inter','Helvetica Neue',Helvetica,Arial,sans-serif">
    <text x="{x0}" y="50" font-size="14" font-weight="700" letter-spacing="3.2" fill="#93c5fd">WINDOWS RUNTIME METHODS IMPLEMENTED</text>
    <text x="{x0 - 3}" y="128" font-size="78" font-weight="800" letter-spacing="-1.5" fill="url(#ink)">{done:,}<tspan dx="14" font-size="34" font-weight="600" letter-spacing="0" fill="#94a3b8">/ {total:,}</tspan></text>
    <text x="{x1}" y="128" font-size="46" font-weight="800" text-anchor="end" fill="#f8fafc">{pct:.1f}<tspan font-size="28" fill="#c4b5fd">%</tspan></text>
    <rect x="{x0}" y="150" width="{x1 - x0}" height="14" rx="7" fill="#ffffff" fill-opacity=".08"/>
    <rect x="{x0}" y="150" width="{width:.1f}" height="14" rx="7" fill="url(#fill)" filter="url(#blur)" opacity=".85">
      <animate attributeName="width" from="0" to="{width:.1f}" dur="1.4s" calcMode="spline" keySplines=".2 .8 .2 1" keyTimes="0;1" fill="freeze"/>
    </rect>
    <rect x="{x0}" y="150" width="{width:.1f}" height="14" rx="7" fill="url(#fill)">
      <animate attributeName="width" from="0" to="{width:.1f}" dur="1.4s" calcMode="spline" keySplines=".2 .8 .2 1" keyTimes="0;1" fill="freeze"/>
    </rect>
    {ticks}
    <text x="{x0}" y="194" font-size="15" fill="#94a3b8">known from Windows metadata</text>
    <text x="{x1}" y="194" font-size="15" text-anchor="end" fill="#94a3b8">written in Wine&#8217;s C <tspan fill="#64748b">&#183;</tspan> <tspan fill="#e2e8f0" font-weight="700">no Microsoft DLLs</tspan></text>
  </g>
</svg>
'''
    with open(path, 'w') as f:
        f.write(svg)


def class_report(path, implemented, prefix):
    """the partly implemented runtime classes, most complete first, and what each still lacks"""
    w = WinRT(Metadata(path))
    rows = []
    for full, idx in w.types.items():
        if not full.startswith('Windows.') or not full.startswith(prefix) or w.kind(idx) != 'runtimeclass': continue
        ifaces = [w.typespec(i).name for i, _ in w.ifaces[idx]]
        for attr in ('StaticAttribute', 'ActivatableAttribute', 'ComposableAttribute'):
            for v in w.attr((0x02, idx + 1), attr):
                try:
                    from winmd2idl import attr_string
                    name = attr_string(v, 2)[0]
                    if name in w.types and w.kind(w.types[name]) == 'interface': ifaces.append(name)
                except Exception:
                    pass
        total, done, missing = 0, 0, []
        for name in dict.fromkeys(ifaces):
            if not name or '`' in name or name not in w.types: continue
            methods = [m['name'] for m in w.methods(w.types[name])]
            have = implemented.get(name, set())
            total += len(methods)
            done += sum(1 for i in range(len(methods)) if i in have)
            missing += ['%s.%s' % (name.rsplit('.', 1)[1], m) for i, m in enumerate(methods) if i not in have]
        if done and total: rows.append((done / total, full, done, total, missing))
    for frac, full, done, total, missing in sorted(rows, key=lambda r: (-r[0], -r[3])):
        if frac >= 1: continue
        print(f'{100 * frac:5.1f}%  {done:4}/{total:<4} {full}')
        print('        missing: ' + ', '.join(missing[:12]) + (' ...' if len(missing) > 12 else ''))


def main():
    argv = sys.argv[1:]
    svg = None
    if '--svg' in argv:
        i = argv.index('--svg')
        if i + 1 >= len(argv): sys.exit(__doc__)
        svg = argv[i + 1]
        del argv[i:i + 2]
    by_class = None
    if '--by-class' in argv:
        i = argv.index('--by-class')
        by_class = argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith('--') and \
            not os.path.exists(argv[i + 1]) else ''
        del argv[i:i + (2 if by_class else 1)]
    args = [a for a in argv if not a.startswith('--')]
    if len(args) != 2: sys.exit(__doc__)
    known = known_interfaces(args[0])
    implemented = scan(args[1], known)
    total = sum(known.values())
    done = sum(len(s) for s in implemented.values())
    ifaces = sum(1 for s in implemented.values() if s)
    if svg: write_svg(svg, done, total)
    if '--json' in sys.argv:
        print(json.dumps(dict(known_methods=total, implemented_methods=done, known_interfaces=len(known),
                              implemented_interfaces=ifaces)))
    else:
        print(f'{done} of {total} WinRT methods ({100 * done / total:.1f}%), in {ifaces} of {len(known)} interfaces')
    if by_class is not None:
        class_report(args[0], implemented, by_class)
    if '--by-namespace' in sys.argv:
        ns_total, ns_done = collections.Counter(), collections.Counter()
        for full, n in known.items():
            ns = '.'.join(full.split('.')[:-1][:3])
            ns_total[ns] += n
            ns_done[ns] += len(implemented.get(full, ()))
        for ns, n in sorted(ns_total.items(), key=lambda x: -ns_done[x[0]]):
            if ns_done[ns]: print(f'  {ns:40} {ns_done[ns]:6} / {n:6}  {100 * ns_done[ns] / n:5.1f}%')


if __name__ == '__main__':
    main()
