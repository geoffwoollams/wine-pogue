/* Live tiles and badges: what a Store app does with them, and that wine-pogue keeps it in the package's
 * Settings\tiles.xml across runs. Built with build.sh, run with run.sh (which serves the periodic URIs).
 *
 *   tiles.exe send PORT   queue of four (adaptive, peek, people group with a circle crop, block), a scheduled one,
 *                         a badge, and periodic tile and badge URIs on 127.0.0.1:PORT
 *   tiles.exe check       a new process: the schedule and queue read back from the file */
#define COBJMACROS
#include <stdio.h>
#include <windows.h>
#include <initguid.h>
#include <winstring.h>
#include <roapi.h>
#include <activation.h>
#include <appmodel.h>
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_Foundation_Collections
#include <windows.foundation.h>
#define WIDL_using_Windows_Data_Xml_Dom
#include <windows.data.xml.dom.h>
#define WIDL_using_Windows_UI_Notifications
#include <windows.ui.notifications.h>

static int checks, failures;
#define OK( expr ) do { HRESULT hr_ = (expr); checks++; if (FAILED(hr_)) { printf( "FAIL line %d: %s gave %#lx\n", __LINE__, #expr, hr_ ); failures++; } } while (0)
#define CHECK( cond ) do { checks++; if (!(cond)) { printf( "FAIL line %d: %s\n", __LINE__, #cond ); failures++; } } while (0)

static HSTRING hs( const WCHAR *s ) { HSTRING h; WindowsCreateString( s, wcslen( s ), &h ); return h; }

static void *factory( const WCHAR *name, const GUID *iid )
{
    void *ret = NULL;
    OK( RoGetActivationFactory( hs( name ), iid, &ret ) );
    return ret;
}

static IXmlDocument *xml( const WCHAR *text )
{
    IInspectable *obj = NULL;
    IXmlDocumentIO *io;
    IXmlDocument *doc = NULL;

    OK( RoActivateInstance( hs( L"Windows.Data.Xml.Dom.XmlDocument" ), &obj ) );
    OK( IInspectable_QueryInterface( obj, &IID_IXmlDocumentIO, (void **)&io ) );
    OK( IXmlDocumentIO_LoadXml( io, hs( text ) ) );
    IXmlDocumentIO_Release( io );
    OK( IInspectable_QueryInterface( obj, &IID_IXmlDocument, (void **)&doc ) );
    IInspectable_Release( obj );
    return doc;
}

static IUriRuntimeClass *uri( const WCHAR *s )
{
    IUriRuntimeClassFactory *f = factory( L"Windows.Foundation.Uri", &IID_IUriRuntimeClassFactory );
    IUriRuntimeClass *u = NULL;
    OK( IUriRuntimeClassFactory_CreateUri( f, hs( s ), &u ) );
    return u;
}

