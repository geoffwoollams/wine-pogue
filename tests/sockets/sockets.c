/* Windows.Networking.Sockets over loopback: a StreamSocketListener and a StreamSocket talk to each other, and two
 * DatagramSockets exchange a datagram. Built with build.sh, run with run.sh. */
#define COBJMACROS
#include <stdio.h>
#include <windows.h>
#include <initguid.h>
#include <winstring.h>
#include <roapi.h>
#include <activation.h>
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_Networking
#define WIDL_using_Windows_Networking_Sockets
#define WIDL_using_Windows_Storage_Streams
#include <windows.networking.sockets.h>
#include <robuffer.h>

static int failures;
#define CHECK( cond ) do { if (!(cond)) { printf( "FAIL line %d: %s\n", __LINE__, #cond ); failures++; } } while (0)

static HSTRING hs( const WCHAR *s ) { HSTRING h; WindowsCreateString( s, wcslen( s ), &h ); return h; }

static IInspectable *activate( const WCHAR *name )
{
    IInspectable *obj = NULL;
    HSTRING h = hs( name );
    HRESULT hr = RoActivateInstance( h, &obj );
    if (FAILED(hr)) printf( "activate %ls: %#lx\n", name, hr );
    WindowsDeleteString( h );
    return obj;
}

/* wait for any async object (all have IAsyncInfo) */
static HRESULT wait_async( IUnknown *op )
{
    IAsyncInfo *info = NULL;
    AsyncStatus status = Started;
    HRESULT hr = IUnknown_QueryInterface( op, &IID_IAsyncInfo, (void **)&info ), error = S_OK;
    int i;
    if (FAILED(hr)) return hr;
    for (i = 0; i < 500 && status == Started; i++) { Sleep( 10 ); IAsyncInfo_get_Status( info, &status ); }
    IAsyncInfo_get_ErrorCode( info, &error );
    IAsyncInfo_Release( info );
    return status == Completed ? S_OK : (FAILED(error) ? error : E_FAIL);
}

static IBuffer *make_buffer( const char *text, UINT32 capacity )
{
    IBufferFactory *factory = NULL;
    IBuffer *buffer = NULL;
    IBufferByteAccess *access = NULL;
    HSTRING h = hs( L"Windows.Storage.Streams.Buffer" );
    BYTE *bytes;
    RoGetActivationFactory( h, &IID_IBufferFactory, (void **)&factory );
    WindowsDeleteString( h );
    IBufferFactory_Create( factory, capacity, &buffer );
    IBufferFactory_Release( factory );
    if (text)
    {
        IBuffer_QueryInterface( buffer, &IID_IBufferByteAccess, (void **)&access );
        IBufferByteAccess_Buffer( access, &bytes );
        memcpy( bytes, text, strlen( text ) );
        IBufferByteAccess_Release( access );
        IBuffer_put_Length( buffer, strlen( text ) );
    }
    return buffer;
}

static const char *buffer_text( IBuffer *buffer, UINT32 *len )
{
    IBufferByteAccess *access = NULL;
    BYTE *bytes;
    IBuffer_get_Length( buffer, len );
    IBuffer_QueryInterface( buffer, &IID_IBufferByteAccess, (void **)&access );
    IBufferByteAccess_Buffer( access, &bytes );
    IBufferByteAccess_Release( access );
    return (const char *)bytes;
}

/* a handler: Invoke( sender, args ) is slot 3, whatever the delegate */
struct handler { const void *const *vtbl; LONG ref; void (*fn)( IInspectable *sender, IInspectable *args ); };
static HRESULT WINAPI h_qi( struct handler *h, REFIID iid, void **out ) { *out = h; InterlockedIncrement( &h->ref ); return S_OK; }
static ULONG WINAPI h_addref( struct handler *h ) { return InterlockedIncrement( &h->ref ); }
static ULONG WINAPI h_release( struct handler *h ) { return InterlockedDecrement( &h->ref ); }
static HRESULT WINAPI h_invoke( struct handler *h, IInspectable *sender, IInspectable *args ) { h->fn( sender, args ); return S_OK; }
static const void *const h_vtbl[] = { h_qi, h_addref, h_release, h_invoke };

static IStreamSocket *accepted;
static volatile LONG got_datagram;
static char datagram[64];

static void on_connection( IInspectable *sender, IInspectable *args )
{
    IStreamSocketListenerConnectionReceivedEventArgs *a = NULL;
    IStreamSocket *socket = NULL;
    IInspectable_QueryInterface( args, &IID_IStreamSocketListenerConnectionReceivedEventArgs, (void **)&a );
    IStreamSocketListenerConnectionReceivedEventArgs_get_Socket( a, &socket );
    accepted = socket;
    IStreamSocketListenerConnectionReceivedEventArgs_Release( a );
}

static void on_message( IInspectable *sender, IInspectable *args )
{
    IDatagramSocketMessageReceivedEventArgs *a = NULL;
    IDataReader *reader = NULL;
    UINT32 len = 0;
    IInspectable_QueryInterface( args, &IID_IDatagramSocketMessageReceivedEventArgs, (void **)&a );
    if (SUCCEEDED(IDatagramSocketMessageReceivedEventArgs_GetDataReader( a, &reader )))
    {
        IDataReader_get_UnconsumedBufferLength( reader, &len );
        if (len < sizeof(datagram))
        {
            IDataReader_ReadBytes( reader, len, (BYTE *)datagram );
            datagram[len] = 0;
        }
        IDataReader_Release( reader );
    }
    IDatagramSocketMessageReceivedEventArgs_Release( a );
    InterlockedExchange( &got_datagram, 1 );
}

