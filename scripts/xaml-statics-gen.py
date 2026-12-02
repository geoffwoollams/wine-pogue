#!/usr/bin/env python3
"""Generate dlls/windows.ui.xaml/statics_gen.c: the static interfaces of Windows.UI.Xaml classes that are made only of
dependency property getters and attached property accessors, from Windows metadata.

Usage: xaml-statics-gen.py WINDOWS.WINMD WINE_SOURCE_DIR > statics_gen.c

Every <Class>Statics interface of a Windows.UI.Xaml.* class that no vtable in the tree implements yet is generated:
  get_<Name>Property        the built-in DependencyProperty <Class>.<Name> (dp_builtin), which DependencyObject's
                            GetValue/SetValue and the markup engine use;
  Get<Name>(target, value)  an attached property's value: what the markup engine has for <Class>.<Name> or, for one it
  Set<Name>(target, value)  doesn't know, what the app set (dp_attached), boxed as a PropertyValue;
anything else returns E_NOTIMPL. xaml_generated_statics() adds them to a class's activation factory (main.c), and the
script's --classes output lists the classes to register in classes.idl that have no factory yet.
Run it again when an interface gets its own implementation elsewhere: it is then left out.
"""
import importlib.util, os, re, sys, collections

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from winmd2idl import Metadata, WinRT, attr_string   # noqa: E402

spec = importlib.util.spec_from_file_location('cov', os.path.join(HERE, 'winrt-coverage.py'))
cov = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cov)

C_PRIM = {'boolean': 'boolean', 'WCHAR': 'WCHAR', 'INT8': 'INT8', 'BYTE': 'BYTE', 'INT16': 'INT16', 'UINT16': 'UINT16',
          'INT32': 'INT32', 'UINT32': 'UINT32', 'INT64': 'INT64', 'UINT64': 'UINT64', 'FLOAT': 'FLOAT', 'DOUBLE': 'DOUBLE',
          'HSTRING': 'HSTRING', 'GUID': 'GUID', 'HRESULT': 'HRESULT', 'IInspectable': 'IInspectable *'}
# value types an attached accessor can box and unbox (the PropertyValue kinds), by C type
BOXABLE = {'boolean': 'Boolean', 'INT32': 'Int32', 'UINT32': 'UInt32', 'INT64': 'Int64', 'UINT64': 'UInt64',
           'DOUBLE': 'Double', 'FLOAT': 'Single', 'HSTRING': 'String', 'gen_TimeSpan': 'TimeSpan',
           'gen_Point': 'Point', 'gen_Size': 'Size', 'gen_Rect': 'Rect', 'WCHAR': 'Char16', 'BYTE': 'UInt8',
           'INT16': 'Int16', 'UINT16': 'UInt16'}


