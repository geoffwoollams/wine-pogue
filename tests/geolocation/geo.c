/* The Geolocator with and without the player's location (WINE_UWP_LOCATION, which Pogue sets).
 *
 *   geo.exe on LAT LON     access Allowed, LocationStatus Ready, the position (coordinate, point, source) from
 *                          GetGeopositionAsync and from PositionChanged and StatusChanged as handlers are added
 *   geo.exe off            access Denied, LocationStatus Disabled, GetGeopositionAsync fails with E_ACCESSDENIED
 * Built with build.sh, run with run.sh. */
#define COBJMACROS
#include <stdio.h>
#include <stdlib.h>
#include <math.h>
#include <windows.h>
#include <initguid.h>
#include <winstring.h>
#include <roapi.h>
#include <activation.h>
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_Foundation_Collections
#include <windows.foundation.h>
#define WIDL_using_Windows_Devices_Geolocation
#include <windows.devices.geolocation.h>

static int checks, failures;
#define OK( expr ) do { HRESULT hr_ = (expr); checks++; if (FAILED(hr_)) { printf( "FAIL line %d: %s gave %#lx\n", __LINE__, #expr, hr_ ); failures++; } } while (0)
#define CHECK( cond ) do { checks++; if (!(cond)) { printf( "FAIL line %d: %s\n", __LINE__, #cond ); failures++; } } while (0)

DEFINE_GUID( IID_IGeolocatorStatics_, 0x9a8e7571,0x2df5,0x4591,0x9f,0x87,0xeb,0x5f,0xd8,0x94,0xe9,0xb7 );
DEFINE_GUID( IID_IGeocoordinateWithPoint_, 0xfeea0525,0xd22c,0x4d46,0xb5,0x27,0x0b,0x96,0x06,0x6f,0xc7,0xdb );
DEFINE_GUID( IID_IGeocoordinateWithPositionData_, 0x95e634be,0xdbd6,0x40ac,0xb8,0xf2,0xa6,0x5c,0x03,0x40,0xd9,0xa6 );
DEFINE_GUID( IID_IGeopoint_, 0x6bfa00eb,0xe56e,0x49bb,0x9c,0xaf,0xcb,0xaa,0x78,0xa8,0xbc,0xef );

static HSTRING hs( const WCHAR *s ) { HSTRING h; WindowsCreateString( s, wcslen( s ), &h ); return h; }
typedef HRESULT (WINAPI *method)( void *iface, ... );
#define CALL( obj, n, ... ) ((method)(*(void ***)(obj))[n])( obj, __VA_ARGS__ )

/* a handler of the Geolocator's events: counts them and keeps the last position or status */
struct handler
{
    void *vtbl;
    const GUID *iid;
    LONG calls;
    double latitude;
    PositionStatus status;
    HANDLE event;
};

static HRESULT WINAPI handler_QueryInterface( struct handler *h, REFIID iid, void **out )
{
    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, h->iid ))
    {
        *out = h;
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}
static ULONG WINAPI handler_AddRef( struct handler *h ) { return 2; }
static ULONG WINAPI handler_Release( struct handler *h ) { return 1; }

static HRESULT WINAPI handler_Invoke( struct handler *h, IGeolocator *sender, IInspectable *args )
{
    IPositionChangedEventArgs *pargs;
    IStatusChangedEventArgs *sargs;
    IGeoposition *position;
    IGeocoordinate *coordinate;

    if (SUCCEEDED(IInspectable_QueryInterface( args, &IID_IPositionChangedEventArgs, (void **)&pargs )))
    {
        if (SUCCEEDED(IPositionChangedEventArgs_get_Position( pargs, &position )))
        {
            IGeoposition_get_Coordinate( position, &coordinate );
            IGeocoordinate_get_Latitude( coordinate, &h->latitude );
            IGeocoordinate_Release( coordinate );
            IGeoposition_Release( position );
        }
        IPositionChangedEventArgs_Release( pargs );
    }
    if (SUCCEEDED(IInspectable_QueryInterface( args, &IID_IStatusChangedEventArgs, (void **)&sargs )))
    {
        IStatusChangedEventArgs_get_Status( sargs, &h->status );
        IStatusChangedEventArgs_Release( sargs );
    }
    InterlockedIncrement( &h->calls );
    SetEvent( h->event );
    return S_OK;
}

static void *handler_vtbl[] = { handler_QueryInterface, handler_AddRef, handler_Release, handler_Invoke };

