/* CoreWindow input handlers: a code-only app (CoreApplication.Run with its own IFrameworkView) adds and removes
 * KeyDown, CharacterReceived and AcceleratorKeyActivated handlers the way games do between screens, then sends its
 * window key messages and checks that only the handlers still added are called. Games' intro videos listen for a key
 * to skip with a handler added after many others came and went. Then ApplicationView.TryResizeView and
 * SetPreferredMinSize resize the window (not in full screen), and leaving full screen gives back the size the app
 * asked for. Built with build.sh, run with run.sh. */
#define COBJMACROS
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_ApplicationModel_Core
#define WIDL_using_Windows_UI_Core
#define WIDL_using_Windows_UI_ViewManagement
#include <stdio.h>
#include <string.h>
#include <windows.h>
#include <initguid.h>
#include <winstring.h>
#include <roapi.h>
#include <windows.applicationmodel.core.h>
#include <windows.ui.core.h>
#include <windows.ui.viewmanagement.h>

static int checks, failures;
#define ARRAY_SIZE(a) (sizeof(a) / sizeof((a)[0]))
#define ok(cond, ...) do { checks++; if (!(cond)) { failures++; printf( "FAIL line %d: ", __LINE__ ); printf( __VA_ARGS__ ); } } while (0)

/* ICoreWindowInterop (corewindow.h), to find the window's HWND */
DEFINE_GUID(IID_ICoreWindowInterop_test, 0x45d64a29, 0xa63e, 0x4cb6, 0xb4, 0x98, 0x57, 0x81, 0xd2, 0x98, 0xcb, 0x4f);
typedef struct core_window_interop { const struct core_window_interop_vtbl *lpVtbl; } core_window_interop;
struct core_window_interop_vtbl
{
    HRESULT (WINAPI *QueryInterface)(core_window_interop *, REFIID, void **);
    ULONG (WINAPI *AddRef)(core_window_interop *);
    ULONG (WINAPI *Release)(core_window_interop *);
    HRESULT (WINAPI *get_WindowHandle)(core_window_interop *, HWND *);
};

/* ---- one event handler object for all three events: counts its calls ---- */
struct handler
{
    union
    {
        ITypedEventHandler_CoreWindow_KeyEventArgs key;
        ITypedEventHandler_CoreWindow_CharacterReceivedEventArgs chr;
        ITypedEventHandler_CoreDispatcher_AcceleratorKeyEventArgs accel;
    } iface;
    LONG ref;
    int calls;
    ICoreWindow *remove_from;      /* KeyDown: removes itself when called */
    EventRegistrationToken token;
};

static HRESULT WINAPI handler_QueryInterface( void *iface, REFIID iid, void **out )
{
    struct handler *h = iface;
    *out = h;
    InterlockedIncrement( &h->ref );
    return S_OK;
}
static ULONG WINAPI handler_AddRef( void *iface ) { return InterlockedIncrement( &((struct handler *)iface)->ref ); }
static ULONG WINAPI handler_Release( void *iface ) { return InterlockedDecrement( &((struct handler *)iface)->ref ); }

static HRESULT WINAPI key_Invoke( ITypedEventHandler_CoreWindow_KeyEventArgs *iface, ICoreWindow *sender, IKeyEventArgs *args )
{
    struct handler *h = (struct handler *)iface;
    h->calls++;
    if (h->remove_from) ICoreWindow_remove_KeyDown( h->remove_from, h->token );
    return S_OK;
}
static HRESULT WINAPI chr_Invoke( ITypedEventHandler_CoreWindow_CharacterReceivedEventArgs *iface, ICoreWindow *sender,
                                  ICharacterReceivedEventArgs *args )
{
    ((struct handler *)iface)->calls++;
    return S_OK;
}
static HRESULT WINAPI accel_Invoke( ITypedEventHandler_CoreDispatcher_AcceleratorKeyEventArgs *iface, ICoreDispatcher *sender,
                                    IAcceleratorKeyEventArgs *args )
{
    ((struct handler *)iface)->calls++;
    return S_OK;
}

