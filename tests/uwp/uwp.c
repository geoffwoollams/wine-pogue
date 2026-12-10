/* The file pickers, access lists, known folders, MessageWebSocket (against server.py), filtered WIC scaling, an
 * AES-GCM size query, MediaPlayer playing an Ogg Vorbis file and a WebM video (frame server mode into a Direct3D 11
 * texture, XAML's MediaPlayerElement and MediaElement, and through Windows.UI.Composition: MediaPlayer.GetSurface drawn
 * by a SpriteVisual). Built with build.sh, run with run.sh. */
#define COBJMACROS
#define WIDL_using_Windows_UI_Notifications
#define WIDL_using_Windows_Data_Xml_Dom
#define WIDL_using_Windows_Globalization_Collation
#define WIDL_using_Windows_Globalization
#define WIDL_using_Windows_Globalization_NumberFormatting
#define WIDL_using_Windows_UI_ViewManagement
#include <stdio.h>
#include <math.h>
#include <windows.h>
#include <initguid.h>
#include <winstring.h>
#include <roapi.h>
#include <activation.h>
#include <wincodec.h>
#include <bcrypt.h>
#include <winhttp.h>
#include <appmodel.h>
#include <shlobj.h>
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_Foundation_Collections
#define WIDL_using_Windows_Networking_Sockets
#define WIDL_using_Windows_Storage
#define WIDL_using_Windows_Storage_AccessCache
#define WIDL_using_Windows_Storage_Pickers
#define WIDL_using_Windows_Storage_Streams
#define WIDL_using_Windows_Networking
#define WIDL_using_Windows_Networking_Connectivity
#define WIDL_using_Windows_ApplicationModel_Background
#define WIDL_using_Windows_ApplicationModel_DataTransfer
#define WIDL_using_Windows_System_Power
#define WIDL_using_Windows_Media_Core
#define WIDL_using_Windows_Media_Playback
#define WIDL_using_Windows_Graphics_DirectX_Direct3D11
#define WIDL_using_Windows_Foundation_Numerics
#define WIDL_using_Windows_UI
#define WIDL_using_Windows_UI_Composition
#define WIDL_using_Windows_UI_Composition_Desktop
#define WIDL_using_Windows_Graphics_Imaging
#include <windows.storage.h>
#include <windows.networking.connectivity.h>
#include <windows.applicationmodel.background.h>
#include <windows.applicationmodel.datatransfer.h>
#include <windows.system.power.h>
#include <windows.networking.sockets.h>
#include <windows.media.playback.h>
#include <d3d11.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <wine/mediaplayer.h>
#include <windows.ui.composition.interop.h>
#include <windows.graphics.imaging.h>
/* Windows.UI.Xaml.Media has an ICompositionTarget too: Composition's is used by its full name */
typedef __x_ABI_CWindows_CUI_CComposition_CICompositionTarget IVisualTarget;
#define IID_IVisualTarget IID___x_ABI_CWindows_CUI_CComposition_CICompositionTarget
#undef ICompositionTarget
#undef ICompositionTargetVtbl
#undef IID_ICompositionTarget
#undef ICompositionTarget_QueryInterface
#undef ICompositionTarget_AddRef
#undef ICompositionTarget_Release
#undef ICompositionTarget_GetIids
#undef ICompositionTarget_GetRuntimeClassName
#undef ICompositionTarget_GetTrustLevel
#undef Duration
#define WIDL_using_Windows_UI_Xaml
#define WIDL_using_Windows_UI_Xaml_Controls
#define WIDL_using_Windows_UI_Xaml_Media
#define WIDL_using_Windows_UI_Xaml_Media_Animation
#define WIDL_using_Windows_UI_Xaml_Media_Imaging
#define WIDL_using_Windows_UI_Xaml_Controls_Primitives
#define WIDL_using_Windows_UI_Xaml_Data
#define WIDL_using_Windows_UI_Xaml_Markup
#include <windows.ui.xaml.h>
#define WIDL_using_Windows_Data_Xml_Dom
#define WIDL_using_Windows_UI_Notifications
#include <windows.ui.notifications.h>
#include <windows.globalization.collation.h>
#include <windows.globalization.h>
#include <windows.globalization.numberformatting.h>
#include <windows.ui.viewmanagement.h>
#undef Duration
#include <robuffer.h>

static int failures, checks;
#define CHECK( cond ) do { checks++; if (!(cond)) { printf( "FAIL line %d: %s\n", __LINE__, #cond ); failures++; } } while (0)
#define OK( expr ) do { HRESULT hr_ = (expr); checks++; if (FAILED(hr_)) { printf( "FAIL line %d: %s gave %#lx\n", __LINE__, #expr, hr_ ); failures++; } } while (0)

static HSTRING hs( const WCHAR *s ) { HSTRING h; WindowsCreateString( s, wcslen( s ), &h ); return h; }
static const WCHAR *raw( HSTRING s ) { return WindowsGetStringRawBuffer( s, NULL ); }

static void *activate( const WCHAR *name, const GUID *iid )
{
    IInspectable *obj = NULL;
    void *ret = NULL;
    HRESULT hr = RoActivateInstance( hs( name ), &obj );
    if (SUCCEEDED(hr)) { hr = IInspectable_QueryInterface( obj, iid, &ret ); IInspectable_Release( obj ); }
    if (FAILED(hr)) { printf( "FAIL activate %ls: %#lx\n", name, hr ); failures++; ExitProcess( 1 ); }
    return ret;
}

static void *factory( const WCHAR *name, const GUID *iid )
{
    void *ret = NULL;
    HRESULT hr = RoGetActivationFactory( hs( name ), iid, &ret );
    if (FAILED(hr)) { printf( "FAIL factory %ls: %#lx\n", name, hr ); failures++; ExitProcess( 1 ); }
    return ret;
}

static AsyncStatus wait_status( void *op, HRESULT *error )
{
    IAsyncInfo *info = NULL;
    AsyncStatus status = Started;
    int i;
    *error = E_FAIL;
    if (FAILED(IUnknown_QueryInterface( (IUnknown *)op, &IID_IAsyncInfo, (void **)&info ))) return Error;
    for (i = 0; i < 1000 && status == Started; i++) { Sleep( 10 ); IAsyncInfo_get_Status( info, &status ); }
    IAsyncInfo_get_ErrorCode( info, error );
    IAsyncInfo_Release( info );
    return status;
}

static HRESULT wait_async( void *op )
{
    HRESULT error;
    AsyncStatus status = wait_status( op, &error );
    return status == Completed ? S_OK : (FAILED(error) ? error : E_FAIL);
}

static const WCHAR *item_path( void *object )
{
    static WCHAR path[MAX_PATH];
    IStorageItem *item = NULL;
    HSTRING s = NULL;
    path[0] = 0;
    if (!object || FAILED(IUnknown_QueryInterface( (IUnknown *)object, &IID_IStorageItem, (void **)&item ))) return path;
    IStorageItem_get_Path( item, &s );
    lstrcpynW( path, raw( s ), MAX_PATH );
    IStorageItem_Release( item );
    return path;
}

static void test_pickers( const WCHAR *dir )
{
    IFileOpenPicker *open = activate( L"Windows.Storage.Pickers.FileOpenPicker", &IID_IFileOpenPicker );
    IFileSavePicker *save = activate( L"Windows.Storage.Pickers.FileSavePicker", &IID_IFileSavePicker );
    IFolderPicker *folder_picker = activate( L"Windows.Storage.Pickers.FolderPicker", &IID_IFolderPicker );
    IVector_HSTRING *types = NULL;
    IIterable_HSTRING *iterable = NULL;
    IIterator_HSTRING *iterator = NULL;
    IMap_HSTRING_IVector_HSTRING *choices = NULL;
    IAsyncOperation_StorageFile *file_op = NULL;
    IAsyncOperation_StorageFolder *folder_op = NULL;
    IAsyncOperation_IVectorView_StorageFile *files_op = NULL;
    IVectorView_StorageFile *files = NULL;
    IStorageFile *file = NULL;
    IStorageFolder *folder = NULL;
    WCHAR path[MAX_PATH], saved[MAX_PATH];
    HSTRING s = NULL;
    boolean flag;
    UINT32 size = 0;

    OK( IFileOpenPicker_get_FileTypeFilter( open, &types ) );
    OK( IVector_HSTRING_Append( types, hs( L".png" ) ) );
    OK( IVector_HSTRING_Append( types, hs( L".txt" ) ) );
    OK( IVector_HSTRING_get_Size( types, &size ) );
    CHECK( size == 2 );
    OK( IVector_HSTRING_QueryInterface( types, &IID_IIterable_HSTRING, (void **)&iterable ) );
    OK( IIterable_HSTRING_First( iterable, &iterator ) );
    OK( IIterator_HSTRING_get_Current( iterator, &s ) );
    CHECK( !wcscmp( raw( s ), L".png" ) );
    OK( IIterator_HSTRING_MoveNext( iterator, &flag ) );
    CHECK( flag );
    OK( IIterator_HSTRING_MoveNext( iterator, &flag ) );
    CHECK( !flag );
    CHECK( IVector_HSTRING_GetAt( types, 2, &s ) == E_BOUNDS );

    swprintf( path, MAX_PATH, L"%s\\picked.txt", dir );
    CloseHandle( CreateFileW( path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL ) );

    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", path );
    OK( IFileOpenPicker_PickSingleFileAsync( open, &file_op ) );
    OK( wait_async( file_op ) );
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    CHECK( !wcsicmp( item_path( file ), path ) );
    OK( IFileOpenPicker_PickMultipleFilesAsync( open, &files_op ) );
    OK( wait_async( files_op ) );
    OK( IAsyncOperation_IVectorView_StorageFile_GetResults( files_op, &files ) );
    OK( IVectorView_StorageFile_get_Size( files, &size ) );
    CHECK( size == 1 );

    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", L"cancel" );
    file = (void *)1;
    OK( IFileOpenPicker_PickSingleFileAsync( open, &file_op ) );
    OK( wait_async( file_op ) );
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    CHECK( !file );
    OK( IFileOpenPicker_PickMultipleFilesAsync( open, &files_op ) );
    OK( wait_async( files_op ) );
    OK( IAsyncOperation_IVectorView_StorageFile_GetResults( files_op, &files ) );
    OK( IVectorView_StorageFile_get_Size( files, &size ) );
    CHECK( size == 0 );

    OK( IFileSavePicker_get_FileTypeChoices( save, &choices ) );
    OK( IMap_HSTRING_IVector_HSTRING_Insert( choices, hs( L"Text" ), types, &flag ) );
    CHECK( !flag );
    OK( IMap_HSTRING_IVector_HSTRING_get_Size( choices, &size ) );
    CHECK( size == 1 );
    OK( IFileSavePicker_put_SuggestedFileName( save, hs( L"world" ) ) );
    swprintf( saved, MAX_PATH, L"%s\\saved.txt", dir );
    DeleteFileW( saved );
    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", saved );
    OK( IFileSavePicker_PickSaveFileAsync( save, &file_op ) );
    OK( wait_async( file_op ) );
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    CHECK( GetFileAttributesW( saved ) != INVALID_FILE_ATTRIBUTES );
    CHECK( !wcsicmp( item_path( file ), saved ) );

    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", dir );
    OK( IFolderPicker_PickSingleFolderAsync( folder_picker, &folder_op ) );
    OK( wait_async( folder_op ) );
    OK( IAsyncOperation_StorageFolder_GetResults( folder_op, &folder ) );
    CHECK( !wcsicmp( item_path( folder ), dir ) );
    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", NULL );
}

/* each dialog is opened for a moment and cancelled through IAsyncInfo */
static void test_dialogs(void)
{
    IFileOpenPicker *open = activate( L"Windows.Storage.Pickers.FileOpenPicker", &IID_IFileOpenPicker );
    IFileSavePicker *save = activate( L"Windows.Storage.Pickers.FileSavePicker", &IID_IFileSavePicker );
    IFolderPicker *folder = activate( L"Windows.Storage.Pickers.FolderPicker", &IID_IFolderPicker );
    IVector_HSTRING *types = NULL;
    IMap_HSTRING_IVector_HSTRING *choices = NULL;
    void *ops[4] = {0};
    boolean flag;
    HRESULT error;
    int i;

    IFileOpenPicker_get_FileTypeFilter( open, &types );
    IVector_HSTRING_Append( types, hs( L".png" ) );
    IFileOpenPicker_put_SuggestedStartLocation( open, PickerLocationId_PicturesLibrary );
    IFileOpenPicker_put_CommitButtonText( open, hs( L"Import" ) );
    IFileSavePicker_get_FileTypeChoices( save, &choices );
    IMap_HSTRING_IVector_HSTRING_Insert( choices, hs( L"Image" ), types, &flag );
    IFileSavePicker_put_DefaultFileExtension( save, hs( L".png" ) );

    for (i = 0; i < 4; i++)
    {
        IAsyncInfo *info = NULL;
        AsyncStatus status;

        if (i == 0) OK( IFileOpenPicker_PickSingleFileAsync( open, (void *)&ops[i] ) );
        if (i == 1) OK( IFileOpenPicker_PickMultipleFilesAsync( open, (void *)&ops[i] ) );
        if (i == 2) OK( IFileSavePicker_PickSaveFileAsync( save, (void *)&ops[i] ) );
        if (i == 3) OK( IFolderPicker_PickSingleFolderAsync( folder, (void *)&ops[i] ) );
        Sleep( 1500 );
        IUnknown_QueryInterface( (IUnknown *)ops[i], &IID_IAsyncInfo, (void **)&info );
        IAsyncInfo_get_Status( info, &status );
        CHECK( status == Started );   /* the dialog is up */
        IAsyncInfo_Cancel( info );
        status = wait_status( ops[i], &error );
        CHECK( status == Canceled );
        printf( "dialog %d: status %d\n", i, status );
        IAsyncInfo_Release( info );
    }
}

static void test_access_lists( const WCHAR *dir )
{
    IStorageApplicationPermissionsStatics *statics = factory( L"Windows.Storage.AccessCache.StorageApplicationPermissions",
                                                              &IID_IStorageApplicationPermissionsStatics );
    IFileOpenPicker *open = activate( L"Windows.Storage.Pickers.FileOpenPicker", &IID_IFileOpenPicker );
    IStorageItemAccessList *future = NULL, *recent_list = NULL;
    IStorageItemMostRecentlyUsedList *recent = NULL;
    IAsyncOperation_StorageFile *pick = NULL, *get = NULL;
    IAsyncOperation_StorageFolder *get_folder = NULL;
    IVectorView_AccessListEntry *entries = NULL;
    struct AccessListEntry entry;
    IStorageFile *file = NULL, *again = NULL;
    IStorageFolder *folder = NULL;
    IStorageItem *item = NULL;
    HSTRING token = NULL;
    WCHAR path[MAX_PATH];
    UINT32 size = 0, i;
    boolean flag = FALSE;

    swprintf( path, MAX_PATH, L"%s\\picked.txt", dir );
    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", path );
    IFileOpenPicker_PickSingleFileAsync( open, &pick );
    wait_async( pick );
    IAsyncOperation_StorageFile_GetResults( pick, &file );
    IStorageFile_QueryInterface( file, &IID_IStorageItem, (void **)&item );
    SetEnvironmentVariableW( L"WINE_UWP_PICKER_AUTO", NULL );

    OK( IStorageApplicationPermissionsStatics_get_FutureAccessList( statics, &future ) );
    OK( IStorageItemAccessList_Clear( future ) );
    OK( IStorageItemAccessList_Add( future, item, hs( L"my world" ), &token ) );
    OK( IStorageItemAccessList_ContainsItem( future, token, &flag ) );
    CHECK( flag );
    OK( IStorageItemAccessList_GetFileAsync( future, token, &get ) );
    OK( wait_async( get ) );
    OK( IAsyncOperation_StorageFile_GetResults( get, &again ) );
    CHECK( !wcsicmp( item_path( again ), path ) );
    OK( IStorageItemAccessList_GetFolderAsync( future, token, &get_folder ) );
    CHECK( wait_async( get_folder ) == E_INVALIDARG );   /* it is a file */
    OK( IStorageItemAccessList_get_Entries( future, &entries ) );
    OK( IVectorView_AccessListEntry_get_Size( entries, &size ) );
    CHECK( size == 1 );
    OK( IVectorView_AccessListEntry_GetAt( entries, 0, &entry ) );
    CHECK( !wcscmp( raw( entry.Metadata ), L"my world" ) );
    OK( IStorageItemAccessList_AddOrReplaceOverloadDefaultMetadata( future, hs( L"mine\\token" ), item ) );
    OK( IStorageItemAccessList_ContainsItem( future, hs( L"mine\\token" ), &flag ) );
    CHECK( flag );
    OK( IStorageItemAccessList_Remove( future, token ) );
    OK( IStorageItemAccessList_ContainsItem( future, token, &flag ) );
    CHECK( !flag );
    OK( IStorageItemAccessList_GetFileAsync( future, token, &get ) );
    CHECK( wait_async( get ) == E_INVALIDARG );
    OK( IStorageItemAccessList_Clear( future ) );

    OK( IStorageApplicationPermissionsStatics_get_MostRecentlyUsedList( statics, &recent ) );
    OK( IStorageItemMostRecentlyUsedList_QueryInterface( recent, &IID_IStorageItemAccessList, (void **)&recent_list ) );
    OK( IStorageItemAccessList_Clear( recent_list ) );
    for (i = 0; i < 30; i++) OK( IStorageItemAccessList_AddOverloadDefaultMetadata( recent_list, item, &token ) );
    OK( IStorageItemAccessList_get_Entries( recent_list, &entries ) );
    OK( IVectorView_AccessListEntry_get_Size( entries, &size ) );
    CHECK( size == 25 );   /* the oldest drop off */
    OK( IStorageItemAccessList_Clear( recent_list ) );

    {
        IKnownFoldersStatics *known = factory( L"Windows.Storage.KnownFolders", &IID_IKnownFoldersStatics );
        OK( IKnownFoldersStatics_get_PicturesLibrary( known, &folder ) );
        printf( "pictures library: %ls\n", item_path( folder ) );
        CHECK( GetFileAttributesW( item_path( folder ) ) & FILE_ATTRIBUTE_DIRECTORY );
        CHECK( IKnownFoldersStatics_get_RemovableDevices( known, &folder ) == E_ACCESSDENIED );
    }
}

/* delegates: Invoke( sender, args ) is slot 3 */
struct handler { const void *const *vtbl; LONG ref; };
static HRESULT WINAPI h_qi( struct handler *h, REFIID iid, void **out ) { *out = h; InterlockedIncrement( &h->ref ); return S_OK; }
static ULONG WINAPI h_addref( struct handler *h ) { return InterlockedIncrement( &h->ref ); }
static ULONG WINAPI h_release( struct handler *h ) { return InterlockedDecrement( &h->ref ); }

static HANDLE message_event, closed_event;
static char received[70000];
static UINT32 received_len;
static BOOL read_with_stream;
static SocketMessageType received_type;
static UINT16 closed_code;
static WCHAR closed_reason[128];

static void *buffer_bytes( IBuffer *buffer )
{
    IBufferByteAccess *access = NULL;
    BYTE *bytes = NULL;
    IBuffer_QueryInterface( buffer, &IID_IBufferByteAccess, (void **)&access );
    IBufferByteAccess_Buffer( access, &bytes );
    IBufferByteAccess_Release( access );
    return bytes;
}

static IBuffer *make_buffer( const void *data, UINT32 size )
{
    IBufferFactory *f = factory( L"Windows.Storage.Streams.Buffer", &IID_IBufferFactory );
    IBuffer *buffer = NULL;
    IBufferFactory_Create( f, size ? size : 1, &buffer );
    if (data) { memcpy( buffer_bytes( buffer ), data, size ); IBuffer_put_Length( buffer, size ); }
    return buffer;
}

static HRESULT WINAPI on_message( struct handler *h, void *sender, IMessageWebSocketMessageReceivedEventArgs *args )
{
    IMessageWebSocketMessageReceivedEventArgs_get_MessageType( args, &received_type );
    received_len = 0;
    if (read_with_stream)
    {
        IInputStream *stream = NULL;
        IAsyncOperationWithProgress_IBuffer_UINT32 *op = NULL;
        IBuffer *buffer = make_buffer( NULL, sizeof(received) ), *result = NULL;
        OK( IMessageWebSocketMessageReceivedEventArgs_GetDataStream( args, &stream ) );
        OK( IInputStream_ReadAsync( stream, buffer, sizeof(received), InputStreamOptions_None, &op ) );
        OK( wait_async( op ) );
        OK( IAsyncOperationWithProgress_IBuffer_UINT32_GetResults( op, &result ) );
        IBuffer_get_Length( result, &received_len );
        memcpy( received, buffer_bytes( result ), received_len );
    }
    else
    {
        IDataReader *reader = NULL;
        OK( IMessageWebSocketMessageReceivedEventArgs_GetDataReader( args, &reader ) );
        if (reader)
        {
            IDataReader_get_UnconsumedBufferLength( reader, &received_len );
            if (received_len <= sizeof(received)) IDataReader_ReadBytes( reader, received_len, (BYTE *)received );
            IDataReader_Release( reader );
        }
    }
    SetEvent( message_event );
    return S_OK;
}

static HRESULT WINAPI on_closed( struct handler *h, void *sender, IWebSocketClosedEventArgs *args )
{
    HSTRING reason = NULL;
    IWebSocketClosedEventArgs_get_Code( args, &closed_code );
    IWebSocketClosedEventArgs_get_Reason( args, &reason );
    lstrcpynW( closed_reason, raw( reason ), 128 );
    SetEvent( closed_event );
    return S_OK;
}

static const void *const message_vtbl[] = { h_qi, h_addref, h_release, on_message };
static const void *const closed_vtbl[] = { h_qi, h_addref, h_release, on_closed };
static struct handler message_handler = { message_vtbl, 1 }, closed_handler = { closed_vtbl, 1 };

static IUriRuntimeClass *make_uri( const WCHAR *string )
{
    IUriRuntimeClassFactory *f = factory( L"Windows.Foundation.Uri", &IID_IUriRuntimeClassFactory );
    IUriRuntimeClass *uri = NULL;
    OK( IUriRuntimeClassFactory_CreateUri( f, hs( string ), &uri ) );
    return uri;
}

static IMessageWebSocket *new_socket( IWebSocket **web )
{
    IMessageWebSocket *socket = activate( L"Windows.Networking.Sockets.MessageWebSocket", &IID_IMessageWebSocket );
    OK( IMessageWebSocket_QueryInterface( socket, &IID_IWebSocket, (void **)web ) );
    return socket;
}

static HRESULT try_connect( const WCHAR *url )
{
    IWebSocket *web = NULL;
    IAsyncAction *action = NULL;
    HRESULT hr;
    new_socket( &web );
    if (FAILED(hr = IWebSocket_ConnectAsync( web, make_uri( url ), &action ))) return hr;
    return wait_async( action );
}

static void send_bytes_and_wait( IOutputStream *out, const void *data, UINT32 size )
{
    IAsyncOperationWithProgress_UINT32_UINT32 *op = NULL;
    UINT32 sent = 0;
    OK( IOutputStream_WriteAsync( out, make_buffer( data, size ), &op ) );
    OK( wait_async( op ) );
    OK( IAsyncOperationWithProgress_UINT32_UINT32_GetResults( op, &sent ) );
    CHECK( sent == size );
    CHECK( WaitForSingleObject( message_event, 5000 ) == WAIT_OBJECT_0 );
}

static void test_websocket( int port )
{
    static char large[60000];
    IMessageWebSocket *socket;
    IMessageWebSocketControl *control = NULL;
    IWebSocketControl *base_control = NULL;
    IWebSocketInformation *information = NULL;
    IVector_HSTRING *protocols = NULL;
    IWebSocket *web = NULL;
    IOutputStream *out = NULL;
    IAsyncAction *action = NULL;
    EventRegistrationToken token;
    WCHAR url[128];
    HSTRING protocol = NULL;
    UINT32 i;

    message_event = CreateEventW( NULL, FALSE, FALSE, NULL );
    closed_event = CreateEventW( NULL, FALSE, FALSE, NULL );

    socket = new_socket( &web );
    OK( IMessageWebSocket_get_Control( socket, &control ) );
    OK( IMessageWebSocketControl_put_MessageType( control, SocketMessageType_Utf8 ) );
    OK( IMessageWebSocketControl_QueryInterface( control, &IID_IWebSocketControl, (void **)&base_control ) );
    OK( IWebSocketControl_get_SupportedProtocols( base_control, &protocols ) );
    OK( IVector_HSTRING_Append( protocols, hs( L"chat" ) ) );
    OK( IWebSocket_SetRequestHeader( web, hs( L"X-Test" ), hs( L"hello" ) ) );
    CHECK( IWebSocket_SetRequestHeader( web, hs( L"X-Test" ), hs( L"a\r\nb" ) ) == E_INVALIDARG );
    OK( IMessageWebSocket_add_MessageReceived( socket, (void *)&message_handler, &token ) );
    OK( IWebSocket_add_Closed( web, (void *)&closed_handler, &token ) );
    swprintf( url, 128, L"ws://127.0.0.1:%d/echo?a=1", port );
    OK( IWebSocket_ConnectAsync( web, make_uri( url ), &action ) );
    OK( wait_async( action ) );
    CHECK( IWebSocket_ConnectAsync( web, make_uri( url ), &action ) == E_ILLEGAL_METHOD_CALL );
    OK( IMessageWebSocket_get_Information( socket, &information ) );
    OK( IWebSocketInformation_get_Protocol( information, &protocol ) );
    CHECK( !wcscmp( raw( protocol ), L"chat" ) );
    OK( IWebSocket_get_OutputStream( web, &out ) );

    send_bytes_and_wait( out, "hello", 5 );
    CHECK( received_len == 5 && !memcmp( received, "hello", 5 ) );
    CHECK( received_type == SocketMessageType_Utf8 );
    send_bytes_and_wait( out, "header", 6 );
    CHECK( received_len == 5 && !memcmp( received, "hello", 5 ) );
    send_bytes_and_wait( out, "fragments", 9 );
    CHECK( received_len == 7 && !memcmp( received, "one two", 7 ) );

    read_with_stream = TRUE;
    OK( IMessageWebSocketControl_put_MessageType( control, SocketMessageType_Binary ) );
    for (i = 0; i < sizeof(large); i++) large[i] = i * 7;
    send_bytes_and_wait( out, large, sizeof(large) );
    CHECK( received_len == sizeof(large) && !memcmp( received, large, sizeof(large) ) );
    CHECK( received_type == SocketMessageType_Binary );
    read_with_stream = FALSE;
    for (i = 0; i < 200; i++)
    {
        send_bytes_and_wait( out, large, 100 + i );
        if (received_len != 100 + i) break;
    }
    CHECK( i == 200 );

    /* the server closes */
    OK( IMessageWebSocketControl_put_MessageType( control, SocketMessageType_Utf8 ) );
    {
        IAsyncOperationWithProgress_UINT32_UINT32 *op = NULL;
        OK( IOutputStream_WriteAsync( out, make_buffer( "close", 5 ), &op ) );
    }
    CHECK( WaitForSingleObject( closed_event, 5000 ) == WAIT_OBJECT_0 );
    CHECK( closed_code == 1000 && !wcscmp( closed_reason, L"bye" ) );

    /* the app closes; no events come after that */
    socket = new_socket( &web );
    OK( IWebSocket_add_Closed( web, (void *)&closed_handler, &token ) );
    OK( IWebSocket_ConnectAsync( web, make_uri( url ), &action ) );
    OK( wait_async( action ) );
    OK( IWebSocket_CloseWithStatus( web, 1000, hs( L"done" ) ) );
    CHECK( WaitForSingleObject( closed_event, 1000 ) == WAIT_TIMEOUT );
    IWebSocket_Release( web );
    IMessageWebSocket_Release( socket );

    swprintf( url, 128, L"ws://127.0.0.1:%d/refuse", port );
    CHECK( try_connect( url ) == (HRESULT)0x80190191 );   /* HTTP_E_STATUS_DENIED */
    swprintf( url, 128, L"ws://127.0.0.1:%d/redirect", port );
    CHECK( try_connect( url ) == (HRESULT)0x8019012e );   /* not followed */
    /* the fake Xbox Live answers real-time activity in the process (patch 0298); other Microsoft hosts stay away */
    CHECK( try_connect( L"wss://rta.xboxlive.com/connect" ) == S_OK );
    CHECK( try_connect( L"wss://RTA.XboxLive.com./connect" ) == S_OK );
    CHECK( try_connect( L"wss://login.live.com/" ) == (HRESULT)0x80072ee7 );
    CHECK( try_connect( L"http://127.0.0.1/" ) == E_INVALIDARG );
    SetEnvironmentVariableW( L"WINE_UWP_OFFLINE", L"1" );
    CHECK( try_connect( L"ws://example.invalid/" ) == (HRESULT)0x80072ee7 );
    SetEnvironmentVariableW( L"WINE_UWP_OFFLINE", NULL );
}

/* WinHTTP: no WebSocket out of a refused upgrade */
static void test_winhttp( int port )
{
    HINTERNET session = WinHttpOpen( NULL, WINHTTP_ACCESS_TYPE_NO_PROXY, NULL, NULL, 0 );
    HINTERNET connection = WinHttpConnect( session, L"127.0.0.1", port, 0 );
    HINTERNET request = WinHttpOpenRequest( connection, L"GET", L"/refuse", NULL, NULL, NULL, 0 );

    CHECK( WinHttpSetOption( request, WINHTTP_OPTION_UPGRADE_TO_WEB_SOCKET, NULL, 0 ) );
    CHECK( WinHttpSendRequest( request, NULL, 0, NULL, 0, 0, 0 ) );
    CHECK( WinHttpReceiveResponse( request, NULL ) );
    CHECK( !WinHttpWebSocketCompleteUpgrade( request, 0 ) );
    WinHttpCloseHandle( request );
    WinHttpCloseHandle( connection );
    WinHttpCloseHandle( session );
}

static IAsyncOperation_StorageFile *file_op;

static HRESULT file_from_path( const WCHAR *path, WCHAR *out )
{
    IStorageFileStatics *statics = factory( L"Windows.Storage.StorageFile", &IID_IStorageFileStatics );
    IStorageFile *file = NULL;
    HRESULT hr;

    OK( IStorageFileStatics_GetFileFromPathAsync( statics, hs( path ), &file_op ) );
    if (FAILED(hr = wait_async( file_op ))) return hr;
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    if (out) wcscpy( out, item_path( file ) );
    return S_OK;
}

static HRESULT file_from_uri( const WCHAR *uri, WCHAR *out )
{
    IStorageFileStatics *statics = factory( L"Windows.Storage.StorageFile", &IID_IStorageFileStatics );
    IUriRuntimeClassFactory *f = factory( L"Windows.Foundation.Uri", &IID_IUriRuntimeClassFactory );
    IUriRuntimeClass *u = NULL;
    IStorageFile *file = NULL;
    HRESULT hr;

    OK( IUriRuntimeClassFactory_CreateUri( f, hs( uri ), &u ) );
    OK( IStorageFileStatics_GetFileFromApplicationUriAsync( statics, u, &file_op ) );
    if (FAILED(hr = wait_async( file_op ))) return hr;
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    if (out) wcscpy( out, item_path( file ) );
    return S_OK;
}

static void test_storage_file( const WCHAR *dir )
{
    WCHAR path[MAX_PATH], got[MAX_PATH];

    swprintf( path, MAX_PATH, L"%s\\picked.txt", dir );
    CloseHandle( CreateFileW( path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL ) );
    OK( file_from_path( path, got ) );
    CHECK( !wcsicmp( got, path ) );
    CHECK( file_from_path( dir, NULL ) == E_INVALIDARG );   /* a folder */
    swprintf( path, MAX_PATH, L"%s\\missing.txt", dir );
    CHECK( file_from_path( path, NULL ) == HRESULT_FROM_WIN32( ERROR_FILE_NOT_FOUND ) );
    CHECK( file_from_uri( L"ms-appx:///AppxManifest.xml", NULL ) == HRESULT_FROM_WIN32( APPMODEL_ERROR_NO_PACKAGE ) );
    CHECK( file_from_uri( L"http://example.com/a.txt", NULL ) == E_INVALIDARG );
}

/* run from a package folder (run.sh makes one): ms-appx: and ms-appdata: links */
static void test_package_links(void)
{
    WCHAR root[MAX_PATH], data[MAX_PATH], family[128], path[MAX_PATH], got[MAX_PATH];
    UINT32 len = MAX_PATH, family_len = ARRAY_SIZE(family);
    HANDLE file;

    CHECK( !GetCurrentPackagePath( &len, root ) );
    CHECK( !GetCurrentPackageFamilyName( &family_len, family ) );
    OK( file_from_uri( L"ms-appx:///Assets/hello%20world.txt", got ) );
    swprintf( path, MAX_PATH, L"%s\\Assets\\hello world.txt", root );
    CHECK( !wcsicmp( got, path ) );
    OK( file_from_uri( L"ms-appx:///Assets/hello world.txt", NULL ) );
    OK( file_from_uri( L"ms-appx-web:///Assets/hello%20world.txt", NULL ) );
    CHECK( file_from_uri( L"ms-appx:///Assets/../AppxManifest.xml", NULL ) == E_INVALIDARG ||
           file_from_uri( L"ms-appx:///Assets/../AppxManifest.xml", NULL ) == S_OK );   /* Uri may normalise it */
    CHECK( file_from_uri( L"ms-appx:///Assets/%2e%2e/AppxManifest.xml", NULL ) == E_INVALIDARG );
    CHECK( file_from_uri( L"ms-appx:///Assets", NULL ) == E_INVALIDARG );                /* a folder */
    CHECK( file_from_uri( L"ms-appx:///c:/windows/win.ini", NULL ) == E_INVALIDARG );

    GetEnvironmentVariableW( L"LOCALAPPDATA", data, MAX_PATH );
    swprintf( path, MAX_PATH, L"%s\\Packages\\%s\\LocalState", data, family );
    SHCreateDirectoryExW( NULL, path, NULL );
    wcscat( path, L"\\save.dat" );
    file = CreateFileW( path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL );
    CloseHandle( file );
    OK( file_from_uri( L"ms-appdata:///local/save.dat", got ) );
    CHECK( !wcsicmp( got, path ) );
    CHECK( file_from_uri( L"ms-appdata:///roaming/save.dat", NULL ) == HRESULT_FROM_WIN32( ERROR_PATH_NOT_FOUND ) ||
           file_from_uri( L"ms-appdata:///roaming/save.dat", NULL ) == HRESULT_FROM_WIN32( ERROR_FILE_NOT_FOUND ) );
    CHECK( file_from_uri( L"ms-appdata:///other/save.dat", NULL ) == E_INVALIDARG );
}

static void test_endpoint_pair(void)
{
    IEndpointPairFactory *f = factory( L"Windows.Networking.EndpointPair", &IID_IEndpointPairFactory );
    IHostNameFactory *hf = factory( L"Windows.Networking.HostName", &IID_IHostNameFactory );
    IHostName *local = NULL, *remote = NULL, *got = NULL;
    IEndpointPair *pair = NULL;
    HSTRING s = NULL;

    OK( IHostNameFactory_CreateHostName( hf, hs( L"127.0.0.1" ), &remote ) );
    OK( IEndpointPairFactory_CreateEndpointPair( f, NULL, hs( L"" ), remote, hs( L"3074" ), &pair ) );
    OK( IEndpointPair_get_LocalHostName( pair, &got ) );
    CHECK( !got );
    OK( IEndpointPair_get_RemoteHostName( pair, &got ) );
    CHECK( got == remote );
    OK( IEndpointPair_get_RemoteServiceName( pair, &s ) );
    CHECK( !wcscmp( raw( s ), L"3074" ) );
    OK( IHostNameFactory_CreateHostName( hf, hs( L"localhost" ), &local ) );
    OK( IEndpointPair_put_LocalHostName( pair, local ) );
    OK( IEndpointPair_put_LocalServiceName( pair, hs( L"5000" ) ) );
    OK( IEndpointPair_get_LocalServiceName( pair, &s ) );
    CHECK( !wcscmp( raw( s ), L"5000" ) );
    OK( IEndpointPair_put_RemoteHostName( pair, NULL ) );
    OK( IEndpointPair_get_RemoteHostName( pair, &got ) );
    CHECK( !got );
    IEndpointPair_Release( pair );
}

