#!/usr/bin/env python3
"""Generate dlls/twinapi.appcore/objects_gen.c: WinRT classes that are plain property holders, from Windows metadata.

Usage: winrt-objects-gen.py WINDOWS.WINMD WINE_SOURCE_DIR [PREFIX_SYSTEM_REG] > objects_gen.c
       winrt-objects-gen.py WINDOWS.WINMD WINE_SOURCE_DIR [PREFIX_SYSTEM_REG] --classes

A class qualifies when it can be created with no arguments (new Appointment(), new QueryOptions(), ...), nothing in the
tree registers or implements it, and its interfaces only have properties and events: options, settings, records. Its
objects keep what the app puts in each property and give it back; a property that can't be set starts out empty
(zero, an empty string, null), except a read-only collection, which returns E_NOTIMPL. Event handlers are kept and not
raised. --classes lists the classes for classes.idl. PREFIX_SYSTEM_REG (a prefix's system.reg) also leaves out the
classes registered there by other DLLs.
"""
import importlib.util, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location('xgen', os.path.join(HERE, 'xaml-statics-gen.py'))
xgen = importlib.util.module_from_spec(spec)
spec.loader.exec_module(xgen)
attr_string = xgen.attr_string

OWN = os.path.join('dlls', 'twinapi.appcore', 'objects_gen.c')
MARKER = '/* plain property holders, objects_gen.c */'
MAX_VALUE = 32   # bytes of the largest value type a property can hold


MAX_OTHER = 6   # methods besides properties and events a class may have, as stubs


# methods given a body elsewhere in twinapi.appcore, by generated function name
_BD = 'gen_Windows_Networking_BackgroundTransfer_BackgroundDownloader_'
_BU = 'gen_Windows_Networking_BackgroundTransfer_BackgroundUploader_'

# private values a class keeps after its properties' (freed with them), by kind, for the bodies above
EXTRA_VALUES = {
    'Windows.Networking.BackgroundTransfer.BackgroundDownloader': ['STR'],   # the request headers
    'Windows.Networking.BackgroundTransfer.BackgroundUploader': ['STR'],
    'Windows.ApplicationModel.Background.BackgroundTaskBuilder': ['OBJ'],   # the trigger
}
_BTB = 'gen_Windows_ApplicationModel_Background_BackgroundTaskBuilder_'
BODIES = {
    # the builder's TaskEntryPoint (0), Name (1), TaskGroup (4) and trigger (6, of EXTRA_VALUES) make the registration
    _BTB + 'IBackgroundTaskBuilder_SetTrigger':
        '    if (!p_trigger) return E_INVALIDARG;\n'
        '    IInspectable_AddRef( p_trigger );\n'
        '    if (GEN_OBJECT( iface )->values[6].object) IInspectable_Release( GEN_OBJECT( iface )->values[6].object );\n'
        '    GEN_OBJECT( iface )->values[6].object = p_trigger;\n'
        '    return S_OK;\n',
    # conditions only matter when the task runs, and no task runs
    _BTB + 'IBackgroundTaskBuilder_AddCondition':
        '    return p_condition ? S_OK : E_INVALIDARG;\n',
    _BTB + 'IBackgroundTaskBuilder_Register':
        '    return background_task_register( GEN_OBJECT( iface )->values[1].string, GEN_OBJECT( iface )->values[0].string,\n'
        '                                     GEN_OBJECT( iface )->values[6].object, GEN_OBJECT( iface )->values[4].object, result );\n',
    _BTB + 'IBackgroundTaskBuilder6_Register':
        '    return background_task_register( p_taskName, GEN_OBJECT( iface )->values[0].string,\n'
        '                                     GEN_OBJECT( iface )->values[6].object, GEN_OBJECT( iface )->values[4].object, result );\n',
    # a COM entry point instead of a class name: like the class name, only of use when the task runs
    _BTB + 'IBackgroundTaskBuilder5_SetTaskEntryPointClsid':
        '    return S_OK;\n',
    'gen_Windows_ApplicationModel_Background_BackgroundTaskRegistrationGroup_IBackgroundTaskRegistrationGroup_get_AllTasks':
        '    return background_group_tasks( GEN_OBJECT( iface )->values[0].string, result );\n',
    'gen_Windows_ApplicationModel_UserActivities_UserActivity_IUserActivity_SaveAsync':
        '    return user_activity_save( iface, result );\n',
    'gen_Windows_ApplicationModel_UserActivities_UserActivity_IUserActivity_CreateSession':
        '    return user_activity_create_session( iface, result );\n',
    # the downloader's and uploader's Method (2), CostPolicy (4) and request headers (11, of EXTRA_VALUES) go to the operations
    _BD + 'IBackgroundDownloader_CreateDownload':
        '    return background_download_create( p_uri, p_resultFile, NULL, GEN_OBJECT( iface )->values[2].string,\n'
        '                                       *(INT32 *)GEN_OBJECT( iface )->values[4].bytes, GEN_OBJECT( iface )->values[11].string, result );\n',
    _BD + 'IBackgroundDownloader_CreateDownloadFromFile':
        '    return background_download_create( p_uri, p_resultFile, p_requestBodyFile, GEN_OBJECT( iface )->values[2].string,\n'
        '                                       *(INT32 *)GEN_OBJECT( iface )->values[4].bytes, GEN_OBJECT( iface )->values[11].string, result );\n',
    _BD + 'IBackgroundTransferBase_SetRequestHeader':
        '    return background_header_set( &GEN_OBJECT( iface )->values[11].string, p_headerName, p_headerValue );\n',
    _BU + 'IBackgroundUploader_CreateUpload':
        '    return background_upload_create( p_uri, p_sourceFile, GEN_OBJECT( iface )->values[2].string,\n'
        '                                     *(INT32 *)GEN_OBJECT( iface )->values[4].bytes, GEN_OBJECT( iface )->values[11].string, result );\n',
    _BU + 'IBackgroundTransferBase_2_SetRequestHeader':
        '    return background_header_set( &GEN_OBJECT( iface )->values[11].string, p_headerName, p_headerValue );\n',
    _BD + 'IBackgroundDownloaderStaticMethods_GetCurrentDownloadsAsync': '    return background_current_downloads( result );\n',
    _BD + 'IBackgroundDownloaderStaticMethods_GetCurrentDownloadsForGroupAsync': '    return background_current_downloads( result );\n',
    _BD + 'IBackgroundDownloaderStaticMethods2_GetCurrentDownloadsForTransferGroupAsync':
        '    return background_current_downloads( result );\n',
    'gen_Windows_Networking_BackgroundTransfer_BackgroundUploader_IBackgroundUploaderStaticMethods_GetCurrentUploadsAsync':
        '    return background_current_downloads( result );\n',
    'gen_Windows_Networking_BackgroundTransfer_BackgroundUploader_IBackgroundUploaderStaticMethods_GetCurrentUploadsForGroupAsync':
        '    return background_current_downloads( result );\n',
    'gen_Windows_Networking_BackgroundTransfer_BackgroundUploader_IBackgroundUploaderStaticMethods2_GetCurrentUploadsForTransferGroupAsync':
        '    return background_current_downloads( result );\n',
    'gen_Windows_UI_StartScreen_SecondaryTile_ISecondaryTileStatics_FindAllAsync': '    return secondary_tiles_none( result );\n',
    'gen_Windows_UI_StartScreen_SecondaryTile_ISecondaryTileStatics_FindAllForApplicationAsync':
        '    return secondary_tiles_none( result );\n',
    'gen_Windows_UI_StartScreen_SecondaryTile_ISecondaryTileStatics_FindAllForPackageAsync':
        '    return secondary_tiles_none( result );\n',
    'gen_Windows_Media_Capture_CameraCaptureUI_ICameraCaptureUI_CaptureFileAsync':
        '    return camera_capture_file( iface, p_mode, result );\n',
    'gen_Windows_UI_Core_CoreWindowDialog_ICoreWindowDialog_ShowAsync':
        '    return core_window_dialog_show( GEN_OBJECT( iface )->values[3].string, GEN_OBJECT( iface )->values[5].object,\n'
        '                                    *(UINT32 *)GEN_OBJECT( iface )->values[6].bytes,\n'
        '                                    *(UINT32 *)GEN_OBJECT( iface )->values[7].bytes, result );\n',
    'gen_Windows_UI_Core_CoreWindowFlyout_ICoreWindowFlyout_ShowAsync':
        '    return core_window_dialog_show( GEN_OBJECT( iface )->values[3].string, GEN_OBJECT( iface )->values[5].object,\n'
        '                                    *(UINT32 *)GEN_OBJECT( iface )->values[6].bytes, ~0u, result );\n',
    'gen_Windows_UI_ViewManagement_ApplicationViewTransferContext_IApplicationViewTransferContextStatics_get_DataPackageFormatId':
        '    return WindowsCreateString( L"ApplicationViewTransferContext", 30, result );\n',
}
def is_property(m):
    return bool(m['flags'] & 0x0800 and re.match(r'^(get|put|add|remove)_', m['name']))


