#!/usr/bin/env python3
"""Generate dlls/microsoft.xbox/gen.c: the Windows 8 Xbox LIVE SDK (Microsoft.Xbox.dll), answered locally.

Usage: xbox-live-gen.py MICROSOFT.XBOX.WINMD > dlls/microsoft.xbox/gen.c
       xbox-live-gen.py MICROSOFT.XBOX.WINMD phone > dlls/microsoft.xbox/gen_phone.c
       xbox-live-gen.py MICROSOFT.XBOX.WINMD early > dlls/microsoft.xbox/gen_early.c
The Windows Phone 8.0 SDK has the same interface ids with other methods (IUser has SetProfileAsync ...): its classes,
made from a phone game's Microsoft.Xbox.winmd, are a table of their own, which main.c chooses for phone apps. The early
Windows 8 SDK (Fruit Ninja's: IUser's SetProfileAsync, no title storage) is a third table, made from that game's metadata,
which main.c chooses for the games whose Microsoft.Xbox.winmd has SetProfileAsync.

Windows 8 games carry Microsoft.Xbox.dll and Microsoft.Xbox.winmd in their package; the DLL signs in to Windows Live and
talks to the old Xbox LIVE web services, which are gone. Wine's builtin replaces it, and this script makes its classes from
the game's own metadata, so the vtables and IIDs are exact. Every class is a property bag (main.c's struct xobj): getters
return what a setter or factory stored, objects and collections are made on first use, and asynchronous calls complete at
once. Objects made by another one inherit its player (XUID and gamertag), and objects made from nothing are the local
player, so the game sees a signed-in, online Xbox LIVE user. main.c's xbox_init_object() gives the defaults that differ
from zero (online, Gold membership, ...).
"""
import os, re, sys, uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from winmd2idl import Metadata, WinRT, attr_string  # noqa: E402

NS = 'Microsoft.Xbox.'
PINTERFACE_NS = uuid.UUID('11f47ad5-7b73-42c0-abae-878b1e16adee')
PIID = {
    'Windows.Foundation.IAsyncOperation`1': '9fc2b0bb-e446-44e2-aa61-9cab8f636af2',
    'Windows.Foundation.Collections.IVectorView`1': 'bbe1fa4c-b0e3-4583-baef-1f1b2e483e56',
    'Windows.Foundation.Collections.IVector`1': '913337e9-11a1-4345-a3a2-4e7f956e222d',
    'Windows.Foundation.Collections.IIterable`1': 'faa585ea-6214-4217-afda-7f46de5869b3',
    'Windows.Foundation.Collections.IIterator`1': '6a79e863-4300-459a-9966-cbb660963ee1',
}
EXTERNAL = {  # Windows interfaces the SDK hands out: what main.c makes for them
    'Windows.Storage.Streams.IRandomAccessStream': ('EXT_STREAM', '905a0fe1-bc53-11df-8c49-001e4fc686da'),
    'Windows.Storage.Streams.IBuffer': ('EXT_BUFFER', '905a0fe0-bc53-11df-8c49-001e4fc686da'),
}
PRIM_C = {'UINT32': 'UINT32', 'INT32': 'INT32', 'UINT64': 'UINT64', 'INT64': 'INT64', 'boolean': 'boolean',
          'DOUBLE': 'DOUBLE', 'FLOAT': 'FLOAT', 'HSTRING': 'HSTRING', 'GUID': 'GUID', 'HRESULT': 'HRESULT',
          'BYTE': 'BYTE', 'INT16': 'INT16', 'UINT16': 'UINT16', 'WCHAR': 'WCHAR', 'INT8': 'INT8'}
PRIM_SIG = {'UINT32': 'u4', 'INT32': 'i4', 'UINT64': 'u8', 'INT64': 'i8', 'boolean': 'b1', 'DOUBLE': 'f8',
            'FLOAT': 'f4', 'HSTRING': 'string', 'GUID': 'g16', 'BYTE': 'u1', 'INT16': 'i2', 'UINT16': 'u2',
            'WCHAR': 'c2', 'INT8': 'i1'}
FIELD = {'UINT32': 'u32', 'INT32': 'i32', 'UINT64': 'u64', 'INT64': 'i64', 'boolean': 'b', 'DOUBLE': 'd',
         'FLOAT': 'f', 'GUID': 'guid', 'HRESULT': 'i32', 'BYTE': 'u32', 'INT16': 'i32', 'UINT16': 'u32',
         'WCHAR': 'u32', 'INT8': 'i32', 'enum': 'i32', 'datetime': 'i64'}