static ITypedEventHandler_CoreWindow_KeyEventArgsVtbl key_vtbl =
    { (void *)handler_QueryInterface, (void *)handler_AddRef, (void *)handler_Release, key_Invoke };
static ITypedEventHandler_CoreWindow_CharacterReceivedEventArgsVtbl chr_vtbl =
    { (void *)handler_QueryInterface, (void *)handler_AddRef, (void *)handler_Release, chr_Invoke };
static ITypedEventHandler_CoreDispatcher_AcceleratorKeyEventArgsVtbl accel_vtbl =
    { (void *)handler_QueryInterface, (void *)handler_AddRef, (void *)handler_Release, accel_Invoke };

static void init_key( struct handler *h ) { memset( h, 0, sizeof(*h) ); h->iface.key.lpVtbl = &key_vtbl; h->ref = 1; }
static void init_chr( struct handler *h ) { memset( h, 0, sizeof(*h) ); h->iface.chr.lpVtbl = &chr_vtbl; h->ref = 1; }
static void init_accel( struct handler *h ) { memset( h, 0, sizeof(*h) ); h->iface.accel.lpVtbl = &accel_vtbl; h->ref = 1; }

static void press( HWND hwnd, UINT vkey, WCHAR ch )
{
    SendMessageW( hwnd, WM_KEYDOWN, vkey, 1 );
    if (ch) SendMessageW( hwnd, WM_CHAR, ch, 1 );
    SendMessageW( hwnd, WM_KEYUP, vkey, 0xc0000001 );
}