static void test_system_classes(void)
{
    IBackgroundTaskRegistrationStatics *tasks = factory( L"Windows.ApplicationModel.Background.BackgroundTaskRegistration",
                                                         &IID_IBackgroundTaskRegistrationStatics );
    IBackgroundExecutionManagerStatics *access = factory( L"Windows.ApplicationModel.Background.BackgroundExecutionManager",
                                                          &IID_IBackgroundExecutionManagerStatics );
    IPowerManagerStatics *power = factory( L"Windows.System.Power.PowerManager", &IID_IPowerManagerStatics );
    IStandardDataFormatsStatics *formats = factory( L"Windows.ApplicationModel.DataTransfer.StandardDataFormats",
                                                    &IID_IStandardDataFormatsStatics );
    INetworkInformationStatics *network = factory( L"Windows.Networking.Connectivity.NetworkInformation",
                                                   &IID_INetworkInformationStatics );
    IMapView_GUID_IBackgroundTaskRegistration *map = NULL;
    IIterable_IKeyValuePair_GUID_IBackgroundTaskRegistration *iterable = NULL;
    IIterator_IKeyValuePair_GUID_IBackgroundTaskRegistration *iterator = NULL;
    IAsyncOperation_BackgroundAccessStatus *op = NULL;
    IVectorView_ConnectionProfile *profiles = NULL;
    IIterable_ConnectionProfile *profile_iterable = NULL;
    IIterator_ConnectionProfile *profile_iterator = NULL;
    BackgroundAccessStatus status = 0;
    BatteryStatus battery;
    PowerSupplyStatus supply;
    EventRegistrationToken token;
    INT32 percent = -1;
    boolean flag = TRUE;
    UINT32 size = 99;
    HSTRING s = NULL;
    BYTE sid[SECURITY_MAX_SID_SIZE];
    DWORD sid_size = sizeof(sid);
    BOOL member = FALSE;

    OK( IBackgroundTaskRegistrationStatics_get_AllTasks( tasks, &map ) );
    OK( IMapView_GUID_IBackgroundTaskRegistration_get_Size( map, &size ) );
    CHECK( size == 0 );
    OK( IMapView_GUID_IBackgroundTaskRegistration_QueryInterface( map, &IID_IIterable_IKeyValuePair_GUID_IBackgroundTaskRegistration, (void **)&iterable ) );
    OK( IIterable_IKeyValuePair_GUID_IBackgroundTaskRegistration_First( iterable, &iterator ) );
    OK( IIterator_IKeyValuePair_GUID_IBackgroundTaskRegistration_get_HasCurrent( iterator, &flag ) );
    CHECK( !flag );
    OK( IBackgroundExecutionManagerStatics_RequestAccessAsync( access, &op ) );
    OK( wait_async( op ) );
    OK( IAsyncOperation_BackgroundAccessStatus_GetResults( op, &status ) );
    CHECK( status == BackgroundAccessStatus_Denied );

    OK( IPowerManagerStatics_get_BatteryStatus( power, &battery ) );
    OK( IPowerManagerStatics_get_PowerSupplyStatus( power, &supply ) );
    OK( IPowerManagerStatics_get_RemainingChargePercent( power, &percent ) );
    CHECK( percent >= 0 && percent <= 100 );
    OK( IPowerManagerStatics_add_BatteryStatusChanged( power, (void *)&message_handler, &token ) );
    OK( IPowerManagerStatics_remove_BatteryStatusChanged( power, token ) );
    printf( "battery %d, supply %d, charge %d%%\n", battery, supply, percent );

    OK( IStandardDataFormatsStatics_get_Text( formats, &s ) );
    CHECK( !wcscmp( raw( s ), L"Text" ) );
    OK( IStandardDataFormatsStatics_get_StorageItems( formats, &s ) );
    CHECK( !wcscmp( raw( s ), L"Shell IDList Array" ) );

    OK( INetworkInformationStatics_GetConnectionProfiles( network, &profiles ) );
    OK( IVectorView_ConnectionProfile_get_Size( profiles, &size ) );
    CHECK( size <= 1 );
    OK( IVectorView_ConnectionProfile_QueryInterface( profiles, &IID_IIterable_ConnectionProfile, (void **)&profile_iterable ) );
    OK( IIterable_ConnectionProfile_First( profile_iterable, &profile_iterator ) );
    OK( IIterator_ConnectionProfile_get_HasCurrent( profile_iterator, &flag ) );
    CHECK( flag == (size == 1) );
    IIterator_ConnectionProfile_Release( profile_iterator );
    IIterable_ConnectionProfile_Release( profile_iterable );
    IVectorView_ConnectionProfile_Release( profiles );
    SetEnvironmentVariableW( L"WINE_UWP_OFFLINE", L"1" );
    OK( INetworkInformationStatics_GetConnectionProfiles( network, &profiles ) );
    OK( IVectorView_ConnectionProfile_get_Size( profiles, &size ) );
    CHECK( size == 0 );
    SetEnvironmentVariableW( L"WINE_UWP_OFFLINE", NULL );

    {
        HMODULE kernel32 = GetModuleHandleW( L"kernel32.dll" );
        BOOL (WINAPI *pCeipIsOptedIn)(void) = (void *)GetProcAddress( kernel32, "CeipIsOptedIn" );
        BOOL (WINAPI *pCheckTokenMembershipEx)(HANDLE, PSID, DWORD, BOOL *) = (void *)GetProcAddress( kernel32, "CheckTokenMembershipEx" );

        CHECK( pCeipIsOptedIn && !pCeipIsOptedIn() );
        CHECK( CreateWellKnownSid( WinWorldSid, NULL, sid, &sid_size ) );
        CHECK( pCheckTokenMembershipEx && pCheckTokenMembershipEx( NULL, sid, 0, &member ) );
        CHECK( member );
        CHECK( pCheckTokenMembershipEx && !pCheckTokenMembershipEx( NULL, sid, 0x80, &member ) &&
               GetLastError() == ERROR_INVALID_PARAMETER );
    }
}

static void test_scaler(void)
{
    /* 4x2 BGRA: left half opaque black and white, right half a transparent red beside opaque blue */
    static BYTE pixels[2][4][4] =
    {
        { {0,0,0,255}, {255,255,255,255}, {0,0,255,0}, {255,0,0,255} },
        { {0,0,0,255}, {255,255,255,255}, {0,0,255,0}, {255,0,0,255} },
    };
    IWICImagingFactory *wic = NULL;
    IWICBitmap *bitmap = NULL;
    IWICBitmapScaler *scaler = NULL;
    BYTE out[32 * 4];

    OK( CoCreateInstance( &CLSID_WICImagingFactory, NULL, CLSCTX_INPROC_SERVER, &IID_IWICImagingFactory, (void **)&wic ) );
    OK( IWICImagingFactory_CreateBitmapFromMemory( wic, 4, 2, &GUID_WICPixelFormat32bppBGRA, 16, sizeof(pixels),
                                                   (BYTE *)pixels, &bitmap ) );
    OK( IWICImagingFactory_CreateBitmapScaler( wic, &scaler ) );
    OK( IWICBitmapScaler_Initialize( scaler, (IWICBitmapSource *)bitmap, 2, 1, WICBitmapInterpolationModeFant ) );
    OK( IWICBitmapScaler_CopyPixels( scaler, NULL, 8, 8, out ) );
    CHECK( out[0] == 128 && out[1] == 128 && out[2] == 128 && out[3] == 255 );   /* grey */
    CHECK( out[4] == 255 && out[5] == 0 && out[6] == 0 && out[7] == 128 );       /* blue: the clear red stays out */
    IWICBitmapScaler_Release( scaler );

    OK( IWICImagingFactory_CreateBitmapScaler( wic, &scaler ) );
    OK( IWICBitmapScaler_Initialize( scaler, (IWICBitmapSource *)bitmap, 8, 4, WICBitmapInterpolationModeLinear ) );
    OK( IWICBitmapScaler_CopyPixels( scaler, NULL, 32, sizeof(out), out ) );
    CHECK( out[0] == 0 && out[3] == 255 );
    CHECK( out[4] > 0 && out[4] < 255 );   /* interpolated */
}

static void test_gcm(void)
{
    BCRYPT_ALG_HANDLE alg;
    BCRYPT_KEY_HANDLE key;
    BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO info;
    UCHAR secret[16] = {0}, nonce[12] = {0}, tag[16], plain[20] = "twenty bytes of text", cipher[20];
    ULONG size = 0;

    CHECK( !BCryptOpenAlgorithmProvider( &alg, BCRYPT_AES_ALGORITHM, NULL, 0 ) );
    CHECK( !BCryptSetProperty( alg, BCRYPT_CHAINING_MODE, (UCHAR *)BCRYPT_CHAIN_MODE_GCM, sizeof(BCRYPT_CHAIN_MODE_GCM), 0 ) );
    CHECK( !BCryptGenerateSymmetricKey( alg, &key, NULL, 0, secret, sizeof(secret), 0 ) );
    memset( &info, 0, sizeof(info) );
    info.cbSize = sizeof(info); info.dwInfoVersion = BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO_VERSION;
    info.pbNonce = nonce; info.cbNonce = sizeof(nonce); info.pbTag = tag; info.cbTag = sizeof(tag);
    CHECK( !BCryptEncrypt( key, plain, sizeof(plain), &info, NULL, 0, NULL, 0, &size, 0 ) );
    CHECK( size == sizeof(plain) );
    CHECK( !BCryptEncrypt( key, plain, sizeof(plain), &info, NULL, 0, cipher, sizeof(cipher), &size, 0 ) );
    BCryptDestroyKey( key );
    BCryptCloseAlgorithmProvider( alg, 0 );
}

/* MediaPlayer: events counted by handlers that set an event */
struct media_handler { const void *const *vtbl; LONG ref; HANDLE event; LONG count; HRESULT error; };
static HRESULT WINAPI mh_qi( struct media_handler *h, REFIID iid, void **out ) { *out = h; InterlockedIncrement( &h->ref ); return S_OK; }
static ULONG WINAPI mh_addref( struct media_handler *h ) { return InterlockedIncrement( &h->ref ); }
static ULONG WINAPI mh_release( struct media_handler *h ) { return InterlockedDecrement( &h->ref ); }
static HRESULT WINAPI mh_invoke( struct media_handler *h, IInspectable *sender, IInspectable *args )
{
    IMediaPlayerFailedEventArgs *failed;
    IMediaPlaybackItemFailedEventArgs *item_failed;
    IMediaPlaybackItemError *error;

    if (args && SUCCEEDED(IInspectable_QueryInterface( args, &IID_IMediaPlayerFailedEventArgs, (void **)&failed )))
    {
        IMediaPlayerFailedEventArgs_get_ExtendedErrorCode( failed, &h->error );
        IMediaPlayerFailedEventArgs_Release( failed );
    }
    if (args && SUCCEEDED(IInspectable_QueryInterface( args, &IID_IMediaPlaybackItemFailedEventArgs, (void **)&item_failed )))
    {
        if (SUCCEEDED(IMediaPlaybackItemFailedEventArgs_get_Error( item_failed, &error )))
        {
            IMediaPlaybackItemError_get_ExtendedError( error, &h->error );
            IMediaPlaybackItemError_Release( error );
        }
        IMediaPlaybackItemFailedEventArgs_Release( item_failed );
    }
    InterlockedIncrement( &h->count );
    SetEvent( h->event );
    return S_OK;
}
static const void *media_handler_vtbl[] = { mh_qi, mh_addref, mh_release, mh_invoke };

static struct media_handler *media_handler(void)
{
    struct media_handler *h = calloc( 1, sizeof(*h) );
    h->vtbl = media_handler_vtbl;
    h->ref = 1;
    h->event = CreateEventW( NULL, FALSE, FALSE, NULL );
    return h;
}

static BOOL wait_handler( struct media_handler *h, DWORD timeout )
{
    return WaitForSingleObject( h->event, timeout ) == WAIT_OBJECT_0;
}

static INT64 player_position( IMediaPlaybackSession *session )
{
    TimeSpan position = {0};
    IMediaPlaybackSession_get_Position( session, &position );
    return position.Duration;
}

static IMediaPlaybackItem *media_item( IMediaSource2 *source )
{
    IMediaPlaybackItemFactory *f = factory( L"Windows.Media.Playback.MediaPlaybackItem", &IID_IMediaPlaybackItemFactory );
    IMediaPlaybackItem *item = NULL;
    OK( IMediaPlaybackItemFactory_Create( f, source, &item ) );
    return item;
}

/* Plays an Ogg Vorbis file: MediaOpened, the position moving on while playing and standing still while paused,
 * then a seek to near the end and MediaEnded. Then a playback list whose first item names a missing file, and a
 * source made from a stream. */
static void test_media_player( const WCHAR *path )
{
    IMediaSourceStatics *sources = factory( L"Windows.Media.Core.MediaSource", &IID_IMediaSourceStatics );
    IMediaPlaybackItemStatics *items = factory( L"Windows.Media.Playback.MediaPlaybackItem", &IID_IMediaPlaybackItemStatics );
    struct media_handler *opened = media_handler(), *ended = media_handler(), *failed = media_handler();
    struct media_handler *state = media_handler(), *seeked = media_handler();
    struct media_handler *item_opened = media_handler(), *item_failed = media_handler(), *current = media_handler();
    IMediaPlayer *player = activate( L"Windows.Media.Playback.MediaPlayer", &IID_IMediaPlayer );
    IMediaPlaybackList *list = activate( L"Windows.Media.Playback.MediaPlaybackList", &IID_IMediaPlaybackList );
    IMediaPlayerSource2 *player_source = NULL;
    IMediaPlayer3 *player3 = NULL;
    IMediaPlaybackSession *session = NULL;
    IMediaPlaybackSource *source = NULL;
    IMediaSource2 *media = NULL, *missing = NULL, *streamed = NULL;
    IMediaPlaybackItem *item = NULL, *found = NULL, *second = NULL;
    IObservableVector_MediaPlaybackItem *list_items = NULL;
    IVector_MediaPlaybackItem *vector = NULL;
    IStorageFileStatics *files = factory( L"Windows.Storage.StorageFile", &IID_IStorageFileStatics );
    IAsyncOperation_IRandomAccessStream *stream_op = NULL;
    IRandomAccessStream *stream = NULL;
    IStorageFile *file = NULL;
    IReference_TimeSpan *duration_ref = NULL;
    EventRegistrationToken token;
    MediaPlaybackState playback_state = 0;
    MediaPlayerState player_state = 0;
    TimeSpan duration = {0}, position;
    WCHAR url[MAX_PATH + 16], *p;
    boolean open = FALSE;
    UINT32 size = 0, index = 99;
    INT64 before, after;

    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayerSource2, (void **)&player_source ) );
    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayer3, (void **)&player3 ) );
    OK( IMediaPlayer3_get_PlaybackSession( player3, &session ) );
    OK( IMediaPlayer_add_MediaOpened( player, (void *)opened, &token ) );
    OK( IMediaPlayer_add_MediaEnded( player, (void *)ended, &token ) );
    OK( IMediaPlayer_add_MediaFailed( player, (void *)failed, &token ) );
    OK( IMediaPlaybackSession_add_PlaybackStateChanged( session, (void *)state, &token ) );
    OK( IMediaPlaybackSession_add_SeekCompleted( session, (void *)seeked, &token ) );
    OK( IMediaPlaybackSession_get_PlaybackState( session, &playback_state ) );
    CHECK( playback_state == MediaPlaybackState_None );

    /* a file: link to the file */
    swprintf( url, ARRAY_SIZE(url), L"file:///%s", path );
    for (p = url; *p; p++) if (*p == '\\') *p = '/';
    OK( IMediaSourceStatics_CreateFromUri( sources, make_uri( url ), &media ) );
    OK( IMediaSource2_get_IsOpen( media, &open ) );
    CHECK( !open );
    item = media_item( media );
    OK( IMediaPlaybackItemStatics_FindFromMediaSource( items, media, &found ) );
    CHECK( found == item );
    OK( IMediaPlaybackItem_QueryInterface( item, &IID_IMediaPlaybackSource, (void **)&source ) );
    OK( IMediaPlayer_put_AutoPlay( player, FALSE ) );
    OK( IMediaPlayerSource2_put_Source( player_source, source ) );
    IMediaPlaybackSource_Release( source );

    CHECK( wait_handler( opened, 10000 ) );
    CHECK( !failed->count );
    if (failed->count) printf( "MediaFailed: %#lx\n", failed->error );
    OK( IMediaPlaybackSession_get_NaturalDuration( session, &duration ) );
    printf( "duration %.2f s\n", duration.Duration / 1e7 );
    CHECK( duration.Duration > 20000000 );   /* the record is over a minute long */
    OK( IMediaSource2_get_IsOpen( media, &open ) );
    CHECK( open );
    OK( IMediaSource2_get_Duration( media, &duration_ref ) );
    CHECK( duration_ref != NULL );
    OK( IMediaPlaybackSession_get_PlaybackState( session, &playback_state ) );
    CHECK( playback_state == MediaPlaybackState_Paused );

    OK( IMediaPlayer_Play( player ) );
    Sleep( 1500 );
    position.Duration = player_position( session );
    printf( "position after 1.5 s: %.2f s\n", position.Duration / 1e7 );
    CHECK( position.Duration > 5000000 && position.Duration < 30000000 );
    OK( IMediaPlayer_get_CurrentState( player, &player_state ) );
    CHECK( player_state == MediaPlayerState_Playing );

    OK( IMediaPlayer_Pause( player ) );
    Sleep( 200 );
    before = player_position( session );
    Sleep( 400 );
    after = player_position( session );
    CHECK( before == after );
    OK( IMediaPlaybackSession_get_PlaybackState( session, &playback_state ) );
    CHECK( playback_state == MediaPlaybackState_Paused );
    CHECK( state->count >= 3 );   /* opening, paused, playing, paused */

    OK( IMediaPlayer_put_Volume( player, 0.5 ) );
    position.Duration = duration.Duration - 15000000;
    OK( IMediaPlaybackSession_put_Position( session, position ) );
    CHECK( wait_handler( seeked, 5000 ) );
    after = player_position( session );
    CHECK( after >= position.Duration && after < position.Duration + 5000000 );
    OK( IMediaPlayer_Play( player ) );
    CHECK( wait_handler( ended, 8000 ) );
    CHECK( ended->count == 1 );
    after = player_position( session );
    printf( "ended at %.2f s\n", after / 1e7 );
    CHECK( after > duration.Duration - 5000000 );
    Sleep( 100 );
    OK( IMediaPlaybackSession_get_PlaybackState( session, &playback_state ) );
    CHECK( playback_state == MediaPlaybackState_Paused );
    CHECK( !failed->count );

    /* twice as fast: the position moves on twice as far */
    {
        IVectorView_AudioTrack *tracks = NULL;
        ISingleSelectMediaTrackList *select = NULL;
        INT32 selected = -2;
        DOUBLE rate = 0;

        position.Duration = 100000000;
        OK( IMediaPlaybackSession_put_Position( session, position ) );
        CHECK( wait_handler( seeked, 5000 ) );
        OK( IMediaPlayer_put_PlaybackRate( player, 2.0 ) );
        OK( IMediaPlaybackSession_get_PlaybackRate( session, &rate ) );
        CHECK( rate == 2.0 );
        OK( IMediaPlayer_Play( player ) );
        Sleep( 300 );
        before = player_position( session );
        Sleep( 1000 );
        after = player_position( session );
        OK( IMediaPlayer_Pause( player ) );
        printf( "at rate 2, 1 s moved the position %.2f s\n", (after - before) / 1e7 );
        CHECK( after - before > 15000000 && after - before < 26000000 );
        OK( IMediaPlayer_put_PlaybackRate( player, 1.0 ) );

        /* the item's one audio track */
        OK( IMediaPlaybackItem_get_AudioTracks( item, (IInspectable **)&tracks ) );
        OK( IVectorView_AudioTrack_get_Size( tracks, &size ) );
        CHECK( size == 1 );
        OK( IVectorView_AudioTrack_QueryInterface( tracks, &IID_ISingleSelectMediaTrackList, (void **)&select ) );
        OK( ISingleSelectMediaTrackList_get_SelectedIndex( select, &selected ) );
        CHECK( selected == 0 );
        ISingleSelectMediaTrackList_Release( select );
        IVectorView_AudioTrack_Release( tracks );
    }

    /* a list: the first item names a missing file, so it fails and the second one plays */
    OK( IMediaPlaybackList_add_ItemOpened( list, (void *)item_opened, &token ) );
    OK( IMediaPlaybackList_add_ItemFailed( list, (void *)item_failed, &token ) );
    OK( IMediaPlaybackList_add_CurrentItemChanged( list, (void *)current, &token ) );
    OK( IMediaPlaybackList_get_Items( list, &list_items ) );
    OK( IObservableVector_MediaPlaybackItem_QueryInterface( list_items, &IID_IVector_MediaPlaybackItem, (void **)&vector ) );
    swprintf( url, ARRAY_SIZE(url), L"file:///C:/windows/missing-%lu.ogg", GetTickCount() );
    OK( IMediaSourceStatics_CreateFromUri( sources, make_uri( url ), &missing ) );
    OK( IVector_MediaPlaybackItem_Append( vector, media_item( missing ) ) );
    OK( IVector_MediaPlaybackItem_Append( vector, item ) );
    OK( IVector_MediaPlaybackItem_get_Size( vector, &size ) );
    CHECK( size == 2 );
    OK( IMediaPlaybackList_QueryInterface( list, &IID_IMediaPlaybackSource, (void **)&source ) );
    ResetEvent( opened->event );
    opened->count = failed->count = ended->count = 0;
    OK( IMediaPlayerSource2_put_Source( player_source, source ) );
    IMediaPlaybackSource_Release( source );
    CHECK( wait_handler( item_opened, 10000 ) );
    CHECK( failed->count == 1 );
    CHECK( item_failed->count == 1 );
    CHECK( item_failed->error == HRESULT_FROM_WIN32( ERROR_FILE_NOT_FOUND ) );
    CHECK( current->count == 2 );   /* the first item, then the second */
    OK( IMediaPlaybackList_get_CurrentItemIndex( list, &index ) );
    CHECK( index == 1 );
    OK( IMediaPlaybackList_get_CurrentItem( list, &second ) );
    CHECK( second == item );
    position.Duration = duration.Duration - 10000000;
    OK( IMediaPlaybackSession_put_Position( session, position ) );
    OK( IMediaPlayer_Play( player ) );
    CHECK( wait_handler( ended, 8000 ) );
    {
        IMediaPlaybackList2 *list2 = NULL;
        IVectorView_MediaPlaybackItem *shuffled = NULL;

        OK( IMediaPlaybackList_put_ShuffleEnabled( list, TRUE ) );
        OK( IMediaPlaybackList_QueryInterface( list, &IID_IMediaPlaybackList2, (void **)&list2 ) );
        OK( IMediaPlaybackList2_get_ShuffledItems( list2, &shuffled ) );
        OK( IVectorView_MediaPlaybackItem_get_Size( shuffled, &size ) );
        CHECK( size == 2 );
        OK( IVectorView_MediaPlaybackItem_GetAt( shuffled, 0, &found ) );
        CHECK( found == item );   /* the current item comes first */
        IVectorView_MediaPlaybackItem_Release( shuffled );
        IMediaPlaybackList2_Release( list2 );
        OK( IMediaPlaybackList_put_ShuffleEnabled( list, FALSE ) );
    }

    /* a stream */
    if (SUCCEEDED(IStorageFileStatics_GetFileFromPathAsync( files, hs( path ), &file_op )) && SUCCEEDED(wait_async( file_op )))
    {
        OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
        OK( IStorageFile_OpenAsync( file, FileAccessMode_Read, &stream_op ) );
        OK( wait_async( stream_op ) );
        OK( IAsyncOperation_IRandomAccessStream_GetResults( stream_op, &stream ) );
        OK( IMediaSourceStatics_CreateFromStream( sources, stream, hs( L"audio/ogg" ), &streamed ) );
        OK( IMediaSource2_QueryInterface( streamed, &IID_IMediaPlaybackSource, (void **)&source ) );
        ResetEvent( opened->event );
        OK( IMediaPlayerSource2_put_Source( player_source, source ) );
        IMediaPlaybackSource_Release( source );
        CHECK( wait_handler( opened, 10000 ) );
        OK( IMediaPlaybackSession_get_NaturalDuration( session, &position ) );
        CHECK( position.Duration == duration.Duration );
    }
    else printf( "no StorageFile for %ls; skipping the stream\n", path );

    OK( IMediaPlayerSource2_put_Source( player_source, NULL ) );
    Sleep( 100 );
    OK( IMediaPlaybackSession_get_PlaybackState( session, &playback_state ) );
    CHECK( playback_state == MediaPlaybackState_None );

    IMediaPlaybackSession_Release( session );
    IMediaPlayer3_Release( player3 );
    IMediaPlayerSource2_Release( player_source );
    IMediaPlayer_Release( player );
}

/* how many of a BGRA texture's pixels aren't black */
static UINT32 lit_pixels( ID3D11Device *device, ID3D11DeviceContext *context, ID3D11Texture2D *texture, UINT32 width, UINT32 height )
{
    D3D11_TEXTURE2D_DESC desc = { width, height, 1, 1, DXGI_FORMAT_B8G8R8A8_UNORM, {1, 0}, D3D11_USAGE_STAGING, 0, D3D11_CPU_ACCESS_READ, 0 };
    D3D11_MAPPED_SUBRESOURCE map;
    ID3D11Texture2D *staging;
    UINT32 x, y, lit = 0;

    if (FAILED(ID3D11Device_CreateTexture2D( device, &desc, NULL, &staging ))) return 0;
    ID3D11DeviceContext_CopyResource( context, (ID3D11Resource *)staging, (ID3D11Resource *)texture );
    if (SUCCEEDED(ID3D11DeviceContext_Map( context, (ID3D11Resource *)staging, 0, D3D11_MAP_READ, 0, &map )))
    {
        for (y = 0; y < height; y++)
            for (x = 0; x < width; x++)
            {
                const BYTE *p = (const BYTE *)map.pData + y * map.RowPitch + x * 4;
                if (p[0] > 24 || p[1] > 24 || p[2] > 24) lit++;
            }
        ID3D11DeviceContext_Unmap( context, (ID3D11Resource *)staging, 0 );
    }
    ID3D11Texture2D_Release( staging );
    return lit;
}

static void pump_messages( DWORD ms )
{
    DWORD end = GetTickCount() + ms;
    MSG msg;

    while ((LONG)(end - GetTickCount()) > 0)
    {
        while (PeekMessageW( &msg, NULL, 0, 0, PM_REMOVE )) DispatchMessageW( &msg );
        Sleep( 10 );
    }
}

/* a WebM (VP9) video without sound: its frames, in frame server mode and through the private interface XAML uses,
 * and MediaPlayerElement and MediaElement showing it */
static void test_media_video( const WCHAR *path )
{
    IMediaSourceStatics *sources = factory( L"Windows.Media.Core.MediaSource", &IID_IMediaSourceStatics );
    struct media_handler *opened = media_handler(), *ended = media_handler(), *frames = media_handler();
    struct media_handler *element_opened = media_handler();
    IMediaPlayer *player = activate( L"Windows.Media.Playback.MediaPlayer", &IID_IMediaPlayer );
    IMediaPlayerSource2 *player_source = NULL;
    IMediaPlayer3 *player3 = NULL;
    IMediaPlayer5 *player5 = NULL;
    IMediaPlaybackSession *session = NULL;
    IWineMediaPlayerVideo *video = NULL;
    IMediaPlaybackSource *source = NULL;
    IMediaSource2 *media = NULL;
    IMediaPlayerElement *element = NULL;
    IMediaElement *media_element = NULL;
    IInspectable *got = NULL;
    ID3D11Device *device = NULL;
    ID3D11DeviceContext *context = NULL;
    ID3D11Texture2D *texture = NULL, *got_texture = NULL;
    IDXGISurface *dxgi_surface = NULL;
    IDXGIDevice *dxgi_device = NULL;
    IInspectable *inspectable = NULL;
    IDirect3DSurface *surface = NULL;
    IDirect3DDevice *d3d_device = NULL;
    IDirect3DDxgiInterfaceAccess *access = NULL;
    IClosable *closable = NULL;
    Direct3DSurfaceDescription surface_desc;
    D3D11_TEXTURE2D_DESC desc = { 320, 60, 1, 1, DXGI_FORMAT_B8G8R8A8_UNORM, {1, 0}, D3D11_USAGE_DEFAULT,
                                  D3D11_BIND_SHADER_RESOURCE, 0, 0 };
    UINT32 width = 0, height = 0, lit;
    UINT64 serial = 0, serial2 = 0;
    TimeSpan duration = {0};
    EventRegistrationToken token;
    MediaElementState element_state = 0;
    WCHAR url[MAX_PATH + 16], *p;
    BYTE pixels[64 * 12 * 4];
    BYTE *b;

    swprintf( url, ARRAY_SIZE(url), L"file:///%s", path );
    for (p = url; *p; p++) if (*p == '\\') *p = '/';
    OK( IMediaSourceStatics_CreateFromUri( sources, make_uri( url ), &media ) );
    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayerSource2, (void **)&player_source ) );
    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayer3, (void **)&player3 ) );
    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayer5, (void **)&player5 ) );
    OK( IMediaPlayer3_get_PlaybackSession( player3, &session ) );
    OK( IMediaPlayer_add_MediaOpened( player, (void *)opened, &token ) );
    OK( IMediaPlayer_add_MediaEnded( player, (void *)ended, &token ) );
    OK( IMediaPlayer5_add_VideoFrameAvailable( player5, (void *)frames, &token ) );
    OK( IMediaPlayer5_put_IsVideoFrameServerEnabled( player5, TRUE ) );
    OK( IMediaPlayer_put_AutoPlay( player, FALSE ) );
    OK( IMediaSource2_QueryInterface( media, &IID_IMediaPlaybackSource, (void **)&source ) );
    OK( IMediaPlayerSource2_put_Source( player_source, source ) );
    CHECK( wait_handler( opened, 10000 ) );
    OK( IMediaPlaybackSession_get_NaturalVideoWidth( session, &width ) );
    OK( IMediaPlaybackSession_get_NaturalVideoHeight( session, &height ) );
    OK( IMediaPlaybackSession_get_NaturalDuration( session, &duration ) );
    printf( "video %ux%u, %.2f s\n", width, height, duration.Duration / 1e7 );
    CHECK( width == 1920 && height == 358 );
    CHECK( frames->count == 1 );   /* the first picture, shown while paused */

    /* the private interface: the newest frame, scaled */
    OK( IMediaPlayer_QueryInterface( player, &IID_IWineMediaPlayerVideo, (void **)&video ) );
    OK( IWineMediaPlayerVideo_GetFrameInfo( video, &width, &height, &serial ) );
    CHECK( width == 1920 && height == 358 );
    OK( IMediaPlayer_Play( player ) );
    Sleep( 1500 );
    CHECK( frames->count > 20 );   /* 24 frames a second */
    printf( "%ld frames in 1.5 s\n", frames->count );
    OK( IWineMediaPlayerVideo_GetFrameInfo( video, &width, &height, &serial2 ) );
    CHECK( serial2 > serial );
    CHECK( IWineMediaPlayerVideo_CopyFrame( video, pixels, 64 * 4, 64, 12 ) == S_OK );
    for (lit = 0, b = pixels; b < pixels + sizeof(pixels); b += 4) if (b[0] > 24 || b[1] > 24 || b[2] > 24) lit++;
    CHECK( lit > 0 );
    CHECK( pixels[3] == 0xff );
    {
        /* WINE_UWP_TEST_FRAME=file.bmp saves a frame, to look at */
        WCHAR dump[MAX_PATH];
        if (GetEnvironmentVariableW( L"WINE_UWP_TEST_FRAME", dump, MAX_PATH ))
        {
            static BYTE big[480 * 90 * 4];
            BITMAPFILEHEADER fh = { 0x4d42, sizeof(fh) + sizeof(BITMAPINFOHEADER) + sizeof(big), 0, 0, sizeof(fh) + sizeof(BITMAPINFOHEADER) };
            BITMAPINFOHEADER ih = { sizeof(ih), 480, -90, 1, 32 };
            HANDLE file = CreateFileW( dump, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL );
            DWORD written;
            IWineMediaPlayerVideo_CopyFrame( video, big, 480 * 4, 480, 90 );
            WriteFile( file, &fh, sizeof(fh), &written, NULL );
            WriteFile( file, &ih, sizeof(ih), &written, NULL );
            WriteFile( file, big, sizeof(big), &written, NULL );
            CloseHandle( file );
        }
    }

    /* frame server mode: into a Direct3D 11 texture */
    if (SUCCEEDED(D3D11CreateDevice( NULL, D3D_DRIVER_TYPE_HARDWARE, NULL, D3D11_CREATE_DEVICE_BGRA_SUPPORT, NULL, 0,
                                     D3D11_SDK_VERSION, &device, NULL, &context )))
    {
        /* the app's IDirect3DDevice and IDirect3DSurface, from d3d11.dll's interop exports */
        OK( ID3D11Device_QueryInterface( device, &IID_IDXGIDevice, (void **)&dxgi_device ) );
        OK( CreateDirect3D11DeviceFromDXGIDevice( dxgi_device, &inspectable ) );
        OK( IInspectable_QueryInterface( inspectable, &IID_IDirect3DDevice, (void **)&d3d_device ) );
        IInspectable_Release( inspectable );
        OK( IDirect3DDevice_Trim( d3d_device ) );
        OK( IDirect3DDevice_QueryInterface( d3d_device, &IID_IDirect3DDxgiInterfaceAccess, (void **)&access ) );
        OK( IDirect3DDxgiInterfaceAccess_GetInterface( access, &IID_ID3D11Device, (void **)&inspectable ) );
        CHECK( (void *)inspectable == (void *)device );
        IUnknown_Release( (IUnknown *)inspectable );
        IDirect3DDxgiInterfaceAccess_Release( access );
        OK( IDirect3DDevice_QueryInterface( d3d_device, &IID_IClosable, (void **)&closable ) );
        OK( IClosable_Close( closable ) );
        CHECK( IDirect3DDevice_Trim( d3d_device ) == RO_E_CLOSED );
        IClosable_Release( closable );
        IDirect3DDevice_Release( d3d_device );
        IDXGIDevice_Release( dxgi_device );

        OK( ID3D11Device_CreateTexture2D( device, &desc, NULL, &texture ) );
        CHECK( lit_pixels( device, context, texture, 320, 60 ) == 0 );
        OK( ID3D11Texture2D_QueryInterface( texture, &IID_IDXGISurface, (void **)&dxgi_surface ) );
        OK( CreateDirect3D11SurfaceFromDXGISurface( dxgi_surface, &inspectable ) );
        OK( IInspectable_QueryInterface( inspectable, &IID_IDirect3DSurface, (void **)&surface ) );
        IInspectable_Release( inspectable );
        OK( IDirect3DSurface_get_Description( surface, &surface_desc ) );
        CHECK( surface_desc.Width == 320 && surface_desc.Height == 60 );
        CHECK( surface_desc.Format == DirectXPixelFormat_B8G8R8A8UIntNormalized );
        CHECK( surface_desc.MultisampleDescription.Count == 1 );
        OK( IDirect3DSurface_QueryInterface( surface, &IID_IDirect3DDxgiInterfaceAccess, (void **)&access ) );
        OK( IDirect3DDxgiInterfaceAccess_GetInterface( access, &IID_ID3D11Texture2D, (void **)&got_texture ) );
        CHECK( got_texture == texture );
        ID3D11Texture2D_Release( got_texture );
        IDirect3DDxgiInterfaceAccess_Release( access );

        OK( IMediaPlayer5_CopyFrameToVideoSurface( player5, surface ) );
        lit = lit_pixels( device, context, texture, 320, 60 );
        printf( "%u of 19200 pixels lit\n", lit );
        CHECK( lit > 1000 );

        OK( IDirect3DSurface_QueryInterface( surface, &IID_IClosable, (void **)&closable ) );
        OK( IClosable_Close( closable ) );
        CHECK( IDirect3DSurface_get_Description( surface, &surface_desc ) == RO_E_CLOSED );
        CHECK( FAILED(IMediaPlayer5_CopyFrameToVideoSurface( player5, surface )) );
        IClosable_Release( closable );
        IDirect3DSurface_Release( surface );
        IDXGISurface_Release( dxgi_surface );
        ID3D11Texture2D_Release( texture );
        ID3D11DeviceContext_Release( context );
        ID3D11Device_Release( device );
    }
    else printf( "no Direct3D 11 device; skipping CopyFrameToVideoSurface\n" );
    CHECK( wait_handler( ended, 15000 ) );

    /* MediaPlayerElement shows a player it is given */
    element = activate( L"Windows.UI.Xaml.Controls.MediaPlayerElement", &IID_IMediaPlayerElement );
    OK( IMediaPlayerElement_SetMediaPlayer( element, (IInspectable *)player ) );
    OK( IMediaPlayerElement_get_MediaPlayer( element, &got ) );
    CHECK( got == (IInspectable *)player );
    OK( IMediaPlayerElement_put_AreTransportControlsEnabled( element, TRUE ) );
    IMediaPlayerElement_Release( element );

    /* MediaElement plays a link on its own, with routed events on this thread */
    media_element = activate( L"Windows.UI.Xaml.Controls.MediaElement", &IID_IMediaElement );
    OK( IMediaElement_add_MediaOpened( media_element, (void *)element_opened, &token ) );
    OK( IMediaElement_put_Source( media_element, make_uri( url ) ) );
    pump_messages( 3000 );
    CHECK( element_opened->count == 1 );
    OK( IMediaElement_get_CurrentState( media_element, &element_state ) );
    CHECK( element_state == MediaElementState_Playing );   /* AutoPlay is on by default */
    OK( IMediaElement_Stop( media_element ) );
    pump_messages( 200 );
    OK( IMediaElement_get_CurrentState( media_element, &element_state ) );
    CHECK( element_state == MediaElementState_Stopped );
    IMediaElement_Release( media_element );

    IWineMediaPlayerVideo_Release( video );
    IMediaPlaybackSession_Release( session );
    IMediaPlayer5_Release( player5 );
    IMediaPlayer3_Release( player3 );
    IMediaPlayerSource2_Release( player_source );
    IMediaPlayer_Release( player );
}