class Gen:
    def __init__(self, winmd, tree):
        self.w = WinRT(Metadata(winmd))
        known = cov.known_interfaces(winmd)
        own = os.path.join(tree, 'dlls', 'windows.ui.xaml', 'statics_gen.c')   # left out: it is what is being made
        if os.path.exists(own): os.rename(own, own + '.old')
        try: self.have_vtable = set(cov.scan(tree, known))   # interfaces with a vtable somewhere (even all stubs)
        finally:
            if os.path.exists(own + '.old'): os.rename(own + '.old', own)
        self.registered = set()
        for root, _, files in os.walk(os.path.join(tree, 'dlls')):
            if 'classes.idl' in files:
                text = open(os.path.join(root, 'classes.idl')).read()
                ns_stack = []
                for m in re.finditer(r'namespace\s+([\w.]+)\s*\{|runtimeclass\s+(\w+)\s*;|\}', text):
                    if m.group(1): ns_stack.append(m.group(1))
                    elif m.group(2) and ns_stack: self.registered.add(ns_stack[-1] + '.' + m.group(2))
                    elif m.group(0) == '}' and ns_stack: ns_stack.pop()
        self.structs = collections.OrderedDict()   # full name -> C name
        self.guids = collections.OrderedDict()     # C name -> guid string
        self.short_used = collections.Counter()

    # ---- types
    def kind_of(self, name):
        return self.w.kind(self.w.types[name]) if name in self.w.types else None

    def struct_c(self, name):
        if name == 'Windows.Foundation.TimeSpan': c = 'gen_TimeSpan'
        else: c = 'gen_' + name.rsplit('.', 1)[1]
        if name not in self.structs:
            idx = self.w.types[name]
            for _, _, t, _ in self.w.fields(idx):
                if t.kind == 'named' and self.kind_of(t.name) == 'struct': self.struct_c(t.name)
            self.structs[name] = c
        return c

    def ctype(self, t):
        if t.kind == 'prim': return C_PRIM[t.name]
        if t.kind == 'generic': return 'IInspectable *'
        if t.kind == 'named':
            k = self.kind_of(t.name)
            if k == 'enum': return 'INT32' if not self.enum_unsigned(t.name) else 'UINT32'
            if k == 'struct': return self.struct_c(t.name)
            if t.name == 'Windows.UI.Xaml.Interop.TypeName': return 'gen_TypeName'
            return 'IInspectable *'
        raise ValueError(t.kind)

    def enum_unsigned(self, name):
        idx = self.w.types[name]
        for flags, fname, t, _ in self.w.fields(idx):
            if fname == 'value__': return t.kind == 'prim' and t.name == 'UINT32'
        return False

    def iface_iid(self, t):
        """C name of the IID to QueryInterface a value of type t to, or None for IInspectable."""
        if t.kind == 'prim' and t.name == 'IInspectable': return None
        if t.kind != 'named' or t.name not in self.w.types: return None
        idx = self.w.types[t.name]
        k = self.w.kind(idx)
        if k == 'runtimeclass':
            for iface, ii in self.w.ifaces[idx]:
                if self.w.attr(ii, 'DefaultAttribute'):
                    d = self.w.typespec(iface)
                    if d.kind != 'named': return None
                    return self.iface_iid(d)
            return None
        if k != 'interface': return None
        g = self.w.guid(idx)
        if not g: return None
        c = 'gen_IID_' + t.name.replace('.', '_')
        self.guids[c] = g
        return c

    # ---- one interface
    def params(self, m):
        """C parameter list (after the interface pointer) and argument kinds, or None if it can't be expressed."""
        ps = []
        for pn, t, pf in m['args']:
            pn = 'p_' + pn
            if t.kind == 'array':
                ps.append('UINT32 %s_size' % pn)
                ps.append('void *%s' % pn)
            elif t.kind == 'byref' and t.inner.kind == 'array':
                ps.append('UINT32 *%s_size' % pn)
                ps.append('void **%s' % pn)
            elif t.kind == 'byref':
                ps.append('%s *%s' % (self.ctype(t.inner), pn))
            else:
                ps.append('%s %s' % (self.ctype(t), pn))
        r = m['ret']
        if r.kind == 'array':
            ps.append('UINT32 *result_size')
            ps.append('void **result')
        elif not (r.kind == 'prim' and r.name == 'void'):
            ps.append('%s *result' % self.ctype(r))
        return ps

    def method(self, cls_short, iface_short, m, names):
        name = m['name']
        if 'OverloadAttribute' in m['attrs']: name = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
        fn = 'gen_%s_%s' % (iface_short, name)
        ps = self.params(m)
        sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, ''.join(', ' + p for p in ps))
        r = m['ret']
        args = m['args']
        dp_type = r.kind == 'named' and r.name == 'Windows.UI.Xaml.DependencyProperty'
        mm = re.match(r'^get_(\w+)Property$', m['name'])
        if mm and not args and dp_type:
            return fn, True, 'GEN_DP( %s, %s, %s )\n' % (fn, cls_short, mm.group(1))
        mm = re.match(r'^Get(\w+)$', m['name'])
        if mm and len(args) == 1 and args[0][1].kind in ('named',) and self.kind_of(args[0][1].name) in ('runtimeclass', 'interface') \
                and not (r.kind == 'prim' and r.name == 'void') and ('get_%sProperty' % mm.group(1)) in names:
            ct = self.ctype(r)
            tgt = 'p_' + args[0][0]
            if ct == 'IInspectable *':
                iid = self.iface_iid(r)
                body = ('    IInspectable *value;\n    HRESULT hr;\n\n'
                        '    TRACE( "iface %%p, target %%p, result %%p\\n", iface, %s, result );\n'
                        '    if (!result) return E_POINTER;\n    *result = NULL;\n'
                        '    if (FAILED(hr = gen_get( %s, L"%s", L"%s", &value )) || !value) return hr;\n'
                        '    hr = %s;\n    IInspectable_Release( value );\n    return hr;\n') % (
                    tgt, tgt, cls_short, mm.group(1),
                    'IInspectable_QueryInterface( value, &%s, (void **)result )' % iid if iid else
                    '(*result = value, IInspectable_AddRef( value ), S_OK)')
                return fn, True, '%s\n{\n%s}\n' % (sig, body)
            if ct in BOXABLE or ct in ('INT32', 'UINT32'):
                kind = BOXABLE.get(ct, 'Int32' if ct == 'INT32' else 'UInt32')
                body = ('    IInspectable *value;\n    HRESULT hr;\n\n'
                        '    TRACE( "iface %%p, target %%p, result %%p\\n", iface, %s, result );\n'
                        '    if (!result) return E_POINTER;\n    memset( result, 0, sizeof(*result) );\n'
                        '    if (FAILED(hr = gen_get( %s, L"%s", L"%s", &value )) || !value) return hr;\n'
                        '    hr = gen_unbox_%s( value, result );\n    IInspectable_Release( value );\n    return hr;\n') % (
                    tgt, tgt, cls_short, mm.group(1), kind)
                return fn, True, '%s\n{\n%s}\n' % (sig, body)
        mm = re.match(r'^Set(\w+)$', m['name'])
        if mm and len(args) == 2 and args[0][1].kind == 'named' and self.kind_of(args[0][1].name) in ('runtimeclass', 'interface') \
                and r.kind == 'prim' and r.name == 'void' and ('get_%sProperty' % mm.group(1)) in names:
            ct = self.ctype(args[1][1])
            tgt, val = 'p_' + args[0][0], 'p_' + args[1][0]
            if ct == 'IInspectable *':
                body = ('    TRACE( "iface %%p, target %%p, value %%p\\n", iface, %s, %s );\n'
                        '    return gen_set( %s, L"%s", L"%s", (IInspectable *)%s );\n') % (tgt, val, tgt, cls_short, mm.group(1), val)
                return fn, True, '%s\n{\n%s}\n' % (sig, body)
            if ct in BOXABLE or ct in ('INT32', 'UINT32'):
                kind = BOXABLE.get(ct, 'Int32' if ct == 'INT32' else 'UInt32')
                body = ('    IInspectable *value;\n    HRESULT hr;\n\n'
                        '    TRACE( "iface %%p, target %%p\\n", iface, %s );\n'
                        '    if (FAILED(hr = gen_box_%s( %s, &value ))) return hr;\n'
                        '    hr = gen_set( %s, L"%s", L"%s", value );\n    IInspectable_Release( value );\n    return hr;\n') % (
                    tgt, kind, val, tgt, cls_short, mm.group(1))
                return fn, True, '%s\n{\n%s}\n' % (sig, body)
        return fn, False, '%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig

    def run(self):
        classes = []   # (class full name, [(iface full, short, [fn])])
        bodies = []
        for full, idx in sorted(self.w.types.items()):
            if not full.startswith('Windows.UI.Xaml.') or self.w.kind(idx) != 'runtimeclass': continue
            statics = []
            for v in self.w.attr((0x02, idx + 1), 'StaticAttribute'):
                s, _ = attr_string(v, 2)
                if s and s in self.w.types and self.w.kind(self.w.types[s]) == 'interface': statics.append(s)
            entries = []
            for s in statics:
                if s in self.have_vtable or '`' in s: continue
                ms = self.w.methods(self.w.types[s])
                if not ms: continue
                names = {m['name'] for m in ms}
                short = s.rsplit('.', 1)[1]
                self.short_used[short] += 1
                cname = short if self.short_used[short] == 1 else '%s_%d' % (short, self.short_used[short])
                fns, real = [], 0
                for m in ms:
                    fn, ok, body = self.method(full.rsplit('.', 1)[1], cname, m, names)
                    fns.append(fn)
                    bodies.append(body)
                    real += ok
                if not real: continue
                self.guids['IID_' + cname] = self.w.guid(self.w.types[s])
                entries.append((s, cname, fns))
            if entries: classes.append((full, entries))
        return classes, bodies

    def struct_defs(self):
        out = []
        for name, c in self.structs.items():
            if c in ('gen_TimeSpan',): continue
            fields = [(fn, self.ctype(t)) for flags, fn, t, _ in self.w.fields(self.w.types[name]) if not flags & 0x10]
            out.append('typedef struct %s\n{\n%s} %s;\n' % (c, ''.join('    %s %s;\n' % (t, f) for f, t in fields), c))
        return '\n'.join(out)