static void test_handlers( ICoreWindow *window )
{
    struct handler old_keys[20], skip, removed, self, old_chars[12], chr, old_accels[12], accel;
    ICoreAcceleratorKeys *keys;
    core_window_interop *interop;
    ICoreDispatcher *dispatcher;
    HWND hwnd = NULL;
    HRESULT hr;
    int i;

    hr = ICoreWindow_QueryInterface( window, &IID_ICoreWindowInterop_test, (void **)&interop );
    ok( hr == S_OK, "ICoreWindowInterop: %#lx\n", hr );
    if (FAILED(hr)) return;
    interop->lpVtbl->get_WindowHandle( interop, &hwnd );
    interop->lpVtbl->Release( interop );
    ok( IsWindow( hwnd ), "no window\n" );

    /* screens that came and went: more handlers than any fixed table, each removed again */
    for (i = 0; i < ARRAY_SIZE(old_keys); i++)
    {
        init_key( &old_keys[i] );
        hr = ICoreWindow_add_KeyDown( window, &old_keys[i].iface.key, &old_keys[i].token );
        ok( hr == S_OK, "add_KeyDown %d: %#lx\n", i, hr );
    }
    for (i = 0; i < ARRAY_SIZE(old_keys); i++)
    {
        hr = ICoreWindow_remove_KeyDown( window, old_keys[i].token );
        ok( hr == S_OK, "remove_KeyDown %d: %#lx\n", i, hr );
        ok( old_keys[i].ref == 1, "handler %d still referenced: %ld\n", i, old_keys[i].ref );
    }
    /* the video's skip key, one added and removed at once, and one that removes itself when called */
    init_key( &skip ); init_key( &removed ); init_key( &self );
    hr = ICoreWindow_add_KeyDown( window, &skip.iface.key, &skip.token );
    ok( hr == S_OK, "add_KeyDown skip: %#lx\n", hr );
    ICoreWindow_add_KeyDown( window, &removed.iface.key, &removed.token );
    ICoreWindow_add_KeyDown( window, &self.iface.key, &self.token );
    self.remove_from = window;
    ICoreWindow_remove_KeyDown( window, removed.token );

    for (i = 0; i < ARRAY_SIZE(old_chars); i++)
    {
        init_chr( &old_chars[i] );
        ICoreWindow_add_CharacterReceived( window, &old_chars[i].iface.chr, &old_chars[i].token );
        ICoreWindow_remove_CharacterReceived( window, old_chars[i].token );
    }
    init_chr( &chr );
    hr = ICoreWindow_add_CharacterReceived( window, &chr.iface.chr, &chr.token );
    ok( hr == S_OK, "add_CharacterReceived: %#lx\n", hr );

    hr = ICoreWindow_get_Dispatcher( window, &dispatcher );
    ok( hr == S_OK, "get_Dispatcher: %#lx\n", hr );
    hr = ICoreDispatcher_QueryInterface( dispatcher, &IID_ICoreAcceleratorKeys, (void **)&keys );
    ok( hr == S_OK, "ICoreAcceleratorKeys: %#lx\n", hr );
    for (i = 0; i < ARRAY_SIZE(old_accels); i++)
    {
        init_accel( &old_accels[i] );
        ICoreAcceleratorKeys_add_AcceleratorKeyActivated( keys, &old_accels[i].iface.accel, &old_accels[i].token );
        ICoreAcceleratorKeys_remove_AcceleratorKeyActivated( keys, old_accels[i].token );
    }
    init_accel( &accel );
    hr = ICoreAcceleratorKeys_add_AcceleratorKeyActivated( keys, &accel.iface.accel, &accel.token );
    ok( hr == S_OK, "add_AcceleratorKeyActivated: %#lx\n", hr );

    press( hwnd, VK_ESCAPE, 0x1b );
    press( hwnd, VK_RETURN, '\r' );
    press( hwnd, VK_SPACE, ' ' );

    ok( skip.calls == 3, "skip handler called %d times\n", skip.calls );
    ok( self.calls == 1, "self-removing handler called %d times\n", self.calls );
    ok( removed.calls == 0, "removed handler called %d times\n", removed.calls );
    for (i = 0; i < ARRAY_SIZE(old_keys); i++) ok( !old_keys[i].calls, "old KeyDown %d called %d times\n", i, old_keys[i].calls );
    ok( chr.calls == 3, "CharacterReceived called %d times\n", chr.calls );
    for (i = 0; i < ARRAY_SIZE(old_chars); i++) ok( !old_chars[i].calls, "old CharacterReceived %d called\n", i );
    /* key down, character and key up for each key */
    ok( accel.calls == 9, "AcceleratorKeyActivated called %d times\n", accel.calls );
    for (i = 0; i < ARRAY_SIZE(old_accels); i++) ok( !old_accels[i].calls, "old AcceleratorKeyActivated %d called\n", i );

    ICoreWindow_remove_KeyDown( window, skip.token );
    ICoreWindow_remove_CharacterReceived( window, chr.token );
    ICoreAcceleratorKeys_remove_AcceleratorKeyActivated( keys, accel.token );
    ok( skip.ref == 1 && chr.ref == 1 && accel.ref == 1 && self.ref == 1, "handlers still referenced: %ld %ld %ld %ld\n",
        skip.ref, chr.ref, accel.ref, self.ref );
    ICoreAcceleratorKeys_Release( keys );
    ICoreDispatcher_Release( dispatcher );
}

/* ---- the app's view ---- */
static ICoreWindow *app_window;

static void pump( DWORD ms )
{
    DWORD start = GetTickCount();
    MSG msg;

    while (GetTickCount() - start < ms)
    {
        while (PeekMessageW( &msg, NULL, 0, 0, PM_REMOVE )) { TranslateMessage( &msg ); DispatchMessageW( &msg ); }
        Sleep( 10 );
    }
}

static SIZE client_size( HWND hwnd )
{
    RECT rect;
    SIZE size;

    GetClientRect( hwnd, &rect );
    size.cx = rect.right;
    size.cy = rect.bottom;
    return size;
}

