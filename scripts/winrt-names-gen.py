#!/usr/bin/env python3
"""Generate dlls/twinapi.appcore/names_gen.c: WinRT classes whose statics are string constants with known values
(algorithm names, media subtypes, property keys), from Windows metadata and the naming rules below.

Usage: winrt-names-gen.py WINDOWS.WINMD > names_gen.c
       winrt-names-gen.py WINDOWS.WINMD --classes-idl WINE_SOURCE_DIR

Each class's values follow one rule: 'same' (the property's name, KnownUserProperties.DisplayName is "DisplayName"),
'upper' (KeyAlgorithmNames.Rsa is "RSA"), 'hint'
(adaptive toast hints: "hint-maxLines"), 'algorithm' (MacAlgorithmNames.HmacSha256 is "HMAC_SHA256") or a table.
"""
import os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from winmd2idl import Metadata, WinRT, attr_string   # noqa: E402

MARKER = '/* string constants, names_gen.c */'

CLASSES = {
    'Windows.Media.MediaProperties.MediaEncodingSubtypes': 'same',   # Aac is "Aac", as Windows answers
    'Windows.Security.Cryptography.Core.AsymmetricAlgorithmNames': 'algorithm',
    'Windows.Security.Cryptography.Core.MacAlgorithmNames': 'algorithm',
    'Windows.Security.Cryptography.Core.KeyDerivationAlgorithmNames': 'algorithm',
    'Windows.Security.Cryptography.Certificates.KeyAlgorithmNames': 'upper',
    'Windows.Security.Cryptography.Certificates.KeyStorageProviderNames': {
        'SoftwareKeyStorageProvider': 'Microsoft Software Key Storage Provider',
        'SmartcardKeyStorageProvider': 'Microsoft Smart Card Key Storage Provider',
        'PlatformKeyStorageProvider': 'Microsoft Platform Crypto Provider',
        'PassportKeyStorageProvider': 'Microsoft Passport Key Storage Provider'},
    'Windows.Security.Cryptography.Certificates.StandardCertificateStoreNames': {
        'Personal': 'MY', 'TrustedRootCertificationAuthorities': 'ROOT', 'IntermediateCertificationAuthorities': 'CA'},
    'Windows.System.KnownUserProperties': 'same',
    'Windows.System.Profile.KnownRetailInfoProperties': 'same',
    'Windows.System.RemoteSystems.RemoteSystemKinds': 'same',
    'Windows.System.RemoteSystems.KnownRemoteSystemCapabilities': 'same',
    'Windows.UI.Notifications.KnownAdaptiveNotificationTextStyles': 'same',
    'Windows.UI.Notifications.KnownAdaptiveNotificationHints': 'hint',
    'Windows.UI.Notifications.KnownNotificationBindings': 'same',
    'Windows.Media.MediaMarkerTypes': 'same',
    'Windows.Media.VideoEffects': {'VideoStabilization': 'Windows.Media.VideoEffects.VideoStabilization'},
}


def value(rule, name):
    if isinstance(rule, dict): return rule.get(name)
    if rule == 'same': return name
    if rule == 'upper': return name.upper()
    if rule == 'lowerfirst': return name[0].lower() + name[1:]
    if rule == 'hint': return 'hint-' + name[0].lower() + name[1:]
    if rule == 'algorithm':
        special = {'Sp800108': 'SP800_108', 'Sp80056a': 'SP800_56A'}
        tokens = [special.get(t, t.upper()) for t in re.findall(r'[A-Z][a-z]*[0-9]*[a-z]?(?![a-z])|[A-Z][a-z]*', name)]
        out = []
        for t in tokens:
            if out and out[-1] == 'RSA' and t == 'SIGN': out[-1] = 'RSASIGN'   # RsaSignPkcs1Sha1 is RSASIGN_PKCS1_SHA1
            else: out.append(t)
        return '_'.join(out)
    raise ValueError(rule)


# the values Windows' own statics answer (scripts/winrt-constants.py)
WINDOWS = {}
for _l in open(os.path.join(HERE, 'winrt-constants.tsv'), encoding='utf-8'):
    if _l.startswith('#') or not _l.strip(): continue
    _c, _g, _v = _l.rstrip('\n').split('\t')
    if _v.startswith('"'): WINDOWS[(_c, _g)] = _v[1:-1]