/* the popup Windows.UI.Composition draws a window's visual tree in */
static HWND composition_popup( HWND owner )
{
    HWND hwnd = NULL;
    while ((hwnd = FindWindowExW( NULL, hwnd, L"WineCompositionTarget", NULL )))
        if (GetWindow( hwnd, GW_OWNER ) == owner) return hwnd;
    return NULL;
}

/* a pixel of what the popup shows (WM_PRINT), at a point of the owner's client area */
static COLORREF composition_pixel( HWND owner, HWND popup, int x, int y )
{
    BITMAPINFO info = {{ sizeof(BITMAPINFOHEADER), 0, 0, 1, 32, BI_RGB }};
    POINT pt = { x, y };
    COLORREF color;
    HBITMAP bitmap;
    RECT rect;
    void *bits;
    HDC dc;

    ClientToScreen( owner, &pt );
    GetWindowRect( popup, &rect );
    info.bmiHeader.biWidth = rect.right - rect.left;
    info.bmiHeader.biHeight = -(rect.bottom - rect.top);
    dc = CreateCompatibleDC( NULL );
    bitmap = CreateDIBSection( dc, &info, DIB_RGB_COLORS, &bits, NULL, 0 );
    SelectObject( dc, bitmap );
    SendMessageW( popup, WM_PRINT, (WPARAM)dc, PRF_CLIENT );
    color = GetPixel( dc, pt.x - rect.left, pt.y - rect.top );
    DeleteDC( dc );
    DeleteObject( bitmap );
    return color;
}

static BOOL is_red( COLORREF c ) { return GetRValue( c ) > 150 && GetGValue( c ) < 60 && GetBValue( c ) < 60; }

static void test_composition( const WCHAR *video_path )
{
    ICompositor *compositor = activate( L"Windows.UI.Composition.Compositor", &IID_ICompositor );
    WNDCLASSW wc = { 0, DefWindowProcW, 0, 0, NULL, NULL, NULL, NULL, NULL, L"uwp_test_composition" };
    struct media_handler *opened = media_handler();
    ICompositorDesktopInterop *interop = NULL;
    IDesktopWindowTarget *desktop_target = NULL;
    IVisualTarget *target = NULL, *view_target = NULL;
    IContainerVisual *root = NULL, *parent = NULL;
    IVisual *root_visual = NULL, *back_visual = NULL, *video_visual = NULL, *got = NULL;
    IVisual2 *back_visual2 = NULL;
    IVisualCollection *children = NULL;
    ISpriteVisual *back = NULL, *video = NULL;
    ICompositionColorBrush *red = NULL;
    ICompositionSurfaceBrush *surface_brush = NULL;
    ICompositionBrush *brush = NULL;
    ICompositionObject *object = NULL;
    ICompositor *got_compositor = NULL;
    IMediaPlayer *player = NULL;
    IMediaPlayer4 *player4 = NULL;
    IMediaPlayerSource2 *player_source = NULL;
    IMediaPlayerSurface *player_surface = NULL;
    ICompositionSurface *surface = NULL;
    IMediaSourceStatics *sources = NULL;
    IMediaSource2 *media = NULL;
    IMediaPlaybackSource *source = NULL;
    Color color = { 255, 220, 0, 0 };   /* A, R, G, B */
    Vector2 size = { 320, 240 }, full = { 1, 1 }, video_size = { 320, 120 };
    Vector3 video_offset = { 0, 60, 0 };
    RECT client, popup_rect;
    POINT origin = { 0, 0 };
    EventRegistrationToken token;
    COLORREF pixels[2][8];
    WCHAR url[MAX_PATH + 16], *p;
    HWND hwnd, popup;
    INT32 count = 0;
    int i, x, changed;

    RegisterClassW( &wc );
    hwnd = CreateWindowExW( 0, wc.lpszClassName, L"composition", WS_POPUP | WS_VISIBLE, 100, 100, 320, 240,
                            NULL, NULL, NULL, NULL );
    SetForegroundWindow( hwnd );
    pump_messages( 300 );

    /* without a core window, the target waits for one */
    OK( ICompositor_CreateTargetForCurrentView( compositor, (void *)&view_target ) );
    if (view_target) view_target->lpVtbl->Release( view_target );

    OK( ICompositor_QueryInterface( compositor, &IID_ICompositorDesktopInterop, (void **)&interop ) );
    OK( ICompositorDesktopInterop_CreateDesktopWindowTarget( interop, hwnd, FALSE, &desktop_target ) );
    OK( IDesktopWindowTarget_QueryInterface( desktop_target, &IID_IVisualTarget, (void **)&target ) );

    /* a container with a red sprite filling it (IVisual2's relative size) */
    OK( ICompositor_CreateContainerVisual( compositor, &root ) );
    OK( IContainerVisual_QueryInterface( root, &IID_IVisual, (void **)&root_visual ) );
    OK( IVisual_put_Size( root_visual, size ) );
    OK( ICompositor_CreateSpriteVisual( compositor, &back ) );
    OK( ISpriteVisual_QueryInterface( back, &IID_IVisual, (void **)&back_visual ) );
    OK( ISpriteVisual_QueryInterface( back, &IID_IVisual2, (void **)&back_visual2 ) );
    OK( IVisual2_put_RelativeSizeAdjustment( back_visual2, full ) );
    OK( ICompositor_CreateColorBrushWithColor( compositor, color, &red ) );
    OK( ICompositionColorBrush_QueryInterface( red, &IID_ICompositionBrush, (void **)&brush ) );
    OK( ISpriteVisual_put_Brush( back, brush ) );
    ICompositionBrush_Release( brush );
    OK( IContainerVisual_get_Children( root, &children ) );
    OK( IVisualCollection_InsertAtTop( children, back_visual ) );
    OK( IVisualCollection_get_Count( children, &count ) );
    CHECK( count == 1 );
    OK( IVisual_get_Parent( back_visual, &parent ) );
    CHECK( parent == root );
    if (parent) IContainerVisual_Release( parent );
    CHECK( IVisualCollection_InsertAtTop( children, root_visual ) == E_INVALIDARG );   /* not inside itself */
    OK( ISpriteVisual_QueryInterface( back, &IID_ICompositionObject, (void **)&object ) );
    OK( ICompositionObject_get_Compositor( object, &got_compositor ) );
    CHECK( got_compositor == compositor );
    ICompositor_Release( got_compositor );
    ICompositionObject_Release( object );
    OK( target->lpVtbl->put_Root( target, root_visual ) );
    OK( target->lpVtbl->get_Root( target, &got ) );
    CHECK( got == root_visual );
    if (got) IVisual_Release( got );

    pump_messages( 400 );
    popup = composition_popup( hwnd );
    CHECK( popup != NULL );
    if (!popup)
    {
        printf( "no composition popup (is the test window in front?)\n" );
        goto done;
    }
    CHECK( IsWindowVisible( popup ) );
    GetClientRect( hwnd, &client );
    ClientToScreen( hwnd, &origin );
    OffsetRect( &client, origin.x, origin.y );
    GetWindowRect( popup, &popup_rect );
    CHECK( EqualRect( &client, &popup_rect ) );
    CHECK( GetWindowLongW( popup, GWL_EXSTYLE ) & WS_EX_TRANSPARENT );
    CHECK( is_red( composition_pixel( hwnd, popup, 160, 120 ) ) );

    if (!video_path) goto done;

    /* MediaPlayer.GetSurface through a CompositionSurfaceBrush, letterboxed into a sprite over the red one */
    sources = factory( L"Windows.Media.Core.MediaSource", &IID_IMediaSourceStatics );
    player = activate( L"Windows.Media.Playback.MediaPlayer", &IID_IMediaPlayer );
    swprintf( url, ARRAY_SIZE(url), L"file:///%s", video_path );
    for (p = url; *p; p++) if (*p == '\\') *p = '/';
    OK( IMediaSourceStatics_CreateFromUri( sources, make_uri( url ), &media ) );
    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayerSource2, (void **)&player_source ) );
    OK( IMediaPlayer_QueryInterface( player, &IID_IMediaPlayer4, (void **)&player4 ) );
    OK( IMediaPlayer_add_MediaOpened( player, (void *)opened, &token ) );
    OK( IMediaPlayer_put_AutoPlay( player, FALSE ) );
    OK( IMediaSource2_QueryInterface( media, &IID_IMediaPlaybackSource, (void **)&source ) );
    OK( IMediaPlayerSource2_put_Source( player_source, source ) );
    CHECK( wait_handler( opened, 10000 ) );
    OK( IMediaPlayer4_GetSurface( player4, compositor, &player_surface ) );
    OK( IMediaPlayerSurface_get_CompositionSurface( player_surface, &surface ) );
    OK( ICompositor_CreateSurfaceBrushWithSurface( compositor, surface, &surface_brush ) );
    OK( ICompositionSurfaceBrush_put_Stretch( surface_brush, CompositionStretch_Uniform ) );
    OK( ICompositionSurfaceBrush_QueryInterface( surface_brush, &IID_ICompositionBrush, (void **)&brush ) );
    OK( ICompositor_CreateSpriteVisual( compositor, &video ) );
    OK( ISpriteVisual_QueryInterface( video, &IID_IVisual, (void **)&video_visual ) );
    OK( IVisual_put_Size( video_visual, video_size ) );
    OK( IVisual_put_Offset( video_visual, video_offset ) );
    OK( ISpriteVisual_put_Brush( video, brush ) );
    ICompositionBrush_Release( brush );
    OK( IVisualCollection_InsertAtTop( children, video_visual ) );
    OK( IMediaPlayer_Play( player ) );

    /* 1920x358 in 320x120: 320x60, rows 90 to 150 of the window */
    for (i = 0; i < 2; i++)
    {
        pump_messages( 700 );
        for (x = 0; x < 8; x++) pixels[i][x] = composition_pixel( hwnd, popup, 20 + x * 40, 120 );
    }
    for (x = changed = 0; x < 8; x++)
    {
        CHECK( !is_red( pixels[1][x] ) );
        if (pixels[0][x] != pixels[1][x]) changed++;
    }
    printf( "video row: %06lx %06lx %06lx %06lx, %d of 8 pixels changed\n", pixels[1][0], pixels[1][2], pixels[1][4],
            pixels[1][6], changed );
    CHECK( changed > 0 );   /* the frames move on */
    CHECK( is_red( composition_pixel( hwnd, popup, 160, 75 ) ) );    /* the sprite's letterbox shows the red under it */
    CHECK( is_red( composition_pixel( hwnd, popup, 160, 20 ) ) );

    /* hiding the video sprite shows the red again */
    OK( IVisual_put_IsVisible( video_visual, FALSE ) );
    pump_messages( 300 );
    CHECK( is_red( composition_pixel( hwnd, popup, 160, 120 ) ) );
    OK( IMediaPlayer_Pause( player ) );

done:
    /* with nothing to draw, the popup goes */
    if (children) OK( IVisualCollection_RemoveAll( children ) );
    OK( IVisualCollection_get_Count( children, &count ) );
    CHECK( count == 0 );
    pump_messages( 300 );
    if (popup) CHECK( !IsWindowVisible( popup ) );
    OK( target->lpVtbl->put_Root( target, NULL ) );

    if (video_visual) IVisual_Release( video_visual );
    if (video) ISpriteVisual_Release( video );
    if (surface_brush) ICompositionSurfaceBrush_Release( surface_brush );
    if (surface) ICompositionSurface_Release( surface );
    if (player_surface) IMediaPlayerSurface_Release( player_surface );
    if (source) IMediaPlaybackSource_Release( source );
    if (media) IMediaSource2_Release( media );
    if (player_source) IMediaPlayerSource2_Release( player_source );
    if (player4) IMediaPlayer4_Release( player4 );
    if (player) IMediaPlayer_Release( player );
    IVisualCollection_Release( children );
    ICompositionColorBrush_Release( red );
    IVisual2_Release( back_visual2 );
    IVisual_Release( back_visual );
    ISpriteVisual_Release( back );
    IVisual_Release( root_visual );
    IContainerVisual_Release( root );
    target->lpVtbl->Release( target );
    IDesktopWindowTarget_Release( desktop_target );
    ICompositorDesktopInterop_Release( interop );
    ICompositor_Release( compositor );
    pump_messages( 200 );
    if (popup) CHECK( !IsWindow( popup ) );   /* gone with its target */
    DestroyWindow( hwnd );
}

/* ---- a delegate for any handler: Invoke( sender, args ), kept for the test to look at ---- */

struct test_handler
{
    const void *const *vtbl;
    LONG ref;
    int calls;
    IInspectable *sender, *args;
    void (*callback)( struct test_handler *handler );
    void *context;
};

static HRESULT WINAPI test_handler_QueryInterface( struct test_handler *iface, REFIID iid, void **out )
{
    *out = iface;   /* any delegate IID */
    InterlockedIncrement( &iface->ref );
    return S_OK;
}
static ULONG WINAPI test_handler_AddRef( struct test_handler *iface ) { return InterlockedIncrement( &iface->ref ); }
static ULONG WINAPI test_handler_Release( struct test_handler *iface ) { return InterlockedDecrement( &iface->ref ); }
static HRESULT WINAPI test_handler_Invoke( struct test_handler *iface, IInspectable *sender, IInspectable *args )
{
    iface->calls++;
    if (iface->args) IInspectable_Release( iface->args );
    if ((iface->args = args)) IInspectable_AddRef( args );
    iface->sender = sender;
    if (iface->callback) iface->callback( iface );
    return S_OK;
}
static const void *const test_handler_vtbl[] = { test_handler_QueryInterface, test_handler_AddRef, test_handler_Release, test_handler_Invoke };

static void test_handler_init( struct test_handler *handler )
{
    memset( handler, 0, sizeof(*handler) );
    handler->vtbl = test_handler_vtbl;
    handler->ref = 1;
}

/* a DataProviderHandler: Invoke( request ) */
static HRESULT WINAPI provider_Invoke( struct test_handler *iface, IDataProviderRequest *request )
{
    HSTRING format = NULL;
    IInspectable *value;
    IPropertyValueStatics *statics;
    IDataProviderDeferral *deferral;

    iface->calls++;
    IDataProviderRequest_get_FormatId( request, &format );
    if (!wcscmp( raw( format ), L"Custom" ) &&
        SUCCEEDED(RoGetActivationFactory( hs( L"Windows.Foundation.PropertyValue" ), &IID_IPropertyValueStatics, (void **)&statics )))
    {
        IDataProviderRequest_GetDeferral( request, &deferral );
        IPropertyValueStatics_CreateString( statics, hs( L"provided" ), &value );
        IDataProviderRequest_SetData( request, value );
        IInspectable_Release( value );
        IDataProviderDeferral_Complete( deferral );
        IDataProviderDeferral_Release( deferral );
        IPropertyValueStatics_Release( statics );
    }
    WindowsDeleteString( format );
    return S_OK;
}
static const void *const provider_vtbl[] = { test_handler_QueryInterface, test_handler_AddRef, test_handler_Release, provider_Invoke };

/* DataPackage: formats, a provider, properties, the view, OperationCompleted and Clipboard.SetContent */
static void test_data_package(void)
{
    IDataPackage *package = activate( L"Windows.ApplicationModel.DataTransfer.DataPackage", &IID_IDataPackage );
    IAsyncOperation_HSTRING *text_op;
    IAsyncOperation_IInspectable *data_op;
    IDataPackagePropertySet *props;
    IDataPackagePropertySetView *props_view;
    IDataPackageView *view;
    IVectorView_HSTRING *formats;
    IVector_HSTRING *file_types;
    IClipboardStatics *clipboard;
    IPropertyValue *pv;
    IInspectable *data;
    struct test_handler completed, provider;
    EventRegistrationToken token;
    DataPackageOperation op;
    HSTRING str = NULL;
    boolean found;
    UINT32 size;
    HANDLE mem;

    OK( IDataPackage_SetText( package, hs( L"hello" ) ) );
    OK( IDataPackage_SetHtmlFormat( package, hs( L"<b>hi</b>" ) ) );
    test_handler_init( &provider );
    provider.vtbl = provider_vtbl;
    OK( IDataPackage_SetDataProvider( package, hs( L"Custom" ), (IDataProviderHandler *)&provider ) );
    OK( IDataPackage_get_Properties( package, &props ) );
    OK( IDataPackagePropertySet_put_Title( props, hs( L"A title" ) ) );
    OK( IDataPackagePropertySet_get_FileTypes( props, &file_types ) );
    OK( IVector_HSTRING_Append( file_types, hs( L".txt" ) ) );
    IVector_HSTRING_Release( file_types );
    IDataPackagePropertySet_Release( props );
    OK( IDataPackage_put_RequestedOperation( package, DataPackageOperation_Move ) );

    OK( IDataPackage_GetView( package, &view ) );
    OK( IDataPackageView_get_AvailableFormats( view, &formats ) );
    OK( IVectorView_HSTRING_get_Size( formats, &size ) );
    CHECK( size == 3 );
    IVectorView_HSTRING_Release( formats );
    OK( IDataPackageView_Contains( view, hs( L"HTML Format" ), &found ) );
    CHECK( found );
    OK( IDataPackageView_Contains( view, hs( L"Bitmap" ), &found ) );
    CHECK( !found );
    OK( IDataPackageView_get_RequestedOperation( view, &op ) );
    CHECK( op == DataPackageOperation_Move );
    OK( IDataPackageView_GetTextAsync( view, &text_op ) );
    OK( IAsyncOperation_HSTRING_GetResults( text_op, &str ) );
    CHECK( str && !wcscmp( raw( str ), L"hello" ) );
    IAsyncOperation_HSTRING_Release( text_op );
    OK( IDataPackageView_GetDataAsync( view, hs( L"Custom" ), &data_op ) );
    OK( IAsyncOperation_IInspectable_GetResults( data_op, &data ) );
    CHECK( provider.calls == 1 );
    CHECK( data && SUCCEEDED(IInspectable_QueryInterface( data, &IID_IPropertyValue, (void **)&pv )) );
    if (data && pv)
    {
        OK( IPropertyValue_GetString( pv, &str ) );
        CHECK( !wcscmp( raw( str ), L"provided" ) );
        IPropertyValue_Release( pv );
        IInspectable_Release( data );
    }
    IAsyncOperation_IInspectable_Release( data_op );
    OK( IDataPackageView_get_Properties( view, &props_view ) );
    OK( IDataPackagePropertySetView_get_Title( props_view, &str ) );
    CHECK( !wcscmp( raw( str ), L"A title" ) );
    IDataPackagePropertySetView_Release( props_view );

    test_handler_init( &completed );
    OK( IDataPackage_add_OperationCompleted( package, (void *)&completed, &token ) );
    OK( IDataPackageView_ReportOperationCompleted( view, DataPackageOperation_Copy ) );
    CHECK( completed.calls == 1 );
    if (completed.args)
    {
        IOperationCompletedEventArgs *args;
        OK( IInspectable_QueryInterface( completed.args, &IID_IOperationCompletedEventArgs, (void **)&args ) );
        OK( IOperationCompletedEventArgs_get_Operation( args, &op ) );
        CHECK( op == DataPackageOperation_Copy );
        IOperationCompletedEventArgs_Release( args );
    }
    IDataPackageView_Release( view );

    OK( RoGetActivationFactory( hs( L"Windows.ApplicationModel.DataTransfer.Clipboard" ), &IID_IClipboardStatics, (void **)&clipboard ) );
    OK( IClipboardStatics_SetContent( clipboard, package ) );
    CHECK( OpenClipboard( NULL ) );
    mem = GetClipboardData( CF_UNICODETEXT );
    CHECK( mem && !wcscmp( GlobalLock( mem ), L"hello" ) );
    if (mem) GlobalUnlock( mem );
    CloseClipboard();
    IClipboardStatics_Release( clipboard );
    IDataPackage_Release( package );
}

/* UIElement: ManipulationMode and AllowDrop are kept, AddHandler takes a routed event, StartBringIntoView raises
 * BringIntoViewRequested with the element */
static void test_element_events(void)
{
    static const GUID IID_IBringIntoViewRequestedEventArgs_ = {0x0e629ec4,0x2206,0x4c8b,{0x94,0xae,0xbd,0xb6,0x6a,0x4e,0xbf,0xd1}};
    IUIElement *element = activate( L"Windows.UI.Xaml.Controls.Button", &IID_IUIElement );
    IUIElementStatics *statics;
    IUIElement5 *element5;
    IUIElement8 *element8;
    IRoutedEvent *event;
    __x_ABI_CWindows_CUI_CXaml_CInput_CManipulationModes mode;
    struct test_handler key, bring;
    EventRegistrationToken token;
    IInspectable *target;
    boolean allow;

    OK( IUIElement_put_ManipulationMode( element, 1 | 64 ) );
    OK( IUIElement_get_ManipulationMode( element, &mode ) );
    CHECK( mode == (1 | 64) );
    OK( IUIElement_put_AllowDrop( element, TRUE ) );
    OK( IUIElement_get_AllowDrop( element, &allow ) );
    CHECK( allow );

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.UIElement" ), &IID_IUIElementStatics, (void **)&statics ) );
    OK( IUIElementStatics_get_KeyDownEvent( statics, &event ) );
    CHECK( event != NULL );
    test_handler_init( &key );
    OK( IUIElement_AddHandler( element, event, (IInspectable *)&key, TRUE ) );
    CHECK( key.ref == 2 );
    OK( IUIElement_RemoveHandler( element, event, (IInspectable *)&key ) );
    CHECK( key.ref == 1 );
    IUIElementStatics_Release( statics );

    OK( IUIElement_QueryInterface( element, &IID_IUIElement8, (void **)&element8 ) );
    test_handler_init( &bring );
    OK( IUIElement8_add_BringIntoViewRequested( element8, (void *)&bring, &token ) );
    OK( IUIElement_QueryInterface( element, &IID_IUIElement5, (void **)&element5 ) );
    OK( IUIElement5_StartBringIntoView( element5 ) );
    CHECK( bring.calls == 1 );
    if (bring.args)
    {
        IBringIntoViewRequestedEventArgs *args;
        OK( IInspectable_QueryInterface( bring.args, &IID_IBringIntoViewRequestedEventArgs_, (void **)&args ) );
        OK( IBringIntoViewRequestedEventArgs_get_TargetElement( args, (IUIElement **)&target ) );
        CHECK( target != NULL );
        if (target) IInspectable_Release( target );
        IBringIntoViewRequestedEventArgs_Release( args );
    }
    OK( IUIElement8_remove_BringIntoViewRequested( element8, token ) );
    IUIElement5_Release( element5 );
    IUIElement8_Release( element8 );
    IUIElement_Release( element );
}

/* theme transitions: TransitionCollection, EntranceThemeTransition's defaults, an element's collections, and markup */
static void test_theme_transitions(void)
{
    static const GUID IID_IEntranceThemeTransition_ = {0x07698c09,0xa8e3,0x419a,{0xa0,0x1d,0x74,0x10,0xa0,0xae,0x8e,0xc8}};
    static const GUID IID_ITransition_ = {0x3c677c7c,0x01d0,0x4dce,{0xb3,0x33,0x97,0x6f,0x93,0x31,0x2b,0x08}};
    typedef HRESULT (WINAPI *get_double_fn)( void *iface, DOUBLE *value );
    typedef HRESULT (WINAPI *put_double_fn)( void *iface, DOUBLE value );
    typedef HRESULT (WINAPI *get_bool_fn)( void *iface, boolean *value );
    __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition *collection, *got;
    IXamlReaderStatics *reader;
    IInspectable *entrance, *transition, *loaded;
    IPanel *panel;
    UINT32 size = 0;
    DOUBLE d = 0;
    boolean b = FALSE;
    HSTRING name;

    collection = activate( L"Windows.UI.Xaml.Media.Animation.TransitionCollection",
                           &IID___FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition );
    OK( IInspectable_GetRuntimeClassName( (IInspectable *)collection, &name ) );
    CHECK( !wcscmp( raw( name ), L"Windows.UI.Xaml.Media.Animation.TransitionCollection" ) );
    entrance = activate( L"Windows.UI.Xaml.Media.Animation.EntranceThemeTransition", &IID_IEntranceThemeTransition_ );
    OK( ((get_double_fn)(*(void ***)entrance)[6])( entrance, &d ) );
    CHECK( d == 40.0 );
    OK( ((get_bool_fn)(*(void ***)entrance)[10])( entrance, &b ) );
    CHECK( b );
    OK( ((put_double_fn)(*(void ***)entrance)[9])( entrance, 25.0 ) );
    OK( ((get_double_fn)(*(void ***)entrance)[8])( entrance, &d ) );
    CHECK( d == 25.0 );
    OK( IInspectable_QueryInterface( entrance, &IID_ITransition_, (void **)&transition ) );
    OK( __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_Append( collection, (void *)transition ) );
    OK( __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_get_Size( collection, &size ) );
    CHECK( size == 1 );
    IInspectable_Release( transition );
    IInspectable_Release( entrance );

    panel = activate( L"Windows.UI.Xaml.Controls.Grid", &IID_IPanel );
    OK( IPanel_get_ChildrenTransitions( panel, &got ) );
    CHECK( got == NULL );
    OK( IPanel_put_ChildrenTransitions( panel, collection ) );
    OK( IPanel_get_ChildrenTransitions( panel, &got ) );
    CHECK( got == collection );
    if (got) __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_Release( got );
    IPanel_Release( panel );
    __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_Release( collection );

    /* in markup */
    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs(
        L"<StackPanel xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
        L"<StackPanel.ChildrenTransitions><TransitionCollection>"
        L"<EntranceThemeTransition FromVerticalOffset=\"60\" IsStaggeringEnabled=\"False\"/>"
        L"<ContentThemeTransition/></TransitionCollection></StackPanel.ChildrenTransitions>"
        L"<TextBlock Text=\"hello\"/></StackPanel>" ), &loaded ) );
    if (loaded)
    {
        OK( IInspectable_QueryInterface( loaded, &IID_IPanel, (void **)&panel ) );
        OK( IPanel_get_ChildrenTransitions( panel, &got ) );
        CHECK( got != NULL );
        if (got)
        {
            OK( __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_get_Size( got, &size ) );
            CHECK( size == 2 );
            OK( __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_GetAt( got, 0, (void *)&transition ) );
            if (transition)
            {
                OK( IInspectable_QueryInterface( transition, &IID_IEntranceThemeTransition_, (void **)&entrance ) );
                OK( ((get_double_fn)(*(void ***)entrance)[8])( entrance, &d ) );
                CHECK( d == 60.0 );
                OK( ((get_bool_fn)(*(void ***)entrance)[10])( entrance, &b ) );
                CHECK( !b );
                IInspectable_Release( entrance );
                IInspectable_Release( transition );
            }
            __FIVector_1_Windows__CUI__CXaml__CMedia__CAnimation__CTransition_Release( got );
        }
        IPanel_Release( panel );
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
}

/* ProgressRing: IsActive in code and in markup */
static void test_progress_ring(void)
{
    static const GUID IID_IProgressRing_ = {0x6da5e49e,0x6e9d,0x425c,{0xbd,0x7c,0x02,0x17,0x3e,0x39,0x76,0x3f}};
    typedef HRESULT (WINAPI *get_bool_fn)( void *iface, boolean *value );
    typedef HRESULT (WINAPI *put_bool_fn)( void *iface, boolean value );
    IXamlReaderStatics *reader;
    IInspectable *ring, *loaded;
    boolean b = TRUE;

    ring = activate( L"Windows.UI.Xaml.Controls.ProgressRing", &IID_IProgressRing_ );
    OK( ((get_bool_fn)(*(void ***)ring)[6])( ring, &b ) );
    CHECK( !b );
    OK( ((put_bool_fn)(*(void ***)ring)[7])( ring, TRUE ) );
    OK( ((get_bool_fn)(*(void ***)ring)[6])( ring, &b ) );
    CHECK( b );
    IInspectable_Release( ring );

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs( L"<ProgressRing xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                                             L"IsActive=\"True\"/>" ), &loaded ) );
    if (loaded)
    {
        b = FALSE;
        OK( IInspectable_QueryInterface( loaded, &IID_IProgressRing_, (void **)&ring ) );
        OK( ((get_bool_fn)(*(void ***)ring)[6])( ring, &b ) );
        CHECK( b );
        IInspectable_Release( ring );
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
}

/* TransformGroup (its children composed in order) and SkewTransform, from markup */
static void test_transform_group(void)
{
    static const GUID IID_ITransformGroup_ = {0x63418ccc,0x8d2d,0x4737,{0xb9,0x51,0x2a,0xfc,0xe1,0xdd,0xc4,0xc4}};
    static const GUID IID_ISkewTransform_ = {0x4e8a3b15,0x7a0f,0x4617,{0x9e,0x98,0x1e,0x65,0xbd,0xc9,0x21,0x15}};
    typedef HRESULT (WINAPI *get_matrix_fn)( void *iface, Matrix *value );
    typedef HRESULT (WINAPI *get_double_fn)( void *iface, DOUBLE *value );
    IXamlReaderStatics *reader;
    IInspectable *loaded, *group, *skew;
    Matrix m = {0};
    DOUBLE d = 0;

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs( L"<TransformGroup xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                                             L"<ScaleTransform ScaleX=\"2\" ScaleY=\"3\"/><TranslateTransform X=\"10\" Y=\"20\"/>"
                                             L"</TransformGroup>" ), &loaded ) );
    if (loaded)
    {
        OK( IInspectable_QueryInterface( loaded, &IID_ITransformGroup_, (void **)&group ) );
        OK( ((get_matrix_fn)(*(void ***)group)[8])( group, &m ) );
        CHECK( m.M11 == 2 && m.M22 == 3 && m.OffsetX == 10 && m.OffsetY == 20 );
        IInspectable_Release( group );
        IInspectable_Release( loaded );
    }
    OK( IXamlReaderStatics_Load( reader, hs( L"<SkewTransform xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                                             L"AngleX=\"30\" CenterY=\"5\"/>" ), &loaded ) );
    if (loaded)
    {
        OK( IInspectable_QueryInterface( loaded, &IID_ISkewTransform_, (void **)&skew ) );
        OK( ((get_double_fn)(*(void ***)skew)[10])( skew, &d ) );
        CHECK( d == 30 );
        IInspectable_Release( skew );
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
}

static void test_transitions(void)
{
    static const WCHAR *names[] =
    {
        L"Windows.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo",
        L"Windows.UI.Xaml.Media.Animation.DrillInNavigationTransitionInfo",
        L"Windows.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo",
        L"Windows.UI.Xaml.Media.Animation.CommonNavigationTransitionInfo",
        L"Windows.UI.Xaml.Media.Animation.ContinuumNavigationTransitionInfo",
    };
    ISlideNavigationTransitionInfo2 *slide;
    INavigationTransitionInfo *info;
    SlideNavigationTransitionEffect effect;
    HSTRING name = NULL;
    UINT i;

    for (i = 0; i < ARRAY_SIZE(names); i++)
    {
        info = activate( names[i], &IID_INavigationTransitionInfo );
        OK( INavigationTransitionInfo_GetRuntimeClassName( info, &name ) );
        CHECK( !wcscmp( raw( name ), names[i] ) );
        INavigationTransitionInfo_Release( info );
    }
    slide = activate( L"Windows.UI.Xaml.Media.Animation.SlideNavigationTransitionInfo", &IID_ISlideNavigationTransitionInfo2 );
    OK( ISlideNavigationTransitionInfo2_put_Effect( slide, SlideNavigationTransitionEffect_FromRight ) );
    OK( ISlideNavigationTransitionInfo2_get_Effect( slide, &effect ) );
    CHECK( effect == SlideNavigationTransitionEffect_FromRight );
    OK( ISlideNavigationTransitionInfo2_QueryInterface( slide, &IID_INavigationTransitionInfo, (void **)&info ) );
    ISlideNavigationTransitionInfo2_Release( slide );
}