def guid_c(name, g):
    a = g.split('-')
    b = a[3] + a[4]
    return 'static const GUID %s = {0x%s,0x%s,0x%s,{%s}};' % (
        name, a[0], a[1], a[2], ','.join('0x' + b[i:i + 2] for i in range(0, 16, 2)))


HEADER = r'''/* Generated by scripts/xaml-statics-gen.py from Windows metadata: do not edit, run the script again.
 *
 * The static interfaces of Windows.UI.Xaml classes that hold their dependency properties: get_<Name>Property is the
 * built-in property <Class>.<Name>, the one DependencyObject.GetValue/SetValue and the markup engine use, and an
 * attached property's Get<Name>/Set<Name> read and write its value on the target, boxed as a PropertyValue.
 *
 * This library is free software; you can redistribute it and/or
 * modify it under the terms of the GNU Lesser General Public
 * License as published by the Free Software Foundation; either
 * version 2.1 of the License, or (at your option) any later version.
 *
 * This library is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
 * Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public
 * License along with this library; if not, write to the Free Software
 * Foundation, Inc., 51 Franklin St, Fifth Floor, Boston, MA 02110-1301, USA
 */

#include "private.h"

WINE_DEFAULT_DEBUG_CHANNEL(xaml);

typedef struct { INT64 Duration; } gen_TimeSpan;
'''

