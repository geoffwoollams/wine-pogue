/*
 * XAML keyboard and focus events: what Windows raises, in its order, for keys typed on a focused control
 *
 * PreviewKeyDown tunnels from the root to the focused element, KeyDown bubbles back, CharacterReceived follows;
 * Handled stops the route; Tab and Shift+Tab move the focus (LosingFocus, GettingFocus, LostFocus, GotFocus);
 * Enter and Space press a Button; a TextBox takes the characters typed.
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
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>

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
#define WIDL_using_Windows_UI_ViewManagement
#include "windows.ui.viewmanagement.h"
#define WIDL_using_Windows_UI_Input_Preview_Injection
#include "windows.ui.input.preview.injection.h"
#define WIDL_using_Windows_ApplicationModel_Activation
#include "windows.applicationmodel.activation.h"
#define WIDL_using_Windows_UI_Xaml
#define WIDL_using_Windows_UI_Xaml_Controls
#define WIDL_using_Windows_UI_Xaml_Controls_Primitives
#define WIDL_using_Windows_UI_Xaml_Interop
#define WIDL_using_Windows_UI_Xaml_Navigation
#define WIDL_using_Windows_UI_Xaml_Input
#define WIDL_using_Windows_UI_Xaml_Media
#include "windows.ui.xaml.h"

#ifndef VK_GAMEPAD_A
#define VK_GAMEPAD_A 0xc3
#define VK_GAMEPAD_DPAD_UP 0xcb
#define VK_GAMEPAD_DPAD_DOWN 0xcc
#define VK_GAMEPAD_DPAD_LEFT 0xcd
#define VK_GAMEPAD_DPAD_RIGHT 0xce
#endif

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

/* ---- the event log: "PreviewKeyDown(41)@root KeyDown(41)@b1 ..." ---- */

static char event_log[16384];
static IUIElement *root, *panel_ui, *row_ui, *b1, *b2, *b3, *b4, *tb, *mine_ui;
static int clicks1, clicks2;
static UINT32 handle_key_at_b1, handle_preview_at_panel, handle_tab_at_root;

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

static void reset_log(void) { event_log[0] = 0; }

static BOOL same(IUnknown *a, IUnknown *b)
{
    IUnknown *ua, *ub;
    BOOL ret;
    if (!a || !b) return FALSE;
    IUnknown_QueryInterface(a, &IID_IUnknown, (void **)&ua);
    IUnknown_QueryInterface(b, &IID_IUnknown, (void **)&ub);
    ret = ua == ub;
    IUnknown_Release(ua);
    IUnknown_Release(ub);
    return ret;
}

static const char *who(IInspectable *sender)
{
    if (same((IUnknown *)sender, (IUnknown *)b1)) return "b1";
    if (same((IUnknown *)sender, (IUnknown *)b2)) return "b2";
    if (same((IUnknown *)sender, (IUnknown *)b3)) return "b3";
    if (mine_ui && same((IUnknown *)sender, (IUnknown *)mine_ui)) return "mine";
    if (same((IUnknown *)sender, (IUnknown *)b4)) return "b4";
    if (same((IUnknown *)sender, (IUnknown *)tb)) return "tb";
    if (same((IUnknown *)sender, (IUnknown *)row_ui)) return "row";
    if (same((IUnknown *)sender, (IUnknown *)panel_ui)) return "panel";
    if (same((IUnknown *)sender, (IUnknown *)root)) return "root";
    return "?";
}

/* where a token is in the log, or -1 */
static int at(const char *token)
{
    const char *p = event_log;
    size_t len = strlen(token);
    int index = 0;

    while (*p)
    {
        if (!strncmp(p, token, len) && (p[len] == ' ' || !p[len])) return index;
        while (*p && *p != ' ') p++;
        while (*p == ' ') p++;
        index++;
    }
    return -1;
}

static BOOL in_order(const char *const *tokens, int count)
{
    int i, last = -1, pos;
    for (i = 0; i < count; i++)
    {
        if ((pos = at(tokens[i])) <= last) return FALSE;
        last = pos;
    }
    return TRUE;
}

enum kind { K_KEYDOWN, K_KEYUP, K_PREVIEWKEYDOWN, K_PREVIEWKEYUP, K_CHAR, K_GOT, K_LOST, K_GETTING, K_LOSING, K_CLICK };
static const char *const kind_names[] = { "KeyDown", "KeyUp", "PreviewKeyDown", "PreviewKeyUp", "Char", "GotFocus",
                                          "LostFocus", "GettingFocus", "LosingFocus", "Click" };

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
    const char *name = who(sender);
    IKeyRoutedEventArgs *key;
    ICharacterReceivedRoutedEventArgs *chr;
    __x_ABI_CWindows_CSystem_CVirtualKey vk = 0;
    WCHAR ch = 0;

    switch (handler->kind)
    {
    case K_KEYDOWN: case K_KEYUP: case K_PREVIEWKEYDOWN: case K_PREVIEWKEYUP:
        if (FAILED(IInspectable_QueryInterface(args, &IID_IKeyRoutedEventArgs, (void **)&key))) break;
        IKeyRoutedEventArgs_get_Key(key, &vk);
        log_event("%s(%x)@%s", kind_names[handler->kind], vk, name);
        if (handler->kind == K_KEYDOWN && !strcmp(name, "b1") && vk == handle_key_at_b1)
            IKeyRoutedEventArgs_put_Handled(key, TRUE);
        if (handler->kind == K_PREVIEWKEYDOWN && !strcmp(name, "panel") && vk == handle_preview_at_panel)
            IKeyRoutedEventArgs_put_Handled(key, TRUE);
        if (handler->kind == K_KEYDOWN && !strcmp(name, "root") && vk == handle_tab_at_root)
            IKeyRoutedEventArgs_put_Handled(key, TRUE);
        IKeyRoutedEventArgs_Release(key);
        break;
    case K_CHAR:
        if (FAILED(IInspectable_QueryInterface(args, &IID_ICharacterReceivedRoutedEventArgs, (void **)&chr))) break;
        ICharacterReceivedRoutedEventArgs_get_Character(chr, &ch);
        ICharacterReceivedRoutedEventArgs_Release(chr);
        log_event("Char(%c)@%s", (char)ch, name);
        break;
    case K_CLICK:
        if (!strcmp(name, "b1")) clicks1++;
        if (!strcmp(name, "b2")) clicks2++;
        log_event("Click@%s", name);
        break;
    default:
        log_event("%s@%s", kind_names[handler->kind], name);
        break;
    }
    return S_OK;
}

static const void *handler_vtbl[] = { handler_QueryInterface, handler_AddRef, handler_Release, handler_Invoke };
static struct handler handlers[] =
{
    { handler_vtbl, K_KEYDOWN }, { handler_vtbl, K_KEYUP }, { handler_vtbl, K_PREVIEWKEYDOWN }, { handler_vtbl, K_PREVIEWKEYUP },
    { handler_vtbl, K_CHAR }, { handler_vtbl, K_GOT }, { handler_vtbl, K_LOST }, { handler_vtbl, K_GETTING },
    { handler_vtbl, K_LOSING }, { handler_vtbl, K_CLICK },
};

static void listen_to(IUIElement *ui)
{
    EventRegistrationToken token;
    IUIElement5 *ui5;
    IUIElement7 *ui7;

    IUIElement_add_KeyDown(ui, (IKeyEventHandler *)&handlers[K_KEYDOWN], &token);
    IUIElement_add_KeyUp(ui, (IKeyEventHandler *)&handlers[K_KEYUP], &token);
    IUIElement_add_GotFocus(ui, (IRoutedEventHandler *)&handlers[K_GOT], &token);
    IUIElement_add_LostFocus(ui, (IRoutedEventHandler *)&handlers[K_LOST], &token);
    if (SUCCEEDED(IUIElement_QueryInterface(ui, &IID_IUIElement5, (void **)&ui5)))
    {
        IUIElement5_add_GettingFocus(ui5, (void *)&handlers[K_GETTING], &token);
        IUIElement5_add_LosingFocus(ui5, (void *)&handlers[K_LOSING], &token);
        IUIElement5_Release(ui5);
    }
    else check(0, "IUIElement5");
    if (SUCCEEDED(IUIElement_QueryInterface(ui, &IID_IUIElement7, (void **)&ui7)))
    {
        IUIElement7_add_PreviewKeyDown(ui7, (IKeyEventHandler *)&handlers[K_PREVIEWKEYDOWN], &token);
        IUIElement7_add_PreviewKeyUp(ui7, (IKeyEventHandler *)&handlers[K_PREVIEWKEYUP], &token);
        IUIElement7_add_CharacterReceived(ui7, (void *)&handlers[K_CHAR], &token);
        IUIElement7_Release(ui7);
    }
    else check(0, "IUIElement7");
}

/* ---- input ---- */

static HWND hwnd;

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

static void key(WORD vk, BOOL up)
{
    INPUT input = { INPUT_KEYBOARD };
    input.ki.wVk = vk;
    input.ki.wScan = MapVirtualKeyW(vk, MAPVK_VK_TO_VSC);
    input.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;
    SendInput(1, &input, sizeof(input));
    pump(60);
}

static void press(WORD vk)
{
    key(vk, FALSE);
    key(vk, TRUE);
    pump(150);
}

static IInspectable *focused(void)
{
    IFocusManagerStatics *statics = get_factory(L"Windows.UI.Xaml.Input.FocusManager", &IID_IFocusManagerStatics);
    IInspectable *element = NULL;
    IFocusManagerStatics_GetFocusedElement(statics, &element);
    IFocusManagerStatics_Release(statics);
    return element;
}

static BOOL is_focused(IUIElement *ui)
{
    IInspectable *element = focused();
    BOOL ret = same((IUnknown *)element, (IUnknown *)ui);
    if (element) IInspectable_Release(element);
    return ret;
}

