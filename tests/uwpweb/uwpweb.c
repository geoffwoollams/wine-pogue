/* uwpweb test: the web view engine behind WebView and WebView2, in a plain window.
 * Prints one line per check and exits with the number of failures. Live web checks are skipped with
 * UWPWEB_TEST_OFFLINE=1. */

#include <stdarg.h>
#include <stdio.h>
#define COBJMACROS
#include "windef.h"
#include "winbase.h"
#include "winuser.h"
#include "objbase.h"
#include "shlwapi.h"
#include "wine/uwpweb.h"

static int failures;
static int completed, succeeded, last_status;
static WCHAR notified[1024], posted[1024], started_url[1024];
static int starting_count;

static void check( BOOL ok, const char *what, const WCHAR *detail )
{
    printf( "%s: %s%s%ls\n", ok ? "ok" : "FAIL", what, detail ? " -- " : "", detail ? detail : L"" );
    if (!ok) failures++;
}

static void callback( void *context, enum uwpweb_event event, struct uwpweb_event_args *args )
{
    switch (event)
    {
    case UWPWEB_NAVIGATION_STARTING:
        if (!args->is_frame) { starting_count++; lstrcpynW( started_url, args->url ? args->url : L"", 1024 ); }
        break;
    case UWPWEB_NAVIGATION_COMPLETED:
        if (args->is_frame) break;
        completed++;
        succeeded = args->success;
        last_status = args->status;
        break;
    case UWPWEB_SCRIPT_NOTIFY:
        lstrcpynW( notified, args->message, 1024 );
        break;
    case UWPWEB_WEB_MESSAGE:
        lstrcpynW( posted, args->message, 1024 );
        break;
    default:
        break;
    }
}

static void pump( DWORD ms )
{
    DWORD start = GetTickCount();
    MSG msg;
    while (GetTickCount() - start < ms)
    {
        while (PeekMessageW( &msg, NULL, 0, 0, PM_REMOVE ))
        {
            TranslateMessage( &msg );
            DispatchMessageW( &msg );
        }
        MsgWaitForMultipleObjects( 0, NULL, FALSE, 10, QS_ALLINPUT );
    }
}

static BOOL wait_completed( int count, DWORD timeout )
{
    DWORD start = GetTickCount();
    while (completed < count && GetTickCount() - start < timeout) pump( 20 );
    return completed >= count;
}

static BOOL wait_for( WCHAR *buf, DWORD timeout )
{
    DWORD start = GetTickCount();
    while (!buf[0] && GetTickCount() - start < timeout) pump( 20 );
    return buf[0] != 0;
}

static void check_eval( struct uwpweb *web, const WCHAR *script, BOOL json, const WCHAR *expect, const char *what )
{
    BSTR result = NULL;
    HRESULT hr = uwpweb_eval( web, script, json, &result );
    check( SUCCEEDED(hr) && result && !wcscmp( result, expect ), what, result );
    SysFreeString( result );
}

static void page_callback( void *context, enum uwpweb_event event, struct uwpweb_event_args *args )
{
    if (event == UWPWEB_SCRIPT_NOTIFY) printf( "notify: %ls\n", args->message );
    else if (event == UWPWEB_WEB_MESSAGE) printf( "message: %ls\n", args->message );
    else if (event == UWPWEB_NAVIGATION_COMPLETED && !args->is_frame)
        printf( "completed: %ls %s %#x\n", args->url ? args->url : L"", args->success ? "ok" : "failed", args->status );
    fflush( stdout );
}

static WCHAR *page_host;