int main( int argc, char **argv )
{
    BOOL on = argc >= 4 && !strcmp( argv[1], "on" );
    double want_lat = on ? atof( argv[2] ) : 0, want_lon = on ? atof( argv[3] ) : 0;
    IActivationFactory *factory = NULL;
    IInspectable *obj = NULL, *statics = NULL, *access_op = NULL, *point = NULL;
    IGeolocator *geo = NULL;
    IAsyncOperation_Geoposition *op = NULL;
    IAsyncInfo *info;
    AsyncStatus status;
    IGeoposition *position = NULL;
    IGeocoordinate *coordinate = NULL;
    PositionStatus location_status;
    INT32 access = -1, source = -1;
    HRESULT error;
    double lat = 0, lon = 0, accuracy = 0;
    double basic[3] = { 0 };
    struct handler ph = { handler_vtbl, &IID_ITypedEventHandler_Geolocator_PositionChangedEventArgs, 0, 0, 0, CreateEventW( NULL, FALSE, FALSE, NULL ) };
    struct handler sh = { handler_vtbl, &IID_ITypedEventHandler_Geolocator_StatusChangedEventArgs, 0, 0, -1, CreateEventW( NULL, FALSE, FALSE, NULL ) };
    EventRegistrationToken token;

    RoInitialize( RO_INIT_MULTITHREADED );
    OK( RoGetActivationFactory( hs( L"Windows.Devices.Geolocation.Geolocator" ), &IID_IActivationFactory, (void **)&factory ) );
    if (!factory) return 1;

    /* RequestAccessAsync: an IAsyncOperation<GeolocationAccessStatus>, finished at once */
    OK( IActivationFactory_QueryInterface( factory, &IID_IGeolocatorStatics_, (void **)&statics ) );
    OK( CALL( statics, 6, &access_op ) );
    if (access_op) OK( CALL( access_op, 8, &access ) );
    CHECK( access == (on ? 1 : 2) );

    OK( IActivationFactory_ActivateInstance( factory, &obj ) );
    OK( IInspectable_QueryInterface( obj, &IID_IGeolocator, (void **)&geo ) );
    OK( IGeolocator_get_LocationStatus( geo, &location_status ) );
    CHECK( location_status == (on ? PositionStatus_Ready : PositionStatus_Disabled) );

    OK( IGeolocator_GetGeopositionAsync( geo, &op ) );
    OK( IAsyncOperation_Geoposition_QueryInterface( op, &IID_IAsyncInfo, (void **)&info ) );
    OK( IAsyncInfo_get_Status( info, &status ) );
    OK( IAsyncInfo_get_ErrorCode( info, &error ) );
    IAsyncInfo_Release( info );
    if (!on)
    {
        CHECK( status == Error && error == E_ACCESSDENIED );
        CHECK( IAsyncOperation_Geoposition_GetResults( op, &position ) == E_ACCESSDENIED );
        OK( IGeolocator_add_PositionChanged( geo, (void *)&ph, &token ) );
        CHECK( WaitForSingleObject( ph.event, 1000 ) == WAIT_TIMEOUT );
        printf( "off: %d checks, %d failures\n", checks, failures );
        return failures != 0;
    }
    CHECK( status == Completed && error == S_OK );
    OK( IAsyncOperation_Geoposition_GetResults( op, &position ) );
    if (!position) return 1;
    OK( IGeoposition_get_Coordinate( position, &coordinate ) );
    OK( IGeocoordinate_get_Latitude( coordinate, &lat ) );
    OK( IGeocoordinate_get_Longitude( coordinate, &lon ) );
    OK( IGeocoordinate_get_Accuracy( coordinate, &accuracy ) );
    CHECK( fabs( lat - want_lat ) < 1e-9 && fabs( lon - want_lon ) < 1e-9 );
    CHECK( accuracy > 0 );
    {
        IInspectable *with_point, *with_data;
        OK( IGeocoordinate_QueryInterface( coordinate, &IID_IGeocoordinateWithPoint_, (void **)&with_point ) );
        OK( CALL( with_point, 6, &point ) );
        if (point)
        {
            IInspectable *ipoint;
            OK( IInspectable_QueryInterface( point, &IID_IGeopoint_, (void **)&ipoint ) );
            OK( CALL( ipoint, 6, basic ) );
            CHECK( fabs( basic[0] - want_lat ) < 1e-9 && fabs( basic[1] - want_lon ) < 1e-9 );
        }
        OK( IGeocoordinate_QueryInterface( coordinate, &IID_IGeocoordinateWithPositionData_, (void **)&with_data ) );
        OK( CALL( with_data, 6, &source ) );
        CHECK( source == 2 );   /* WiFi, as run.sh gives it */
    }

    OK( IGeolocator_add_StatusChanged( geo, (void *)&sh, &token ) );
    CHECK( WaitForSingleObject( sh.event, 5000 ) == WAIT_OBJECT_0 );
    CHECK( sh.status == PositionStatus_Ready );
    OK( IGeolocator_add_PositionChanged( geo, (void *)&ph, &token ) );
    CHECK( WaitForSingleObject( ph.event, 5000 ) == WAIT_OBJECT_0 );
    CHECK( fabs( ph.latitude - want_lat ) < 1e-9 );
    printf( "on: %f, %f within %.0f m, point %f, %f, source %d\n", lat, lon, accuracy, basic[0], basic[1], source );
    printf( "on: %d checks, %d failures\n", checks, failures );
    return failures != 0;
}