static void focus(IUIElement *ui)
{
    IControl *control;
    boolean result = FALSE;
    IUIElement_QueryInterface(ui, &IID_IControl, (void **)&control);
    IControl_Focus(control, FocusState_Programmatic, &result);
    IControl_Release(control);
    log_event("returned");
    pump(200);
}

static IInspectable *boxed_int(INT32 v)
{
    IPropertyValueStatics *values = get_factory(L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics);
    IInspectable *out = NULL;
    IPropertyValueStatics_CreateInt32(values, v, &out);
    IPropertyValueStatics_Release(values);
    return out;
}

static IInspectable *boxed_string(const WCHAR *text)
{
    IPropertyValueStatics *values = get_factory(L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics);
    IInspectable *out = NULL;
    HSTRING str = hs(text);
    IPropertyValueStatics_CreateString(values, str, &out);
    WindowsDeleteString(str);
    IPropertyValueStatics_Release(values);
    return out;
}

/* Frame.GetNavigationState / SetNavigationState (SuspensionManager), IsNavigationStackEnabled */
/* ---- an app's own Button class (composing ours) that overrides OnPreviewKeyDown, OnPreviewKeyUp, OnCharacterReceived ---- */

struct my_button
{
    IControlOverrides6 IControlOverrides6_iface;
    IInspectable *inner;
    LONG ref;
};

static struct my_button *my_button_impl(IControlOverrides6 *iface)
{
    return CONTAINING_RECORD(iface, struct my_button, IControlOverrides6_iface);
}

static HRESULT WINAPI my_QueryInterface(IControlOverrides6 *iface, REFIID iid, void **out)
{
    struct my_button *impl = my_button_impl(iface);
    if (IsEqualGUID(iid, &IID_IControlOverrides6))
    {
        *out = iface;
        InterlockedIncrement(&impl->ref);
        return S_OK;
    }
    if (IsEqualGUID(iid, &IID_IUnknown) || IsEqualGUID(iid, &IID_IInspectable))
    {
        *out = iface;
        InterlockedIncrement(&impl->ref);
        return S_OK;
    }
    return IInspectable_QueryInterface(impl->inner, iid, out);
}
static ULONG WINAPI my_AddRef(IControlOverrides6 *iface) { return InterlockedIncrement(&my_button_impl(iface)->ref); }
static ULONG WINAPI my_Release(IControlOverrides6 *iface) { return InterlockedDecrement(&my_button_impl(iface)->ref); }
static HRESULT WINAPI my_GetIids(IControlOverrides6 *iface, ULONG *count, IID **iids) { return E_NOTIMPL; }
static HRESULT WINAPI my_GetRuntimeClassName(IControlOverrides6 *iface, HSTRING *name) { *name = hs(L"XamlKeys.MyButton"); return S_OK; }
static HRESULT WINAPI my_GetTrustLevel(IControlOverrides6 *iface, TrustLevel *level) { *level = BaseTrust; return S_OK; }

static HRESULT WINAPI my_OnPreviewKeyDown(IControlOverrides6 *iface, IKeyRoutedEventArgs *args)
{
    __x_ABI_CWindows_CSystem_CVirtualKey vk = 0;
    IKeyRoutedEventArgs_get_Key(args, &vk);
    log_event("OnPreviewKeyDown(%x)@mine", vk);
    if (vk == 'Z') IKeyRoutedEventArgs_put_Handled(args, TRUE);
    return S_OK;
}
static HRESULT WINAPI my_OnPreviewKeyUp(IControlOverrides6 *iface, IKeyRoutedEventArgs *args)
{
    __x_ABI_CWindows_CSystem_CVirtualKey vk = 0;
    IKeyRoutedEventArgs_get_Key(args, &vk);
    log_event("OnPreviewKeyUp(%x)@mine", vk);
    return S_OK;
}
static HRESULT WINAPI my_OnCharacterReceived(IControlOverrides6 *iface, ICharacterReceivedRoutedEventArgs *args)
{
    WCHAR ch = 0;
    ICharacterReceivedRoutedEventArgs_get_Character(args, &ch);
    log_event("OnCharacterReceived(%c)@mine", (char)ch);
    return S_OK;
}

static IControlOverrides6Vtbl my_button_vtbl =
{
    my_QueryInterface, my_AddRef, my_Release, my_GetIids, my_GetRuntimeClassName, my_GetTrustLevel,
    my_OnPreviewKeyDown, my_OnPreviewKeyUp, my_OnCharacterReceived,
};

static struct my_button mine = { { &my_button_vtbl }, NULL, 1 };

static void test_control_overrides6(void)
{
    IControlOverrides6 *base = NULL;
    HRESULT hr;

    if (!mine_ui) { check(0, "no composed button"); return; }
    hr = IInspectable_QueryInterface(mine.inner, &IID_IControlOverrides6, (void **)&base);
    check(hr == S_OK, "the Button the class composes has Control's IControlOverrides6, its base (%#lx)", hr);
    if (base)
    {
        hr = IControlOverrides6_OnPreviewKeyDown(base, NULL);
        check(hr == S_OK, "whose OnPreviewKeyDown does nothing more (%#lx)", hr);
        IControlOverrides6_Release(base);
    }
    focus(mine_ui);
    reset_log();
    press('Q');
    printf("Q on mine: %s\n", event_log);
    check(at("OnPreviewKeyDown(51)@mine") >= 0 && at("PreviewKeyDown(51)@panel") < at("OnPreviewKeyDown(51)@mine"),
          "the class's OnPreviewKeyDown is called as the key tunnels to it");
    check(at("OnCharacterReceived(q)@mine") >= 0, "and its OnCharacterReceived for the character");
    check(at("OnPreviewKeyUp(51)@mine") >= 0, "and OnPreviewKeyUp");
    reset_log();
    press('Z');
    printf("Z on mine: %s\n", event_log);
    check(at("OnPreviewKeyDown(5a)@mine") >= 0 && at("KeyDown(5a)@panel") < 0,
          "Handled in OnPreviewKeyDown stops the key's KeyDown");
}

/* ScrollViewer's scroll anchoring (IScrollAnchorProvider): content growing above the view doesn't move it */
static IScrollViewer *anchor_sv;
static IFrameworkElement *anchor_items[10];

static void build_anchor_test(IVector_UIElement *children)
{
    IStackPanel *stack = activate(L"Windows.UI.Xaml.Controls.StackPanel", &IID_IStackPanel);
    IContentControl *cc;
    IScrollAnchorProvider *provider;
    IVector_UIElement *items;
    IPanel *panel;
    IUIElement *ui;
    int i;

    anchor_sv = activate(L"Windows.UI.Xaml.Controls.ScrollViewer", &IID_IScrollViewer);
    if (!anchor_sv) return;
    IScrollViewer_QueryInterface(anchor_sv, &IID_IFrameworkElement, (void **)&ui);
    IFrameworkElement_put_Height((IFrameworkElement *)ui, 120);
    IFrameworkElement_put_Width((IFrameworkElement *)ui, 200);
    IFrameworkElement_put_HorizontalAlignment((IFrameworkElement *)ui, HorizontalAlignment_Left);
    IFrameworkElement_Release((IFrameworkElement *)ui);
    IStackPanel_QueryInterface(stack, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &items);
    IScrollViewer_QueryInterface(anchor_sv, &IID_IScrollAnchorProvider, (void **)&provider);
    check(provider != NULL, "ScrollViewer has IScrollAnchorProvider");
    for (i = 0; i < 10; i++)
    {
        IBorder *border = activate(L"Windows.UI.Xaml.Controls.Border", &IID_IBorder);
        IBrush *brush = solid(i * 20, 100, 200);
        IBorder_put_Background(border, brush);
        IBrush_Release(brush);
        IBorder_QueryInterface(border, &IID_IFrameworkElement, (void **)&anchor_items[i]);
        IFrameworkElement_put_Height(anchor_items[i], 50);
        IBorder_QueryInterface(border, &IID_IUIElement, (void **)&ui);
        IVector_UIElement_Append(items, ui);
        if (provider) IScrollAnchorProvider_RegisterAnchorCandidate(provider, ui);
        IUIElement_Release(ui);
        IBorder_Release(border);
    }
    if (provider) IScrollAnchorProvider_Release(provider);
    IVector_UIElement_Release(items);
    IPanel_Release(panel);
    IScrollViewer_QueryInterface(anchor_sv, &IID_IContentControl, (void **)&cc);
    IContentControl_put_Content(cc, (IInspectable *)stack);
    IContentControl_Release(cc);
    IStackPanel_Release(stack);
    IScrollViewer_QueryInterface(anchor_sv, &IID_IUIElement, (void **)&ui);
    IVector_UIElement_Append(children, ui);
    IUIElement_Release(ui);
}