static int run_page( const char *file, int seconds )
{
    WCHAR path[MAX_PATH], url[MAX_PATH + 16];
    struct uwpweb *web;
    RECT rect = { 0, 0, 800, 600 };
    HWND hwnd;

    WCHAR *name;

    MultiByteToWideChar( CP_ACP, 0, file, -1, path, MAX_PATH );
    GetFullPathNameW( path, MAX_PATH, path, NULL );
    /* served from https://uwpweb.test/, as a web site would be */
    if (!(name = wcsrchr( path, '\\' ))) return 1;
    *name++ = 0;
    {
        /* UWPWEB_URL=https://host/path: the page is served as that address (its host mapped to its folder) */
        static char want[1024];
        if (GetEnvironmentVariableA( "UWPWEB_URL", want, sizeof(want) ))
        {
            WCHAR host[256], *h, *e;
            MultiByteToWideChar( CP_UTF8, 0, want, -1, url, MAX_PATH + 16 );
            h = wcsstr( url, L"://" ) + 3;
            e = h + wcscspn( h, L"/" );
            memcpy( host, h, (e - h) * sizeof(WCHAR) );
            host[e - h] = 0;
            page_host = wcsdup( host );
        }
        else swprintf( url, MAX_PATH + 16, L"https://uwpweb.test/%s", name );
    }
    hwnd = CreateWindowExW( 0, L"STATIC", L"uwpweb page", WS_OVERLAPPEDWINDOW | WS_VISIBLE, 0, 0, 820, 640,
                            NULL, NULL, NULL, NULL );
    if (!(web = uwpweb_create( hwnd, page_callback, NULL ))) return 1;
    if (GetEnvironmentVariableA( "UWPWEB_HIDDEN", NULL, 0 ))   /* as an app keeps a web view until it has loaded */
    {
        RECT none = { 0, 0, 0, 0 };
        uwpweb_set_bounds( web, &none, FALSE );
    }
    else uwpweb_set_bounds( web, &rect, TRUE );
    uwpweb_map_host_to_folder( web, page_host ? page_host : L"uwpweb.test", path );
    /* script errors go to window.external.notify */
    uwpweb_add_document_script( web, L"window.onerror=function(m,u,l,c,e){window.external.notify('error: '+m+' at '+u+':'+l+':'+c);};", NULL );
    uwpweb_navigate( web, url, NULL, NULL, NULL, 0 );
    pump( seconds * 500 );
    {
        /* UWPWEB_MESSAGE=file.json: the message to post, as an app would (default {"message":"INIT"}) */
        static WCHAR msg[65536] = L"{\"message\":\"INIT\"}";
        static char file[MAX_PATH], data[65536];
        FILE *f;
        size_t n;
        if (GetEnvironmentVariableA( "UWPWEB_MESSAGE", file, sizeof(file) ) && (f = fopen( file, "rb" )))
        {
            n = fread( data, 1, sizeof(data) - 1, f );
            fclose( f );
            data[n] = 0;
            MultiByteToWideChar( CP_UTF8, 0, data, -1, msg, ARRAYSIZE(msg) );
        }
        uwpweb_post_message( web, msg, FALSE );
        /* UWPWEB_MESSAGE2=file.json: a second message a little later (AD_LOAD after INIT) */
        if (GetEnvironmentVariableA( "UWPWEB_MESSAGE2", file, sizeof(file) ) && (f = fopen( file, "rb" )))
        {
            n = fread( data, 1, sizeof(data) - 1, f );
            fclose( f );
            data[n] = 0;
            MultiByteToWideChar( CP_UTF8, 0, data, -1, msg, ARRAYSIZE(msg) );
            pump( 3000 );
            uwpweb_post_message( web, msg, FALSE );
        }
    }
    pump( seconds * 500 );
    {
        /* UWPWEB_SHOW=WxH: shown at that size at the end (after loading hidden), and captured to C:\\capture.png */
        static char size[64];
        int w, h;
        if (GetEnvironmentVariableA( "UWPWEB_SHOW", size, sizeof(size) ) && sscanf( size, "%dx%d", &w, &h ) == 2)
        {
            RECT shown = { 0, 0, w, h };
            IStream *stream;
            uwpweb_set_bounds( web, &shown, TRUE );
            pump( 3000 );
            if (SUCCEEDED(SHCreateStreamOnFileEx( L"C:\\capture.png", STGM_CREATE | STGM_WRITE, FILE_ATTRIBUTE_NORMAL, TRUE, NULL, &stream )))
            {
                uwpweb_capture( web, stream, FALSE );
                IStream_Release( stream );
            }
        }
    }
    {
        /* UWPWEB_EVAL=expression: its value in the page at the end */
        static char expr[4096];
        static WCHAR wexpr[4096];
        BSTR result = NULL;
        if (GetEnvironmentVariableA( "UWPWEB_EVAL", expr, sizeof(expr) ))
        {
            MultiByteToWideChar( CP_UTF8, 0, expr, -1, wexpr, ARRAYSIZE(wexpr) );
            uwpweb_eval( web, wexpr, FALSE, &result );
            printf( "eval: %ls\n", result ? result : L"(failed)" );
            SysFreeString( result );
        }
    }
    uwpweb_destroy( web );
    DestroyWindow( hwnd );
    return 0;
}