static INT64 now_ticks(void)
{
    FILETIME ft;
    GetSystemTimeAsFileTime( &ft );
    return ((INT64)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
}

static IReference_DateTime *boxed_time( INT64 ticks )
{
    IPropertyValueStatics *statics = factory( L"Windows.Foundation.PropertyValue", &IID_IPropertyValueStatics );
    IReference_DateTime *ref = NULL;
    IInspectable *boxed = NULL;
    DateTime t = { ticks };

    OK( IPropertyValueStatics_CreateDateTime( statics, t, &boxed ) );
    OK( IInspectable_QueryInterface( boxed, &IID_IReference_DateTime, (void **)&ref ) );
    IInspectable_Release( boxed );
    return ref;
}

static void update( ITileUpdater *updater, const WCHAR *tag, const WCHAR *text, INT64 expires )
{
    ITileNotificationFactory *f = factory( L"Windows.UI.Notifications.TileNotification", &IID_ITileNotificationFactory );
    ITileNotification *n = NULL;

    OK( ITileNotificationFactory_CreateTileNotification( f, xml( text ), &n ) );
    if (!n) return;
    OK( ITileNotification_put_Tag( n, hs( tag ) ) );
    if (expires) OK( ITileNotification_put_ExpirationTime( n, boxed_time( expires ) ) );
    OK( ITileUpdater_Update( updater, n ) );
    ITileNotification_Release( n );
}

static const WCHAR weather[] =
    L"<tile><visual branding=\"nameAndLogo\" displayName=\"Tile test\">"
    L"<binding template=\"TileMedium\" hint-textStacking=\"center\">"
    L"<image placement=\"background\" src=\"Assets/sky.png\" hint-overlay=\"20\"/>"
    L"<text hint-style=\"caption\" hint-align=\"center\">Thursday</text>"
    L"<text hint-style=\"header\" hint-align=\"center\">21\x00b0</text>"
    L"<text hint-style=\"captionSubtle\" hint-align=\"center\">Light showers</text></binding>"
    L"<binding template=\"TileWide\"><image placement=\"background\" src=\"Assets/sky.png\"/>"
    L"<text hint-style=\"subtitle\">21\x00b0 Light showers</text></binding></visual></tile>";

static const WCHAR peek[] =
    L"<tile><visual version=\"2\"><binding template=\"TileSquare150x150PeekImageAndText01\" fallback=\"TileSquarePeekImageAndText01\">"
    L"<image id=\"1\" src=\"ms-appdata:///local/photo.png\" alt=\"photo\"/>"
    L"<text id=\"1\">Holiday</text><text id=\"2\">12 new photos</text><text id=\"3\">from the beach</text>"
    L"<text id=\"4\">yesterday</text></binding></visual></tile>";

static const WCHAR people[] =
    L"<tile><visual><binding template=\"TileMedium\" branding=\"name\">"
    L"<group><subgroup hint-weight=\"40\"><image src=\"ms-appx:///Assets/face.png\" hint-crop=\"circle\"/></subgroup>"
    L"<subgroup hint-textStacking=\"center\"><text hint-style=\"base\">Ana</text>"
    L"<text hint-style=\"captionSubtle\">online</text></subgroup></group>"
    L"<text hint-style=\"captionSubtle\" hint-wrap=\"true\" hint-maxLines=\"2\">See you at six by the station?</text>"
    L"</binding></visual></tile>";

static const WCHAR block[] =
    L"<tile><visual><binding template=\"TileSquareBlock\"><text id=\"1\">42</text><text id=\"2\">points today</text>"
    L"</binding></visual></tile>";

static const WCHAR scheduled_xml[] =
    L"<tile><visual version=\"2\"><binding template=\"TileSquare150x150Text01\" fallback=\"TileSquareText01\">"
    L"<text id=\"1\">Later</text><text id=\"2\">A scheduled</text><text id=\"3\">notification</text>"
    L"<text id=\"4\">arrived</text></binding></visual></tile>";

static UINT32 schedule_size( ITileUpdater *updater )
{
    IVectorView_ScheduledTileNotification *list = NULL;
    UINT32 n = ~0u;

    OK( ITileUpdater_GetScheduledTileNotifications( updater, &list ) );
    if (list)
    {
        IVectorView_ScheduledTileNotification_get_Size( list, &n );
        IVectorView_ScheduledTileNotification_Release( list );
    }
    return n;
}

static ITileUpdater *tile_updater(void)
{
    ITileUpdateManagerStatics *m = factory( L"Windows.UI.Notifications.TileUpdateManager", &IID_ITileUpdateManagerStatics );
    ITileUpdater *updater = NULL;
    OK( ITileUpdateManagerStatics_CreateTileUpdaterForApplication( m, &updater ) );
    return updater;
}

static void send( const WCHAR *port )
{
    ITileUpdater *updater = tile_updater();
    ITileUpdater2 *updater2 = NULL;
    IScheduledTileNotificationFactory *sf = factory( L"Windows.UI.Notifications.ScheduledTileNotification", &IID_IScheduledTileNotificationFactory );
    IScheduledTileNotification *scheduled = NULL;
    IBadgeUpdateManagerStatics *bm = factory( L"Windows.UI.Notifications.BadgeUpdateManager", &IID_IBadgeUpdateManagerStatics );
    IBadgeNotificationFactory *bf = factory( L"Windows.UI.Notifications.BadgeNotification", &IID_IBadgeNotificationFactory );
    IBadgeUpdater *badges = NULL;
    IBadgeNotification *badge = NULL;
    WCHAR url[128];
    DateTime when;

    if (!updater) return;
    OK( ITileUpdater_Clear( updater ) );
    OK( ITileUpdater_QueryInterface( updater, &IID_ITileUpdater2, (void **)&updater2 ) );
    if (updater2) OK( ITileUpdater2_EnableNotificationQueueForSquare150x150( updater2, TRUE ) );
    OK( ITileUpdater_EnableNotificationQueue( updater, TRUE ) );
    update( updater, L"block", block, now_ticks() + 3600 * 10000000LL );
    update( updater, L"people", people, 0 );
    update( updater, L"peek", peek, 0 );
    update( updater, L"weather", weather, 0 );
    update( updater, L"weather", weather, 0 );   /* same tag: replaces, the queue stays at four */
    /* one an hour ago that expired: gone from the tile at once */
    update( updater, L"old", block, now_ticks() - 3600 * 10000000LL );

    while (schedule_size( updater )) { /* from an earlier run */
        IVectorView_ScheduledTileNotification *list = NULL;
        IScheduledTileNotification *s = NULL;
        ITileUpdater_GetScheduledTileNotifications( updater, &list );
        IVectorView_ScheduledTileNotification_GetAt( list, 0, &s );
        OK( ITileUpdater_RemoveFromSchedule( updater, s ) );
        IScheduledTileNotification_Release( s );
        IVectorView_ScheduledTileNotification_Release( list );
    }
    when.UniversalTime = now_ticks() + 90 * 10000000LL;   /* in a minute and a half */
    OK( IScheduledTileNotificationFactory_CreateScheduledTileNotification( sf, xml( scheduled_xml ), when, &scheduled ) );
    if (scheduled)
    {
        OK( IScheduledTileNotification_put_Id( scheduled, hs( L"later" ) ) );
        OK( IScheduledTileNotification_put_Tag( scheduled, hs( L"later" ) ) );
        OK( ITileUpdater_AddToSchedule( updater, scheduled ) );
    }
    CHECK( schedule_size( updater ) == 1 );

    swprintf( url, ARRAY_SIZE(url), L"http://127.0.0.1:%s/tile.xml", port );
    OK( ITileUpdater_StartPeriodicUpdate( updater, uri( url ), PeriodicUpdateRecurrence_HalfHour ) );

    OK( IBadgeUpdateManagerStatics_CreateBadgeUpdaterForApplication( bm, &badges ) );
    OK( IBadgeNotificationFactory_CreateBadgeNotification( bf, xml( L"<badge value=\"7\"/>" ), &badge ) );
    if (badges && badge) OK( IBadgeUpdater_Update( badges, badge ) );
    swprintf( url, ARRAY_SIZE(url), L"http://127.0.0.1:%s/badge.xml", port );
    if (badges) OK( IBadgeUpdater_StartPeriodicUpdate( badges, uri( url ), PeriodicUpdateRecurrence_Hour ) );
}

static void check(void)
{
    ITileUpdater *updater = tile_updater();
    if (!updater) return;
    CHECK( schedule_size( updater ) == 1 );   /* read back from the file */
}

int main( int argc, char **argv )
{
    WCHAR family[PACKAGE_FAMILY_NAME_MAX_LENGTH + 1], port[16];
    UINT32 len = ARRAY_SIZE(family);

    RoInitialize( RO_INIT_MULTITHREADED );
    if (GetCurrentPackageFamilyName( &len, family )) printf( "no package identity: nothing is saved\n" );
    else printf( "package %ls\n", family );
    if (argc > 2 && !strcmp( argv[1], "send" ))
    {
        MultiByteToWideChar( CP_ACP, 0, argv[2], -1, port, ARRAY_SIZE(port) );
        send( port );
    }
    else check();
    printf( "%d checks, %d failures\n", checks, failures );
    return failures != 0;
}