RUNTIME = r'''
/* ---- the values ---- */

static HRESULT gen_dp( const WCHAR *owner, const WCHAR *name, void **result )
{
    IDependencyProperty *dp;

    if (!result) return E_POINTER;
    if (!(dp = dp_builtin( owner, name ))) return E_OUTOFMEMORY;
    IDependencyProperty_AddRef( dp );
    *result = dp;
    return S_OK;
}

static IDependencyObject *gen_key( IInspectable *target )
{
    IDependencyObject *key;
    if (!target || FAILED(IInspectable_QueryInterface( target, &IID_IDependencyObject, (void **)&key ))) return NULL;
    return key;
}

static WCHAR *gen_attached_owner( const WCHAR *owner, WCHAR *buf, SIZE_T len )
{
    swprintf( buf, len, L"wine.generated.%s", owner );
    return buf;
}

/* the markup engine's value of the attached property or, for one it doesn't keep, what the app set */
static HRESULT gen_get( IInspectable *target, const WCHAR *owner, const WCHAR *name, IInspectable **value )
{
    IDependencyObject *key;
    IDependencyProperty *dp;
    WCHAR buf[128];
    HRESULT hr;

    *value = NULL;
    if (!(key = gen_key( target ))) return E_INVALIDARG;
    if (!(dp = dp_builtin( owner, name ))) hr = E_OUTOFMEMORY;
    else hr = dp_get_value( key, dp, value );
    if (SUCCEEDED(hr) && !*value && (dp = dp_attached( gen_attached_owner( owner, buf, ARRAY_SIZE(buf) ), name, NULL )))
        hr = dp_get_value( key, dp, value );
    IDependencyObject_Release( key );
    return hr;
}

static HRESULT gen_set( IInspectable *target, const WCHAR *owner, const WCHAR *name, IInspectable *value )
{
    IDependencyObject *key;
    IDependencyProperty *dp;
    WCHAR buf[128];
    HRESULT hr = E_OUTOFMEMORY;

    if (!(key = gen_key( target ))) return E_INVALIDARG;
    if ((dp = dp_builtin( owner, name ))) hr = dp_set_value( key, dp, value );
    if (SUCCEEDED(hr) && (dp = dp_attached( gen_attached_owner( owner, buf, ARRAY_SIZE(buf) ), name, NULL )))
        hr = dp_set_value( key, dp, value );
    IDependencyObject_Release( key );
    return hr;
}

static IPropertyValueStatics *gen_property_values(void)
{
    static IPropertyValueStatics *statics;
    IPropertyValueStatics *value;
    HSTRING name;

    if (statics) return statics;
    if (FAILED(WindowsCreateString( L"Windows.Foundation.PropertyValue", 32, &name ))) return NULL;
    if (SUCCEEDED(RoGetActivationFactory( name, &IID_IPropertyValueStatics, (void **)&value )) &&
        InterlockedCompareExchangePointer( (void **)&statics, value, NULL ))
        IPropertyValueStatics_Release( value );
    WindowsDeleteString( name );
    return statics;
}

#define GEN_BOX( kind, type ) \
    static HRESULT gen_box_##kind( type value, IInspectable **out ) \
    { \
        IPropertyValueStatics *statics = gen_property_values(); \
        if (!statics) return E_FAIL; \
        return IPropertyValueStatics_Create##kind( statics, value, out ); \
    } \
    static HRESULT gen_unbox_##kind( IInspectable *object, type *value ) \
    { \
        IPropertyValue *property; \
        HRESULT hr; \
        if (FAILED(IInspectable_QueryInterface( object, &IID_IPropertyValue, (void **)&property ))) return S_OK; \
        if (FAILED(hr = IPropertyValue_Get##kind( property, value ))) WARN( "not a " #kind ": %#lx\n", hr ); \
        IPropertyValue_Release( property ); \
        return S_OK; \
    }

#define GEN_BOX_STRUCT( kind, type, real ) \
    static HRESULT gen_box_##kind( type value, IInspectable **out ) \
    { \
        IPropertyValueStatics *statics = gen_property_values(); \
        if (!statics) return E_FAIL; \
        return IPropertyValueStatics_Create##kind( statics, *(real *)&value, out ); \
    } \
    static HRESULT gen_unbox_##kind( IInspectable *object, type *value ) \
    { \
        IPropertyValue *property; \
        HRESULT hr; \
        if (FAILED(IInspectable_QueryInterface( object, &IID_IPropertyValue, (void **)&property ))) return S_OK; \
        if (FAILED(hr = IPropertyValue_Get##kind( property, (real *)value ))) WARN( "not a " #kind ": %#lx\n", hr ); \
        IPropertyValue_Release( property ); \
        return S_OK; \
    }

'''

