/* Compares WinRT classes between Windows' DLLs and wine-uwp's: reads a plan (scripts/winrt-difftest.py writes it)
 * and, for one class, prints what its factory and a default-constructed instance answer: which interfaces
 * QueryInterface finds and what every property getter returns. Run once with the Windows DLL and once with ours; the
 * script compares the two outputs.
 *
 * Usage: difftest.exe PLAN CLASS [WINDOWS_DLL]   (no WINDOWS_DLL: the class as Wine's RoGetActivationFactory finds it)
 *
 * Plan lines (UTF-8): "C name activatable", "I kind iid name" (kind s: on the factory, i: on the instance),
 * "G slot type name" (a getter of the interface before it; type: b i1 u1 i2 u2 w i4 u4 i8 u8 f4 f8 e s o g vN). */

#define COBJMACROS
#include <windows.h>
#include <stdio.h>
#include <roapi.h>
#include <winstring.h>
#include <activation.h>

static const GUID iid_activation_factory = {0x00000035, 0x0000, 0x0000, {0xc0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};

typedef HRESULT (WINAPI *get_factory_fn)( HSTRING, IActivationFactory ** );
typedef HRESULT (WINAPI *getter_fn)( void *iface, void *out );

static LONG WINAPI crashed( EXCEPTION_POINTERS *e )
{
    printf( "CRASH %#lx\n", e->ExceptionRecord->ExceptionCode );
    fflush( stdout );
    ExitProcess( 3 );
}

static void print_value( const char *type, const BYTE *buf )
{
    if (!strcmp( type, "b" ) || !strcmp( type, "u1" )) printf( "%u", buf[0] );
    else if (!strcmp( type, "i1" )) printf( "%d", (signed char)buf[0] );
    else if (!strcmp( type, "i2" )) printf( "%d", *(short *)buf );
    else if (!strcmp( type, "u2" ) || !strcmp( type, "w" )) printf( "%u", *(USHORT *)buf );
    else if (!strcmp( type, "i4" ) || !strcmp( type, "e" )) printf( "%d", *(int *)buf );
    else if (!strcmp( type, "u4" )) printf( "%u", *(UINT *)buf );
    else if (!strcmp( type, "i8" )) printf( "%lld", (long long)*(INT64 *)buf );
    else if (!strcmp( type, "u8" )) printf( "%llu", (unsigned long long)*(UINT64 *)buf );
    else if (!strcmp( type, "f4" )) printf( "%g", *(float *)buf );
    else if (!strcmp( type, "f8" )) printf( "%g", *(double *)buf );
    else if (!strcmp( type, "s" ))
    {
        HSTRING s = *(HSTRING *)buf;
        printf( "\"%ls\"", WindowsGetStringRawBuffer( s, NULL ) );
        WindowsDeleteString( s );
    }
    else if (!strcmp( type, "o" ))
    {
        IInspectable *obj = *(IInspectable **)buf;
        HSTRING name = NULL;
        if (!obj) { printf( "null" ); return; }
        if (SUCCEEDED(IInspectable_GetRuntimeClassName( obj, &name )) && name)
            printf( "object %ls", WindowsGetStringRawBuffer( name, NULL ) );
        else printf( "object" );
        WindowsDeleteString( name );
        IInspectable_Release( obj );
    }
    else if (!strcmp( type, "g" ))
    {
        GUID *g = (GUID *)buf;
        printf( "{%08lx-%04x-%04x-%02x%02x-%02x%02x%02x%02x%02x%02x}", g->Data1, g->Data2, g->Data3, g->Data4[0],
                g->Data4[1], g->Data4[2], g->Data4[3], g->Data4[4], g->Data4[5], g->Data4[6], g->Data4[7] );
    }
    else if (type[0] == 'v')
    {
        int i, n = atoi( type + 1 );
        for (i = 0; i < n && i < 64; i++) printf( "%02x", buf[i] );
    }
}

static BOOL parse_guid( const char *s, GUID *g )
{
    unsigned int d[11];
    int i;
    if (sscanf( s, "%8x-%4x-%4x-%2x%2x-%2x%2x%2x%2x%2x%2x", &d[0], &d[1], &d[2], &d[3], &d[4], &d[5], &d[6], &d[7],
                &d[8], &d[9], &d[10] ) != 11) return FALSE;
    g->Data1 = d[0]; g->Data2 = d[1]; g->Data3 = d[2];
    for (i = 0; i < 8; i++) g->Data4[i] = d[3 + i];
    return TRUE;
}

int main( int argc, char **argv )
{
    char line[1024], cls_name[512] = "", kind = 0, iface_name[512] = "";
    WCHAR wname[512];
    IActivationFactory *factory = NULL;
    IInspectable *instance = NULL, *iface = NULL;
    BOOL in_class = FALSE;
    HSTRING name;
    HRESULT hr;
    FILE *plan;

    if (argc < 3 || !(plan = fopen( argv[1], "r" ))) return 2;
    SetUnhandledExceptionFilter( crashed );
    setvbuf( stdout, NULL, _IONBF, 0 );
    RoInitialize( RO_INIT_MULTITHREADED );
    MultiByteToWideChar( CP_UTF8, 0, argv[2], -1, wname, ARRAYSIZE(wname) );
    WindowsCreateString( wname, wcslen( wname ), &name );
    if (argc > 3)
    {
        WCHAR path[MAX_PATH];
        HMODULE dll;
        get_factory_fn get;
        MultiByteToWideChar( CP_UTF8, 0, argv[3], -1, path, ARRAYSIZE(path) );
        if (!(dll = LoadLibraryW( path ))) { printf( "LOADFAIL %lu\n", GetLastError() ); return 1; }
        if (!(get = (get_factory_fn)GetProcAddress( dll, "DllGetActivationFactory" ))) { printf( "NOEXPORT\n" ); return 1; }
        hr = get( name, &factory );
    }
    else hr = RoGetActivationFactory( name, &iid_activation_factory, (void **)&factory );
    printf( "factory %#lx\n", hr );
    if (FAILED(hr)) return 0;

    while (fgets( line, sizeof(line), plan ))
    {
        char a[512], b[512], c[512];
        line[strcspn( line, "\r\n" )] = 0;
        if (line[0] == 'C' && sscanf( line, "C %511s %511s", a, b ) == 2)
        {
            if (in_class) break;
            if (strcmp( a, argv[2] )) continue;
            in_class = TRUE;
            strcpy( cls_name, a );
            if (atoi( b ))
            {
                hr = IActivationFactory_ActivateInstance( factory, &instance );
                printf( "activate %#lx\n", hr );
                if (FAILED(hr)) instance = NULL;
            }
            continue;
        }
        if (!in_class) continue;
        if (line[0] == 'I' && sscanf( line, "I %c %511s %511s", &kind, a, iface_name ) == 3)
        {
            GUID iid;
            IInspectable *base = kind == 's' ? (IInspectable *)factory : instance;
            if (iface) IInspectable_Release( iface );
            iface = NULL;
            if (!base || !parse_guid( a, &iid )) continue;
            hr = IInspectable_QueryInterface( base, &iid, (void **)&iface );
            printf( "%c %s: %s\n", kind, iface_name, SUCCEEDED(hr) ? "yes" : "no" );
            if (FAILED(hr)) iface = NULL;
            continue;
        }
        if (line[0] == 'G' && iface && sscanf( line, "G %511s %511s %511s", a, b, c ) == 3)
        {
            BYTE buf[256];
            void **vtbl = *(void ***)iface;
            getter_fn fn = (getter_fn)vtbl[atoi( a )];
            memset( buf, 0, sizeof(buf) );
            printf( "  %s.%s = ", iface_name, c );
            hr = fn( iface, buf );
            if (FAILED(hr)) printf( "hr %#lx\n", hr );
            else { print_value( b, buf ); printf( "\n" ); }
        }
    }
    if (iface) IInspectable_Release( iface );
    return 0;
}
