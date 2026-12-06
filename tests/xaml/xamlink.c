/* InkCanvas test for wine-pogue's Windows.UI.Xaml and Windows.UI.Input.Inking: an InkCanvas fills the window, and the
 * test drags the mouse over it (messages sent to the window, the real pointer isn't moved) and checks that
 *   - the presenter ignores the mouse until InputDeviceTypes includes it (Pen only by default, as on Windows),
 *   - a drag makes one stroke in the presenter's StrokeContainer, raises StrokesCollected, and is drawn in the
 *     presenter's default drawing attributes,
 *   - Erasing mode erases the strokes the drag crosses and raises StrokesErased,
 *   - strokes the app adds to the container itself are drawn too.
 */

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <limits.h>

#define COBJMACROS
#include "windef.h"
#include "winbase.h"
#include "winuser.h"
#include "wingdi.h"
#include "winstring.h"

#include "initguid.h"
#include "roapi.h"
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_Foundation_Collections
#define WIDL_using_Windows_Foundation_Numerics
#include "windows.foundation.h"
#define WIDL_using_Windows_UI
#define WIDL_using_Windows_UI_Core
#include "windows.ui.core.h"
#define WIDL_using_Windows_ApplicationModel_Activation
#include "windows.applicationmodel.activation.h"
#define WIDL_using_Windows_UI_Xaml
#define WIDL_using_Windows_UI_Xaml_Controls
#include "windows.ui.xaml.h"
#define WIDL_using_Windows_UI_Input
#define WIDL_using_Windows_UI_Input_Inking
#include "windows.ui.input.inking.h"

static int failures, checks;

#define check(cond, ...) do { checks++; if (!(cond)) { failures++; printf("FAIL line %d: ", __LINE__); printf(__VA_ARGS__); printf("\n"); } \
                              else { printf("ok: "); printf(__VA_ARGS__); printf("\n"); } fflush(stdout); } while (0)

static IUnknown *app_identity;
static IInspectable *canvas;
static int collected, erased;

/* Windows.UI.Xaml.Controls.IInkCanvas: InkPresenter is its only method */
static const GUID IID_IInkCanvas_test = {0x29443c28,0x8e48,0x4fc8,{0xa4,0x73,0x35,0xb0,0xba,0x12,0xac,0xea}};

static HSTRING hs(const WCHAR *s)
{
    HSTRING str;
    WindowsCreateString(s, wcslen(s), &str);
    return str;
}

static void *get_factory(const WCHAR *class_name, REFIID iid)
{
    HSTRING name = hs(class_name);
    void *factory = NULL;
    HRESULT hr = RoGetActivationFactory(name, iid, &factory);
    WindowsDeleteString(name);
    check(hr == S_OK, "factory for %ls, hr %#lx", class_name, hr);
    return factory;
}

static IUnknown *identity(void *iface)
{
    IUnknown *unk;
    IUnknown_QueryInterface((IUnknown *)iface, &IID_IUnknown, (void **)&unk);
    IUnknown_Release(unk);
    return unk;
}

/* ---- StrokesCollected / StrokesErased handlers ---- */

struct handler { const void *lpVtbl; int *counter; const GUID *iid; };

