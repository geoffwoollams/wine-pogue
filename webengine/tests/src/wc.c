/* wc.exe: input methods, real touches, dragging, the file window, sign-in, Ctrl+wheel and what is refused offline */
#define COBJMACROS
#define _WIN32_WINNT 0x0a00
#define main wv_main
#include <winsock2.h>
#include "wv.c"
#undef main
#include <imm.h>
#include <commdlg.h>
#ifndef POINTER_FLAG_DOWN
#define PT_TOUCH 2
#define TOUCH_FEEDBACK_NONE 3
#define POINTER_FLAG_INRANGE 2
#define POINTER_FLAG_INCONTACT 4
#define POINTER_FLAG_DOWN 0x10000
#define POINTER_FLAG_UP 0x40000
typedef struct { DWORD pointerType; UINT32 pointerId, frameId, pointerFlags; HANDLE sourceDevice; HWND hwndTarget; POINT ptPixelLocation, ptHimetricLocation, ptPixelLocationRaw, ptHimetricLocationRaw; DWORD dwTime; UINT32 historyCount; INT32 InputData; DWORD dwKeyStates; UINT64 PerformanceCount; int ButtonChangeType; } POINTER_INFO;
typedef struct { POINTER_INFO pointerInfo; UINT32 touchFlags, touchMask; RECT rcContact, rcContactRaw; UINT32 orientation, pressure; } POINTER_TOUCH_INFO;
#endif
#define InitializeTouchInjection(a,b) ((BOOL (WINAPI *)(UINT32,DWORD))GetProcAddress(GetModuleHandleW(L"user32"),"InitializeTouchInjection"))(a,b)
#define InjectTouchInput(a,b) ((BOOL (WINAPI *)(UINT32,const POINTER_TOUCH_INFO *))GetProcAddress(GetModuleHandleW(L"user32"),"InjectTouchInput"))(a,b)
static int auths, perms; static WCHAR realm[100];
static void cb2(void *ctx, enum uwpweb_event e, struct uwpweb_event_args *a)
{
    if (e == UWPWEB_AUTHENTICATION) { auths++; lstrcpynW(realm, a->message, 100); a->handled = TRUE; a->result = CoTaskMemAlloc(20); lstrcpyW(a->result, auths == 1 ? L"bad" : L"joe"); a->result2 = CoTaskMemAlloc(20); lstrcpyW(a->result2, L"pw"); return; }
    if (e == UWPWEB_PERMISSION) { perms++; a->success = !wcscmp(a->message, L"notifications"); return; }
    cb(ctx, e, a);
}
static SOCKET ls; static char lastreq[4096];
static DWORD WINAPI server(void *x)
{
    for (;;) { char b[4096]; SOCKET s = accept(ls, NULL, NULL); int n = recv(s, b, 4095, 0); const char *r;
        if (s == INVALID_SOCKET) return 0; b[max(n, 0)] = 0;
        if (strstr(b, " /secret") && !strstr(b, "am9lOnB3")) r = "HTTP/1.1 401 No\r\nWWW-Authenticate: Basic realm=\"Vault\"\r\nContent-Length: 2\r\nConnection: close\r\n\r\nno";
        else { if (!strstr(b, "favicon")) strcpy(lastreq, b); r = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: 27\r\nConnection: close\r\n\r\n<title>in</title><p>open</p>"; }
        send(s, r, strlen(r), 0); shutdown(s, 1); recv(s, b, 100, 0); closesocket(s); }
}
static BOOL CALLBACK find_dlg(HWND h, LPARAM p) { WCHAR c[64]; DWORD pid; GetClassNameW(h, c, 64); GetWindowThreadProcessId(h, &pid); if (pid == GetCurrentProcessId() && !wcscmp(c, L"#32770") && IsWindowVisible(h)) { *(HWND *)p = h; return FALSE; } return TRUE; }
static WCHAR pick[MAX_PATH]; static int picked;
static DWORD WINAPI chooser(void *x)
{
    HWND d = NULL, e; int i; for (i = 0; i < 500 && !d; i++) { EnumWindows(find_dlg, (LPARAM)&d); Sleep(20); } if (!d) return 0; Sleep(400);
    e = GetDlgItem(d, 0x47c); if (!e) e = GetDlgItem(d, 0x480); if (e) { SendMessageW(e, WM_SETTEXT, 0, (LPARAM)pick); picked = 1; } PostMessageW(d, WM_COMMAND, IDOK, 0); return 0;
}
static void touch(int n, DWORD flags, int x, int y) { POINTER_TOUCH_INFO t[2] = {0}; int i; POINT p; for (i = 0; i < n; i++) { at(x + i * 60, y, &p); t[i].pointerInfo.pointerType = PT_TOUCH; t[i].pointerInfo.pointerId = i + 10; t[i].pointerInfo.ptPixelLocation = p; t[i].pointerInfo.pointerFlags = flags; } if (!InjectTouchInput(n, t)) printf("     InjectTouchInput error %lu\n", GetLastError()); pump(20); }
/* the input method's text, set in the window's own thread */
static WNDPROC web_proc; static LONG has_himc;
static LRESULT CALLBACK ime_proc(HWND w, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_APP + 999) { HIMC h = ImmGetContext(w); has_himc = h != 0; if (!h) return 0;
        if (wp == 1) { ImmSetOpenStatus(h, TRUE); ImmSetCompositionStringW(h, SCS_SETSTR, (void *)lp, wcslen((WCHAR *)lp) * 2, NULL, 0); } if (wp == 2) ImmNotifyIME(h, NI_COMPOSITIONSTR, CPS_COMPLETE, 0);
        ImmReleaseContext(w, h); return 1; }
    return CallWindowProcW(web_proc, w, msg, wp, lp);
}
int main(int argc, char **argv)
{
    static const WCHAR page[] = L"<body style='margin:0;height:3000px'><input id=i style='position:absolute;left:20px;top:20px;width:300px;height:30px'>"
        L"<div id=s draggable=true style='position:absolute;left:20px;top:80px;width:100px;height:60px;background:red'>drag</div><div id=d style='position:absolute;left:300px;top:80px;width:200px;height:100px;background:#ccc'>here</div>"
        L"<input type=file id=f style='position:absolute;left:20px;top:200px;width:300px;height:30px'><button id=b style='position:absolute;left:20px;top:300px;width:200px;height:60px' onclick='log.push(\"click\")'>B</button>"
        L"<script>var log=[];for(const n of ['compositionstart','compositionupdate','compositionend'])i.addEventListener(n,e=>log.push(n.slice(11)+':'+e.data));"
        L"s.ondragstart=e=>e.dataTransfer.setData('text/plain','cargo');d.ondragover=e=>{e.preventDefault();log.push('over')};d.ondrop=e=>{e.preventDefault();log.push('drop:'+e.dataTransfer.getData('text/plain'))};s.ondragend=()=>log.push('end');"
        L"f.onchange=async()=>{log.push('file:'+f.files[0].name+':'+await f.files[0].text())};for(const n of ['touchstart','touchend','touchcancel'])b.addEventListener(n,e=>log.push(n+e.touches.length))</script>";
    HMODULE m = LoadLibraryW(L"uwpweb.dll"); WNDCLASSW wc = { 0 }; RECT r = { 10, 10, 790, 510 }; WSADATA wd; struct sockaddr_in a = { AF_INET }; int al = sizeof(a), i; WCHAR u[200]; HWND w; char net[8];
    G(create_ex) G(destroy) G(set_bounds) G(get_window) G(navigate) G(navigate_to_string) G(eval) G(get_url) G(focus) G(set_zoom)
    OleInitialize(NULL); WSAStartup(0x202, &wd); ls = socket(AF_INET, SOCK_STREAM, 0); a.sin_addr.s_addr = htonl(INADDR_LOOPBACK); bind(ls, (void *)&a, sizeof(a)); listen(ls, 5); getsockname(ls, (void *)&a, &al); CreateThread(NULL, 0, server, NULL, 0, NULL);
    wc.lpfnWndProc = DefWindowProcW; wc.lpszClassName = L"wv"; wc.hInstance = GetModuleHandleW(NULL); RegisterClassW(&wc);
    top = CreateWindowW(L"wv", L"wv", WS_POPUP | WS_VISIBLE, 0, 0, 800, 600, NULL, NULL, wc.hInstance, NULL); SetForegroundWindow(top); pump(100); t0 = GetTickCount();
    web = p_create_ex(top, cb2, NULL, NULL); p_set_bounds(web, &r, TRUE); ok(load(page), "page"); w = p_get_window(web); pump(500);
    if (argc > 1 && argv[1][0] == 'k') { int k; for (k = 0; k < 3; k++) { int c = crashed; ev(L"window.marker=1"); printf("KILL\n"); fflush(stdout); WAIT(crashed > c, 15000); ok(crashed > c, "told that the page is gone"); if (k == 2) break;
            waitjs(L"!!document.getElementById('b')&&!window.marker", 15000); ok(!wcscmp(ev(L"!!document.getElementById('b')&&!window.marker"), L"true"), "the page is back (%ls)", ev(L"1")); pump(500); ok(pixel(30, 110) == RGB(255,0,0), "and drawn: %06lx", pixel(30, 110)); }
        pump(5200); ok(load(page) && !wcscmp(ev(L"1+1"), L"2"), "opened again by the app after three"); p_destroy(web); printf("%d ok, %d failed\n", good, bad); return bad; }
    if (argc > 2 && argv[1][0] == 'v') { int k; WCHAR vu[600], *q; swprintf(vu, 600, L"%hs", argv[2]); r.left = r.top = 0; r.right = 1280; r.bottom = 720; SetWindowPos(top, 0, 0, 0, 1280, 720, 0); p_set_bounds(web, &r, TRUE); ok(go(vu), "video page, status %d", last_status); for (k = 0; k < 4; k++) { pump(3000); printf("     %ls\n", ev(L"report()")); fflush(stdout); } p_destroy(web); return 0; }
    if (argc > 2 && argv[1][0] == 'n') { int k; WCHAR vu[600]; for (k = 2; k < argc; k++) { swprintf(vu, 600, L"%hs", argv[k]); printf("%s %s\n", argv[k], go(vu) ? "shown" : "refused"); fflush(stdout); pump(700); } p_destroy(web); return 0; }   /* which addresses load */
    if (argc > 1 && argv[1][0] == 'm') { printf("     eval %ls\n", ev(L"1+1")); p_destroy(web); printf("%d ok, %d failed, %lu ms\n", good, bad, GetTickCount() - t0); return bad; }
    /* an input method */
    web_proc = (WNDPROC)SetWindowLongPtrW(w, GWLP_WNDPROC, (LONG_PTR)ime_proc);
    click(100, 35); waitjs(L"document.activeElement===i", 15000); for (i = 0; i < 100 && !SendMessageW(w, WM_APP + 999, 0, 0); i++) pump(20); ok(has_himc, "the field takes an input method");
    SendMessageW(w, WM_APP + 999, 1, (LPARAM)L"\x306b"); pump(100); SendMessageW(w, WM_APP + 999, 1, (LPARAM)L"\x306b\x307b"); waitjs(L"i.value.length===2", 15000); ok(!wcscmp(ev(L"i.value"), L"\x306b\x307b"), "composing %d chars", (int)wcslen(ev(L"i.value")));
    SendMessageW(w, WM_APP + 999, 2, 0); waitjs(L"log.some(x=>x.startsWith('end'))", 15000); ok(!wcscmp(ev(L"i.value+log.join()"), L"\x306b\x307bstart:,update:\x306b,update:\x306b\x307b,update:\x306b\x307b,end:\x306b\x307b"), "composition events: %ls", ev(L"escape(i.value+' '+log.join())"));
    ev(L"document.body.tabIndex=0;i.blur()"); pump(300); SendMessageW(w, WM_APP + 999, 0, 0); ok(!has_himc, "no input method outside a field");
    /* fingers through Windows' touch messages */
    ev(L"log.length=0"); InitializeTouchInjection(2, TOUCH_FEEDBACK_NONE); touch(1, POINTER_FLAG_DOWN | POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT, 60, 330); touch(1, POINTER_FLAG_UP, 60, 330); waitjs(L"log.includes('click')", 15000);
    pump(200); ok(!wcscmp(ev(L"log.join()"), L"touchstart1,touchend0,click"), "a tap: %ls", ev(L"log.join()"));
    ev(L"log.length=0"); touch(2, POINTER_FLAG_DOWN | POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT, 60, 330); touch(2, POINTER_FLAG_UP, 60, 330); waitjs(L"log.includes('touchend0')", 15000); ok(!wcscmp(ev(L"log.includes('touchstart2')&&log.includes('touchend0')"), L"true"), "two fingers: %ls", ev(L"log.join()"));
    /* dragging with the mouse */
    ev(L"log.length=0"); mouse(60, 100, MOUSEEVENTF_LEFTDOWN, 0); for (i = 1; i <= 20; i++) mouse(60 + i * 16, 100 + i, 0, 0); pump(200); mouse(381, 121, MOUSEEVENTF_LEFTUP, 0); waitjs(L"log.includes('end')", 3000);
    ok(!wcscmp(ev(L"log.includes('over')&&log.includes('drop:cargo')&&log.includes('end')"), L"true"), "dragged: %ls", ev(L"[...new Set(log)].join()"));
    /* a controller: the d-pad and the left stick move, A clicks, the right stick scrolls */
    { BOOL (WINAPI *pad)(struct uwpweb *, WORD, short, short, short, short) = (void *)GetProcAddress(m, "uwpweb_gamepad"); BOOL used;
      ev(L"log.length=0;i.focus();0"); for (i = 0; i < 6 && wcscmp(ev(L"document.activeElement.id"), L"b"); i++) { if (i & 1) pad(web, 0, 0, -30000, 0, 0); else pad(web, 2, 0, 0, 0, 0); pad(web, 0, 0, 0, 0, 0); pump(50); }
      ok(!wcscmp(ev(L"document.activeElement.id"), L"b"), "down moves to the button: %ls", ev(L"document.activeElement.id")); used = pad(web, 0x1000, 0, 0, 0, 0); pad(web, 0, 0, 0, 0, 0); waitjs(L"log.includes('click')", 5000); ok(used && !wcscmp(ev(L"log.includes('click')"), L"true"), "A clicks it: %ls", ev(L"log.join()"));
      for (i = 0; i < 10; i++) { pad(web, 0, 0, 0, 0, -30000); pump(20); } pad(web, 0, 0, 0, 0, 0); waitjs(L"scrollY>50", 5000); ok(_wtoi(ev(L"Math.round(scrollY)")) > 50, "the right stick scrolls to %ls", ev(L"scrollY")); pump(300); ev(L"scrollTo(0,0)"); waitjs(L"scrollY===0", 3000);
    }
    /* the file window */
    GetTempPathW(MAX_PATH, pick); lstrcatW(pick, L"wc-pick.txt"); write_file(pick, "contents"); ev(L"log.length=0"); CreateThread(NULL, 0, chooser, NULL, 0, NULL); click(60, 215); waitjs(L"log.length>0", 12000); ok(!wcscmp(ev(L"log.join()"), L"file:wc-pick.txt:contents"), "file window %d: %ls", picked, ev(L"log.join()"));
    /* Ctrl and the wheel */
    mouse(500, 400, 0, 0); key(VK_CONTROL, FALSE); mouse(500, 400, MOUSEEVENTF_WHEEL, 120); mouse(500, 400, MOUSEEVENTF_WHEEL, 120); key(VK_CONTROL, TRUE); waitjs(L"innerWidth<760", 15000); ok(_wtoi(ev(L"innerWidth")) < 760, "Ctrl+wheel zooms: %ls wide", ev(L"innerWidth")); p_set_zoom(web, 1);
    /* sign-in, permissions */
    swprintf(u, 200, L"http://127.0.0.1:%u/secret", ntohs(a.sin_port)); i = go(u); ok(i && auths == 2 && !wcscmp(realm, L"Vault"), "sign-in asked %d times (%ls), status %d", auths, realm, last_status); ok(!wcscmp(ev(L"document.title"), L"in"), "and let in");
    ev(L"Notification.requestPermission().then(x=>{window.n=x});navigator.geolocation.getCurrentPosition(()=>{window.g='yes'},e=>{window.g='no'+e.code})"); waitjs(L"!!window.n&&!!window.g", 4000); ok(!wcscmp(ev(L"n+g"), L"grantedno1"), "permissions asked %d: %ls", perms, ev(L"n+g"));
    ok(strstr(lastreq, "Windows NT 10.0") && !strstr(lastreq, "Electron") && !strstr(lastreq, "Linux"), "user agent: %.200s", strstr(lastreq, "User-Agent"));
    /* a controller's B goes back; a page that reads controllers itself has them to itself */
    { BOOL (WINAPI *pad)(struct uwpweb *, WORD, short, short, short, short) = (void *)GetProcAddress(m, "uwpweb_gamepad");
      swprintf(u, 200, L"http://127.0.0.1:%u/other", ntohs(a.sin_port)); go(u); pad(web, 0x2000, 0, 0, 0, 0); pad(web, 0, 0, 0, 0, 0); waitjs(L"location.pathname==='/secret'", 8000); ok(!wcscmp(ev(L"location.pathname"), L"/secret"), "B goes back: %ls", ev(L"location.pathname"));
      ev(L"navigator.getGamepads();window.onkeydown=()=>{window.moved=1};0"); pump(500); ok(pad(web, 2, 0, 0, 0, 0) && !pad(web, 0, 0, 0, 0, 0), "the page's own controllers"); }
    /* the network */
    ev(L"fetch('https://example.com/',{mode:'no-cors'}).then(()=>{window.e='reached'}).catch(()=>{window.e='refused'})"); waitjs(L"!!window.e", 20000); ok(!wcscmp(ev(L"e"), GetEnvironmentVariableA("WANT_NET", net, 8) ? L"reached" : L"refused"), "internet %ls", ev(L"e"));
    ev(L"fetch('https://vortex.data.microsoft.com/collect',{mode:'no-cors'}).then(()=>{window.v='reached'}).catch(()=>{window.v='refused'})"); waitjs(L"!!window.v", 9000); ok(!wcscmp(ev(L"v"), L"refused"), "telemetry %ls", ev(L"v"));
    { char ads[8]; ev(L"fetch('https://ib.adnxs.com/',{mode:'no-cors'}).then(()=>{window.ad='reached'}).catch(()=>{window.ad='refused'})"); waitjs(L"!!window.ad", 20000); ok(!wcscmp(ev(L"ad"), GetEnvironmentVariableA("WANT_ADS", ads, 8) ? L"reached" : L"refused"), "ad server %ls", ev(L"ad")); }
    ev(L"{const w=new WebSocket('wss://example.com/');w.onerror=()=>{window.ws='error'};w.onclose=()=>{window.ws='closed'}}try{const p=new RTCPeerConnection({iceServers:[{urls:'stun:stun.l.google.com:19302'}]});window.ice=[];p.onicecandidate=e=>{if(e.candidate)ice.push(e.candidate.type)};p.createDataChannel('x');p.createOffer().then(o=>p.setLocalDescription(o))}catch(e){window.ice=[String(e)]}"); pump(4000); printf("     web socket %ls, WebRTC candidates '%ls'\n", ev(L"ws"), ev(L"ice.join()"));
    p_destroy(web); pump(200); printf("%d ok, %d failed, %lu ms\n", good, bad, GetTickCount() - t0); return bad;
}