/* ApplicationView.TryResizeView resizes the window, not in full screen; SetPreferredMinSize is its smallest size. */
static void test_resize( ICoreWindow *window )
{
    IApplicationViewStatics2 *statics;
    core_window_interop *interop;
    IApplicationView *view;
    IApplicationView3 *view3;
    Size size;
    boolean full, done;
    HSTRING name;
    HWND hwnd = NULL;
    SIZE client;
    HRESULT hr;

    if (SUCCEEDED(ICoreWindow_QueryInterface( window, &IID_ICoreWindowInterop_test, (void **)&interop )))
    {
        interop->lpVtbl->get_WindowHandle( interop, &hwnd );
        interop->lpVtbl->Release( interop );
    }
    ok( hwnd != NULL, "no HWND\n" );
    WindowsCreateString( RuntimeClass_Windows_UI_ViewManagement_ApplicationView,
                         wcslen( RuntimeClass_Windows_UI_ViewManagement_ApplicationView ), &name );
    hr = RoGetActivationFactory( name, &IID_IApplicationViewStatics2, (void **)&statics );
    WindowsDeleteString( name );
    ok( hr == S_OK, "ApplicationView statics: %#lx\n", hr );
    if (FAILED(hr) || !hwnd) return;
    hr = IApplicationViewStatics2_GetForCurrentView( statics, &view );
    IApplicationViewStatics2_Release( statics );
    ok( hr == S_OK, "GetForCurrentView: %#lx\n", hr );
    if (FAILED(hr)) return;
    hr = IApplicationView_QueryInterface( view, &IID_IApplicationView3, (void **)&view3 );
    IApplicationView_Release( view );
    ok( hr == S_OK, "IApplicationView3: %#lx\n", hr );
    if (FAILED(hr)) return;

    full = FALSE;
    IApplicationView3_get_IsFullScreenMode( view3, &full );
    if (full)
    {
        size.Width = 800; size.Height = 600;
        done = TRUE;
        IApplicationView3_TryResizeView( view3, size, &done );
        ok( !done, "TryResizeView worked in full screen\n" );
        IApplicationView3_ExitFullScreenMode( view3 );
        pump( 500 );
    }

    size.Width = 400; size.Height = 300;
    IApplicationView3_SetPreferredMinSize( view3, size );

    size.Width = 800; size.Height = 600;
    done = FALSE;
    IApplicationView3_TryResizeView( view3, size, &done );
    pump( 300 );
    client = client_size( hwnd );
    ok( done, "TryResizeView 800x600 failed\n" );
    ok( client.cx == 800 && client.cy == 600, "800x600 gave %ldx%ld\n", client.cx, client.cy );

    size.Width = 100; size.Height = 100;
    done = FALSE;
    IApplicationView3_TryResizeView( view3, size, &done );
    pump( 300 );
    client = client_size( hwnd );
    ok( done, "TryResizeView 100x100 failed\n" );
    ok( client.cx == 400 && client.cy == 300, "100x100 gave %ldx%ld, not the minimum 400x300\n", client.cx, client.cy );

    size.Width = 100000; size.Height = 100000;
    done = TRUE;
    IApplicationView3_TryResizeView( view3, size, &done );
    ok( !done, "TryResizeView bigger than the screen worked\n" );

    size.Width = 640; size.Height = 480;
    IApplicationView3_TryResizeView( view3, size, &done );
    pump( 300 );
    done = FALSE;
    IApplicationView3_TryEnterFullScreenMode( view3, &done );
    pump( 500 );
    ok( done, "TryEnterFullScreenMode failed\n" );
    size.Width = 800; size.Height = 600;
    done = TRUE;
    IApplicationView3_TryResizeView( view3, size, &done );
    ok( !done, "TryResizeView worked in full screen\n" );
    IApplicationView3_ExitFullScreenMode( view3 );
    pump( 500 );
    client = client_size( hwnd );
    ok( client.cx == 640 && client.cy == 480, "leaving full screen gave %ldx%ld, not 640x480\n", client.cx, client.cy );
    IApplicationView3_Release( view3 );
}

