#!/usr/bin/env python3
"""Generate dlls/twinapi.appcore/statics_gen.c: WinRT classes that are only statics, answering "not available here".

Usage: winrt-statics-gen.py WINDOWS.WINMD WINE_SOURCE_DIR [PREFIX_SYSTEM_REG] [--classes | --classes-idl] > statics_gen.c
       winrt-statics-gen.py WINDOWS.WINMD WINE_SOURCE_DIR --extra=PREFIX CLASS... > dlls/<dll>/<prefix>_statics_gen.c

A class qualifies when an app can't make it (no constructors), only call its statics (Lamp.GetDefaultAsync,
Battery.AggregateBattery, ImageScanner.FromIdAsync, BrightnessOverride.GetForCurrentView...), and nothing in the tree
registers or implements it. Without it the app's first call fails with "class not registered"; with it, the call
gets the answer of a PC without that hardware or service: no object (null), false, zero, an empty string, an
operation that completes with one of these, an action that completes. Event handlers are accepted and never called.
An array is empty. Methods whose answer can't be expressed that way (out parameters, operations with progress)
are stubs.
PREFIX_SYSTEM_REG (a prefix's system.reg) leaves out classes registered there by other DLLs.

--extra is for classes a DLL implements by hand: it gives the statics interfaces of CLASS... that nothing in the tree
implements, for the class's factory to answer through <PREFIX>_extra_statics( factory, class_name, iid, out ) when
its own QueryInterface doesn't know the interface. Asynchronous operations are stubs there (their helpers are in
twinapi.appcore), and so are GetDefault/FromId: a service's default object exists on Windows.
"""
import importlib.util, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location('xgen', os.path.join(HERE, 'xaml-statics-gen.py'))
xgen = importlib.util.module_from_spec(spec)
spec.loader.exec_module(xgen)
attr_string = xgen.attr_string