static void test_scroll_anchor(void)
{
    IScrollAnchorProvider *provider;
    IScrollViewer4 *sv4;
    IUIElement *anchor = NULL;
    double offset = -1;

    if (!anchor_sv) return;
    {
        double eh = -1, vh = -1;
        IUIElement_UpdateLayout(root);
        pump(150);
        IScrollViewer_get_ExtentHeight(anchor_sv, &eh);
        IScrollViewer_get_ViewportHeight(anchor_sv, &vh);
        printf("anchor sv extent %g viewport %g\n", eh, vh);
    }
    IScrollViewer_ScrollToVerticalOffset(anchor_sv, 200);
    pump(200);
    IUIElement_UpdateLayout(root);
    pump(150);
    IScrollViewer_get_VerticalOffset(anchor_sv, &offset);
    check(offset == 200, "the anchoring ScrollViewer scrolled to 200 (%g)", offset);
    IScrollViewer_QueryInterface(anchor_sv, &IID_IScrollAnchorProvider, (void **)&provider);
    IScrollAnchorProvider_get_CurrentAnchor(provider, &anchor);
    {
        IUIElement *fifth;
        IFrameworkElement_QueryInterface(anchor_items[4], &IID_IUIElement, (void **)&fifth);
        check(anchor && same((IUnknown *)anchor, (IUnknown *)fifth), "its CurrentAnchor is the item at the top of the view");
        IUIElement_Release(fifth);
    }
    if (anchor) IUIElement_Release(anchor);
    IFrameworkElement_put_Height(anchor_items[0], 100);   /* 50 px more above the view */
    IUIElement_UpdateLayout(root);
    pump(150);
    IScrollViewer_get_VerticalOffset(anchor_sv, &offset);
    check(offset == 250, "an item above the view growing by 50 moves the offset with it (%g)", offset);

    IScrollViewer_QueryInterface(anchor_sv, &IID_IScrollViewer4, (void **)&sv4);
    IScrollViewer4_put_VerticalAnchorRatio(sv4, NAN);
    IFrameworkElement_put_Height(anchor_items[0], 50);
    IUIElement_UpdateLayout(root);
    pump(150);
    IScrollViewer_get_VerticalOffset(anchor_sv, &offset);
    check(offset == 250, "with VerticalAnchorRatio NaN it doesn't (%g)", offset);
    IScrollViewer4_put_VerticalAnchorRatio(sv4, 0);
    IScrollViewer4_Release(sv4);

    IScrollViewer_ScrollToVerticalOffset(anchor_sv, 0);
    pump(100);
    IUIElement_UpdateLayout(root);
    pump(150);
    IFrameworkElement_put_Height(anchor_items[0], 80);
    IUIElement_UpdateLayout(root);
    pump(150);
    IScrollViewer_get_VerticalOffset(anchor_sv, &offset);
    check(offset == 0, "and a view at the top stays at the top (%g)", offset);
    IScrollAnchorProvider_Release(provider);
}

/* the system's text size (Settings > Accessibility > Text size, TextScaleFactor in percent): text is laid out that
 * much larger unless IsTextScaleFactorEnabled is False */
static float text_width(IUIElement *text)
{
    Size size = {0};
    IUIElement_InvalidateMeasure(text);
    IUIElement_UpdateLayout(root);
    pump(100);
    IUIElement_get_DesiredSize(text, &size);
    return size.Width;
}

static void set_text_scale(DWORD percent)
{
    HKEY key;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Accessibility", 0, NULL, 0, KEY_ALL_ACCESS, NULL, &key, NULL))
        return;
    if (percent) RegSetValueExW(key, L"TextScaleFactor", 0, REG_DWORD, (BYTE *)&percent, sizeof(percent));
    else RegDeleteValueW(key, L"TextScaleFactor");
    RegCloseKey(key);
    Sleep(2100);   /* read again at most every 2 s */
}

