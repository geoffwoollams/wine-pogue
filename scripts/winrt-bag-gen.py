#!/usr/bin/env python3
"""Generate WinRT classes as property bags (include/wine/winrt_bag.h) from Windows metadata.

Usage: winrt-bag-gen.py WINDOWS.WINMD[:MORE.WINMD...] PREFIX CLASS... > dlls/<dll>/<prefix>_gen.c
  CLASS   a full class name, or a namespace followed by ".*" for its classes
  -CLASS  leaves a class out (one the DLL implements by hand)
  --hand IInterface.Method=function   the DLL's function does that method: it takes the method's arguments after iface
  --default=Class.Property=value   a property's value in a new object, when it isn't zero (a number, true or false)
  --no-statics   leaves the classes' statics to the DLL (XAML's dependency properties, statics_gen.c)
  --channel=NAME   the debug channel (the prefix unless given)
  --query-hook=FUNC   HRESULT FUNC( IInspectable *object, REFIID iid, void **out ) answers the interfaces a class's
                      objects don't have (an IDependencyObject tear-off, say); object is not referenced
  --release-hook=FUNC   void FUNC( IInspectable *object ) is called as an object goes

For classes whose job is to do nothing on Wine (ETW logging: LoggingChannel, LoggingFields, ...), or to hold what the app
gives them. Every interface of a class is on its objects with the metadata's IIDs and vtable order, so 32-bit apps get
the exact stack layout. Properties keep what is set (factories set the ones their arguments are named after); events
keep no handler; methods do nothing and give back nothing: zero, FALSE, an empty string, a new object of a generated
class (one of these classes, or one implementing the interface returned), an asynchronous operation complete at once.
The output defines <PREFIX>_get_activation_factory( name, factory ) for the DLL's DllGetActivationFactory, and the
classes to register (in a comment at its end).
"""
import os, re, sys, uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from winmd2idl import Metadata, WinRT, MultiWinRT, Type, attr_string  # noqa: E402

PINTERFACE_NS = uuid.UUID('11f47ad5-7b73-42c0-abae-878b1e16adee')
PRIM = {'boolean': ('boolean', 1), 'WCHAR': ('WCHAR', 2), 'INT8': ('INT8', 1), 'BYTE': ('BYTE', 1),
        'INT16': ('INT16', 2), 'UINT16': ('UINT16', 2), 'INT32': ('INT32', 4), 'UINT32': ('UINT32', 4),
        'INT64': ('INT64', 8), 'UINT64': ('UINT64', 8), 'FLOAT': ('FLOAT', 4), 'DOUBLE': ('DOUBLE', 8),
        'GUID': ('GUID', 16), 'HRESULT': ('HRESULT', 4)}
PRIM_SIG = {'UINT32': 'u4', 'INT32': 'i4', 'UINT64': 'u8', 'INT64': 'i8', 'boolean': 'b1', 'DOUBLE': 'f8',
            'FLOAT': 'f4', 'HSTRING': 'string', 'GUID': 'g16', 'BYTE': 'u1', 'INT16': 'i2', 'UINT16': 'u2',
            'WCHAR': 'c2', 'INT8': 'i1', 'IInspectable': 'cinterface(IInspectable)',
            'HRESULT': 'struct(Windows.Foundation.HResult;i4)'}


def cid(name):
    return re.sub(r'\W', '_', name)