static void test_scheduled_toasts(void)
{
    IScheduledToastNotificationFactory *toasts = factory( L"Windows.UI.Notifications.ScheduledToastNotification",
                                                          &IID_IScheduledToastNotificationFactory );
    IToastNotificationManagerStatics *manager = factory( L"Windows.UI.Notifications.ToastNotificationManager",
                                                         &IID_IToastNotificationManagerStatics );
    IXmlDocument *xml = activate( L"Windows.Data.Xml.Dom.XmlDocument", &IID_IXmlDocument );
    IVectorView_ScheduledToastNotification *list = NULL;
    IScheduledToastNotification *toast = NULL, *recurring = NULL, *got = NULL;
    IToastNotifier *notifier = NULL;
    IReference_TimeSpan *snooze = NULL;
    DateTime time = { 133000000000000000LL }, when;
    TimeSpan interval = { 3000000000LL };   /* five minutes */
    UINT32 size = 99;

    OK( IScheduledToastNotificationFactory_CreateScheduledToastNotification( toasts, xml, time, &toast ) );
    OK( IScheduledToastNotification_get_DeliveryTime( toast, &when ) );
    CHECK( when.UniversalTime == time.UniversalTime );
    OK( IScheduledToastNotification_put_Id( toast, hs( L"energy" ) ) );
    CHECK( IScheduledToastNotification_put_Id( toast, hs( L"seventeen chars.." ) ) == E_INVALIDARG );
    OK( IScheduledToastNotification_get_SnoozeInterval( toast, &snooze ) );
    CHECK( !snooze );
    OK( IScheduledToastNotificationFactory_CreateScheduledToastNotificationRecurring( toasts, xml, time, interval, 3, &recurring ) );
    OK( IScheduledToastNotification_get_SnoozeInterval( recurring, &snooze ) );
    CHECK( snooze != NULL );
    interval.Duration = 10;
    CHECK( IScheduledToastNotificationFactory_CreateScheduledToastNotificationRecurring( toasts, xml, time, interval, 3, &got ) == E_INVALIDARG );
    CHECK( IScheduledToastNotificationFactory_CreateScheduledToastNotification( toasts, NULL, time, &got ) == E_INVALIDARG );

    OK( IToastNotificationManagerStatics_CreateToastNotifier( manager, &notifier ) );
    OK( IToastNotifier_AddToSchedule( notifier, toast ) );
    OK( IToastNotifier_AddToSchedule( notifier, recurring ) );
    OK( IToastNotifier_GetScheduledToastNotifications( notifier, &list ) );
    OK( IVectorView_ScheduledToastNotification_get_Size( list, &size ) );
    CHECK( size == 2 );
    OK( IVectorView_ScheduledToastNotification_GetAt( list, 0, &got ) );
    CHECK( got == toast );
    OK( IToastNotifier_RemoveFromSchedule( notifier, toast ) );
    OK( IToastNotifier_GetScheduledToastNotifications( notifier, &list ) );
    OK( IVectorView_ScheduledToastNotification_get_Size( list, &size ) );
    CHECK( size == 1 );
    OK( IToastNotifier_RemoveFromSchedule( notifier, recurring ) );
}

/* a 2x2 PNG made with WIC: red, green / blue, transparent */
static const WCHAR *write_png( const WCHAR *dir )
{
    static WCHAR path[MAX_PATH];
    static const BYTE pixels[16] = { 0,0,255,255, 0,255,0,255, 255,0,0,255, 0,0,0,0 };
    IWICImagingFactory *wic = NULL;
    IWICStream *stream = NULL;
    IWICBitmapEncoder *encoder = NULL;
    IWICBitmapFrameEncode *frame = NULL;
    WICPixelFormatGUID format = GUID_WICPixelFormat32bppBGRA;

    swprintf( path, MAX_PATH, L"%s\\tiny.png", dir );
    CoCreateInstance( &CLSID_WICImagingFactory, NULL, CLSCTX_INPROC_SERVER, &IID_IWICImagingFactory, (void **)&wic );
    IWICImagingFactory_CreateStream( wic, &stream );
    IWICStream_InitializeFromFilename( stream, path, GENERIC_WRITE );
    IWICImagingFactory_CreateEncoder( wic, &GUID_ContainerFormatPng, NULL, &encoder );
    IWICBitmapEncoder_Initialize( encoder, (IStream *)stream, WICBitmapEncoderNoCache );
    IWICBitmapEncoder_CreateNewFrame( encoder, &frame, NULL );
    IWICBitmapFrameEncode_Initialize( frame, NULL );
    IWICBitmapFrameEncode_SetSize( frame, 2, 2 );
    IWICBitmapFrameEncode_SetPixelFormat( frame, &format );
    OK( IWICBitmapFrameEncode_WritePixels( frame, 2, 8, sizeof(pixels), (BYTE *)pixels ) );
    IWICBitmapFrameEncode_Commit( frame );
    OK( IWICBitmapEncoder_Commit( encoder ) );
    IWICBitmapFrameEncode_Release( frame );
    IWICBitmapEncoder_Release( encoder );
    IWICStream_Release( stream );
    IWICImagingFactory_Release( wic );
    return path;
}

static IRandomAccessStream *open_file_stream( const WCHAR *path )
{
    IAsyncOperation_IRandomAccessStream *op = NULL;
    IRandomAccessStream *stream = NULL;
    IStorageFile *file = NULL;

    OK( file_from_path( path, NULL ) );
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    OK( IStorageFile_OpenAsync( file, FileAccessMode_Read, &op ) );
    OK( wait_async( op ) );
    OK( IAsyncOperation_IRandomAccessStream_GetResults( op, &stream ) );
    return stream;
}

/* Windows.Graphics.Imaging: BitmapDecoder, BitmapFrame, PixelDataProvider and SoftwareBitmap (imaging.c) have no
 * headers in Wine; their methods are called by vtable index, in metadata order */
#define VCALL( obj, index, type, ... ) ((type)(*(void ***)(obj))[index])( (obj), __VA_ARGS__ )
typedef HRESULT (WINAPI *get_ptr_fn)( void *, void ** );
typedef HRESULT (WINAPI *get_uint_fn)( void *, UINT32 * );
static const GUID IID_IBitmapDecoderStatics_t = {0x438ccb26,0xbcef,0x4e95,{0xba,0xd6,0x23,0xa8,0x22,0xe5,0x8d,0x01}};
static const GUID IID_IBitmapFrame_t = {0x72a49a1c,0x8081,0x438d,{0x91,0xbc,0x94,0xec,0xfc,0x81,0x85,0xc6}};
static const GUID IID_IBitmapFrameWithSoftwareBitmap_t = {0xfe287c9a,0x420c,0x4963,{0x87,0xad,0x69,0x14,0x36,0xe0,0x83,0x83}};
static const GUID IID_IBitmapEncoderStatics_t = {0xa74356a7,0xa4e4,0x4eb9,{0x8e,0x40,0x56,0x4d,0xe7,0xe1,0xcc,0xb2}};
static const GUID IID_IMemoryBufferByteAccess_t = {0x5b0d3235,0x4dba,0x4d44,{0x86,0x5e,0x8f,0x1d,0x0e,0x4f,0xd0,0x4d}};

/* an operation's result */
static void *op_result( void *op )
{
    void *result = NULL;
    if (!op || FAILED(wait_async( op ))) return NULL;
    VCALL( op, 8, get_ptr_fn, &result );
    return result;
}

/* a bitmap's first bytes, through LockBuffer and IMemoryBufferByteAccess */
static BYTE *bitmap_bytes( ISoftwareBitmap *bitmap, UINT32 *capacity, BitmapPlaneDescription *plane )
{
    IMemoryBufferReference *reference = NULL;
    IMemoryBuffer *memory = NULL;
    IBitmapBuffer *buffer = NULL;
    void *access = NULL;
    BYTE *bytes = NULL;

    *capacity = 0;
    if (FAILED(ISoftwareBitmap_LockBuffer( bitmap, BitmapBufferAccessMode_ReadWrite, &buffer ))) return NULL;
    if (plane) IBitmapBuffer_GetPlaneDescription( buffer, 0, plane );
    IBitmapBuffer_QueryInterface( buffer, &IID_IMemoryBuffer, (void **)&memory );
    if (memory) IMemoryBuffer_CreateReference( memory, &reference );
    if (reference) IMemoryBufferReference_QueryInterface( reference, &IID_IMemoryBufferByteAccess_t, &access );
    if (access) ((HRESULT (WINAPI *)(void *, BYTE **, UINT32 *))(*(void ***)access)[3])( access, &bytes, capacity );
    return bytes;   /* the references are kept: the test is short */
}

static void test_imaging( const WCHAR *dir )
{
    ISoftwareBitmapFactory *bitmaps = factory( L"Windows.Graphics.Imaging.SoftwareBitmap", &IID_ISoftwareBitmapFactory );
    ISoftwareBitmapStatics *bitmap_statics = factory( L"Windows.Graphics.Imaging.SoftwareBitmap", &IID_ISoftwareBitmapStatics );
    void *decoders = factory( L"Windows.Graphics.Imaging.BitmapDecoder", &IID_IBitmapDecoderStatics_t );
    void *encoders = factory( L"Windows.Graphics.Imaging.BitmapEncoder", &IID_IBitmapEncoderStatics_t );
    void *op = NULL, *decoder, *frame = NULL, *with_bitmap = NULL, *pixel_data, *encoder, *action = NULL, *info;
    ISoftwareBitmap *bitmap, *converted = NULL, *view = NULL, *created = NULL;
    const WCHAR *png = write_png( dir );
    WCHAR copy[MAX_PATH];
    BitmapPlaneDescription plane = {0};
    UINT32 count = 0, width = 0, height = 0, size = 0, capacity;
    INT32 format = 0, alpha = 0, w = 0;
    IBitmapBuffer *buffer = NULL;
    boolean read_only = FALSE;
    HSTRING name = NULL;
    GUID id = {0};
    BYTE *bytes = NULL;

    OK( VCALL( decoders, 8, HRESULT (WINAPI *)(void *, GUID *), &id ) );   /* PngDecoderId: WIC's decoder */
    CHECK( IsEqualGUID( &id, &CLSID_WICPngDecoder2 ) );
    OK( VCALL( decoders, 14, HRESULT (WINAPI *)(void *, IRandomAccessStream *, void **), open_file_stream( png ), &op ) );
    decoder = op_result( op );
    CHECK( decoder != NULL );
    if (!decoder) return;
    OK( VCALL( decoder, 8, get_uint_fn, &count ) );   /* FrameCount */
    CHECK( count == 1 );
    OK( VCALL( decoder, 7, get_ptr_fn, &info ) );   /* DecoderInformation */
    OK( VCALL( info, 6, HRESULT (WINAPI *)(void *, GUID *), &id ) );
    CHECK( IsEqualGUID( &id, &CLSID_WICPngDecoder2 ) );
    OK( VCALL( info, 8, HRESULT (WINAPI *)(void *, HSTRING *), &name ) );
    CHECK( name && WindowsGetStringLen( name ) > 0 );

    /* the decoder is its first frame */
    OK( IUnknown_QueryInterface( (IUnknown *)decoder, &IID_IBitmapFrame_t, &frame ) );
    OK( VCALL( frame, 12, get_uint_fn, &width ) );
    OK( VCALL( frame, 13, get_uint_fn, &height ) );
    CHECK( width == 2 && height == 2 );
    OK( VCALL( frame, 8, HRESULT (WINAPI *)(void *, INT32 *), &format ) );
    OK( VCALL( frame, 9, HRESULT (WINAPI *)(void *, INT32 *), &alpha ) );
    CHECK( format == BitmapPixelFormat_Bgra8 && alpha == BitmapAlphaMode_Straight );
    OK( VCALL( frame, 16, get_ptr_fn, &op ) );   /* GetPixelDataAsync */
    pixel_data = op_result( op );
    CHECK( pixel_data != NULL );
    if (pixel_data)
    {
        OK( VCALL( pixel_data, 6, HRESULT (WINAPI *)(void *, UINT32 *, BYTE **), &size, &bytes ) );
        CHECK( size == 16 );
        CHECK( bytes && bytes[2] == 255 && bytes[3] == 255 && bytes[5] == 255 && bytes[8] == 255 && bytes[15] == 0 );
        CHECK( VCALL( pixel_data, 6, HRESULT (WINAPI *)(void *, UINT32 *, BYTE **), &size, &bytes ) != S_OK );
    }
    /* BitmapProperties: GetPropertiesAsync needs the names */
    OK( VCALL( frame, 7, get_ptr_fn, &info ) );
    CHECK( VCALL( info, 6, HRESULT (WINAPI *)(void *, void *, void **), NULL, &op ) == E_INVALIDARG );
    /* BitmapPropertySet: a map of BitmapTypedValues */
    {
        static const GUID IID_IMap_typed = {0x2c70ef8d,0x5d4c,0x5185,{0x8d,0xb7,0xfe,0xd8,0x77,0x28,0x16,0x5d}};
        static const GUID IID_IIterable_typed = {0x05f9430c,0x2f22,0x5638,{0xaa,0x89,0x8c,0x9a,0xbc,0xd5,0x4f,0xf9}};
        static const GUID IID_IBitmapTypedValueFactory_t = {0x92dbb599,0xce13,0x46bb,{0x95,0x45,0xcb,0x3a,0x3f,0x63,0xeb,0x8b}};
        IPropertyValueStatics *values = factory( L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics );
        void *typed_values = factory( L"Windows.Graphics.Imaging.BitmapTypedValue", &IID_IBitmapTypedValueFactory_t );
        void *set = activate( L"Windows.Graphics.Imaging.BitmapPropertySet", &IID_IMap_typed );
        void *iterable = NULL, *iterator = NULL, *pair = NULL, *typed = NULL, *got = NULL;
        IInspectable *boxed = NULL;
        boolean replaced = TRUE, has = FALSE;
        HSTRING key = NULL;

        OK( IPropertyValueStatics_CreateUInt16( values, 6, &boxed ) );
        OK( VCALL( typed_values, 6, HRESULT (WINAPI *)(void *, IInspectable *, INT32, void **), boxed,
                   PropertyType_UInt16, &typed ) );
        OK( VCALL( set, 10, HRESULT (WINAPI *)(void *, HSTRING, void *, boolean *), hs( L"System.Photo.Orientation" ),
                   typed, &replaced ) );   /* Insert */
        CHECK( !replaced );
        OK( VCALL( set, 7, get_uint_fn, &count ) );
        CHECK( count == 1 );
        OK( VCALL( set, 6, HRESULT (WINAPI *)(void *, HSTRING, void **), hs( L"System.Photo.Orientation" ), &got ) );
        CHECK( got == typed );
        CHECK( VCALL( set, 6, HRESULT (WINAPI *)(void *, HSTRING, void **), hs( L"Nope" ), &got ) == E_BOUNDS );
        OK( IUnknown_QueryInterface( (IUnknown *)set, &IID_IIterable_typed, &iterable ) );
        OK( VCALL( iterable, 6, get_ptr_fn, &iterator ) );
        OK( VCALL( iterator, 7, HRESULT (WINAPI *)(void *, boolean *), &has ) );
        CHECK( has );
        OK( VCALL( iterator, 6, get_ptr_fn, &pair ) );
        OK( VCALL( pair, 6, HRESULT (WINAPI *)(void *, HSTRING *), &key ) );
        CHECK( key && !wcscmp( raw( key ), L"System.Photo.Orientation" ) );
    }
    /* another frame object */
    OK( VCALL( decoder, 10, HRESULT (WINAPI *)(void *, UINT32, void **), 0, &op ) );
    CHECK( op_result( op ) != NULL );
    OK( VCALL( decoder, 10, HRESULT (WINAPI *)(void *, UINT32, void **), 1, &op ) );
    CHECK( op && FAILED(wait_async( op )) );

    /* a SoftwareBitmap of the frame, and its pixels through the bitmap buffer */
    OK( IUnknown_QueryInterface( (IUnknown *)decoder, &IID_IBitmapFrameWithSoftwareBitmap_t, &with_bitmap ) );
    OK( VCALL( with_bitmap, 6, get_ptr_fn, &op ) );
    bitmap = op_result( op );
    CHECK( bitmap != NULL );
    if (!bitmap) return;
    OK( ISoftwareBitmap_get_PixelWidth( bitmap, &w ) );
    CHECK( w == 2 );
    bytes = bitmap_bytes( bitmap, &capacity, &plane );
    CHECK( capacity == 16 && plane.Stride == 8 && plane.Width == 2 && plane.Height == 2 );
    CHECK( bytes && bytes[2] == 255 && bytes[5] == 255 );

    /* conversions: Nv12 and back keeps the colours roughly, premultiplied alpha clears the transparent pixel */
    OK( ISoftwareBitmapStatics_Convert( bitmap_statics, bitmap, BitmapPixelFormat_Nv12, &converted ) );
    CHECK( converted && bitmap_bytes( converted, &capacity, &plane ) && capacity == 2 * 2 + 2 && plane.Stride == 2 );
    OK( ISoftwareBitmapStatics_Convert( bitmap_statics, converted, BitmapPixelFormat_Bgra8, &created ) );
    bytes = created ? bitmap_bytes( created, &capacity, NULL ) : NULL;
    CHECK( bytes && bytes[3] == 255 );
    OK( ISoftwareBitmapStatics_ConvertWithAlpha( bitmap_statics, bitmap, BitmapPixelFormat_Rgba8,
                                                 BitmapAlphaMode_Premultiplied, &created ) );
    bytes = created ? bitmap_bytes( created, &capacity, NULL ) : NULL;
    CHECK( bytes && bytes[0] == 255 && bytes[2] == 0 && bytes[15] == 0 );   /* red is first in Rgba8 */
    OK( ISoftwareBitmapStatics_Convert( bitmap_statics, bitmap, BitmapPixelFormat_Gray8, &created ) );
    bytes = created ? bitmap_bytes( created, &capacity, NULL ) : NULL;
    CHECK( bytes && capacity == 4 && bytes[1] > bytes[0] );   /* green is brighter than red */

    /* a read-only view shares the pixels */
    OK( ISoftwareBitmap_GetReadOnlyView( bitmap, &view ) );
    OK( ISoftwareBitmap_get_IsReadOnly( view, &read_only ) );
    CHECK( read_only );
    CHECK( ISoftwareBitmap_LockBuffer( view, BitmapBufferAccessMode_ReadWrite, &buffer ) == E_ACCESSDENIED );
    OK( ISoftwareBitmap_LockBuffer( view, BitmapBufferAccessMode_Read, &buffer ) );

    /* new bitmaps */
    CHECK( ISoftwareBitmapFactory_Create( bitmaps, BitmapPixelFormat_Bgra8, 0, 4, &created ) == E_INVALIDARG );
    OK( ISoftwareBitmapFactory_CreateWithAlpha( bitmaps, BitmapPixelFormat_Bgra8, 3, 2, BitmapAlphaMode_Ignore, &created ) );
    OK( ISoftwareBitmap_get_BitmapAlphaMode( created, (BitmapAlphaMode *)&alpha ) );
    CHECK( alpha == BitmapAlphaMode_Ignore );
    CHECK( ISoftwareBitmap_CopyTo( bitmap, created ) == E_INVALIDARG );   /* not the same size */
    OK( ISoftwareBitmapStatics_Copy( bitmap_statics, bitmap, &created ) );
    OK( ISoftwareBitmap_CopyTo( bitmap, created ) );

    /* a decoder that doesn't take the file fails its operation */
    OK( VCALL( decoders, 15, HRESULT (WINAPI *)(void *, GUID, IRandomAccessStream *, void **), CLSID_WICJpegDecoder,
               open_file_stream( png ), &op ) );
    CHECK( op && FAILED(wait_async( op )) );

    /* transcoding writes the decoder's picture again */
    swprintf( copy, MAX_PATH, L"%s\\tiny-copy.png", dir );
    CopyFileW( png, copy, FALSE );
    {
        IAsyncOperation_IRandomAccessStream *open = NULL;
        IRandomAccessStream *stream = NULL;
        IStorageFile *file = NULL;

        OK( file_from_path( copy, NULL ) );
        OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
        OK( IStorageFile_OpenAsync( file, FileAccessMode_ReadWrite, &open ) );
        OK( wait_async( open ) );
        OK( IAsyncOperation_IRandomAccessStream_GetResults( open, &stream ) );
        OK( VCALL( encoders, 15, HRESULT (WINAPI *)(void *, IRandomAccessStream *, void *, void **), stream, decoder, &op ) );
        encoder = op_result( op );
        CHECK( encoder != NULL );
        if (encoder)
        {
            OK( VCALL( encoder, 19, get_ptr_fn, &action ) );
            OK( wait_async( action ) );
        }
    }
    OK( VCALL( decoders, 14, HRESULT (WINAPI *)(void *, IRandomAccessStream *, void **), open_file_stream( copy ), &op ) );
    decoder = op_result( op );
    CHECK( decoder != NULL );
    if (decoder && SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)decoder, &IID_IBitmapFrame_t, &frame )))
    {
        OK( VCALL( frame, 12, get_uint_fn, &width ) );
        CHECK( width == 2 );
    }
}

/* Windows.Media.VideoFrame and AudioFrame (media_frame.c): software and surface-backed frames, copies between them */
static void test_software_bitmap_source(void)
{
    static const GUID IID_ISoftwareBitmapSource_t = {0xd2dd9ed0,0xd3c5,0x4056,{0x91,0xb5,0xb7,0xc1,0xd1,0xe8,0x13,0x0e}};
    static const GUID IID_IImageSource_t = {0x737ef309,0xea41,0x4d96,{0xa7,0x1c,0x98,0xe9,0x8e,0xfc,0xab,0x07}};
    ISoftwareBitmapFactory *bitmaps = factory( L"Windows.Graphics.Imaging.SoftwareBitmap", &IID_ISoftwareBitmapFactory );
    void *source = activate( L"Windows.UI.Xaml.Media.Imaging.SoftwareBitmapSource", &IID_ISoftwareBitmapSource_t );
    ISoftwareBitmap *premultiplied = NULL, *straight = NULL, *rgba = NULL;
    void *image = NULL, *action = NULL;
    IClosable *closable = NULL;
    typedef HRESULT (WINAPI *set_fn)(void *, ISoftwareBitmap *, void **);

    CHECK( source != NULL );
    if (!source || !bitmaps) return;
    OK( IUnknown_QueryInterface( (IUnknown *)source, &IID_IImageSource_t, &image ) );
    OK( IUnknown_QueryInterface( (IUnknown *)source, &IID_IClosable, (void **)&closable ) );
    OK( ISoftwareBitmapFactory_CreateWithAlpha( bitmaps, BitmapPixelFormat_Bgra8, 4, 3, BitmapAlphaMode_Premultiplied, &premultiplied ) );
    OK( ISoftwareBitmapFactory_CreateWithAlpha( bitmaps, BitmapPixelFormat_Bgra8, 4, 3, BitmapAlphaMode_Straight, &straight ) );
    OK( ISoftwareBitmapFactory_CreateWithAlpha( bitmaps, BitmapPixelFormat_Rgba8, 4, 3, BitmapAlphaMode_Premultiplied, &rgba ) );
    OK( VCALL( source, 6, set_fn, premultiplied, &action ) );
    CHECK( action != NULL );
    if (action) { IUnknown_Release( (IUnknown *)action ); action = NULL; }
    /* only BGRA8 with premultiplied or no alpha, as on Windows */
    CHECK( VCALL( source, 6, set_fn, straight, &action ) == E_INVALIDARG );
    CHECK( VCALL( source, 6, set_fn, rgba, &action ) == E_INVALIDARG );
    OK( VCALL( source, 6, set_fn, NULL, &action ) );   /* null clears it */
    if (action) IUnknown_Release( (IUnknown *)action );
    if (closable) { OK( IClosable_Close( closable ) ); IClosable_Release( closable ); }
    if (image) IUnknown_Release( (IUnknown *)image );
    if (premultiplied) ISoftwareBitmap_Release( premultiplied );
    if (straight) ISoftwareBitmap_Release( straight );
    if (rgba) ISoftwareBitmap_Release( rgba );
    IUnknown_Release( (IUnknown *)source );
    ISoftwareBitmapFactory_Release( bitmaps );
}

/* MAC, key derivation and data protection (cryptowinrt), checked against the RFC test vectors */
static void *crypto_hex( void *buffers, const WCHAR *hex )
{
    typedef HRESULT (WINAPI *decode_fn)(void *, HSTRING, void **);
    void *buffer = NULL;
    VCALL( buffers, 11, decode_fn, hs( hex ), &buffer );
    return buffer;
}

static BOOL crypto_hex_is( void *buffers, void *buffer, const WCHAR *hex )
{
    typedef HRESULT (WINAPI *encode_fn)(void *, void *, HSTRING *);
    HSTRING str = NULL;
    BOOL ret;

    if (!buffer || FAILED(VCALL( buffers, 12, encode_fn, buffer, &str ))) return FALSE;
    ret = !wcsicmp( WindowsGetStringRawBuffer( str, NULL ), hex );
    if (!ret) printf( "  got %ls\n", WindowsGetStringRawBuffer( str, NULL ) );
    WindowsDeleteString( str );
    return ret;
}

static void test_crypto_mac_kdf(void)
{
    static const GUID IID_ICryptographicBufferStatics_t = {0x320b7e22,0x3cb0,0x4cdf,{0x86,0x63,0x1d,0x28,0x91,0x00,0x65,0xeb}};
    static const GUID IID_ICryptographicEngineStatics_t = {0x9fea0639,0x6ff7,0x4c85,{0xa0,0x95,0x95,0xeb,0x31,0x71,0x5e,0xb9}};
    static const GUID IID_IMacAlgorithmProviderStatics_t = {0xc9bdc147,0xcc77,0x4df0,{0x9e,0x4e,0xb9,0x21,0xe0,0x80,0x64,0x4c}};
    static const GUID IID_IKeyDerivationAlgorithmProviderStatics_t = {0x0a22097a,0x0a1c,0x443b,{0x94,0x18,0xb9,0x49,0x8a,0xeb,0x16,0x03}};
    static const GUID IID_IKeyDerivationParametersStatics_t = {0xea961fbe,0xf37f,0x4146,{0x9d,0xfe,0xa4,0x56,0xf1,0x73,0x5f,0x4b}};
    static const GUID IID_IDataProtectionProviderFactory_t = {0xadf33dac,0x4932,0x4cdf,{0xac,0x41,0x72,0x14,0x33,0x35,0x14,0xca}};
    typedef HRESULT (WINAPI *open_fn)(void *, HSTRING, void **);
    typedef HRESULT (WINAPI *create_fn)(void *, void *, void **);
    typedef HRESULT (WINAPI *sign_fn)(void *, void *, void *, void **);
    typedef HRESULT (WINAPI *verify_fn)(void *, void *, void *, void *, boolean *);
    typedef HRESULT (WINAPI *derive_fn)(void *, void *, void *, UINT32, void **);
    typedef HRESULT (WINAPI *pbkdf2_fn)(void *, void *, UINT32, void **);
    typedef HRESULT (WINAPI *length_fn)(void *, UINT32 *);
    typedef HRESULT (WINAPI *results_fn)(void *, void **);
    void *buffers = factory( L"Windows.Security.Cryptography.CryptographicBuffer", &IID_ICryptographicBufferStatics_t );
    void *engine = factory( L"Windows.Security.Cryptography.Core.CryptographicEngine", &IID_ICryptographicEngineStatics_t );
    void *macs = factory( L"Windows.Security.Cryptography.Core.MacAlgorithmProvider", &IID_IMacAlgorithmProviderStatics_t );
    void *kdfs = factory( L"Windows.Security.Cryptography.Core.KeyDerivationAlgorithmProvider", &IID_IKeyDerivationAlgorithmProviderStatics_t );
    void *params = factory( L"Windows.Security.Cryptography.Core.KeyDerivationParameters", &IID_IKeyDerivationParametersStatics_t );
    void *protection = factory( L"Windows.Security.Cryptography.DataProtection.DataProtectionProvider", &IID_IDataProtectionProviderFactory_t );
    void *provider = NULL, *key = NULL, *data = NULL, *mac = NULL, *material = NULL, *salt = NULL, *kdp = NULL, *derived = NULL;
    void *protector = NULL, *op = NULL, *sealed = NULL, *opened = NULL;
    boolean verified = FALSE;
    UINT32 length = 0;

    CHECK( buffers && engine && macs && kdfs && params && protection );
    if (!buffers || !engine || !macs || !kdfs || !params || !protection) return;

    /* HMAC-SHA256, RFC 4231 test case 2 */
    OK( VCALL( macs, 6, open_fn, hs( L"HMAC_SHA256" ), &provider ) );
    if (provider)
    {
        OK( VCALL( provider, 7, length_fn, &length ) );
        CHECK( length == 32 );
        material = crypto_hex( buffers, L"4a656665" );   /* "Jefe" */
        data = crypto_hex( buffers, L"7768617420646f2079612077616e7420666f72206e6f7468696e673f" );
        OK( VCALL( provider, 8, create_fn, material, &key ) );
        if (key)
        {
            OK( VCALL( engine, 10, sign_fn, key, data, &mac ) );
            CHECK( crypto_hex_is( buffers, mac, L"5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843" ) );
            OK( VCALL( engine, 11, verify_fn, key, data, mac, &verified ) );
            CHECK( verified );
            if (mac) { IUnknown_Release( (IUnknown *)mac ); mac = NULL; }
            IUnknown_Release( (IUnknown *)key ); key = NULL;
        }
        if (material) { IUnknown_Release( (IUnknown *)material ); material = NULL; }
        if (data) { IUnknown_Release( (IUnknown *)data ); data = NULL; }
        IUnknown_Release( (IUnknown *)provider ); provider = NULL;
    }

    /* AES-CMAC, RFC 4493 example 2 */
    OK( VCALL( macs, 6, open_fn, hs( L"AES_CMAC" ), &provider ) );
    if (provider)
    {
        material = crypto_hex( buffers, L"2b7e151628aed2a6abf7158809cf4f3c" );
        data = crypto_hex( buffers, L"6bc1bee22e409f96e93d7e117393172a" );
        OK( VCALL( provider, 8, create_fn, material, &key ) );
        if (key)
        {
            OK( VCALL( engine, 10, sign_fn, key, data, &mac ) );
            CHECK( crypto_hex_is( buffers, mac, L"070a16b46b4d4144f79bdd9dd04a287c" ) );
            if (mac) { IUnknown_Release( (IUnknown *)mac ); mac = NULL; }
            IUnknown_Release( (IUnknown *)key ); key = NULL;
        }
        if (material) { IUnknown_Release( (IUnknown *)material ); material = NULL; }
        if (data) { IUnknown_Release( (IUnknown *)data ); data = NULL; }
        IUnknown_Release( (IUnknown *)provider ); provider = NULL;
    }
    CHECK( VCALL( macs, 6, open_fn, hs( L"HMAC_NOPE" ), &provider ) == NTE_NOT_SUPPORTED );

    /* PBKDF2-SHA1, RFC 6070: "password", "salt", 2 iterations, 20 bytes */
    OK( VCALL( kdfs, 6, open_fn, hs( L"PBKDF2_SHA1" ), &provider ) );
    if (provider)
    {
        material = crypto_hex( buffers, L"70617373776f7264" );
        salt = crypto_hex( buffers, L"73616c74" );
        OK( VCALL( params, 6, pbkdf2_fn, salt, 2, &kdp ) );
        OK( VCALL( provider, 7, create_fn, material, &key ) );
        if (key && kdp)
        {
            OK( VCALL( engine, 12, derive_fn, key, kdp, 20, &derived ) );
            CHECK( crypto_hex_is( buffers, derived, L"ea6c014dc72d6f8ccd1ed92ace1d41f0d8de8957" ) );
            if (derived) IUnknown_Release( (IUnknown *)derived );
        }
        if (key) IUnknown_Release( (IUnknown *)key );
        if (kdp) IUnknown_Release( (IUnknown *)kdp );
        if (material) IUnknown_Release( (IUnknown *)material );
        if (salt) IUnknown_Release( (IUnknown *)salt );
        IUnknown_Release( (IUnknown *)provider );
    }

    /* DataProtectionProvider: protect for the user, unprotect with a provider made without a descriptor */
    OK( VCALL( protection, 6, open_fn, hs( L"LOCAL=user" ), &protector ) );
    data = crypto_hex( buffers, L"00112233445566778899" );
    if (protector && data)
    {
        OK( VCALL( protector, 6, create_fn, data, &op ) );
        if (op)
        {
            OK( VCALL( op, 8, results_fn, &sealed ) );
            IUnknown_Release( (IUnknown *)op ); op = NULL;
        }
        if (sealed)
        {
            OK( VCALL( protector, 7, create_fn, sealed, &op ) );
            if (op)
            {
                OK( VCALL( op, 8, results_fn, &opened ) );
                CHECK( crypto_hex_is( buffers, opened, L"00112233445566778899" ) );
                if (opened) IUnknown_Release( (IUnknown *)opened );
                IUnknown_Release( (IUnknown *)op );
            }
            IUnknown_Release( (IUnknown *)sealed );
        }
    }
    if (data) IUnknown_Release( (IUnknown *)data );
    if (protector) IUnknown_Release( (IUnknown *)protector );

    IUnknown_Release( (IUnknown *)buffers );
    IUnknown_Release( (IUnknown *)engine );
    IUnknown_Release( (IUnknown *)macs );
    IUnknown_Release( (IUnknown *)kdfs );
    IUnknown_Release( (IUnknown *)params );
    IUnknown_Release( (IUnknown *)protection );
}