int main(void)
{
    HRESULT hr = RoInitialize( RO_INIT_MULTITHREADED );
    IStreamSocketListener *listener;
    IStreamSocket *client;
    IHostName *host = NULL;
    IHostNameFactory *hostfactory = NULL;
    IAsyncAction *action = NULL;
    IOutputStream *out = NULL;
    IInputStream *in = NULL;
    IAsyncOperationWithProgress_UINT32_UINT32 *write = NULL;
    IAsyncOperationWithProgress_IBuffer_UINT32 *read = NULL;
    EventRegistrationToken token;
    struct handler on_conn = { h_vtbl, 1, on_connection }, on_msg = { h_vtbl, 1, on_message };
    HSTRING h, svc;
    IBuffer *buffer, *result = NULL;
    const char *text;
    UINT32 len, n;
    int i;

    printf( "RoInitialize %#lx\n", hr );

    h = hs( L"Windows.Networking.HostName" );
    hr = RoGetActivationFactory( h, &IID_IHostNameFactory, (void **)&hostfactory );
    WindowsDeleteString( h );
    CHECK( hr == S_OK );
    h = hs( L"127.0.0.1" );
    IHostNameFactory_CreateHostName( hostfactory, h, &host );
    WindowsDeleteString( h );

    /* TCP */
    listener = (IStreamSocketListener *)activate( L"Windows.Networking.Sockets.StreamSocketListener" );
    CHECK( listener != NULL );
    IStreamSocketListener_add_ConnectionReceived( listener, (IStreamSocketListenerConnectionReceivedHandler *)&on_conn, &token );
    svc = hs( L"40123" );
    hr = IStreamSocketListener_BindServiceNameAsync( listener, svc, &action );
    CHECK( hr == S_OK );
    CHECK( wait_async( (IUnknown *)action ) == S_OK );
    IAsyncAction_Release( action );

    client = (IStreamSocket *)activate( L"Windows.Networking.Sockets.StreamSocket" );
    hr = IStreamSocket_ConnectAsync( client, host, svc, &action );
    CHECK( hr == S_OK );
    CHECK( wait_async( (IUnknown *)action ) == S_OK );
    IAsyncAction_Release( action );
    for (i = 0; i < 100 && !accepted; i++) Sleep( 10 );
    CHECK( accepted != NULL );

    IStreamSocket_get_OutputStream( client, &out );
    buffer = make_buffer( "ping", 16 );
    hr = IOutputStream_WriteAsync( out, buffer, &write );
    CHECK( hr == S_OK && wait_async( (IUnknown *)write ) == S_OK );
    IAsyncOperationWithProgress_UINT32_UINT32_GetResults( write, &n );
    CHECK( n == 4 );
    IBuffer_Release( buffer );

    IStreamSocket_get_InputStream( accepted, &in );
    buffer = make_buffer( NULL, 16 );
    hr = IInputStream_ReadAsync( in, buffer, 16, InputStreamOptions_Partial, &read );
    CHECK( hr == S_OK && wait_async( (IUnknown *)read ) == S_OK );
    IAsyncOperationWithProgress_IBuffer_UINT32_GetResults( read, &result );
    text = buffer_text( result, &len );
    CHECK( len == 4 && !memcmp( text, "ping", 4 ) );
    printf( "server read %u bytes: %.*s\n", len, (int)len, text );
    IBuffer_Release( result );
    IBuffer_Release( buffer );

    /* UDP */
    {
        IDatagramSocket *receiver = (IDatagramSocket *)activate( L"Windows.Networking.Sockets.DatagramSocket" );
        IDatagramSocket *sender = (IDatagramSocket *)activate( L"Windows.Networking.Sockets.DatagramSocket" );
        IAsyncOperation_IOutputStream *op = NULL;
        IOutputStream *dout = NULL;
        HSTRING udp = hs( L"40124" );

        CHECK( receiver && sender );
        IDatagramSocket_add_MessageReceived( receiver, (ITypedEventHandler_DatagramSocket_DatagramSocketMessageReceivedEventArgs *)&on_msg, &token );
        hr = IDatagramSocket_BindServiceNameAsync( receiver, udp, &action );
        CHECK( hr == S_OK && wait_async( (IUnknown *)action ) == S_OK );
        IAsyncAction_Release( action );
        hr = IDatagramSocket_GetOutputStreamAsync( sender, host, udp, &op );
        CHECK( hr == S_OK && wait_async( (IUnknown *)op ) == S_OK );
        IAsyncOperation_IOutputStream_GetResults( op, &dout );
        CHECK( dout != NULL );
        buffer = make_buffer( "dgram", 16 );
        write = NULL;
        hr = IOutputStream_WriteAsync( dout, buffer, &write );
        CHECK( hr == S_OK && wait_async( (IUnknown *)write ) == S_OK );
        for (i = 0; i < 200 && !got_datagram; i++) Sleep( 10 );
        CHECK( got_datagram );
        CHECK( !strcmp( datagram, "dgram" ) );
        printf( "datagram: %s\n", datagram );
    }

    /* a connection to nowhere fails, rather than hanging */
    {
        IStreamSocket *s2 = (IStreamSocket *)activate( L"Windows.Networking.Sockets.StreamSocket" );
        HSTRING closed = hs( L"40199" );
        hr = IStreamSocket_ConnectAsync( s2, host, closed, &action );
        CHECK( hr == S_OK );
        hr = wait_async( (IUnknown *)action );
        printf( "connect to a closed port: %#lx\n", hr );
        CHECK( FAILED(hr) );
    }

    printf( failures ? "%d failures\n" : "all passed\n", failures );
    return failures != 0;
}