class Gen:
    def __init__(self, path, prefix, specs):
        self.w = MultiWinRT(path.split(os.pathsep))
        self.prefix = prefix
        self.classes = []
        self.hand = {}
        for s in [s for s in specs if s.startswith('--hand=')]:
            k, v = s[7:].split('=')
            self.hand[k] = v
        self.no_statics = '--no-statics' in specs
        self.channel = next((s[10:] for s in specs if s.startswith('--channel=')), None)
        self.query_hook = next((s[13:] for s in specs if s.startswith('--query-hook=')), None)
        self.release_hook = next((s[15:] for s in specs if s.startswith('--release-hook=')), None)
        self.defaults = {}
        for s in [s for s in specs if s.startswith('--default=')]:
            k, v = s[10:].split('=')
            cls, prop = k.rsplit('.', 1)
            self.defaults.setdefault(cls, []).append((prop, v))
        specs = [s for s in specs if not s.startswith(('--hand=', '--default=', '--channel=', '--query-hook=',
                                                       '--release-hook=')) and s != '--no-statics']
        drop = [s[1:] for s in specs if s.startswith('-')]
        for s in specs:
            if s.startswith('-'): continue
            if s.endswith('.*'):
                ns = s[:-1]
                for n, i in sorted(self.w.types.items()):
                    if n.startswith(ns) and '.' not in n[len(ns):] and self.w.kind(i) == 'runtimeclass':
                        self.classes.append(n)
            else:
                self.classes.append(s)
        self.classes = [c for c in self.classes if c not in drop]
        self.guids = {}
        self.structs = set()

    # ---- types
    def kind(self, t):
        if t.kind == 'prim':
            if t.name == 'HSTRING': return 'string'
            if t.name == 'IInspectable': return 'object'
            if t.name == 'void': return 'void'
            return 'prim'
        if t.kind == 'generic': return 'object'
        if t.kind == 'array': return 'array'
        if t.kind != 'named' or t.name not in self.w.types: return 'object'
        return {'enum': 'enum', 'struct': 'struct'}.get(self.w.kind(self.w.types[t.name]), 'object')

    def layout(self, t):
        k = self.kind(t)
        if k == 'prim': return PRIM[t.name][1], 4 if t.name == 'GUID' else PRIM[t.name][1]
        if k == 'enum': return 4, 4
        if k in ('string', 'object'): return 8, 8
        size, align = 0, 1
        for flags, name, ft, _ in self.w.fields(self.w.types[t.name]):
            if flags & 0x10: continue
            s, a = self.layout(ft)
            size = (size + a - 1) // a * a + s
            align = max(align, a)
        return (size + align - 1) // align * align, align

    def leaves(self, t):
        """the primitive types of a struct's fields, nested structs' included, in order"""
        k = self.kind(t)
        if k == 'prim': return [t.name]
        if k != 'struct': return ['other']
        out = []
        for flags, name, ft, _ in self.w.fields(self.w.types[t.name]):
            if flags & 0x10: continue
            out += self.leaves(ft)
        return out

    def ctype(self, t):
        k = self.kind(t)
        if k == 'prim': return PRIM[t.name][0]
        if k == 'enum': return 'INT32'
        if k == 'string': return 'HSTRING'
        if k == 'struct' and t.name == 'Windows.Foundation.EventRegistrationToken': return 'EventRegistrationToken'
        if k == 'struct':
            size, align = self.layout(t)
            # a struct of one to four floats (or doubles) only, such as Size, Point and Rect, is a homogeneous
            # floating-point aggregate: ARM and ARM64 pass it in floating-point registers, so it is typed as floats
            leaves = self.leaves(t)
            if 1 <= len(leaves) <= 4 and len(set(leaves)) == 1 and leaves[0] in ('FLOAT', 'DOUBLE'):
                name = 'bag_struct%s%d' % ('f' if leaves[0] == 'FLOAT' else 'd', len(leaves))
                self.structs.add(name)
                return name
            name = 'bag_struct%d_%d' % (size, align)
            self.structs.add(name)
            return name
        return 'IInspectable *'

    def default_iface(self, i):
        ifs = self.w.ifaces[i]
        for ifc, ii in ifs:
            if self.w.attr(ii, 'DefaultAttribute'): return self.w.typespec(ifc)
        return self.w.typespec(ifs[0][0]) if ifs else None

    def sig(self, t):
        if t.kind == 'prim': return PRIM_SIG.get(t.name)
        if t.kind == 'generic':
            i = self.w.types[t.name]
            return 'pinterface({%s};%s)' % (self.w.guid(i), ';'.join(self.sig(a) for a in t.args))
        n = t.name
        i = self.w.types[n]
        k = self.w.kind(i)
        if k == 'interface': return '{%s}' % self.w.guid(i)
        if k == 'delegate': return 'delegate({%s})' % self.w.guid(i)
        if k == 'enum':
            return 'enum(%s;%s)' % (n, 'u4' if self.w.type_attr(i, 'FlagsAttribute') else 'i4')
        if k == 'runtimeclass': return 'rc(%s;%s)' % (n, self.sig(self.default_iface(i)))
        if k == 'struct':
            return 'struct(%s;%s)' % (n, ';'.join(self.sig(f[2]) for f in self.w.fields(i) if not f[0] & 0x10))
        raise ValueError(n)

    def iid_of(self, t):
        """a C name for the IID of an interface or generic instance"""
        if t.kind == 'generic':
            g = str(uuid.uuid5(PINTERFACE_NS, self.sig(t)))
            name = 'IID_bag_p_' + g.replace('-', '_')
        else:
            g = self.w.guid(self.w.types[t.name])
            name = 'IID_bag_' + cid(t.name)
        self.guids[name] = g
        return name

    def class_ifaces(self, n):
        """the class's interfaces, its default first, then its base classes' (up to DependencyObject, not its own)"""
        out = []
        while n and n in self.w.types and n not in ('Windows.UI.Xaml.DependencyObject', 'System.Object'):
            i = self.w.types[n]
            ifs = self.w.ifaces[i]
            first = [ifc for ifc, ii in ifs if self.w.attr(ii, 'DefaultAttribute')]
            for ifc in first + [ifc for ifc, ii in ifs if ifc not in first]:
                t = self.w.typespec(ifc)
                if t.kind == 'named' and t.name in self.w.types and t.name not in [o.name for o in out]: out.append(t)
            n = self.w.base_name(i)
        return out

    def methods_of(self, t):
        return self.w.methods(self.w.types[t.name])

    # ---- what a method gives back by default
    COLLECTIONS = {'Windows.Foundation.Collections.IIterable`1': 'BAG_ITERABLE',
                   'Windows.Foundation.Collections.IVectorView`1': 'BAG_VECTOR_VIEW',
                   'Windows.Foundation.Collections.IVector`1': 'BAG_VECTOR',
                   'Windows.Foundation.Collections.IMapView`2': 'BAG_MAP_VIEW',
                   'Windows.Foundation.Collections.IMap`2': 'BAG_MAP'}

    def iid_of_sig(self, sig):
        g = str(uuid.uuid5(PINTERFACE_NS, sig))
        name = 'IID_bag_p_' + g.replace('-', '_')
        self.guids[name] = g
        return name

    def empty_collection(self, t):
        """an empty collection for a generic collection type, as Windows returns when there is nothing to list (only
        for elements and keys a 32-bit caller passes in one stack slot), or None"""
        kind = self.COLLECTIONS.get(t.name) if t.kind == 'generic' else None
        if not kind: return None
        for a in t.args:
            k = self.kind(a)
            if not (k in ('object', 'string', 'enum') or (k == 'prim' and self.layout(a)[0] <= 4)): return None
        args = ';'.join(self.sig(a) for a in t.args)
        if kind in ('BAG_MAP_VIEW', 'BAG_MAP'):
            args = 'pinterface({02b51929-c1c4-4a7e-8940-0312b5c18500};%s)' % args   # IKeyValuePair<K, V>
        iterable = self.iid_of_sig('pinterface({faa585ea-6214-4217-afda-7f46de5869b3};%s)' % args)
        return 'bag_empty_new( %s, &%s, &%s )' % (kind, self.iid_of(t), iterable)

    def default_object(self, t):
        """an expression for a new object of type t (an IInspectable *), or NULL"""
        empty = self.empty_collection(t)
        if empty: return empty
        if t.kind == 'named' and t.name in self.classes:
            return 'bag_new( &%s )' % self.cname(t.name)
        if t.kind == 'named' and t.name in self.w.types and self.w.kind(self.w.types[t.name]) == 'interface':
            for c in self.classes:
                if any(i.name == t.name for i in self.class_ifaces(c)):
                    return 'bag_new_as( &%s, &%s )' % (self.cname(c), self.iid_of(t))
        return 'NULL'

    def cname(self, n):
        return 'bag_class_' + cid(n)

    def method(self, fn, m, slots, target=None, iface_name=None):
        names = [s[0].lower() for s in slots]
        params = ['void *iface']
        for a, t, f in m['args']:
            a = a if a != 'value' or m['name'].startswith('put_') else 'value_in'
            if t.kind == 'byref': params.append('%s*%s' % (self.ctype(t.inner).rstrip() + ' ', a))
            elif t.kind == 'array': params.append('UINT32 %s_count, %s*%s' % (a, self.ctype(t.inner).rstrip() + ' ', a))
            else: params.append('%s %s' % (self.ctype(t), a))
        ret = m['ret']
        rk = self.kind(ret)
        if rk == 'array':
            params.append('UINT32 *value_count, %s**value' % (self.ctype(ret.inner).rstrip() + ' '))
        elif rk != 'void':
            params.append('%s*value' % (self.ctype(ret).rstrip() + ' '))
        args = [p.split()[-1].lstrip('*') for p in params[1:]]
        body, decls = [], []
        name = m['name']
        prop = name[4:] if name[:4] in ('get_', 'put_') else None
        short = (iface_name or '').rsplit('.', 1)[-1]
        # an overload by its overload name (CreateBadgeUpdaterForApplicationWithId), else by its name
        overload = attr_string(m['attrs']['OverloadAttribute'], 2)[0] if 'OverloadAttribute' in m['attrs'] else None
        hand = (overload and self.hand.get('%s.%s' % (short, overload))) or self.hand.get('%s.%s' % (short, name))
        if hand:
            decls.append('extern HRESULT %s( %s );' % (hand, ', '.join(params)))
            body.append('return %s( %s );' % (hand, ', '.join(['iface'] + args)))
        elif name.startswith('get_') and not m['args'] and prop.lower() in names:
            i = names.index(prop.lower())
            k = slots[i][1]
            body.append({'string': 'return bag_get_string( iface, %d, value );',
                         'object': 'return bag_get_object( iface, %d, (void **)value );'}.get(
                k, 'return bag_get_value( iface, %d, value, sizeof(*value) );') % i)
        elif name.startswith('put_') and len(m['args']) == 1 and prop.lower() in names:
            i = names.index(prop.lower())
            k = slots[i][1]
            a = args[0]
            body.append({'string': 'return bag_put_string( iface, %d, %s );' % (i, a),
                         'object': 'return bag_put_object( iface, %d, %s );' % (i, a)}.get(
                k, 'return bag_put_value( iface, %d, &%s, sizeof(%s) );' % (i, a, a)))
        elif name.startswith('add_') and len(m['args']) == 1:
            body.append('return bag_add_event( iface, (IUnknown *)%s, value );' % args[0])
        elif name.startswith('remove_') and len(m['args']) == 1:
            body.append('return S_OK;')
        elif target:
            # a factory method: a new object, with the properties its arguments are named after
            tslots = target[1]
            tnames = [s[0].lower() for s in tslots]
            decls.append('IInspectable *obj;')
            body.append('if (!(obj = bag_new( &%s ))) return E_OUTOFMEMORY;' % self.cname(target[0]))
            for (a, t, f), cname in zip(m['args'], args):
                if a.lower() not in tnames or t.kind in ('byref', 'array'): continue
                i = tnames.index(a.lower())
                k = tslots[i][1]
                if k == 'string': body.append('bag_put_string( obj, %d, %s );' % (i, cname))
                elif k == 'object': body.append('bag_put_object( obj, %d, (IInspectable *)%s );' % (i, cname))
                elif tslots[i][2] == self.layout(t)[0]: body.append('bag_put_value( obj, %d, &%s, sizeof(%s) );' % (i, cname, cname))
            if ret.kind == 'named' and ret.name != target[0]:
                body.append('hr = IInspectable_QueryInterface( obj, &%s, (void **)value );' % self.iid_of(ret))
                body.append('IInspectable_Release( obj );')
                body.append('return hr;')
                decls.append('HRESULT hr;')
            else:
                body.append('*value = obj;')
                body.append('return S_OK;')
        elif rk == 'void':
            body.append('return S_OK;')
        elif rk == 'array':
            body.append('*value_count = 0;')
            body.append('*value = NULL;')
            body.append('return S_OK;')
        elif rk == 'string':
            body.append('*value = NULL;')
            body.append('return S_OK;')
        elif rk in ('prim', 'enum', 'struct'):
            body.append('memset( value, 0, sizeof(*value) );')
            body.append('return S_OK;')
        elif ret.kind == 'named' and ret.name == 'Windows.Foundation.IAsyncAction':
            self.guids['IID_bag_IAsyncAction'] = '5a648006-843a-4da9-865b-9d26e5dfad7b'
            body.append('return bag_async_new( &IID_bag_IAsyncAction, BAG_RESULT_NONE, NULL, NULL, 0, (void **)value );')
        elif ret.kind == 'generic' and ret.name == 'Windows.Foundation.IAsyncOperation`1':
            res = ret.args[0]
            k = self.kind(res)
            iid = self.iid_of(ret)
            if k == 'object':
                body.append('return bag_async_new( &%s, BAG_RESULT_OBJECT, %s, NULL, 0, (void **)value );' % (
                    iid, self.default_object(res)))
            elif k == 'string':
                body.append('return bag_async_new( &%s, BAG_RESULT_STRING, NULL, NULL, 0, (void **)value );' % iid)
            else:
                size = self.layout(res)[0]
                decls.append('static const BYTE zero[%d];' % size)
                body.append('return bag_async_new( &%s, BAG_RESULT_VALUE, NULL, zero, %d, (void **)value );' % (iid, size))
        elif rk == 'object':
            body.append('*value = %s;' % self.default_object(ret))
            body.append('return S_OK;')
        return 'static HRESULT WINAPI %s( %s )\n{\n%s    TRACE( "iface %%p.\\n", iface );\n%s}\n' % (
            fn, ', '.join(params), ''.join('    %s\n' % d for d in decls), ''.join('    %s\n' % b for b in body))

    def slot_codes(self, ifaces, slots):
        """a letter for each slot's type, for markup to set it: b boolean, d DOUBLE, f FLOAT, i INT32 or an enum,
        q INT64, s a string, o an object, c a Color, x another struct"""
        types = {}
        for t in ifaces:
            for m in self.methods_of(t):
                if m['name'].startswith('get_') and not m['args']: types.setdefault(m['name'][4:].lower(), m['ret'])
        out = ''
        for name, kind, size, auto in slots:
            t = types.get(name.lower())
            k = self.kind(t) if t else 'object'
            if k == 'string': out += 's'
            elif k == 'object': out += 'o'
            elif k == 'enum': out += 'i'
            elif k == 'prim': out += {'boolean': 'b', 'DOUBLE': 'd', 'FLOAT': 'f', 'INT32': 'i', 'UINT32': 'i', 'INT64': 'q',
                                      'UINT64': 'q'}.get(t.name, 'x')
            elif k == 'struct' and t.name == 'Windows.UI.Color': out += 'c'
            else: out += 'x'
        return out

    def slots_of(self, ifaces):
        slots = []
        for t in ifaces:
            for m in self.methods_of(t):
                if m['name'].startswith('get_') and not m['args']:
                    p = m['name'][4:]
                    if p.lower() in [s[0].lower() for s in slots]: continue
                    k = self.kind(m['ret'])
                    kind = {'string': 'string', 'object': 'object'}.get(k, 'value')
                    size = self.layout(m['ret'])[0] if kind == 'value' else 0
                    auto = self.cname(m['ret'].name) if kind == 'object' and m['ret'].kind == 'named' and \
                        m['ret'].name in self.classes else None
                    slots.append((p, kind, size, auto))
        return slots

    def emit_class(self, key, name, ifaces, slots, ctor, factory, statics, target=None):
        out = []
        init = 'NULL'
        defaults = [] if target else self.defaults.get(name, []) + self.defaults.get(name.rsplit('.', 1)[1], [])
        if defaults:
            lines = []
            for prop, v in defaults:
                for i, (p, kind, size, auto) in enumerate(slots):
                    if p.lower() != prop.lower(): continue
                    val = {'true': '1', 'false': '0'}.get(v.lower(), v)
                    ctype = {1: 'boolean', 4: 'INT32', 8: 'DOUBLE'}[size] if '.' in val or size != 4 else 'INT32'
                    if size == 4 and '.' in val: ctype = 'FLOAT'
                    lines.append('    { %s v = %s; bag_put_value( obj, %d, &v, sizeof(v) ); }\n' % (ctype, val, i))
            out.append('static void bag_init_%s( IInspectable *obj )\n{\n%s}\n\n' % (key, ''.join(lines)))
            init = 'bag_init_%s' % key
        vtbls = []
        for t in ifaces:
            ic = cid(t.name)
            iid = self.iid_of(t)
            fns = []
            for m in self.methods_of(t):
                mname = m['name']
                if 'OverloadAttribute' in m['attrs']: mname = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
                fn = 'bag_%s_%s_%s' % (key, t.name.rsplit('.', 1)[1], mname)
                out.append(self.method(fn, m, slots, target, t.name))
                fns.append(fn)
            vt = 'bag_vtbl_%s_%s' % (key, ic)
            out.append('/* implements %s */\nstatic const void *const %s[] =\n{\n    BAG_HEAD,\n%s};\n\n' % (
                t.name, vt, ''.join('    %s,\n' % f for f in fns)))
            vtbls.append((iid, vt))
        out.append(
            'static const GUID *const bag_iids_%s[] = { %s };\n' % (key, ', '.join('&' + i for i, _ in vtbls) or 'NULL') +
            'static const void *const *const bag_vtbls_%s[] = { %s };\n' % (key, ', '.join(v for _, v in vtbls) or 'NULL') +
            'static const WCHAR *const bag_names_%s[] = { %sNULL };\n' % (key, ''.join('L"%s", ' % s[0] for s in slots)) +
            'static const BYTE bag_kinds_%s[] = { %s };\n' % (key, ', '.join(
                {'string': 'BAG_STRING', 'object': 'BAG_OBJECT'}.get(s[1], 'BAG_VALUE') for s in slots) or '0') +
            'static const struct bag_class *const bag_autos_%s[] = { %s };\n' % (key, ', '.join(
                '&' + s[3] if s[3] else 'NULL' for s in slots) or 'NULL') +
            'static const struct bag_class bag_class_%s = { L"%s", %d, bag_iids_%s, bag_vtbls_%s, %d, bag_names_%s, '
            'bag_kinds_%s, bag_autos_%s, %s, %s, %s, %s };\n\n' % (
                key, name, len(vtbls), key, key, len(slots), key, key, key, 'TRUE' if ctor else 'FALSE',
                '&bag_class_%s' % factory if factory else 'NULL', '&bag_class_%s' % statics if statics else 'NULL', init))
        return ''.join(out)

    def emit(self):
        w = self.w
        body, decls, entries, registered, codes = [], [], [], [], []
        for n in self.classes:
            i = w.types[n]
            key = cid(n)
            decls.append('static const struct bag_class bag_class_%s;\n' % key)
            ifaces = self.class_ifaces(n)
            slots = self.slots_of(ifaces)
            ctor, factories, statics = False, [], []
            for v in w.type_attr(i, 'ActivatableAttribute'):
                try:
                    f = attr_string(v, 2)[0]
                    if f in w.types and w.kind(w.types[f]) == 'interface': factories.append(Type('named', f))
                    else: ctor = True
                except Exception:
                    ctor = True
            for v in w.type_attr(i, 'StaticAttribute'):
                if not self.no_statics: statics.append(Type('named', attr_string(v, 2)[0]))
            fkey = skey = None
            if factories:
                fkey = key + '_factory'
                decls.append('static const struct bag_class bag_class_%s;\n' % fkey)
                body.append(self.emit_class(fkey, n, factories, [], False, None, None, target=(n, slots)))
            if statics:
                skey = key + '_statics'
                decls.append('static const struct bag_class bag_class_%s;\n' % skey)
                body.append(self.emit_class(skey, n, statics, self.slots_of(statics), False, None, None))
            body.append(self.emit_class(key, n, ifaces, slots, ctor, fkey, skey))
            entries.append('    &bag_class_%s,\n' % key)
            codes.append('    "%s",\n' % self.slot_codes(ifaces, slots))
            if ctor or factories or statics: registered.append(n)
        head = ['/* Generated by scripts/winrt-bag-gen.py from Windows metadata: do not edit, run the script again.\n'
                ' * %s */\n\n' % ' '.join(sys.argv[3:]),
                '#include <stdarg.h>\n#include "windef.h"\n#include "winbase.h"\n#define COBJMACROS\n'
                '#include "winstring.h"\n#include "activation.h"\n#include "roapi.h"\n'
                '#define WIDL_using_Windows_Foundation\n#include "windows.foundation.h"\n#include "wine/debug.h"\n']
        if self.query_hook:
            head.append('\nHRESULT %s( IInspectable *object, REFIID iid, void **out );\n#define BAG_QUERY_HOOK %s\n'
                        % (self.query_hook, self.query_hook))
        if self.release_hook:
            head.append('\nvoid %s( IInspectable *object );\n#define BAG_RELEASE_HOOK %s\n'
                        % (self.release_hook, self.release_hook))
        head.append('\n' if self.query_hook or self.release_hook else '')
        head.append('#include "wine/winrt_bag.h"\n\nWINE_DEFAULT_DEBUG_CHANNEL(%s);\n\n' % (self.channel or self.prefix))
        for s in sorted(self.structs):
            hfa = re.match(r'bag_struct([fd])(\d+)$', s)
            if hfa:
                head.append('typedef struct { %s v[%s]; } %s;\n' % ('FLOAT' if hfa.group(1) == 'f' else 'DOUBLE', hfa.group(2), s))
                continue
            size, align = map(int, re.match(r'bag_struct(\d+)_(\d+)', s).groups())
            elem = {1: 'BYTE', 2: 'UINT16', 4: 'UINT32', 8: 'UINT64'}[align]
            head.append('typedef struct { %s v[%d]; } %s;\n' % (elem, size // align, s))
        head.append('\n')
        for n, g in sorted(self.guids.items()):
            a = uuid.UUID(g)
            head.append('static const GUID %s = {0x%08x,0x%04x,0x%04x,{%s}};\n' % (
                n, a.fields[0], a.fields[1], a.fields[2], ','.join('0x%02x' % x for x in a.bytes[8:])))
        head.append('\n')
        head.append('/* a new object of a class, as one of its interfaces */\n'
                    'static inline IInspectable *bag_new_as( const struct bag_class *cls, const GUID *iid )\n{\n'
                    '    IInspectable *obj = bag_new( cls ), *ret = NULL;\n'
                    '    if (obj) { IInspectable_QueryInterface( obj, iid, (void **)&ret ); IInspectable_Release( obj ); }\n'
                    '    return ret;\n}\n\n')
        out = ''.join(head) + ''.join(decls) + '\n' + ''.join(body)
        out += 'static const struct bag_class *const bag_classes[] =\n{\n%s    NULL\n};\n\n' % ''.join(entries)
        out += '/* the type of each property slot (winrt-bag-gen.py slot_codes) */\nstatic const char *const bag_codes[] =\n{\n%s    NULL\n};\n\n' % ''.join(codes)
        out += ('HRESULT %s_get_activation_factory( const WCHAR *name, IActivationFactory **factory )\n{\n'
                '    return bag_get_activation_factory( bag_classes, name, factory );\n}\n\n' % self.prefix)
        out += ('/* for the DLL: a new object of a class by name, whether an object is one of these, and its properties by name */\n'
                'IInspectable *%(p)s_create( const WCHAR *name )\n{\n    UINT32 i;\n'
                '    for (i = 0; bag_classes[i]; i++) if (!wcscmp( bag_classes[i]->name, name )) return bag_new( bag_classes[i] );\n'
                '    return NULL;\n}\n\n'
                'BOOL %(p)s_is_ours( IInspectable *object )\n{\n    UINT32 i;\n'
                '    if (!object || (*(void ***)object)[0] != (void *)bag_QueryInterface) return FALSE;\n'
                '    for (i = 0; bag_classes[i]; i++) if (bag_from( object )->cls == bag_classes[i]) return TRUE;\n'
                '    return FALSE;\n}\n\n'
                '/* an asynchronous operation (IAsyncOperation<T> of IID iid) complete at once with object (taken) */\n'
                'HRESULT %(p)s_async_object( const GUID *iid, IInspectable *object, void **out )\n{\n'
                '    return bag_async_new( iid, BAG_RESULT_OBJECT, object, NULL, 0, out );\n}\n\n'
                '/* an IAsyncAction complete at once */\n'
                'HRESULT %(p)s_async_action( void **out )\n{\n'
                '    static const GUID iid = {0x5a648006,0x843a,0x4da9,{0x86,0x5b,0x9d,0x26,0xe5,0xdf,0xad,0x7b}};\n'
                '    return bag_async_new( &iid, BAG_RESULT_NONE, NULL, NULL, 0, out );\n}\n\n'
                'BOOL %(p)s_set_value( IInspectable *object, const WCHAR *name, const void *value, size_t size )\n{\n'
                '    int i = %(p)s_is_ours( object ) ? bag_slot( bag_from( object )->cls, name ) : -1;\n'
                '    if (i < 0 || bag_from( object )->cls->kinds[i] != BAG_VALUE) return FALSE;\n'
                '    bag_put_value( object, i, value, size );\n    return TRUE;\n}\n\n'
                'BOOL %(p)s_set_object( IInspectable *object, const WCHAR *name, IInspectable *value )\n{\n'
                '    int i = %(p)s_is_ours( object ) ? bag_slot( bag_from( object )->cls, name ) : -1;\n'
                '    if (i < 0 || bag_from( object )->cls->kinds[i] != BAG_OBJECT) return FALSE;\n'
                '    bag_put_object( object, i, value );\n    return TRUE;\n}\n\n'
                'BOOL %(p)s_set_string( IInspectable *object, const WCHAR *name, HSTRING value )\n{\n'
                '    int i = %(p)s_is_ours( object ) ? bag_slot( bag_from( object )->cls, name ) : -1;\n'
                '    if (i < 0 || bag_from( object )->cls->kinds[i] != BAG_STRING) return FALSE;\n'
                '    bag_put_string( object, i, value );\n    return TRUE;\n}\n\n'
                'BOOL %(p)s_get_value( IInspectable *object, const WCHAR *name, void *value, size_t size )\n{\n'
                '    int i = %(p)s_is_ours( object ) ? bag_slot( bag_from( object )->cls, name ) : -1;\n'
                '    if (i < 0 || bag_from( object )->cls->kinds[i] != BAG_VALUE) return FALSE;\n'
                '    bag_get_value( object, i, value, size );\n    return TRUE;\n}\n\n' % {'p': self.prefix})
        out += ('BOOL %(p)s_get_object( IInspectable *object, const WCHAR *name, IInspectable **value )\n{\n'
                '    int i = %(p)s_is_ours( object ) ? bag_slot( bag_from( object )->cls, name ) : -1;\n'
                '    if (i < 0 || bag_from( object )->cls->kinds[i] != BAG_OBJECT) return FALSE;\n'
                '    bag_get_object( object, i, (void **)value );\n    return TRUE;\n}\n\n'
                'BOOL %(p)s_get_string( IInspectable *object, const WCHAR *name, HSTRING *value )\n{\n'
                '    int i = %(p)s_is_ours( object ) ? bag_slot( bag_from( object )->cls, name ) : -1;\n'
                '    if (i < 0 || bag_from( object )->cls->kinds[i] != BAG_STRING) return FALSE;\n'
                '    bag_get_string( object, i, value );\n    return TRUE;\n}\n\n'
                '/* markup\'s value for a property: text (strings, booleans, numbers, "#AARRGGBB" colours), a number or an object */\n'
                'BOOL %(p)s_set_markup( IInspectable *object, const WCHAR *name, const WCHAR *str, const double *number,\n'
                '                       IInspectable *value )\n{\n'
                '    const struct bag_class *cls;\n    UINT32 c;\n    double d;\n    int i;\n\n'
                '    if (!%(p)s_is_ours( object )) return FALSE;\n'
                '    cls = bag_from( object )->cls;\n'
                '    if ((i = bag_slot( cls, name )) < 0) return FALSE;\n'
                '    for (c = 0; bag_classes[c] && bag_classes[c] != cls; c++);\n'
                '    if (!bag_classes[c]) return FALSE;\n'
                '    d = number ? *number : str ? wcstod( str, NULL ) : 0;\n'
                '    switch (bag_codes[c][i])\n    {\n'
                '    case \'s\':\n    {\n        HSTRING h = NULL;\n        if (!str) return FALSE;\n'
                '        WindowsCreateString( str, wcslen( str ), &h );\n        bag_put_string( object, i, h );\n'
                '        WindowsDeleteString( h );\n        return TRUE;\n    }\n'
                '    case \'o\': if (!value && str) return FALSE; bag_put_object( object, i, value ); return TRUE;\n'
                '    case \'b\': { boolean b = str ? !wcsicmp( str, L"True" ) : d != 0; bag_put_value( object, i, &b, sizeof(b) ); return TRUE; }\n'
                '    case \'d\': if (!number && !str) return FALSE; bag_put_value( object, i, &d, sizeof(d) ); return TRUE;\n'
                '    case \'f\': { FLOAT f = d; if (!number && !str) return FALSE; bag_put_value( object, i, &f, sizeof(f) ); return TRUE; }\n'
                '    case \'i\': { INT32 n = d; if (!number && !(str && (iswdigit( *str ) || *str == \'-\'))) return FALSE;\n'
                '                bag_put_value( object, i, &n, sizeof(n) ); return TRUE; }\n'
                '    case \'q\': { INT64 n = d; if (!number && !str) return FALSE; bag_put_value( object, i, &n, sizeof(n) ); return TRUE; }\n'
                '    case \'c\':\n    {\n        UINT32 argb;\n        BYTE rgba[4];\n        if (!str || *str != \'#\') return FALSE;\n'
                '        argb = wcstoul( str + 1, NULL, 16 );\n        if (wcslen( str ) == 7) argb |= 0xff000000;\n'
                '        rgba[0] = argb >> 24; rgba[1] = argb >> 16; rgba[2] = argb >> 8; rgba[3] = argb;\n'
                '        bag_put_value( object, i, rgba, sizeof(rgba) );\n        return TRUE;\n    }\n'
                '    }\n    return FALSE;\n}\n\n' % {'p': self.prefix})
        out += '/* classes to register:\n%s */\n' % ''.join(' *   %s\n' % n for n in registered)
        return out


if __name__ == '__main__':
    if len(sys.argv) < 4: sys.exit(__doc__)
    sys.stdout.write(Gen(sys.argv[1], sys.argv[2], sys.argv[3:]).emit())