static HRESULT WINAPI handler_QueryInterface(struct handler *iface, REFIID iid, void **out)
{
    if (IsEqualGUID(iid, &IID_IUnknown) || IsEqualGUID(iid, &IID_IAgileObject) || IsEqualGUID(iid, iface->iid))
    {
        *out = iface;
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI handler_AddRef(struct handler *iface) { return 2; }
static ULONG WINAPI handler_Release(struct handler *iface) { return 1; }
static HRESULT WINAPI handler_Invoke(struct handler *iface, IInkPresenter *sender, IInkStrokesCollectedEventArgs *args)
{
    IVectorView_InkStroke *strokes;
    UINT32 n = 0;

    if (SUCCEEDED(IInkStrokesCollectedEventArgs_get_Strokes(args, &strokes)))
    {
        IVectorView_InkStroke_get_Size(strokes, &n);
        IVectorView_InkStroke_Release(strokes);
    }
    printf("ink event: %u strokes\n", n);
    if (n) (*iface->counter)++;
    return S_OK;
}
static const void *handler_vtbl[] = { handler_QueryInterface, handler_AddRef, handler_Release, handler_Invoke };
static struct handler collected_handler = { handler_vtbl, &collected, &IID_ITypedEventHandler_InkPresenter_InkStrokesCollectedEventArgs };
static struct handler erased_handler = { handler_vtbl, &erased, &IID_ITypedEventHandler_InkPresenter_InkStrokesErasedEventArgs };

/* ---- the checks, from a timer once the window has painted ---- */

static BOOL CALLBACK find_core_hwnd(HWND hwnd, LPARAM lparam)
{
    WCHAR name[32];
    if (GetClassNameW(hwnd, name, ARRAYSIZE(name)) && !wcscmp(name, L"WineCoreWindow"))
    {
        *(HWND *)lparam = hwnd;
        return FALSE;
    }
    return TRUE;
}

/* red pixels in the window, as drawn by its window procedure */
static int count_red(HWND hwnd, int *miny, int *maxy)
{
    BITMAPINFO info = {{ sizeof(info.bmiHeader) }};
    int x, y, w, h, red = 0;
    HBITMAP bitmap;
    DWORD *bits;
    HDC hdc, mem;
    RECT client;

    GetClientRect(hwnd, &client);
    w = client.right;
    h = client.bottom;
    hdc = GetDC(hwnd);
    mem = CreateCompatibleDC(hdc);
    info.bmiHeader.biWidth = w;
    info.bmiHeader.biHeight = -h;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    bitmap = CreateDIBSection(mem, &info, DIB_RGB_COLORS, (void **)&bits, NULL, 0);
    SelectObject(mem, bitmap);
    RedrawWindow(hwnd, NULL, NULL, RDW_INVALIDATE | RDW_UPDATENOW);
    BitBlt(mem, 0, 0, w, h, hdc, 0, 0, SRCCOPY);
    *miny = INT_MAX;
    *maxy = -1;
    for (y = 0; y < h; y++) for (x = 0; x < w; x++)
    {
        DWORD p = bits[y * w + x];
        BYTE r = (p >> 16) & 0xff, g = (p >> 8) & 0xff, b = p & 0xff;
        if (r > 180 && g < 90 && b < 90)
        {
            red++;
            if (y < *miny) *miny = y;
            if (y > *maxy) *maxy = y;
        }
    }
    DeleteDC(mem);
    DeleteObject(bitmap);
    ReleaseDC(hwnd, hdc);
    return red;
}

/* a left-button drag from (x0,y0) to (x1,y1) in client pixels */
static void drag(HWND hwnd, int x0, int y0, int x1, int y1)
{
    int i;

    SendMessageW(hwnd, WM_MOUSEMOVE, 0, MAKELPARAM(x0, y0));
    SendMessageW(hwnd, WM_LBUTTONDOWN, MK_LBUTTON, MAKELPARAM(x0, y0));
    for (i = 1; i <= 20; i++)
        SendMessageW(hwnd, WM_MOUSEMOVE, MK_LBUTTON, MAKELPARAM(x0 + (x1 - x0) * i / 20, y0 + (y1 - y0) * i / 20));
    SendMessageW(hwnd, WM_LBUTTONUP, 0, MAKELPARAM(x1, y1));
}

static UINT32 stroke_count(IInkPresenter *presenter)
{
    IInkStrokeContainer *container;
    IVectorView_InkStroke *strokes;
    UINT32 n = 0;

    IInkPresenter_get_StrokeContainer(presenter, &container);
    IInkStrokeContainer_GetStrokes(container, &strokes);
    IVectorView_InkStroke_get_Size(strokes, &n);
    IVectorView_InkStroke_Release(strokes);
    IInkStrokeContainer_Release(container);
    return n;
}

static void CALLBACK verify(HWND unused, UINT msg, UINT_PTR id, DWORD time)
{
    typedef HRESULT (WINAPI *get_presenter_fn)(void *, IInkPresenter **);
    IInkInputProcessingConfiguration *processing;
    IApplicationStatics *app_statics;
    IInkDrawingAttributes *attrs;
    IInkStrokeContainer *container;
    IInkPresenter *presenter = NULL;
    EventRegistrationToken token;
    CoreInputDeviceTypes devices;
    IApplication *app;
    void *ink_canvas;
    Color red = { 255, 230, 20, 20 };
    Size size = { 6, 6 };
    int count, miny, maxy, before;
    HWND hwnd = NULL;
    HRESULT hr;

    KillTimer(NULL, id);
    EnumThreadWindows(GetCurrentThreadId(), find_core_hwnd, (LPARAM)&hwnd);
    check(hwnd != NULL, "found the CoreWindow HWND");

    hr = IInspectable_QueryInterface(canvas, &IID_IInkCanvas_test, &ink_canvas);
    check(hr == S_OK, "InkCanvas has IInkCanvas, hr %#lx", hr);
    if (SUCCEEDED(hr))
    {
        hr = ((get_presenter_fn)(*(void ***)ink_canvas)[6])(ink_canvas, &presenter);
        IUnknown_Release((IUnknown *)ink_canvas);
    }
    check(hr == S_OK && presenter, "InkCanvas.InkPresenter, hr %#lx", hr);
    if (!presenter || !hwnd) goto done;

    IInkPresenter_get_InputDeviceTypes(presenter, &devices);
    check(devices == CoreInputDeviceTypes_Pen, "InputDeviceTypes is Pen by default (%#x)", devices);
    IInkPresenter_add_StrokesCollected(presenter, (void *)&collected_handler, &token);
    IInkPresenter_add_StrokesErased(presenter, (void *)&erased_handler, &token);

    drag(hwnd, 100, 200, 500, 220);
    check(stroke_count(presenter) == 0 && !collected, "the mouse doesn't ink while InputDeviceTypes is Pen");

    IInkPresenter_put_InputDeviceTypes(presenter, CoreInputDeviceTypes_Mouse | CoreInputDeviceTypes_Pen);
    IInkPresenter_CopyDefaultDrawingAttributes(presenter, &attrs);
    IInkDrawingAttributes_put_Color(attrs, red);
    IInkDrawingAttributes_put_Size(attrs, size);
    IInkPresenter_UpdateDefaultDrawingAttributes(presenter, attrs);
    IInkDrawingAttributes_Release(attrs);

    before = count_red(hwnd, &miny, &maxy);
    check(before == 0, "nothing red before inking (%d)", before);
    drag(hwnd, 100, 200, 500, 220);
    check(stroke_count(presenter) == 1, "a drag made one stroke (%u)", stroke_count(presenter));
    check(collected == 1, "StrokesCollected raised once (%d)", collected);
    count = count_red(hwnd, &miny, &maxy);
    printf("red pixels %d, rows %d-%d\n", count, miny, maxy);
    check(count > 400 * 4, "the stroke is drawn in its colour and width (%d red pixels)", count);
    check(miny > 180 && maxy < 240, "the stroke is where the pointer went (rows %d-%d)", miny, maxy);

    IInkPresenter_get_InputProcessingConfiguration(presenter, &processing);
    IInkInputProcessingConfiguration_put_Mode(processing, InkInputProcessingMode_Erasing);
    drag(hwnd, 300, 100, 300, 300);
    check(stroke_count(presenter) == 0, "erasing across the stroke removed it (%u)", stroke_count(presenter));
    check(erased == 1, "StrokesErased raised once (%d)", erased);
    count = count_red(hwnd, &miny, &maxy);
    check(count == 0, "the erased stroke isn't drawn (%d red pixels)", count);
    IInkInputProcessingConfiguration_put_Mode(processing, InkInputProcessingMode_Inking);
    IInkInputProcessingConfiguration_Release(processing);

    /* a stroke the app moves through the container is drawn where it moved to */
    drag(hwnd, 600, 400, 700, 400);
    IInkPresenter_get_StrokeContainer(presenter, &container);
    {
        IVectorView_InkStroke *strokes;
        IInkStroke *stroke = NULL;
        Point by = { 0, 100 };
        Rect r;

        IInkStrokeContainer_GetStrokes(container, &strokes);
        IVectorView_InkStroke_GetAt(strokes, 0, &stroke);
        IVectorView_InkStroke_Release(strokes);
        check(stroke != NULL, "the new stroke is in the container");
        if (stroke)
        {
            IInkStroke_put_Selected(stroke, TRUE);
            IInkStrokeContainer_MoveSelected(container, by, &r);
            IInkStroke_put_Selected(stroke, FALSE);
            IInkStroke_Release(stroke);
        }
    }
    IInkStrokeContainer_Release(container);
    count = count_red(hwnd, &miny, &maxy);
    check(count > 0 && miny > 480 && maxy < 530, "the moved stroke is drawn where it went (rows %d-%d)", miny, maxy);
    IInkPresenter_Release(presenter);

done:
    app_statics = get_factory(L"Windows.UI.Xaml.Application", &IID_IApplicationStatics);
    IApplicationStatics_get_Current(app_statics, &app);
    printf("exiting\n");
    IApplication_Exit(app);
    IApplication_Release(app);
    IApplicationStatics_Release(app_statics);
}

/* ---- the App object: aggregates Windows.UI.Xaml.Application, overrides OnLaunched ---- */

struct app
{
    IApplicationOverrides IApplicationOverrides_iface;
    IInspectable *inner;
    LONG ref;
};

static struct app *impl_from_overrides(IApplicationOverrides *iface)
{
    return CONTAINING_RECORD(iface, struct app, IApplicationOverrides_iface);
}

static HRESULT WINAPI app_QueryInterface(IApplicationOverrides *iface, REFIID iid, void **out)
{
    struct app *app = impl_from_overrides(iface);

    if (IsEqualGUID(iid, &IID_IUnknown) || IsEqualGUID(iid, &IID_IInspectable) || IsEqualGUID(iid, &IID_IApplicationOverrides))
    {
        *out = &app->IApplicationOverrides_iface;
        InterlockedIncrement(&app->ref);
        return S_OK;
    }
    return IInspectable_QueryInterface(app->inner, iid, out);  /* everything else is the base class */
}

static ULONG WINAPI app_AddRef(IApplicationOverrides *iface)
{
    return InterlockedIncrement(&impl_from_overrides(iface)->ref);
}

static ULONG WINAPI app_Release(IApplicationOverrides *iface)
{
    struct app *app = impl_from_overrides(iface);
    ULONG ref = InterlockedDecrement(&app->ref);
    if (!ref)
    {
        printf("App object destroyed\n");
        IInspectable_Release(app->inner);
        free(app);
    }
    return ref;
}

static HRESULT WINAPI app_GetIids(IApplicationOverrides *iface, ULONG *count, IID **iids) { return E_NOTIMPL; }
static HRESULT WINAPI app_GetRuntimeClassName(IApplicationOverrides *iface, HSTRING *name) { *name = hs(L"XamlInk.App"); return S_OK; }
static HRESULT WINAPI app_GetTrustLevel(IApplicationOverrides *iface, TrustLevel *level) { *level = BaseTrust; return S_OK; }

static HRESULT WINAPI app_OnActivated(IApplicationOverrides *iface, IActivatedEventArgs *args)
{
    check(0, "OnActivated called instead of OnLaunched");
    return S_OK;
}

static HRESULT WINAPI app_OnLaunched(IApplicationOverrides *iface, ILaunchActivatedEventArgs *args)
{
    IWindowStatics *window_statics;
    IActivationFactory *factory;
    IUIElement *element;
    IWindow *window;
    HRESULT hr;

    window_statics = get_factory(L"Windows.UI.Xaml.Window", &IID_IWindowStatics);
    hr = IWindowStatics_get_Current(window_statics, &window);
    IWindowStatics_Release(window_statics);
    check(hr == S_OK && window, "Window.Current exists, hr %#lx", hr);
    if (!window) return E_FAIL;

    factory = get_factory(L"Windows.UI.Xaml.Controls.InkCanvas", &IID_IActivationFactory);
    hr = IActivationFactory_ActivateInstance(factory, &canvas);
    IActivationFactory_Release(factory);
    check(hr == S_OK && canvas, "new InkCanvas, hr %#lx", hr);
    if (!canvas) return E_FAIL;
    IInspectable_QueryInterface(canvas, &IID_IUIElement, (void **)&element);
    IWindow_put_Content(window, element);
    IUIElement_Release(element);
    IWindow_Activate(window);
    IWindow_Release(window);
    SetTimer(NULL, 0, 1500, verify);
    return S_OK;
}

static HRESULT WINAPI app_OnFileActivated(IApplicationOverrides *iface, IFileActivatedEventArgs *args) { return S_OK; }
static HRESULT WINAPI app_OnSearchActivated(IApplicationOverrides *iface, ISearchActivatedEventArgs *args) { return S_OK; }
static HRESULT WINAPI app_OnShareTargetActivated(IApplicationOverrides *iface, IShareTargetActivatedEventArgs *args) { return S_OK; }
static HRESULT WINAPI app_OnFileOpenPickerActivated(IApplicationOverrides *iface, IFileOpenPickerActivatedEventArgs *args) { return S_OK; }
static HRESULT WINAPI app_OnFileSavePickerActivated(IApplicationOverrides *iface, IFileSavePickerActivatedEventArgs *args) { return S_OK; }
static HRESULT WINAPI app_OnCachedFileUpdaterActivated(IApplicationOverrides *iface, ICachedFileUpdaterActivatedEventArgs *args) { return S_OK; }
static HRESULT WINAPI app_OnWindowCreated(IApplicationOverrides *iface, IWindowCreatedEventArgs *args) { return S_OK; }

static IApplicationOverridesVtbl app_vtbl =
{
    app_QueryInterface, app_AddRef, app_Release, app_GetIids, app_GetRuntimeClassName, app_GetTrustLevel,
    app_OnActivated, app_OnLaunched, app_OnFileActivated, app_OnSearchActivated, app_OnShareTargetActivated,
    app_OnFileOpenPickerActivated, app_OnFileSavePickerActivated, app_OnCachedFileUpdaterActivated, app_OnWindowCreated,
};

/* ---- Application.Start callback: "ref new App()" ---- */

static HRESULT WINAPI init_QueryInterface(IApplicationInitializationCallback *iface, REFIID iid, void **out)
{
    if (IsEqualGUID(iid, &IID_IUnknown) || IsEqualGUID(iid, &IID_IAgileObject) || IsEqualGUID(iid, &IID_IApplicationInitializationCallback))
    {
        *out = iface;
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI init_AddRef(IApplicationInitializationCallback *iface) { return 2; }
static ULONG WINAPI init_Release(IApplicationInitializationCallback *iface) { return 1; }

static HRESULT WINAPI init_Invoke(IApplicationInitializationCallback *iface, IApplicationInitializationCallbackParams *params)
{
    IApplicationFactory *factory;
    IApplication *base;
    IApplicationOverrides *overrides;
    struct app *app;
    HRESULT hr;

    printf("ApplicationInitializationCallback\n");
    check(params != NULL, "callback params");
    factory = get_factory(L"Windows.UI.Xaml.Application", &IID_IApplicationFactory);
    app = calloc(1, sizeof(*app));
    app->IApplicationOverrides_iface.lpVtbl = &app_vtbl;
    app->ref = 1;
    hr = IApplicationFactory_CreateInstance(factory, (IInspectable *)&app->IApplicationOverrides_iface, &app->inner, &base);
    check(hr == S_OK && app->inner && base, "IApplicationFactory::CreateInstance with an outer object, hr %#lx", hr);
    IApplicationFactory_Release(factory);
    app_identity = (IUnknown *)&app->IApplicationOverrides_iface;
    check(identity(base) == app_identity, "the base Application delegates identity to the App object");

    /* what the generated App constructor does */
    hr = IApplication_put_RequestedTheme(base, ApplicationTheme_Light);
    check(hr == S_OK, "Application.RequestedTheme = Light");
    hr = IApplication_QueryInterface(base, &IID_IApplicationOverrides, (void **)&overrides);
    check(hr == S_OK && overrides == &app->IApplicationOverrides_iface, "IApplicationOverrides comes from the App object");
    if (overrides) IApplicationOverrides_Release(overrides);
    IApplication_Release(base);
    /* like "ref new App();", drop our reference: the framework keeps the app alive */
    IApplicationOverrides_Release(&app->IApplicationOverrides_iface);
    return S_OK;
}

static IApplicationInitializationCallbackVtbl init_vtbl = { init_QueryInterface, init_AddRef, init_Release, init_Invoke };
static IApplicationInitializationCallback init_callback = { &init_vtbl };

int main(void)
{
    IApplicationStatics *statics;
    HRESULT hr;

    setvbuf(stdout, NULL, _IONBF, 0);
    RoInitialize(RO_INIT_SINGLETHREADED);
    statics = get_factory(L"Windows.UI.Xaml.Application", &IID_IApplicationStatics);
    if (!statics) return 2;
    printf("Application.Start\n");
    hr = IApplicationStatics_Start(statics, &init_callback);
    check(hr == S_OK, "Application.Start returned after the app exited, hr %#lx", hr);
    IApplicationStatics_Release(statics);
    printf("%d checks, %d failures: %s\n", checks, failures, failures ? "FAIL" : "PASS");
    return failures ? 1 : 0;
}