static HRESULT WINAPI view_QueryInterface( IFrameworkView *iface, REFIID iid, void **out ) { *out = iface; return S_OK; }
static ULONG WINAPI view_AddRef( IFrameworkView *iface ) { return 2; }
static ULONG WINAPI view_Release( IFrameworkView *iface ) { return 1; }
static HRESULT WINAPI view_GetIids( IFrameworkView *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }
static HRESULT WINAPI view_GetRuntimeClassName( IFrameworkView *iface, HSTRING *name ) { return E_NOTIMPL; }
static HRESULT WINAPI view_GetTrustLevel( IFrameworkView *iface, TrustLevel *level ) { *level = BaseTrust; return S_OK; }
static HRESULT WINAPI view_Initialize( IFrameworkView *iface, ICoreApplicationView *view ) { return S_OK; }
static HRESULT WINAPI view_SetWindow( IFrameworkView *iface, ICoreWindow *window )
{
    app_window = window;
    ICoreWindow_AddRef( window );
    return S_OK;
}
static HRESULT WINAPI view_Load( IFrameworkView *iface, HSTRING entry ) { return S_OK; }
static HRESULT WINAPI view_Run( IFrameworkView *iface )
{
    test_handlers( app_window );
    test_resize( app_window );
    return S_OK;
}
static HRESULT WINAPI view_Uninitialize( IFrameworkView *iface ) { return S_OK; }

static IFrameworkViewVtbl view_vtbl =
{
    view_QueryInterface, view_AddRef, view_Release, view_GetIids, view_GetRuntimeClassName, view_GetTrustLevel,
    view_Initialize, view_SetWindow, view_Load, view_Run, view_Uninitialize,
};
static IFrameworkView app_view = { &view_vtbl };

static HRESULT WINAPI source_QueryInterface( IFrameworkViewSource *iface, REFIID iid, void **out ) { *out = iface; return S_OK; }
static ULONG WINAPI source_AddRef( IFrameworkViewSource *iface ) { return 2; }
static ULONG WINAPI source_Release( IFrameworkViewSource *iface ) { return 1; }
static HRESULT WINAPI source_GetIids( IFrameworkViewSource *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }
static HRESULT WINAPI source_GetRuntimeClassName( IFrameworkViewSource *iface, HSTRING *name ) { return E_NOTIMPL; }
static HRESULT WINAPI source_GetTrustLevel( IFrameworkViewSource *iface, TrustLevel *level ) { *level = BaseTrust; return S_OK; }
static HRESULT WINAPI source_CreateView( IFrameworkViewSource *iface, IFrameworkView **view )
{
    *view = &app_view;
    return S_OK;
}

static IFrameworkViewSourceVtbl source_vtbl =
{
    source_QueryInterface, source_AddRef, source_Release, source_GetIids, source_GetRuntimeClassName, source_GetTrustLevel,
    source_CreateView,
};
static IFrameworkViewSource app_source = { &source_vtbl };

int main( void )
{
    ICoreApplication *app;
    HSTRING name;
    HRESULT hr;

    setvbuf( stdout, NULL, _IONBF, 0 );
    RoInitialize( RO_INIT_SINGLETHREADED );
    WindowsCreateString( RuntimeClass_Windows_ApplicationModel_Core_CoreApplication,
                         wcslen( RuntimeClass_Windows_ApplicationModel_Core_CoreApplication ), &name );
    hr = RoGetActivationFactory( name, &IID_ICoreApplication, (void **)&app );
    WindowsDeleteString( name );
    ok( hr == S_OK, "CoreApplication: %#lx\n", hr );
    if (SUCCEEDED(hr))
    {
        hr = ICoreApplication_Run( app, &app_source );
        ok( hr == S_OK, "Run: %#lx\n", hr );
        ok( app_window != NULL, "no window\n" );
        ICoreApplication_Release( app );
    }
    printf( "%d checks, %d failures\n", checks, failures );
    return failures != 0;
}