int main( int argc, char **argv )
{
    WCHAR dir[MAX_PATH], path[MAX_PATH], *p;
    BOOL offline = GetEnvironmentVariableA( "UWPWEB_TEST_OFFLINE", NULL, 0 ) > 0;
    struct uwpweb *web;
    BSTR result = NULL;
    IStream *png;
    STATSTG stat;
    HWND hwnd;
    FILE *f;
    RECT rect = { 0, 0, 800, 600 };
    const WCHAR *args[2] = { L"2", L"3" };
    int n;

    CoInitializeEx( NULL, COINIT_APARTMENTTHREADED );
    if (argc > 1)   /* uwpweb.exe page.html [seconds]: the page's notifications and script errors, for a while */
        return run_page( argv[1], argc > 2 ? atoi( argv[2] ) : 10 );
    hwnd = CreateWindowExW( 0, L"STATIC", L"uwpweb test", WS_OVERLAPPEDWINDOW | WS_VISIBLE, 0, 0, 820, 640,
                            NULL, NULL, NULL, NULL );
    web = uwpweb_create( hwnd, callback, NULL );
    check( web != NULL, "created", NULL );
    if (!web) return 1;
    uwpweb_set_bounds( web, &rect, TRUE );

    /* a string, its scripts both ways, IE11 edge mode */
    uwpweb_navigate_to_string( web, L"<html><head><title>String page</title></head><body><h1 id='t'>Hi</h1>"
                               L"<script>window.external.notify('mode:'+document.documentMode);"
                               L"chrome.webview.addEventListener('message',function(e){window.external.notify('got:'+e.data.n);});"
                               L"chrome.webview.postMessage({a:1});"
                               L"function add(a,b){return Number(a)+Number(b);}</script></body></html>" );
    check( wait_completed( 1, 20000 ) && succeeded, "string page loads", NULL );
    check( !wcscmp( started_url, L"about:blank" ), "string page reported as about:blank", started_url );
    check( wait_for( notified, 5000 ) && !wcscmp( notified, L"mode:11" ), "window.external.notify, document mode 11", notified );
    check( wait_for( posted, 5000 ) && !wcscmp( posted, L"{\"a\":1}" ), "chrome.webview.postMessage", posted );
    check_eval( web, L"document.getElementById('t').innerHTML", FALSE, L"Hi", "eval DOM" );
    check_eval( web, L"({x:[1,2],s:'q'})", TRUE, L"{\"x\":[1,2],\"s\":\"q\"}", "eval as JSON" );
    check_eval( web, L"undefined", TRUE, L"null", "undefined as JSON" );
    check_eval( web, L"var g = 5; g * 2", FALSE, L"10", "eval in global scope" );
    check_eval( web, L"typeof g", FALSE, L"number", "eval globals stay" );
    result = NULL;
    check( SUCCEEDED(uwpweb_invoke( web, L"add", 2, args, &result )) && result && !wcscmp( result, L"5" ), "invoke function", result );
    SysFreeString( result );
    result = NULL;
    check( FAILED(uwpweb_invoke( web, L"nosuchfunction", 0, NULL, &result )), "invoke a missing function fails", NULL );
    SysFreeString( result );
    result = NULL;
    uwpweb_eval( web, L"navigator.userAgent", FALSE, &result );
    check( result && wcsstr( result, L"Edge/18" ) != NULL, "navigator.userAgent is WebView's", result );
    SysFreeString( result );
    notified[0] = 0;
    uwpweb_post_message( web, L"{\"n\":7}", FALSE );
    check( wait_for( notified, 5000 ) && !wcscmp( notified, L"got:7" ), "message to the page", notified );
    result = uwpweb_get_title( web );
    check( result && !wcscmp( result, L"String page" ), "title", result );
    SysFreeString( result );

    /* a document script runs in the next page */
    uwpweb_add_document_script( web, L"window.__early = 42;", NULL );
    n = completed;
    uwpweb_navigate_to_string( web, L"<html><body>two</body></html>" );
    check( wait_completed( n + 1, 20000 ) && succeeded, "second string page", NULL );
    check_eval( web, L"window.__early", FALSE, L"42", "document script ran" );

    /* a page written for current browsers: made into ES5 as it loads, with polyfills */
    notified[0] = 0;
    n = completed;
    uwpweb_navigate_to_string( web, L"<html><body><script>"
        L"class A { constructor(x) { this.x = x; } get twice() { return this.x * 2; } static make(v) { return new A(v); } }"
        L"class B extends A { constructor(x) { super(x + 1); } };"
        L"const o = { a: { b: 5 }, f(y = 2, ...rest) { return y + rest.length; } };"
        L"const { a: { b }, f } = o; const [p, ...q] = [1, 2, 3];"
        L"let sum = 0; for (const v of [1, 2, 3]) sum += v;"
        L"const parts = [`b=${b}`, `twice=${new B(1).twice}`, `opt=${o.missing?.x ?? 'none'}`, `f=${o.f(undefined, 1, 2)}`,"
        L"  `spread=${Math.max(...[4, 9, 2])}`, `rest=${q.length}`, `sum=${sum}`, `entries=${Object.entries({x:1}).length}`,"
        L"  `includes=${[1,2].includes(2)}`, `sym=${Symbol.iterator !== undefined}`];"
        L"(async () => { const v = await new Promise(r => setTimeout(() => r(7), 10));"
        L"  window.external.notify(parts.join(',') + ',await=' + v); })();"
        L"</script></body></html>" );
    check( wait_completed( n + 1, 30000 ) && succeeded, "modern page loads", NULL );
    check( wait_for( notified, 15000 ) && !wcscmp( notified, L"b=5,twice=4,opt=none,f=4,spread=9,rest=2,sum=6,entries=1,includes=true,sym=true,await=7" ),
           "modern JavaScript runs (classes, templates, ?., ??, spread, destructuring, for-of, async)", notified );

    /* a file next to the program as ms-appx-web: (not a package: the program's folder), and a virtual host */
    GetModuleFileNameW( NULL, dir, MAX_PATH );
    if ((p = wcsrchr( dir, '\\' ))) *p = 0;
    swprintf( path, MAX_PATH, L"%s\\page.html", dir );
    if ((f = _wfopen( path, L"wb" )))
    {
        fputs( "<html><head><title>App page</title><link rel='stylesheet' href='style.css'><script src='modern.js'></script></head><body>app</body></html>", f );
        fclose( f );
    }
    swprintf( path, MAX_PATH, L"%s\\modern.js", dir );
    if ((f = _wfopen( path, L"wb" ))) { fputs( "class M { static of(a) { return a.map(x => x * 2).join(); } }\nwindow.__modern = M.of([1, 2]) + `:${window.__missing?.x ?? 'none'}`;", f ); fclose( f ); }
    swprintf( path, MAX_PATH, L"%s\\style.css", dir );
    if ((f = _wfopen( path, L"wb" ))) { fputs( "body{color:rgb(1,2,3)}", f ); fclose( f ); }
    n = completed;
    uwpweb_navigate( web, L"ms-appx-web:///page.html", NULL, NULL, NULL, 0 );
    check( wait_completed( n + 1, 20000 ) && succeeded, "ms-appx-web page loads", NULL );
    result = uwpweb_get_title( web );
    check( result && !wcscmp( result, L"App page" ), "ms-appx-web title", result );
    SysFreeString( result );
    pump( 500 );
    check_eval( web, L"document.body.currentStyle ? document.body.currentStyle.color : getComputedStyle(document.body).color",
                FALSE, L"rgb(1, 2, 3)", "relative stylesheet from ms-appx-web" );
    check_eval( web, L"window.__modern", FALSE, L"2,4:none", "modern script file from ms-appx-web" );

    uwpweb_map_host_to_folder( web, L"appassets.test", dir );
    n = completed;
    uwpweb_navigate( web, L"https://appassets.test/page.html", NULL, NULL, NULL, 0 );
    check( wait_completed( n + 1, 20000 ) && succeeded, "virtual host page loads", NULL );
    result = uwpweb_get_title( web );
    check( result && !wcscmp( result, L"App page" ), "virtual host title", result );
    SysFreeString( result );

    check( uwpweb_is_blocked( L"https://vortex.data.microsoft.com/collect/v1" ), "telemetry address refused", NULL );
    check( uwpweb_is_blocked( L"https://region1.google-analytics.com/g/collect" ), "analytics address refused", NULL );
    check( !uwpweb_is_blocked( L"https://googleads.g.doubleclick.net/pagead/ads" ), "ad address allowed", NULL );
    check( !uwpweb_is_blocked( L"https://example.com/" ), "web address allowed", NULL );

    if (!offline)
    {
        n = completed;
        uwpweb_navigate( web, L"https://example.com/", NULL, NULL, NULL, 0 );
        check( wait_completed( n + 1, 30000 ) && succeeded, "live page loads", NULL );
        result = uwpweb_get_title( web );
        check( result && wcsstr( result, L"Example Domain" ) != NULL, "live page title", result );
        SysFreeString( result );
        check_eval( web, L"1+1", FALSE, L"2", "live page runs scripts" );
        check_eval( web, L"document.title", FALSE, L"Example Domain", "live page document" );
        check_eval( web, L"document.getElementsByTagName('p').length > 0", FALSE, L"true", "live page DOM" );

        n = completed;
        uwpweb_navigate( web, L"https://www.google-analytics.com/analytics.js", NULL, NULL, NULL, 0 );
        check( wait_completed( n + 1, 30000 ) && !succeeded, "telemetry page refused", NULL );
    }

    if ((png = SHCreateMemStream( NULL, 0 )))
    {
        check( SUCCEEDED(uwpweb_capture( web, png, FALSE )) && SUCCEEDED(IStream_Stat( png, &stat, STATFLAG_NONAME )) &&
               stat.cbSize.QuadPart > 100, "capture as PNG", NULL );
        IStream_Release( png );
    }

    uwpweb_destroy( web );
    DestroyWindow( hwnd );
    printf( "%d failure(s)\n", failures );
    return failures;
}