/* number formatters with a symbol, and number rounders */
static void test_number_formatters(void)
{
    static const GUID IID_ICurrencyFormatterFactory_t = {0x86c7537e,0xb938,0x4aa2,{0x84,0xb0,0x2c,0x33,0xdc,0x5b,0x14,0x50}};
    static const GUID IID_INumberFormatter_t = {0xa5007c49,0x7676,0x4db7,{0x86,0x31,0x1b,0x6f,0xf2,0x65,0xca,0xa9}};
    static const GUID IID_INumberFormatterOptions_t = {0x80332d21,0xaee1,0x4a39,{0xba,0xa2,0x07,0xed,0x8c,0x96,0xda,0xf6}};
    static const GUID IID_INumberParser_t = {0xe6659412,0x4a13,0x4a53,{0x83,0xa1,0x39,0x2f,0xbe,0x4c,0xff,0x9f}};
    static const GUID IID_INumberRounder_t = {0x5473c375,0x38ed,0x4631,{0xb8,0x0c,0xef,0x34,0xfc,0x48,0xb7,0xf5}};
    static const GUID IID_IIncrementNumberRounder_t = {0x70a64ff8,0x66ab,0x4155,{0x9d,0xa1,0x73,0x9e,0x46,0x76,0x45,0x43}};
    static const GUID IID_ISignificantDigitsNumberRounder_t = {0xf5941bca,0x6646,0x4913,{0x8c,0x76,0x1b,0x19,0x1f,0xf9,0x4d,0xfd}};
    typedef HRESULT (WINAPI *code_fn)(void *, HSTRING, void **);
    typedef HRESULT (WINAPI *double_fn)(void *, DOUBLE, HSTRING *);
    typedef HRESULT (WINAPI *parse_fn)(void *, HSTRING, void **);
    typedef HRESULT (WINAPI *round_fn)(void *, DOUBLE, DOUBLE *);
    typedef HRESULT (WINAPI *put_double_fn)(void *, DOUBLE);
    typedef HRESULT (WINAPI *put_u32_fn)(void *, UINT32);
    void *currencies = factory( L"Windows.Globalization.NumberFormatting.CurrencyFormatter", &IID_ICurrencyFormatterFactory_t );
    void *percent = activate( L"Windows.Globalization.NumberFormatting.PercentFormatter", &IID_INumberFormatter_t );
    void *increment = activate( L"Windows.Globalization.NumberFormatting.IncrementNumberRounder", &IID_INumberRounder_t );
    void *significant = activate( L"Windows.Globalization.NumberFormatting.SignificantDigitsNumberRounder", &IID_INumberRounder_t );
    void *currency = NULL, *formatter = NULL, *parser = NULL, *options = NULL, *boxed = NULL;
    HSTRING str = NULL;
    DOUBLE rounded = 0;

    CHECK( currencies && percent && increment && significant );
    if (!currencies || !percent || !increment || !significant) return;

    /* a percent is the value times 100, with the locale's sign */
    OK( VCALL( percent, 8, double_fn, 0.25, &str ) );
    CHECK( str && wcsstr( WindowsGetStringRawBuffer( str, NULL ), L"25" ) && wcschr( WindowsGetStringRawBuffer( str, NULL ), '%' ) );
    if (str && SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)percent, &IID_INumberParser_t, &parser )))
    {
        OK( VCALL( parser, 8, parse_fn, str, &boxed ) );   /* ParseDouble: back to 0.25 */
        CHECK( boxed != NULL );
        if (boxed)
        {
            DOUBLE value = 0;
            typedef HRESULT (WINAPI *get_double_fn)(void *, DOUBLE *);
            OK( VCALL( boxed, 6, get_double_fn, &value ) );
            CHECK( value == 0.25 );
            IUnknown_Release( (IUnknown *)boxed );
        }
        IUnknown_Release( (IUnknown *)parser );
    }
    WindowsDeleteString( str ); str = NULL;

    /* US dollars have cents and a dollar sign */
    OK( VCALL( currencies, 6, code_fn, hs( L"USD" ), &currency ) );
    CHECK( VCALL( currencies, 6, code_fn, hs( L"US" ), &formatter ) == E_INVALIDARG );
    if (currency && SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)currency, &IID_INumberFormatter_t, &formatter )))
    {
        OK( VCALL( formatter, 8, double_fn, 1234.5, &str ) );   /* not grouped by default */
        CHECK( str && wcsstr( WindowsGetStringRawBuffer( str, NULL ), L"1234.50" ) && wcschr( WindowsGetStringRawBuffer( str, NULL ), '$' ) );
        WindowsDeleteString( str ); str = NULL;
        if (SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)currency, &IID_INumberFormatterOptions_t, &options )))
        {
            typedef HRESULT (WINAPI *put_bool_fn)(void *, boolean);
            OK( VCALL( options, 13, put_bool_fn, TRUE ) );   /* put_IsGrouped */
            IUnknown_Release( (IUnknown *)options ); options = NULL;
            OK( VCALL( formatter, 8, double_fn, 1234.5, &str ) );
            CHECK( str && wcsstr( WindowsGetStringRawBuffer( str, NULL ), L"1,234.50" ) );
            WindowsDeleteString( str ); str = NULL;
        }
        IUnknown_Release( (IUnknown *)formatter );
    }
    if (currency) IUnknown_Release( (IUnknown *)currency );

    /* rounders: quarters, and three significant digits */
    if (SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)increment, &IID_IIncrementNumberRounder_t, &options )))
    {
        OK( VCALL( options, 9, put_double_fn, 0.25 ) );
        CHECK( VCALL( options, 9, put_double_fn, 0.3 ) == E_INVALIDARG );
        IUnknown_Release( (IUnknown *)options );
    }
    OK( VCALL( increment, 11, round_fn, 1.13, &rounded ) );
    CHECK( rounded == 1.25 );
    if (SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)significant, &IID_ISignificantDigitsNumberRounder_t, &options )))
    {
        OK( VCALL( options, 9, put_u32_fn, 3 ) );
        IUnknown_Release( (IUnknown *)options );
    }
    OK( VCALL( significant, 11, round_fn, 12345.0, &rounded ) );
    CHECK( rounded == 12300.0 );

    IUnknown_Release( (IUnknown *)currencies );
    IUnknown_Release( (IUnknown *)percent );
    IUnknown_Release( (IUnknown *)increment );
    IUnknown_Release( (IUnknown *)significant );
}

/* Windows.Data.Text: words, selections and readings */
static void test_data_text(void)
{
    static const GUID IID_IWordsSegmenterFactory_t = {0xe6977274,0xfc35,0x455c,{0x8b,0xfb,0x6d,0x7f,0x46,0x53,0xca,0x97}};
    static const GUID IID_ISelectableWordsSegmenterFactory_t = {0x8c7a7648,0x6057,0x4339,{0xbc,0x70,0xf2,0x10,0x01,0x0a,0x41,0x50}};
    static const GUID IID_ITextReverseConversionGeneratorFactory_t = {0x63bed326,0x1fda,0x41f6,{0x89,0xd5,0x23,0xdd,0xea,0x3c,0x72,0x9a}};
    typedef HRESULT (WINAPI *create_fn)(void *, HSTRING, void **);
    typedef HRESULT (WINAPI *str_fn)(void *, HSTRING *);
    typedef HRESULT (WINAPI *tokens_fn)(void *, HSTRING, void **);
    typedef HRESULT (WINAPI *token_at_fn)(void *, HSTRING, UINT32, void **);
    typedef HRESULT (WINAPI *get_at_fn)(void *, UINT32, void **);
    typedef HRESULT (WINAPI *size_fn)(void *, UINT32 *);
    typedef HRESULT (WINAPI *obj_fn)(void *, void **);
    typedef struct { UINT32 start, length; } segment_t;
    typedef HRESULT (WINAPI *segment_fn)(void *, segment_t *);
    static const WCHAR *words[] = { L"Hello", L"world", L"It's", L"1,234.5" };
    static const WCHAR *selections[] = { L"Hello", L", ", L"world", L"! ", L"It's ", L"1,234.5" };
    void *words_factory = factory( L"Windows.Data.Text.WordsSegmenter", &IID_IWordsSegmenterFactory_t );
    void *selectable_factory = factory( L"Windows.Data.Text.SelectableWordsSegmenter", &IID_ISelectableWordsSegmenterFactory_t );
    void *reverse_factory = factory( L"Windows.Data.Text.TextReverseConversionGenerator", &IID_ITextReverseConversionGeneratorFactory_t );
    void *segmenter = NULL, *tokens = NULL, *token = NULL, *forms = NULL, *form = NULL, *generator = NULL, *op = NULL;
    HSTRING text = hs( L"Hello, world! It's 1,234.5" ), str = NULL;
    segment_t segment = {0};
    UINT32 size = 0, i;

    /* words leave out spaces and punctuation, and a number has its digits as an alternate form */
    OK( VCALL( words_factory, 6, create_fn, hs( L"en-US" ), &segmenter ) );
    if (!segmenter) return;
    OK( VCALL( segmenter, 6, str_fn, &str ) );
    CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"en-US" ) );
    WindowsDeleteString( str ); str = NULL;
    OK( VCALL( segmenter, 8, tokens_fn, text, &tokens ) );
    if (tokens)
    {
        OK( VCALL( tokens, 7, size_fn, &size ) );
        CHECK( size == ARRAY_SIZE(words) );
        for (i = 0; i < size && i < ARRAY_SIZE(words); i++)
        {
            OK( VCALL( tokens, 6, get_at_fn, i, &token ) );
            OK( VCALL( token, 6, str_fn, &str ) );
            CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), words[i] ) );
            WindowsDeleteString( str ); str = NULL;
            if (i == 3)
            {
                OK( VCALL( token, 7, segment_fn, &segment ) );
                CHECK( segment.start == 19 && segment.length == 7 );
                OK( VCALL( token, 8, obj_fn, &forms ) );
                if (forms && SUCCEEDED(VCALL( forms, 6, get_at_fn, 0, &form )))
                {
                    OK( VCALL( form, 7, str_fn, &str ) );
                    CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"1234.5" ) );
                    WindowsDeleteString( str ); str = NULL;
                    IUnknown_Release( (IUnknown *)form );
                }
                else CHECK( !"number has an alternate form" );
                if (forms) IUnknown_Release( (IUnknown *)forms );
            }
            IUnknown_Release( (IUnknown *)token );
        }
        IUnknown_Release( (IUnknown *)tokens );
    }
    /* the word at or after an index */
    OK( VCALL( segmenter, 7, token_at_fn, text, 6, &token ) );
    if (token)
    {
        OK( VCALL( token, 6, str_fn, &str ) );
        CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"world" ) );
        WindowsDeleteString( str ); str = NULL;
        IUnknown_Release( (IUnknown *)token );
    }
    IUnknown_Release( (IUnknown *)segmenter ); segmenter = NULL;

    /* selections keep punctuation and take their trailing spaces */
    OK( VCALL( selectable_factory, 6, create_fn, hs( L"en-US" ), &segmenter ) );
    if (segmenter && SUCCEEDED(VCALL( segmenter, 8, tokens_fn, text, &tokens )))
    {
        OK( VCALL( tokens, 7, size_fn, &size ) );
        CHECK( size == ARRAY_SIZE(selections) );
        for (i = 0; i < size && i < ARRAY_SIZE(selections); i++)
        {
            OK( VCALL( tokens, 6, get_at_fn, i, &token ) );
            OK( VCALL( token, 6, str_fn, &str ) );
            CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), selections[i] ) );
            WindowsDeleteString( str ); str = NULL;
            IUnknown_Release( (IUnknown *)token );
        }
        IUnknown_Release( (IUnknown *)tokens );
    }
    if (segmenter) IUnknown_Release( (IUnknown *)segmenter );

    /* Japanese readings come back in hiragana */
    OK( VCALL( reverse_factory, 6, create_fn, hs( L"ja-JP" ), &generator ) );
    if (generator && SUCCEEDED(VCALL( generator, 8, tokens_fn, hs( L"\x30ab\x30bf\x30ab\x30ca" ), &op )))
    {
        OK( wait_async( op ) );
        OK( VCALL( op, 8, str_fn, &str ) );
        CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"\x304b\x305f\x304b\x306a" ) );
        WindowsDeleteString( str ); str = NULL;
        IUnknown_Release( (IUnknown *)op );
    }
    if (generator) IUnknown_Release( (IUnknown *)generator );

    /* every user has the same preferences, and MUI lists drop repeats */
    {
        static const GUID IID_IGlobalizationPreferencesStatics_t = {0x01bf4326,0xed37,0x4e96,{0xb0,0xe9,0xc1,0x34,0x0d,0x1e,0xa1,0x58}};
        static const GUID IID_IGlobalizationPreferencesStatics3_t = {0x1e059733,0x35f5,0x40d8,{0xb9,0xe8,0xae,0xf3,0xef,0x85,0x6f,0xce}};
        static const GUID IID_ILanguageStatics3_t = {0xd15ecb5a,0x71de,0x5752,{0x95,0x42,0xfa,0xc5,0xb4,0xf2,0x72,0x61}};
        static const GUID IID_IIterable_HSTRING_t = {0xe2fcc7c1,0x3bfc,0x5a0b,{0xb2,0xb0,0x72,0xe7,0x69,0xd1,0xcb,0x7e}};
        void *prefs = factory( L"Windows.System.UserProfile.GlobalizationPreferences", &IID_IGlobalizationPreferencesStatics_t );
        void *prefs3 = NULL, *for_user = NULL, *languages = NULL, *user_languages = NULL, *iterable = NULL, *language3 = NULL, *list = NULL;
        UINT32 count = 0, user_count = 0;
        typedef HRESULT (WINAPI *in_out_fn)(void *, void *, void **);

        OK( VCALL( prefs, 9, obj_fn, &languages ) );
        if (languages) OK( VCALL( languages, 7, size_fn, &count ) );
        OK( IUnknown_QueryInterface( (IUnknown *)prefs, &IID_IGlobalizationPreferencesStatics3_t, &prefs3 ) );
        if (prefs3 && SUCCEEDED(VCALL( prefs3, 6, in_out_fn, NULL, &for_user )))
        {
            OK( VCALL( for_user, 10, obj_fn, &user_languages ) );
            if (user_languages) OK( VCALL( user_languages, 7, size_fn, &user_count ) );
            CHECK( count && user_count == count );
            if (user_languages) IUnknown_Release( (IUnknown *)user_languages );
            IUnknown_Release( (IUnknown *)for_user );
        }
        else CHECK( !"GetForUser" );
        language3 = factory( L"Windows.Globalization.Language", &IID_ILanguageStatics3_t );
        if (languages && SUCCEEDED(IUnknown_QueryInterface( (IUnknown *)languages, &IID_IIterable_HSTRING_t, &iterable )))
        {
            OK( VCALL( language3, 6, in_out_fn, iterable, &list ) );
            if (list)
            {
                OK( VCALL( list, 7, size_fn, &user_count ) );
                CHECK( user_count >= 1 && user_count <= count );
                IUnknown_Release( (IUnknown *)list );
            }
            IUnknown_Release( (IUnknown *)iterable );
        }
        IUnknown_Release( (IUnknown *)language3 );
        if (languages) IUnknown_Release( (IUnknown *)languages );
        if (prefs3) IUnknown_Release( (IUnknown *)prefs3 );
        IUnknown_Release( (IUnknown *)prefs );
    }

    IUnknown_Release( (IUnknown *)words_factory );
    IUnknown_Release( (IUnknown *)selectable_factory );
    IUnknown_Release( (IUnknown *)reverse_factory );
}

/* Windows.System.Threading.Core: a preallocated work item, and a notifier on a named event */
static LONG work_runs, signal_calls, signal_timeouts;
static HANDLE signal_done;
static HRESULT WINAPI core_handler_QueryInterface( IUnknown *iface, REFIID iid, void **out ) { *out = iface; return S_OK; }
static ULONG WINAPI core_handler_AddRef( IUnknown *iface ) { return 2; }
static ULONG WINAPI core_handler_Release( IUnknown *iface ) { return 1; }
static HRESULT WINAPI work_handler_Invoke( IUnknown *iface, IInspectable *action ) { InterlockedIncrement( &work_runs ); return S_OK; }
static HRESULT WINAPI signal_handler_Invoke( IUnknown *iface, IInspectable *notifier, boolean timed_out )
{
    InterlockedIncrement( timed_out ? &signal_timeouts : &signal_calls );
    SetEvent( signal_done );
    return S_OK;
}
static const void *work_handler_vtbl[] = { core_handler_QueryInterface, core_handler_AddRef, core_handler_Release, work_handler_Invoke };
static const void *signal_handler_vtbl[] = { core_handler_QueryInterface, core_handler_AddRef, core_handler_Release, signal_handler_Invoke };
static struct { const void **vtbl; } work_handler = { work_handler_vtbl }, signal_handler = { signal_handler_vtbl };

static void test_threading_core(void)
{
    static const GUID IID_IPreallocatedWorkItemFactory_t = {0xe3d32b45,0xdfea,0x469b,{0x82,0xc5,0xf6,0xe3,0xce,0xfd,0xea,0xfb}};
    static const GUID IID_ISignalNotifierStatics_t = {0x1c4e4566,0x8400,0x46d3,{0xa1,0x15,0x7d,0x0c,0x0d,0xfc,0x9f,0x62}};
    typedef HRESULT (WINAPI *create_fn)(void *, void *, void **);
    typedef HRESULT (WINAPI *run_fn)(void *, void **);
    typedef HRESULT (WINAPI *attach_fn)(void *, HSTRING, void *, void **);
    typedef HRESULT (WINAPI *attach_timeout_fn)(void *, HSTRING, void *, INT64, void **);
    typedef HRESULT (WINAPI *call_fn)(void *);
    void *items = factory( L"Windows.System.Threading.Core.PreallocatedWorkItem", &IID_IPreallocatedWorkItemFactory_t );
    void *notifiers = factory( L"Windows.System.Threading.Core.SignalNotifier", &IID_ISignalNotifierStatics_t );
    void *item = NULL, *action = NULL, *notifier = NULL;
    HANDLE event = CreateEventW( NULL, FALSE, FALSE, L"uwp-test-signal" );
    int i;

    signal_done = CreateEventW( NULL, FALSE, FALSE, NULL );

    /* a work item runs each time it is asked */
    OK( VCALL( items, 6, create_fn, &work_handler, &item ) );
    for (i = 0; item && i < 2; i++)
    {
        OK( VCALL( item, 6, run_fn, &action ) );
        if (action) { OK( wait_async( action ) ); IUnknown_Release( (IUnknown *)action ); action = NULL; }
    }
    CHECK( work_runs == 2 );
    if (item) IUnknown_Release( (IUnknown *)item );

    /* a notifier fires once per Enable */
    CHECK( VCALL( notifiers, 6, attach_fn, hs( L"uwp-test-no-such-event" ), &signal_handler, &notifier ) == HRESULT_FROM_WIN32( ERROR_FILE_NOT_FOUND ) );
    OK( VCALL( notifiers, 6, attach_fn, hs( L"uwp-test-signal" ), &signal_handler, &notifier ) );
    if (notifier)
    {
        OK( ((call_fn)(*(void ***)notifier)[6])( notifier ) );
        SetEvent( event );
        CHECK( !WaitForSingleObject( signal_done, 5000 ) && signal_calls == 1 );
        SetEvent( event );
        CHECK( WaitForSingleObject( signal_done, 200 ) == WAIT_TIMEOUT && signal_calls == 1 );
        OK( ((call_fn)(*(void ***)notifier)[6])( notifier ) );   /* still signalled: fires again */
        CHECK( !WaitForSingleObject( signal_done, 5000 ) && signal_calls == 2 );
        OK( ((call_fn)(*(void ***)notifier)[7])( notifier ) );   /* Terminate */
        CHECK( ((call_fn)(*(void ***)notifier)[6])( notifier ) == RO_E_CLOSED );
        IUnknown_Release( (IUnknown *)notifier ); notifier = NULL;
    }
    /* or when the wait times out (50 ms) */
    OK( VCALL( notifiers, 7, attach_timeout_fn, hs( L"uwp-test-signal" ), &signal_handler, (INT64)500000, &notifier ) );
    if (notifier)
    {
        OK( ((call_fn)(*(void ***)notifier)[6])( notifier ) );
        CHECK( !WaitForSingleObject( signal_done, 5000 ) && signal_timeouts == 1 );
        IUnknown_Release( (IUnknown *)notifier );
    }

    CloseHandle( event );
    CloseHandle( signal_done );
    IUnknown_Release( (IUnknown *)items );
    IUnknown_Release( (IUnknown *)notifiers );
}

/* app services: there are no other apps to connect to */
static void test_app_service(void)
{
    static const GUID IID_IAppServiceConnection_t = {0x9dd474a2,0x871f,0x4d52,{0x89,0xa9,0x9e,0x09,0x05,0x31,0xbd,0x27}};
    typedef HRESULT (WINAPI *put_str_fn)(void *, HSTRING);
    typedef HRESULT (WINAPI *op_fn)(void *, void **);
    typedef HRESULT (WINAPI *results_fn)(void *, INT32 *);
    void *connection = activate( L"Windows.ApplicationModel.AppService.AppServiceConnection", &IID_IAppServiceConnection_t );
    void *op = NULL;
    INT32 status = -1;

    CHECK( VCALL( connection, 10, op_fn, &op ) == E_ILLEGAL_METHOD_CALL );   /* OpenAsync without a service */
    OK( VCALL( connection, 7, put_str_fn, hs( L"com.example.service" ) ) );
    OK( VCALL( connection, 9, put_str_fn, hs( L"Example.App_8wekyb3d8bbwe" ) ) );
    OK( VCALL( connection, 10, op_fn, &op ) );
    if (op)
    {
        OK( wait_async( op ) );
        OK( VCALL( op, 8, results_fn, &status ) );
        CHECK( status == 1 );   /* AppNotInstalled */
        IUnknown_Release( (IUnknown *)op );
    }
    IUnknown_Release( (IUnknown *)connection );
}

/* FindName finds named visual states and groups, as the objects VisualStateManager gives */
static void test_find_named_states(void)
{
    static const GUID IID_IVisualStateGroup_t = {0xe4f9d9a4,0xe028,0x44de,{0x9b,0x15,0x49,0x29,0xae,0x0a,0x26,0xc2}};
    static const GUID IID_IVisualState_t = {0x6320affc,0xc31a,0x4450,{0xaf,0xde,0xf6,0xea,0x7b,0xd1,0xf5,0x86}};
    IXamlReaderStatics *reader = NULL;
    IInspectable *loaded = NULL, *found = NULL;
    IFrameworkElement *element = NULL;
    void *iface = NULL;

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    if (!reader) return;
    OK( IXamlReaderStatics_Load( reader, hs(
        L"<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
        L"xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><VisualStateManager.VisualStateGroups>"
        L"<VisualStateGroup x:Name=\"Group\"><VisualState x:Name=\"Narrow\"/><VisualState x:Name=\"Wide\"/></VisualStateGroup>"
        L"</VisualStateManager.VisualStateGroups><TextBlock x:Name=\"Text\"/></Grid>" ), &loaded ) );
    if (loaded && SUCCEEDED(IInspectable_QueryInterface( loaded, &IID_IFrameworkElement, (void **)&element )))
    {
        OK( IFrameworkElement_FindName( element, hs( L"Group" ), &found ) );
        CHECK( found != NULL );
        if (found)
        {
            OK( IInspectable_QueryInterface( found, &IID_IVisualStateGroup_t, &iface ) );
            if (iface) IUnknown_Release( (IUnknown *)iface );
            IInspectable_Release( found );
        }
        found = NULL;
        OK( IFrameworkElement_FindName( element, hs( L"Wide" ), &found ) );
        CHECK( found != NULL );
        if (found)
        {
            iface = NULL;
            OK( IInspectable_QueryInterface( found, &IID_IVisualState_t, &iface ) );
            if (iface) IUnknown_Release( (IUnknown *)iface );
            IInspectable_Release( found );
        }
        found = (IInspectable *)0xdeadbeef;
        OK( IFrameworkElement_FindName( element, hs( L"Missing" ), &found ) );
        CHECK( !found );
        IFrameworkElement_Release( element );
    }
    if (loaded) IInspectable_Release( loaded );
    IXamlReaderStatics_Release( reader );
}

/* .NET's ObservableCollection makes these to raise CollectionChanged: the values come back as given */
static void test_collection_changed_args(void)
{
    static const GUID IID_INotifyCollectionChangedEventArgsFactory_t = {0xb30c3e3a,0xdf8d,0x44a5,{0x9a,0x38,0x7a,0xc0,0xd0,0x8c,0xe6,0x3d}};
    static const GUID IID_INotifyCollectionChangedEventArgs_t = {0x4cf68d33,0xe3f2,0x4964,{0xb8,0x5e,0x94,0x5b,0x4f,0x7e,0x2f,0x21}};
    typedef HRESULT (WINAPI *create_fn)(void *, INT32, IInspectable *, IInspectable *, INT32, INT32, IInspectable *,
                                        IInspectable **, void **);
    typedef HRESULT (WINAPI *get_int_fn)(void *, INT32 *);
    typedef HRESULT (WINAPI *get_obj_fn)(void *, IInspectable **);
    void *factory_iface = factory( L"Windows.UI.Xaml.Interop.NotifyCollectionChangedEventArgs",
                                   &IID_INotifyCollectionChangedEventArgsFactory_t );
    IInspectable *items = activate( L"Windows.Foundation.Collections.PropertySet", &IID_IInspectable ), *obj = NULL;
    void *args = NULL, *other = NULL;
    INT32 value = -1;
    HSTRING name = NULL;

    if (!factory_iface || !items) return;
    OK( VCALL( factory_iface, 6, create_fn, 0, items, NULL, 3, -1, NULL, NULL, &args ) );   /* Add at 3 */
    if (!args) return;
    OK( VCALL( args, 6, get_int_fn, &value ) );
    CHECK( value == 0 );
    OK( VCALL( args, 7, get_obj_fn, &obj ) );
    CHECK( obj == items );
    if (obj) IInspectable_Release( obj );
    obj = (IInspectable *)0xdeadbeef;
    OK( VCALL( args, 8, get_obj_fn, &obj ) );
    CHECK( !obj );
    OK( VCALL( args, 9, get_int_fn, &value ) );
    CHECK( value == 3 );
    OK( VCALL( args, 10, get_int_fn, &value ) );
    CHECK( value == -1 );
    OK( IInspectable_QueryInterface( (IInspectable *)args, &IID_INotifyCollectionChangedEventArgs_t, &other ) );
    if (other) IUnknown_Release( (IUnknown *)other );
    OK( IInspectable_GetRuntimeClassName( (IInspectable *)args, &name ) );
    CHECK( !wcscmp( WindowsGetStringRawBuffer( name, NULL ), L"Windows.UI.Xaml.Interop.NotifyCollectionChangedEventArgs" ) );
    WindowsDeleteString( name );
    IUnknown_Release( (IUnknown *)args );
    IInspectable_Release( items );
}

/* new Style(type), new Setter(property, value) and Style.Setters.Append: the style then sets the property */
static void test_style_setters(void)
{
    static const GUID IID_IStyleFactory_t = {0xa36824e3,0x3d81,0x4ce5,{0xaa,0x51,0x8b,0x41,0x0f,0x60,0x2f,0xcd}};
    static const GUID IID_ISetterFactory_t = {0xd3ca3d42,0x09b1,0x49d5,{0x88,0x91,0xe7,0xb5,0x64,0x8e,0x02,0xa2}};
    static const GUID IID_ISetter_t = {0xa73ded29,0xb4ae,0x4a81,{0xbe,0x85,0xe6,0x90,0xba,0x0d,0x3b,0x6e}};
    static const GUID IID_ISetterBaseCollection_t = {0x03c40ca8,0x909e,0x4117,{0x81,0x1c,0xa4,0x52,0x94,0x96,0xbd,0xf1}};
    static const GUID IID_IVector_SetterBase_t = {0xbd55a7fd,0x7501,0x5519,{0x9f,0xfb,0xd0,0x07,0x42,0x40,0xdb,0x61}};
    typedef struct { HSTRING Name; INT32 Kind; } type_name;   /* Windows.UI.Xaml.Interop.TypeName */
    typedef HRESULT (WINAPI *create_style_fn)( void *, type_name, IStyle ** );
    typedef HRESULT (WINAPI *create_setter_fn)( void *, IDependencyProperty *, IInspectable *, void ** );
    typedef HRESULT (WINAPI *get_obj_fn)( void *, void ** );
    typedef HRESULT (WINAPI *get_bool_fn)( void *, boolean * );
    typedef HRESULT (WINAPI *get_size_fn)( void *, UINT32 * );
    typedef HRESULT (WINAPI *append_fn)( void *, IInspectable * );
    void *style_factory = factory( L"Windows.UI.Xaml.Style", &IID_IStyleFactory_t );
    void *setter_factory = factory( L"Windows.UI.Xaml.Setter", &IID_ISetterFactory_t );
    IFrameworkElementStatics *statics = factory( L"Windows.UI.Xaml.FrameworkElement", &IID_IFrameworkElementStatics );
    IPropertyValueStatics *values = factory( L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics );
    IFrameworkElement *button = activate( L"Windows.UI.Xaml.Controls.Button", &IID_IFrameworkElement );
    IDependencyProperty *width = NULL, *dp = NULL;
    IInspectable *value = NULL, *object = NULL;
    void *setter = NULL, *setters = NULL, *vector = NULL;
    IStyle *style = NULL;
    type_name type = { 0 };
    boolean sealed = TRUE;
    UINT32 size = 0;
    double d = 0;

    if (!style_factory || !setter_factory || !statics || !values || !button) return;
    type.Name = hs( L"Windows.UI.Xaml.Controls.Button" );
    type.Kind = 1;   /* TypeKind_Metadata */
    OK( VCALL( style_factory, 6, create_style_fn, type, &style ) );
    WindowsDeleteString( type.Name );
    if (!style) return;
    OK( IFrameworkElementStatics_get_WidthProperty( statics, &width ) );
    OK( IPropertyValueStatics_CreateDouble( values, 42.0, &value ) );
    OK( VCALL( setter_factory, 6, create_setter_fn, width, value, &setter ) );
    if (!setter) return;
    OK( VCALL( setter, 6, get_obj_fn, (void **)&dp ) );   /* Property */
    CHECK( dp == width );
    if (dp) IDependencyProperty_Release( dp );
    OK( VCALL( setter, 8, get_obj_fn, (void **)&object ) );   /* Value */
    CHECK( object != NULL );
    if (object) IInspectable_Release( object );

    OK( IStyle_get_Setters( style, (ISetterBaseCollection **)&setters ) );
    if (!setters) return;
    OK( VCALL( setters, 6, get_bool_fn, &sealed ) );   /* IsSealed */
    CHECK( !sealed );
    OK( IUnknown_QueryInterface( (IUnknown *)setters, &IID_IVector_SetterBase_t, &vector ) );
    if (vector)
    {
        OK( VCALL( vector, 13, append_fn, (IInspectable *)setter ) );   /* Append */
        OK( VCALL( vector, 7, get_size_fn, &size ) );
        CHECK( size == 1 );
        IUnknown_Release( (IUnknown *)vector );
    }
    OK( IUnknown_QueryInterface( (IUnknown *)setter, &IID_ISetter_t, &vector ) );
    if (vector) IUnknown_Release( (IUnknown *)vector );
    OK( IFrameworkElement_put_Style( button, style ) );
    OK( IFrameworkElement_get_Width( button, &d ) );
    CHECK( d == 42.0 );

    IUnknown_Release( (IUnknown *)setters );
    IUnknown_Release( (IUnknown *)setter );
    IInspectable_Release( value );
    IDependencyProperty_Release( width );
    IStyle_Release( style );
    IFrameworkElement_Release( button );
}

/* an IBindableObservableVector ItemsSource (C++/CX's Platform::Collections::Vector) is listened to */
static struct
{
    const void **vtbl;
    LONG added, removed;
    IUnknown *handler;
} bindable_source;

static HRESULT WINAPI bindable_QueryInterface( IUnknown *iface, REFIID iid, void **out )
{
    static const GUID IID_IBindableObservableVector_t = {0xfe1eb536,0x7e7f,0x4f90,{0xac,0x9a,0x47,0x49,0x84,0xaa,0xe5,0x12}};
    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IBindableObservableVector_t ))
    {
        *out = iface;
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI bindable_AddRef( IUnknown *iface ) { return 2; }
static ULONG WINAPI bindable_Release( IUnknown *iface ) { return 1; }
static HRESULT WINAPI bindable_GetIids( IUnknown *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }
static HRESULT WINAPI bindable_GetRuntimeClassName( IUnknown *iface, HSTRING *name ) { return E_NOTIMPL; }
static HRESULT WINAPI bindable_GetTrustLevel( IUnknown *iface, TrustLevel *level ) { *level = BaseTrust; return S_OK; }
static HRESULT WINAPI bindable_add_VectorChanged( IUnknown *iface, IUnknown *handler, EventRegistrationToken *token )
{
    static const GUID IID_BindableVectorChangedEventHandler_t = {0x624cd4e1,0xd007,0x43b1,{0x9c,0x03,0xaf,0x4d,0x3e,0x62,0x58,0xc4}};
    IUnknown *check = NULL;

    bindable_source.added++;
    if (SUCCEEDED(IUnknown_QueryInterface( handler, &IID_BindableVectorChangedEventHandler_t, (void **)&check ))) IUnknown_Release( check );
    if (check) bindable_source.handler = handler;
    token->value = 7;
    return S_OK;
}
static HRESULT WINAPI bindable_remove_VectorChanged( IUnknown *iface, EventRegistrationToken token )
{
    if (token.value == 7) bindable_source.removed++;
    return S_OK;
}
static const void *bindable_vtbl[] =
{
    bindable_QueryInterface, bindable_AddRef, bindable_Release, bindable_GetIids, bindable_GetRuntimeClassName,
    bindable_GetTrustLevel, bindable_add_VectorChanged, bindable_remove_VectorChanged,
};

static void test_items_bindable_observable(void)
{
    typedef HRESULT (WINAPI *invoke_fn)( IUnknown *, IInspectable *, IInspectable * );
    IItemsControl *control = activate( L"Windows.UI.Xaml.Controls.ItemsControl", &IID_IItemsControl );

    if (!control) return;
    bindable_source.vtbl = bindable_vtbl;
    OK( IItemsControl_put_ItemsSource( control, (IInspectable *)&bindable_source ) );
    CHECK( bindable_source.added == 1 );
    CHECK( bindable_source.handler != NULL );
    if (bindable_source.handler)
        OK( VCALL( bindable_source.handler, 3, invoke_fn, (IInspectable *)&bindable_source, NULL ) );
    OK( IItemsControl_put_ItemsSource( control, NULL ) );
    CHECK( bindable_source.removed == 1 );
    IItemsControl_Release( control );
}

/* a Play To receiver takes the app's reports and starts at once; DNS-SD records keep their values */
static void test_play_to_dnssd(void)
{
    static const GUID IID_IPlayToReceiver_t = {0xac15cf47,0xa162,0x4aa6,{0xaf,0x1b,0x3a,0xa3,0x5f,0x3b,0x90,0x69}};
    static const GUID IID_IDnssdRegistrationResult_t = {0x3d786ad2,0xe606,0x5350,{0x73,0xea,0x7e,0x97,0xf0,0x66,0x16,0x2f}};
    typedef HRESULT (WINAPI *call_fn)(void *);
    typedef HRESULT (WINAPI *op_fn)(void *, void **);
    typedef HRESULT (WINAPI *put_str_fn)(void *, HSTRING);
    typedef HRESULT (WINAPI *get_str_fn)(void *, HSTRING *);
    typedef HRESULT (WINAPI *get_int_fn)(void *, INT32 *);
    void *receiver = activate( L"Windows.Media.PlayTo.PlayToReceiver", &IID_IPlayToReceiver_t );
    void *result = activate( L"Windows.Networking.ServiceDiscovery.Dnssd.DnssdRegistrationResult", &IID_IDnssdRegistrationResult_t );
    void *op = NULL, *properties = NULL;
    HSTRING str = NULL;
    INT32 status = 0;

    OK( ((call_fn)(*(void ***)receiver)[31])( receiver ) );   /* NotifyPaused */
    OK( VCALL( receiver, 37, put_str_fn, hs( L"Living room" ) ) );
    OK( VCALL( receiver, 36, get_str_fn, &str ) );
    CHECK( str && !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"Living room" ) );
    WindowsDeleteString( str );
    OK( VCALL( receiver, 44, op_fn, &properties ) );   /* Properties: a PropertySet */
    CHECK( properties != NULL );
    if (properties) IUnknown_Release( (IUnknown *)properties );
    OK( VCALL( receiver, 45, op_fn, &op ) );   /* StartAsync */
    if (op) { OK( wait_async( op ) ); IUnknown_Release( (IUnknown *)op ); }
    IUnknown_Release( (IUnknown *)receiver );

    OK( VCALL( result, 6, get_int_fn, &status ) );
    CHECK( status == 1 );   /* InvalidServiceName, as Windows starts it */
    IUnknown_Release( (IUnknown *)result );
}