# enums whose "no" answers a check: ProtectionCapabilities.IsTypeSupported -> NotSupported
NO_ENUMS = {'Windows.Media.Protection.ProtectionCapabilityResult': 'NotSupported (0)'}


def answer_body(m):
    """A body for a method that isn't a property, when its answer can be "no": a request that completes declined
    (IAsyncOperation<bool> false), or a check that is false (Exists). None otherwise: the method is a stub."""
    r = m['ret']
    # a report to the system (PlayToReceiver.NotifyPaused, MediaStreamSource.NotifyError): taken, nothing to do
    if m['name'].startswith('Notify') and r.kind == 'prim' and r.name == 'void' and not any(a[2] & 2 for a in m['args']):
        return '    return S_OK;\n'
    # starting or stopping something that has nothing to run (PlayToReceiver.StartAsync): done at once
    if re.match(r'^(Start|Stop)Async$', m['name']) and r.kind == 'named' and r.name == 'Windows.Foundation.IAsyncAction' \
       and not m['args']:
        return '    return completed_action( (void **)result );\n'
    if r.kind == 'named' and r.name in NO_ENUMS:
        return '    *result = 0;   /* %s */\n    return S_OK;\n' % NO_ENUMS[r.name]
    if r.kind == 'generic' and r.name == 'Windows.Foundation.IAsyncOperation`1' and len(r.args) == 1 and \
       r.args[0].kind == 'prim' and r.args[0].name == 'boolean':
        return '    return completed_bool_operation( FALSE, (void **)result );\n'
    if r.kind == 'prim' and r.name == 'boolean':
        return '    *result = FALSE;\n    return S_OK;\n'
    return None


# classes whose Create* methods may leave out arguments no property keeps (ViewModePreferences.CreateDefault( mode ))
CREATOR_LOOSE = {'Windows.UI.ViewManagement.ViewModePreferences'}


def is_creator(m, full):
    """a static method that makes an object of its class (JumpListItem.CreateWithArguments, ViewModePreferences.
    CreateDefault): it sets the properties its arguments are named after, and leaves out the others"""
    r = m['ret']
    return m['name'].startswith('Create') and r.kind == 'named' and r.name == full and \
        not full.startswith('Windows.UI.Composition.') and \
        not any(a[1].kind in ('array', 'byref') or a[2] & 2 for a in m['args'])


# classes whose read-only collections Windows leaves null until it fills them in (map event args made by apps)
NULL_COLLECTIONS = ('Windows.UI.Xaml.Controls.Maps.',)


def needs_stub(m):
    return not is_property(m) and answer_body(m) is None


# property values a new object starts with on Windows (found with scripts/winrt-difftest.py), by class and property:
# a C initializer for a value, the text for a string, the class to activate for an object
DEFAULTS = {
    'Windows.Media.Capture.CameraCaptureUI': {
        'PhotoSettings': 'Windows.Media.Capture.CameraCaptureUIPhotoCaptureSettings',
        'VideoSettings': 'Windows.Media.Capture.CameraCaptureUIVideoCaptureSettings'},
    'Windows.Media.Capture.CameraCaptureUIPhotoCaptureSettings': {'AllowCropping': 'TRUE'},
    'Windows.Media.Capture.CameraCaptureUIVideoCaptureSettings': {'AllowTrimming': 'TRUE'},
    'Windows.Media.Core.FaceDetectionEffectDefinition': {
        'ActivatableClassId': 'Windows.Media.Core.FaceDetectionEffect',
        'Properties': 'Windows.Foundation.Collections.PropertySet',
        'DetectionMode': '2'},
    'Windows.Services.Store.StorePackageInstallOptions': {'AllowForcedAppRestart': 'TRUE'},
    'Windows.UI.Shell.WindowTab': {'Group': 'Windows.UI.Shell.WindowTabGroup'},
    'Windows.ApplicationModel.UserActivities.UserActivity': {
        'VisualElements': 'Windows.ApplicationModel.UserActivities.UserActivityVisualElements'},
    'Windows.Data.Pdf.PdfPageRenderOptions': {
        'BackgroundColor': '{ 255, 255, 255, 255 }',
        'IsIgnoringHighContrast': 'TRUE',
        'BitmapEncoderId': '{0x27949969,0x876a,0x41d7,{0x94,0x47,0x56,0x8f,0x6a,0x35,0xa4,0xdc}}'},
    'Windows.Storage.Provider.StorageProviderSearchResult': {
        'RequestedProperties': 'Windows.Foundation.Collections.PropertySet'},
    'Windows.Storage.Provider.StorageProviderSuggestionResult': {
        'RequestedProperties': 'Windows.Foundation.Collections.PropertySet', 'Kind': '3'},
    'Windows.System.Diagnostics.Telemetry.PlatformTelemetryRegistrationSettings': {'StorageSize': '8388608'},
    'Windows.Devices.WiFiDirect.WiFiDirectConnectionParameters': {'GroupOwnerIntent': '14'},
    'Windows.Media.Casting.CastingDevicePicker': {
        'Filter': 'Windows.Media.Casting.CastingDevicePickerFilter',
        'Appearance': 'Windows.Devices.Enumeration.DevicePickerAppearance'},
    'Windows.Media.Core.DataCue': {'Properties': 'Windows.Foundation.Collections.PropertySet'},
    'Windows.Media.Core.TimedTextRegion': {'DisplayAlignment': '2'},
    'Windows.Media.Core.TimedTextStyle': {
        'FontWeight': '{ 400 }', 'LineAlignment': '2',
        'Ruby': 'Windows.Media.Core.TimedTextRuby', 'Bouten': 'Windows.Media.Core.TimedTextBouten'},
    'Windows.Media.Devices.AdvancedPhotoCaptureSettings': {'Mode': '1'},
    'Windows.Media.Devices.DigitalWindowBounds': {'Scale': '1.0'},
    'Windows.Media.Devices.RegionOfInterest': {'Weight': '100'},
    'Windows.Media.Effects.VideoTransformEffectDefinition': {
        'ActivatableClassId': 'Windows.Media.Effects.VideoTransformEffect',
        'Properties': 'Windows.Foundation.Collections.PropertySet',
        'SphericalProjection': 'Windows.Media.Effects.VideoTransformSphericalProjection'},
    'Windows.Media.Protection.MediaProtectionManager': {'Properties': 'Windows.Foundation.Collections.PropertySet'},
    'Windows.Media.PlayTo.PlayToReceiver': {'Properties': 'Windows.Foundation.Collections.PropertySet'},
    'Windows.Networking.ServiceDiscovery.Dnssd.DnssdRegistrationResult': {'Status': '1'},
    'Windows.Media.Devices.Core.FrameController': {
        'ExposureControl': 'Windows.Media.Devices.Core.FrameExposureControl',
        'ExposureCompensationControl': 'Windows.Media.Devices.Core.FrameExposureCompensationControl',
        'IsoSpeedControl': 'Windows.Media.Devices.Core.FrameIsoSpeedControl',
        'FocusControl': 'Windows.Media.Devices.Core.FrameFocusControl',
        'FlashControl': 'Windows.Media.Devices.Core.FrameFlashControl'},
}

