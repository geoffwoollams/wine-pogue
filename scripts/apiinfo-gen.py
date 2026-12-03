#!/usr/bin/env python3
"""Generate dlls/twinapi.appcore/api_information_gen.h: what Windows.Foundation.Metadata.ApiInformation answers,
from Windows metadata (the desktop's: no mobile extension types).

Usage: apiinfo-gen.py WINDOWS.WINMD WINE_SOURCE_DIR > dlls/twinapi.appcore/api_information_gen.h

A member is present only when the tree implements it (a vtable entry that isn't a stub, as winrt-coverage.py
counts them): apps check for optional APIs before they call them, and take their fallback for missing ones.

Tables of 32-bit FNV-1a hashes, sorted, of:
  types         every type that isn't a runtime class (classes are present when they are registered)
  methods       "Type.Method" and "Type.Method#arity" (input parameters) for every method of a type, its
                interfaces' and its static interfaces' (properties and events aren't methods)
  properties    "Type.Property", and writeable_properties for the ones with a setter
  events        "Type.Event"
  enum_values   "Enum.Value"
and the API contracts with their versions.
"""
import importlib.util, os, struct, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from winmd2idl import Metadata, WinRT, attr_string   # noqa: E402


def fnv( s ):
    h = 0x811c9dc5
    for b in s.encode( 'utf-16-le' ):
        h = ((h ^ b) * 0x01000193) & 0xffffffff
    return h


# the versions this Wine claims (Windows 10 2004); other contracts are present at their metadata version
CLAIMED = {'Windows.Foundation.UniversalApiContract': (10, 0), 'Windows.Foundation.FoundationContract': (4, 0)}


def contract_of(w, token):
    """(contract, (major, minor)) of a ContractVersionAttribute on a type, or None"""
    for v in w.attr(token, 'ContractVersionAttribute'):
        try:
            name = attr_string(v, 2)[0]
        except Exception:
            continue
        p, n = 2, v[2]
        p = 3 + n if n < 0x80 else 4 + (((n & 0x3f) << 8) | v[3])
        if p + 4 <= len(v):
            version = struct.unpack_from('<I', v, p)[0]
            return name, (version >> 16, version & 0xffff)
    return None


def claimed(w, token, contracts):
    c = contract_of(w, token)
    if not c: return True
    name, version = c
    limit = CLAIMED.get(name, contracts.get(name))
    return limit is None or version <= limit


def implemented_slots(winmd, src):
    spec = importlib.util.spec_from_file_location('cov', os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                                      'winrt-coverage.py'))
    cov = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(cov)
    return cov.scan(src, cov.known_interfaces(winmd))


def main():
    w = WinRT(Metadata(sys.argv[1]))
    done = implemented_slots(sys.argv[1], sys.argv[2])
    types, methods, props, writeable, events, values = set(), set(), set(), set(), set(), set()
    contracts = {}
    for name, idx in w.types.items():
        if w.attr((0x02, idx + 1), 'ApiContractAttribute'):
            for v in w.attr((0x02, idx + 1), 'ContractVersionAttribute'):
                if len(v) >= 6:
                    version = struct.unpack_from('<I', v, 2)[0]
                    contracts[name] = (version >> 16, version & 0xffff)
    contracts.update(CLAIMED)
    for name, idx in w.types.items():
        if not name.startswith('Windows.'): continue
        kind = w.kind(idx)
        if w.attr((0x02, idx + 1), 'ApiContractAttribute'): continue
        if not claimed(w, (0x02, idx + 1), contracts): continue   # newer than the claimed versions
        if kind != 'runtimeclass' and '`' not in name: types.add(name)
        if kind == 'enum':
            for flags, fname, _, _ in w.fields(idx):
                if flags & 0x10 and fname != 'value__': values.add('%s.%s' % (name, fname))   # the literals
            continue
        if kind not in ('runtimeclass', 'interface'): continue
        ifaces = [name] if kind == 'interface' else []
        if kind == 'runtimeclass':
            ifaces += [w.typespec(i).name for i, _ in w.ifaces[idx]]
            for attr in ('StaticAttribute', 'ActivatableAttribute', 'ComposableAttribute'):
                for v in w.attr((0x02, idx + 1), attr):
                    try:
                        f = attr_string(v, 2)[0]
                        if f in w.types: ifaces.append(f)
                    except Exception:
                        pass
        for iface in ifaces:
            if not iface or iface not in w.types or '`' in iface: continue
            if not claimed(w, (0x02, w.types[iface] + 1), contracts): continue
            have = done.get(iface, set())
            for slot, m in enumerate(w.methods(w.types[iface])):
                if slot not in have: continue
                mname = m['name']
                if mname.startswith('get_'): props.add('%s.%s' % (name, mname[4:]))
                elif mname.startswith('put_'): writeable.add('%s.%s' % (name, mname[4:]))
                elif mname.startswith('add_'): events.add('%s.%s' % (name, mname[4:]))
                elif mname.startswith('remove_'): pass
                else:
                    arity = sum(1 for a, t, f in m['args'] if not (f & 2))   # out parameters don't count
                    methods.add('%s.%s' % (name, mname))
                    methods.add('%s.%s#%d' % (name, mname, arity))
    props |= writeable

    def table(cname, items):
        hashes = sorted(set(fnv(s) for s in items))
        rows = ''.join('0x%08x,%s' % (h, '\n' if (i + 1) % 8 == 0 else ' ') for i, h in enumerate(hashes))
        return 'static const UINT32 %s[] =\n{\n%s\n};\n\n' % (cname, rows.rstrip())

    out = ['/* Generated by scripts/apiinfo-gen.py from Windows metadata: do not edit, run the script again. */\n\n',
           '/* FNV-1a hashes of UTF-16 names, sorted (api_information.c looks them up) */\n\n']
    out.append(table('api_types', types))
    out.append(table('api_methods', methods))
    out.append(table('api_properties', props))
    out.append(table('api_writeable_properties', writeable))
    out.append(table('api_events', events))
    out.append(table('api_enum_values', values))
    out.append('static const struct { const WCHAR *name; UINT16 major, minor; } api_contracts[] =\n{\n%s};\n' % ''.join(
        '    { L"%s", %d, %d },\n' % (n, v[0], v[1]) for n, v in sorted(contracts.items())))
    sys.stdout.write(''.join(out))


if __name__ == '__main__':
    if len(sys.argv) != 3: sys.exit(__doc__)
    main()