def main():
    w = WinRT(Metadata(sys.argv[1]))
    classes = []
    for cls, rule in CLASSES.items():
        idx = w.types[cls]
        ifaces = []
        for v in w.attr((0x02, idx + 1), 'StaticAttribute'):
            s, _ = attr_string(v, 2)
            ms = w.methods(w.types[s])
            # Windows' own answer where the difftest has seen it, else the class's rule
            vals = [(m['name'][4:], WINDOWS.get((cls, m['name']), value(rule, m['name'][4:]))) for m in ms]
            if any(v is None or not m['name'].startswith('get_') or m['ret'].name != 'HSTRING' for (n, v), m in zip(vals, ms)):
                continue
            ifaces.append((s, w.guid(w.types[s]), vals))
        if ifaces: classes.append((cls, ifaces))
    if '--classes-idl' in sys.argv:
        import importlib.util
        spec = importlib.util.spec_from_file_location('xgen', os.path.join(HERE, 'xaml-statics-gen.py'))
        xgen = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(xgen)
        sys.stdout.write(MARKER + '\n' + xgen.classes_idl_section([c for c, _ in classes], sys.argv[3] + '/include'))
        return
    out = [HEADER.replace('@MAX@', str(max(len(i) for _, i in classes)))]
    values = {}
    for cls, ifaces in classes:
        for s, g, vals in ifaces:
            short = s.replace('.', '_')
            a = g.split('-'); b = a[3] + a[4]
            out.append('static const GUID IID_%s = {0x%s,0x%s,0x%s,{%s}};' % (
                short, a[0], a[1], a[2], ','.join('0x' + b[i:i + 2] for i in range(0, 16, 2))))
            for n, v in vals:
                values.setdefault(v, 'name_%d' % len(values))
    out.append('')
    for v, fn in values.items(): out.append('NAME( %s, L"%s" )' % (fn, v))
    out.append('')
    for cls, ifaces in classes:
        for s, g, vals in ifaces:
            out.append('/* implements %s */' % s)
            out.append('static const void *const %s_vtbl[] = { NAME_BASE,\n%s };' % (
                s.replace('.', '_'), ',\n'.join('    %s' % values[v] for n, v in vals)))
    out.append('')
    for cls, ifaces in classes:
        c = cls.replace('.', '_')
        out.append('static const GUID *const %s_iids[] = { %s };' % (c, ', '.join('&IID_%s' % s.replace('.', '_') for s, _, _ in ifaces)))
        out.append('static struct name_statics %s_statics =\n{\n    {&names_vtbl},\n    { %s },\n    %s_iids, %d, L"%s",\n};' % (
            c, ', '.join('{ %s_vtbl, &%s_statics }' % (s.replace('.', '_'), c) for s, _, _ in ifaces), c, len(ifaces), cls))
    out.append('\nstatic struct name_statics *const all_statics[] =\n{')
    for cls, _ in sorted(classes, key=lambda c: [ord(ch) for ch in c[0]]): out.append('    &%s_statics,' % cls.replace('.', '_'))
    out.append('};')
    out.append(TAIL)
    sys.stdout.write('\n'.join(out))


HEADER = r'''/* Generated by scripts/winrt-names-gen.py from Windows metadata: do not edit, run the script again.
 *
 * WinRT classes whose statics are string constants with known values: algorithm names, media encoding subtypes,
 * property keys, toast styles.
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

#include <stdarg.h>
#include <stdlib.h>

#define COBJMACROS
#include "windef.h"
#include "winbase.h"
#include "winstring.h"
#include "objbase.h"
#include "inspectable.h"
#include "activation.h"

#include "wine/debug.h"

#define NAME_MAX_IFACES @MAX@

WINE_DEFAULT_DEBUG_CHANNEL(twinapi);

struct name_statics
{
    IActivationFactory IActivationFactory_iface;
    struct name_iface { const void *const *vtbl; struct name_statics *outer; } ifaces[NAME_MAX_IFACES];
    const GUID *const *iids;
    UINT count;
    const WCHAR *class_name;
};

static HRESULT WINAPI names_QueryInterface( IActivationFactory *iface, REFIID iid, void **out )
{
    struct name_statics *impl = CONTAINING_RECORD( iface, struct name_statics, IActivationFactory_iface );
    UINT i;

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, &IID_IActivationFactory ))
    {
        *out = iface;
        return S_OK;
    }
    for (i = 0; i < impl->count; i++)
    {
        if (!IsEqualGUID( iid, impl->iids[i] )) continue;
        *out = &impl->ifaces[i];
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG WINAPI names_AddRef( IActivationFactory *iface ) { return 2; }
static ULONG WINAPI names_Release( IActivationFactory *iface ) { return 1; }
static HRESULT WINAPI names_GetIids( IActivationFactory *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }

static HRESULT WINAPI names_GetRuntimeClassName( IActivationFactory *iface, HSTRING *name )
{
    struct name_statics *impl = CONTAINING_RECORD( iface, struct name_statics, IActivationFactory_iface );
    return WindowsCreateString( impl->class_name, wcslen( impl->class_name ), name );
}

static HRESULT WINAPI names_GetTrustLevel( IActivationFactory *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

static HRESULT WINAPI names_ActivateInstance( IActivationFactory *iface, IInspectable **instance )
{
    return E_NOTIMPL;
}

static const IActivationFactoryVtbl names_vtbl =
{
    names_QueryInterface, names_AddRef, names_Release, names_GetIids, names_GetRuntimeClassName, names_GetTrustLevel,
    names_ActivateInstance,
};

static HRESULT WINAPI name_QueryInterface( void *iface, REFIID iid, void **out )
{
    return names_QueryInterface( &((struct name_iface *)iface)->outer->IActivationFactory_iface, iid, out );
}
static ULONG WINAPI name_AddRef( void *iface ) { return 2; }
static ULONG WINAPI name_Release( void *iface ) { return 1; }
static HRESULT WINAPI name_GetIids( void *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }
static HRESULT WINAPI name_GetRuntimeClassName( void *iface, HSTRING *name )
{
    return names_GetRuntimeClassName( &((struct name_iface *)iface)->outer->IActivationFactory_iface, name );
}
static HRESULT WINAPI name_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

#define NAME_BASE name_QueryInterface, name_AddRef, name_Release, name_GetIids, name_GetRuntimeClassName, name_GetTrustLevel
#define NAME( fn, str ) \
    static HRESULT WINAPI fn( void *iface, HSTRING *value ) \
    { \
        if (!value) return E_POINTER; \
        return WindowsCreateString( str, wcslen( str ), value ); \
    }
'''

TAIL = r'''
static int __cdecl names_cmp( const void *a, const void *b )
{
    return wcscmp( a, (*(struct name_statics *const *)b)->class_name );
}

/* the statics of a class of string constants, or NULL */
IActivationFactory *generated_names_factory( const WCHAR *class_name )
{
    struct name_statics *const *entry;

    if (!(entry = bsearch( class_name, all_statics, ARRAY_SIZE(all_statics), sizeof(*entry), names_cmp ))) return NULL;
    return &(*entry)->IActivationFactory_iface;
}
'''

if __name__ == '__main__':
    main()