/* UISettings.TextScaleFactorChanged, raised on a background thread when the setting changes */
static LONG scale_changed;
static HRESULT WINAPI scale_cb_QueryInterface(void *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI scale_cb_AddRef(void *iface) { return 2; }
static ULONG WINAPI scale_cb_Release(void *iface) { return 1; }
static HRESULT WINAPI scale_cb_Invoke(void *iface, IUISettings *sender, IInspectable *args)
{
    InterlockedIncrement(&scale_changed);
    return S_OK;
}
static const void *scale_cb_vtbl[] = { scale_cb_QueryInterface, scale_cb_AddRef, scale_cb_Release, scale_cb_Invoke };
static struct { const void *vtbl; } scale_cb = { scale_cb_vtbl };

static void test_text_scale(void)
{
    IUISettings2 *settings2 = activate(L"Windows.UI.ViewManagement.UISettings", &IID_IUISettings2);
    EventRegistrationToken scale_token = {0};
    DOUBLE factor = 0;
    ITextBlock *block = activate(L"Windows.UI.Xaml.Controls.TextBlock", &IID_ITextBlock);
    ITextBlock3 *block3 = NULL;
    IVector_UIElement *children;
    IPanel *panel;
    IUIElement *text;
    float normal, scaled, fixed;
    boolean found = FALSE;
    HSTRING str;
    UINT32 index;

    if (!block) return;
    WindowsCreateString(L"Scaled text", 11, &str);
    ITextBlock_put_Text(block, str);
    WindowsDeleteString(str);
    ITextBlock_put_FontSize(block, 20);
    ITextBlock_QueryInterface(block, &IID_IUIElement, (void **)&text);
    IUIElement_QueryInterface(panel_ui, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &children);
    IVector_UIElement_Append(children, text);
    normal = text_width(text);
    if (settings2) IUISettings2_add_TextScaleFactorChanged(settings2, (void *)&scale_cb, &scale_token);
    set_text_scale(150);
    scaled = text_width(text);
    if (settings2)
    {
        IUISettings2_get_TextScaleFactor(settings2, &factor);
        check(factor == 1.5, "UISettings.TextScaleFactor is 1.5 (%g)", factor);
        check(scale_changed >= 1, "and TextScaleFactorChanged was raised (%ld)", scale_changed);
    }
    check(scaled > normal * 1.35 && scaled < normal * 1.65, "at 150%% the text is half as wide again (%g, %g)", normal, scaled);
    ITextBlock_QueryInterface(block, &IID_ITextBlock3, (void **)&block3);
    if (block3) ITextBlock3_put_IsTextScaleFactorEnabled(block3, FALSE);
    fixed = text_width(text);
    check(fixed > normal * 0.95 && fixed < normal * 1.05, "but not with IsTextScaleFactorEnabled False (%g, %g)", normal, fixed);
    set_text_scale(0);
    if (settings2)
    {
        IUISettings2_remove_TextScaleFactorChanged(settings2, scale_token);
        IUISettings2_Release(settings2);
    }
    if (block3) ITextBlock3_Release(block3);
    if (SUCCEEDED(IVector_UIElement_IndexOf(children, text, &index, &found)) && found)
        IVector_UIElement_RemoveAt(children, index);
    IVector_UIElement_Release(children);
    IPanel_Release(panel);
    IUIElement_Release(text);
    ITextBlock_Release(block);
}

/* an element bigger than its slot: Stretch starts at the slot's left and top edges, Center sticks out on both sides */
static Point offset_in(IUIElement *element, IUIElement *parent)
{
    IGeneralTransform *transform = NULL;
    Point point = {0, 0}, out = {-999, -999};
    if (SUCCEEDED(IUIElement_TransformToVisual(element, parent, &transform)) && transform)
    {
        IGeneralTransform_TransformPoint(transform, point, &out);
        IGeneralTransform_Release(transform);
    }
    return out;
}

static void test_oversized_child(void)
{
    IGrid *grid = activate(L"Windows.UI.Xaml.Controls.Grid", &IID_IGrid);
    IBorder *stretch = activate(L"Windows.UI.Xaml.Controls.Border", &IID_IBorder);
    IBorder *centred = activate(L"Windows.UI.Xaml.Controls.Border", &IID_IBorder);
    IFrameworkElement *fe;
    IVector_UIElement *children, *grid_children;
    IUIElement *grid_ui, *stretch_ui, *centred_ui;
    IPanel *panel;
    boolean found = FALSE;
    UINT32 index;
    Point p;

    if (!grid || !stretch || !centred) return;
    IGrid_QueryInterface(grid, &IID_IFrameworkElement, (void **)&fe);
    IFrameworkElement_put_Width(fe, 60);
    IFrameworkElement_put_Height(fe, 40);
    IFrameworkElement_put_HorizontalAlignment(fe, HorizontalAlignment_Left);
    IFrameworkElement_put_VerticalAlignment(fe, VerticalAlignment_Top);
    IFrameworkElement_Release(fe);
    IBorder_QueryInterface(stretch, &IID_IFrameworkElement, (void **)&fe);
    IFrameworkElement_put_Width(fe, 100);
    IFrameworkElement_put_Height(fe, 80);
    IFrameworkElement_Release(fe);
    IBorder_QueryInterface(centred, &IID_IFrameworkElement, (void **)&fe);
    IFrameworkElement_put_Width(fe, 100);
    IFrameworkElement_put_Height(fe, 80);
    IFrameworkElement_put_HorizontalAlignment(fe, HorizontalAlignment_Center);
    IFrameworkElement_put_VerticalAlignment(fe, VerticalAlignment_Center);
    IFrameworkElement_Release(fe);
    IGrid_QueryInterface(grid, &IID_IUIElement, (void **)&grid_ui);
    IBorder_QueryInterface(stretch, &IID_IUIElement, (void **)&stretch_ui);
    IBorder_QueryInterface(centred, &IID_IUIElement, (void **)&centred_ui);
    IGrid_QueryInterface(grid, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &grid_children);
    IVector_UIElement_Append(grid_children, stretch_ui);
    IVector_UIElement_Append(grid_children, centred_ui);
    IPanel_Release(panel);
    IUIElement_QueryInterface(panel_ui, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &children);
    IVector_UIElement_Append(children, grid_ui);
    IUIElement_UpdateLayout(root);
    pump(100);
    p = offset_in(stretch_ui, grid_ui);
    check(p.X == 0 && p.Y == 0, "a Stretch child bigger than its slot starts at its top left (%g,%g)", p.X, p.Y);
    p = offset_in(centred_ui, grid_ui);
    check(p.X == -20 && p.Y == -20, "a centred one sticks out on both sides (%g,%g)", p.X, p.Y);
    if (SUCCEEDED(IVector_UIElement_IndexOf(children, grid_ui, &index, &found)) && found)
        IVector_UIElement_RemoveAt(children, index);
    IVector_UIElement_Release(children);
    IVector_UIElement_Release(grid_children);
    IPanel_Release(panel);
    IUIElement_Release(grid_ui);
    IUIElement_Release(stretch_ui);
    IUIElement_Release(centred_ui);
    IBorder_Release(stretch);
    IBorder_Release(centred);
    IGrid_Release(grid);
}

/* access keys: Alt enters the display mode (AccessKeyManager reports it and raises IsDisplayModeEnabledChanged),
 * the key invokes; keys inside an IsAccessKeyScope element work once that one is invoked */
static const GUID IID_IAccessKeyManagerStatics_test = {0x4ca0efe6,0xd9c8,0x4ebc,{0xb4,0xc7,0x30,0xd1,0x83,0x8a,0x81,0xf1}};
typedef struct { struct akm_vtbl *lpVtbl; } akm;
struct akm_vtbl
{
    void *qi, *addref;
    ULONG (WINAPI *Release)(akm *);
    void *iids, *name, *trust;
    HRESULT (WINAPI *get_IsDisplayModeEnabled)(akm *, boolean *);
    HRESULT (WINAPI *add_IsDisplayModeEnabledChanged)(akm *, IUnknown *, EventRegistrationToken *);
    HRESULT (WINAPI *remove_IsDisplayModeEnabledChanged)(akm *, EventRegistrationToken);
    HRESULT (WINAPI *ExitDisplayMode)(akm *);
};

static LONG display_changes;
static HRESULT WINAPI dm_cb_QueryInterface(void *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI dm_cb_AddRef(void *iface) { return 2; }
static ULONG WINAPI dm_cb_Release(void *iface) { return 1; }
static HRESULT WINAPI dm_cb_Invoke(void *iface, IInspectable *sender, IInspectable *args)
{
    display_changes++;
    return S_OK;
}
static const void *dm_cb_vtbl[] = { dm_cb_QueryInterface, dm_cb_AddRef, dm_cb_Release, dm_cb_Invoke };
static struct { const void *vtbl; } dm_cb = { dm_cb_vtbl };

struct invoked_cb { const void *vtbl; int count; };
static HRESULT WINAPI inv_cb_QueryInterface(void *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI inv_cb_AddRef(void *iface) { return 2; }
static ULONG WINAPI inv_cb_Release(void *iface) { return 1; }
static HRESULT WINAPI inv_cb_Invoke(void *iface, IInspectable *sender, IInspectable *args)
{
    ((struct invoked_cb *)iface)->count++;
    return S_OK;
}
static const void *inv_cb_vtbl[] = { inv_cb_QueryInterface, inv_cb_AddRef, inv_cb_Release, inv_cb_Invoke };

static IUIElement4 *access_button(const WCHAR *key, struct invoked_cb *cb)
{
    IUIElement4 *e4 = activate(L"Windows.UI.Xaml.Controls.Button", &IID_IUIElement4);
    EventRegistrationToken token;
    HSTRING str;

    if (!e4) return NULL;
    WindowsCreateString(key, wcslen(key), &str);
    IUIElement4_put_AccessKey(e4, str);
    WindowsDeleteString(str);
    IUIElement4_add_AccessKeyInvoked(e4, (void *)cb, &token);
    return e4;
}

/* a pixel of the window as drawn now (0xRRGGBB), or 0xdeadbeef */
static DWORD window_pixel(int x, int y)
{
    BITMAPINFO info = {{ sizeof(info.bmiHeader) }};
    DWORD *bits, ret = 0xdeadbeef;
    HDC hdc, mem;
    HBITMAP bitmap;

    RedrawWindow(hwnd, NULL, NULL, RDW_INVALIDATE | RDW_UPDATENOW);
    hdc = GetDC(hwnd);
    mem = CreateCompatibleDC(hdc);
    info.bmiHeader.biWidth = 1;
    info.bmiHeader.biHeight = -1;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    bitmap = CreateDIBSection(mem, &info, DIB_RGB_COLORS, (void **)&bits, NULL, 0);
    SelectObject(mem, bitmap);
    if (BitBlt(mem, 0, 0, 1, 1, hdc, x, y, SRCCOPY)) ret = bits[0] & 0xffffff;
    DeleteDC(mem);
    DeleteObject(bitmap);
    ReleaseDC(hwnd, hdc);
    return ret;
}

static void test_access_keys(void)
{
    static struct invoked_cb outer_cb = { inv_cb_vtbl }, inner_cb = { inv_cb_vtbl }, scope_cb = { inv_cb_vtbl };
    akm *manager = get_factory(L"Windows.UI.Xaml.Input.AccessKeyManager", &IID_IAccessKeyManagerStatics_test);
    IUIElement4 *outer, *inner, *scope4;
    IStackPanel *scope;
    IVector_UIElement *children, *scope_children;
    IUIElement *ui;
    IPanel *panel;
    EventRegistrationToken token;
    boolean mode = TRUE, found = FALSE;
    UINT32 index;
    HSTRING str;

    if (!manager) return;
    outer = access_button(L"T", &outer_cb);
    inner = access_button(L"Q", &inner_cb);
    scope = activate(L"Windows.UI.Xaml.Controls.StackPanel", &IID_IStackPanel);
    if (!outer || !inner || !scope) return;
    IStackPanel_QueryInterface(scope, &IID_IUIElement4, (void **)&scope4);
    IUIElement4_put_IsAccessKeyScope(scope4, TRUE);
    WindowsCreateString(L"S", 1, &str);
    IUIElement4_put_AccessKey(scope4, str);
    WindowsDeleteString(str);
    IUIElement4_add_AccessKeyInvoked(scope4, (void *)&scope_cb, &token);
    IStackPanel_QueryInterface(scope, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &scope_children);
    IPanel_Release(panel);
    IUIElement4_QueryInterface(inner, &IID_IUIElement, (void **)&ui);
    IVector_UIElement_Append(scope_children, ui);
    IUIElement_Release(ui);
    IUIElement_QueryInterface(panel_ui, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &children);
    IUIElement4_QueryInterface(outer, &IID_IUIElement, (void **)&ui);
    IVector_UIElement_Append(children, ui);
    IUIElement_Release(ui);
    IUIElement4_QueryInterface(scope4, &IID_IUIElement, (void **)&ui);
    IVector_UIElement_Append(children, ui);
    IUIElement_Release(ui);
    IUIElement_UpdateLayout(root);
    pump(100);

    manager->lpVtbl->add_IsDisplayModeEnabledChanged(manager, (IUnknown *)&dm_cb, &token);
    manager->lpVtbl->get_IsDisplayModeEnabled(manager, &mode);
    check(!mode, "not in access key display mode at first");
    press(VK_MENU);
    manager->lpVtbl->get_IsDisplayModeEnabled(manager, &mode);
    check(mode && display_changes == 1, "Alt enters it, IsDisplayModeEnabledChanged raised (%d, %ld)", mode, display_changes);
    {
        /* the key tip: a dark label centred under the button, just below it */
        IFrameworkElement *fe;
        double w = 0, h = 0;
        Point p;
        DWORD c;

        IUIElement4_QueryInterface(outer, &IID_IUIElement, (void **)&ui);
        p = offset_in(ui, root);
        IUIElement_QueryInterface(ui, &IID_IFrameworkElement, (void **)&fe);
        IFrameworkElement_get_ActualWidth(fe, &w);
        IFrameworkElement_get_ActualHeight(fe, &h);
        IFrameworkElement_Release(fe);
        IUIElement_Release(ui);
        c = window_pixel((int)(p.X + w / 2 + 5), (int)(p.Y + h + 4));
        check(c == 0x2b2b2b, "a key tip is drawn under the button (%#lx at %g,%g)", c, p.X + w / 2, p.Y + h + 3);
    }
    press(VK_ESCAPE);
    manager->lpVtbl->get_IsDisplayModeEnabled(manager, &mode);
    check(!mode && display_changes == 2, "Escape leaves it (%d, %ld)", mode, display_changes);
    press(VK_MENU);
    manager->lpVtbl->ExitDisplayMode(manager);
    manager->lpVtbl->get_IsDisplayModeEnabled(manager, &mode);
    check(!mode && display_changes == 4, "so does ExitDisplayMode (%d, %ld)", mode, display_changes);

    press(VK_MENU);
    press('Q');
    check(inner_cb.count == 0, "a key inside an access key scope does nothing from outside it (%d)", inner_cb.count);
    press('S');
    manager->lpVtbl->get_IsDisplayModeEnabled(manager, &mode);
    check(scope_cb.count == 1 && mode, "the scope's own key enters it, still in display mode (%d, %d)", scope_cb.count, mode);
    press('T');
    check(outer_cb.count == 0, "where the keys outside it don't work (%d)", outer_cb.count);
    press('Q');
    manager->lpVtbl->get_IsDisplayModeEnabled(manager, &mode);
    check(inner_cb.count == 1 && !mode, "but its own do, which leaves the display mode (%d, %d)", inner_cb.count, mode);
    press(VK_MENU);
    press('T');
    check(outer_cb.count == 1, "and the window's keys work again (%d)", outer_cb.count);
    manager->lpVtbl->ExitDisplayMode(manager);
    manager->lpVtbl->remove_IsDisplayModeEnabledChanged(manager, token);

    IUIElement4_QueryInterface(outer, &IID_IUIElement, (void **)&ui);
    if (SUCCEEDED(IVector_UIElement_IndexOf(children, ui, &index, &found)) && found) IVector_UIElement_RemoveAt(children, index);
    IUIElement_Release(ui);
    IUIElement4_QueryInterface(scope4, &IID_IUIElement, (void **)&ui);
    if (SUCCEEDED(IVector_UIElement_IndexOf(children, ui, &index, &found)) && found) IVector_UIElement_RemoveAt(children, index);
    IUIElement_Release(ui);
    IVector_UIElement_Release(children);
    IVector_UIElement_Release(scope_children);
    IPanel_Release(panel);
    IUIElement4_Release(scope4);
    IStackPanel_Release(scope);
    IUIElement4_Release(inner);
    IUIElement4_Release(outer);
    manager->lpVtbl->Release(manager);
}

/* XamlUICommand as a button's Command: Execute raises ExecuteRequested, CanExecuteRequested may say no, and
 * NotifyCanExecuteChanged makes the button ask again */
static const GUID IID_IXamlUICommandFactory_test = {0x1eec08c3,0xe061,0x5e10,{0x9f,0x2a,0x2b,0xaa,0x84,0x08,0x85,0xc2}};
static const GUID IID_IXamlUICommand_test = {0x8494f8d4,0xead1,0x5f01,{0xad,0x2e,0xa8,0xca,0xd4,0xf9,0xdc,0x0e}};
static const GUID IID_ICanExecuteRequestedEventArgs_test = {0xc8e75256,0x1950,0x505d,{0x99,0x3b,0x75,0x90,0x7e,0xf9,0x68,0x30}};
static const GUID IID_ICommand_test = {0xe5af3542,0xca67,0x4081,{0x99,0x5b,0x70,0x9d,0xd1,0x37,0x92,0xdf}};
typedef HRESULT (WINAPI *create_fn)(void *, IInspectable *, IInspectable **, IInspectable **);
typedef HRESULT (WINAPI *add_fn)(void *, void *, EventRegistrationToken *);
typedef HRESULT (WINAPI *void_fn)(void *);
typedef HRESULT (WINAPI *put_bool_fn)(void *, boolean);
#define VTBL(obj, i) (((void **)*(void **)(obj))[i])

static int executes;
static BOOL refuse;
static HRESULT WINAPI exec_cb_Invoke(void *iface, IInspectable *sender, IInspectable *args)
{
    executes++;
    return S_OK;
}
static HRESULT WINAPI can_cb_Invoke(void *iface, IInspectable *sender, IInspectable *args)
{
    void *can = NULL;
    if (refuse && SUCCEEDED(IInspectable_QueryInterface(args, &IID_ICanExecuteRequestedEventArgs_test, &can)))
    {
        ((put_bool_fn)VTBL(can, 8))(can, FALSE);
        IUnknown_Release((IUnknown *)can);
    }
    return S_OK;
}
static const void *exec_cb_vtbl[] = { inv_cb_QueryInterface, inv_cb_AddRef, inv_cb_Release, exec_cb_Invoke };
static const void *can_cb_vtbl[] = { inv_cb_QueryInterface, inv_cb_AddRef, inv_cb_Release, can_cb_Invoke };
static struct { const void *vtbl; } exec_cb = { exec_cb_vtbl }, can_cb = { can_cb_vtbl };

static void test_ui_command(void)
{
    void *factory = get_factory(L"Windows.UI.Xaml.Input.XamlUICommand", &IID_IXamlUICommandFactory_test);
    IInspectable *inner = NULL, *object = NULL;
    void *command = NULL, *icommand = NULL;
    IButtonBase *base = NULL;
    IButton *button;
    IUIElement *ui;
    IControl *control;
    IVector_UIElement *children;
    IPanel *panel;
    EventRegistrationToken token;
    boolean enabled = FALSE, found = FALSE;
    UINT32 index;

    if (!factory) return;
    ((create_fn)VTBL(factory, 6))(factory, NULL, &inner, &object);
    IUnknown_Release((IUnknown *)factory);
    check(object != NULL, "XamlUICommand made");
    if (!object) return;
    IInspectable_QueryInterface(object, &IID_IXamlUICommand_test, &command);
    IInspectable_QueryInterface(object, &IID_ICommand_test, &icommand);
    check(command && icommand, "it is an ICommand (%p, %p)", command, icommand);
    if (!command || !icommand) return;
    ((add_fn)VTBL(command, 17))(command, &exec_cb, &token);
    ((add_fn)VTBL(command, 19))(command, &can_cb, &token);

    button = activate(L"Windows.UI.Xaml.Controls.Button", &IID_IButton);
    IButton_QueryInterface(button, &IID_IButtonBase, (void **)&base);
    IButtonBase_put_Command(base, icommand);
    IButton_QueryInterface(button, &IID_IUIElement, (void **)&ui);
    IButton_QueryInterface(button, &IID_IControl, (void **)&control);
    IUIElement_QueryInterface(panel_ui, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &children);
    IVector_UIElement_Append(children, ui);
    IUIElement_UpdateLayout(root);
    pump(100);
    focus(ui);
    press(VK_SPACE);
    check(executes == 1, "pressing the button raises the command's ExecuteRequested (%d)", executes);
    refuse = TRUE;
    ((void_fn)VTBL(command, 21))(command);
    pump(100);
    IControl_get_IsEnabled(control, &enabled);
    check(!enabled, "NotifyCanExecuteChanged with CanExecuteRequested saying no disables the button");
    refuse = FALSE;
    ((void_fn)VTBL(command, 21))(command);
    pump(100);
    IControl_get_IsEnabled(control, &enabled);
    check(enabled, "and enables it again when it says yes");

    if (SUCCEEDED(IVector_UIElement_IndexOf(children, ui, &index, &found)) && found) IVector_UIElement_RemoveAt(children, index);
    IVector_UIElement_Release(children);
    IPanel_Release(panel);
    IControl_Release(control);
    IUIElement_Release(ui);
    IButtonBase_Release(base);
    IButton_Release(button);
    IUnknown_Release((IUnknown *)icommand);
    IUnknown_Release((IUnknown *)command);
    IInspectable_Release(object);
    if (inner) IInspectable_Release(inner);
}

/* FocusManager.TryFocusAsync / TryMoveFocusAsync: the focus moves and the operation reports it */
static void test_try_focus_async(void)
{
    IFocusManagerStatics5 *statics = get_factory(L"Windows.UI.Xaml.Input.FocusManager", &IID_IFocusManagerStatics5);
    IAsyncOperation_FocusMovementResult *op = NULL;
    IFocusMovementResult *result = NULL;
    IDependencyObject *object;
    AsyncStatus status = 0;
    IAsyncInfo *info;
    boolean ok = FALSE;

    if (!statics) return;
    focus(b1);
    IUIElement_QueryInterface(b2, &IID_IDependencyObject, (void **)&object);
    IFocusManagerStatics5_TryFocusAsync(statics, object, FocusState_Keyboard, &op);
    IDependencyObject_Release(object);
    check(op != NULL, "TryFocusAsync gives an operation");
    if (!op) { IFocusManagerStatics5_Release(statics); return; }
    IAsyncOperation_FocusMovementResult_QueryInterface(op, &IID_IAsyncInfo, (void **)&info);
    IAsyncInfo_get_Status(info, &status);
    IAsyncInfo_Release(info);
    IAsyncOperation_FocusMovementResult_GetResults(op, &result);
    if (result) IFocusMovementResult_get_Succeeded(result, &ok);
    check(status == Completed && ok && is_focused(b2), "completed, succeeded, with b2 focused (%d, %d)", status, ok);
    if (result) IFocusMovementResult_Release(result);
    IAsyncOperation_FocusMovementResult_Release(op);
    op = NULL;
    IFocusManagerStatics5_TryMoveFocusAsync(statics, FocusNavigationDirection_Previous, &op);
    result = NULL;
    ok = FALSE;
    if (op) IAsyncOperation_FocusMovementResult_GetResults(op, &result);
    if (result) IFocusMovementResult_get_Succeeded(result, &ok);
    check(ok && is_focused(b1), "TryMoveFocusAsync(Previous) moves back to b1 (%d)", ok);
    if (result) IFocusMovementResult_Release(result);
    if (op) IAsyncOperation_FocusMovementResult_Release(op);
    IFocusManagerStatics5_Release(statics);
}

/* FrameworkElement's base GoToElementStateCore goes to the template's state; InvalidateViewport is there for elements
 * that scroll their content themselves */
static void test_element_state_core(void)
{
    IFrameworkElementOverrides2 *overrides = NULL;
    IFrameworkElementProtected7 *protected7 = NULL;
    boolean done = FALSE;
    HSTRING str;

    IUIElement_QueryInterface(b1, &IID_IFrameworkElementOverrides2, (void **)&overrides);
    check(overrides != NULL, "a Button has FrameworkElement's GoToElementStateCore");
    if (overrides)
    {
        WindowsCreateString(L"Pressed", 7, &str);
        IFrameworkElementOverrides2_GoToElementStateCore(overrides, str, FALSE, &done);
        WindowsDeleteString(str);
        check(done, "which goes to its template's Pressed state");
        WindowsCreateString(L"NoSuchState", 11, &str);
        done = TRUE;
        IFrameworkElementOverrides2_GoToElementStateCore(overrides, str, FALSE, &done);
        WindowsDeleteString(str);
        check(!done, "and not to a state it doesn't have");
        WindowsCreateString(L"Normal", 6, &str);
        IFrameworkElementOverrides2_GoToElementStateCore(overrides, str, FALSE, &done);
        WindowsDeleteString(str);
        IFrameworkElementOverrides2_Release(overrides);
    }
    IUIElement_QueryInterface(b1, &IID_IFrameworkElementProtected7, (void **)&protected7);
    check(protected7 && IFrameworkElementProtected7_InvalidateViewport(protected7) == S_OK, "InvalidateViewport is there");
    if (protected7) IFrameworkElementProtected7_Release(protected7);
}

/* AnchorRequested: the handler sees the registered candidates and may name the anchor */
static int anchor_requests, anchor_candidates;
static IUIElement *anchor_choice;

static HRESULT WINAPI anchor_req_QueryInterface(void *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI anchor_req_AddRef(void *iface) { return 2; }
static ULONG WINAPI anchor_req_Release(void *iface) { return 1; }
static HRESULT WINAPI anchor_req_Invoke(void *iface, IInspectable *sender, IAnchorRequestedEventArgs *args)
{
    IVector_UIElement *candidates = NULL;
    UINT32 size = 0;

    anchor_requests++;
    IAnchorRequestedEventArgs_get_AnchorCandidates(args, &candidates);
    if (candidates)
    {
        IVector_UIElement_get_Size(candidates, &size);
        IVector_UIElement_Release(candidates);
    }
    anchor_candidates = size;
    if (anchor_choice) IAnchorRequestedEventArgs_put_Anchor(args, anchor_choice);
    return S_OK;
}
static const void *anchor_req_vtbl[] = { anchor_req_QueryInterface, anchor_req_AddRef, anchor_req_Release, anchor_req_Invoke };
static struct { const void *vtbl; } anchor_req_handler = { anchor_req_vtbl };

static void test_anchor_requested(void)
{
    IScrollAnchorProvider *provider;
    EventRegistrationToken token;
    IScrollViewer4 *sv4;
    IUIElement *anchor = NULL;

    if (!anchor_sv) return;
    IScrollViewer_QueryInterface(anchor_sv, &IID_IScrollViewer4, (void **)&sv4);
    IScrollViewer_QueryInterface(anchor_sv, &IID_IScrollAnchorProvider, (void **)&provider);
    IFrameworkElement_QueryInterface(anchor_items[7], &IID_IUIElement, (void **)&anchor_choice);
    IScrollViewer4_add_AnchorRequested(sv4, (void *)&anchor_req_handler, &token);
    IScrollViewer_ScrollToVerticalOffset(anchor_sv, 100);
    pump(200);
    IUIElement_UpdateLayout(root);
    pump(150);
    check(anchor_requests > 0 && anchor_candidates == 10, "AnchorRequested raised with the 10 candidates (%d, %d)",
          anchor_requests, anchor_candidates);
    IScrollAnchorProvider_get_CurrentAnchor(provider, &anchor);
    check(anchor && same((IUnknown *)anchor, (IUnknown *)anchor_choice), "the anchor its handler names is the anchor");
    if (anchor) IUIElement_Release(anchor);
    IScrollViewer4_remove_AnchorRequested(sv4, token);
    IUIElement_Release(anchor_choice);
    anchor_choice = NULL;
    IScrollAnchorProvider_Release(provider);
    IScrollViewer4_Release(sv4);
}

/* EffectiveViewportChanged: after a layout, the visible part of the ScrollViewers around the element in its own
 * coordinates, again whenever that changes */
static int viewport_calls;
static Rect viewport_last;
static double viewport_distance_y;

static HRESULT WINAPI viewport_QueryInterface(void *iface, REFIID iid, void **out) { *out = iface; return S_OK; }
static ULONG WINAPI viewport_AddRef(void *iface) { return 2; }
static ULONG WINAPI viewport_Release(void *iface) { return 1; }
static HRESULT WINAPI viewport_Invoke(void *iface, IInspectable *sender, IEffectiveViewportChangedEventArgs *args)
{
    viewport_calls++;
    IEffectiveViewportChangedEventArgs_get_EffectiveViewport(args, &viewport_last);
    IEffectiveViewportChangedEventArgs_get_BringIntoViewDistanceY(args, &viewport_distance_y);
    return S_OK;
}
static const void *viewport_vtbl[] = { viewport_QueryInterface, viewport_AddRef, viewport_Release, viewport_Invoke };
static struct { const void *vtbl; } viewport_handler = { viewport_vtbl };

static void test_effective_viewport(void)
{
    IFrameworkElement7 *fe7 = NULL;
    EventRegistrationToken token;
    int calls;

    if (!anchor_sv) return;
    IFrameworkElement_QueryInterface(anchor_items[5], &IID_IFrameworkElement7, (void **)&fe7);
    check(fe7 != NULL, "a Border has IFrameworkElement7");
    if (!fe7) return;
    IScrollViewer_ScrollToVerticalOffset(anchor_sv, 0);
    IUIElement_UpdateLayout(root);
    pump(150);
    IFrameworkElement7_add_EffectiveViewportChanged(fe7, (void *)&viewport_handler, &token);
    IUIElement_UpdateLayout(root);
    pump(150);
    printf("viewport %d: %g,%g %gx%g, distance %g\n", viewport_calls, viewport_last.X, viewport_last.Y,
           viewport_last.Width, viewport_last.Height, viewport_distance_y);
    check(viewport_calls == 1, "EffectiveViewportChanged raised once after the handler is added (%d)", viewport_calls);
    check(viewport_last.Y == -280 && viewport_last.Height == 120 && viewport_last.Width == 200,
          "the ScrollViewer's view, 280 above the sixth item (%g,%g %gx%g)", viewport_last.X, viewport_last.Y,
          viewport_last.Width, viewport_last.Height);
    check(viewport_distance_y == 210, "which is 210 from being in view (%g)", viewport_distance_y);
    calls = viewport_calls;
    IUIElement_UpdateLayout(root);
    pump(150);
    check(viewport_calls == calls, "not raised again while nothing changes (%d)", viewport_calls);
    IScrollViewer_ScrollToVerticalOffset(anchor_sv, 200);
    pump(200);
    IUIElement_UpdateLayout(root);
    pump(150);
    check(viewport_calls == calls + 1 && viewport_last.Y == -80, "scrolling 200 down raises it with the view 80 above (%d, %g)",
          viewport_calls, viewport_last.Y);
    check(viewport_distance_y == 10, "10 from being in view (%g)", viewport_distance_y);
    IFrameworkElement7_remove_EffectiveViewportChanged(fe7, token);
    IScrollViewer_ScrollToVerticalOffset(anchor_sv, 0);
    pump(200);
    IUIElement_UpdateLayout(root);
    pump(150);
    check(viewport_calls == calls + 1, "and not after the handler is removed (%d)", viewport_calls);
    IFrameworkElement7_Release(fe7);
}

/* RegisterPropertyChangedCallback on a built-in property: called once when the control changes it itself (a click
 * toggling IsOn: Calculator's x:Bind follows it) and once for SetValue */
static int property_callbacks;

static HRESULT WINAPI property_cb_QueryInterface(IDependencyPropertyChangedCallback *iface, REFIID iid, void **out)
{
    if (IsEqualGUID(iid, &IID_IUnknown) || IsEqualGUID(iid, &IID_IAgileObject) ||
        IsEqualGUID(iid, &IID_IDependencyPropertyChangedCallback))
    {
        *out = iface;
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI property_cb_AddRef(IDependencyPropertyChangedCallback *iface) { return 2; }
static ULONG WINAPI property_cb_Release(IDependencyPropertyChangedCallback *iface) { return 1; }
static HRESULT WINAPI property_cb_Invoke(IDependencyPropertyChangedCallback *iface, IDependencyObject *sender, IDependencyProperty *dp)
{
    property_callbacks++;
    return S_OK;
}
static IDependencyPropertyChangedCallbackVtbl property_cb_vtbl =
{
    property_cb_QueryInterface, property_cb_AddRef, property_cb_Release, property_cb_Invoke
};
static IDependencyPropertyChangedCallback property_cb = { &property_cb_vtbl };

static void test_property_callbacks(void)
{
    IToggleSwitchStatics *statics = get_factory(L"Windows.UI.Xaml.Controls.ToggleSwitch", &IID_IToggleSwitchStatics);
    IToggleSwitch *toggle = activate(L"Windows.UI.Xaml.Controls.ToggleSwitch", &IID_IToggleSwitch);
    IDependencyProperty *is_on = NULL;
    IDependencyObject2 *do2 = NULL;
    IDependencyObject *dobj = NULL;
    IPropertyValueStatics *pv;
    IInspectable *value = NULL;
    INT64 token = 0;
    HRESULT hr;

    if (!statics || !toggle) { check(0, "a ToggleSwitch and its statics"); return; }
    IToggleSwitchStatics_get_IsOnProperty(statics, &is_on);
    IToggleSwitch_QueryInterface(toggle, &IID_IDependencyObject2, (void **)&do2);
    IToggleSwitch_QueryInterface(toggle, &IID_IDependencyObject, (void **)&dobj);
    hr = IDependencyObject2_RegisterPropertyChangedCallback(do2, is_on, &property_cb, &token);
    check(hr == S_OK, "RegisterPropertyChangedCallback on ToggleSwitch.IsOnProperty (%#lx)", hr);
    IToggleSwitch_put_IsOn(toggle, TRUE);
    check(property_callbacks == 1, "IsOn changed by the control calls it once (%d)", property_callbacks);
    property_callbacks = 0;
    pv = get_factory(L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics);
    IPropertyValueStatics_CreateBoolean(pv, FALSE, &value);
    IDependencyObject_SetValue(dobj, is_on, value);
    check(property_callbacks == 1, "and SetValue once (%d)", property_callbacks);
    IDependencyObject2_UnregisterPropertyChangedCallback(do2, is_on, token);
    IInspectable_Release(value);
    IPropertyValueStatics_Release(pv);
    IDependencyObject_Release(dobj);
    IDependencyObject2_Release(do2);
    IDependencyProperty_Release(is_on);
    IToggleSwitch_Release(toggle);
    IToggleSwitchStatics_Release(statics);
}

static void test_frame_state(void)
{
    IFrame *frame = activate(L"Windows.UI.Xaml.Controls.Frame", &IID_IFrame), *frame2;
    IFrame4 *frame4;
    IFrame5 *frame5;
    TypeName page = { NULL, TypeKind_Metadata };
    IInspectable *p1 = boxed_int(5), *p2 = boxed_string(L"two, with a comma"), *p3 = boxed_int(7);
    HSTRING state = NULL, state2 = NULL;
    boolean ok = FALSE;
    INT32 depth = -1;
    HRESULT hr;

    if (!frame) return;
    page.Name = hs(L"Windows.UI.Xaml.Controls.Page");
    IFrame_Navigate(frame, page, p1, &ok);
    IFrame_Navigate(frame, page, p2, &ok);
    IFrame_Navigate(frame, page, NULL, &ok);
    IFrame_GoBack(frame);
    hr = IFrame_GetNavigationState(frame, &state);
    printf("navigation state: %ls\n", state ? WindowsGetStringRawBuffer(state, NULL) : L"(none)");
    check(hr == S_OK && state, "GetNavigationState gives the history (%#lx)", hr);

    frame2 = activate(L"Windows.UI.Xaml.Controls.Frame", &IID_IFrame);
    hr = IFrame_SetNavigationState(frame2, state);
    check(hr == S_OK, "SetNavigationState takes it back (%#lx)", hr);
    IFrame_get_BackStackDepth(frame2, &depth);
    check(depth == 1, "with its back stack (%d)", depth);
    IFrame_get_CanGoForward(frame2, &ok);
    check(ok, "and its forward stack");
    hr = IFrame_GetNavigationState(frame2, &state2);
    check(hr == S_OK && !wcscmp(WindowsGetStringRawBuffer(state, NULL), WindowsGetStringRawBuffer(state2, NULL)),
          "and the same state again");
    WindowsDeleteString(state2);
    hr = IFrame_SetNavigationState(frame2, hs(L"nonsense"));
    check(FAILED(hr), "SetNavigationState refuses a string that isn't a state (%#lx)", hr);
    if (SUCCEEDED(IFrame_QueryInterface(frame2, &IID_IFrame4, (void **)&frame4)))
    {
        hr = IFrame4_SetNavigationStateWithNavigationControl(frame4, state, TRUE);
        check(hr == S_OK, "IFrame4.SetNavigationState without navigating (%#lx)", hr);
        IFrame4_Release(frame4);
    }
    else check(0, "IFrame4");
    WindowsDeleteString(state);

    /* a parameter that isn't a basic type can't be kept */
    IFrame_Navigate(frame, page, (IInspectable *)frame2, &ok);
    hr = IFrame_GetNavigationState(frame, &state);
    check(FAILED(hr), "GetNavigationState fails on a parameter of another type (%#lx)", hr);

    /* IsNavigationStackEnabled */
    if (SUCCEEDED(IFrame_QueryInterface(frame2, &IID_IFrame5, (void **)&frame5)))
    {
        INT32 before = -1, after = -2;
        IFrame_get_BackStackDepth(frame2, &before);
        IFrame5_put_IsNavigationStackEnabled(frame5, FALSE);
        IFrame_Navigate(frame2, page, p3, &ok);
        IFrame_get_BackStackDepth(frame2, &after);
        check(ok && after == before, "with IsNavigationStackEnabled false, Navigate leaves the history (%d, %d)", before, after);
        IFrame5_put_IsNavigationStackEnabled(frame5, TRUE);
        IFrame5_Release(frame5);
    }
    else check(0, "IFrame5");
    IFrame_Release(frame2);
    IFrame_Release(frame);
    IInspectable_Release(p1);
    IInspectable_Release(p2);
    IInspectable_Release(p3);
}

static void run_tests(void)
{
    IInspectable *element;
    ITextBox *text_box;
    HSTRING text;

    SetForegroundWindow(hwnd);
    pump(300);

    /* programmatic focus: b2, then b1 */
    focus(b2);
    reset_log();
    focus(b1);
    printf("focus b2->b1: %s\n", event_log);
    {
        static const char *const order[] = { "LosingFocus@b2", "GettingFocus@b1", "LostFocus@b2", "GotFocus@b1" };
        check(in_order(order, 4), "LosingFocus, GettingFocus, LostFocus, GotFocus in that order");
    }
    {
        static const char *const bubble[] = { "GotFocus@b1", "GotFocus@panel", "GotFocus@root" };
        static const char *const bubble2[] = { "GettingFocus@b1", "GettingFocus@panel", "GettingFocus@root" };
        check(in_order(bubble, 3), "GotFocus bubbles from b1 to its panel and the root");
        check(in_order(bubble2, 3), "GettingFocus bubbles too");
    }
    check(at("GettingFocus@b1") < at("returned") && at("returned") < at("LostFocus@b2") &&
          at("returned") < at("GotFocus@b1"), "GettingFocus is raised inside Focus(), LostFocus and GotFocus after it returns");
    element = focused();
    check(same((IUnknown *)element, (IUnknown *)b1), "FocusManager.GetFocusedElement is b1");
    if (element) IInspectable_Release(element);

    /* a key: PreviewKeyDown tunnels, KeyDown bubbles, then the character, then the key's up */
    reset_log();
    press('A');
    printf("A on b1: %s\n", event_log);
    {
        static const char *const order[] = { "PreviewKeyDown(41)@root", "PreviewKeyDown(41)@panel", "PreviewKeyDown(41)@b1",
                                             "KeyDown(41)@b1", "KeyDown(41)@panel", "KeyDown(41)@root" };
        static const char *const up[] = { "PreviewKeyUp(41)@root", "PreviewKeyUp(41)@b1", "KeyUp(41)@b1", "KeyUp(41)@root" };
        check(in_order(order, 6), "PreviewKeyDown tunnels from the root, then KeyDown bubbles from the focused button");
        check(at("Char(a)@b1") > at("KeyDown(41)@root"), "CharacterReceived comes after KeyDown");
        check(at("Char(a)@root") > at("Char(a)@b1"), "and bubbles to the root");
        check(in_order(up, 4), "PreviewKeyUp tunnels and KeyUp bubbles on release");
    }

    /* Handled */
    reset_log();
    handle_key_at_b1 = 'B';
    press('B');
    handle_key_at_b1 = 0;
    printf("B handled at b1: %s\n", event_log);
    check(at("KeyDown(42)@b1") >= 0 && at("KeyDown(42)@panel") < 0 && at("KeyDown(42)@root") < 0,
          "KeyDown handled by the button goes no further");
    reset_log();
    handle_preview_at_panel = 'C';
    press('C');
    handle_preview_at_panel = 0;
    printf("C preview handled at panel: %s\n", event_log);
    check(at("PreviewKeyDown(43)@root") >= 0 && at("PreviewKeyDown(43)@b1") < 0 && at("KeyDown(43)@b1") < 0 &&
          at("KeyDown(43)@root") < 0, "PreviewKeyDown handled on the way down stops the key there, and KeyDown");

    /* Tab moves the focus, after the key's KeyDown */
    reset_log();
    press(VK_TAB);
    printf("Tab: %s\n", event_log);
    element = focused();
    check(same((IUnknown *)element, (IUnknown *)b2), "Tab moves the focus to b2");
    if (element) IInspectable_Release(element);
    check(at("KeyDown(9)@root") >= 0 && at("KeyDown(9)@root") < at("LosingFocus@b1"), "after Tab's KeyDown has bubbled");
    check(at("KeyUp(9)@b2") >= 0, "and its KeyUp goes to the new focus");

    /* Shift+Tab back */
    reset_log();
    key(VK_SHIFT, FALSE);
    press(VK_TAB);
    key(VK_SHIFT, TRUE);
    element = focused();
    check(same((IUnknown *)element, (IUnknown *)b1), "Shift+Tab moves it back to b1");
    if (element) IInspectable_Release(element);

    /* a handled Tab moves nothing */
    reset_log();
    handle_tab_at_root = VK_TAB;
    press(VK_TAB);
    handle_tab_at_root = 0;
    element = focused();
    check(same((IUnknown *)element, (IUnknown *)b1), "a Tab whose KeyDown was handled leaves the focus");
    if (element) IInspectable_Release(element);

    /* Enter and Space press the focused button */
    clicks1 = 0;
    reset_log();
    key(VK_RETURN, FALSE);
    check(clicks1 == 1, "Enter clicks the button as it goes down (%d)", clicks1);
    key(VK_RETURN, TRUE);
    key(VK_SPACE, FALSE);
    check(clicks1 == 1, "Space does not click on the way down (%d)", clicks1);
    key(VK_SPACE, TRUE);
    check(clicks1 == 2, "but when it is released (%d)", clicks1);

    /* arrows do not move the focus between buttons (XYFocusKeyboardNavigation is off by default) */
    press(VK_DOWN);
    element = focused();
    check(same((IUnknown *)element, (IUnknown *)b1), "Down leaves the focus on b1");
    if (element) IInspectable_Release(element);

    /* a TextBox takes what is typed */
    focus(tb);
    reset_log();
    press('H');
    press('I');
    pump(200);
    printf("typing in tb: %s\n", event_log);
    IUIElement_QueryInterface(tb, &IID_ITextBox, (void **)&text_box);
    ITextBox_get_Text(text_box, &text);
    check(!wcscmp(WindowsGetStringRawBuffer(text, NULL), L"hi"), "the TextBox has the text typed (%ls)",
          WindowsGetStringRawBuffer(text, NULL));
    WindowsDeleteString(text);
    ITextBox_Release(text_box);
    check(at("Char(h)@tb") >= 0, "CharacterReceived on the TextBox");

    /* a controller's d-pad moves the focus to the nearest element that way (XY navigation) */
    focus(b1);
    press(VK_GAMEPAD_DPAD_DOWN);
    check(is_focused(b2), "d-pad Down: b1 to b2");
    press(VK_GAMEPAD_DPAD_DOWN);
    check(is_focused(tb), "d-pad Down: b2 to the TextBox");
    press(VK_GAMEPAD_DPAD_DOWN);
    check(is_focused(b3), "d-pad Down: the TextBox to b3, below it on the left");
    press(VK_GAMEPAD_DPAD_RIGHT);
    check(is_focused(b4), "d-pad Right: b3 to b4 beside it");
    press(VK_GAMEPAD_DPAD_RIGHT);
    check(is_focused(b4), "d-pad Right with nothing that way leaves it on b4");
    press(VK_GAMEPAD_DPAD_LEFT);
    check(is_focused(b3), "d-pad Left: back to b3");
    press(VK_GAMEPAD_DPAD_UP);
    check(is_focused(tb), "d-pad Up: b3 to the TextBox");
    focus(b4);
    press(VK_GAMEPAD_DPAD_UP);
    check(is_focused(tb), "d-pad Up: b4 to the TextBox");
    press(VK_GAMEPAD_DPAD_DOWN);
    check(is_focused(b4), "and Down goes back to b4, where it came from");
    clicks1 = 0;
    focus(b1);
    press(VK_GAMEPAD_A);
    check(clicks1 == 1, "the A button clicks the focused button (%d)", clicks1);
    {
        IInspectable *el = focused();
        IControl *control;
        FocusState state = 0;
        if (el && SUCCEEDED(IInspectable_QueryInterface(el, &IID_IControl, (void **)&control)))
        {
            press(VK_GAMEPAD_DPAD_DOWN);
            IControl_Release(control);
            IUIElement_QueryInterface(b2, &IID_IControl, (void **)&control);
            IControl_get_FocusState(control, &state);
            IControl_Release(control);
        }
        if (el) IInspectable_Release(el);
        check(state == FocusState_Keyboard, "focus moved by the d-pad is in the Keyboard state (%d)", state);
    }

    /* a control's XYFocusDown names where the d-pad's Down goes, if that can take the focus */
    {
        IControl4 *control4 = NULL;
        IDependencyObject *target = NULL;
        IUIElement_QueryInterface(b1, &IID_IControl4, (void **)&control4);
        IUIElement_QueryInterface(b4, &IID_IDependencyObject, (void **)&target);
        if (control4 && target)
        {
            IControl4_put_XYFocusDown(control4, target);
            focus(b1);
            press(VK_GAMEPAD_DPAD_DOWN);
            check(is_focused(b4), "XYFocusDown b4: d-pad Down goes from b1 to b4");
            IUIElement_put_Visibility(b4, Visibility_Collapsed);
            pump(100);
            focus(b1);
            press(VK_GAMEPAD_DPAD_DOWN);
            check(is_focused(b2), "a collapsed XYFocusDown target is passed over: b1 to b2");
            IUIElement_put_Visibility(b4, Visibility_Visible);
            pump(100);
            IControl4_put_XYFocusDown(control4, NULL);
            focus(b1);
            press(VK_GAMEPAD_DPAD_DOWN);
            check(is_focused(b2), "and with none set, b1 to b2 again");
        }
        else check(FALSE, "a Button has IControl4 (%p)", control4);
        if (target) IDependencyObject_Release(target);
        if (control4) IControl4_Release(control4);
    }

    /* FocusManager.TryMoveFocus in a direction */
    {
        IFocusManagerStatics2 *statics = get_factory(L"Windows.UI.Xaml.Input.FocusManager", &IID_IFocusManagerStatics2);
        boolean moved = FALSE;
        focus(b3);
        IFocusManagerStatics2_TryMoveFocus(statics, FocusNavigationDirection_Right, &moved);
        pump(100);
        check(moved && is_focused(b4), "TryMoveFocus(Right) moves from b3 to b4 (%d)", moved);
        IFocusManagerStatics2_TryMoveFocus(statics, FocusNavigationDirection_Up, &moved);
        pump(100);
        check(moved && is_focused(tb), "TryMoveFocus(Up) moves from b4 to the TextBox above (%d)", moved);
        IFocusManagerStatics2_Release(statics);
    }

    /* the arrow keys move it too where XYFocusKeyboardNavigation is Enabled */
    {
        IUIElement5 *ui5;
        IUIElement_QueryInterface(root, &IID_IUIElement5, (void **)&ui5);
        IUIElement5_put_XYFocusKeyboardNavigation(ui5, XYFocusKeyboardNavigationMode_Enabled);
        focus(b1);
        press(VK_DOWN);
        check(is_focused(b2), "with XYFocusKeyboardNavigation Enabled, Down moves b1 to b2");
        IUIElement5_put_XYFocusKeyboardNavigation(ui5, XYFocusKeyboardNavigationMode_Disabled);
        press(VK_DOWN);
        check(is_focused(b2), "and Disabled, it doesn't");
        IUIElement5_put_XYFocusKeyboardNavigation(ui5, XYFocusKeyboardNavigationMode_Auto);
        IUIElement5_Release(ui5);
    }

    /* UIElement's overrides, which an app class's call as base.OnCreateAutomationPeer() and the like */
    {
        IUIElementOverrides *overrides = NULL;
        IUIElementOverrides7 *overrides7 = NULL;
        IUIElementOverrides8 *overrides8 = NULL;
        IInspectable *peer = (void *)1;
        IIterable_DependencyObject *order = (void *)1;
        HRESULT hr;

        hr = IUIElement_QueryInterface(b1, &IID_IUIElementOverrides, (void **)&overrides);
        check(hr == S_OK, "a Button has UIElement's IUIElementOverrides (%#lx)", hr);
        if (overrides)
        {
            hr = IUIElementOverrides_OnCreateAutomationPeer(overrides, (void *)&peer);
            check(hr == S_OK && !peer, "whose OnCreateAutomationPeer succeeds with no peer of its own (%#lx, %p)", hr, peer);
            IUIElementOverrides_Release(overrides);
        }
        hr = IUIElement_QueryInterface(b1, &IID_IUIElementOverrides7, (void **)&overrides7);
        check(hr == S_OK, "and IUIElementOverrides7 (%#lx)", hr);
        if (overrides7)
        {
            hr = IUIElementOverrides7_GetChildrenInTabFocusOrder(overrides7, &order);
            check(hr == S_OK && !order, "whose GetChildrenInTabFocusOrder leaves the default order (%#lx, %p)", hr, order);
            IUIElementOverrides7_Release(overrides7);
        }
        hr = IUIElement_QueryInterface(b1, &IID_IUIElementOverrides8, (void **)&overrides8);
        check(hr == S_OK, "and IUIElementOverrides8 (%#lx)", hr);
        if (overrides8)
        {
            hr = IUIElementOverrides8_OnBringIntoViewRequested(overrides8, NULL);
            check(hr == S_OK, "whose OnBringIntoViewRequested succeeds (%#lx)", hr);
            IUIElementOverrides8_Release(overrides8);
        }
    }
    test_frame_state();
    test_property_callbacks();
    test_control_overrides6();
    test_scroll_anchor();
    test_effective_viewport();
    test_anchor_requested();
    test_text_scale();
    test_oversized_child();
    test_access_keys();
    test_ui_command();
    test_try_focus_async();
    test_element_state_core();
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

static IUIElement *button(const WCHAR *label)
{
    IContentControl *cc = activate(L"Windows.UI.Xaml.Controls.Button", &IID_IContentControl);
    IPropertyValueStatics *values = get_factory(L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics);
    IInspectable *boxed;
    IButtonBase *base;
    IUIElement *ui;
    EventRegistrationToken token;
    HSTRING str = hs(label);

    IPropertyValueStatics_CreateString(values, str, &boxed);
    IContentControl_put_Content(cc, boxed);
    IInspectable_Release(boxed);
    WindowsDeleteString(str);
    IPropertyValueStatics_Release(values);
    IContentControl_QueryInterface(cc, &IID_IButtonBase, (void **)&base);
    IButtonBase_add_Click(base, (IRoutedEventHandler *)&handlers[K_CLICK], &token);
    IButtonBase_Release(base);
    IContentControl_QueryInterface(cc, &IID_IUIElement, (void **)&ui);
    IContentControl_Release(cc);
    return ui;
}

static void build_tree(IWindow *window)
{
    IGrid *grid = activate(L"Windows.UI.Xaml.Controls.Grid", &IID_IGrid);
    IStackPanel *stack = activate(L"Windows.UI.Xaml.Controls.StackPanel", &IID_IStackPanel);
    IVector_UIElement *children;
    IPanel *panel;
    IBrush *brush;

    IGrid_QueryInterface(grid, &IID_IPanel, (void **)&panel);
    brush = solid(240, 240, 240);
    IPanel_put_Background(panel, brush);
    IBrush_Release(brush);
    IGrid_QueryInterface(grid, &IID_IUIElement, (void **)&root);
    IStackPanel_QueryInterface(stack, &IID_IUIElement, (void **)&panel_ui);
    IPanel_get_Children(panel, &children);
    IVector_UIElement_Append(children, panel_ui);
    IVector_UIElement_Release(children);
    IPanel_Release(panel);

    b1 = button(L"One");
    b2 = button(L"Two");
    tb = activate(L"Windows.UI.Xaml.Controls.TextBox", &IID_IUIElement);
    IStackPanel_QueryInterface(stack, &IID_IPanel, (void **)&panel);
    IPanel_get_Children(panel, &children);
    IVector_UIElement_Append(children, b1);
    IVector_UIElement_Append(children, b2);
    IVector_UIElement_Append(children, tb);
    {
        IStackPanel *row = activate(L"Windows.UI.Xaml.Controls.StackPanel", &IID_IStackPanel);
        IPanel *row_panel;
        IVector_UIElement *row_children;

        IStackPanel_put_Orientation(row, Orientation_Horizontal);
        IStackPanel_QueryInterface(row, &IID_IUIElement, (void **)&row_ui);
        IVector_UIElement_Append(children, row_ui);
        b3 = button(L"Three");
        b4 = button(L"Four");
        IStackPanel_QueryInterface(row, &IID_IPanel, (void **)&row_panel);
        IPanel_get_Children(row_panel, &row_children);
        IVector_UIElement_Append(row_children, b3);
        IVector_UIElement_Append(row_children, b4);
        IVector_UIElement_Release(row_children);
        IPanel_Release(row_panel);
        IStackPanel_Release(row);
    }
    {
        IButtonFactory *factory = get_factory(L"Windows.UI.Xaml.Controls.Button", &IID_IButtonFactory);
        IButton *instance = NULL;
        if (factory && SUCCEEDED(IButtonFactory_CreateInstance(factory, (IInspectable *)&mine.IControlOverrides6_iface,
                                                               &mine.inner, &instance)))
        {
            IButton_QueryInterface(instance, &IID_IUIElement, (void **)&mine_ui);
            IButton_Release(instance);
            IVector_UIElement_Append(children, mine_ui);
        }
        if (factory) IButtonFactory_Release(factory);
    }
    build_anchor_test(children);
    IVector_UIElement_Release(children);
    IPanel_Release(panel);
    listen_to(root);
    listen_to(panel_ui);
    listen_to(b1);
    listen_to(b2);
    listen_to(tb);
    listen_to(b3);
    listen_to(b4);
    IWindow_put_Content(window, root);
    IStackPanel_Release(stack);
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
static HRESULT WINAPI app_GetRuntimeClassName(IApplicationOverrides *iface, HSTRING *name) { *name = hs(L"XamlKeys.App"); return S_OK; }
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
