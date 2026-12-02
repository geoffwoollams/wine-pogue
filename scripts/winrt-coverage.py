#!/usr/bin/env python3
"""Count how much of the Windows Runtime API a Wine source tree implements.

Usage: winrt-coverage.py WINDOWS.WINMD WINE_SOURCE_DIR [--json] [--by-namespace]

Known: every method of every non-generic WinRT interface under Windows.* in the metadata (Windows.winmd from
github.com/microsoft/windows-rs, crates/libs/default/Windows.winmd). The six IUnknown and IInspectable methods every
interface starts with are not counted.
Implemented: methods of those interfaces that have a vtable in the tree's dlls/ (written in C, as Wine's own code is)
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
    for root, _, files in os.walk(os.path.join(tree, 'dlls')):
        if os.sep + 'tests' in root: continue
        for f in files:
            if not f.endswith('.c'): continue
            text = open(os.path.join(root, f), encoding='utf-8', errors='replace').read()
            if 'Vtbl' not in text and 'void *' not in text: continue
            bodies = None
            defines = {d.group(1): d.group(2) for d in DEFINE.finditer(text)}
            tables = []   # (interface name, entries): typed vtables, then untyped tables of function pointers
            for m in VTBL.finditer(text):
                tables.append((full_name(m.group(1)), m.group(3)))
            for m in ARRAY.finditer(text):
                # an untyped table is tied to an interface by the IID beside it where it is used
                for use in re.finditer(r'[^\n]*\b%s\b[^\n]*' % m.group(1), text):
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


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if len(args) != 2: sys.exit(__doc__)
    known = known_interfaces(args[0])
    implemented = scan(args[1], known)
    total = sum(known.values())
    done = sum(len(s) for s in implemented.values())
    ifaces = sum(1 for s in implemented.values() if s)
    if '--json' in sys.argv:
        print(json.dumps(dict(known_methods=total, implemented_methods=done, known_interfaces=len(known),
                              implemented_interfaces=ifaces)))
    else:
        print(f'{done} of {total} WinRT methods ({100 * done / total:.1f}%), in {ifaces} of {len(known)} interfaces')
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