static void test_media_encoding_properties(void)
{
    static const GUID IID_IVideoEncodingPropertiesStatics_t = {0x3ce14d44,0x1dc5,0x43db,{0x9f,0x38,0xeb,0xeb,0xf9,0x01,0x52,0xcb}};
    static const GUID IID_IAudioEncodingPropertiesStatics_t = {0x0cad332c,0xebe9,0x4527,{0xb3,0x6d,0xe4,0x2a,0x13,0xcf,0x38,0xdb}};
    static const GUID IID_ITimedMetadataEncodingPropertiesStatics_t = {0x6629bb67,0x6e55,0x5643,{0x89,0xa0,0x7a,0x7e,0x8d,0x85,0xb5,0x2c}};
    static const GUID IID_IMediaEncodingProperties_t = {0xb4002af6,0xacd4,0x4e5a,{0xa2,0x4b,0x5d,0x74,0x98,0xa8,0xb8,0xc4}};
    typedef HRESULT (WINAPI *create_fn)(void *, void **);
    typedef HRESULT (WINAPI *audio_fn)(void *, UINT32, UINT32, UINT32, void **);
    typedef HRESULT (WINAPI *string_fn)(void *, HSTRING *);
    typedef HRESULT (WINAPI *object_fn)(void *, void **);
    typedef HRESULT (WINAPI *size_fn)(void *, UINT32 *);
    void *video = factory( L"Windows.Media.MediaProperties.VideoEncodingProperties", &IID_IVideoEncodingPropertiesStatics_t );
    void *audio = factory( L"Windows.Media.MediaProperties.AudioEncodingProperties", &IID_IAudioEncodingPropertiesStatics_t );
    void *timed = factory( L"Windows.Media.MediaProperties.TimedMetadataEncodingProperties", &IID_ITimedMetadataEncodingPropertiesStatics_t );
    void *props = NULL, *media = NULL, *set = NULL;
    HSTRING str = NULL;
    UINT32 size = 0;

    CHECK( video != NULL && audio != NULL && timed != NULL );
    if (!video || !audio || !timed) return;

    /* H.264: Windows' subtype name, main profile, the attributes in its MediaPropertySet */
    OK( VCALL( video, 6, create_fn, &props ) );
    if (props)
    {
        OK( IUnknown_QueryInterface( (IUnknown *)props, &IID_IMediaEncodingProperties_t, &media ) );
        if (media)
        {
            OK( VCALL( media, 9, string_fn, &str ) );
            CHECK( !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"H264ES" ) );
            WindowsDeleteString( str ); str = NULL;
            OK( VCALL( media, 7, string_fn, &str ) );
            CHECK( !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"Video" ) );
            WindowsDeleteString( str ); str = NULL;
            OK( VCALL( media, 6, object_fn, &set ) );
            if (set)
            {
                OK( VCALL( set, 7, size_fn, &size ) );
                CHECK( size >= 4 );
                IUnknown_Release( (IUnknown *)set ); set = NULL;
            }
            IUnknown_Release( (IUnknown *)media ); media = NULL;
        }
        IUnknown_Release( (IUnknown *)props ); props = NULL;
    }

    /* PCM: an uncompressed audio format */
    OK( VCALL( audio, 9, audio_fn, 44100, 2, 16, &props ) );
    if (props)
    {
        OK( IUnknown_QueryInterface( (IUnknown *)props, &IID_IMediaEncodingProperties_t, &media ) );
        if (media)
        {
            OK( VCALL( media, 9, string_fn, &str ) );
            CHECK( !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"PCM" ) );
            WindowsDeleteString( str ); str = NULL;
            IUnknown_Release( (IUnknown *)media ); media = NULL;
        }
        IUnknown_Release( (IUnknown *)props ); props = NULL;
    }

    /* subtitles: TimedMetadataEncodingProperties are "Binary" */
    OK( VCALL( timed, 7, create_fn, &props ) );
    if (props)
    {
        OK( IUnknown_QueryInterface( (IUnknown *)props, &IID_IMediaEncodingProperties_t, &media ) );
        if (media)
        {
            OK( VCALL( media, 7, string_fn, &str ) );
            CHECK( !wcscmp( WindowsGetStringRawBuffer( str, NULL ), L"Binary" ) );
            WindowsDeleteString( str ); str = NULL;
            OK( VCALL( media, 9, string_fn, &str ) );
            CHECK( !wcsicmp( WindowsGetStringRawBuffer( str, NULL ), L"Srt" ) );
            WindowsDeleteString( str ); str = NULL;
            IUnknown_Release( (IUnknown *)media ); media = NULL;
        }
        IUnknown_Release( (IUnknown *)props ); props = NULL;
    }

    IUnknown_Release( (IUnknown *)video );
    IUnknown_Release( (IUnknown *)audio );
    IUnknown_Release( (IUnknown *)timed );
}

static void test_media_frames(void)
{
    static const GUID IID_IVideoFrameFactory_t = {0x014b6d69,0x2228,0x4c92,{0x92,0xff,0x50,0xc3,0x80,0xd3,0xe7,0x76}};
    static const GUID IID_IVideoFrameStatics_t = {0xab2a556f,0x6111,0x4b33,{0x8e,0xc3,0x2b,0x20,0x9a,0x02,0xe1,0x7a}};
    static const GUID IID_IMediaFrame_t = {0xbfb52f8c,0x5943,0x47d8,{0x8e,0x10,0x05,0x30,0x8a,0xa5,0xfb,0xd0}};
    static const GUID IID_IAudioFrameFactory_t = {0x91a90ade,0x2422,0x40a6,{0xb9,0xad,0x30,0xd0,0x24,0x04,0x31,0x7d}};
    void *frames = factory( L"Windows.Media.VideoFrame", &IID_IVideoFrameFactory_t );
    void *frame_statics = factory( L"Windows.Media.VideoFrame", &IID_IVideoFrameStatics_t );
    void *audio_frames = factory( L"Windows.Media.AudioFrame", &IID_IAudioFrameFactory_t );
    void *frame = NULL, *nv12 = NULL, *media = NULL, *surface_frame = NULL, *back = NULL, *action = NULL;
    void *audio = NULL, *audio_buffer = NULL, *properties = NULL, *surface = NULL;
    ISoftwareBitmap *bitmap = NULL, *converted = NULL;
    IMemoryBuffer *memory = NULL;
    IMemoryBufferReference *reference = NULL;
    UINT32 capacity = 0, length = 0;
    HSTRING type = NULL;
    BYTE *bytes;

    OK( VCALL( frames, 6, HRESULT (WINAPI *)(void *, INT32, INT32, INT32, void **), BitmapPixelFormat_Bgra8, 4, 4, &frame ) );
    OK( VCALL( frame, 6, get_ptr_fn, (void **)&bitmap ) );   /* SoftwareBitmap */
    CHECK( bitmap != NULL );
    if (!bitmap) return;
    bytes = bitmap_bytes( bitmap, &capacity, NULL );
    CHECK( capacity == 64 );
    if (bytes) { memset( bytes, 0, 64 ); bytes[2] = 255; bytes[3] = 255; }   /* a red first pixel */
    OK( IUnknown_QueryInterface( (IUnknown *)frame, &IID_IMediaFrame_t, &media ) );
    OK( VCALL( media, 6, HRESULT (WINAPI *)(void *, HSTRING *), &type ) );
    CHECK( type && !wcscmp( raw( type ), L"Video" ) );
    OK( VCALL( media, 16, get_ptr_fn, &properties ) );   /* ExtendedProperties */
    CHECK( properties != NULL );

    /* a copy converts: into an Nv12 frame of another size */
    OK( VCALL( frames, 6, HRESULT (WINAPI *)(void *, INT32, INT32, INT32, void **), BitmapPixelFormat_Nv12, 8, 8, &nv12 ) );
    OK( VCALL( frame, 7, HRESULT (WINAPI *)(void *, void *, void **), nv12, &action ) );   /* CopyToAsync */
    OK( wait_async( action ) );
    OK( VCALL( nv12, 6, get_ptr_fn, (void **)&converted ) );
    bytes = converted ? bitmap_bytes( converted, &capacity, NULL ) : NULL;
    CHECK( capacity == 8 * 8 * 3 / 2 && bytes && bytes[0] > 50 && bytes[0] < 100 );   /* red's luma, scaled up */

    /* a surface-backed frame: no SoftwareBitmap; copies go through the texture */
    if (SUCCEEDED(VCALL( frame_statics, 6, HRESULT (WINAPI *)(void *, INT32, INT32, INT32, void **), 87, 4, 4,
                         &surface_frame )))
    {
        void *got = (void *)1;
        OK( VCALL( surface_frame, 6, get_ptr_fn, &got ) );
        CHECK( got == NULL );
        OK( VCALL( surface_frame, 8, get_ptr_fn, &surface ) );
        CHECK( surface != NULL );
        OK( VCALL( frame, 7, HRESULT (WINAPI *)(void *, void *, void **), surface_frame, &action ) );
        OK( VCALL( frames, 6, HRESULT (WINAPI *)(void *, INT32, INT32, INT32, void **), BitmapPixelFormat_Bgra8, 4, 4, &back ) );
        OK( VCALL( surface_frame, 7, HRESULT (WINAPI *)(void *, void *, void **), back, &action ) );
        OK( VCALL( back, 6, get_ptr_fn, (void **)&converted ) );
        bytes = converted ? bitmap_bytes( converted, &capacity, NULL ) : NULL;
        CHECK( bytes && bytes[2] == 255 && bytes[3] == 255 );
    }
    else printf( "no Direct3D device: surface-backed frames not tested\n" );

    /* AudioFrame: a buffer of samples */
    OK( VCALL( audio_frames, 6, HRESULT (WINAPI *)(void *, UINT32, void **), 16, &audio ) );
    OK( VCALL( audio, 6, HRESULT (WINAPI *)(void *, INT32, void **), 1, &audio_buffer ) );   /* LockBuffer */
    OK( VCALL( audio_buffer, 6, get_uint_fn, &capacity ) );
    OK( VCALL( audio_buffer, 7, get_uint_fn, &length ) );
    CHECK( capacity == 16 && length == 16 );
    OK( VCALL( audio_buffer, 8, HRESULT (WINAPI *)(void *, UINT32), 8 ) );
    CHECK( VCALL( audio_buffer, 8, HRESULT (WINAPI *)(void *, UINT32), 17 ) == E_INVALIDARG );
    OK( IUnknown_QueryInterface( (IUnknown *)audio_buffer, &IID_IMemoryBuffer, (void **)&memory ) );
    OK( IMemoryBuffer_CreateReference( memory, &reference ) );
    OK( IMemoryBufferReference_get_Capacity( reference, &capacity ) );
    CHECK( capacity == 16 );
}

/* WINE_UWP_GAMERPIC and WINE_UWP_XBL_DENY: the fake Xbox Live gives the player's picture and takes privileges away;
 * a XAML BitmapImage of an Xbox Live picture URL shows it */
static void test_xbl_gamerpic( const WCHAR *dir )
{
    typedef BOOL (CDECL *fake_fn)( const WCHAR *, const WCHAR *, const char *, size_t, DWORD *, char **, size_t * );
    typedef void (CDECL *free_fn)( void * );
    HMODULE msxml = LoadLibraryW( L"msxml3.dll" );
    fake_fn fake = msxml ? (fake_fn)GetProcAddress( msxml, "__wine_xbl_fake_response" ) : NULL;
    free_fn fake_free = msxml ? (free_fn)GetProcAddress( msxml, "__wine_xbl_fake_free" ) : NULL;
    IUriRuntimeClassFactory *uris = factory( L"Windows.Foundation.Uri", &IID_IUriRuntimeClassFactory );
    const WCHAR *png = write_png( dir );
    IBitmapSource *source = NULL;
    IUriRuntimeClass *uri = NULL;
    IBitmapImage *image;
    char *body = NULL, file_bytes[512];
    size_t len = 0;
    DWORD status = 0, got = 0;
    INT32 width = 0;
    HANDLE f;

    CHECK( fake && fake_free );
    if (!fake || !fake_free) return;
    f = CreateFileW( png, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL );
    ReadFile( f, file_bytes, sizeof(file_bytes), &got, NULL );
    CloseHandle( f );

    /* no picture set: the default gamer picture, a PNG */
    SetEnvironmentVariableW( L"WINE_UWP_GAMERPIC", NULL );
    CHECK( fake( L"GET", L"https://images-eds-ssl.xboxlive.com/image?url=gamerpic&format=png&w=64&h=64", NULL, 0, &status, &body, &len ) );
    CHECK( status == 200 && len > 8 && body && !memcmp( body, "\x89PNG", 4 ) );
    fake_free( body );
    /* the player's picture, for the gamer picture URLs only */
    SetEnvironmentVariableW( L"WINE_UWP_GAMERPIC", png );
    CHECK( fake( L"GET", L"https://images-eds-ssl.xboxlive.com/image?url=gamerpic&format=png&w=64&h=64", NULL, 0, &status, &body, &len ) );
    CHECK( status == 200 && len == got && !memcmp( body, file_bytes, got ) );
    fake_free( body );
    CHECK( fake( L"GET", L"https://images-eds-ssl.xboxlive.com/image?url=achievement123", NULL, 0, &status, &body, &len ) );
    CHECK( len > 0 && len < 100 );
    fake_free( body );

    /* a XAML image of the picture's URL */
    image = activate( L"Windows.UI.Xaml.Media.Imaging.BitmapImage", &IID_IBitmapImage );
    OK( IUriRuntimeClassFactory_CreateUri( uris, hs( L"https://images-eds-ssl.xboxlive.com/image?url=default&format=png" ), &uri ) );
    OK( IBitmapImage_put_UriSource( image, uri ) );
    OK( IBitmapImage_QueryInterface( image, &IID_IBitmapSource, (void **)&source ) );
    OK( IBitmapSource_get_PixelWidth( source, &width ) );
    CHECK( width == 2 );
    SetEnvironmentVariableW( L"WINE_UWP_GAMERPIC", NULL );

    /* privileges taken away: multiplayer sessions (254) and communications (252) */
    SetEnvironmentVariableW( L"WINE_UWP_XBL_DENY", L"254 252" );
    CHECK( fake( L"POST", L"https://xsts.auth.xboxlive.com/xsts/authorize", "{}", 2, &status, &body, &len ) );
    CHECK( body && strstr( body, "\"prv\":\"185 " ) && !strstr( body, " 254" ) && !strstr( body, " 252 " ) && strstr( body, " 255\"" ) );
    fake_free( body );
    SetEnvironmentVariableW( L"WINE_UWP_XBL_DENY", NULL );
    CHECK( fake( L"POST", L"https://xsts.auth.xboxlive.com/xsts/authorize", "{}", 2, &status, &body, &len ) );
    CHECK( body && strstr( body, " 252 254 255\"" ) );
    fake_free( body );
    IBitmapSource_Release( source );
    IUriRuntimeClass_Release( uri );
    IBitmapImage_Release( image );
    IUriRuntimeClassFactory_Release( uris );
}

static void test_bitmaps( const WCHAR *dir )
{
    IWriteableBitmapFactory *bitmaps = factory( L"Windows.UI.Xaml.Media.Imaging.WriteableBitmap", &IID_IWriteableBitmapFactory );
    IBitmapSource *bitmap_source = NULL, *image_source = NULL;
    IAsyncAction *action = NULL;
    IBitmapImage *image;
    IWriteableBitmap *bitmap = NULL;
    IBufferByteAccess *access = NULL;
    IBuffer *buffer = NULL;
    const WCHAR *png = write_png( dir );
    UINT32 length = 0;
    INT32 width = 0, height = 0;
    BYTE *bytes = NULL;

    CHECK( IWriteableBitmapFactory_CreateInstanceWithDimensions( bitmaps, 0, 4, &bitmap ) == E_INVALIDARG );
    OK( IWriteableBitmapFactory_CreateInstanceWithDimensions( bitmaps, 4, 3, &bitmap ) );
    OK( IWriteableBitmap_get_PixelBuffer( bitmap, &buffer ) );
    OK( IBuffer_get_Length( buffer, &length ) );
    CHECK( length == 4 * 3 * 4 );
    OK( IWriteableBitmap_Invalidate( bitmap ) );
    OK( IWriteableBitmap_QueryInterface( bitmap, &IID_IBitmapSource, (void **)&bitmap_source ) );
    OK( IBitmapSource_get_PixelWidth( bitmap_source, &width ) );
    CHECK( width == 4 );

    /* SetSource replaces the pixels with the picture's */
    OK( IBitmapSource_SetSource( bitmap_source, open_file_stream( png ) ) );
    OK( IBitmapSource_get_PixelWidth( bitmap_source, &width ) );
    OK( IBitmapSource_get_PixelHeight( bitmap_source, &height ) );
    CHECK( width == 2 && height == 2 );
    IBuffer_Release( buffer );
    OK( IWriteableBitmap_get_PixelBuffer( bitmap, &buffer ) );
    OK( IBuffer_QueryInterface( buffer, &IID_IBufferByteAccess, (void **)&access ) );
    OK( IBufferByteAccess_Buffer( access, &bytes ) );
    CHECK( bytes && bytes[2] == 255 && bytes[3] == 255 );    /* red, opaque */
    CHECK( bytes && bytes[5] == 255 );                       /* green */
    CHECK( bytes && bytes[15] == 0 );                        /* transparent */

    image = activate( L"Windows.UI.Xaml.Media.Imaging.BitmapImage", &IID_IBitmapImage );
    OK( IBitmapImage_QueryInterface( image, &IID_IBitmapSource, (void **)&image_source ) );
    OK( IBitmapSource_SetSourceAsync( image_source, open_file_stream( png ), &action ) );
    OK( wait_async( action ) );
    OK( IBitmapSource_get_PixelWidth( image_source, &width ) );
    CHECK( width == 2 );
}

static void test_character_groupings(void)
{
    static const struct { const WCHAR *text, *label; } tests[] =
    {
        { L"apple", L"A" }, { L"Zebra", L"Z" }, { L"\x00c9t\x00e9", L"E" }, { L"\x00f8re", L"O" }, { L"2Pac", L"#" },
        { L"!!!", L"&" }, { L"", L"&" }, { L"\x0391\x03bb\x03c6\x03b1", L"\xd83c\xdf10" },
    };
    ICharacterGroupings *groupings = activate( L"Windows.Globalization.Collation.CharacterGroupings", &IID_ICharacterGroupings );
    IVectorView_CharacterGrouping *view = NULL;
    IIterable_CharacterGrouping *iterable = NULL;
    IIterator_CharacterGrouping *iterator = NULL;
    ICharacterGrouping *group = NULL;
    HSTRING label = NULL;
    UINT32 size = 0, i, count = 0;
    boolean has = FALSE;

    for (i = 0; i < ARRAY_SIZE(tests); i++)
    {
        OK( ICharacterGroupings_Lookup( groupings, hs( tests[i].text ), &label ) );
        CHECK( !wcscmp( raw( label ), tests[i].label ) );
    }
    OK( ICharacterGroupings_QueryInterface( groupings, &IID_IVectorView_CharacterGrouping, (void **)&view ) );
    OK( IVectorView_CharacterGrouping_get_Size( view, &size ) );
    CHECK( size == 29 );
    OK( IVectorView_CharacterGrouping_GetAt( view, 2, &group ) );
    OK( ICharacterGrouping_get_Label( group, &label ) );
    CHECK( !wcscmp( raw( label ), L"A" ) );
    OK( ICharacterGroupings_QueryInterface( groupings, &IID_IIterable_CharacterGrouping, (void **)&iterable ) );
    OK( IIterable_CharacterGrouping_First( iterable, &iterator ) );
    for (IIterator_CharacterGrouping_get_HasCurrent( iterator, &has ); has; IIterator_CharacterGrouping_MoveNext( iterator, &has ))
        count++;
    CHECK( count == size );
}

static IIterable_HSTRING *languages( const WCHAR *tag )
{
    IVector_HSTRING *vector = NULL;
    IIterable_HSTRING *iterable = NULL;
    IFileOpenPicker *picker = activate( L"Windows.Storage.Pickers.FileOpenPicker", &IID_IFileOpenPicker );   /* a string vector */

    IFileOpenPicker_get_FileTypeFilter( picker, &vector );
    IVector_HSTRING_Append( vector, hs( tag ) );
    IVector_HSTRING_QueryInterface( vector, &IID_IIterable_HSTRING, (void **)&iterable );
    return iterable;
}

static void check_format( INumberFormatter *formatter, double value, const WCHAR *expect, int line )
{
    HSTRING s = NULL;
    checks++;
    if (FAILED(INumberFormatter_FormatDouble( formatter, value, &s )) || wcscmp( raw( s ), expect ))
    {
        printf( "FAIL line %d: %g gave %ls, not %ls\n", line, value, s ? raw( s ) : L"(fail)", expect );
        failures++;
    }
}

static void test_decimal_formatter(void)
{
    IDecimalFormatterFactory *formatters = factory( L"Windows.Globalization.NumberFormatting.DecimalFormatter", &IID_IDecimalFormatterFactory );
    INumberFormatter *us = NULL, *de = NULL, *plain = activate( L"Windows.Globalization.NumberFormatting.DecimalFormatter", &IID_INumberFormatter );
    INumberFormatterOptions *options = NULL;
    ISignificantDigitsOption *significant = NULL;
    ISignedZeroOption *zero = NULL;
    INumberParser *parser = NULL;
    IReference_DOUBLE *number = NULL;
    IReference_INT64 *integer = NULL;
    HSTRING s = NULL;
    DOUBLE d = 0;
    INT64 i = 0;

    CHECK( plain != NULL );
    OK( IDecimalFormatterFactory_CreateDecimalFormatter( formatters, languages( L"en-US" ), hs( L"US" ), &us ) );
    check_format( us, 1234567.25, L"1234567.25", __LINE__ );
    check_format( us, 0.5, L"0.5", __LINE__ );
    check_format( us, -3, L"-3", __LINE__ );
    check_format( us, -0.0, L"0", __LINE__ );
    OK( INumberFormatter_QueryInterface( us, &IID_INumberFormatterOptions, (void **)&options ) );
    OK( INumberFormatterOptions_put_IsGrouped( options, TRUE ) );
    OK( INumberFormatterOptions_put_FractionDigits( options, 2 ) );
    check_format( us, 1234567.5, L"1,234,567.50", __LINE__ );
    check_format( us, 999, L"999.00", __LINE__ );
    OK( INumberFormatterOptions_put_IntegerDigits( options, 3 ) );
    check_format( us, 7, L"007.00", __LINE__ );
    OK( INumberFormatterOptions_put_IntegerDigits( options, 1 ) );
    OK( INumberFormatterOptions_put_FractionDigits( options, 0 ) );
    OK( INumberFormatterOptions_put_IsDecimalPointAlwaysDisplayed( options, TRUE ) );
    check_format( us, 12, L"12.", __LINE__ );
    OK( INumberFormatterOptions_put_IsDecimalPointAlwaysDisplayed( options, FALSE ) );
    OK( INumberFormatter_QueryInterface( us, &IID_ISignedZeroOption, (void **)&zero ) );
    OK( ISignedZeroOption_put_IsZeroSigned( zero, TRUE ) );
    check_format( us, -0.0, L"-0", __LINE__ );
    OK( INumberFormatter_QueryInterface( us, &IID_ISignificantDigitsOption, (void **)&significant ) );
    OK( ISignificantDigitsOption_put_SignificantDigits( significant, 4 ) );
    check_format( us, 1.5, L"1.500", __LINE__ );
    check_format( us, 12345, L"12,345", __LINE__ );
    OK( INumberFormatter_FormatInt( us, -1234, &s ) );
    CHECK( !wcscmp( raw( s ), L"-1,234" ) );
    OK( INumberFormatterOptions_get_ResolvedLanguage( options, &s ) );
    CHECK( !wcscmp( raw( s ), L"en-US" ) );

    OK( INumberFormatter_QueryInterface( us, &IID_INumberParser, (void **)&parser ) );
    OK( INumberParser_ParseDouble( parser, hs( L"1,234.5" ), &number ) );
    CHECK( number != NULL );
    if (number) { OK( IReference_DOUBLE_get_Value( number, &d ) ); CHECK( d == 1234.5 ); }
    OK( INumberParser_ParseInt( parser, hs( L"-42" ), &integer ) );
    CHECK( integer != NULL );
    if (integer) { OK( IReference_INT64_get_Value( integer, &i ) ); CHECK( i == -42 ); }
    OK( INumberParser_ParseInt( parser, hs( L"4.2" ), &integer ) );
    CHECK( !integer );
    OK( INumberParser_ParseDouble( parser, hs( L"abc" ), &number ) );
    CHECK( !number );

    OK( IDecimalFormatterFactory_CreateDecimalFormatter( formatters, languages( L"de-DE" ), hs( L"" ), &de ) );
    OK( INumberFormatter_QueryInterface( de, &IID_INumberFormatterOptions, (void **)&options ) );
    OK( INumberFormatterOptions_put_IsGrouped( options, TRUE ) );
    check_format( de, 1234567.25, L"1.234.567,25", __LINE__ );
}

static void test_language_and_view(void)
{
    ILanguageStatics *statics = factory( L"Windows.Globalization.Language", &IID_ILanguageStatics );
    IUIViewSettingsStatics *view_statics = factory( L"Windows.UI.ViewManagement.UIViewSettings", &IID_IUIViewSettingsStatics );
    BOOLEAN well_formed = FALSE;
    HSTRING tag = NULL;

    OK( ILanguageStatics_IsWellFormed( statics, hs( L"en-US" ), &well_formed ) );
    CHECK( well_formed );
    OK( ILanguageStatics_IsWellFormed( statics, hs( L"zh-Hant-TW" ), &well_formed ) );
    CHECK( well_formed );
    OK( ILanguageStatics_IsWellFormed( statics, hs( L"x-private" ), &well_formed ) );
    CHECK( well_formed );
    OK( ILanguageStatics_IsWellFormed( statics, hs( L"e" ), &well_formed ) );
    CHECK( !well_formed );
    OK( ILanguageStatics_IsWellFormed( statics, hs( L"en--US" ), &well_formed ) );
    CHECK( !well_formed );
    OK( ILanguageStatics_IsWellFormed( statics, hs( L"toolongsubtag" ), &well_formed ) );
    CHECK( !well_formed );
    OK( ILanguageStatics_get_CurrentInputMethodLanguageTag( statics, &tag ) );
    CHECK( WindowsGetStringLen( tag ) >= 2 );
    CHECK( view_statics != NULL );
}

static void test_xaml_statics(void)
{
    IFrameworkElementStatics2 *element2 = factory( L"Windows.UI.Xaml.FrameworkElement", &IID_IFrameworkElementStatics2 );
    IFrameworkElementStatics *element = factory( L"Windows.UI.Xaml.FrameworkElement", &IID_IFrameworkElementStatics );
    IFlyoutBaseStatics *flyout_statics = factory( L"Windows.UI.Xaml.Controls.Primitives.FlyoutBase", &IID_IFlyoutBaseStatics );
    IFlyoutBaseFactory *flyout_factory = factory( L"Windows.UI.Xaml.Controls.Primitives.FlyoutBase", &IID_IFlyoutBaseFactory );
    IDependencyProperty *theme = NULL, *width = NULL, *again = NULL;
    IFlyoutBase *flyout = NULL;
    IInspectable *inner = NULL, *unused = NULL;
    FlyoutPlacementMode placement;
    HSTRING name = NULL;

    OK( IFrameworkElementStatics2_get_RequestedThemeProperty( element2, &theme ) );
    CHECK( theme != NULL );
    OK( IFrameworkElementStatics_get_WidthProperty( element, &width ) );
    OK( IFrameworkElementStatics_get_WidthProperty( element, &again ) );
    CHECK( width && width == again && width != theme );
    OK( IFlyoutBaseStatics_get_PlacementProperty( flyout_statics, &again ) );
    CHECK( again != NULL );

    OK( IFlyoutBaseFactory_CreateInstance( flyout_factory, NULL, &inner, &flyout ) );
    OK( IFlyoutBase_GetRuntimeClassName( flyout, &name ) );
    CHECK( !wcscmp( raw( name ), L"Windows.UI.Xaml.Controls.Primitives.FlyoutBase" ) );
    CHECK( IFlyoutBase_QueryInterface( flyout, &IID_IFlyout, (void **)&unused ) == E_NOINTERFACE );
    OK( IFlyoutBase_put_Placement( flyout, FlyoutPlacementMode_Bottom ) );
    OK( IFlyoutBase_get_Placement( flyout, &placement ) );
    CHECK( placement == FlyoutPlacementMode_Bottom );
    IFlyoutBase_Release( flyout );
}

static void test_xaml_binding(void)
{
    IBindingFactory *bindings = factory( L"Windows.UI.Xaml.Data.Binding", &IID_IBindingFactory );
    IPropertyPathFactory *paths = factory( L"Windows.UI.Xaml.PropertyPath", &IID_IPropertyPathFactory );
    IRelativeSourceFactory *sources = factory( L"Windows.UI.Xaml.Data.RelativeSource", &IID_IRelativeSourceFactory );
    IBindingOperationsStatics *operations = factory( L"Windows.UI.Xaml.Data.BindingOperations", &IID_IBindingOperationsStatics );
    IFrameworkElementStatics *element_statics = factory( L"Windows.UI.Xaml.FrameworkElement", &IID_IFrameworkElementStatics );
    IFrameworkElement *block = activate( L"Windows.UI.Xaml.Controls.TextBlock", &IID_IFrameworkElement );
    IPropertyPath *path = NULL, *got_path = NULL;
    IRelativeSource *source = NULL, *got_source = NULL;
    IInspectable *inner = NULL, *object = NULL;
    IDependencyProperty *width = NULL;
    IBindingBase *base = NULL;
    IBinding2 *binding2 = NULL;
    IBinding *binding = NULL;
    RelativeSourceMode source_mode;
    BindingMode mode;
    HSTRING s = NULL;

    OK( IBindingFactory_CreateInstance( bindings, NULL, &inner, &binding ) );
    CHECK( !inner );
    OK( IBinding_GetRuntimeClassName( binding, &s ) );
    CHECK( !wcscmp( raw( s ), L"Windows.UI.Xaml.Data.Binding" ) );
    OK( IPropertyPathFactory_CreateInstance( paths, hs( L"Item.Name" ), &path ) );
    OK( IBinding_put_Path( binding, path ) );
    OK( IBinding_get_Path( binding, &got_path ) );
    OK( IPropertyPath_get_Path( got_path, &s ) );
    CHECK( !wcscmp( raw( s ), L"Item.Name" ) );
    OK( IBinding_get_Mode( binding, &mode ) );
    CHECK( mode == BindingMode_OneWay );
    OK( IBinding_put_Mode( binding, BindingMode_TwoWay ) );
    OK( IBinding_get_Mode( binding, &mode ) );
    CHECK( mode == BindingMode_TwoWay );
    OK( IBinding_put_ElementName( binding, hs( L"Header" ) ) );
    OK( IBinding_get_ElementName( binding, &s ) );
    CHECK( !wcscmp( raw( s ), L"Header" ) );
    OK( IBinding_put_Source( binding, (IInspectable *)path ) );
    OK( IBinding_get_Source( binding, &object ) );
    CHECK( object == (IInspectable *)path );
    OK( IBinding_put_Source( binding, NULL ) );
    OK( IBinding_get_Source( binding, &object ) );
    CHECK( !object );
    OK( IBinding_QueryInterface( binding, &IID_IBinding2, (void **)&binding2 ) );
    OK( IBinding2_put_FallbackValue( binding2, (IInspectable *)path ) );
    OK( IBinding2_get_FallbackValue( binding2, &object ) );
    CHECK( object == (IInspectable *)path );
    OK( IBinding_QueryInterface( binding, &IID_IBindingBase, (void **)&base ) );

    OK( IRelativeSourceFactory_CreateInstance( sources, NULL, &inner, &source ) );
    OK( IRelativeSource_put_Mode( source, RelativeSourceMode_Self ) );
    OK( IRelativeSource_get_Mode( source, &source_mode ) );
    CHECK( source_mode == RelativeSourceMode_Self );
    OK( IBinding_put_RelativeSource( binding, source ) );
    OK( IBinding_get_RelativeSource( binding, &got_source ) );
    CHECK( got_source == source );

    OK( IFrameworkElementStatics_get_WidthProperty( element_statics, &width ) );
    CHECK( block != NULL );
    if (block)
    {
        OK( IFrameworkElement_SetBinding( block, width, base ) );
        OK( IBindingOperationsStatics_SetBinding( operations, (IDependencyObject *)block, width, base ) );
        CHECK( IFrameworkElement_SetBinding( block, width, (IBindingBase *)path ) == E_INVALIDARG );
    }
}

static void test_state_trigger_and_identifiers(void)
{
    IStateTriggerBaseFactory *triggers = factory( L"Windows.UI.Xaml.StateTriggerBase", &IID_IStateTriggerBaseFactory );
    ICalendarIdentifiersStatics *calendars = factory( L"Windows.Globalization.CalendarIdentifiers", &IID_ICalendarIdentifiersStatics );
    ICalendarIdentifiersStatics3 *calendars3 = factory( L"Windows.Globalization.CalendarIdentifiers", &IID_ICalendarIdentifiersStatics3 );
    IClockIdentifiersStatics *clocks = factory( L"Windows.Globalization.ClockIdentifiers", &IID_IClockIdentifiersStatics );
    IStateTriggerBaseProtected *protected = NULL;
    IStateTriggerBase *trigger = NULL;
    IInspectable *inner = NULL;
    HSTRING s = NULL;

    OK( IStateTriggerBaseFactory_CreateInstance( triggers, NULL, &inner, &trigger ) );
    OK( IStateTriggerBase_GetRuntimeClassName( trigger, &s ) );
    CHECK( !wcscmp( raw( s ), L"Windows.UI.Xaml.StateTriggerBase" ) );
    OK( IStateTriggerBase_QueryInterface( trigger, &IID_IStateTriggerBaseProtected, (void **)&protected ) );
    OK( IStateTriggerBaseProtected_SetActive( protected, TRUE ) );
    OK( IStateTriggerBaseProtected_SetActive( protected, FALSE ) );

    OK( ICalendarIdentifiersStatics_get_Gregorian( calendars, &s ) );
    CHECK( !wcscmp( raw( s ), L"GregorianCalendar" ) );
    OK( ICalendarIdentifiersStatics3_get_ChineseLunar( calendars3, &s ) );
    CHECK( !wcscmp( raw( s ), L"ChineseLunarCalendar" ) );
    OK( IClockIdentifiersStatics_get_TwentyFourHour( clocks, &s ) );
    CHECK( !wcscmp( raw( s ), L"24HourClock" ) );
}

/* a control without its own IControl (ListView) gets the generated one: its properties keep their values */
static void test_generic_control(void)
{
    IXamlReaderStatics *reader;
    IInspectable *loaded;
    IControl *control;
    boolean b = TRUE;
    INT32 index = 0;

    control = activate( L"Windows.UI.Xaml.Controls.ListView", &IID_IControl );
    OK( IControl_put_IsTabStop( control, FALSE ) );
    OK( IControl_get_IsTabStop( control, &b ) );
    CHECK( !b );
    OK( IControl_put_TabIndex( control, 7 ) );
    OK( IControl_get_TabIndex( control, &index ) );
    CHECK( index == 7 );
    OK( IControl_ApplyTemplate( control, &b ) );
    IControl_Release( control );

    /* a ListView's or GridView's Padding: kept from code and from markup */
    control = activate( L"Windows.UI.Xaml.Controls.GridView", &IID_IControl );
    if (control)
    {
        Thickness t = { 1, 2, 3, 4 }, got = { 0 };
        OK( IControl_put_Padding( control, t ) );
        OK( IControl_get_Padding( control, &got ) );
        CHECK( got.Left == 1 && got.Top == 2 && got.Right == 3 && got.Bottom == 4 );
        IControl_Release( control );
    }
    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    loaded = NULL;
    OK( IXamlReaderStatics_Load( reader, hs( L"<GridView xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                                             L"Padding=\"4,6,8,10\"/>" ), &loaded ) );
    if (loaded && SUCCEEDED(IInspectable_QueryInterface( loaded, &IID_IControl, (void **)&control )))
    {
        Thickness got = { 0 };
        OK( IControl_get_Padding( control, &got ) );
        CHECK( got.Left == 4 && got.Top == 6 && got.Right == 8 && got.Bottom == 10 );
        IControl_Release( control );
    }
    if (loaded) IInspectable_Release( loaded );
    IXamlReaderStatics_Release( reader );
}