def cid(name):
    return re.sub(r'\W', '_', name[len(NS):] if name.startswith(NS) else name)


class Gen:
    def __init__(self, path):
        self.w = WinRT(Metadata(path))
        self.guids = {}       # C name -> guid text
        self.vectors = {}     # element signature -> C name
        self.ops = {}         # result signature -> C name

    # ---- types
    def kind_of(self, t):
        """'prim', 'enum', 'datetime', 'token', 'class', 'iface', 'vector', 'view', 'op', 'action', 'external', 'other'"""
        if t.kind == 'prim': return 'prim'
        if t.kind == 'generic':
            n = t.name
            if n == 'Windows.Foundation.IAsyncOperation`1': return 'op'
            if n == 'Windows.Foundation.Collections.IVectorView`1': return 'view'
            if n == 'Windows.Foundation.Collections.IVector`1': return 'vector'
            return 'other'
        if t.kind != 'named': return 'other'
        n = t.name
        if n == 'Windows.Foundation.DateTime': return 'datetime'
        if n == 'Windows.Foundation.EventRegistrationToken': return 'token'
        if n == 'Windows.Foundation.IAsyncAction': return 'action'
        if n in EXTERNAL: return 'external'
        if n in self.w.types:
            k = self.w.kind(self.w.types[n])
            if k == 'enum': return 'enum'
            if k == 'runtimeclass': return 'class'
            if k == 'interface': return 'iface'
            if k == 'struct': raise ValueError('struct ' + n)
        return 'other'   # a Windows class or interface the SDK only passes through

    def ctype(self, t):
        k = self.kind_of(t)
        if k == 'prim': return PRIM_C[t.name]
        if k == 'enum': return 'INT32'
        if k == 'datetime': return 'x_DateTime'
        if k == 'token': return 'EventRegistrationToken'
        return 'IInspectable *'

    def sig(self, t):
        if t.kind == 'prim': return PRIM_SIG[t.name]
        if t.kind == 'generic':
            return 'pinterface({%s};%s)' % (PIID[t.name], ';'.join(self.sig(a) for a in t.args))
        n = t.name
        if n in EXTERNAL: return '{%s}' % EXTERNAL[n][1]
        i = self.w.types[n]
        k = self.w.kind(i)
        if k == 'interface': return '{%s}' % self.w.guid(i)
        if k == 'enum': return 'enum(%s;i4)' % n
        if k == 'runtimeclass':
            return 'rc(%s;%s)' % (n, self.sig(self.default_iface(i)))
        raise ValueError(n)

    def default_iface(self, i):
        ifs = self.w.ifaces[i]
        for ifc, ii in ifs:
            if self.w.attr(ii, 'DefaultAttribute'): return self.w.typespec(ifc)
        return self.w.typespec(ifs[0][0])

    def piid(self, generic, args_sig):
        s = 'pinterface({%s};%s)' % (PIID[generic], args_sig)
        return str(uuid.uuid5(PINTERFACE_NS, s))

    def vector_desc(self, elem):
        s = self.sig(elem)
        if s not in self.vectors:
            name = 'vec_%d' % len(self.vectors)
            self.vectors[s] = name
            for g, suffix in (('IVectorView`1', 'view'), ('IVector`1', 'vector'), ('IIterable`1', 'iterable'),
                              ('IIterator`1', 'iterator')):
                self.guids['IID_%s_%s' % (name, suffix)] = self.piid('Windows.Foundation.Collections.' + g, s)
        return self.vectors[s]

    def op_iid(self, res):
        s = self.sig(res)
        if s not in self.ops:
            name = 'IID_op_%d' % len(self.ops)
            self.ops[s] = name
            self.guids[name] = self.piid('Windows.Foundation.IAsyncOperation`1', s)
        return self.ops[s]

    # ---- classes
    def classes(self):
        out = []
        for n, i in sorted(self.w.types.items()):
            if not n.startswith(NS) or self.w.kind(i) != 'runtimeclass': continue
            ifs = [self.w.typespec(ifc).name for ifc, _ in self.w.ifaces[i]]
            statics, factories, ctor = [], [], False
            for v in self.w.attr((0x02, i + 1), 'StaticAttribute'):
                statics.append(attr_string(v, 2)[0])
            for v in self.w.attr((0x02, i + 1), 'ActivatableAttribute'):
                try:
                    f = attr_string(v, 2)[0]
                    if f in self.w.types and self.w.kind(self.w.types[f]) == 'interface': factories.append(f)
                    else: ctor = True
                except Exception:
                    ctor = True
            out.append(dict(name=n, iface=ifs[0] if ifs else None, statics=statics, factories=factories, ctor=ctor))
        return out

    def props(self, iface):
        """property name -> (type, has setter), in the order of the getters"""
        props = {}
        for m in self.w.methods(self.w.types[iface]):
            if m['name'].startswith('get_') and not m['args']:
                props[m['name'][4:]] = [m['ret'], False]
        for m in self.w.methods(self.w.types[iface]):
            if m['name'].startswith('put_') and m['name'][4:] in props: props[m['name'][4:]][1] = True
        return props

    def slots(self, iface):
        return [(p, t) for p, (t, _) in self.props(iface).items() if p not in ('Xuid', 'Gamertag')]

    def slot_kind(self, t):
        k = self.kind_of(t)
        if k == 'prim' and t.name == 'HSTRING': return 'SK_STRING'
        if k in ('class', 'iface', 'vector', 'view', 'external', 'other'): return 'SK_OBJECT'
        return 'SK_PLAIN'

    # ---- methods
    def object_value(self, t, parent, slotref=None):
        """C expression making a fresh object of type t (an IInspectable *), or NULL"""
        k = self.kind_of(t)
        if k == 'class':
            return 'xobj_new( &class_%s, %s )' % (cid(t.name), parent)
        if k in ('view', 'vector'):
            return 'vector_new( &%s, %s )' % (self.vector_desc(t.args[0]), 'TRUE' if k == 'vector' else 'FALSE')
        if k == 'external': return 'external_new( %s )' % EXTERNAL[t.name][0]
        return 'NULL'

    def method(self, cls_c, iface, m, slots, is_factory, target=None):
        w = self.w
        args = [(a if a != 'value' else 'value_in', t) for a, t, f in m['args']]
        params = ['IInspectable *iface'] + ['%s %s' % (self.ctype(t), a) for a, t in args]
        ret = m['ret']
        rk = None if ret.kind == 'prim' and ret.name == 'void' else self.kind_of(ret)
        if rk: params.append('%s*value' % (self.ctype(ret) + ('' if self.ctype(ret).endswith('*') else ' ')))
        fname = 'm_%s_%s' % (cid(iface), m['name'])
        body = []
        name = m['name']
        slot_names = [s for s, _ in slots]
        impl = 'NULL' if is_factory else 'impl'
        if not is_factory: body.append('    struct xobj *impl = impl_from_IInspectable( iface );')
        trace = '    TRACE( "%s\\n" );' % name
        prop = name[4:] if name[:4] in ('get_', 'put_') else None
        if name.startswith('get_') and not args and rk:
            if prop == 'Xuid': body.append('    *value = impl->xuid;')
            elif prop == 'Gamertag': body.append('    return WindowsDuplicateString( impl->gamertag, value );')
            else:
                s = 'impl->vals[%d]' % slot_names.index(prop)
                sk = self.slot_kind(ret)
                if sk == 'SK_STRING': body.append('    return WindowsDuplicateString( %s.str, value );' % s)
                elif sk == 'SK_OBJECT':
                    body.append('    if (!%s.obj) %s.obj = %s;' % (s, s, self.object_value(ret, 'impl')))
                    body.append('    if ((*value = %s.obj)) IInspectable_AddRef( *value );' % s)
                else: body.append('    *value = %s;' % self.plain(ret, s))
        elif name.startswith('put_') and len(args) == 1 and prop in slot_names:
            s = 'impl->vals[%d]' % slot_names.index(prop)
            body.append('    %s;' % self.store(args[0][1], s, args[0][0]))
        elif name.startswith('add_') and rk == 'token':
            body.append('    value->value = InterlockedIncrement64( &next_token );')
        elif name.startswith('remove_'):
            pass
        elif rk == 'action':
            body.append('    return async_action_new( value );')
        elif rk == 'op':
            res = ret.args[0]
            iid = self.op_iid(res)
            k = self.kind_of(res)
            getter = None
            if k == 'class' and not is_factory:
                for i, (p, t) in enumerate(slots):
                    if t.kind == 'named' and t.name == res.name: getter = i
            if getter is not None:
                # the object this one already has, as SignInAsync answers with SignedInUserIdentity
                s = 'impl->vals[%d]' % getter
                body.append('    if (!%s.obj) %s.obj = %s;' % (s, s, self.object_value(res, 'impl')))
                body.append('    IInspectable_AddRef( %s.obj );' % s)
                body.append('    return async_op_new( &%s, %s.obj, value );' % (iid, s))
            elif k == 'prim' or k == 'enum':
                body.append('    return async_int_op_new( &%s, xbox_default_int( L"%s" ), value );' % (iid, name))
            else:
                body.append('    IInspectable *result;')
                body.append(trace)
                trace = None
                body.append('    result = %s;' % self.object_value(res, impl))
                if k == 'class': body.append('    xbox_result_hook( L"%s", result );' % name)
                body.append('    return async_op_new( &%s, result, value );' % iid)
        elif rk == 'class':
            tcls = self.class_by_name[ret.name]
            body.append('    struct xobj *obj;')
            body.append(trace)
            trace = None
            body.append('    obj = impl_from_IInspectable( %s );' % self.object_value(ret, impl))
            tslots = self.slots(tcls['iface']) if tcls['iface'] else []
            tnames = [s.lower() for s, _ in tslots]
            for a, t in args:
                al = a.lower()
                if al in ('xuid', 'targetxuid'): body.append('    obj->xuid = %s;' % a)
                elif al == 'gamertag':
                    body.append('    WindowsDeleteString( obj->gamertag );')
                    body.append('    WindowsDuplicateString( %s, &obj->gamertag );' % a)
                elif al in tnames:
                    i = tnames.index(al)
                    body.append('    %s;' % self.store(t, 'obj->vals[%d]' % i, a, release=False))
                else:
                    # an argument whose type only one property has (the users of a UserCollection)
                    same = [i for i, (s, st) in enumerate(tslots) if self.kind_of(t) in ('view', 'vector', 'class')
                            and self.sig(st) == self.sig(t)]
                    if len(same) == 1: body.append('    %s;' % self.store(t, 'obj->vals[%d]' % same[0], a))
            body.append('    *value = &obj->IInspectable_iface;')
        elif rk == 'prim' and ret.name == 'HSTRING':
            body.append('    *value = NULL;')
        elif rk == 'prim' and ret.name == 'boolean':
            body.append('    *value = FALSE;')
        elif rk in ('prim', 'enum'):
            body.append('    *value = 0;')
        elif rk:
            body.append('    *value = NULL;')
        if trace: body.insert(0 if is_factory else 1, trace)
        if not is_factory and not any('impl' in b for b in body[1:]): del body[0]
        if not body[-1].lstrip().startswith('return'): body.append('    return S_OK;')
        return fname, 'static HRESULT WINAPI %s( %s )\n{\n%s\n}\n' % (fname, ', '.join(params), '\n'.join(body))

    def plain(self, t, s):
        k = self.kind_of(t)
        if k == 'datetime': return '(x_DateTime){ %s.i64 }' % s
        return '%s.%s' % (s, FIELD[t.name if k == 'prim' else k])

    def store(self, t, s, a, release=True):
        sk = self.slot_kind(t)
        if sk == 'SK_STRING':
            return ('WindowsDeleteString( %s.str ); ' % s if release else '') + 'WindowsDuplicateString( %s, &%s.str )' % (a, s)
        if sk == 'SK_OBJECT':
            return ('if (%s) IInspectable_AddRef( %s ); ' % (a, a)) + \
                   ('if (%s.obj) IInspectable_Release( %s.obj ); ' % (s, s) if release else '') + '%s.obj = %s' % (s, a)
        k = self.kind_of(t)
        if k == 'datetime': return '%s.i64 = %s.UniversalTime' % (s, a)
        return '%s.%s = %s' % (s, FIELD[t.name if k == 'prim' else k], a)

    def interface_code(self, iface, cls_c, slots, is_factory):
        funcs, names = [], []
        for m in self.w.methods(self.w.types[iface]):
            n, code = self.method(cls_c, iface, m, slots, is_factory)
            funcs.append(code)
            names.append(n)
        head = 'FACTORY_HEAD' if is_factory else 'XOBJ_HEAD'
        vt = 'static const void *const vtbl_%s[] =\n{\n    %s,\n%s};\n' % (
            cid(iface), head, ''.join('    %s,\n' % n for n in names))
        self.guids['IID_%s' % cid(iface)] = self.w.guid(self.w.types[iface])
        return ''.join(funcs) + vt

    def emit(self, variant=None):
        classes = self.classes()
        self.class_by_name = {c['name']: c for c in classes}
        code, tables, decls = [], [], []
        for c in classes:
            decls.append('static const struct xclass class_%s;\n' % cid(c['name']))
            for s in c['statics']: decls.append('static const struct xclass statics_%s;\n' % cid(s))
        for c in classes:
            cc = cid(c['name'])
            members = []
            if c['iface']:
                slots = self.slots(c['iface'])
                code.append(self.interface_code(c['iface'], cc, slots, False))
                tables.append(self.slot_tables(cc, slots))
                members.append((cc, c['iface'], len(slots)))
            for s in c['statics']:
                slots = self.slots(s)
                code.append(self.interface_code(s, cc, slots, False))
                tables.append(self.slot_tables(cid(s), slots))
                tables.append('static const struct xclass statics_%s = { L"%s", &IID_%s, vtbl_%s, %d, kinds_%s, names_%s };\n' % (
                    cid(s), c['name'], cid(s), cid(s), len(slots), cid(s), cid(s)))
            for f in c['factories']:
                code.append(self.interface_code(f, cc, [], True))
            if c['iface']:
                fac = c['factories'][0] if c['factories'] else None
                st = c['statics'][0] if c['statics'] else None
                tables.append('static const struct xclass class_%s = { L"%s", &IID_%s, vtbl_%s, %d, kinds_%s, names_%s, %s, %s, %s, %s };\n' % (
                    cc, c['name'], cid(c['iface']), cid(c['iface']), len(self.slots(c['iface'])), cc, cc,
                    'TRUE' if c['ctor'] else 'FALSE', '&IID_%s' % cid(fac) if fac else 'NULL',
                    'vtbl_%s' % cid(fac) if fac else 'NULL', '&statics_%s' % cid(st) if st else 'NULL'))
            else:
                st = c['statics'][0]
                tables.append('static const struct xclass class_%s = { L"%s", NULL, NULL, 0, NULL, NULL, FALSE, NULL, NULL, &statics_%s };\n' % (
                    cc, c['name'], cid(st)))
        vec = []
        for s, name in sorted(self.vectors.items(), key=lambda x: x[1]):
            vec.append('static const struct vector_desc %s = { &IID_%s_view, &IID_%s_vector, &IID_%s_iterable, &IID_%s_iterator, %s };\n' % (
                name, name, name, name, name, 'TRUE' if s.startswith('rc(') or s.startswith('{') else 'FALSE'))
        out = ['/* Generated by scripts/xbox-live-gen.py from the %s Xbox LIVE SDK metadata (Microsoft.Xbox.winmd):\n'
               % {'phone': 'Windows Phone 8.0', 'early': 'early Windows 8'}.get(variant, 'Windows 8') +
               ' * do not edit, run the script again. */\n\n#include "private.h"\n\nWINE_DEFAULT_DEBUG_CHANNEL(xbox);\n\n',
               'static LONG64 next_token;\n\n']
        for n, g in sorted(self.guids.items()):
            a = uuid.UUID(g)
            f = a.fields
            b = a.bytes
            out.append('static const GUID %s = {0x%08x,0x%04x,0x%04x,{%s}};\n' % (
                n, f[0], f[1], f[2], ','.join('0x%02x' % x for x in b[8:])))
        out.append('\n')
        out += decls + ['\n'] + vec + ['\n']
        out += code + ['\n'] + tables
        out.append('\nconst struct xclass *const %s[] =\n{\n%%s    NULL\n};\n' % {'phone': 'xbox_phone_classes', 'early': 'xbox_early_classes'}.get(variant, 'xbox_classes') % ''.join(
            '    &class_%s,\n' % cid(c['name']) for c in classes))
        return ''.join(out)

    def slot_tables(self, cc, slots):
        kinds = ', '.join(self.slot_kind(t) for _, t in slots) or '0'
        names = ''.join('L"%s", ' % p for p, _ in slots)
        return 'static const BYTE kinds_%s[] = { %s };\nstatic const WCHAR *const names_%s[] = { %sNULL };\n' % (
            cc, kinds, cc, names)


def main():
    sys.stdout.write(Gen(sys.argv[1]).emit(sys.argv[2] if len(sys.argv) > 2 else None))


if __name__ == '__main__':
    main()
