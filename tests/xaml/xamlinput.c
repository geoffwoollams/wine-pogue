/* Input test for wine-pogue's Windows.UI.Xaml: routed pointer and gesture events from the mouse, a touch screen and a
 * pen, code-only.
 *
 * A Grid fills the window; in it, a Border (200x200 at 100,100) whose events are logged. Input goes in as a user's
 * would: the mouse through SendInput, touch and pen through Windows.UI.Input.Preview.Injection.InputInjector. Checks,
 * against Windows' documented behaviour:
 *   - mouse: PointerEntered, PointerPressed, PointerReleased, Tapped; PointerExited when it leaves; no Holding for a
 *     long press (Holding is touch and pen only); the device is Mouse and the pointer id 1
 *   - touch tap: PointerEntered, PointerPressed, PointerReleased, Tapped and PointerExited as the finger lifts (no
 *     hover), the device Touch, the pointer id not the mouse's
 *   - touch press and hold: Holding Started, then Completed and RightTapped as it lifts, no Tapped
 *   - two fingers: each pressed and released with its own pointer id
 *   - pen tap: PointerPressed with the device Pen
 * Exit status 0 only if every check passed. Build: tests/xaml/build.sh. Run: tests/xaml/run.sh.
 */

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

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
#include "windows.foundation.h"
#define WIDL_using_Windows_Devices_Input
#include "windows.devices.input.h"
#define WIDL_using_Windows_UI
#define WIDL_using_Windows_UI_Core
#include "windows.ui.core.h"
#define WIDL_using_Windows_UI_Input
#include "windows.ui.input.h"
#define WIDL_using_Windows_UI_Input_Preview_Injection
#include "windows.ui.input.preview.injection.h"
#define WIDL_using_Windows_ApplicationModel_Activation
#include "windows.applicationmodel.activation.h"
#define WIDL_using_Windows_UI_Xaml
#define WIDL_using_Windows_UI_Xaml_Controls
#define WIDL_using_Windows_UI_Xaml_Input
#define WIDL_using_Windows_UI_Xaml_Media
#include "windows.ui.xaml.h"

static int failures, checks;

#define check(cond, ...) do { checks++; if (!(cond)) { failures++; printf("FAIL line %d: ", __LINE__); printf(__VA_ARGS__); printf("\n"); } \
                              else { printf("ok: "); printf(__VA_ARGS__); printf("\n"); } fflush(stdout); } while (0)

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
    if (hr != S_OK) check(0, "factory for %ls, hr %#lx", class_name, hr);
    return factory;
}

static void *activate(const WCHAR *class_name, REFIID iid)
{
    IActivationFactory *factory = get_factory(class_name, &IID_IActivationFactory);
    IInspectable *object;
    void *out = NULL;
    HRESULT hr;

    if (!factory) return NULL;
    hr = IActivationFactory_ActivateInstance(factory, &object);
    IActivationFactory_Release(factory);
    if (hr != S_OK) { check(0, "activate %ls, hr %#lx", class_name, hr); return NULL; }
    IInspectable_QueryInterface(object, iid, &out);
    IInspectable_Release(object);
    return out;
}

static IBrush *solid(BYTE r, BYTE g, BYTE b)
{
    ISolidColorBrushFactory *factory = get_factory(L"Windows.UI.Xaml.Media.SolidColorBrush", &IID_ISolidColorBrushFactory);
    Color color = { 255, r, g, b };
    ISolidColorBrush *brush;
    IBrush *out;

    ISolidColorBrushFactory_CreateInstanceWithColor(factory, color, &brush);
    ISolidColorBrush_QueryInterface(brush, &IID_IBrush, (void **)&out);
    ISolidColorBrush_Release(brush);
    ISolidColorBrushFactory_Release(factory);
    return out;
}

/* ---- the event log: "Pressed:T5 Released:T5 Tapped:T ..." (M mouse, T touch, P pen, and the pointer id) ---- */

static char event_log[8192];
static UINT32 pressed_ids[8], pressed_count;

static char device_char(INT32 device)
{
    return device == PointerDeviceType_Mouse ? 'M' : device == PointerDeviceType_Touch ? 'T' :
           device == PointerDeviceType_Pen ? 'P' : '?';
}