/* storyboards, animations and easing functions made in code */
static void test_code_animations(void)
{
    static const GUID IID_IDoubleAnimation_ = {0x7e9f3d59,0x0f07,0x4bc9,{0x97,0x7d,0x03,0x76,0x3f,0xf8,0x15,0x4f}};
    static const GUID IID_IEasingFunctionBase_ = {0xc108383f,0x2c02,0x4151,{0x8e,0xcd,0x68,0xdd,0xaa,0x3f,0x0d,0x9b}};
    static const GUID IID_IStoryboardStatics_ = {0xd82f07d8,0x73d5,0x4379,{0xbd,0x48,0x7e,0x05,0x18,0x4a,0x8b,0xad}};
    typedef HRESULT (WINAPI *put_obj_fn)( void *iface, IInspectable *value );
    typedef HRESULT (WINAPI *get_obj_fn)( void *iface, IInspectable **value );
    typedef HRESULT (WINAPI *ease_fn)( void *iface, DOUBLE t, DOUBLE *value );
    typedef HRESULT (WINAPI *put_int_fn)( void *iface, INT32 value );
    typedef HRESULT (WINAPI *set_target_fn)( void *iface, IInspectable *timeline, IInspectable *target );
    typedef HRESULT (WINAPI *set_string_fn)( void *iface, IInspectable *timeline, HSTRING value );
    struct { INT64 time; INT32 type; } duration = { 0, 1 };   /* a zero TimeSpan: the end value at once */
    IPropertyValueStatics *values;
    IInspectable *anim, *ease, *timeline, *value = NULL, *statics;
    IVector_IInspectable *children;
    IStoryboard *storyboard;
    ITimeline *anim_timeline;
    IUIElement *border;
    UINT32 size = 0;
    DOUBLE d = 0;

    values = factory( L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics );
    storyboard = activate( L"Windows.UI.Xaml.Media.Animation.Storyboard", &IID_IStoryboard );
    anim = activate( L"Windows.UI.Xaml.Media.Animation.DoubleAnimation", &IID_IDoubleAnimation_ );
    ease = activate( L"Windows.UI.Xaml.Media.Animation.CubicEase", &IID_IEasingFunctionBase_ );
    border = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IUIElement );

    /* CubicEase, EaseOut by default: 1 - (1 - t)^3 */
    OK( ((ease_fn)(*(void ***)ease)[8])( ease, 0.5, &d ) );
    CHECK( fabs( d - 0.875 ) < 1e-9 );
    OK( ((put_int_fn)(*(void ***)ease)[7])( ease, 1 ) );   /* EaseIn: t^3 */
    OK( ((ease_fn)(*(void ***)ease)[8])( ease, 0.5, &d ) );
    CHECK( fabs( d - 0.125 ) < 1e-9 );

    /* To = 0.25, read back */
    OK( IPropertyValueStatics_CreateDouble( values, 0.25, &value ) );
    OK( ((put_obj_fn)(*(void ***)anim)[9])( anim, value ) );
    IInspectable_Release( value );
    value = NULL;
    OK( ((get_obj_fn)(*(void ***)anim)[8])( anim, &value ) );
    CHECK( value != NULL );
    if (value)
    {
        IPropertyValue *pv;
        OK( IInspectable_QueryInterface( value, &IID_IPropertyValue, (void **)&pv ) );
        OK( IPropertyValue_GetDouble( pv, &d ) );
        CHECK( d == 0.25 );
        IPropertyValue_Release( pv );
        IInspectable_Release( value );
    }
    OK( ((put_obj_fn)(*(void ***)anim)[13])( anim, ease ) );   /* EasingFunction */
    OK( IInspectable_QueryInterface( anim, &IID_ITimeline, (void **)&anim_timeline ) );
    OK( ((HRESULT (WINAPI *)( void *, typeof(duration) ))(*(void ***)anim_timeline)[11])( anim_timeline, duration ) );

    /* in the storyboard's Children, on the border's Opacity */
    OK( IStoryboard_get_Children( storyboard, (void *)&children ) );
    OK( IVector_IInspectable_Append( children, (IInspectable *)anim_timeline ) );
    OK( IVector_IInspectable_get_Size( children, &size ) );
    CHECK( size == 1 );
    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Media.Animation.Storyboard" ), &IID_IStoryboardStatics_, (void **)&statics ) );
    OK( ((set_target_fn)(*(void ***)statics)[12])( statics, (IInspectable *)anim_timeline, (IInspectable *)border ) );
    OK( ((set_string_fn)(*(void ***)statics)[8])( statics, (IInspectable *)anim_timeline, hs( L"Opacity" ) ) );
    OK( IStoryboard_Begin( storyboard ) );
    OK( IStoryboard_SkipToFill( storyboard ) );
    OK( IUIElement_get_Opacity( border, &d ) );
    CHECK( fabs( d - 0.25 ) < 1e-6 );

    OK( IStoryboard_QueryInterface( storyboard, &IID_ITimeline, (void **)&timeline ) );
    IInspectable_Release( timeline );
    IInspectable_Release( statics );
    IVector_IInspectable_Release( children );
    ITimeline_Release( anim_timeline );
    IUIElement_Release( border );
    IInspectable_Release( ease );
    IInspectable_Release( anim );
    IStoryboard_Release( storyboard );
    IPropertyValueStatics_Release( values );
}

/* ComboBox: a Selector with IComboBox (generated), its items in ComboBoxItems */
static void test_combo_box(void)
{
    static const GUID IID_IComboBox_ = {0xb9a8d05c,0xac97,0x47f1,{0xa5,0xf4,0x3f,0x9f,0x4d,0x4b,0x11,0x6c}};
    static const GUID IID_IComboBoxItem_ = {0x993fd6d2,0x2aae,0x4f3b,{0xb4,0x4d,0x56,0x48,0xf4,0xd0,0x61,0x14}};
    typedef HRESULT (WINAPI *get_obj_fn)( void *iface, IInspectable **value );
    typedef HRESULT (WINAPI *get_bool_fn)( void *iface, boolean *value );
    IPropertyValueStatics *values;
    IInspectable *combo, *item, *value = NULL, *loaded;
    IObservableVector_IInspectable *items;
    IVector_IInspectable *vector;
    IXamlReaderStatics *reader;
    IItemsControl *control;
    ISelector *selector;
    INT32 index = -1;
    boolean b = TRUE;
    HSTRING str;
    int i;

    values = factory( L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics );
    combo = activate( L"Windows.UI.Xaml.Controls.ComboBox", &IID_IComboBox_ );
    OK( ((get_bool_fn)(*(void ***)combo)[6])( combo, &b ) );   /* IsDropDownOpen */
    CHECK( !b );
    OK( IInspectable_QueryInterface( combo, &IID_IItemsControl, (void **)&control ) );
    OK( IItemsControl_get_Items( control, &items ) );
    OK( IObservableVector_IInspectable_QueryInterface( items, &IID_IVector_IInspectable, (void **)&vector ) );
    for (i = 0; i < 3; i++)
    {
        static const WCHAR *names[] = { L"Red", L"Green", L"Blue" };
        OK( IPropertyValueStatics_CreateString( values, hs( names[i] ), &item ) );
        OK( IVector_IInspectable_Append( vector, item ) );
        IInspectable_Release( item );
    }
    OK( IInspectable_QueryInterface( combo, &IID_ISelector, (void **)&selector ) );
    OK( ISelector_put_SelectedIndex( selector, 1 ) );
    OK( ISelector_get_SelectedIndex( selector, &index ) );
    CHECK( index == 1 );
    OK( ISelector_get_SelectedItem( selector, &value ) );
    CHECK( value != NULL );
    if (value)
    {
        IPropertyValue *pv;
        OK( IInspectable_QueryInterface( value, &IID_IPropertyValue, (void **)&pv ) );
        OK( IPropertyValue_GetString( pv, &str ) );
        CHECK( !wcscmp( raw( str ), L"Green" ) );
        IPropertyValue_Release( pv );
        IInspectable_Release( value );
    }
    value = NULL;
    OK( ((get_obj_fn)(*(void ***)combo)[12])( combo, &value ) );   /* SelectionBoxItem */
    CHECK( value != NULL );
    if (value) IInspectable_Release( value );
    ISelector_Release( selector );
    IVector_IInspectable_Release( vector );
    IObservableVector_IInspectable_Release( items );
    IItemsControl_Release( control );
    IInspectable_Release( combo );

    /* ComboBoxItems from markup, one selected */
    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs( L"<ComboBox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                                             L"<ComboBoxItem Content=\"One\"/><ComboBoxItem Content=\"Two\" IsSelected=\"True\"/>"
                                             L"</ComboBox>" ), &loaded ) );
    if (loaded)
    {
        OK( IInspectable_QueryInterface( loaded, &IID_ISelector, (void **)&selector ) );
        OK( ISelector_get_SelectedIndex( selector, &index ) );
        CHECK( index == 1 );
        OK( ISelector_get_SelectedItem( selector, &value ) );
        CHECK( value != NULL );
        if (value)
        {
            OK( IInspectable_QueryInterface( value, &IID_IComboBoxItem_, (void **)&item ) );
            if (item) IInspectable_Release( item );
            IInspectable_Release( value );
        }
        ISelector_Release( selector );
        IInspectable_Release( loaded );
    }
    item = activate( L"Windows.UI.Xaml.Controls.ComboBoxItem", &IID_IComboBoxItem_ );
    IInspectable_Release( item );
    IXamlReaderStatics_Release( reader );
    IPropertyValueStatics_Release( values );
}

/* an observable list of objects: an ItemsControl's Items */
static IInspectable *new_list(void)
{
    IItemsControl *control = activate( L"Windows.UI.Xaml.Controls.ItemsControl", &IID_IItemsControl );
    IObservableVector_IInspectable *items = NULL;
    IItemsControl_get_Items( control, &items );
    IItemsControl_Release( control );
    return (IInspectable *)items;
}

/* CollectionViewSource: its View, flat and grouped */
static void test_collection_view_source(void)
{
    static const GUID IID_ICollectionViewSource_ = {0xa66a1146,0xd2fb,0x4ead,{0xbe,0x9f,0x35,0x78,0xa4,0x66,0xdc,0xfe}};
    static const GUID IID_ICollectionView_ = {0x8be8bfe4,0xdbef,0x44df,{0x81,0x26,0xa3,0x1a,0x89,0x12,0x1d,0xdc}};
    typedef HRESULT (WINAPI *put_obj_fn)( void *iface, IInspectable *value );
    typedef HRESULT (WINAPI *get_obj_fn)( void *iface, void **value );
    typedef HRESULT (WINAPI *put_bool_fn)( void *iface, boolean value );
    typedef HRESULT (WINAPI *get_int_fn)( void *iface, INT32 *value );
    typedef HRESULT (WINAPI *move_fn)( void *iface, boolean *value );
    IInspectable *cvs, *list, *inner, *item, *view = NULL, *groups = NULL;
    IVector_IInspectable *vector, *view_vec;
    IPropertyValueStatics *values;
    UINT32 size = 0;
    INT32 pos = -2;
    boolean moved = FALSE;
    int i, j;

    values = factory( L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics );
    cvs = activate( L"Windows.UI.Xaml.Data.CollectionViewSource", &IID_ICollectionViewSource_ );
    list = new_list();   /* an observable list */
    OK( IInspectable_QueryInterface( list, &IID_IVector_IInspectable, (void **)&vector ) );
    for (i = 0; i < 3; i++)
    {
        inner = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IInspectable );
        OK( IVector_IInspectable_Append( vector, inner ) );
        IInspectable_Release( inner );
    }
    OK( ((put_obj_fn)(*(void ***)cvs)[7])( cvs, list ) );                 /* Source */
    OK( ((get_obj_fn)(*(void ***)cvs)[8])( cvs, (void **)&view ) );       /* View */
    CHECK( view != NULL );
    if (view)
    {
        OK( IInspectable_QueryInterface( view, &IID_IVector_IInspectable, (void **)&view_vec ) );
        OK( IVector_IInspectable_get_Size( view_vec, &size ) );
        CHECK( size == 3 );
        OK( ((get_int_fn)(*(void ***)view)[7])( view, &pos ) );          /* CurrentPosition */
        CHECK( pos == 0 );
        OK( ((move_fn)(*(void ***)view)[20])( view, &moved ) );          /* MoveCurrentToNext */
        CHECK( moved );
        /* the observable source grows: so does the View */
        inner = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IInspectable );
        OK( IVector_IInspectable_Append( vector, inner ) );
        IInspectable_Release( inner );
        OK( IVector_IInspectable_get_Size( view_vec, &size ) );
        CHECK( size == 4 );
        IVector_IInspectable_Release( view_vec );
        IInspectable_Release( view );
    }

    /* grouped: a list of lists */
    OK( IVector_IInspectable_Clear( vector ) );
    for (i = 0; i < 2; i++)
    {
        IVector_IInspectable *group_vec;
        IInspectable *group = new_list();
        OK( IInspectable_QueryInterface( group, &IID_IVector_IInspectable, (void **)&group_vec ) );
        for (j = 0; j < 2 + i; j++)
        {
            item = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IInspectable );
            OK( IVector_IInspectable_Append( group_vec, item ) );
            IInspectable_Release( item );
        }
        OK( IVector_IInspectable_Append( vector, group ) );
        IVector_IInspectable_Release( group_vec );
        IInspectable_Release( group );
    }
    OK( ((put_bool_fn)(*(void ***)cvs)[10])( cvs, TRUE ) );               /* IsSourceGrouped */
    view = NULL;
    OK( ((get_obj_fn)(*(void ***)cvs)[8])( cvs, (void **)&view ) );
    if (view)
    {
        OK( IInspectable_QueryInterface( view, &IID_IVector_IInspectable, (void **)&view_vec ) );
        OK( IVector_IInspectable_get_Size( view_vec, &size ) );
        CHECK( size == 5 );
        OK( ((get_obj_fn)(*(void ***)view)[10])( view, (void **)&groups ) );   /* CollectionGroups */
        if (groups)
        {
            IVector_IInspectable *groups_vec;
            OK( IInspectable_QueryInterface( groups, &IID_IVector_IInspectable, (void **)&groups_vec ) );
            OK( IVector_IInspectable_get_Size( groups_vec, &size ) );
            CHECK( size == 2 );
            IVector_IInspectable_Release( groups_vec );
            IInspectable_Release( groups );
        }
        IVector_IInspectable_Release( view_vec );
        IInspectable_Release( view );
    }
    {
        IInspectable *cv;
        CHECK( SUCCEEDED(IInspectable_QueryInterface( list, &IID_IInspectable, (void **)&cv )) );
        IInspectable_Release( cv );
        (void)IID_ICollectionView_;
    }
    IVector_IInspectable_Release( vector );
    IInspectable_Release( list );
    IInspectable_Release( cvs );
    IPropertyValueStatics_Release( values );
}

/* element classes without an implementation of their own are made as their base class, with their own name */
static void test_generic_classes(void)
{
    static const WCHAR *names[] =
    {
        L"Windows.UI.Xaml.Controls.Pivot", L"Windows.UI.Xaml.Controls.HyperlinkButton",
        L"Windows.UI.Xaml.Controls.Primitives.Popup", L"Windows.UI.Xaml.Controls.SemanticZoom",
        L"Windows.UI.Xaml.Controls.NavigationView", L"Windows.UI.Xaml.Controls.MenuFlyoutItem",
        L"Windows.UI.Xaml.Controls.ListBox", L"Windows.UI.Xaml.Controls.Primitives.PivotPanel",
    };
    IInspectable *object;
    IUIElement *ui;
    HSTRING name;
    UINT32 i;

    for (i = 0; i < ARRAY_SIZE(names); i++)
    {
        object = activate( names[i], &IID_IInspectable );
        OK( IInspectable_GetRuntimeClassName( object, &name ) );
        CHECK( !wcscmp( raw( name ), names[i] ) );
        if (wcscmp( raw( name ), names[i] )) printf( "  %ls is %ls\n", names[i], raw( name ) );
        OK( IInspectable_QueryInterface( object, &IID_IUIElement, (void **)&ui ) );
        IUIElement_Release( ui );
        IInspectable_Release( object );
    }
}

static LONG popup_events;

static HRESULT WINAPI popup_handler_QueryInterface( IEventHandler_IInspectable *iface, REFIID iid, void **out )
{
    *out = iface;
    return S_OK;
}
static ULONG WINAPI popup_handler_AddRef( IEventHandler_IInspectable *iface ) { return 2; }
static ULONG WINAPI popup_handler_Release( IEventHandler_IInspectable *iface ) { return 1; }
static HRESULT WINAPI popup_handler_Invoke( IEventHandler_IInspectable *iface, IInspectable *sender, IInspectable *args )
{
    popup_events++;
    return S_OK;
}
static const IEventHandler_IInspectableVtbl popup_handler_vtbl =
{
    popup_handler_QueryInterface, popup_handler_AddRef, popup_handler_Release, popup_handler_Invoke,
};

/* Popup: IsOpen, Child, offsets, Opened and Closed */
static void test_popup(void)
{
    IEventHandler_IInspectable handler = { &popup_handler_vtbl };
    EventRegistrationToken token;
    IXamlReaderStatics *reader;
    IInspectable *loaded;
    IUIElement *child, *got = NULL;
    IPopup *popup;
    boolean open = TRUE;
    DOUBLE d = 0;

    popup = activate( L"Windows.UI.Xaml.Controls.Primitives.Popup", &IID_IPopup );
    child = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IUIElement );
    OK( IPopup_get_IsOpen( popup, &open ) );
    CHECK( !open );
    OK( IPopup_put_Child( popup, child ) );
    OK( IPopup_get_Child( popup, &got ) );
    CHECK( got == child );
    if (got) IUIElement_Release( got );
    OK( IPopup_put_HorizontalOffset( popup, 25 ) );
    OK( IPopup_get_HorizontalOffset( popup, &d ) );
    CHECK( d == 25 );
    OK( IPopup_add_Opened( popup, &handler, &token ) );
    OK( IPopup_add_Closed( popup, &handler, &token ) );
    OK( IPopup_put_IsOpen( popup, TRUE ) );
    OK( IPopup_get_IsOpen( popup, &open ) );
    CHECK( open );
    OK( IPopup_put_IsOpen( popup, FALSE ) );
    CHECK( popup_events == 2 );
    IUIElement_Release( child );
    IPopup_Release( popup );

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs( L"<Popup xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                                             L"HorizontalOffset=\"10\" IsLightDismissEnabled=\"True\"><Border/></Popup>" ), &loaded ) );
    if (loaded)
    {
        boolean dismiss = FALSE;
        OK( IInspectable_QueryInterface( loaded, &IID_IPopup, (void **)&popup ) );
        got = NULL;
        OK( IPopup_get_Child( popup, &got ) );
        CHECK( got != NULL );
        if (got) IUIElement_Release( got );
        OK( IPopup_get_HorizontalOffset( popup, &d ) );
        CHECK( d == 10 );
        OK( IPopup_get_IsLightDismissEnabled( popup, &dismiss ) );
        CHECK( dismiss );
        IPopup_Release( popup );
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
}

/* HyperlinkButton: a ButtonBase with NavigateUri, from code and markup */
static void test_hyperlink_button(void)
{
    static const GUID IID_IHyperlinkButton_ = {0xccebaca3,0x3b5c,0x4f4c,{0x9b,0xfd,0x86,0x88,0x7b,0xc7,0x97,0x72}};
    typedef HRESULT (WINAPI *get_uri_fn)( void *iface, IUriRuntimeClass **value );
    typedef HRESULT (WINAPI *put_uri_fn)( void *iface, IUriRuntimeClass *value );
    IUriRuntimeClassFactory *uri_factory;
    IUriRuntimeClass *uri, *got = NULL;
    IXamlReaderStatics *reader;
    IInspectable *link, *loaded;
    IButtonBase *base;
    HSTRING str;

    link = activate( L"Windows.UI.Xaml.Controls.HyperlinkButton", &IID_IHyperlinkButton_ );
    OK( IInspectable_QueryInterface( link, &IID_IButtonBase, (void **)&base ) );
    IButtonBase_Release( base );
    uri_factory = factory( L"Windows.Foundation.Uri", &IID_IUriRuntimeClassFactory );
    OK( IUriRuntimeClassFactory_CreateUri( uri_factory, hs( L"https://example.com/" ), &uri ) );
    OK( ((put_uri_fn)(*(void ***)link)[7])( link, uri ) );
    OK( ((get_uri_fn)(*(void ***)link)[6])( link, &got ) );
    CHECK( got == uri );
    if (got) IUriRuntimeClass_Release( got );
    IUriRuntimeClass_Release( uri );
    IInspectable_Release( link );

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs( L"<HyperlinkButton xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
                                             L"NavigateUri=\"https://example.org/x\" Content=\"Link\"/>" ), &loaded ) );
    if (loaded)
    {
        got = NULL;
        OK( IInspectable_QueryInterface( loaded, &IID_IHyperlinkButton_, (void **)&link ) );
        OK( ((get_uri_fn)(*(void ***)link)[6])( link, &got ) );
        CHECK( got != NULL );
        if (got)
        {
            OK( IUriRuntimeClass_get_AbsoluteUri( got, &str ) );
            CHECK( !wcscmp( raw( str ), L"https://example.org/x" ) );
            IUriRuntimeClass_Release( got );
        }
        IInspectable_Release( link );
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
    IUriRuntimeClassFactory_Release( uri_factory );
}

/* ApiInformation answers from the metadata, at Windows 10 2004's contract versions */
static void test_api_information(void)
{
    static const GUID IID_IApiInformationStatics_ = {0x997439fe,0xf681,0x4a11,{0xb4,0x16,0xc1,0x3a,0x47,0xe8,0xba,0x36}};
    typedef HRESULT (WINAPI *two_fn)( void *iface, HSTRING a, HSTRING b, boolean *value );
    typedef HRESULT (WINAPI *one_fn)( void *iface, HSTRING a, boolean *value );
    typedef HRESULT (WINAPI *arity_fn)( void *iface, HSTRING a, HSTRING b, UINT32 n, boolean *value );
    typedef HRESULT (WINAPI *contract_fn)( void *iface, HSTRING a, UINT16 major, boolean *value );
    void *api;
    boolean b;

    api = factory( L"Windows.Foundation.Metadata.ApiInformation", &IID_IApiInformationStatics_ );
#define TWO( slot, t, m, expect ) do { b = !(expect); OK( ((two_fn)(*(void ***)api)[slot])( api, hs( t ), hs( m ), &b ) ); CHECK( b == (expect) ); } while (0)
    TWO( 7, L"Windows.Storage.StorageFile", L"GetFileFromPathAsync", TRUE );
    TWO( 7, L"Windows.Storage.StorageFile", L"NoSuchMethod", FALSE );
    TWO( 9, L"Windows.UI.Xaml.UIElement", L"PointerPressed", TRUE );
    TWO( 10, L"Windows.UI.Xaml.FrameworkElement", L"ActualWidth", TRUE );
    TWO( 11, L"Windows.UI.Xaml.FrameworkElement", L"ActualWidth", TRUE );    /* read-only */
    TWO( 11, L"Windows.UI.Xaml.FrameworkElement", L"Width", FALSE );
    TWO( 12, L"Windows.UI.Xaml.FrameworkElement", L"Width", TRUE );          /* writeable */
    TWO( 13, L"Windows.UI.Xaml.Visibility", L"Collapsed", TRUE );
    TWO( 13, L"Windows.UI.Xaml.Visibility", L"Hidden", FALSE );
#undef TWO
    b = FALSE;
    OK( ((arity_fn)(*(void ***)api)[8])( api, hs( L"Windows.Storage.StorageFile" ), hs( L"GetFileFromPathAsync" ), 1, &b ) );
    CHECK( b );
    OK( ((one_fn)(*(void ***)api)[6])( api, hs( L"Windows.UI.Xaml.Visibility" ), &b ) );
    CHECK( b );
    OK( ((contract_fn)(*(void ***)api)[14])( api, hs( L"Windows.Foundation.UniversalApiContract" ), 10, &b ) );
    CHECK( b );
    OK( ((contract_fn)(*(void ***)api)[14])( api, hs( L"Windows.Foundation.UniversalApiContract" ), 11, &b ) );
    CHECK( !b );
    IUnknown_Release( (IUnknown *)api );
}

/* TextBlock.Inlines: Runs, LineBreaks and Spans, from code and markup */
static void test_text_inlines(void)
{
    static const GUID IID_IRun_ = {0x59553c83,0x0e14,0x49bd,{0xb8,0x4b,0xc5,0x26,0xf3,0x03,0x43,0x49}};
    typedef HRESULT (WINAPI *put_text_fn)( void *iface, HSTRING value );
    __FIVector_1_Windows__CUI__CXaml__CDocuments__CInline *inlines;
    IVector_IInspectable *vector;
    IXamlReaderStatics *reader;
    IInspectable *run, *brk, *loaded;
    ITextBlock *tb;
    HSTRING text;

    tb = activate( L"Windows.UI.Xaml.Controls.TextBlock", &IID_ITextBlock );
    OK( ITextBlock_get_Inlines( tb, &inlines ) );
    vector = (IVector_IInspectable *)inlines;   /* IVector<Inline>: the same vtable */
    IVector_IInspectable_AddRef( vector );
    run = activate( L"Windows.UI.Xaml.Documents.Run", &IID_IRun_ );
    OK( ((put_text_fn)(*(void ***)run)[7])( run, hs( L"Hello" ) ) );   /* IRun.put_Text */
    OK( IVector_IInspectable_Append( vector, run ) );
    brk = activate( L"Windows.UI.Xaml.Documents.LineBreak", &IID_IInspectable );
    OK( IVector_IInspectable_Append( vector, brk ) );
    OK( ITextBlock_get_Text( tb, &text ) );
    CHECK( !wcscmp( raw( text ), L"Hello\n" ) );
    IInspectable_Release( brk );
    IInspectable_Release( run );
    IVector_IInspectable_Release( vector );
    __FIVector_1_Windows__CUI__CXaml__CDocuments__CInline_Release( inlines );
    ITextBlock_Release( tb );

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs( L"<TextBlock xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                                             L"One <Run Text=\"two\"/><Bold>three</Bold><LineBreak/>four</TextBlock>" ), &loaded ) );
    if (loaded)
    {
        OK( IInspectable_QueryInterface( loaded, &IID_ITextBlock, (void **)&tb ) );
        OK( ITextBlock_get_Text( tb, &text ) );
        CHECK( !wcscmp( raw( text ), L"One twothree\nfour" ) );
        if (wcscmp( raw( text ), L"One twothree\nfour" )) printf( "  text %ls\n", raw( text ) );
        ITextBlock_Release( tb );
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
}

/* XamlBindingHelper (compiled x:Bind code) and ItemsControl's generator */
static void test_binding_helper(void)
{
    static const GUID IID_IXamlBindingHelperStatics_ = {0xf65cfb71,0xc80c,0x4ffa,{0x86,0xee,0x55,0x87,0x54,0xee,0x33,0x6d}};
    typedef HRESULT (WINAPI *set_double_fn)( void *iface, IInspectable *target, IInspectable *dp, DOUBLE value );
    typedef HRESULT (WINAPI *set_string_fn)( void *iface, IInspectable *target, IInspectable *dp, HSTRING value );
    IFrameworkElementStatics *fe_statics;
    ITextBlockStatics *tb_statics;
    IDependencyProperty *width_dp, *text_dp;
    IItemContainerGenerator *generator;
    IObservableVector_IInspectable *items;
    IDependencyObject *container = NULL;
    IFrameworkElement *fe;
    IItemsControl *control;
    ITextBlock *tb;
    void *helper;
    HSTRING text;
    DOUBLE d = 0;

    helper = factory( L"Windows.UI.Xaml.Markup.XamlBindingHelper", &IID_IXamlBindingHelperStatics_ );
    fe_statics = factory( L"Windows.UI.Xaml.FrameworkElement", &IID_IFrameworkElementStatics );
    tb_statics = factory( L"Windows.UI.Xaml.Controls.TextBlock", &IID_ITextBlockStatics );
    OK( IFrameworkElementStatics_get_WidthProperty( fe_statics, &width_dp ) );
    OK( ITextBlockStatics_get_TextProperty( tb_statics, &text_dp ) );

    fe = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IFrameworkElement );
    OK( ((set_double_fn)(*(void ***)helper)[16])( helper, (IInspectable *)fe, (IInspectable *)width_dp, 50 ) );
    OK( IFrameworkElement_get_Width( fe, &d ) );
    CHECK( d == 50 );
    IFrameworkElement_Release( fe );

    tb = activate( L"Windows.UI.Xaml.Controls.TextBlock", &IID_ITextBlock );
    OK( ((set_string_fn)(*(void ***)helper)[12])( helper, (IInspectable *)tb, (IInspectable *)text_dp, hs( L"bound" ) ) );
    OK( ITextBlock_get_Text( tb, &text ) );
    CHECK( !wcscmp( raw( text ), L"bound" ) );
    ITextBlock_Release( tb );

    control = activate( L"Windows.UI.Xaml.Controls.ListView", &IID_IItemsControl );
    OK( IItemsControl_get_Items( control, &items ) );
    tb = activate( L"Windows.UI.Xaml.Controls.TextBlock", &IID_ITextBlock );
    {
        IVector_IInspectable *vector;
        OK( IObservableVector_IInspectable_QueryInterface( items, &IID_IVector_IInspectable, (void **)&vector ) );
        OK( IVector_IInspectable_Append( vector, (IInspectable *)tb ) );
        IVector_IInspectable_Release( vector );
    }
    OK( IItemsControl_get_ItemContainerGenerator( control, &generator ) );
    OK( IItemContainerGenerator_ContainerFromIndex( generator, 0, &container ) );
    CHECK( container != NULL );
    if (container) IDependencyObject_Release( container );
    IItemContainerGenerator_Release( generator );
    ITextBlock_Release( tb );
    IObservableVector_IInspectable_Release( items );
    IItemsControl_Release( control );

    IDependencyProperty_Release( width_dp );
    IDependencyProperty_Release( text_dp );
    ITextBlockStatics_Release( tb_statics );
    IFrameworkElementStatics_Release( fe_statics );
    IUnknown_Release( (IUnknown *)helper );
}

static void test_generated_members(void)
{
    static const GUID IID_ITextBox8_ = {0x1eb6d027,0x0317,0x5c37,{0x8a,0xea,0xf7,0x47,0xae,0x7f,0x04,0x63}};
    static const GUID IID_ISemanticZoom_ = {0x019fff21,0xece6,0x4fbc,{0xbf,0x40,0x89,0x38,0xd4,0x81,0x3e,0x27}};
    typedef HRESULT (WINAPI *call_fn)( void *iface );
    typedef HRESULT (WINAPI *get_bool_fn)( void *iface, boolean *value );
    boolean can = TRUE, active = FALSE;
    ITextBox *box;
    HSTRING text;
    void *box8, *zoom;

    box = activate( L"Windows.UI.Xaml.Controls.TextBox", &IID_ITextBox );
    OK( ITextBox_QueryInterface( box, &IID_ITextBox8_, &box8 ) );
    OK( ITextBox_put_Text( box, hs( L"hello" ) ) );
    OK( ((get_bool_fn)(*(void ***)box8)[7])( box8, &can ) );
    CHECK( !can );
    OK( ITextBox_SelectAll( box ) );
    OK( ((call_fn)(*(void ***)box8)[20])( box8 ) );   /* CutSelectionToClipboard */
    OK( ITextBox_get_Text( box, &text ) );
    CHECK( !wcscmp( raw( text ), L"" ) );
    OK( ((get_bool_fn)(*(void ***)box8)[7])( box8, &can ) );
    CHECK( can );
    OK( ((call_fn)(*(void ***)box8)[16])( box8 ) );   /* Undo */
    OK( ITextBox_get_Text( box, &text ) );
    CHECK( !wcscmp( raw( text ), L"hello" ) );
    OK( ((get_bool_fn)(*(void ***)box8)[8])( box8, &can ) );
    CHECK( can );
    OK( ((call_fn)(*(void ***)box8)[17])( box8 ) );   /* Redo */
    OK( ITextBox_get_Text( box, &text ) );
    CHECK( !wcscmp( raw( text ), L"" ) );
    OK( ((call_fn)(*(void ***)box8)[21])( box8 ) );   /* ClearUndoRedoHistory */
    OK( ((get_bool_fn)(*(void ***)box8)[7])( box8, &can ) );
    CHECK( !can );
    IUnknown_Release( (IUnknown *)box8 );
    ITextBox_Release( box );

    zoom = activate( L"Windows.UI.Xaml.Controls.SemanticZoom", &IID_ISemanticZoom_ );
    OK( ((get_bool_fn)(*(void ***)zoom)[10])( zoom, &active ) );
    CHECK( active );
    OK( ((call_fn)(*(void ***)zoom)[18])( zoom ) );   /* ToggleActiveView */
    OK( ((get_bool_fn)(*(void ***)zoom)[10])( zoom, &active ) );
    CHECK( !active );
    IUnknown_Release( (IUnknown *)zoom );
}

static void test_picker_flyouts(void)
{
    static const GUID IID_IListPickerFlyout_ = {0x0f0cb9d7,0xe5f3,0x45e6,{0x90,0x63,0xff,0x7b,0xbb,0x19,0x3c,0x47}};
    static const GUID IID_IPickerFlyout_ = {0xa336ffdb,0x08d9,0x43e6,{0x94,0x4e,0xf2,0xe5,0xc7,0xce,0xe6,0x30}};
    typedef HRESULT (WINAPI *show_fn)( void *iface, IInspectable *target, IInspectable **op );
    typedef HRESULT (WINAPI *results_fn)( void *iface, void *result );
    IVectorView_IInspectable *view = NULL;
    IInspectable *flyout, *op = NULL;
    AsyncStatus status = Started;
    boolean picked = TRUE;
    IAsyncInfo *info;
    UINT32 size = 1;
    void *iface;

    flyout = activate( L"Windows.UI.Xaml.Controls.ListPickerFlyout", &IID_IInspectable );
    OK( IInspectable_QueryInterface( flyout, &IID_IListPickerFlyout_, &iface ) );
    OK( ((show_fn)(*(void ***)iface)[25])( iface, NULL, &op ) );
    CHECK( op != NULL );
    OK( IInspectable_QueryInterface( op, &IID_IAsyncInfo, (void **)&info ) );
    OK( IAsyncInfo_get_Status( info, &status ) );
    CHECK( status == Completed );
    IAsyncInfo_Release( info );
    OK( ((results_fn)(*(void ***)op)[8])( op, &view ) );
    CHECK( view != NULL );
    if (view)
    {
        OK( IVectorView_IInspectable_get_Size( view, &size ) );
        CHECK( size == 0 );
        IVectorView_IInspectable_Release( view );
    }
    IInspectable_Release( op );
    IUnknown_Release( (IUnknown *)iface );
    IInspectable_Release( flyout );

    flyout = activate( L"Windows.UI.Xaml.Controls.PickerFlyout", &IID_IInspectable );
    OK( IInspectable_QueryInterface( flyout, &IID_IPickerFlyout_, &iface ) );
    OK( ((show_fn)(*(void ***)iface)[12])( iface, NULL, &op ) );
    OK( ((results_fn)(*(void ***)op)[8])( op, &picked ) );
    CHECK( !picked );
    IInspectable_Release( op );
    IUnknown_Release( (IUnknown *)iface );
    IInspectable_Release( flyout );
}