FACTORY = r'''
/* ---- the interfaces, on a wrapper of the class's activation factory ---- */

struct gen_iface
{
    void **vtbl;
    struct gen_factory *outer;
};

struct gen_factory
{
    IActivationFactory IActivationFactory_iface;
    IActivationFactory *inner;
    const struct gen_class *cls;
    struct gen_iface ifaces[GEN_MAX_IFACES];
};

static inline struct gen_factory *gen_factory_from_IActivationFactory( IActivationFactory *iface )
{
    return CONTAINING_RECORD( iface, struct gen_factory, IActivationFactory_iface );
}

static HRESULT WINAPI gen_factory_QueryInterface( IActivationFactory *iface, REFIID iid, void **out )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    UINT i;

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, &IID_IActivationFactory ))
    {
        *out = &impl->IActivationFactory_iface;
        return S_OK;
    }
    for (i = 0; i < impl->cls->count; i++)
    {
        if (!IsEqualGUID( iid, impl->cls->ifaces[i].iid )) continue;
        *out = &impl->ifaces[i];
        return S_OK;
    }
    if (impl->inner) return IActivationFactory_QueryInterface( impl->inner, iid, out );
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG WINAPI gen_factory_AddRef( IActivationFactory *iface ) { return 2; }
static ULONG WINAPI gen_factory_Release( IActivationFactory *iface ) { return 1; }

static HRESULT WINAPI gen_factory_GetIids( IActivationFactory *iface, ULONG *count, IID **iids )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    if (impl->inner) return IActivationFactory_GetIids( impl->inner, count, iids );
    return E_NOTIMPL;
}

static HRESULT WINAPI gen_factory_GetRuntimeClassName( IActivationFactory *iface, HSTRING *name )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    return WindowsCreateString( impl->cls->name, wcslen( impl->cls->name ), name );
}

static HRESULT WINAPI gen_factory_GetTrustLevel( IActivationFactory *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

static HRESULT WINAPI gen_factory_ActivateInstance( IActivationFactory *iface, IInspectable **instance )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    if (impl->inner) return IActivationFactory_ActivateInstance( impl->inner, instance );
    *instance = NULL;
    return E_NOTIMPL;
}

static const IActivationFactoryVtbl gen_factory_vtbl =
{
    gen_factory_QueryInterface, gen_factory_AddRef, gen_factory_Release, gen_factory_GetIids,
    gen_factory_GetRuntimeClassName, gen_factory_GetTrustLevel, gen_factory_ActivateInstance,
};

static HRESULT WINAPI gen_QueryInterface( void *iface, REFIID iid, void **out )
{
    struct gen_iface *impl = iface;
    return gen_factory_QueryInterface( &impl->outer->IActivationFactory_iface, iid, out );
}

static ULONG WINAPI gen_AddRef( void *iface ) { return 2; }
static ULONG WINAPI gen_Release( void *iface ) { return 1; }

static HRESULT WINAPI gen_GetIids( void *iface, ULONG *count, IID **iids )
{
    struct gen_iface *impl = iface;
    return gen_factory_GetIids( &impl->outer->IActivationFactory_iface, count, iids );
}

static HRESULT WINAPI gen_GetRuntimeClassName( void *iface, HSTRING *name )
{
    struct gen_iface *impl = iface;
    return gen_factory_GetRuntimeClassName( &impl->outer->IActivationFactory_iface, name );
}

static HRESULT WINAPI gen_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

#define GEN_DP( fn, owner, name ) \
    static HRESULT WINAPI fn( void *iface, void **result ) \
    { \
        TRACE( "iface %p, result %p\n", iface, result ); \
        return gen_dp( L ## #owner, L ## #name, result ); \
    }

#define GEN_IINSPECTABLE (void *)gen_QueryInterface, (void *)gen_AddRef, (void *)gen_Release, (void *)gen_GetIids, (void *)gen_GetRuntimeClassName, (void *)gen_GetTrustLevel
'''