OWN = os.path.join('dlls', 'twinapi.appcore', 'statics_gen.c')
MARKER = '/* statics-only classes, statics_gen.c */'
INT32_LIKE = {'INT32', 'UINT32', 'INT16', 'UINT16', 'BYTE', 'INT8', 'WCHAR', 'boolean'}
# methods whose answer isn't the empty one: (class, method) -> body
ANSWERS = {
    # no provider defers a file's updates, so they are complete (FileUpdateStatus_Complete), as on a PC without one
    ('Windows.Storage.CachedFileManager', 'CompleteUpdatesAsync'):
        '    return completed_int_operation( 1, (void **)result );\n',
    # the game list holds the running app (store.c)
    ('Windows.Gaming.Preview.GamesEnumeration.GameList', 'FindAllAsync'): '    return game_list_find_all( NULL, result );\n',
    ('Windows.Gaming.Preview.GamesEnumeration.GameList', 'FindAllAsyncPackageFamilyName'): '    return game_list_find_all( p_packageFamilyName, result );\n',
    ('Windows.Gaming.Preview.GamesEnumeration.GameList', 'MergeEntriesAsync'): '    return game_list_merge( p_left, p_right, result );\n',
    ('Windows.Gaming.Preview.GamesEnumeration.GameList', 'UnmergeEntryAsync'): '    return game_list_unmerge( p_mergedEntry, result );\n',
    ('Windows.Gaming.Preview.GamesEnumeration.GameModeUserConfiguration', 'GetDefault'): '    return game_mode_user_configuration( result );\n',
    # no arcade or flight sticks among the controllers (store.c)
    ('Windows.Gaming.Input.ArcadeStick', 'get_ArcadeSticks'): '    return gaming_stick_list( 0, result );\n',
    ('Windows.Gaming.Input.FlightStick', 'get_FlightSticks'): '    return gaming_stick_list( 1, result );\n',
    ('Windows.Gaming.Input.ArcadeStick', 'FromGameController'): '    *result = NULL;\n    return S_OK;\n',
    ('Windows.Gaming.Input.FlightStick', 'FromGameController'): '    *result = NULL;\n    return S_OK;\n',
    # the aggregate battery (power_formats.c)
    ('Windows.Devices.Power.Battery', 'get_AggregateBattery'): '    return battery_aggregate( result );\n',
    ('Windows.Devices.Power.Battery', 'FromIdAsync'): '    return battery_from_id( p_deviceId, result );\n',
    ('Windows.Devices.Power.Battery', 'GetDeviceSelector'): '    return battery_device_selector( result );\n',
    # what the firmware and OEM information say (client_device_information.c)
    ('Windows.ApplicationModel.Store.Preview.StoreConfiguration', 'get_HardwareManufacturerInfo'): '    return machine_info( 0, result );\n',
    ('Windows.System.Profile.SystemManufacturers.SystemSupportInfo', 'get_OemSupportInfo'): '    return machine_info( 1, result );\n',
    ('Windows.System.Profile.SystemManufacturers.SystemSupportInfo', 'get_LocalDeviceInfo'): '    return machine_info( 2, result );\n',
    ('Windows.Services.Store.StoreRequestHelper', 'SendRequestAsync'): '    return store_send_request( p_requestKind, p_parametersAsJson, result );\n',
    ('Windows.ApplicationModel.UserActivities.UserActivityChannel', 'GetDefault'): '    return user_activity_channel( result );\n',
    # no Start menu to pin to (shell_stubs.c)
    ('Windows.UI.StartScreen.StartScreenManager', 'GetDefault'): '    return start_screen_manager( NULL, result );\n',
    ('Windows.UI.StartScreen.StartScreenManager', 'GetForUser'): '    return start_screen_manager( p_user, result );\n',
    ('Windows.ApplicationModel.UserActivities.UserActivityChannel', 'GetForUser'): '    return user_activity_channel( result );\n',
    ('Windows.ApplicationModel.UserActivities.UserActivityChannel', 'TryGetForWebAccount'): '    return user_activity_channel( result );\n',
    ('Windows.System.AppDiagnosticInfo', 'RequestInfoAsync'): '    return app_diagnostic_info_request( 0, NULL, result );\n',
    ('Windows.System.AppDiagnosticInfo', 'RequestAccessAsync'): '    return app_diagnostic_access( result );\n',
    ('Windows.System.AppDiagnosticInfo', 'RequestInfoForPackageAsync'): '    return app_diagnostic_info_request( 2, p_packageFamilyName, result );\n',
    ('Windows.System.AppDiagnosticInfo', 'RequestInfoForAppAsync'): '    return app_diagnostic_info_request( 1, NULL, result );\n',
    ('Windows.System.AppDiagnosticInfo', 'RequestInfoForAppUserModelId'): '    return app_diagnostic_info_request( 3, p_appUserModelId, result );\n',
    ('Windows.System.Diagnostics.SystemDiagnosticInfo', 'GetForCurrentSystem'): '    return system_diagnostic_info_current( result );\n',
    ('Windows.Devices.Display.DisplayMonitor', 'GetDeviceSelector'): '    return display_monitor_selector( result );\n',
    ('Windows.Devices.Display.DisplayMonitor', 'FromIdAsync'): '    return display_monitor_from_id( p_deviceId, result );\n',
    ('Windows.Devices.Display.DisplayMonitor', 'FromInterfaceIdAsync'): '    return display_monitor_from_id( p_deviceInterfaceId, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenAsync'): '    return file_random_access_open( p_filePath, p_accessMode, 0, 0, FALSE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenWithOptionsAsync'): '    return file_random_access_open( p_filePath, p_accessMode, p_sharingOptions, p_openDisposition, FALSE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenTransactedWriteAsync'): '    return file_random_access_open( p_filePath, 1, 0, 0, TRUE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenTransactedWriteWithOptionsAsync'): '    return file_random_access_open( p_filePath, 1, p_openOptions, p_openDisposition, TRUE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenForUserAsync'): '    return file_random_access_open( p_filePath, p_accessMode, 0, 0, FALSE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenForUserWithOptionsAsync'): '    return file_random_access_open( p_filePath, p_accessMode, p_sharingOptions, p_openDisposition, FALSE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenTransactedWriteForUserAsync'): '    return file_random_access_open( p_filePath, 1, 0, 0, TRUE, result );\n',
    ('Windows.Storage.Streams.FileRandomAccessStream', 'OpenTransactedWriteForUserWithOptionsAsync'): '    return file_random_access_open( p_filePath, 1, p_openOptions, p_openDisposition, TRUE, result );\n',
    # the groups of property names (data_paths.c)
    ('Windows.Storage.SystemProperties', 'get_Audio'): '    return system_property_group( 0, result );\n',
    ('Windows.Storage.SystemProperties', 'get_GPS'): '    return system_property_group( 1, result );\n',
    ('Windows.Storage.SystemProperties', 'get_Media'): '    return system_property_group( 2, result );\n',
    ('Windows.Storage.SystemProperties', 'get_Music'): '    return system_property_group( 3, result );\n',
    ('Windows.Storage.SystemProperties', 'get_Photo'): '    return system_property_group( 4, result );\n',
    ('Windows.Storage.SystemProperties', 'get_Video'): '    return system_property_group( 5, result );\n',
    ('Windows.Storage.SystemProperties', 'get_Image'): '    return system_property_group( 6, result );\n',
}
INT64_LIKE = {'INT64', 'UINT64'}

# statics that are constants on Windows (found with scripts/winrt-difftest.py): class.method -> C value
VALUES = {
    'Windows.Devices.Custom.KnownDeviceTypes.get_Unknown': '34',
    'Windows.System.Diagnostics.SystemDiagnosticInfo.get_PreferredArchitecture': '9',   # x64
    'Windows.UI.Text.Core.CoreTextServicesConstants.get_HiddenCharacter': '0xf8fd',
    'Windows.ApplicationModel.PackageContentGroup.get_RequiredGroupName': 'L"Required"',
    'Windows.Graphics.Display.Core.HdmiDisplayInformation.GetForCurrentView': 'NULL',   # only an Xbox has one
    'Windows.Storage.SystemProperties.get_Author': 'L"System.Author"',
    'Windows.Storage.SystemProperties.get_Comment': 'L"System.Comment"',
    'Windows.Storage.SystemProperties.get_ItemNameDisplay': 'L"System.ItemNameDisplay"',
    'Windows.Storage.SystemProperties.get_Keywords': 'L"System.Keywords"',
    'Windows.Storage.SystemProperties.get_Rating': 'L"System.Rating"',
    'Windows.Storage.SystemProperties.get_Title': 'L"System.Title"',
}

