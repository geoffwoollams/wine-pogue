/* resprobe NAME...: prints each named resource of the app's resources ("Resources/AppName") as ResourceManager
 * gives it, with its Language qualifier. Run from a package folder: without a package identity the folder of the
 * program is the package's. Tests that a bundle's resource packages (other languages) are merged with the app's. */
#define COBJMACROS
#include <stdio.h>
#include <windows.h>
#include <roapi.h>
#include <initguid.h>
#include <winstring.h>
#define WIDL_using_Windows_Foundation
#define WIDL_using_Windows_Foundation_Collections
#define WIDL_using_Windows_ApplicationModel_Resources_Core
#include "windows.applicationmodel.resources.core.h"

static HSTRING str( const WCHAR *s )
{
    HSTRING h;
    WindowsCreateString( s, wcslen( s ), &h );
    return h;
}

int wmain( int argc, WCHAR **argv )
{
    IResourceManagerStatics *statics;
    IResourceManager *manager;
    IResourceMap *map;
    HSTRING name, value, lang;
    IResourceCandidate *candidate;
    HRESULT hr;
    int i, failed = 0;

    RoInitialize( RO_INIT_MULTITHREADED );
    name = str( L"Windows.ApplicationModel.Resources.Core.ResourceManager" );
    if (FAILED(hr = RoGetActivationFactory( name, &IID_IResourceManagerStatics, (void **)&statics )))
    {
        printf( "no ResourceManager: %#lx\n", hr );
        return 2;
    }
    IResourceManagerStatics_get_Current( statics, &manager );
    if (FAILED(hr = IResourceManager_get_MainResourceMap( manager, &map )))
    {
        printf( "no resource map: %#lx\n", hr );
        return 2;
    }
    for (i = 1; i < argc; i++)
    {
        if (FAILED(hr = IResourceMap_GetValue( map, str( argv[i] ), &candidate )))
        {
            printf( "%ls: failed %#lx\n", argv[i], hr );
            failed++;
            continue;
        }
        IResourceCandidate_get_ValueAsString( candidate, &value );
        lang = NULL;
        IResourceCandidate_GetQualifierValue( candidate, str( L"Language" ), &lang );
        printf( "%ls [%ls]: %ls\n", argv[i], lang ? WindowsGetStringRawBuffer( lang, NULL ) : L"-",
                WindowsGetStringRawBuffer( value, NULL ) );
        IResourceCandidate_Release( candidate );
    }
    return failed;
}