TAIL = r'''
static int __cdecl gen_class_cmp( const void *a, const void *b )
{
    return wcscmp( a, ((const struct gen_class *)b)->name );
}

/* the activation factory of a class, with its generated static interfaces added to inner's (inner may be NULL);
 * returns the class's factory, or inner unchanged for a class without any */
IActivationFactory *xaml_generated_statics( const WCHAR *class_name, IActivationFactory *inner )
{
    static struct gen_factory *factories[ARRAY_SIZE(gen_classes)];
    const struct gen_class *cls;
    struct gen_factory *impl;
    UINT i, index;

    if (!(cls = bsearch( class_name, gen_classes, ARRAY_SIZE(gen_classes), sizeof(*cls), gen_class_cmp ))) return inner;
    index = cls - gen_classes;
    if ((impl = factories[index])) return &impl->IActivationFactory_iface;
    if (!(impl = calloc( 1, sizeof(*impl) ))) return inner;
    impl->IActivationFactory_iface.lpVtbl = &gen_factory_vtbl;
    impl->inner = inner;   /* the built-in factories are never released */
    impl->cls = cls;
    for (i = 0; i < cls->count; i++)
    {
        impl->ifaces[i].vtbl = cls->ifaces[i].vtbl;
        impl->ifaces[i].outer = impl;
    }
    if (InterlockedCompareExchangePointer( (void **)&factories[index], impl, NULL ))
    {
        free( impl );
        impl = factories[index];
    }
    TRACE( "%s: %u generated static interfaces\n", debugstr_w(class_name), cls->count );
    return &impl->IActivationFactory_iface;
}
'''