# the constants Windows' own statics answer, from scripts/winrt-constants.py
CONSTANTS = {}
for _l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'winrt-constants.tsv'), encoding='utf-8'):
    if _l.startswith('#') or not _l.strip(): continue
    _c, _g, _v = _l.rstrip('\n').split('\t')
    CONSTANTS[(_c, _g)] = _v


class StaticsGen(xgen.Gen):
    async_helpers = True

    def __init__(self, winmd, tree, reg=None):
        own = os.path.join(tree, OWN)
        if os.path.exists(own): os.rename(own, own + '.old3')
        try: super().__init__(winmd, tree)
        finally:
            if os.path.exists(own + '.old3'): os.rename(own + '.old3', own)
        if reg:
            # by other DLLs: what twinapi.appcore registered comes from its classes.idl (or an older build)
            for m in re.finditer(r'^\[Software\\\\Microsoft\\\\WindowsRuntime\\\\ActivatableClassId\\\\([^\]\\]+)\][^\[]*?'
                                 r'"DllPath"="([^"]*)"', open(reg, errors='replace').read(), re.M):
                if not m.group(2).lower().endswith('twinapi.appcore.dll'): self.registered.add(m.group(1))
        idl = open(os.path.join(tree, 'dlls', 'twinapi.appcore', 'classes.idl')).read()
        if MARKER in idl:
            ns = None
            for m in re.finditer(r'namespace\s+([\w.]+)\s*\{|runtimeclass\s+(\w+)\s*[;\n]', idl[idl.index(MARKER):]):
                if m.group(1): ns = m.group(1)
                else: self.registered.discard(ns + '.' + m.group(2))
        # classes another DLL's classes.idl now declares (moved there from here) are that DLL's, whatever the prefix says
        import glob
        for path in glob.glob(os.path.join(tree, 'dlls', '*', 'classes.idl')):
            if os.path.basename(os.path.dirname(path)) == 'twinapi.appcore': continue
            ns = None
            for m in re.finditer(r'namespace\s+([\w.]+)\s*\{|runtimeclass\s+(\w+)', open(path).read()):
                if m.group(1): ns = m.group(1)
                elif ns: self.registered.add(ns + '.' + m.group(2))

    def answer(self, m, cls=None):
        """the body of a static method, or None for a stub"""
        if 'OverloadAttribute' in m['attrs']:   # an overload by its own name (FindAllAsyncPackageFamilyName)
            overload = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
            if (cls, overload) in ANSWERS: return ANSWERS[(cls, overload)]
        if (cls, m['name']) in ANSWERS: return ANSWERS[(cls, m['name'])]
        if any(a[2] & 2 for a in m['args']) or any(a[1].kind == 'byref' for a in m['args']): return None
        r = m['ret']
        name = m['name']
        if name.startswith('add_'): return '    result->value = 0;\n    return S_OK;\n'
        if name.startswith('remove_'): return '    return S_OK;\n'
        if r.kind == 'prim' and r.name == 'void': return '    return S_OK;\n'
        if r.kind == 'array': return '    *result_size = 0;\n    *result = NULL;\n    return S_OK;\n'   # none here
        if r.kind == 'generic':
            g = r.name
            if g == 'Windows.Foundation.IReference`1': return '    *result = NULL;\n    return S_OK;\n'   # not set
            if not self.async_helpers: return None
            if g == 'Windows.Foundation.IAsyncOperation`1':
                a = r.args[0]
                # GetResults writes a boolean's one byte, or the four of an INT32 or enum
                if a.kind == 'prim' and a.name in ('INT32', 'UINT32') or a.kind == 'named' and self.kind_of(a.name) == 'enum':
                    return '    return completed_int_operation( 0, (void **)result );\n'
                if a.kind == 'prim' and a.name in INT32_LIKE:
                    return '    return completed_bool_operation( FALSE, (void **)result );\n'
                if a.kind == 'prim' and a.name in INT64_LIKE:
                    return '    return completed_int64_operation( 0, (void **)result );\n'
                if a.kind == 'generic' or a.kind == 'named' and self.kind_of(a.name) in ('runtimeclass', 'interface') \
                        or a.kind == 'prim' and a.name in ('HSTRING', 'IInspectable'):
                    return '    return completed_ptr_operation( NULL, (void **)result );\n'
                return None
            return None   # with progress (another vtable), or a collection: Windows always gives one
        if r.kind == 'named' and self.kind_of(r.name) in ('runtimeclass', 'interface', 'delegate') or \
                r.kind == 'prim' and r.name == 'IInspectable':
            if r.name.startswith('Windows.Foundation.IAsync'): pass
            elif self.async_helpers and re.match(r'^(GetDefault|FromId)', name): return '    *result = NULL;\n    return S_OK;\n'   # no device
            else: return None   # an object Windows always gives: null would only crash the app later
        if r.kind == 'named' and r.name == 'Windows.Foundation.IAsyncAction':
            if not self.async_helpers: return None
            return '    return completed_action( (void **)result );\n'
        if r.kind == 'named' and r.name.startswith('Windows.Foundation.IAsync'): return None
        return '    memset( result, 0, sizeof(*result) );\n    return S_OK;\n'

    def classes(self):
        out = []
        objects = getattr(self, 'objects', set())
        for full, idx in sorted(self.w.types.items()):
            if full in objects: continue   # made by objects_gen.c (Create* statics)
            if not full.startswith('Windows.') or full.startswith('Windows.UI.Xaml') or self.w.kind(idx) != 'runtimeclass':
                continue
            if full in self.registered: continue
            if self.w.attr((0x02, idx + 1), 'ActivatableAttribute') or self.w.attr((0x02, idx + 1), 'ComposableAttribute'):
                continue
            statics, ok = [], True
            for v in self.w.attr((0x02, idx + 1), 'StaticAttribute'):
                try: f, _ = attr_string(v, 2)
                except Exception: f = None
                if not f or f not in self.w.types or self.w.kind(self.w.types[f]) != 'interface' or f in self.have_vtable:
                    ok = False
                    break
                statics.append(f)
            if ok and statics: out.append((full, statics))
        return out

    def constant(self, full, m):
        """Windows' own answer for a property getter (scripts/winrt-constants.tsv), if its type takes it"""
        value = CONSTANTS.get((full, m['name']))
        r = m['ret']
        if value is None or m['args'] or r is None: return None
        if value.startswith('"'):
            return 'L' + value if r.kind == 'prim' and r.name == 'HSTRING' else None
        if r.kind == 'prim' and r.name in INT32_LIKE | INT64_LIKE | {'FLOAT', 'DOUBLE'} and r.name != 'boolean':
            return value
        if r.kind == 'named' and self.w.types.get(r.name) is not None and self.w.kind(self.w.types[r.name]) == 'enum':
            return value
        return None

    def extra_classes(self, names):
        out = []
        for full in names:
            idx = self.w.types[full]
            statics = []
            for v in self.w.attr((0x02, idx + 1), 'StaticAttribute'):
                try: f, _ = attr_string(v, 2)
                except Exception: f = None
                if f and f in self.w.types and self.w.kind(self.w.types[f]) == 'interface' and f not in self.have_vtable:
                    statics.append(f)
            if statics: out.append((full, statics))
        return out

    def run(self, extra=None):
        bodies, tables, classes = [], [], []
        for full, statics in (self.classes() if extra is None else self.extra_classes(extra)):
            cname = full.replace('.', '_')
            entries, real, stubs = [], 0, 0
            class_bodies, class_tables, class_guids = [], [], {}
            for s in statics:
                short = s.rsplit('.', 1)[1]
                self.short_used[short] += 1
                iname = short if self.short_used[short] == 1 else '%s_%d' % (short, self.short_used[short])
                fns = []
                for m in self.w.methods(self.w.types[s]):
                    name = m['name']
                    if 'OverloadAttribute' in m['attrs']: name = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
                    fn = 'sgen_%s_%s_%s' % (cname, iname, name)
                    fns.append(fn)
                    ps = self.params(m)
                    sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, ''.join(', ' + p for p in ps))
                    body = self.answer(m, full)
                    value = VALUES.get(full + '.' + m['name']) or self.constant(full, m)
                    if value and value.startswith('L"'):
                        body = '    return WindowsCreateString( %s, %d, result );\n' % (value, len(value) - 3)
                    elif value:
                        body = '    *result = %s;\n    return S_OK;\n' % value
                    if body and 'result' not in ''.join(ps) and 'result' in body: body = None
                    if body:
                        class_bodies.append('%s\n{\n    TRACE( "iface %%p: none here.\\n", iface );\n%s}\n' % (sig, body))
                        real += 1
                    else:
                        class_bodies.append('%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig)
                        stubs += 1
                class_guids['IID_' + iname] = self.w.guid(self.w.types[s])
                class_tables.append('static void *sgen_%s_%s_vtbl[] =\n{\n    SGEN_IINSPECTABLE,\n%s};\n' % (
                    cname, iname, ''.join('    (void *)%s%s\n' % (f, ',' if i < len(fns) - 1 else '') for i, f in enumerate(fns))))
                entries.append((iname, cname))
            if not real and extra is None: continue
            bodies.extend(class_bodies)
            self.guids.update(class_guids)
            tables.extend(class_tables)
            classes.append((full, cname, entries))
        return bodies, tables, classes


HEADER = r'''/* Generated by scripts/winrt-statics-gen.py from Windows metadata: do not edit, run the script again.
 *
 * WinRT classes that are only statics (Lamp, Battery, ImageScanner, BrightnessOverride...), answering as a PC without
 * that hardware or service would: no object, false, zero, an empty string, or an operation completed with one of these.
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
#include <string.h>

#define COBJMACROS
#include "windef.h"
#include "winbase.h"
#include "winstring.h"
#include "objbase.h"
#include "inspectable.h"
#include "eventtoken.h"
#include "activation.h"

extern HRESULT completed_bool_operation( BOOL result, void **out );   /* extended_execution.c */
extern HRESULT completed_int_operation( INT32 result, void **out );
extern HRESULT completed_ptr_operation( void *ptr, void **out );
extern HRESULT completed_int64_operation( INT64 result, void **out );
extern HRESULT completed_action( void **out );   /* current_app.c */
extern HRESULT system_property_group( UINT index, IInspectable **result );   /* data_paths.c */
extern HRESULT game_list_find_all( HSTRING family, IInspectable **operation );   /* store.c */
extern HRESULT game_list_merge( IInspectable *left, IInspectable *right, IInspectable **operation );
extern HRESULT game_list_unmerge( IInspectable *entry, IInspectable **operation );
extern HRESULT game_mode_user_configuration( IInspectable **out );
extern HRESULT gaming_stick_list( UINT kind, IInspectable **result );
extern HRESULT battery_aggregate( IInspectable **out );   /* power_formats.c */
extern HRESULT battery_from_id( HSTRING id, IInspectable **operation );
extern HRESULT battery_device_selector( HSTRING *out );
extern HRESULT machine_info( UINT index, IInspectable **out );   /* client_device_information.c */
extern HRESULT user_activity_channel( IInspectable **result );   /* user_activity.c */
extern HRESULT start_screen_manager( IInspectable *user, IInspectable **result );   /* shell_stubs.c */
extern HRESULT app_diagnostic_info_request( UINT32 kind, HSTRING id, IInspectable **result );   /* diagnostics.c */
extern HRESULT app_diagnostic_access( IInspectable **result );   /* diagnostics.c */
extern HRESULT system_diagnostic_info_current( IInspectable **result );   /* diagnostics.c */
extern HRESULT display_monitor_from_id( HSTRING id, IInspectable **result );   /* display_monitor.c */
extern HRESULT display_monitor_selector( HSTRING *result );   /* display_monitor.c */
extern HRESULT file_random_access_open( HSTRING path, INT32 mode, UINT32 sharing, INT32 disposition, BOOL transacted, IInspectable **result );   /* data_paths.c */
extern HRESULT store_send_request( UINT32 kind, HSTRING json, IInspectable **result );   /* store.c */

#include "wine/debug.h"

WINE_DEFAULT_DEBUG_CHANNEL(twinapi);

typedef struct { INT64 Duration; } gen_TimeSpan;
'''

RUNTIME = r'''
struct sgen_class_iface
{
    const GUID *iid;
    void **vtbl;
};

struct sgen_class
{
    const WCHAR *name;
    UINT count;
    const struct sgen_class_iface *ifaces;
};

struct sgen_factory;

struct sgen_iface
{
    void **vtbl;
    struct sgen_factory *factory;
};

struct sgen_factory
{
    IActivationFactory IActivationFactory_iface;
    const struct sgen_class *cls;
    struct sgen_iface ifaces[SGEN_MAX_IFACES];
};

static HRESULT WINAPI sgen_factory_QueryInterface( IActivationFactory *iface, REFIID iid, void **out )
{
    struct sgen_factory *impl = CONTAINING_RECORD( iface, struct sgen_factory, IActivationFactory_iface );
    UINT i;

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, &IID_IActivationFactory ))
    {
        *out = iface;
        return S_OK;
    }
    for (i = 0; i < impl->cls->count; i++)
    {
        if (!IsEqualGUID( iid, impl->cls->ifaces[i].iid )) continue;
        *out = &impl->ifaces[i];
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG WINAPI sgen_factory_AddRef( IActivationFactory *iface ) { return 2; }
static ULONG WINAPI sgen_factory_Release( IActivationFactory *iface ) { return 1; }

static HRESULT WINAPI sgen_factory_GetIids( IActivationFactory *iface, ULONG *count, IID **iids )
{
    *count = 0;
    *iids = NULL;
    return S_OK;
}

static HRESULT WINAPI sgen_factory_GetRuntimeClassName( IActivationFactory *iface, HSTRING *name )
{
    struct sgen_factory *impl = CONTAINING_RECORD( iface, struct sgen_factory, IActivationFactory_iface );
    return WindowsCreateString( impl->cls->name, wcslen( impl->cls->name ), name );
}

static HRESULT WINAPI sgen_factory_GetTrustLevel( IActivationFactory *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

static HRESULT WINAPI sgen_factory_ActivateInstance( IActivationFactory *iface, IInspectable **instance )
{
    *instance = NULL;
    return E_NOTIMPL;   /* statics only */
}

static const IActivationFactoryVtbl sgen_factory_vtbl =
{
    sgen_factory_QueryInterface, sgen_factory_AddRef, sgen_factory_Release, sgen_factory_GetIids,
    sgen_factory_GetRuntimeClassName, sgen_factory_GetTrustLevel, sgen_factory_ActivateInstance,
};

static HRESULT WINAPI sgen_iface_QueryInterface( void *iface, REFIID iid, void **out )
{
    return sgen_factory_QueryInterface( &((struct sgen_iface *)iface)->factory->IActivationFactory_iface, iid, out );
}
static ULONG WINAPI sgen_iface_AddRef( void *iface ) { return 2; }
static ULONG WINAPI sgen_iface_Release( void *iface ) { return 1; }
static HRESULT WINAPI sgen_iface_GetIids( void *iface, ULONG *count, IID **iids )
{
    *count = 0;
    *iids = NULL;
    return S_OK;
}
static HRESULT WINAPI sgen_iface_GetRuntimeClassName( void *iface, HSTRING *name )
{
    return sgen_factory_GetRuntimeClassName( &((struct sgen_iface *)iface)->factory->IActivationFactory_iface, name );
}
static HRESULT WINAPI sgen_iface_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

#define SGEN_IINSPECTABLE (void *)sgen_iface_QueryInterface, (void *)sgen_iface_AddRef, (void *)sgen_iface_Release, \
    (void *)sgen_iface_GetIids, (void *)sgen_iface_GetRuntimeClassName, (void *)sgen_iface_GetTrustLevel
'''

TAIL = r'''
static int __cdecl sgen_class_cmp( const void *key, const void *entry )
{
    return wcscmp( key, (*(const struct sgen_class *const *)entry)->name );
}

/* the factory of a statics-only class, or NULL */
IActivationFactory *generated_statics_factory( const WCHAR *class_name )
{
    static struct sgen_factory *factories[ARRAY_SIZE(sgen_class_list)];
    const struct sgen_class *const *found;
    struct sgen_factory *impl;
    UINT index, i;

    if (!(found = bsearch( class_name, sgen_class_list, ARRAY_SIZE(sgen_class_list), sizeof(*sgen_class_list),
                           sgen_class_cmp ))) return NULL;
    index = found - sgen_class_list;
    if ((impl = factories[index])) return &impl->IActivationFactory_iface;
    if (!(impl = calloc( 1, sizeof(*impl) ))) return NULL;
    impl->IActivationFactory_iface.lpVtbl = &sgen_factory_vtbl;
    impl->cls = *found;
    for (i = 0; i < impl->cls->count; i++)
    {
        impl->ifaces[i].vtbl = impl->cls->ifaces[i].vtbl;
        impl->ifaces[i].factory = impl;
    }
    TRACE( "%s: no %s here, answered as such.\n", debugstr_w(class_name), debugstr_w(class_name) );
    if (InterlockedCompareExchangePointer( (void **)&factories[index], impl, NULL ))
    {
        free( impl );
        impl = factories[index];
    }
    return &impl->IActivationFactory_iface;
}
'''


EXTRA_HEADER = r'''/* Generated by scripts/winrt-statics-gen.py --extra from Windows metadata: do not edit, run the script again.
 *
 * The statics interfaces of @DLL@'s classes that it doesn't implement by hand, answering as a PC without that
 * feature would: no object, false, zero or an empty string; events are accepted and never raised. Made with
 * --extra=@DLL@ @CLASSES@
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
#include <string.h>

#define COBJMACROS
#include "windef.h"
#include "winbase.h"
#include "winstring.h"
#include "objbase.h"
#include "inspectable.h"
#include "eventtoken.h"
#include "activation.h"

#include "wine/debug.h"

WINE_DEFAULT_DEBUG_CHANNEL(@DLL@);

typedef struct { INT64 Duration; } gen_TimeSpan;
'''

EXTRA_RUNTIME = r'''
struct sgen_class_iface
{
    const GUID *iid;
    void **vtbl;
};

struct sgen_class
{
    const WCHAR *name;
    UINT count;
    const struct sgen_class_iface *ifaces;
};

/* an interface on the class's own factory */
struct sgen_iface
{
    void **vtbl;
    IActivationFactory *outer;
};

#define SGEN_OUTER( iface ) (((struct sgen_iface *)(iface))->outer)

static HRESULT WINAPI sgen_iface_QueryInterface( void *iface, REFIID iid, void **out )
{
    return IActivationFactory_QueryInterface( SGEN_OUTER( iface ), iid, out );
}
static ULONG WINAPI sgen_iface_AddRef( void *iface ) { return IActivationFactory_AddRef( SGEN_OUTER( iface ) ); }
static ULONG WINAPI sgen_iface_Release( void *iface ) { return IActivationFactory_Release( SGEN_OUTER( iface ) ); }
static HRESULT WINAPI sgen_iface_GetIids( void *iface, ULONG *count, IID **iids )
{
    return IActivationFactory_GetIids( SGEN_OUTER( iface ), count, iids );
}
static HRESULT WINAPI sgen_iface_GetRuntimeClassName( void *iface, HSTRING *name )
{
    return IActivationFactory_GetRuntimeClassName( SGEN_OUTER( iface ), name );
}
static HRESULT WINAPI sgen_iface_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

#define SGEN_IINSPECTABLE (void *)sgen_iface_QueryInterface, (void *)sgen_iface_AddRef, (void *)sgen_iface_Release, \
    (void *)sgen_iface_GetIids, (void *)sgen_iface_GetRuntimeClassName, (void *)sgen_iface_GetTrustLevel
'''

EXTRA_TAIL = r'''
static int __cdecl sgen_class_cmp( const void *key, const void *entry )
{
    return wcscmp( key, (*(const struct sgen_class *const *)entry)->name );
}

/* the class's generated statics interface iid, on its factory outer (a singleton) */
HRESULT @PREFIX@_extra_statics( IActivationFactory *outer, const WCHAR *class_name, REFIID iid, void **out )
{
    static struct sgen_iface *ifaces[ARRAY_SIZE(sgen_class_list)];
    const struct sgen_class *const *found;
    struct sgen_iface *list;
    UINT index, i;

    *out = NULL;
    if (!(found = bsearch( class_name, sgen_class_list, ARRAY_SIZE(sgen_class_list), sizeof(*sgen_class_list),
                           sgen_class_cmp ))) return E_NOINTERFACE;
    for (i = 0; i < (*found)->count; i++) if (IsEqualGUID( iid, (*found)->ifaces[i].iid )) break;
    if (i == (*found)->count) return E_NOINTERFACE;
    index = found - sgen_class_list;
    if (!(list = ifaces[index]))
    {
        if (!(list = calloc( (*found)->count, sizeof(*list) ))) return E_OUTOFMEMORY;
        for (i = 0; i < (*found)->count; i++)
        {
            list[i].vtbl = (*found)->ifaces[i].vtbl;
            list[i].outer = outer;
        }
        if (InterlockedCompareExchangePointer( (void **)&ifaces[index], list, NULL ))
        {
            free( list );
            list = ifaces[index];
        }
        for (i = 0; i < (*found)->count; i++) if (IsEqualGUID( iid, (*found)->ifaces[i].iid )) break;
    }
    TRACE( "%s: %s\n", debugstr_w(class_name), debugstr_guid(iid) );
    *out = &list[i];
    IActivationFactory_AddRef( outer );
    return S_OK;
}

/* a factory that also answers the class's generated statics interfaces, around a hand-written one */
struct sgen_wrapper
{
    IActivationFactory IActivationFactory_iface;
    IActivationFactory *inner;
    const WCHAR *name;
};

static struct sgen_wrapper *sgen_wrapper_from_iface( IActivationFactory *iface )
{
    return CONTAINING_RECORD( iface, struct sgen_wrapper, IActivationFactory_iface );
}

static HRESULT WINAPI sgen_wrapper_QueryInterface( IActivationFactory *iface, REFIID iid, void **out )
{
    struct sgen_wrapper *impl = sgen_wrapper_from_iface( iface );

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) || IsEqualGUID( iid, &IID_IActivationFactory ))
    {
        *out = iface;
        return S_OK;
    }
    if (SUCCEEDED(IActivationFactory_QueryInterface( impl->inner, iid, out ))) return S_OK;
    return @PREFIX@_extra_statics( iface, impl->name, iid, out );
}
static ULONG WINAPI sgen_wrapper_AddRef( IActivationFactory *iface ) { return 2; }
static ULONG WINAPI sgen_wrapper_Release( IActivationFactory *iface ) { return 1; }
static HRESULT WINAPI sgen_wrapper_GetIids( IActivationFactory *iface, ULONG *count, IID **iids )
{
    return IActivationFactory_GetIids( sgen_wrapper_from_iface( iface )->inner, count, iids );
}
static HRESULT WINAPI sgen_wrapper_GetRuntimeClassName( IActivationFactory *iface, HSTRING *name )
{
    return IActivationFactory_GetRuntimeClassName( sgen_wrapper_from_iface( iface )->inner, name );
}
static HRESULT WINAPI sgen_wrapper_GetTrustLevel( IActivationFactory *iface, TrustLevel *level )
{
    return IActivationFactory_GetTrustLevel( sgen_wrapper_from_iface( iface )->inner, level );
}
static HRESULT WINAPI sgen_wrapper_ActivateInstance( IActivationFactory *iface, IInspectable **instance )
{
    return IActivationFactory_ActivateInstance( sgen_wrapper_from_iface( iface )->inner, instance );
}

static const IActivationFactoryVtbl sgen_wrapper_vtbl =
{
    sgen_wrapper_QueryInterface, sgen_wrapper_AddRef, sgen_wrapper_Release, sgen_wrapper_GetIids,
    sgen_wrapper_GetRuntimeClassName, sgen_wrapper_GetTrustLevel, sgen_wrapper_ActivateInstance,
};

/* the factory for class_name: the DLL's own (factory, whose reference it takes), or one that also answers the
 * class's generated statics (the same object each time) */
IActivationFactory *@PREFIX@_extra_wrap( IActivationFactory *factory, const WCHAR *class_name )
{
    static struct sgen_wrapper *wrappers[ARRAY_SIZE(sgen_class_list)];
    const struct sgen_class *const *found;
    struct sgen_wrapper *impl;
    UINT index;

    if (!(found = bsearch( class_name, sgen_class_list, ARRAY_SIZE(sgen_class_list), sizeof(*sgen_class_list),
                           sgen_class_cmp ))) return factory;
    index = found - sgen_class_list;
    if (!(impl = wrappers[index]))
    {
        if (!(impl = calloc( 1, sizeof(*impl) ))) return factory;
        impl->IActivationFactory_iface.lpVtbl = &sgen_wrapper_vtbl;
        impl->inner = factory;   /* keeps the reference */
        impl->name = (*found)->name;
        if (!InterlockedCompareExchangePointer( (void **)&wrappers[index], impl, NULL ))
            return &impl->IActivationFactory_iface;
        free( impl );
        impl = wrappers[index];
    }
    IActivationFactory_Release( factory );
    return &impl->IActivationFactory_iface;
}
'''


def main_extra(g, prefix, names):
    g.async_helpers = False
    bodies, tables, classes = g.run(extra=names)
    dll = prefix
    import textwrap
    listed = textwrap.fill(' '.join(names), 110, initial_indent=' * ', subsequent_indent=' * ')[3:]
    out = [EXTRA_HEADER.replace('@DLL@', dll).replace('@CLASSES@', listed), g.struct_defs(), '']
    for name, guid in g.guids.items(): out.append(xgen.guid_c(name, guid))
    out.append(EXTRA_RUNTIME)
    out.extend(bodies)
    out.extend(tables)
    for full, cname, entries in classes:
        out.append('static const struct sgen_class_iface sgen_%s_ifaces[] =\n{\n%s\n};' % (
            cname, '\n'.join('    { &IID_%s, sgen_%s_%s_vtbl },' % (i, c, i) for i, c in entries)))
        out.append('static const struct sgen_class sgen_%s_class = { L"%s", %d, sgen_%s_ifaces };\n' % (
            cname, full, len(entries), cname))
    out.append('static const struct sgen_class *const sgen_class_list[] =\n{')
    for c in sorted(classes, key=lambda c: [ord(ch) for ch in c[0]]):
        out.append('    &sgen_%s_class,' % c[1])
    out.append('};')
    out.append(EXTRA_TAIL.replace('@PREFIX@', prefix))
    sys.stdout.write('\n'.join(out).rstrip('\n') + '\n')


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if len(args) < 2: sys.exit(__doc__)
    extra = [a.split('=', 1)[1] for a in sys.argv[1:] if a.startswith('--extra=')]
    if extra: return main_extra(StaticsGen(args[0], args[1]), extra[0], args[2:])
    g = StaticsGen(args[0], args[1], args[2] if len(args) > 2 else None)
    # the classes scripts/winrt-objects-gen.py makes are its own
    ospec = importlib.util.spec_from_file_location('objgen', os.path.join(HERE, 'winrt-objects-gen.py'))
    objgen = importlib.util.module_from_spec(ospec)
    ospec.loader.exec_module(objgen)
    g.objects = {c[0] for c in objgen.ObjGen(args[0], args[1], args[2] if len(args) > 2 else None).run_objects()[2]}
    bodies, tables, classes = g.run()
    if '--classes' in sys.argv:
        for c in classes: print(c[0])
        return
    if '--classes-idl' in sys.argv:
        sys.stdout.write(MARKER + '\n' + xgen.classes_idl_section([c[0] for c in classes], os.path.join(args[1], 'include')))
        return
    out = [HEADER, g.struct_defs(), '']
    for name, guid in g.guids.items(): out.append(xgen.guid_c(name, guid))
    out.append('\n#define SGEN_MAX_IFACES %d' % max(len(c[2]) for c in classes))
    out.append(RUNTIME)
    out.extend(bodies)
    out.extend(tables)
    for full, cname, entries in classes:
        out.append('static const struct sgen_class_iface sgen_%s_ifaces[] =\n{\n%s\n};' % (
            cname, '\n'.join('    { &IID_%s, sgen_%s_%s_vtbl },' % (i, c, i) for i, c in entries)))
        out.append('static const struct sgen_class sgen_%s_class = { L"%s", %d, sgen_%s_ifaces };\n' % (
            cname, full, len(entries), cname))
    out.append('static const struct sgen_class *const sgen_class_list[] =\n{')
    for c in sorted(classes, key=lambda c: [ord(ch) for ch in c[0]]):
        out.append('    &sgen_%s_class,' % c[1])
    out.append('};')
    out.append(TAIL)
    sys.stdout.write('\n'.join(out).rstrip('\n') + '\n')


if __name__ == '__main__':
    main()
