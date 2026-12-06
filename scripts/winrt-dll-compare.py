#!/usr/bin/env python3
"""Which WinRT classes Windows' own DLLs can create, and which of them a wine-pogue prefix has.

Usage: winrt-dll-compare.py WINDOWS_SYSTEM32 PREFIX [--out FILE] [--filter PREFIX]
  WINDOWS_SYSTEM32  a Windows 10/11 System32 directory
  PREFIX            a Wine prefix made with wine-pogue (its system.reg lists the classes registered)
  --out FILE        the report (default build/compare/winrt-classes.md)
  --filter NS       only classes whose name starts with NS (for example Windows.UI.Input)

A DLL that exports DllGetActivationFactory names the classes it makes in its own strings; those that are runtime
classes in Windows.winmd (build/winmd/Windows.winmd) that can be created or have statics are taken as what that DLL
activates (a DLL also names some classes it only uses, so a class is listed under the first DLL naming it, in name
order, which over-counts a little). Classes registered in the
prefix (HKLM\\Software\\Microsoft\\WindowsRuntime\\ActivatableClassId) count as there. The report lists, per Windows
DLL, the classes missing from wine-pogue, with the most missing first. Microsoft's files are only read.
"""
import os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)


def exports(data):
    """the names a PE file exports"""
    try:
        pe = struct.unpack_from('<I', data, 0x3c)[0]
        if data[pe:pe + 4] != b'PE\0\0': return []
        count = struct.unpack_from('<H', data, pe + 6)[0]
        opt_size = struct.unpack_from('<H', data, pe + 20)[0]
        magic = struct.unpack_from('<H', data, pe + 24)[0]
        dirs = pe + 24 + (96 if magic == 0x10b else 112)
        rva = struct.unpack_from('<I', data, dirs)[0]
        if not rva: return []
        sections = []
        for i in range(count):
            o = pe + 24 + opt_size + i * 40
            vsize, va, rsize, raw = struct.unpack_from('<IIII', data, o + 8)
            sections.append((va, max(vsize, rsize), raw))

        def off(r):
            for va, size, raw in sections:
                if va <= r < va + size: return r - va + raw
            raise ValueError

        e = off(rva)
        names, name_table = struct.unpack_from('<II', data, e + 24)[0], struct.unpack_from('<I', data, e + 32)[0]
        out = []
        for i in range(names):
            n = off(struct.unpack_from('<I', data, off(name_table) + 4 * i)[0])
            out.append(data[n:data.index(b'\0', n)].decode('latin-1'))
        return out
    except (ValueError, struct.error):
        return []


CLASS = re.compile(rb'(?:[A-Z]\x00)(?:[A-Za-z0-9_.]\x00){6,200}')


def class_names(data, runtime_classes):
    found = set()
    for m in CLASS.finditer(data):
        s = m.group().decode('utf-16le')
        if s in runtime_classes: found.add(s)
    return found


def registered(prefix):
    reg = open(os.path.join(prefix, 'system.reg'), encoding='utf-16' if open(os.path.join(prefix, 'system.reg'), 'rb').read(2) == b'\xff\xfe' else 'latin-1').read()
    return set(re.findall(r'^\[Software\\\\Microsoft\\\\WindowsRuntime\\\\ActivatableClassId\\\\([^\]\\\\]+)\]', reg, re.M))


def main():
    args = sys.argv[1:]
    if len(args) < 2: sys.exit(__doc__)
    windows, prefix = args[0], args[1]
    out, prefix_filter = os.path.join(REPO, 'build', 'compare', 'winrt-classes.md'), ''
    rest = args[2:]
    while rest:
        a = rest.pop(0)
        if a == '--out': out = rest.pop(0)
        elif a == '--filter': prefix_filter = rest.pop(0)
        else: sys.exit(__doc__)

    from winmd2idl import Metadata, WinRT
    w = WinRT(Metadata(os.path.join(REPO, 'build', 'winmd', 'Windows.winmd')))
    # only classes that can be created or have statics: the others (event arguments, results) are never registered
    runtime_classes = {n for n, i in w.types.items() if w.kind(i) == 'runtimeclass' and n.startswith(prefix_filter) and
                       (w.attr((0x02, i + 1), 'ActivatableAttribute') or w.attr((0x02, i + 1), 'StaticAttribute') or
                        w.attr((0x02, i + 1), 'ComposableAttribute'))}
    ours = registered(prefix)

    per_dll = {}
    for name in sorted(os.listdir(windows)):
        if not name.lower().endswith('.dll'): continue
        path = os.path.join(windows, name)
        try: data = open(path, 'rb').read()
        except OSError: continue
        if 'DllGetActivationFactory' not in exports(data): continue
        classes = class_names(data, runtime_classes)
        if classes: per_dll[name] = classes

    owner = {}
    for dll, classes in per_dll.items():
        for c in classes: owner.setdefault(c, dll)
    windows_classes = set(owner)
    have = windows_classes & ours
    lines = ['# WinRT classes: Windows\' DLLs and a wine-pogue prefix%s\n' % (' (%s)' % prefix_filter if prefix_filter else ''),
             'Windows: %s; prefix: %s.\n' % (windows, prefix),
             '%d classes activated by %d Windows DLLs; the prefix registers %d of them (%.0f%%), and %d classes '
             'Windows\' DLLs don\'t name.\n' % (len(windows_classes), len(per_dll), len(have),
                                               100.0 * len(have) / max(1, len(windows_classes)),
                                               len({c for c in ours if c.startswith(prefix_filter)} - windows_classes)),
             '| Windows DLL | classes | in wine-pogue | missing |', '|---|---|---|---|']
    rows = sorted(per_dll.items(), key=lambda kv: -len(kv[1] - ours))
    for dll, classes in rows:
        missing = sorted(classes - ours)
        lines.append('| %s | %d | %d | %s |' % (dll, len(classes), len(classes & ours),
                                                 ', '.join(missing[:12]) + (' (+%d)' % (len(missing) - 12) if len(missing) > 12 else '')))
    lines.append('\n## Missing classes by DLL\n')
    for dll, classes in rows:
        missing = sorted(classes - ours)
        if not missing: continue
        lines.append('### %s (%d missing)\n' % (dll, len(missing)))
        lines.append('\n'.join('- ' + c for c in missing) + '\n')
    os.makedirs(os.path.dirname(out), exist_ok=True)
    open(out, 'w').write('\n'.join(lines) + '\n')
    print('%d Windows classes, %d in wine-pogue (%.0f%%); report: %s' % (len(windows_classes), len(have),
          100.0 * len(have) / max(1, len(windows_classes)), os.path.relpath(out)))


if __name__ == '__main__':
    main()