def main():
    if len(sys.argv) < 3: sys.exit(__doc__)
    g = Gen(sys.argv[1], sys.argv[2])
    classes, bodies = g.run()
    if '--classes' in sys.argv:
        for full, _ in classes:
            if full not in g.registered: print(full)
        return
    maxif = max(len(e) for _, e in classes)
    out = [HEADER]
    out.append(g.struct_defs())
    out.append('')
    for name, guid in g.guids.items():
        if name.startswith('IID_'): out.append('#undef %s' % name)   # the header's short name for its own IID
        out.append(guid_c(name, guid))
    out.append(RUNTIME)
    used_kinds = set(re.findall(r'gen_(?:un)?box_(\w+)\(', ''.join(bodies)))
    for kind, ct in sorted({(BOXABLE.get(c), c) for c in BOXABLE}):
        if kind not in used_kinds: continue
        if ct in ('gen_Point', 'gen_Size', 'gen_Rect', 'gen_TimeSpan'):
            real = {'gen_Point': 'Point', 'gen_Size': 'Size', 'gen_Rect': 'Rect', 'gen_TimeSpan': 'TimeSpan'}[ct]
            out.append('GEN_BOX_STRUCT( %s, %s, %s )' % (kind, ct, real))
        else:
            out.append('GEN_BOX( %s, %s )' % (kind, ct))
    out.append('')
    out.append('#define GEN_MAX_IFACES %d' % maxif)
    out.append('\nstruct gen_class\n{\n    const WCHAR *name;\n    UINT count;\n    struct { const GUID *iid; void **vtbl; } ifaces[GEN_MAX_IFACES];\n};')
    out.append(FACTORY)
    out.append('/* ---- the methods ---- */\n')
    out.extend(bodies)
    for full, entries in classes:
        for s, cname, fns in entries:
            out.append('static void *gen_%s_vtbl[] =\n{\n    GEN_IINSPECTABLE,\n%s\n};\n' % (
                cname, ',\n'.join('    (void *)%s' % f for f in fns)))
    out.append('static const struct gen_class gen_classes[] =\n{')
    for full, entries in sorted(classes, key=lambda c: [ord(ch) for ch in c[0]]):
        out.append('    { L"%s", %d, {' % (full, len(entries)))
        for s, cname, fns in entries:
            out.append('        { &IID_%s, gen_%s_vtbl },' % (cname, cname))
        out.append('    } },')
    out.append('};')
    out.append(TAIL)
    text = '\n'.join(out)
    # bodies of functions no table uses (an interface left out) are dropped by the compiler only if static & unused:
    # remove them here instead
    used = set(re.findall(r'\(void \*\)(gen_\w+)', text))
    def keep(m):
        return m.group(0) if m.group(1) in used else ''
    text = re.sub(r'static HRESULT WINAPI (gen_(?!factory_)\w+)\( void \*iface.*?\n\}\n', keep, text, flags=re.S)
    text = re.sub(r'GEN_DP\( (\w+), \w+, \w+ \)\n', keep, text)
    sys.stdout.write(text)


if __name__ == '__main__':
    main()