static void log_event(const char *fmt, ...)
{
    char text[128];
    va_list args;

    va_start(args, fmt);
    vsnprintf(text, sizeof(text), fmt, args);
    va_end(args);
    if (strlen(event_log) + strlen(text) + 2 < sizeof(event_log))
    {
        if (event_log[0]) strcat(event_log, " ");
        strcat(event_log, text);
    }
}

enum kind { K_ENTERED, K_EXITED, K_PRESSED, K_MOVED, K_RELEASED, K_LOST, K_TAPPED, K_RIGHT_TAPPED, K_DOUBLE_TAPPED,
            K_HOLDING };
static const char *const kind_names[] = { "Entered", "Exited", "Pressed", "Moved", "Released", "Lost", "Tapped",
                                          "RightTapped", "DoubleTapped", "Holding" };

struct handler
{
    const void *vtbl;
    enum kind kind;
};

static HRESULT WINAPI handler_QueryInterface(void *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI handler_AddRef(void *iface) { return 2; }
static ULONG WINAPI handler_Release(void *iface) { return 1; }

static HRESULT WINAPI handler_Invoke(void *iface, IInspectable *sender, IInspectable *args)
{
    struct handler *handler = iface;
    IPointerRoutedEventArgs *pargs;
    ITappedRoutedEventArgs *tap;
    IRightTappedRoutedEventArgs *right;
    IHoldingRoutedEventArgs *hold;
    IPointer *pointer;
    INT32 device = -1;
    UINT32 id = 0;
    __x_ABI_CWindows_CUI_CInput_CHoldingState state;

    switch (handler->kind)
    {
    case K_TAPPED: case K_DOUBLE_TAPPED:
        if (SUCCEEDED(IInspectable_QueryInterface(args, &IID_ITappedRoutedEventArgs, (void **)&tap)))
        {
            ITappedRoutedEventArgs_get_PointerDeviceType(tap, (PointerDeviceType *)&device);
            ITappedRoutedEventArgs_Release(tap);
        }
        else if (SUCCEEDED(IInspectable_QueryInterface(args, &IID_IDoubleTappedRoutedEventArgs, (void **)&tap)))
        {
            IDoubleTappedRoutedEventArgs_get_PointerDeviceType((IDoubleTappedRoutedEventArgs *)tap, (PointerDeviceType *)&device);
            IDoubleTappedRoutedEventArgs_Release((IDoubleTappedRoutedEventArgs *)tap);
        }
        log_event("%s:%c", kind_names[handler->kind], device_char(device));
        break;
    case K_RIGHT_TAPPED:
        if (SUCCEEDED(IInspectable_QueryInterface(args, &IID_IRightTappedRoutedEventArgs, (void **)&right)))
        {
            IRightTappedRoutedEventArgs_get_PointerDeviceType(right, (PointerDeviceType *)&device);
            IRightTappedRoutedEventArgs_Release(right);
        }
        log_event("%s:%c", kind_names[handler->kind], device_char(device));
        break;
    case K_HOLDING:
        if (SUCCEEDED(IInspectable_QueryInterface(args, &IID_IHoldingRoutedEventArgs, (void **)&hold)))
        {
            IHoldingRoutedEventArgs_get_PointerDeviceType(hold, (PointerDeviceType *)&device);
            IHoldingRoutedEventArgs_get_HoldingState(hold, &state);
            IHoldingRoutedEventArgs_Release(hold);
            log_event("Holding%s:%c", state == HoldingState_Started ? "Started" : state == HoldingState_Completed ?
                      "Completed" : "Canceled", device_char(device));
        }
        break;
    default:
        if (FAILED(IInspectable_QueryInterface(args, &IID_IPointerRoutedEventArgs, (void **)&pargs))) break;
        if (SUCCEEDED(IPointerRoutedEventArgs_get_Pointer(pargs, &pointer)) && pointer)
        {
            IPointer_get_PointerDeviceType(pointer, (PointerDeviceType *)&device);
            IPointer_get_PointerId(pointer, &id);
            IPointer_Release(pointer);
        }
        IPointerRoutedEventArgs_Release(pargs);
        if (handler->kind == K_PRESSED && pressed_count < ARRAYSIZE(pressed_ids)) pressed_ids[pressed_count++] = id;
        if (handler->kind != K_MOVED) log_event("%s:%c%u", kind_names[handler->kind], device_char(device), id);
        break;
    }
    return S_OK;
}

static const void *handler_vtbl[] = { handler_QueryInterface, handler_AddRef, handler_Release, handler_Invoke };
static struct handler handlers[] =
{
    { handler_vtbl, K_ENTERED }, { handler_vtbl, K_EXITED }, { handler_vtbl, K_PRESSED }, { handler_vtbl, K_MOVED },
    { handler_vtbl, K_RELEASED }, { handler_vtbl, K_LOST }, { handler_vtbl, K_TAPPED }, { handler_vtbl, K_RIGHT_TAPPED },
    { handler_vtbl, K_DOUBLE_TAPPED }, { handler_vtbl, K_HOLDING },
};

/* ---- input ---- */

static HWND hwnd;
static IInputInjector *injector;

static BOOL CALLBACK find_core_hwnd(HWND h, LPARAM lparam)
{
    WCHAR name[32];
    if (GetClassNameW(h, name, ARRAYSIZE(name)) && !wcscmp(name, L"WineCoreWindow"))
    {
        *(HWND *)lparam = h;
        return FALSE;
    }
    return TRUE;
}

static void pump(DWORD ms)
{
    DWORD end = GetTickCount() + ms;
    MSG msg;

    do
    {
        while (PeekMessageW(&msg, NULL, 0, 0, PM_REMOVE))
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        Sleep(5);
    } while ((LONG)(end - GetTickCount()) > 0);
}

static POINT screen_point(int x, int y)
{
    POINT pt = { x, y };
    ClientToScreen(hwnd, &pt);
    return pt;
}

static void mouse_input(int x, int y, DWORD flags)
{
    POINT pt = screen_point(x, y);
    INPUT input = { INPUT_MOUSE };
    int sw = GetSystemMetrics(SM_CXVIRTUALSCREEN) - 1, sh = GetSystemMetrics(SM_CYVIRTUALSCREEN) - 1;

    input.mi.dx = MulDiv(pt.x - GetSystemMetrics(SM_XVIRTUALSCREEN), 65535, sw);
    input.mi.dy = MulDiv(pt.y - GetSystemMetrics(SM_YVIRTUALSCREEN), 65535, sh);
    input.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK | flags;
    SendInput(1, &input, sizeof(input));
    pump(60);
}

/* an IIterable<InjectedInputTouchInfo> over an array */
struct touch_list
{
    IIterable_InjectedInputTouchInfo IIterable_iface;
    IIterator_InjectedInputTouchInfo IIterator_iface;
    IInjectedInputTouchInfo *items[4];
    UINT32 count, index;
};

static HRESULT WINAPI list_QueryInterface(IIterable_InjectedInputTouchInfo *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI list_AddRef(IIterable_InjectedInputTouchInfo *iface) { return 2; }
static ULONG WINAPI list_Release(IIterable_InjectedInputTouchInfo *iface) { return 1; }
static HRESULT WINAPI list_GetIids(IIterable_InjectedInputTouchInfo *iface, ULONG *count, IID **iids) { return E_NOTIMPL; }
static HRESULT WINAPI list_GetRuntimeClassName(IIterable_InjectedInputTouchInfo *iface, HSTRING *name) { return E_NOTIMPL; }
static HRESULT WINAPI list_GetTrustLevel(IIterable_InjectedInputTouchInfo *iface, TrustLevel *level) { return E_NOTIMPL; }
static HRESULT WINAPI list_First(IIterable_InjectedInputTouchInfo *iface, IIterator_InjectedInputTouchInfo **value)
{
    struct touch_list *list = CONTAINING_RECORD(iface, struct touch_list, IIterable_iface);
    list->index = 0;
    *value = &list->IIterator_iface;
    return S_OK;
}
static IIterable_InjectedInputTouchInfoVtbl list_vtbl =
{
    list_QueryInterface, list_AddRef, list_Release, list_GetIids, list_GetRuntimeClassName, list_GetTrustLevel, list_First,
};

static HRESULT WINAPI iter_QueryInterface(IIterator_InjectedInputTouchInfo *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI iter_AddRef(IIterator_InjectedInputTouchInfo *iface) { return 2; }
static ULONG WINAPI iter_Release(IIterator_InjectedInputTouchInfo *iface) { return 1; }
static HRESULT WINAPI iter_GetIids(IIterator_InjectedInputTouchInfo *iface, ULONG *count, IID **iids) { return E_NOTIMPL; }
static HRESULT WINAPI iter_GetRuntimeClassName(IIterator_InjectedInputTouchInfo *iface, HSTRING *name) { return E_NOTIMPL; }
static HRESULT WINAPI iter_GetTrustLevel(IIterator_InjectedInputTouchInfo *iface, TrustLevel *level) { return E_NOTIMPL; }
static HRESULT WINAPI iter_get_Current(IIterator_InjectedInputTouchInfo *iface, IInjectedInputTouchInfo **value)
{
    struct touch_list *list = CONTAINING_RECORD(iface, struct touch_list, IIterator_iface);
    if (list->index >= list->count) return E_BOUNDS;
    *value = list->items[list->index];
    IInjectedInputTouchInfo_AddRef(*value);
    return S_OK;
}
static HRESULT WINAPI iter_get_HasCurrent(IIterator_InjectedInputTouchInfo *iface, boolean *value)
{
    struct touch_list *list = CONTAINING_RECORD(iface, struct touch_list, IIterator_iface);
    *value = list->index < list->count;
    return S_OK;
}
static HRESULT WINAPI iter_MoveNext(IIterator_InjectedInputTouchInfo *iface, boolean *value)
{
    struct touch_list *list = CONTAINING_RECORD(iface, struct touch_list, IIterator_iface);
    if (list->index < list->count) list->index++;
    *value = list->index < list->count;
    return S_OK;
}
static HRESULT WINAPI iter_GetMany(IIterator_InjectedInputTouchInfo *iface, UINT32 size, IInjectedInputTouchInfo **items, UINT32 *count)
{
    return E_NOTIMPL;
}
static IIterator_InjectedInputTouchInfoVtbl iter_vtbl =
{
    iter_QueryInterface, iter_AddRef, iter_Release, iter_GetIids, iter_GetRuntimeClassName, iter_GetTrustLevel,
    iter_get_Current, iter_get_HasCurrent, iter_MoveNext, iter_GetMany,
};

struct contact { UINT32 id; int x, y; UINT32 options; };

/* touch contacts in one frame */
static void touch_input(const struct contact *contacts, UINT32 count)
{
    struct touch_list list = { { &list_vtbl }, { &iter_vtbl } };
    UINT32 i;

    for (i = 0; i < count && i < ARRAYSIZE(list.items); i++)
    {
        InjectedInputPointerInfo info = {0};
        POINT pt = screen_point(contacts[i].x, contacts[i].y);

        if (!(list.items[i] = activate(L"Windows.UI.Input.Preview.Injection.InjectedInputTouchInfo", &IID_IInjectedInputTouchInfo)))
            return;
        info.PointerId = contacts[i].id;
        info.PointerOptions = contacts[i].options | InjectedInputPointerOptions_InRange;
        if (i == 0) info.PointerOptions |= InjectedInputPointerOptions_Primary;
        info.PixelLocation.PositionX = pt.x;
        info.PixelLocation.PositionY = pt.y;
        IInjectedInputTouchInfo_put_PointerInfo(list.items[i], info);
        list.count++;
    }
    IInputInjector_InjectTouchInput(injector, &list.IIterable_iface);
    for (i = 0; i < list.count; i++) IInjectedInputTouchInfo_Release(list.items[i]);
    pump(60);
}

static void touch(UINT32 id, int x, int y, UINT32 options)
{
    struct contact c = { id, x, y, options };
    touch_input(&c, 1);
}

#define DOWN (InjectedInputPointerOptions_PointerDown | InjectedInputPointerOptions_InContact | InjectedInputPointerOptions_New)
#define MOVE (InjectedInputPointerOptions_Update | InjectedInputPointerOptions_InContact)
#define UP   (InjectedInputPointerOptions_PointerUp)

static void pen(int x, int y, UINT32 options)
{
    IInjectedInputPenInfo *info = activate(L"Windows.UI.Input.Preview.Injection.InjectedInputPenInfo", &IID_IInjectedInputPenInfo);
    InjectedInputPointerInfo pointer = {0};
    POINT pt = screen_point(x, y);

    if (!info) return;
    pointer.PointerId = 50;
    pointer.PointerOptions = options | InjectedInputPointerOptions_InRange | InjectedInputPointerOptions_Primary;
    pointer.PixelLocation.PositionX = pt.x;
    pointer.PixelLocation.PositionY = pt.y;
    IInjectedInputPenInfo_put_PointerInfo(info, pointer);
    IInputInjector_InjectPenInput(injector, info);
    IInjectedInputPenInfo_Release(info);
    pump(60);
}

static void reset_log(void)
{
    pump(100);
    event_log[0] = 0;
    pressed_count = 0;
}

static BOOL has(const char *text)
{
    return strstr(event_log, text) != NULL;
}

/* a Tapped (not a RightTapped or DoubleTapped) in the log */
static BOOL plain_tapped(void)
{
    const char *at;
    for (at = strstr(event_log, "Tapped:"); at; at = strstr(at + 1, "Tapped:"))
        if (at == event_log || at[-1] == ' ') return TRUE;
    return FALSE;
}

/* the events, in the order given, appear in the log in that order */
static BOOL in_order(const char *const *events, int count)
{
    const char *at = event_log;
    int i;

    for (i = 0; i < count; i++)
    {
        const char *found = strstr(at, events[i]);
        if (!found) return FALSE;
        at = found + strlen(events[i]);
    }
    return TRUE;
}

/* ---- the test ---- */

static IUIElement *target;

static void run_tests(void)
{
    IInputInjectorStatics *statics;
    char mouse_id[16];

    SetForegroundWindow(hwnd);
    pump(300);

    /* the mouse */
    mouse_input(500, 500, 0);
    reset_log();
    mouse_input(200, 200, 0);
    mouse_input(200, 200, MOUSEEVENTF_LEFTDOWN);
    mouse_input(200, 200, MOUSEEVENTF_LEFTUP);
    mouse_input(500, 500, 0);
    pump(400);
    printf("mouse: %s\n", event_log);
    {
        static const char *const order[] = { "Entered:M1", "Pressed:M1", "Released:M1", "Tapped:M", "Exited:M1" };
        check(in_order(order, ARRAYSIZE(order)), "mouse click: Entered, Pressed, Released, Tapped, Exited (%s)", event_log);
    }
    snprintf(mouse_id, sizeof(mouse_id), "%u", pressed_count ? pressed_ids[0] : 0);

    reset_log();
    mouse_input(200, 200, 0);
    mouse_input(200, 200, MOUSEEVENTF_LEFTDOWN);
    pump(1000);
    mouse_input(200, 200, MOUSEEVENTF_LEFTUP);
    mouse_input(500, 500, 0);
    pump(400);
    printf("mouse hold: %s\n", event_log);
    check(!has("Holding"), "a mouse held down raises no Holding (%s)", event_log);
    check(has("Tapped:M"), "a mouse held down and released is still a Tapped (%s)", event_log);

    /* touch, through InputInjector */
    statics = get_factory(L"Windows.UI.Input.Preview.Injection.InputInjector", &IID_IInputInjectorStatics);
    if (!statics) return;
    IInputInjectorStatics_TryCreate(statics, &injector);
    IInputInjectorStatics_Release(statics);
    check(injector != NULL, "InputInjector.TryCreate");
    if (!injector) return;
    IInputInjector_InitializeTouchInjection(injector, InjectedInputVisualizationMode_None);

    reset_log();
    touch(1, 150, 150, DOWN);
    touch(1, 151, 151, MOVE);
    touch(1, 151, 151, UP);
    pump(400);
    printf("touch tap: %s\n", event_log);
    {
        static const char *const order[] = { "Entered:T", "Pressed:T", "Released:T" };
        check(in_order(order, ARRAYSIZE(order)), "touch tap: Entered, Pressed, Released (%s)", event_log);
    }
    check(has("Tapped:T"), "touch tap: Tapped from Touch (%s)", event_log);
    check(has("Exited:T"), "touch tap: Exited as the finger lifts (%s)", event_log);
    check(!has(":M"), "touch tap: nothing from the mouse (%s)", event_log);
    check(pressed_count == 1 && pressed_ids[0] != 1, "touch tap: one press, not the mouse's pointer id (%u, id %u)",
          pressed_count, pressed_count ? pressed_ids[0] : 0);

    reset_log();
    touch(2, 160, 160, DOWN);
    pump(1000);
    touch(2, 160, 160, UP);
    pump(400);
    printf("touch hold: %s\n", event_log);
    {
        static const char *const order[] = { "Pressed:T", "HoldingStarted:T", "Released:T" };
        check(in_order(order, ARRAYSIZE(order)), "touch hold: Pressed, Holding Started, Released (%s)", event_log);
    }
    check(has("HoldingCompleted:T"), "touch hold: Holding Completed (%s)", event_log);
    check(has("RightTapped:T"), "touch hold: RightTapped as it lifts (%s)", event_log);
    check(!plain_tapped(), "touch hold: no Tapped (%s)", event_log);

    reset_log();
    {
        struct contact both[2] = { { 3, 150, 150, DOWN }, { 4, 250, 250, DOWN } };
        touch_input(both, 2);
        both[0].options = both[1].options = MOVE;
        both[0].x += 5; both[1].x -= 5;
        touch_input(both, 2);
        both[0].options = both[1].options = UP;
        touch_input(both, 2);
    }
    pump(400);
    printf("two fingers: %s\n", event_log);
    check(pressed_count == 2 && pressed_ids[0] != pressed_ids[1], "two fingers: two presses with their own pointer ids (%u: %u, %u)",
          pressed_count, pressed_ids[0], pressed_count > 1 ? pressed_ids[1] : 0);
    {
        char released[2][32];
        snprintf(released[0], sizeof(released[0]), "Released:T%u", pressed_ids[0]);
        snprintf(released[1], sizeof(released[1]), "Released:T%u", pressed_count > 1 ? pressed_ids[1] : 0);
        check(has(released[0]) && has(released[1]), "two fingers: each released (%s)", event_log);
    }

    /* a pen */
    reset_log();
    pen(170, 170, InjectedInputPointerOptions_None);
    pen(170, 170, DOWN);
    pen(170, 170, UP);
    pen(500, 500, InjectedInputPointerOptions_None);
    pump(400);
    printf("pen: %s\n", event_log);
    check(has("Pressed:P") && has("Released:P"), "pen: Pressed and Released from the Pen (%s)", event_log);
    check(has("Tapped:P"), "pen: Tapped from the Pen (%s)", event_log);

    IInputInjector_Release(injector);
}

static void CALLBACK start_tests(HWND unused, UINT msg, UINT_PTR id, DWORD time)
{
    IApplicationStatics *app_statics;
    IApplication *app;

    KillTimer(NULL, id);
    EnumThreadWindows(GetCurrentThreadId(), find_core_hwnd, (LPARAM)&hwnd);
    run_tests();
    app_statics = get_factory(L"Windows.UI.Xaml.Application", &IID_IApplicationStatics);
    IApplicationStatics_get_Current(app_statics, &app);
    IApplication_Exit(app);
    IApplication_Release(app);
    IApplicationStatics_Release(app_statics);
}

static void build_tree(IWindow *window)
{
    IGrid *grid = activate(L"Windows.UI.Xaml.Controls.Grid", &IID_IGrid);
    IBorder *border = activate(L"Windows.UI.Xaml.Controls.Border", &IID_IBorder);
    IVector_UIElement *children;
    IFrameworkElement *fe;
    IPanel *panel;
    IBrush *brush;
    IUIElement *ui;
    EventRegistrationToken token;
    Thickness margin = { 100, 100, 0, 0 };

    IGrid_QueryInterface(grid, &IID_IPanel, (void **)&panel);
    brush = solid(240, 240, 240);
    IPanel_put_Background(panel, brush);
    IBrush_Release(brush);
    brush = solid(0, 0, 255);
    IBorder_put_Background(border, brush);
    IBrush_Release(brush);
    IBorder_QueryInterface(border, &IID_IFrameworkElement, (void **)&fe);
    IFrameworkElement_put_Width(fe, 200);
    IFrameworkElement_put_Height(fe, 200);
    IFrameworkElement_put_Margin(fe, margin);
    IFrameworkElement_put_HorizontalAlignment(fe, HorizontalAlignment_Left);
    IFrameworkElement_put_VerticalAlignment(fe, VerticalAlignment_Top);
    IFrameworkElement_Release(fe);
    IBorder_QueryInterface(border, &IID_IUIElement, (void **)&target);
    IUIElement_add_PointerEntered(target, (IPointerEventHandler *)&handlers[K_ENTERED], &token);
    IUIElement_add_PointerExited(target, (IPointerEventHandler *)&handlers[K_EXITED], &token);
    IUIElement_add_PointerPressed(target, (IPointerEventHandler *)&handlers[K_PRESSED], &token);
    IUIElement_add_PointerMoved(target, (IPointerEventHandler *)&handlers[K_MOVED], &token);
    IUIElement_add_PointerReleased(target, (IPointerEventHandler *)&handlers[K_RELEASED], &token);
    IUIElement_add_PointerCaptureLost(target, (IPointerEventHandler *)&handlers[K_LOST], &token);
    IUIElement_add_Tapped(target, (ITappedEventHandler *)&handlers[K_TAPPED], &token);
    IUIElement_add_RightTapped(target, (IRightTappedEventHandler *)&handlers[K_RIGHT_TAPPED], &token);
    IUIElement_add_DoubleTapped(target, (IDoubleTappedEventHandler *)&handlers[K_DOUBLE_TAPPED], &token);
    IUIElement_add_Holding(target, (IHoldingEventHandler *)&handlers[K_HOLDING], &token);
    IPanel_get_Children(panel, &children);
    IVector_UIElement_Append(children, target);
    IVector_UIElement_Release(children);
    IGrid_QueryInterface(grid, &IID_IUIElement, (void **)&ui);
    IWindow_put_Content(window, ui);
    IUIElement_Release(ui);
    IPanel_Release(panel);
    IBorder_Release(border);
    IGrid_Release(grid);
}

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
    return IInspectable_QueryInterface(app->inner, iid, out);
}
static ULONG WINAPI app_AddRef(IApplicationOverrides *iface) { return InterlockedIncrement(&impl_from_overrides(iface)->ref); }
static ULONG WINAPI app_Release(IApplicationOverrides *iface)
{
    struct app *app = impl_from_overrides(iface);
    ULONG ref = InterlockedDecrement(&app->ref);
    if (!ref) { IInspectable_Release(app->inner); free(app); }
    return ref;
}
static HRESULT WINAPI app_GetIids(IApplicationOverrides *iface, ULONG *count, IID **iids) { return E_NOTIMPL; }
static HRESULT WINAPI app_GetRuntimeClassName(IApplicationOverrides *iface, HSTRING *name) { *name = hs(L"XamlInput.App"); return S_OK; }
static HRESULT WINAPI app_GetTrustLevel(IApplicationOverrides *iface, TrustLevel *level) { *level = BaseTrust; return S_OK; }
static HRESULT WINAPI app_OnActivated(IApplicationOverrides *iface, IActivatedEventArgs *args) { return S_OK; }

static HRESULT WINAPI app_OnLaunched(IApplicationOverrides *iface, ILaunchActivatedEventArgs *args)
{
    IWindowStatics *window_statics = get_factory(L"Windows.UI.Xaml.Window", &IID_IWindowStatics);
    IWindow *window;

    IWindowStatics_get_Current(window_statics, &window);
    IWindowStatics_Release(window_statics);
    build_tree(window);
    IWindow_Activate(window);
    IWindow_Release(window);
    SetTimer(NULL, 0, 1500, start_tests);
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

static HRESULT WINAPI init_QueryInterface(IApplicationInitializationCallback *iface, REFIID iid, void **out)
{
    *out = iface;
    return S_OK;
}
static ULONG WINAPI init_AddRef(IApplicationInitializationCallback *iface) { return 2; }
static ULONG WINAPI init_Release(IApplicationInitializationCallback *iface) { return 1; }

static HRESULT WINAPI init_Invoke(IApplicationInitializationCallback *iface, IApplicationInitializationCallbackParams *params)
{
    IApplicationFactory *factory = get_factory(L"Windows.UI.Xaml.Application", &IID_IApplicationFactory);
    struct app *app = calloc(1, sizeof(*app));
    IApplication *base;

    app->IApplicationOverrides_iface.lpVtbl = &app_vtbl;
    app->ref = 1;
    IApplicationFactory_CreateInstance(factory, (IInspectable *)&app->IApplicationOverrides_iface, &app->inner, &base);
    IApplication_Release(base);
    IApplicationFactory_Release(factory);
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
    hr = IApplicationStatics_Start(statics, &init_callback);
    check(hr == S_OK, "Application.Start returned after exit, hr %#lx", hr);
    IApplicationStatics_Release(statics);
    printf("%d checks, %d failures: %s\n", checks, failures, failures ? "FAIL" : "PASS");
    return failures ? 1 : 0;
}