# classes apps can't create, made only as the value of another class's property (DEFAULTS)
INTERNAL = {'Windows.Media.Capture.CameraCaptureUIPhotoCaptureSettings',
            'Windows.Media.Capture.CameraCaptureUIVideoCaptureSettings',
            'Windows.Media.Core.TimedTextRuby', 'Windows.Media.Core.TimedTextBouten',
            'Windows.Media.Effects.VideoTransformSphericalProjection',
            'Windows.Media.Devices.Core.FrameExposureControl', 'Windows.Media.Devices.Core.FrameExposureCompensationControl',
            'Windows.Media.Devices.Core.FrameIsoSpeedControl', 'Windows.Media.Devices.Core.FrameFocusControl',
            'Windows.Media.Devices.Core.FrameFlashControl',
            'Windows.Media.Casting.CastingDevicePickerFilter', 'Windows.Devices.Enumeration.DevicePickerAppearance',
            'Windows.ApplicationModel.UserActivities.UserActivityVisualElements'}

# interfaces a class lists that its objects leave out (Windows' DnssdRegistrationResult doesn't answer IStringable)
DROP_IFACES = {
    'Windows.Networking.ServiceDiscovery.Dnssd.DnssdRegistrationResult': {'Windows.Foundation.IStringable'},
    'Windows.Networking.ServiceDiscovery.Dnssd.DnssdServiceInstance': {'Windows.Foundation.IStringable'},
}

# constructor arguments named differently from their property
ARG_ALIASES = {'props': 'properties'}
# a constructor argument named differently from the property it sets, in one class: 'Class.argument' -> property
CLASS_ARG_ALIASES = {
    'Windows.Devices.Printers.IppTextWithLanguage.text': 'value',
    'Windows.ApplicationModel.Payments.PaymentShippingOption.selected': 'isselected',
    'Windows.ApplicationModel.Background.PhoneTrigger.type': 'triggertype',
    'Windows.Graphics.Printing.PrintPageRange.firstpage': 'firstpagenumber',
    'Windows.Graphics.Printing.PrintPageRange.lastpage': 'lastpagenumber',
    'Windows.Devices.Geolocation.Geocircle.position': 'center',
    'Windows.Devices.Display.Core.DisplayPrimaryDescription.pixelformat': 'format',
    'Windows.Management.Update.Cluster.UpdateOperationResult.status': 'statuscode',
    'Windows.Management.Update.WindowsSoftwareUpdateProviderActionResult.actionresult': 'result',
}