/* a Flyout's FlyoutPresenterStyle in markup is kept (Calculator adds setters to it in code) */
static void test_flyout_presenter_style(void)
{
    IXamlReaderStatics *reader = NULL;
    IInspectable *loaded = NULL;
    IFlyout *flyout = NULL;
    IStyle *style = NULL;

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    if (!reader) return;
    OK( IXamlReaderStatics_Load( reader, hs(
        L"<Flyout xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
        L"<Flyout.FlyoutPresenterStyle><Style TargetType=\"FlyoutPresenter\"/></Flyout.FlyoutPresenterStyle>"
        L"<TextBlock Text=\"hello\"/></Flyout>" ), &loaded ) );
    if (loaded)
    {
        OK( IInspectable_QueryInterface( loaded, &IID_IFlyout, (void **)&flyout ) );
        if (flyout)
        {
            OK( IFlyout_get_FlyoutPresenterStyle( flyout, &style ) );
            CHECK( style != NULL );
            if (style) IStyle_Release( style );
            IFlyout_Release( flyout );
        }
        IInspectable_Release( loaded );
    }
    IXamlReaderStatics_Release( reader );
}

static void test_menu_flyout(void)
{
    static const GUID IID_IMenuFlyout_ = {0xad3210f1,0x985b,0x4171,{0xbb,0xba,0x67,0xbc,0xc7,0x29,0x64,0x9b}};
    static const GUID IID_IMenuFlyoutItem_ = {0x160775cf,0xb598,0x44af,{0xa4,0x88,0xc3,0xce,0x2a,0xf6,0xd3,0xf0}};
    static const GUID IID_IMenuFlyoutSubItem_ = {0xe5386550,0xfe2c,0x43e2,{0xa7,0x3f,0x62,0x16,0x8f,0x61,0x99,0x73}};
    typedef HRESULT (WINAPI *get_object_fn)( void *iface, IInspectable **value );
    typedef HRESULT (WINAPI *get_string_fn)( void *iface, HSTRING *value );
    IVector_IInspectable *items = NULL, *sub_items = NULL;
    IXamlReaderStatics *reader;
    IInspectable *object = NULL, *item = NULL;
    void *menu, *iface;
    HSTRING text = NULL;
    UINT32 size = 0;

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs(
        L"<MenuFlyout xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
        L"<MenuFlyoutItem Text='Open'/><MenuFlyoutSeparator/><ToggleMenuFlyoutItem Text='Bold' IsChecked='True'/>"
        L"<MenuFlyoutSubItem Text='More'><MenuFlyoutItem Text='Deep'/></MenuFlyoutSubItem></MenuFlyout>" ), &object ) );
    IXamlReaderStatics_Release( reader );
    CHECK( object != NULL );
    if (!object) return;
    OK( IInspectable_GetRuntimeClassName( object, &text ) );
    CHECK( !wcscmp( raw( text ), L"Windows.UI.Xaml.Controls.MenuFlyout" ) );
    OK( IInspectable_QueryInterface( object, &IID_IMenuFlyout_, &menu ) );
    OK( ((get_object_fn)(*(void ***)menu)[6])( menu, (IInspectable **)&items ) );
    CHECK( items != NULL );
    if (items)
    {
        OK( IVector_IInspectable_get_Size( items, &size ) );
        CHECK( size == 4 );
        OK( IVector_IInspectable_GetAt( items, 0, &item ) );
        OK( IInspectable_QueryInterface( item, &IID_IMenuFlyoutItem_, &iface ) );
        OK( ((get_string_fn)(*(void ***)iface)[6])( iface, &text ) );
        CHECK( !wcscmp( raw( text ), L"Open" ) );
        IUnknown_Release( (IUnknown *)iface );
        IInspectable_Release( item );
        OK( IVector_IInspectable_GetAt( items, 3, &item ) );
        OK( IInspectable_QueryInterface( item, &IID_IMenuFlyoutSubItem_, &iface ) );
        OK( ((get_object_fn)(*(void ***)iface)[6])( iface, (IInspectable **)&sub_items ) );
        size = 0;
        if (sub_items) IVector_IInspectable_get_Size( sub_items, &size );
        CHECK( size == 1 );
        if (sub_items) IVector_IInspectable_Release( sub_items );
        IUnknown_Release( (IUnknown *)iface );
        IInspectable_Release( item );
        IVector_IInspectable_Release( items );
    }
    IUnknown_Release( (IUnknown *)menu );
    IInspectable_Release( object );
}

static void test_keyboard_accelerators(void)
{
    static const GUID IID_IKeyboardAccelerator_ = {0x92e6181e,0x19ae,0x465a,{0x9b,0x3c,0xa7,0x1e,0xe9,0xea,0x74,0x20}};
    static const WCHAR *classes[] =
    {
        L"Windows.UI.Xaml.Controls.SwipeItem", L"Windows.UI.Xaml.Controls.FontIconSource",
        L"Windows.UI.Xaml.Input.XamlUICommand", L"Windows.UI.Xaml.Media.ThemeShadow",
        L"Windows.UI.Xaml.Input.KeyboardAccelerator",
    };
    typedef HRESULT (WINAPI *get_int_fn)( void *iface, INT32 *value );
    typedef HRESULT (WINAPI *get_bool_fn)( void *iface, boolean *value );
    IVector_IInspectable *accelerators = NULL;
    IInspectable *object = NULL, *accelerator = NULL, *created;
    IXamlReaderStatics *reader;
    INT32 key = 0, modifiers = 0;
    boolean enabled = FALSE;
    UINT32 size = 0, i;
    IUIElement7 *element;
    void *iface;

    for (i = 0; i < ARRAY_SIZE(classes); i++)
    {
        HRESULT hr = RoActivateInstance( hs( classes[i] ), &created );
        if (FAILED(hr)) printf( "FAIL activate %ls: %#lx\n", classes[i], hr );
        CHECK( SUCCEEDED(hr) );
        if (SUCCEEDED(hr)) IInspectable_Release( created );
    }

    OK( RoGetActivationFactory( hs( L"Windows.UI.Xaml.Markup.XamlReader" ), &IID_IXamlReaderStatics, (void **)&reader ) );
    OK( IXamlReaderStatics_Load( reader, hs(
        L"<Button xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Button.KeyboardAccelerators>"
        L"<KeyboardAccelerator Key='S' Modifiers='Control, Shift'/></Button.KeyboardAccelerators></Button>" ), &object ) );
    IXamlReaderStatics_Release( reader );
    CHECK( object != NULL );
    if (!object) return;
    OK( IInspectable_QueryInterface( object, &IID_IUIElement7, (void **)&element ) );
    OK( IUIElement7_get_KeyboardAccelerators( element, (__FIVector_1_Windows__CUI__CXaml__CInput__CKeyboardAccelerator **)&accelerators ) );
    if (accelerators) IVector_IInspectable_get_Size( accelerators, &size );
    CHECK( size == 1 );
    if (size)
    {
        OK( IVector_IInspectable_GetAt( accelerators, 0, &accelerator ) );
        OK( IInspectable_QueryInterface( accelerator, &IID_IKeyboardAccelerator_, &iface ) );
        OK( ((get_int_fn)(*(void ***)iface)[6])( iface, &key ) );
        OK( ((get_int_fn)(*(void ***)iface)[8])( iface, &modifiers ) );
        OK( ((get_bool_fn)(*(void ***)iface)[10])( iface, &enabled ) );
        CHECK( key == 'S' );
        CHECK( modifiers == 5 );   /* Control | Shift */
        CHECK( enabled );
        IUnknown_Release( (IUnknown *)iface );
        IInspectable_Release( accelerator );
    }
    if (accelerators) IVector_IInspectable_Release( accelerators );
    IUIElement7_Release( element );
    IInspectable_Release( object );
}

static void test_connected_animation(void)
{
    static const GUID IID_IConnectedAnimationServiceStatics_ = {0xc7078ea5,0xd688,0x40e8,{0x8f,0x90,0x96,0xa6,0x27,0x92,0x73,0xd2}};
    typedef HRESULT (WINAPI *get_fn)( void *iface, IInspectable **value );
    typedef HRESULT (WINAPI *prepare_fn)( void *iface, HSTRING key, IInspectable *source, IInspectable **value );
    typedef HRESULT (WINAPI *get_key_fn)( void *iface, HSTRING key, IInspectable **value );
    typedef HRESULT (WINAPI *start_fn)( void *iface, IInspectable *destination, boolean *value );
    IInspectable *service = NULL, *animation = NULL, *again = NULL, *element;
    boolean started = FALSE;
    void *statics;

    statics = factory( L"Windows.UI.Xaml.Media.Animation.ConnectedAnimationService", &IID_IConnectedAnimationServiceStatics_ );
    if (!statics) return;
    OK( ((get_fn)(*(void ***)statics)[6])( statics, &service ) );
    CHECK( service != NULL );
    if (!service) return;
    element = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IInspectable );
    OK( ((prepare_fn)(*(void ***)service)[10])( service, hs( L"hero" ), element, &animation ) );
    CHECK( animation != NULL );
    OK( ((get_key_fn)(*(void ***)service)[11])( service, hs( L"hero" ), &again ) );
    CHECK( again != NULL );
    if (again)
    {
        OK( ((start_fn)(*(void ***)again)[8])( again, element, &started ) );
        CHECK( started );
        IInspectable_Release( again );
    }
    again = (IInspectable *)1;
    OK( ((get_key_fn)(*(void ***)service)[11])( service, hs( L"hero" ), &again ) );
    CHECK( !again );
    if (animation) IInspectable_Release( animation );
    IInspectable_Release( element );
    IInspectable_Release( service );
    IUnknown_Release( (IUnknown *)statics );
}

/* the "watch an ad" of Microsoft's Unity games: the ad is watched at once, without a network */
static boolean ad_impression;
static HRESULT WINAPI ad_handler_QueryInterface( IUnknown *iface, REFIID iid, void **out ) { *out = iface; return S_OK; }
static ULONG WINAPI ad_handler_AddRef( IUnknown *iface ) { return 2; }
static ULONG WINAPI ad_handler_Release( IUnknown *iface ) { return 1; }
static HRESULT WINAPI ad_handler_Invoke( IUnknown *iface, IInspectable *sender, boolean value ) { ad_impression = value; return S_OK; }
static const void *ad_handler_vtbl[] = { ad_handler_QueryInterface, ad_handler_AddRef, ad_handler_Release, ad_handler_Invoke };
static struct { const void **vtbl; } ad_handler = { ad_handler_vtbl };

static void test_video_ad(void)
{
    static const GUID IID_IVideoAd_ = {0x80a47d4f,0x18d6,0x5a96,{0xb2,0xb9,0x4d,0x8c,0xd4,0x9e,0xb2,0x07}};
    static const GUID IID_IVideoAdResult_ = {0xf72845a1,0xbf96,0x5d6c,{0x8a,0x48,0x29,0x8b,0x98,0x24,0xac,0x29}};
    static const GUID IID_IAdSdkProviderStatics_ = {0x6ec5a4c6,0x475e,0x57ca,{0xb2,0xe3,0x2c,0x0b,0x33,0xd4,0x17,0xc6}};
    static const GUID IID_IErrorInfoFactory_ = {0x6a03054a,0x055e,0x53f3,{0x9c,0x7a,0xe4,0xc7,0x22,0xd9,0x30,0xda}};
    static const GUID IID_IAdSdkConfigData_ = {0xc61f2b57,0x9b8a,0x523d,{0x90,0x78,0xc7,0xb1,0x01,0x11,0x30,0x98}};
    typedef HRESULT (WINAPI *display_fn)( void *iface, HSTRING placement, IInspectable *data, IUnknown *handler, IInspectable **op );
    typedef HRESULT (WINAPI *results_fn)( void *iface, IInspectable **results );
    typedef HRESULT (WINAPI *int_fn)( void *iface, INT32 *value );
    typedef HRESULT (WINAPI *bool_fn)( void *iface, boolean *value );
    typedef HRESULT (WINAPI *put_bool_fn)( void *iface, boolean value );
    typedef HRESULT (WINAPI *create2_fn)( void *iface, INT32 code, HSTRING message, IInspectable **value );
    IInspectable *ad, *config, *op = NULL, *result = NULL, *error = NULL, *action = NULL;
    void *provider, *errors, *iface;
    boolean value = FALSE;
    INT32 kind = -1, progress = 0;

    provider = factory( L"MCG.Shared.AdProviders.Unity.AdSdk.AdSdkProvider", &IID_IAdSdkProviderStatics_ );
    if (provider)
    {
        OK( ((bool_fn)(*(void ***)provider)[6])( provider, &value ) );
        CHECK( value );
        OK( ((results_fn)(*(void ***)provider)[7])( provider, &action ) );
        CHECK( action != NULL );
        if (action) IInspectable_Release( action );
        IUnknown_Release( (IUnknown *)provider );
    }
    config = activate( L"MCG.Shared.AdProviders.Unity.AdSdk.AdSdkConfigData", &IID_IAdSdkConfigData_ );
    if (config)
    {
        value = FALSE;
        OK( ((put_bool_fn)(*(void ***)config)[17])( config, TRUE ) );   /* IsTestSession */
        OK( ((bool_fn)(*(void ***)config)[16])( config, &value ) );
        CHECK( value );
    }
    ad = activate( L"MCG.Shared.AdProviders.Unity.AdSdk.VideoAd", &IID_IVideoAd_ );
    if (!ad) return;
    OK( ((display_fn)(*(void ***)ad)[6])( ad, hs( L"rewarded" ), config, (IUnknown *)&ad_handler, &op ) );
    CHECK( op != NULL );
    CHECK( ad_impression );
    if (op)
    {
        OK( ((results_fn)(*(void ***)op)[8])( op, &result ) );
        CHECK( result != NULL );
        if (result && SUCCEEDED(IInspectable_QueryInterface( result, &IID_IVideoAdResult_, &iface )))
        {
            OK( ((int_fn)(*(void ***)iface)[6])( iface, &kind ) );
            CHECK( kind == 0 );   /* Success: the game gives its reward */
            IUnknown_Release( (IUnknown *)iface );
        }
        if (result) IInspectable_Release( result );
        IInspectable_Release( op );
    }
    OK( ((int_fn)(*(void ***)ad)[8])( ad, &progress ) );
    CHECK( progress == 100 );
    value = FALSE;
    OK( ((bool_fn)(*(void ***)ad)[9])( ad, &value ) );
    CHECK( value );
    IInspectable_Release( ad );
    if (config) IInspectable_Release( config );

    errors = factory( L"MCG.Shared.AdProviders.Unity.AdSdk.ErrorInfo", &IID_IErrorInfoFactory_ );
    if (errors)
    {
        OK( ((create2_fn)(*(void ***)errors)[7])( errors, 3, hs( L"no ad" ), &error ) );
        CHECK( error != NULL );
        if (error)
        {
            kind = -1;
            OK( ((int_fn)(*(void ***)error)[6])( error, &kind ) );
            CHECK( kind == 3 );
            IInspectable_Release( error );
        }
        IUnknown_Release( (IUnknown *)errors );
    }
}

/* ItemsControl: a CollectionViewSource as ItemsSource gives its View; a GridView's template parts; LayoutUpdated */
static HRESULT WINAPI layout_handler_QueryInterface( IUnknown *iface, REFIID iid, void **out ) { *out = iface; return S_OK; }
static ULONG WINAPI layout_handler_AddRef( IUnknown *iface ) { return 2; }
static ULONG WINAPI layout_handler_Release( IUnknown *iface ) { return 1; }
static HRESULT WINAPI layout_handler_Invoke( IUnknown *iface, IInspectable *sender, IInspectable *args ) { return S_OK; }
static const void *layout_handler_vtbl[] = { layout_handler_QueryInterface, layout_handler_AddRef, layout_handler_Release, layout_handler_Invoke };
static struct { const void **vtbl; } layout_handler = { layout_handler_vtbl };

static void test_items_control_parts(void)
{
    static const GUID IID_ICollectionViewSource_ = {0xa66a1146,0xd2fb,0x4ead,{0xbe,0x9f,0x35,0x78,0xa4,0x66,0xdc,0xfe}};
    static const GUID IID_ICollectionView_ = {0x8be8bfe4,0xdbef,0x44df,{0x81,0x26,0xa3,0x1a,0x89,0x12,0x1d,0xdc}};
    typedef HRESULT (WINAPI *put_obj_fn)( void *iface, IInspectable *value );
    IItemsControl *control;
    IControlProtected *protected;
    IFrameworkElement *fe;
    IDependencyObject *part = NULL;
    IInspectable *cvs, *list, *source = NULL;
    EventRegistrationToken token = {0};
    void *view;

    control = activate( L"Windows.UI.Xaml.Controls.GridView", &IID_IItemsControl );
    cvs = activate( L"Windows.UI.Xaml.Data.CollectionViewSource", &IID_ICollectionViewSource_ );
    if (!control || !cvs) return;
    list = new_list();
    OK( ((put_obj_fn)(*(void ***)cvs)[7])( cvs, list ) );   /* Source */
    OK( IItemsControl_put_ItemsSource( control, cvs ) );
    OK( IItemsControl_get_ItemsSource( control, &source ) );
    CHECK( source != NULL && source != cvs );
    if (source && SUCCEEDED(IInspectable_QueryInterface( source, &IID_ICollectionView_, &view )))
    {
        CHECK( TRUE );
        IUnknown_Release( (IUnknown *)view );
    }
    else CHECK( !"the ItemsSource is the View" );
    if (source) IInspectable_Release( source );

    OK( IItemsControl_QueryInterface( control, &IID_IControlProtected, (void **)&protected ) );
    if (protected)
    {
        OK( IControlProtected_GetTemplateChild( protected, hs( L"ScrollViewer" ), &part ) );
        CHECK( part != NULL );
        if (part) IDependencyObject_Release( part );
        part = (IDependencyObject *)1;
        OK( IControlProtected_GetTemplateChild( protected, hs( L"NoSuchPart" ), &part ) );
        CHECK( !part );
        IControlProtected_Release( protected );
    }
    OK( IItemsControl_QueryInterface( control, &IID_IFrameworkElement, (void **)&fe ) );
    OK( IFrameworkElement_add_LayoutUpdated( fe, (void *)&layout_handler, &token ) );
    CHECK( token.value != 0 );
    OK( IFrameworkElement_remove_LayoutUpdated( fe, token ) );
    IFrameworkElement_Release( fe );
    IInspectable_Release( list );
    IInspectable_Release( cvs );
    IItemsControl_Release( control );
}

/* generated members with behaviour: RenderTargetBitmap, TreeView.Expand, StartDragAsync */
static void test_more_members(void)
{
    static const GUID IID_IRenderTargetBitmap_ = {0x500dee81,0x893c,0x4c0a,{0x8f,0xec,0x46,0x78,0xac,0x71,0x75,0x89}};
    static const GUID IID_ITreeView_ = {0x9353cc5c,0xdd6e,0x453c,{0xae,0xdd,0x0c,0x3a,0xc9,0x93,0x97,0x8b}};
    static const GUID IID_ITreeViewNode_ = {0xc04c8ed3,0x9af2,0x4e75,{0xa3,0x29,0x74,0x97,0xa1,0x10,0xe7,0xa8}};
    static const GUID IID_IUIElement3_ = {0xbc2b28f1,0x26f2,0x4aab,{0xb2,0x56,0x3b,0x53,0x50,0x88,0x1e,0x37}};
    typedef HRESULT (WINAPI *get_int_fn)( void *iface, INT32 *value );
    typedef HRESULT (WINAPI *get_bool_fn)( void *iface, boolean *value );
    typedef HRESULT (WINAPI *obj_op_fn)( void *iface, IInspectable *arg, IInspectable **result );
    typedef HRESULT (WINAPI *size_op_fn)( void *iface, IInspectable *arg, INT32 w, INT32 h, IInspectable **result );
    typedef HRESULT (WINAPI *op_fn)( void *iface, IInspectable **result );
    typedef HRESULT (WINAPI *node_fn)( void *iface, IInspectable *node );
    typedef HRESULT (WINAPI *results_fn)( void *iface, void *results );
    IInspectable *op = NULL, *element, *buffer = NULL;
    void *bitmap, *tree, *node, *ui3;
    INT32 width = 0, height = 0, dropped = -1;
    boolean expanded = FALSE;
    UINT32 length = 0;

    element = activate( L"Windows.UI.Xaml.Controls.Border", &IID_IInspectable );
    bitmap = activate( L"Windows.UI.Xaml.Media.Imaging.RenderTargetBitmap", &IID_IRenderTargetBitmap_ );
    if (bitmap && element)
    {
        OK( ((size_op_fn)(*(void ***)bitmap)[9])( bitmap, element, 20, 10, &op ) );
        CHECK( op != NULL );
        if (op) IInspectable_Release( op );
        OK( ((get_int_fn)(*(void ***)bitmap)[6])( bitmap, &width ) );
        OK( ((get_int_fn)(*(void ***)bitmap)[7])( bitmap, &height ) );
        CHECK( width == 20 && height == 10 );
        op = NULL;
        OK( ((op_fn)(*(void ***)bitmap)[10])( bitmap, &op ) );
        if (op)
        {
            OK( ((results_fn)(*(void ***)op)[8])( op, &buffer ) );
            if (buffer)
            {
                IBuffer *b;
                if (SUCCEEDED(IInspectable_QueryInterface( buffer, &IID_IBuffer, (void **)&b )))
                {
                    IBuffer_get_Length( b, &length );
                    IBuffer_Release( b );
                }
                IInspectable_Release( buffer );
            }
            CHECK( length == 20 * 10 * 4 );
            IInspectable_Release( op );
        }
        else CHECK( !"GetPixelsAsync" );
        IUnknown_Release( (IUnknown *)bitmap );
    }
    tree = activate( L"Windows.UI.Xaml.Controls.TreeView", &IID_ITreeView_ );
    node = activate( L"Windows.UI.Xaml.Controls.TreeViewNode", &IID_ITreeViewNode_ );
    if (tree && node)
    {
        OK( ((node_fn)(*(void ***)tree)[10])( tree, node ) );
        OK( ((get_bool_fn)(*(void ***)node)[9])( node, &expanded ) );
        CHECK( expanded );
        OK( ((node_fn)(*(void ***)tree)[11])( tree, node ) );
        OK( ((get_bool_fn)(*(void ***)node)[9])( node, &expanded ) );
        CHECK( !expanded );
    }
    if (tree) IUnknown_Release( (IUnknown *)tree );
    if (node) IUnknown_Release( (IUnknown *)node );
    if (element && SUCCEEDED(IInspectable_QueryInterface( element, &IID_IUIElement3_, &ui3 )))
    {
        op = NULL;
        OK( ((obj_op_fn)(*(void ***)ui3)[14])( ui3, NULL, &op ) );
        if (op)
        {
            OK( ((results_fn)(*(void ***)op)[8])( op, &dropped ) );
            CHECK( dropped == 0 );   /* DataPackageOperation.None */
            IInspectable_Release( op );
        }
        else CHECK( !"StartDragAsync" );
        IUnknown_Release( (IUnknown *)ui3 );
    }
    if (element) IInspectable_Release( element );
}

/* ApplicationLanguages: PrimaryLanguageOverride is kept and leads Languages; PointerDevice.GetPointerDevices */
static void test_languages_and_pointer_devices(void)
{
    static const GUID IID_IApplicationLanguagesStatics_ = {0x75b40847,0x0a4c,0x4a92,{0x95,0x65,0xfd,0x63,0xc9,0x5f,0x7a,0xed}};
    static const GUID IID_IPointerDeviceStatics_ = {0xd8b89aa1,0xd1c6,0x416e,{0xbd,0x8d,0x57,0x90,0x91,0x4d,0xc5,0x63}};
    static const GUID IID_IIterable_PointerDevice_ = {0xad26662c,0x845b,0x5c6d,{0xae,0xaa,0x40,0x6f,0x48,0xc2,0x1a,0xe9}};
    typedef HRESULT (WINAPI *get_str_fn)( void *iface, HSTRING *value );
    typedef HRESULT (WINAPI *put_str_fn)( void *iface, HSTRING value );
    typedef HRESULT (WINAPI *get_obj_fn)( void *iface, void **value );
    typedef HRESULT (WINAPI *size_fn)( void *iface, UINT32 *value );
    typedef HRESULT (WINAPI *at_fn)( void *iface, UINT32 index, HSTRING *value );
    void *langs, *devices_statics, *view = NULL, *iterable;
    HSTRING value = NULL, first = NULL;
    UINT32 size = 0;

    langs = factory( L"Windows.Globalization.ApplicationLanguages", &IID_IApplicationLanguagesStatics_ );
    if (langs)
    {
        OK( ((put_str_fn)(*(void ***)langs)[7])( langs, hs( L"fr-FR" ) ) );
        OK( ((get_str_fn)(*(void ***)langs)[6])( langs, &value ) );
        CHECK( value && !wcscmp( WindowsGetStringRawBuffer( value, NULL ), L"fr-FR" ) );
        WindowsDeleteString( value );
        OK( ((get_obj_fn)(*(void ***)langs)[8])( langs, &view ) );
        if (view)
        {
            OK( ((at_fn)(*(void ***)view)[6])( view, 0, &first ) );
            CHECK( first && !wcscmp( WindowsGetStringRawBuffer( first, NULL ), L"fr-FR" ) );
            WindowsDeleteString( first );
            IUnknown_Release( (IUnknown *)view );
        }
        OK( ((put_str_fn)(*(void ***)langs)[7])( langs, NULL ) );   /* back to none */
        value = NULL;
        OK( ((get_str_fn)(*(void ***)langs)[6])( langs, &value ) );
        CHECK( !WindowsGetStringLen( value ) );
        WindowsDeleteString( value );
        view = NULL;
        OK( ((get_obj_fn)(*(void ***)langs)[9])( langs, &view ) );   /* ManifestLanguages: the user's outside a package */
        if (view)
        {
            OK( ((size_fn)(*(void ***)view)[7])( view, &size ) );
            CHECK( size >= 1 );
            IUnknown_Release( (IUnknown *)view );
        }
        IUnknown_Release( (IUnknown *)langs );
    }
    devices_statics = factory( L"Windows.Devices.Input.PointerDevice", &IID_IPointerDeviceStatics_ );
    if (devices_statics)
    {
        view = NULL;
        size = 0;
        OK( ((get_obj_fn)(*(void ***)devices_statics)[7])( devices_statics, &view ) );
        if (view)
        {
            OK( ((size_fn)(*(void ***)view)[7])( view, &size ) );
            CHECK( size == 1 );
            OK( IUnknown_QueryInterface( (IUnknown *)view, &IID_IIterable_PointerDevice_, &iterable ) );
            if (iterable) IUnknown_Release( (IUnknown *)iterable );
            IUnknown_Release( (IUnknown *)view );
        }
        IUnknown_Release( (IUnknown *)devices_statics );
    }
}

/* BackgroundDownloader: a download into a StorageFile, from the test server */
static void test_background_download( const WCHAR *dir, int port )
{
    static const GUID IID_IBackgroundDownloader_ = {0xc1c79333,0x6649,0x4b1d,{0xa8,0x26,0xa4,0xb3,0xdd,0x23,0x4d,0x0b}};
    static const GUID IID_IDownloadOperation_ = {0xbd87ebb0,0x5714,0x4e09,{0xba,0x68,0xbe,0xf7,0x39,0x03,0xb0,0xd7}};
    typedef HRESULT (WINAPI *create_fn)( void *iface, IUriRuntimeClass *uri, IStorageFile *file, void **result );
    typedef HRESULT (WINAPI *start_fn)( void *iface, void **result );
    struct { UINT64 received, total; INT32 status; boolean changed, restarted; } progress = {0};
    typedef HRESULT (WINAPI *progress_fn)( void *iface, void *value );
    IStorageFileStatics *statics = factory( L"Windows.Storage.StorageFile", &IID_IStorageFileStatics );
    IUriRuntimeClassFactory *uris = factory( L"Windows.Foundation.Uri", &IID_IUriRuntimeClassFactory );
    WCHAR path[MAX_PATH], url[64];
    IUriRuntimeClass *uri = NULL;
    IStorageFile *file = NULL;
    void *downloader, *download = NULL, *op = NULL;
    char data[64] = {0};
    DWORD read = 0;
    HANDLE handle;

    swprintf( path, MAX_PATH, L"%s\\download.txt", dir );
    CloseHandle( CreateFileW( path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL ) );
    OK( IStorageFileStatics_GetFileFromPathAsync( statics, hs( path ), &file_op ) );
    if (FAILED(wait_async( file_op ))) return;
    OK( IAsyncOperation_StorageFile_GetResults( file_op, &file ) );
    swprintf( url, ARRAY_SIZE(url), L"http://127.0.0.1:%d/file", port );
    OK( IUriRuntimeClassFactory_CreateUri( uris, hs( url ), &uri ) );
    downloader = activate( L"Windows.Networking.BackgroundTransfer.BackgroundDownloader", &IID_IBackgroundDownloader_ );
    if (!downloader || !file || !uri) return;
    OK( ((create_fn)(*(void ***)downloader)[6])( downloader, uri, file, &download ) );
    CHECK( download != NULL );
    if (!download) return;
    OK( ((start_fn)(*(void ***)download)[8])( download, &op ) );
    if (op)
    {
        OK( wait_async( op ) );
        IUnknown_Release( (IUnknown *)op );
    }
    OK( ((progress_fn)(*(void ***)download)[7])( download, &progress ) );
    CHECK( progress.status == 5 );   /* Completed */
    CHECK( progress.received == 25 );   /* "hello wine-pogue download" */
    handle = CreateFileW( path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING, 0, NULL );
    ReadFile( handle, data, sizeof(data) - 1, &read, NULL );
    CloseHandle( handle );
    CHECK( !strcmp( data, "hello wine-pogue download" ) );
    IUnknown_Release( (IUnknown *)download );
    IUnknown_Release( (IUnknown *)downloader );
    IUriRuntimeClass_Release( uri );
    IStorageFile_Release( file );
}

int main( int argc, char **argv )
{
    int port = argc > 1 ? atoi( argv[1] ) : 0;
    WCHAR dir[MAX_PATH];

    setvbuf( stdout, NULL, _IONBF, 0 );
    RoInitialize( RO_INIT_MULTITHREADED );
    GetTempPathW( MAX_PATH, dir );
    wcscat( dir, L"uwp-test" );
    CreateDirectoryW( dir, NULL );

    if ((argc > 1 && !strcmp( argv[1], "events" )) || (argc > 2 && !strcmp( argv[2], "events" )))
    {
        printf( "data package\n" ); test_data_package();
        printf( "element events\n" ); test_element_events();
        printf( "theme transitions\n" ); test_theme_transitions();
        printf( "progress ring\n" ); test_progress_ring();
        printf( "transform group\n" ); test_transform_group();
        printf( "generic control\n" ); test_generic_control();
        printf( "code animations\n" ); test_code_animations();
        printf( "combo box\n" ); test_combo_box();
        printf( "collection view source\n" ); test_collection_view_source();
        printf( "generic classes\n" ); test_generic_classes();
        printf( "popup\n" ); test_popup();
        printf( "hyperlink button\n" ); test_hyperlink_button();
        printf( "api information\n" ); test_api_information();
        printf( "text inlines\n" ); test_text_inlines();
        printf( "binding helper\n" ); test_binding_helper();
        printf( "generated members\n" ); test_generated_members();
        printf( "picker flyouts\n" ); test_picker_flyouts();
        printf( "menu flyout\n" ); test_menu_flyout();
        printf( "flyout presenter style\n" ); test_flyout_presenter_style();
        printf( "keyboard accelerators\n" ); test_keyboard_accelerators();
        printf( "connected animation\n" ); test_connected_animation();
        printf( "video ad\n" ); test_video_ad();
        printf( "items control parts\n" ); test_items_control_parts();
        printf( "more members\n" ); test_more_members();
        printf( "languages and pointer devices\n" ); test_languages_and_pointer_devices();
        printf( "%d checks, %d failures\n", checks, failures );
        return failures != 0;
    }
    if (argc > 1 && !strcmp( argv[1], "package" ))
    {
        printf( "package links\n" ); test_package_links();
        printf( "%d checks, %d failures\n", checks, failures );
        return failures != 0;
    }
    printf( "storage file\n" ); test_storage_file( dir );
    printf( "endpoint pair\n" ); test_endpoint_pair();
    printf( "system classes\n" ); test_system_classes();
    printf( "scaler\n" ); test_scaler();
    printf( "gcm\n" ); test_gcm();
    {
        /* one of the records Minecraft ships, or WINE_UWP_TEST_OGG */
        WCHAR ogg[MAX_PATH] = L"C:\\UWP\\Microsoft.MinecraftUWP\\data\\resource_packs\\vanilla_music\\sounds\\music\\game\\records\\creator_music_box.ogg";
        GetEnvironmentVariableW( L"WINE_UWP_TEST_OGG", ogg, MAX_PATH );
        if (GetFileAttributesW( ogg ) != INVALID_FILE_ATTRIBUTES) { printf( "media player\n" ); test_media_player( ogg ); }
        else printf( "media player: skipped, no %ls\n", ogg );
    }
    {
        /* one of the videos Minecraft's menus show, or WINE_UWP_TEST_VIDEO */
        WCHAR webm[MAX_PATH] = L"C:\\UWP\\Microsoft.MinecraftUWP\\data\\gui\\dist\\hbui\\assets\\video_classic-fbc33acf7b3125a15262.webm";
        GetEnvironmentVariableW( L"WINE_UWP_TEST_VIDEO", webm, MAX_PATH );
        if (GetFileAttributesW( webm ) != INVALID_FILE_ATTRIBUTES) { printf( "media video\n" ); test_media_video( webm ); }
        else printf( "media video: skipped, no %ls\n", webm );
        printf( "composition\n" );
        test_composition( GetFileAttributesW( webm ) != INVALID_FILE_ATTRIBUTES ? webm : NULL );
    }
    printf( "transitions\n" ); test_transitions();
    printf( "data package\n" ); test_data_package();
    printf( "element events\n" ); test_element_events();
    printf( "scheduled toasts\n" ); test_scheduled_toasts();
    printf( "bitmaps\n" ); test_bitmaps( dir );
    printf( "imaging\n" ); test_imaging( dir );
    printf( "media frames\n" ); test_media_frames();
    printf( "software bitmap source\n" ); test_software_bitmap_source();
    printf( "media encoding properties\n" ); test_media_encoding_properties();
    printf( "crypto mac kdf\n" ); test_crypto_mac_kdf();
    printf( "number formatters\n" ); test_number_formatters();
    printf( "data text\n" ); test_data_text();
    printf( "threading core\n" ); test_threading_core();
    printf( "app service\n" ); test_app_service();
    printf( "play to, dnssd\n" ); test_play_to_dnssd();
    printf( "collection changed args\n" ); test_collection_changed_args();
    printf( "style setters\n" ); test_style_setters();
    printf( "items bindable observable\n" ); test_items_bindable_observable();
    printf( "named visual states\n" ); test_find_named_states();
    printf( "xbox live gamer picture\n" ); test_xbl_gamerpic( dir );
    printf( "xaml statics\n" ); test_xaml_statics();
    printf( "character groupings\n" ); test_character_groupings();
    printf( "decimal formatter\n" ); test_decimal_formatter();
    printf( "language and view settings\n" ); test_language_and_view();
    printf( "xaml binding\n" ); test_xaml_binding();
    printf( "state triggers and identifiers\n" ); test_state_trigger_and_identifiers();
    printf( "pickers\n" ); test_pickers( dir );
    printf( "access lists and known folders\n" ); test_access_lists( dir );
    printf( "winhttp\n" ); test_winhttp( port );
    printf( "background download\n" ); test_background_download( dir, port );
    printf( "websocket\n" ); test_websocket( port );
    if (argc > 2) { printf( "dialogs\n" ); test_dialogs(); }

    printf( "%d checks, %d failures\n", checks, failures );
    return failures != 0;
}