class ObjGen(xgen.Gen):
    static_ifaces = set()

    def __init__(self, winmd, tree, reg=None):
        own = os.path.join(tree, OWN)
        if os.path.exists(own): os.rename(own, own + '.old2')
        try: super().__init__(winmd, tree)
        finally:
            if os.path.exists(own + '.old2'): os.rename(own + '.old2', own)
        if reg:
            # by other DLLs: what twinapi.appcore registered comes from its classes.idl (or an older build)
            for m in re.finditer(r'^\[Software\\\\Microsoft\\\\WindowsRuntime\\\\ActivatableClassId\\\\([^\]\\]+)\][^\[]*?'
                                 r'"DllPath"="([^"]*)"', open(reg, errors='replace').read(), re.M):
                if not m.group(2).lower().endswith('twinapi.appcore.dll'): self.registered.add(m.group(1))
        # the classes this script registered itself (its section of twinapi.appcore's classes.idl) are still its own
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

    def default_constructible(self, idx):
        for v in self.w.attr((0x02, idx + 1), 'ActivatableAttribute'):
            try: s, _ = attr_string(v, 2)
            except Exception: s = None
            if s and s in self.w.types: continue   # a factory interface: constructors with arguments
            return True
        return False

    def value_size(self, t):
        sizes = {'boolean': 1, 'WCHAR': 2, 'INT8': 1, 'BYTE': 1, 'INT16': 2, 'UINT16': 2, 'INT32': 4, 'UINT32': 4,
                 'INT64': 8, 'UINT64': 8, 'FLOAT': 4, 'DOUBLE': 8, 'GUID': 16}
        if t.kind == 'prim': return sizes.get(t.name)
        if t.kind == 'named' and self.kind_of(t.name) == 'enum': return 4
        if t.kind == 'named' and self.kind_of(t.name) == 'struct':
            total = 0
            for flags, _, ft, _ in self.w.fields(self.w.types[t.name]):
                if flags & 0x10: continue
                s = self.value_size(ft)
                if s is None: return None
                total = (total + min(s, 8) - 1) // min(s, 8) * min(s, 8) + s   # aligned to the field (at most 8)
            return (total + 7) // 8 * 8
        return None

    def object_vector(self, t):
        """the C names of IIterable, IIterator, IVector and IVectorView of T for an IVector<T> of objects, else None"""
        from winmd2idl import Type
        if t.kind != 'generic' or t.name != 'Windows.Foundation.Collections.IVector`1' or len(t.args) != 1: return None
        a = t.args[0]
        if a.kind != 'named' or self.kind_of(a.name) not in ('runtimeclass', 'interface'): return None
        names = []
        for g in ('IIterable`1', 'IIterator`1', 'IVector`1', 'IVectorView`1'):
            try: u = self.piid(Type('generic', 'Windows.Foundation.Collections.' + g, [a]))
            except KeyError: return None
            c = 'gen_PIID_%s' % u.replace('-', '_')
            self.guids[c] = u
            names.append(c)
        return tuple(names)

    def value_vector(self, t):
        """(value kind, the C names of IIterable, IIterator, IVector and IVectorView of T, is a view) for an IVector<T>
        or IVectorView<T> of values value_vector.c keeps (strings, 32-bit integers and enums, booleans, 64-bit
        integers, DateTime and TimeSpan), else None"""
        from winmd2idl import Type
        if t.kind != 'generic' or len(t.args) != 1: return None
        if t.name not in ('Windows.Foundation.Collections.IVector`1', 'Windows.Foundation.Collections.IVectorView`1'):
            return None
        a = t.args[0]
        prims = {'HSTRING': 'VALUE_HSTRING', 'INT32': 'VALUE_INT32', 'UINT32': 'VALUE_INT32', 'boolean': 'VALUE_BOOLEAN',
                 'INT64': 'VALUE_INT64', 'UINT64': 'VALUE_INT64'}
        if a.kind == 'prim': kind = prims.get(a.name)
        elif a.kind == 'named' and a.name in ('Windows.Foundation.DateTime', 'Windows.Foundation.TimeSpan'): kind = 'VALUE_INT64'
        elif a.kind == 'named' and self.kind_of(a.name) == 'enum': kind = 'VALUE_INT32'
        else: kind = None
        if not kind: return None
        names = []
        for g in ('IIterable`1', 'IIterator`1', 'IVector`1', 'IVectorView`1'):
            try: u = self.piid(Type('generic', 'Windows.Foundation.Collections.' + g, [a]))
            except KeyError: return None
            c = 'gen_PIID_%s' % u.replace('-', '_')
            self.guids[c] = u
            names.append(c)
        return kind, tuple(names), t.name.endswith('IVectorView`1')

    def prop_kind(self, t):
        if t.kind == 'prim' and t.name == 'HSTRING': return 'STR'
        if t.kind == 'prim' and t.name == 'IInspectable': return 'OBJ'
        if t.kind == 'generic': return 'OBJ'
        if t.kind == 'named' and self.kind_of(t.name) in ('runtimeclass', 'interface', 'delegate'): return 'OBJ'
        s = self.value_size(t)
        if s is not None and s <= MAX_VALUE: return 'VAL'
        return None

    def base_class(self, idx):
        """the class a runtime class derives from, None for System.Object"""
        r = self.w.md.tables[0x02][idx]
        if not r[3][1]: return None
        b = self.w.typename_of(r[3])
        return None if not b or b == 'System.Object' else b

    def classes(self):
        out = []
        for full, idx in sorted(self.w.types.items()):
            if not full.startswith('Windows.') or self.w.kind(idx) != 'runtimeclass': continue
            # XAML's own classes are windows.ui.xaml's, except the map control's plain ones (event args, tile
            # requests): Windows makes those in Windows.UI.Xaml.Maps.dll, not as DependencyObjects
            if full.startswith('Windows.UI.Xaml') and not (full.startswith('Windows.UI.Xaml.Controls.Maps.') and
                                                         not self.base_class(idx)):
                continue
            if full in self.registered: continue
            factories = []
            for v in self.w.attr((0x02, idx + 1), 'ActivatableAttribute'):
                try: f, _ = attr_string(v, 2)
                except Exception: f = None
                if f and f in self.w.types and self.w.kind(self.w.types[f]) == 'interface' and f not in self.have_vtable:
                    factories.append(f)
            for v in self.w.attr((0x02, idx + 1), 'StaticAttribute'):
                try: f, _ = attr_string(v, 2)
                except Exception: f = None
                if f and f in self.w.types and self.w.kind(self.w.types[f]) == 'interface' and f not in self.have_vtable:
                    self.static_ifaces.add(f)
                    factories.append(f)
            if not [f for f in factories if f not in self.static_ifaces] and not self.default_constructible(idx) and \
               full not in INTERNAL and not any(is_creator(m, full) for f in factories for m in self.w.methods(self.w.types[f])):
                continue
            ifaces, ok = [], True
            for iface, ii in self.w.ifaces[idx]:
                t = self.w.typespec(iface)
                if t.kind == 'named' and t.name in DROP_IFACES.get(full, ()): continue
                if t.kind != 'named' or t.name not in self.w.types:
                    ok = False
                    break
                if t.name in self.have_vtable:
                    ok = False
                    break
                ms = self.w.methods(self.w.types[t.name])
                ifaces.append((t.name, bool(self.w.attr(ii, 'DefaultAttribute')), ms))
            if not ok or not ifaces: continue
            # mostly properties: a few other methods (Show, CreateDownload, ...) are stubs
            props = sum(1 for _, _, ms in ifaces for m in ms if not needs_stub(m))
            other = sum(1 for _, _, ms in ifaces for m in ms if needs_stub(m))
            if other and (other > MAX_OTHER or props < 2 * other): continue
            ifaces.sort(key=lambda x: not x[1])   # the default interface first
            out.append((full, ifaces, factories, self.default_constructible(idx)))
        return out

    def run_objects(self):
        bodies, tables, classes = [], [], []
        for full, ifaces, factories, default_ctor in self.classes():
            cname = full.replace('.', '_')
            props = {}   # name -> (index, kind, ctype)
            auto_defaults = {}
            entries, real, stubs, class_bodies, class_tables, class_guids = [], 0, 0, [], [], {}
            for s, default, ms in ifaces:
                short = s.rsplit('.', 1)[1]
                self.short_used[short] += 1
                iname = short if self.short_used[short] == 1 else '%s_%d' % (short, self.short_used[short])
                setters = {m['name'][4:] for m in ms if m['name'].startswith('put_')}
                for oms in ifaces:
                    setters |= {m['name'][4:] for m in oms[2] if m['name'].startswith('put_')}
                fns = []
                for m in ms:
                    name = m['name']
                    if 'OverloadAttribute' in m['attrs']: name = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
                    fn = 'gen_%s_%s_%s' % (cname, iname, name)
                    fns.append(fn)
                    sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, ''.join(', ' + p for p in self.params(m)))
                    stub = '%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig
                    if not is_property(m):
                        body = BODIES.get(fn) or answer_body(m)
                        if body:
                            class_bodies.append('%s\n{\n    TRACE( "iface %%p\\n", iface );\n%s}\n' % (sig, body))
                            real += 1
                        else:
                            class_bodies.append(stub)
                            stubs += 1
                        continue
                    op, prop = re.match(r'^(get|put|add|remove)_(\w+)$', m['name']).groups()
                    if op in ('add', 'remove'):
                        key = 'event:' + prop
                        if key not in props: props[key] = (len(props), 'EVENT', None)
                        class_bodies.append('GEN_%s( %s, %d )\n' % ('ADD' if op == 'add' else 'REMOVE', fn, props[key][0]))
                        real += 1
                        continue
                    t = m['ret'] if op == 'get' else m['args'][0][1]
                    kind = self.prop_kind(t)
                    auto = None
                    if op == 'get' and t.kind == 'generic' and prop not in setters:
                        # an empty collection: a string map is a StringMap, whose default interface it is
                        if t.name == 'Windows.Foundation.Collections.IMap`2' and \
                           all(a.kind == 'prim' and a.name == 'HSTRING' for a in t.args):
                            auto = 'Windows.Foundation.Collections.StringMap'
                        elif full.startswith(NULL_COLLECTIONS): pass   # read back as null, as on Windows
                        elif self.object_vector(t):
                            # an empty IVector of objects, made the first time it is read
                            # (CastingDevicePickerFilter.SupportedCastingSources)
                            if prop not in props: props[prop] = (len(props), 'OBJ', self.ctype(t))
                            if props[prop][1] == 'OBJ':
                                iids = self.object_vector(t)
                                class_bodies.append(
                                    '%s\n{\n    static const struct vector_iids iids = { &%s, &%s, &%s, &%s };\n'
                                    '    IInspectable **slot = &GEN_OBJECT( iface )->values[%d].object, *vector;\n'
                                    '    HRESULT hr;\n\n    TRACE( "iface %%p\\n", iface );\n    if (!result) return E_POINTER;\n'
                                    '    if (!*slot)\n    {\n'
                                    '        if (FAILED(hr = object_vector_create( &iids, (void **)&vector ))) return hr;\n'
                                    '        if (InterlockedCompareExchangePointer( (void **)slot, vector, NULL )) IInspectable_Release( vector );\n'
                                    '    }\n    IInspectable_AddRef( (*result = *slot) );\n    return S_OK;\n}\n'
                                    % ((sig,) + iids + (props[prop][0],)))
                                real += 1
                                continue
                            kind = None
                        elif self.value_vector(t):
                            # an empty IVector of values (or a view of one), made the first time it is read
                            # (FindAppointmentsOptions.CalendarIds)
                            if prop not in props: props[prop] = (len(props), 'OBJ', self.ctype(t))
                            if props[prop][1] == 'OBJ':
                                vkind, iids, view = self.value_vector(t)
                                class_bodies.append(
                                    '%s\n{\n    static const struct vector_iids iids = { &%s, &%s, &%s, &%s };\n\n'
                                    '    TRACE( "iface %%p\\n", iface );\n'
                                    '    return gen_value_vector( &GEN_OBJECT( iface )->values[%d].object, %s, &iids, %s, result );\n}\n'
                                    % ((sig,) + iids + (props[prop][0], vkind, 'TRUE' if view else 'FALSE')))
                                real += 1
                                continue
                            kind = None
                        else: kind = None
                    if kind is None and BODIES.get(fn):   # a property of our own making
                        class_bodies.append('%s\n{\n    TRACE( "iface %%p\\n", iface );\n%s}\n' % (sig, BODIES[fn]))
                        real += 1
                        continue
                    if kind is None:
                        class_bodies.append(stub)
                        stubs += 1
                        continue
                    if prop not in props: props[prop] = (len(props), kind, self.ctype(t))
                    if auto: auto_defaults[prop] = auto
                    i, pkind, ct = props[prop]
                    if pkind != kind:
                        class_bodies.append(stub)
                        stubs += 1
                        continue
                    if kind == 'VAL':
                        class_bodies.append('GEN_%s_VAL( %s, %d, %s )\n' % (op.upper(), fn, i, self.ctype(t)))
                    else:
                        class_bodies.append('GEN_%s_%s( %s, %d )\n' % (op.upper(), kind, fn, i))
                    real += 1
                class_guids['IID_' + iname] = self.w.guid(self.w.types[s])
                class_tables.append('static void *gen_%s_%s_vtbl[] =\n{\n    GEN_IINSPECTABLE,\n%s\n};\n' % (
                    cname, iname, ',\n'.join('    (void *)%s' % f for f in fns)))
                entries.append((iname, cname))
            # constructors with arguments: each argument goes to the property of the same name
            fentries = []
            lower = {k.lower(): k for k in props if not k.startswith('event:')}
            # objects with nothing to read back (background triggers): the factories' arguments are only kept
            # where a property has their name
            marker = all(not ms for _, _, ms in ifaces)
            for f in factories:
                short = f.rsplit('.', 1)[1]
                self.short_used[short] += 1
                iname = short if self.short_used[short] == 1 else '%s_%d' % (short, self.short_used[short])
                fns = []
                for m in self.w.methods(self.w.types[f]):
                    name = m['name']
                    if 'OverloadAttribute' in m['attrs']: name = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
                    fn = 'gen_%s_%s_%s' % (cname, iname, name)
                    fns.append(fn)
                    sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, ''.join(', ' + p for p in self.params(m)))
                    creator = f in self.static_ifaces and is_creator(m, full)
                    if f in self.static_ifaces and not creator:
                        body = BODIES.get(fn) or answer_body(m)
                        if body:
                            class_bodies.append('%s\n{\n    TRACE( "iface %%p\\n", iface );\n%s}\n' % (sig, body))
                            real += 1
                        else:
                            class_bodies.append('%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig)
                            stubs += 1
                        continue
                    sets = []
                    for an, at, af in m['args']:
                        key = (lower.get(an.lower()) or lower.get(CLASS_ARG_ALIASES.get(full + '.' + an.lower(), '')) or
                               lower.get(ARG_ALIASES.get(an.lower(), '')))
                        if not key and (marker or creator and full in CREATOR_LOOSE): continue
                        kind = self.prop_kind(at) if at.kind != 'array' else None
                        if not key or kind is None or props[key][1] != kind or (kind == 'VAL' and self.ctype(at) != props[key][2]):
                            sets = None
                            break
                        i = props[key][0]
                        if kind == 'VAL': sets.append('    memcpy( impl->values[%d].bytes, &p_%s, sizeof(p_%s) );\n' % (i, an, an))
                        elif kind == 'STR': sets.append('    gen_put_string( &impl->values[%d].string, p_%s );\n' % (i, an))
                        else: sets.append('    gen_put_object( &impl->values[%d].object, (IInspectable *)p_%s );\n' % (i, an))
                    if sets is None or m['ret'].kind == 'array':
                        class_bodies.append('%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig)
                        stubs += 1
                        continue
                    class_bodies.append('%s\n{\n    struct gen_object *impl;\n    HRESULT hr;\n\n    TRACE( "iface %%p\\n", iface );\n'
                                        '    if (!result) return E_POINTER;\n    if (FAILED(hr = gen_create( &gen_%s_class, &impl ))) return hr;\n%s'
                                        '    *result = (void *)&impl->ifaces[0];\n    return S_OK;\n}\n' % (sig, cname, ''.join(sets)))
                    real += 1
                class_guids['IID_' + iname] = self.w.guid(self.w.types[f])
                class_tables.append('static void *gen_%s_%s_vtbl[] =\n{\n    GEN_FACTORY_IINSPECTABLE,\n%s\n};\n' % (
                    cname, iname, ',\n'.join('    (void *)%s' % f for f in fns)))
                fentries.append((iname, cname))
            if not real and stubs: continue
            bodies.append('static const struct gen_class gen_%s_class;\n' % cname)
            bodies.extend(class_bodies)
            self.guids.update(class_guids)
            tables.extend(class_tables)
            kinds = [k for _, (i, k, _) in sorted(props.items(), key=lambda x: x[1][0])] + EXTRA_VALUES.get(full, [])
            defaults = []
            for n, (prop, value) in enumerate(sorted(dict(auto_defaults, **DEFAULTS.get(full, {})).items())):
                i, kind, ct = props[prop]
                if kind == 'VAL':
                    bodies.append('static const %s gen_%s_default%d = %s;' % (ct, cname, n, value))
                    defaults.append('{ %d, &gen_%s_default%d, sizeof(gen_%s_default%d) }' % (i, cname, n, cname, n))
                elif kind == 'OBJ' and value in INTERNAL:
                    defaults.append('{ %d, NULL, 0, &gen_%s_class }' % (i, value.replace('.', '_')))
                else:
                    assert kind in ('STR', 'OBJ'), (full, prop)
                    defaults.append('{ %d, L"%s", 0 }' % (i, value.replace('\\', '\\\\').replace('"', '\\"')))
            if defaults:
                tables.append('static const struct gen_default gen_%s_defaults[] =\n{\n%s\n};\n' % (
                    cname, '\n'.join('    %s,' % d for d in defaults)))
            classes.append((full, cname, entries, kinds, fentries, default_ctor, len(defaults)))
        return bodies, tables, classes


HEADER = r'''/* Generated by scripts/winrt-objects-gen.py from Windows metadata: do not edit, run the script again.
 *
 * WinRT classes that are plain property holders (options, settings, records): an object keeps what the app puts in
 * each property and gives it back, and keeps the handlers of its events (not raised).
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
#include "roapi.h"

extern HRESULT completed_bool_operation( BOOL result, void **out );   /* extended_execution.c */
extern HRESULT completed_action( void **out );   /* current_app.c */
extern HRESULT background_download_create( IInspectable *uri, IInspectable *file, IInspectable *body, HSTRING method, INT32 cost_policy,
                                           HSTRING headers, IInspectable **result );   /* background_transfer.c */
extern HRESULT background_upload_create( IInspectable *uri, IInspectable *file, HSTRING method, INT32 cost_policy, HSTRING headers,
                                         IInspectable **result );
extern HRESULT background_header_set( HSTRING *list, HSTRING name, HSTRING value );
extern HRESULT background_current_downloads( IInspectable **result );
extern HRESULT background_task_register( HSTRING name, HSTRING entry_point, IInspectable *trigger, IInspectable *group, IInspectable **result );   /* background.c */
extern HRESULT background_group_tasks( HSTRING group, IInspectable **result );
extern HRESULT secondary_tiles_none( IInspectable **result );   /* launcher.c */
extern HRESULT camera_capture_file( void *iface, INT32 mode, IInspectable **result );   /* camera_capture_ui.c */
extern HRESULT user_activity_save( void *iface, IInspectable **result );   /* user_activity.c */
extern HRESULT user_activity_create_session( void *iface, IInspectable **result );
extern HRESULT core_window_dialog_show( HSTRING title, IInspectable *commands, UINT32 default_index, UINT32 cancel_index,
                                        IInspectable **result );   /* message_dialog.c */
struct vector_iids { const GUID *iterable, *iterator, *vector, *view; };
extern HRESULT object_vector_create( const struct vector_iids *iids, void **out );   /* vector.c */
enum value_kind { VALUE_INT32, VALUE_BOOLEAN, VALUE_INT64, VALUE_HSTRING };
extern HRESULT value_vector_create( enum value_kind kind, const struct vector_iids *iids, void **out );   /* value_vector.c */

#include "wine/debug.h"

WINE_DEFAULT_DEBUG_CHANNEL(twinapi);

typedef struct { INT64 Duration; } gen_TimeSpan;
'''

RUNTIME = r'''
#define GEN_MAX_VALUE @MAX@

enum gen_kind { GEN_VAL, GEN_STR, GEN_OBJ, GEN_EVENT };

struct gen_events
{
    IUnknown **handlers;
    UINT32 count;
};

union gen_value
{
    BYTE bytes[GEN_MAX_VALUE];
    HSTRING string;
    IInspectable *object;
    struct gen_events events;
};

struct gen_class;

struct gen_iface
{
    void **vtbl;
    struct gen_object *object;
};

struct gen_object
{
    LONG ref;
    const struct gen_class *cls;
    struct gen_iface ifaces[GEN_MAX_IFACES];
    union gen_value values[1];
};

struct gen_class_iface
{
    const GUID *iid;
    void **vtbl;
};

struct gen_class
{
    const WCHAR *name;
    UINT iface_count;
    const struct gen_class_iface *ifaces;
    UINT value_count;
    const BYTE *kinds;
    UINT factory_count;
    const struct gen_class_iface *factories;
    BOOL default_ctor;
    UINT default_count;
    const struct gen_default *defaults;
};

/* a property's value when the object is made, where Windows doesn't start it empty */
struct gen_default
{
    UINT index;
    const void *value;    /* GEN_VAL: the bytes; GEN_STR: the text; GEN_OBJ: the class to activate */
    UINT size;
    const struct gen_class *cls;   /* GEN_OBJ: a class of this file to make instead */
};

static HRESULT gen_create( const struct gen_class *cls, struct gen_object **out )
{
    struct gen_object *impl;
    UINT i;

    TRACE( "%s\n", debugstr_w(cls->name) );
    if (!(impl = calloc( 1, offsetof( struct gen_object, values[cls->value_count + 1] ) ))) return E_OUTOFMEMORY;
    impl->ref = 1;
    impl->cls = cls;
    for (i = 0; i < cls->iface_count; i++)
    {
        impl->ifaces[i].vtbl = cls->ifaces[i].vtbl;
        impl->ifaces[i].object = impl;
    }
    for (i = 0; i < cls->default_count; i++)
    {
        const struct gen_default *d = &cls->defaults[i];
        union gen_value *v = &impl->values[d->index];
        HSTRING name;

        switch (cls->kinds[d->index])
        {
        case GEN_VAL: memcpy( v->bytes, d->value, d->size ); break;
        case GEN_STR: WindowsCreateString( d->value, wcslen( d->value ), &v->string ); break;
        case GEN_OBJ:
            if (d->cls)
            {
                struct gen_object *object;
                if (SUCCEEDED(gen_create( d->cls, &object ))) v->object = (IInspectable *)&object->ifaces[0];
            }
            else if (SUCCEEDED(WindowsCreateString( d->value, wcslen( d->value ), &name )))
            {
                if (FAILED(RoActivateInstance( name, &v->object ))) v->object = NULL;
                WindowsDeleteString( name );
            }
            break;
        }
    }
    *out = impl;
    return S_OK;
}

/* the factory interfaces: on the class's activation factory, which is never released */
static HRESULT WINAPI gen_factory_iface_QueryInterface( void *iface, REFIID iid, void **out );
static ULONG WINAPI gen_factory_iface_AddRef( void *iface ) { return 2; }
static ULONG WINAPI gen_factory_iface_Release( void *iface ) { return 1; }
static HRESULT WINAPI gen_factory_iface_GetIids( void *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }
static HRESULT WINAPI gen_factory_iface_GetRuntimeClassName( void *iface, HSTRING *name ) { return E_NOTIMPL; }
static HRESULT WINAPI gen_factory_iface_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

#define GEN_FACTORY_IINSPECTABLE (void *)gen_factory_iface_QueryInterface, (void *)gen_factory_iface_AddRef, (void *)gen_factory_iface_Release, (void *)gen_factory_iface_GetIids, (void *)gen_factory_iface_GetRuntimeClassName, (void *)gen_factory_iface_GetTrustLevel

#define GEN_OBJECT( iface ) (((struct gen_iface *)(iface))->object)

static HRESULT WINAPI gen_QueryInterface( void *iface, REFIID iid, void **out )
{
    struct gen_object *impl = GEN_OBJECT( iface );
    UINT i;

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) || IsEqualGUID( iid, &IID_IAgileObject ))
    {
        *out = &impl->ifaces[0];
        InterlockedIncrement( &impl->ref );
        return S_OK;
    }
    for (i = 0; i < impl->cls->iface_count; i++)
    {
        if (!IsEqualGUID( iid, impl->cls->ifaces[i].iid )) continue;
        *out = &impl->ifaces[i];
        InterlockedIncrement( &impl->ref );
        return S_OK;
    }
    TRACE( "%s: %s not implemented, returning E_NOINTERFACE.\n", debugstr_w(impl->cls->name), debugstr_guid(iid) );
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG WINAPI gen_AddRef( void *iface )
{
    return InterlockedIncrement( &GEN_OBJECT( iface )->ref );
}

static ULONG WINAPI gen_Release( void *iface )
{
    struct gen_object *impl = GEN_OBJECT( iface );
    ULONG ref = InterlockedDecrement( &impl->ref );
    UINT i, j;

    if (ref) return ref;
    for (i = 0; i < impl->cls->value_count; i++)
    {
        union gen_value *v = &impl->values[i];
        switch (impl->cls->kinds[i])
        {
        case GEN_STR: WindowsDeleteString( v->string ); break;
        case GEN_OBJ: if (v->object) IInspectable_Release( v->object ); break;
        case GEN_EVENT:
            for (j = 0; j < v->events.count; j++) if (v->events.handlers[j]) IUnknown_Release( v->events.handlers[j] );
            free( v->events.handlers );
            break;
        }
    }
    free( impl );
    return 0;
}

static HRESULT WINAPI gen_GetIids( void *iface, ULONG *count, IID **iids )
{
    struct gen_object *impl = GEN_OBJECT( iface );
    UINT i;

    if (!(*iids = CoTaskMemAlloc( impl->cls->iface_count * sizeof(IID) ))) return E_OUTOFMEMORY;
    for (i = 0; i < impl->cls->iface_count; i++) (*iids)[i] = *impl->cls->ifaces[i].iid;
    *count = impl->cls->iface_count;
    return S_OK;
}

static HRESULT WINAPI gen_GetRuntimeClassName( void *iface, HSTRING *name )
{
    struct gen_object *impl = GEN_OBJECT( iface );
    return WindowsCreateString( impl->cls->name, wcslen( impl->cls->name ), name );
}

static HRESULT WINAPI gen_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

#define GEN_IINSPECTABLE (void *)gen_QueryInterface, (void *)gen_AddRef, (void *)gen_Release, (void *)gen_GetIids, (void *)gen_GetRuntimeClassName, (void *)gen_GetTrustLevel

#define GEN_GET_VAL( fn, index, type ) \
    static HRESULT WINAPI fn( void *iface, type *value ) \
    { \
        if (!value) return E_POINTER; \
        memcpy( value, GEN_OBJECT( iface )->values[index].bytes, sizeof(*value) ); \
        return S_OK; \
    }
#define GEN_PUT_VAL( fn, index, type ) \
    static HRESULT WINAPI fn( void *iface, type value ) \
    { \
        TRACE( "iface %p\n", iface ); \
        memcpy( GEN_OBJECT( iface )->values[index].bytes, &value, sizeof(value) ); \
        return S_OK; \
    }
#define GEN_GET_STR( fn, index ) \
    static HRESULT WINAPI fn( void *iface, HSTRING *value ) \
    { \
        if (!value) return E_POINTER; \
        return WindowsDuplicateString( GEN_OBJECT( iface )->values[index].string, value ); \
    }
#define GEN_PUT_STR( fn, index ) \
    static HRESULT WINAPI fn( void *iface, HSTRING value ) \
    { \
        return gen_put_string( &GEN_OBJECT( iface )->values[index].string, value ); \
    }
#define GEN_GET_OBJ( fn, index ) \
    static HRESULT WINAPI fn( void *iface, IInspectable **value ) \
    { \
        if (!value) return E_POINTER; \
        if ((*value = GEN_OBJECT( iface )->values[index].object)) IInspectable_AddRef( *value ); \
        return S_OK; \
    }
#define GEN_PUT_OBJ( fn, index ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *value ) \
    { \
        IInspectable **slot = &GEN_OBJECT( iface )->values[index].object; \
        TRACE( "iface %p, value %p\n", iface, value ); \
        if (value) IInspectable_AddRef( value ); \
        if (*slot) IInspectable_Release( *slot ); \
        *slot = value; \
        return S_OK; \
    }
#define GEN_ADD( fn, index ) \
    static HRESULT WINAPI fn( void *iface, IUnknown *handler, EventRegistrationToken *token ) \
    { \
        return gen_event_add( &GEN_OBJECT( iface )->values[index].events, handler, token ); \
    }
#define GEN_REMOVE( fn, index ) \
    static HRESULT WINAPI fn( void *iface, EventRegistrationToken token ) \
    { \
        return gen_event_remove( &GEN_OBJECT( iface )->values[index].events, token ); \
    }

/* a property's IVector of values, empty until the app fills it, made the first time it is read; or a view of it */
static HRESULT gen_value_vector( IInspectable **slot, enum value_kind kind, const struct vector_iids *iids, BOOL view,
                                 IInspectable **result )
{
    IInspectable *vector;
    HRESULT hr;

    if (!result) return E_POINTER;
    if (!*slot)
    {
        if (FAILED(hr = value_vector_create( kind, iids, (void **)&vector ))) return hr;
        if (InterlockedCompareExchangePointer( (void **)slot, vector, NULL )) IInspectable_Release( vector );
    }
    /* IVector<T>::GetView */
    if (view) return ((HRESULT (WINAPI *)( IInspectable *, IInspectable ** ))(*(void ***)*slot)[8])( *slot, result );
    IInspectable_AddRef( (*result = *slot) );
    return S_OK;
}

static HRESULT gen_put_string( HSTRING *slot, HSTRING value )
{
    HSTRING copy;
    HRESULT hr;

    if (FAILED(hr = WindowsDuplicateString( value, &copy ))) return hr;
    WindowsDeleteString( *slot );
    *slot = copy;
    return S_OK;
}

static void gen_put_object( IInspectable **slot, IInspectable *value )
{
    if (value) IInspectable_AddRef( value );
    if (*slot) IInspectable_Release( *slot );
    *slot = value;
}

/* kept, not raised: nothing changes these objects but the app */
static HRESULT gen_event_add( struct gen_events *events, IUnknown *handler, EventRegistrationToken *token )
{
    IUnknown **handlers;
    UINT32 i;

    if (!handler || !token) return E_INVALIDARG;
    for (i = 0; i < events->count; i++) if (!events->handlers[i]) break;
    if (i == events->count)
    {
        if (!(handlers = realloc( events->handlers, (events->count + 1) * sizeof(*handlers) ))) return E_OUTOFMEMORY;
        events->handlers = handlers;
        events->count++;
    }
    events->handlers[i] = handler;
    IUnknown_AddRef( handler );
    token->value = i + 1;
    return S_OK;
}

static HRESULT gen_event_remove( struct gen_events *events, EventRegistrationToken token )
{
    UINT64 i = token.value - 1;

    if (token.value < 1 || i >= events->count || !events->handlers[i]) return S_OK;
    IUnknown_Release( events->handlers[i] );
    events->handlers[i] = NULL;
    return S_OK;
}
'''

TAIL = r'''
/* ---- the classes' activation factories ---- */

struct gen_factory_iface
{
    void **vtbl;
    struct gen_factory *factory;
};

struct gen_factory
{
    IActivationFactory IActivationFactory_iface;
    const struct gen_class *cls;
    struct gen_factory_iface ifaces[GEN_MAX_FACTORIES];
};

static HRESULT WINAPI gen_factory_QueryInterface( IActivationFactory *iface, REFIID iid, void **out )
{
    struct gen_factory *impl = CONTAINING_RECORD( iface, struct gen_factory, IActivationFactory_iface );
    UINT i;

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, &IID_IActivationFactory ))
    {
        *out = iface;
        return S_OK;
    }
    for (i = 0; i < impl->cls->factory_count; i++)
    {
        if (!IsEqualGUID( iid, impl->cls->factories[i].iid )) continue;
        *out = &impl->ifaces[i];
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}

static HRESULT WINAPI gen_factory_iface_QueryInterface( void *iface, REFIID iid, void **out )
{
    struct gen_factory_iface *impl = iface;
    return gen_factory_QueryInterface( &impl->factory->IActivationFactory_iface, iid, out );
}

static ULONG WINAPI gen_factory_AddRef( IActivationFactory *iface ) { return 2; }
static ULONG WINAPI gen_factory_Release( IActivationFactory *iface ) { return 1; }
static HRESULT WINAPI gen_factory_GetIids( IActivationFactory *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }

static HRESULT WINAPI gen_factory_GetRuntimeClassName( IActivationFactory *iface, HSTRING *name )
{
    struct gen_factory *impl = CONTAINING_RECORD( iface, struct gen_factory, IActivationFactory_iface );
    return WindowsCreateString( impl->cls->name, wcslen( impl->cls->name ), name );
}

static HRESULT WINAPI gen_factory_GetTrustLevel( IActivationFactory *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

static HRESULT WINAPI gen_factory_ActivateInstance( IActivationFactory *iface, IInspectable **instance )
{
    struct gen_factory *factory = CONTAINING_RECORD( iface, struct gen_factory, IActivationFactory_iface );
    struct gen_object *impl;
    HRESULT hr;

    *instance = NULL;
    if (!factory->cls->default_ctor) return E_NOTIMPL;   /* only constructors with arguments */
    if (FAILED(hr = gen_create( factory->cls, &impl ))) return hr;
    *instance = (IInspectable *)&impl->ifaces[0];
    return S_OK;
}

static const IActivationFactoryVtbl gen_factory_vtbl =
{
    gen_factory_QueryInterface, gen_factory_AddRef, gen_factory_Release, gen_factory_GetIids,
    gen_factory_GetRuntimeClassName, gen_factory_GetTrustLevel, gen_factory_ActivateInstance,
};

static int __cdecl gen_class_cmp( const void *a, const void *b )
{
    return wcscmp( a, (*(const struct gen_class *const *)b)->name );
}

/* the factory of a generated class, or NULL */
IActivationFactory *generated_object_factory( const WCHAR *class_name )
{
    static struct gen_factory *factories[ARRAY_SIZE(gen_class_list)];
    const struct gen_class *const *entry, *cls;
    struct gen_factory *impl;
    UINT index;

    if (!(entry = bsearch( class_name, gen_class_list, ARRAY_SIZE(gen_class_list), sizeof(*entry), gen_class_cmp ))) return NULL;
    cls = *entry;
    index = entry - gen_class_list;
    if ((impl = factories[index])) return &impl->IActivationFactory_iface;
    if (!(impl = calloc( 1, sizeof(*impl) ))) return NULL;
    impl->IActivationFactory_iface.lpVtbl = &gen_factory_vtbl;
    impl->cls = cls;
    for (index = 0; index < cls->factory_count; index++)
    {
        impl->ifaces[index].vtbl = cls->factories[index].vtbl;
        impl->ifaces[index].factory = impl;
    }
    index = entry - gen_class_list;
    if (InterlockedCompareExchangePointer( (void **)&factories[index], impl, NULL ))
    {
        free( impl );
        impl = factories[index];
    }
    return &impl->IActivationFactory_iface;
}
'''


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if len(args) < 2: sys.exit(__doc__)
    g = ObjGen(args[0], args[1], args[2] if len(args) > 2 else None)
    bodies, tables, classes = g.run_objects()
    public = [c for c in classes if c[0] not in INTERNAL]
    if '--classes' in sys.argv:
        for c in public: print(c[0])
        return
    if '--classes-idl' in sys.argv:
        sys.stdout.write(MARKER + '\n' + xgen.classes_idl_section([c[0] for c in public], os.path.join(args[1], 'include')))
        return
    maxif = max(len(c[2]) for c in classes)
    maxfac = max(max(len(c[4]) for c in classes), 1)
    out = [HEADER, g.struct_defs(), '']
    for name, guid in g.guids.items(): out.append(xgen.guid_c(name, guid))
    out.append('\n#define GEN_MAX_IFACES %d\n#define GEN_MAX_FACTORIES %d' % (maxif, maxfac))
    out.append(RUNTIME.replace('@MAX@', str(MAX_VALUE)))
    out.extend(bodies)
    out.extend(tables)
    kind_c = {'VAL': 'GEN_VAL', 'STR': 'GEN_STR', 'OBJ': 'GEN_OBJ', 'EVENT': 'GEN_EVENT'}
    for full, cname, entries, kinds, fentries, default_ctor, ndefaults in classes:
        out.append('static const struct gen_class_iface gen_%s_ifaces[] =\n{\n%s\n};' % (
            cname, '\n'.join('    { &IID_%s, gen_%s_%s_vtbl },' % (i, c, i) for i, c in entries)))
        if fentries:
            out.append('static const struct gen_class_iface gen_%s_factories[] =\n{\n%s\n};' % (
                cname, '\n'.join('    { &IID_%s, gen_%s_%s_vtbl },' % (i, c, i) for i, c in fentries)))
        out.append('static const BYTE gen_%s_kinds[] = { %s };' % (cname, ', '.join(kind_c[k] for k in kinds) or '0'))
        out.append('static const struct gen_class gen_%s_class =\n    { L"%s", %d, gen_%s_ifaces, %d, gen_%s_kinds, %d, %s, %s, %d, %s };\n' % (
            cname, full, len(entries), cname, len(kinds), cname, len(fentries),
            'gen_%s_factories' % cname if fentries else 'NULL', 'TRUE' if default_ctor else 'FALSE',
            ndefaults, 'gen_%s_defaults' % cname if ndefaults else 'NULL'))
    out.append('static const struct gen_class *const gen_class_list[] =\n{')
    for c in sorted(public, key=lambda c: [ord(ch) for ch in c[0]]):
        out.append('    &gen_%s_class,' % c[1])
    out.append('};')
    out.append(TAIL)
    sys.stdout.write('\n'.join(out))


if __name__ == '__main__':
    main()
