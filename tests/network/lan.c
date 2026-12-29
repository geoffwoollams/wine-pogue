/* What an app reaches with WINE_UWP_NET=lan (argument "lan"), WINE_UWP_NET=remote ("remote"), WINE_UWP_BLOCK_NET=1 ("none") and without them ("open"): run
 * by run.sh, whose network has addresses of a LAN and of an internet, all of which would answer */
#define COBJMACROS
#define _WIN32_WINNT 0x0A00
#include <winsock2.h>
#include <ws2tcpip.h>
#include <mswsock.h>
#include <windows.h>
#define _WINHTTP_INTERNAL_
#include <http.h>
#undef _WINHTTP_INTERNAL_
#include <winhttp.h>
#include <iphlpapi.h>
#include <icmpapi.h>
#include <initguid.h>
#include <netlistmgr.h>
#include <windns.h>
#include <stdio.h>

typedef BOOL (WINAPI *state_fn)( DWORD *, DWORD );
typedef BOOL (WINAPI *check_fn)( const char *, DWORD, DWORD );
typedef void *(WINAPI *iopen_fn)( const char *, DWORD, const char *, const char *, DWORD );
typedef void *(WINAPI *iurl_fn)( void *, const char *, const char *, DWORD, DWORD, DWORD_PTR );

static int failures, checks, lan, none, remote;   /* lan: or less */

static void check( const char *what, int ok, int error, DWORD ms )
{
    if (!ok && !error) error = WSAGetLastError();   /* (arguments may be evaluated before the call that failed) */
    checks++;
    if (!ok) failures++;
    if (!ok || getenv( "VERBOSE" )) printf( "%s %s (error %d, %lu ms)\n", ok ? "ok  " : "FAIL", what, error, ms );
}

static int make_addr( const char *text, int port, struct sockaddr_storage *addr )
{
    memset( addr, 0, sizeof(*addr) );
    if (strchr( text, ':' ))
    {
        struct sockaddr_in6 *in6 = (struct sockaddr_in6 *)addr;
        in6->sin6_family = AF_INET6;
        in6->sin6_port = htons( port );
        inet_pton( AF_INET6, text, &in6->sin6_addr );
        return sizeof(*in6);
    }
    ((struct sockaddr_in *)addr)->sin_family = AF_INET;
    ((struct sockaddr_in *)addr)->sin_port = htons( port );
    inet_pton( AF_INET, text, &((struct sockaddr_in *)addr)->sin_addr );
    return sizeof(struct sockaddr_in);
}

static SOCKET make_socket( const char *text, int type )
{
    int off = 0;
    SOCKET s = socket( strchr( text, ':' ) ? AF_INET6 : AF_INET, type, 0 );
    if (strchr( text, ':' )) setsockopt( s, IPPROTO_IPV6, IPV6_V6ONLY, (char *)&off, sizeof(off) );
    return s;
}

/* reach: whether the address answers */
static void test_addr( const char *text, int reach )
{
    static GUID guid = WSAID_CONNECTEX;
    struct sockaddr_storage addr, own;
    LPFN_CONNECTEX connect_ex = NULL;
    char what[128], buf[64];
    int ret, err, len = make_addr( text, 7000, &addr ), own_len;
    OVERLAPPED ovr = {0};
    DWORD start, ms, size;
    u_long on = 1;
    SOCKET s;

    s = make_socket( text, SOCK_STREAM );
    start = GetTickCount();
    ret = connect( s, (struct sockaddr *)&addr, len ); err = ret ? WSAGetLastError() : 0; ms = GetTickCount() - start;
    sprintf( what, "connect %s", text );
    check( what, reach ? !ret : (ret && err == WSAENETUNREACH && ms < 100), err, ms );
    if (reach) check( "  recv", recv( s, buf, 5, 0 ) == 5, WSAGetLastError(), 0 );
    closesocket( s );

    s = make_socket( text, SOCK_STREAM );
    ioctlsocket( s, FIONBIO, &on );
    ret = connect( s, (struct sockaddr *)&addr, len ); err = WSAGetLastError();
    sprintf( what, "connect without waiting %s", text );
    check( what, ret && err == (reach ? WSAEWOULDBLOCK : WSAENETUNREACH), err, 0 );
    closesocket( s );

    s = make_socket( text, SOCK_STREAM );
    memset( &own, 0, sizeof(own) );
    own.ss_family = addr.ss_family;
    bind( s, (struct sockaddr *)&own, len );
    WSAIoctl( s, SIO_GET_EXTENSION_FUNCTION_POINTER, &guid, sizeof(guid), &connect_ex, sizeof(connect_ex), &size, NULL, NULL );
    ovr.hEvent = CreateEventW( NULL, TRUE, FALSE, NULL );
    ret = connect_ex( s, (struct sockaddr *)&addr, len, NULL, 0, &size, &ovr ); err = ret ? 0 : WSAGetLastError();
    sprintf( what, "ConnectEx %s", text );
    check( what, reach ? (ret || err == ERROR_IO_PENDING) : (!ret && err == WSAENETUNREACH), err, 0 );
    if (reach) check( "  its end", !WaitForSingleObject( ovr.hEvent, 3000 ) && !ovr.Internal, (int)ovr.Internal, 0 );
    closesocket( s );
    CloseHandle( ovr.hEvent );

    s = make_socket( text, SOCK_DGRAM );
    ms = 3000;
    setsockopt( s, SOL_SOCKET, SO_RCVTIMEO, (char *)&ms, sizeof(ms) );
    ret = sendto( s, "x", 1, 0, (struct sockaddr *)&addr, len ); err = ret == 1 ? 0 : WSAGetLastError();
    sprintf( what, "sendto %s", text );
    check( what, reach ? ret == 1 : (ret == -1 && err == WSAENETUNREACH), err, 0 );
    if (reach) check( "  its answer", recv( s, buf, sizeof(buf), 0 ) == 6, WSAGetLastError(), 0 );
    closesocket( s );

    /* the usual way to find the computer's own address: nothing is sent */
    s = make_socket( text, SOCK_DGRAM );
    ret = connect( s, (struct sockaddr *)&addr, len ); err = WSAGetLastError();
    own_len = sizeof(own);
    sprintf( what, "connect a datagram socket %s", text );
    if (none && !reach)   /* there isn't even that */
    {
        check( what, ret && err == WSAENETUNREACH, err, 0 );
        closesocket( s );
        return;
    }
    if (remote && !reach && ret && err == WSAENETUNREACH)   /* there is no route at all */
    {
        closesocket( s );
        return;
    }
    check( what, !ret && !getsockname( s, (struct sockaddr *)&own, &own_len ), err, 0 );
    ret = send( s, "x", 1, 0 ); err = ret == 1 ? 0 : WSAGetLastError();
    check( "  send", reach ? ret == 1 : (ret == -1 && err == WSAENETUNREACH), err, 0 );
    memset( &ovr, 0, sizeof(ovr) );
    ovr.hEvent = CreateEventW( NULL, TRUE, FALSE, NULL );
    ret = WriteFile( (HANDLE)s, "x", 1, &size, &ovr );
    if (!ret && (err = GetLastError()) == ERROR_IO_PENDING) ret = GetOverlappedResult( (HANDLE)s, &ovr, &size, TRUE ), err = GetLastError();
    check( "  WriteFile", (!ret) == (!reach), err, 0 );
    CloseHandle( ovr.hEvent );
    closesocket( s );
}

/* answers on this computer as run.sh's far side does */
static DWORD CALLBACK answer_here( void *arg )
{
    SOCKET *s = arg, c;
    struct sockaddr_storage from;
    char buf[64] = "echo ";
    int len, size;
    fd_set set;

    for (;;)
    {
        FD_ZERO( &set );
        FD_SET( s[0], &set );
        FD_SET( s[1], &set );
        if (select( 0, &set, NULL, NULL, NULL ) <= 0) return 1;
        if (FD_ISSET( s[0], &set ) && (c = accept( s[0], NULL, NULL )) != INVALID_SOCKET)
        {
            send( c, "hello", 5, 0 );
            closesocket( c );
        }
        len = sizeof(from);
        if (FD_ISSET( s[1], &set ) && (size = recvfrom( s[1], buf + 5, sizeof(buf) - 5, 0, (struct sockaddr *)&from, &len )) > 0)
            sendto( s[1], buf, size + 5, 0, (struct sockaddr *)&from, len );
    }
}

static void listen_here( const char *text )
{
    struct sockaddr_storage addr;
    int len = make_addr( text, 7000, &addr );
    SOCKET *s = malloc( 2 * sizeof(*s) );

    s[0] = socket( addr.ss_family, SOCK_STREAM, 0 );
    s[1] = socket( addr.ss_family, SOCK_DGRAM, 0 );
    check( "listening here", !bind( s[0], (struct sockaddr *)&addr, len ) && !listen( s[0], 5 ) &&
           !bind( s[1], (struct sockaddr *)&addr, len ), WSAGetLastError(), 0 );
    CloseHandle( CreateThread( NULL, 0, answer_here, s, 0, NULL ) );
}

/* a question an app sends by itself */
static void test_name_server( const char *text, int reach )
{
    static const char question[] = "\1\2\1\0\0\1\0\0\0\0\0\0\6d-name\4test\0\0\1\0\1";
    struct sockaddr_storage addr;
    int len = make_addr( text, 53, &addr ), ret, ms = 3000;
    SOCKET s = socket( AF_INET, SOCK_DGRAM, 0 );
    char buf[512];

    setsockopt( s, SOL_SOCKET, SO_RCVTIMEO, (char *)&ms, sizeof(ms) );
    ret = sendto( s, question, sizeof(question) - 1, 0, (struct sockaddr *)&addr, len );
    check( "question to a name server", (ret > 0) == reach, WSAGetLastError(), 0 );
    if (reach) check( "  its answer", recv( s, buf, sizeof(buf), 0 ) > 0, WSAGetLastError(), 0 );
    closesocket( s );
    s = socket( AF_INET, SOCK_STREAM, 0 );
    check( "connection to a name server", (!connect( s, (struct sockaddr *)&addr, len )) == reach, WSAGetLastError(), 0 );
    closesocket( s );
}

/* What comes in: the far side is asked, over the internet, to try a port of ours from each of its addresses */
static int come_in( int type, const char *from, int port )
{
    struct sockaddr_storage addr;
    int len = make_addr( "203.0.113.5", 7001, &addr );
    char text[64];
    SOCKET s = socket( AF_INET, SOCK_STREAM, 0 );

    if (connect( s, (struct sockaddr *)&addr, len )) return 0;
    sprintf( text, "%s %s %d\n", !type ? "get" : type == SOCK_STREAM ? "tcp" : "udp", from, port );
    send( s, text, strlen( text ), 0 );
    recv( s, text, 1, 0 );   /* done */
    closesocket( s );
    return 1;
}

static void test_incoming(void)
{
    static const struct { const char *from; int reach; } tests[] =
    { { "192.168.50.9", 0 }, { "203.0.113.5", 1 }, { "25.9.9.9", 0 }, { "26.9.9.9", 0 }, { "2001:db8:50::9", 0 }, { "2001:db8:1::9", 1 }, { "192.168.50.9", 0 } };
    static GUID guid = WSAID_ACCEPTEX;
    LPFN_ACCEPTEX accept_ex;
    struct sockaddr_storage addr;
    int i, off = 0, len = make_addr( "::", 7200, &addr ), ms = 500, ret, want;
    SOCKET s = socket( AF_INET6, SOCK_STREAM, 0 ), u = socket( AF_INET6, SOCK_DGRAM, 0 ), c;
    struct timeval time = { 0, 500000 };
    OVERLAPPED ovr = {0};
    char buf[256], what[64];
    WSAEVENT event = WSACreateEvent();
    u_long on = 1;
    DWORD size;
    fd_set set;

    setsockopt( s, IPPROTO_IPV6, IPV6_V6ONLY, (char *)&off, sizeof(off) );
    setsockopt( u, IPPROTO_IPV6, IPV6_V6ONLY, (char *)&off, sizeof(off) );
    setsockopt( u, SOL_SOCKET, SO_RCVTIMEO, (char *)&ms, sizeof(ms) );
    check( "listening", !bind( s, (struct sockaddr *)&addr, len ) && !listen( s, 5 ) && !bind( u, (struct sockaddr *)&addr, len ), WSAGetLastError(), 0 );
    for (i = 0; i < ARRAYSIZE(tests); i++)
    {
        want = tests[i].reach || !remote;
        come_in( SOCK_STREAM, tests[i].from, 7200 );
        FD_ZERO( &set );
        FD_SET( s, &set );
        ret = select( 0, &set, NULL, NULL, &time );
        sprintf( what, "a connection from %s is told", tests[i].from );
        check( what, ret == want, ret, 0 );
        on = 1;
        ioctlsocket( s, FIONBIO, &on );
        c = accept( s, NULL, NULL );
        sprintf( what, "a connection from %s", tests[i].from );
        check( what, (c != INVALID_SOCKET) == want, WSAGetLastError(), 0 );
        if (c != INVALID_SOCKET)
        {
            on = 0;
            ioctlsocket( c, FIONBIO, &on );
            check( "  what it says", recv( c, buf, 5, 0 ) == 5 && !memcmp( buf, "hello", 5 ), WSAGetLastError(), 0 );
            closesocket( c );
        }
        come_in( SOCK_DGRAM, tests[i].from, 7200 );
        ret = recv( u, buf, sizeof(buf), 0 );
        sprintf( what, "a datagram from %s", tests[i].from );
        check( what, (ret == 5) == want, WSAGetLastError(), 0 );
    }

    /* as events */
    WSAEventSelect( s, event, FD_ACCEPT );
    come_in( SOCK_STREAM, "192.168.50.9", 7200 );
    check( "event of a connection near by", (WaitForSingleObject( event, 300 ) == WAIT_OBJECT_0) == !remote, 0, 0 );
    if (!remote) closesocket( accept( s, NULL, NULL ) );
    WSAResetEvent( event );
    come_in( SOCK_STREAM, "203.0.113.5", 7200 );
    check( "event of a connection", WaitForSingleObject( event, 1000 ) == WAIT_OBJECT_0, 0, 0 );
    c = accept( s, NULL, NULL );
    check( "  it", c != INVALID_SOCKET, WSAGetLastError(), 0 );
    closesocket( c );
    WSAEventSelect( s, NULL, 0 );

    /* with an AcceptEx that waits */
    WSAIoctl( s, SIO_GET_EXTENSION_FUNCTION_POINTER, &guid, sizeof(guid), &accept_ex, sizeof(accept_ex), &size, NULL, NULL );
    c = socket( AF_INET6, SOCK_STREAM, 0 );
    ovr.hEvent = CreateEventW( NULL, TRUE, FALSE, NULL );
    ret = accept_ex( s, c, buf, 0, 64, 64, &size, &ovr );
    check( "AcceptEx", !ret && WSAGetLastError() == ERROR_IO_PENDING, WSAGetLastError(), 0 );
    if (remote)
    {
        come_in( SOCK_STREAM, "192.168.50.9", 7200 );
        check( "AcceptEx near by", WaitForSingleObject( ovr.hEvent, 300 ) == WAIT_TIMEOUT, 0, 0 );
    }
    come_in( SOCK_STREAM, "203.0.113.5", 7200 );
    check( "AcceptEx gets one", !WaitForSingleObject( ovr.hEvent, 1000 ) && !ovr.Internal && recv( c, buf, 5, 0 ) == 5, (int)ovr.Internal, 0 );
    closesocket( c );
    CloseHandle( ovr.hEvent );
    closesocket( s );
    closesocket( u );
}

/* what listens for the app in a process of Wine's own */
static void test_http_server(void)
{
    static const struct { const char *from; int reach; } tests[] = { { "192.168.50.9", 0 }, { "203.0.113.5", 1 } };
    HTTPAPI_VERSION version = HTTPAPI_VERSION_1;
    struct sockaddr_storage addr;
    int i, ret, len = make_addr( "127.0.0.1", 7500, &addr );
    SOCKET s = socket( AF_INET, SOCK_STREAM, 0 );
    static char buf[8192];
    HANDLE queue = NULL;
    char what[64];
    DWORD size;

    ret = HttpInitialize( version, HTTP_INITIALIZE_SERVER, NULL );
    if (!ret) ret = HttpCreateHttpHandle( &queue, 0 );
    if (!ret) ret = HttpAddUrl( queue, L"http://+:7500/", NULL );
    check( "HTTP server", !ret, ret, 0 );
    check( "own HTTP server", !connect( s, (struct sockaddr *)&addr, len ), 0, 0 );
    closesocket( s );
    for (i = 0; i < ARRAYSIZE(tests); i++)
    {
        OVERLAPPED ovr = {0};
        ovr.hEvent = CreateEventW( NULL, TRUE, FALSE, NULL );
        ret = HttpReceiveHttpRequest( queue, HTTP_NULL_ID, 0, (HTTP_REQUEST *)buf, sizeof(buf), &size, &ovr );
        come_in( 0, tests[i].from, 7500 );
        if (ret == ERROR_IO_PENDING) ret = WaitForSingleObject( ovr.hEvent, 700 );
        sprintf( what, "a request from %s", tests[i].from );
        check( what, (!ret) == (tests[i].reach || !remote), ret, 0 );
        CancelIo( queue );
        WaitForSingleObject( ovr.hEvent, 1000 );
        CloseHandle( ovr.hEvent );
    }
    HttpRemoveUrl( queue, L"http://+:7500/" );
    CloseHandle( queue );
}

/* a program of this computer that isn't the app: remote.sh has one with ports 7100 (TCP and UDP), which also tries ours */
static void test_others(void)
{
    struct sockaddr_storage addr;
    int len = make_addr( "127.0.0.1", 7100, &addr ), i, ret, ms = 1500;
    SOCKET s = socket( AF_INET, SOCK_STREAM, 0 ), u = socket( AF_INET, SOCK_DGRAM, 0 ), c;
    struct timeval time = { 1, 500000 };
    char buf[64];
    fd_set set;

    ret = connect( s, (struct sockaddr *)&addr, len );
    check( "another program's port", !ret == !remote, WSAGetLastError(), 0 );
    closesocket( s );
    ret = sendto( u, "x", 1, 0, (struct sockaddr *)&addr, len );
    check( "another program's UDP port", (ret == 1) == !remote, WSAGetLastError(), 0 );
    closesocket( u );
    len = make_addr( "192.168.50.2", 7100, &addr );
    s = socket( AF_INET, SOCK_STREAM, 0 );
    ret = connect( s, (struct sockaddr *)&addr, len );
    check( "another program's port, by this computer's address", !ret == !remote, WSAGetLastError(), 0 );
    closesocket( s );

    /* it tries 7300 all the time */
    len = make_addr( "0.0.0.0", 7300, &addr );
    s = socket( AF_INET, SOCK_STREAM, 0 );
    u = socket( AF_INET, SOCK_DGRAM, 0 );
    setsockopt( u, SOL_SOCKET, SO_RCVTIMEO, (char *)&ms, sizeof(ms) );
    check( "listening for others", !bind( s, (struct sockaddr *)&addr, len ) && !listen( s, 5 ) && !bind( u, (struct sockaddr *)&addr, len ), WSAGetLastError(), 0 );
    FD_ZERO( &set );
    FD_SET( s, &set );
    ret = select( 0, &set, NULL, NULL, &time );
    check( "another program's connection", ret == !remote, ret, 0 );
    ret = recv( u, buf, sizeof(buf), 0 );
    check( "another program's datagram", (ret > 0) == !remote, WSAGetLastError(), 0 );

    /* the app's own, some gone before they are looked at */
    len = make_addr( "127.0.0.1", 7300, &addr );
    for (i = 0; i < 5; i++)
    {
        SOCKET a = socket( AF_INET, SOCK_STREAM, 0 ), b = socket( AF_INET, SOCK_DGRAM, 0 );
        check( "own connection", !connect( a, (struct sockaddr *)&addr, len ), WSAGetLastError(), 0 );
        send( a, "own", 3, 0 );
        sendto( b, "own", 3, 0, (struct sockaddr *)&addr, len );
        closesocket( a );
        closesocket( b );
        if (!remote) continue;
        c = accept( s, NULL, NULL );
        check( "  accepted", c != INVALID_SOCKET && recv( c, buf, 3, 0 ) == 3 && !memcmp( buf, "own", 3 ), WSAGetLastError(), 0 );
        closesocket( c );
        check( "  datagram", recv( u, buf, sizeof(buf), 0 ) == 3 && !memcmp( buf, "own", 3 ), WSAGetLastError(), 0 );
    }
    closesocket( s );
    closesocket( u );
}

/* what asks a name server: seen in run.sh's log */
static void test_names(void)
{
    struct sockaddr_in addr = { AF_INET };
    DNS_RECORDA *records = NULL;
    char host[256] = "";
    int ret;

    ret = DnsQuery_A( "a-name.test", DNS_TYPE_A, DNS_QUERY_BYPASS_CACHE, NULL, (void *)&records, NULL );
    check( "DnsQuery", none ? ret == DNS_ERROR_RCODE_NAME_ERROR : remote ? !ret : ret != 0, ret, 0 );
    if (remote)   /* its server answers it, others in the network aren't asked */
    {
        IP4_ARRAY servers = { 1, { inet_addr( "192.168.50.9" ) } };
        DWORD start = GetTickCount();

        check( "DnsQuery of the server in use", !DnsQuery_A( "b-name.test", DNS_TYPE_A, DNS_QUERY_BYPASS_CACHE, &servers, (void *)&records, NULL ), 0, 0 );
        servers.AddrArray[0] = inet_addr( "192.168.50.10" );
        ret = DnsQuery_A( "c-name.test", DNS_TYPE_TEXT, DNS_QUERY_BYPASS_CACHE, &servers, (void *)&records, NULL );
        check( "DnsQuery of another", ret && GetTickCount() - start < 1000, ret, GetTickCount() - start );
        test_name_server( "192.168.50.9", 1 );
        test_name_server( "192.168.50.10", 0 );
    }
    if (!none) return;
    ret = DnsQuery_A( "a-name.test", DNS_TYPE_TEXT, DNS_QUERY_BYPASS_CACHE, NULL, (void *)&records, NULL );
    check( "DnsQuery for text", ret == DNS_ERROR_RCODE_NAME_ERROR, ret, 0 );
    addr.sin_addr.s_addr = inet_addr( "203.0.113.5" );
    check( "gethostbyaddr", !gethostbyaddr( (char *)&addr.sin_addr, 4, AF_INET ) && WSAGetLastError() == WSAHOST_NOT_FOUND, WSAGetLastError(), 0 );
    ret = getnameinfo( (struct sockaddr *)&addr, sizeof(addr), host, sizeof(host), NULL, 0, 0 );
    check( "getnameinfo", !ret && !strcmp( host, "203.0.113.5" ), ret, 0 );
    ret = getnameinfo( (struct sockaddr *)&addr, sizeof(addr), host, sizeof(host), NULL, 0, NI_NAMEREQD );
    check( "getnameinfo, a name only", ret == EAI_NONAME, ret, 0 );
}

static void test_ping( const char *text, int reach )
{
    char reply[256], what[64];
    HANDLE icmp = IcmpCreateFile();
    DWORD start = GetTickCount(), ret, err, ms;

    ret = IcmpSendEcho( icmp, inet_addr( text ), "ping", 4, NULL, reply, sizeof(reply), 2000 );
    err = GetLastError(); ms = GetTickCount() - start;
    if (ret && ((ICMP_ECHO_REPLY *)reply)->Status) ret = 0;
    sprintf( what, "ping %s", text );
    check( what, (!ret) == (!reach) && (reach || ms < 500), err, ms );
    IcmpCloseHandle( icmp );
}

static int request( const WCHAR *method, const WCHAR *host, int port, const WCHAR *path, DWORD flags, DWORD *status, char *body, DWORD *err )
{
    HINTERNET ses = WinHttpOpen( L"test", WINHTTP_ACCESS_TYPE_NO_PROXY, NULL, NULL, 0 ), con, req;
    DWORD size = sizeof(*status), read = 0;
    int ret;

    *status = 0; *err = 0; body[0] = 0;
    WinHttpSetTimeouts( ses, 5000, 5000, 5000, 5000 );
    con = WinHttpConnect( ses, host, port, 0 );
    req = WinHttpOpenRequest( con, method, path, NULL, NULL, NULL, flags );
    ret = WinHttpSendRequest( req, NULL, 0, (void *)"{}", wcscmp( method, L"POST" ) ? 0 : 2, wcscmp( method, L"POST" ) ? 0 : 2, 0 ) && WinHttpReceiveResponse( req, NULL );
    if (!ret) *err = GetLastError();
    else
    {
        WinHttpQueryHeaders( req, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, NULL, status, &size, NULL );
        WinHttpReadData( req, body, 200, &read );
        body[read] = 0;
    }
    WinHttpCloseHandle( req ); WinHttpCloseHandle( con ); WinHttpCloseHandle( ses );
    return ret;
}

static int http( const WCHAR *host, int port, const WCHAR *path, DWORD flags, DWORD *status, char *body, DWORD *err )
{
    return request( L"GET", host, port, path, flags, status, body, err );
}

/* what the fake Xbox Live answers in the process: signing in, achievements, friends */
static void test_xbox_live(void)
{
    static const struct { const char *what; const WCHAR *method, *host, *path; const char *answer; } tests[] =
    {
        { "Xbox Live: user token", L"POST", L"user.auth.xboxlive.com", L"/user/authenticate", "Token" },
        { "Xbox Live: XSTS token", L"POST", L"xsts.auth.xboxlive.com", L"/xsts/authorize", "Token" },
        { "Xbox Live: achievements", L"GET", L"achievements.xboxlive.com", L"/users/xuid(2533274790395904)/achievements", "achievements" },
        { "Xbox Live: friends", L"GET", L"social.xboxlive.com", L"/users/me/people", "people" },
    };
    DWORD status, err;
    char body[256];
    int i, ret;

    for (i = 0; i < ARRAYSIZE(tests); i++)
    {
        ret = request( tests[i].method, tests[i].host, 443, tests[i].path, WINHTTP_FLAG_SECURE, &status, body, &err );
        check( tests[i].what, none ? !ret : ret && status == 200 && strstr( body, tests[i].answer ), ret ? status : err, 0 );
    }
}

static void test_http(void)
{
    HMODULE wininet = LoadLibraryA( "wininet.dll" );
    iopen_fn iopen = (iopen_fn)GetProcAddress( wininet, "InternetOpenA" );
    iurl_fn iurl = (iurl_fn)GetProcAddress( wininet, "InternetOpenUrlA" );
    state_fn state = (state_fn)GetProcAddress( wininet, "InternetGetConnectedState" );
    check_fn check_connection = (check_fn)GetProcAddress( wininet, "InternetCheckConnectionA" );
    INetworkListManager *manager;
    NLM_CONNECTIVITY connectivity = 0;
    VARIANT_BOOL connected = 0;
    DWORD status, err, start, flags;
    char body[256];
    void *ses, *req;
    int ret;

    start = GetTickCount();
    ret = http( L"outside.test", 8000, L"/", 0, &status, body, &err );
    check( "winhttp outside", (!ret) == lan && (!lan || GetTickCount() - start < 1000), err, GetTickCount() - start );
    ret = http( L"lan.test", 8000, L"/", 0, &status, body, &err );
    check( "winhttp LAN", none || remote ? !ret : ret && status == 200 && strstr( body, "192.168.50.9" ), err, 0 );
    ret = http( L"lan.test", 8000, L"/redirect", 0, &status, body, &err );
    check( "winhttp sent on from the LAN to outside", (!ret) == (lan || remote), err, 0 );
    ret = http( L"mixed.test", 8000, L"/", 0, &status, body, &err );
    /* it may only try the first */
    check( "winhttp name with both", none ? !ret : remote ? !ret || strstr( body, "203.0.113.5" ) != NULL : ret && (!lan || strstr( body, "192.168.50.9" )), err, 0 );

    ses = iopen( "test", 1, NULL, NULL, 0 );
    req = iurl( ses, "http://outside.test:8000/", NULL, 0, 0, 0 );
    check( "wininet outside", (!req) == lan, GetLastError(), 0 );
    req = iurl( ses, "http://lan.test:8000/", NULL, 0, 0, 0 );
    check( "wininet LAN", (!req) == (none || remote), GetLastError(), 0 );
    if (none)
    {
        start = GetTickCount();
        check( "InternetCheckConnection", !check_connection( "http://outside.test:8000/", 0, 0 ) && !check_connection( "http://192.168.50.9:8000/", 0, 0 ) &&
               !check_connection( "http://outside.test:8000/", 1, 0 ) && !check_connection( "http://192.168.50.9:8000/", 1, 0 ), GetLastError(), GetTickCount() - start );
        check( "InternetCheckConnection here", check_connection( "http://127.0.0.1:7000/", 1, 0 ), GetLastError(), 0 );
        return;
    }

    /* there goes on being a connection */
    check( "InternetGetConnectedState", state( &flags, 0 ), GetLastError(), 0 );
    check( "InternetCheckConnection", check_connection( "http://outside.test:8000/", 1, 0 ), GetLastError(), 0 );
    if (lan || remote) check( "InternetCheckConnection without connecting", check_connection( "http://outside.test:8000/", 0, 0 ), GetLastError(), 0 );
    if (remote) check( "InternetCheckConnection near by", !check_connection( "http://lan.test:8000/", 0, 0 ) && !check_connection( "http://lan.test:8000/", 1, 0 ), GetLastError(), 0 );
    CoInitializeEx( NULL, COINIT_MULTITHREADED );
    ret = CoCreateInstance( &CLSID_NetworkListManager, NULL, CLSCTX_ALL, &IID_INetworkListManager, (void **)&manager );
    if (SUCCEEDED(ret))
    {
        INetworkListManager_IsConnectedToInternet( manager, &connected );
        INetworkListManager_GetConnectivity( manager, &connectivity );
    }
    check( "network list: internet", connected && (connectivity & (NLM_CONNECTIVITY_IPV4_INTERNET | NLM_CONNECTIVITY_IPV6_INTERNET)), ret, 0 );
}

/* the fake GameSpy listens in the process, on the computer's own address */
static void test_gamespy(void)
{
    struct addrinfo hints = { 0, AF_INET, SOCK_STREAM }, *info = NULL;
    SOCKET s = socket( AF_INET, SOCK_STREAM, 0 );
    int ret = getaddrinfo( "gpcm.gamespy.com", "29900", &hints, &info );
    char buf[256] = "";

    check( "GameSpy name", !ret && info, ret, 0 );
    if (ret) return;
    printf( "GameSpy is %s\n", inet_ntoa( ((struct sockaddr_in *)info->ai_addr)->sin_addr ) );
    ret = connect( s, info->ai_addr, (int)info->ai_addrlen );
    check( "GameSpy connect", !ret, WSAGetLastError(), 0 );
    ret = 3000;
    setsockopt( s, SOL_SOCKET, SO_RCVTIMEO, (char *)&ret, sizeof(ret) );
    ret = recv( s, buf, sizeof(buf) - 1, 0 );
    check( "GameSpy greeting", ret > 0 && strstr( buf, "challenge" ), WSAGetLastError(), 0 );
}

static void test_broadcast( const char *text, int reach )
{
    struct sockaddr_storage addr;
    SOCKET s = socket( AF_INET, SOCK_DGRAM, 0 );
    int on = 1, len = make_addr( text, 7000, &addr ), ret;

    setsockopt( s, SOL_SOCKET, SO_BROADCAST, (char *)&on, sizeof(on) );
    ret = sendto( s, "x", 1, 0, (struct sockaddr *)&addr, len );
    check( text, (ret == 1) == reach, WSAGetLastError(), 0 );
    closesocket( s );
}

int main( int argc, char **argv )
{
    WSADATA data;
    setvbuf( stdout, NULL, _IONBF, 0 );
    WSAStartup( 0x202, &data );
    none = argc > 1 && !strcmp( argv[1], "none" );
    lan = none || (argc > 1 && !strcmp( argv[1], "lan" ));
    remote = argc > 1 && !strcmp( argv[1], "remote" );

    if (argc > 2 && !strcmp( argv[2], "one" ))   /* two of these at once */
    {
        int i;
        for (i = 0; i < 20; i++) { test_addr( "203.0.113.5", !lan ); test_addr( "192.168.50.9", !none && !remote ); Sleep( 50 ); }
    }
    else if (argc > 2 && !strcmp( argv[2], "routes" ))   /* what a VPN changes: addresses reached, then addresses refused */
    {
        int i, reach = 1;
        for (i = 3; i < argc; i++) if (!strcmp( argv[i], "not" )) reach = 0; else test_addr( argv[i], reach );
    }
    else if (argc > 2 && !strcmp( argv[2], "listen" ))   /* another app of the prefix with a port of its own: 7400 */
    {
        struct sockaddr_storage addr;
        int len = make_addr( "0.0.0.0", 7400, &addr );
        SOCKET s = socket( AF_INET, SOCK_STREAM, 0 ), c;
        DWORD start = GetTickCount();
        u_long on = 1;
        if (bind( s, (struct sockaddr *)&addr, len ) || listen( s, 5 )) return 1;
        printf( "listening\n" );
        ioctlsocket( s, FIONBIO, &on );
        while (GetTickCount() - start < atoi( argv[3] ))   /* with a web page, for the web tests */
        {
            static const char page[] = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<title>app</title>ok";
            char request[4096];

            Sleep( 20 );
            if ((c = accept( s, NULL, NULL )) == INVALID_SOCKET) continue;
            on = 0;
            ioctlsocket( c, FIONBIO, &on );
            if (recv( c, request, sizeof(request), 0 ) > 0) send( c, page, sizeof(page) - 1, 0 );
            shutdown( c, SD_SEND );
            closesocket( c );
        }
        return 0;
    }
    else if (argc > 2 && !strcmp( argv[2], "port" ))   /* whether that is reached */
    {
        struct sockaddr_storage addr;
        int len = make_addr( "127.0.0.1", 7400, &addr );
        SOCKET s = socket( AF_INET, SOCK_STREAM, 0 );
        check( "another app's port", (!connect( s, (struct sockaddr *)&addr, len )) == atoi( argv[3] ), WSAGetLastError(), 0 );
    }
    else if (argc > 2 && !strcmp( argv[2], "http" )) test_http_server();
    else if (argc > 2 && !strcmp( argv[2], "attach" ))   /* an address reached once its network is there, and no longer */
    {
        struct sockaddr_storage addr;
        int len = make_addr( "26.1.1.1", 7000, &addr ), was = -1;
        DWORD start = GetTickCount();
        SOCKET s = socket( AF_INET, SOCK_DGRAM, 0 );
        while (GetTickCount() - start < 10000)
        {
            int ret = sendto( s, "x", 1, 0, (struct sockaddr *)&addr, len ) == 1;
            if (ret != was) printf( "26.1.1.1 %s after %lu ms\n", ret ? "reached" : "refused", GetTickCount() - start );
            was = ret;
            Sleep( 20 );
        }
        return 0;
    }
    else if (argc > 2 && !strcmp( argv[2], "speed" ))
    {
        struct sockaddr_storage addr;
        int len = make_addr( argv[3], 7000, &addr ), i, n = 200000;
        LARGE_INTEGER a, b, f;
        SOCKET s = socket( AF_INET, SOCK_DGRAM, 0 );
        QueryPerformanceFrequency( &f );
        QueryPerformanceCounter( &a );
        for (i = 0; i < n; i++) sendto( s, "x", 1, 0, (struct sockaddr *)&addr, len );
        QueryPerformanceCounter( &b );
        printf( "%s: %.0f ns a packet\n", argv[3], (b.QuadPart - a.QuadPart) * 1e9 / f.QuadPart / n );
        return 0;
    }
    else
    {
        static const char *const outside[] = { "203.0.113.5", "2001:db8:1::9", "::ffff:203.0.113.5" };
        static const char *const near_by[] = { "192.168.50.9", "25.9.9.9", "100.64.7.7", "fd00:50::9", "2001:db8:50::9", "::ffff:192.168.50.9" };
        int i;
        for (i = 0; i < ARRAYSIZE(outside); i++) test_addr( outside[i], !lan );
        for (i = 0; i < ARRAYSIZE(near_by); i++) test_addr( near_by[i], !none && !remote );
        if (remote)
        {
            /* a VPN's route, a neighbour of the home's IPv6 network, this computer, and IPv4 in other clothes */
            static const char *const more[] = { "26.9.9.9", "2001:db8:77::9", "2001:db8:50::1234", "10.1.2.3", "172.20.1.1", "169.254.1.1",
                                                "192.168.50.2", "2001:db8:50::2", "0.0.0.1", "240.0.0.1", "64:ff9b::c0a8:3209", "2002:c0a8:3209::1" };
            for (i = 0; i < ARRAYSIZE(more); i++) test_addr( more[i], 0 );
        }
        listen_here( "127.0.0.1" );
        listen_here( "::1" );
        test_addr( "127.0.0.1", 1 );
        test_addr( "::1", 1 );
        test_addr( "::ffff:127.0.0.1", 1 );
        test_broadcast( "255.255.255.255", !none && !remote );
        test_broadcast( "192.168.50.255", !none && !remote );
        test_broadcast( "239.255.255.250", !none && !remote );
        test_ping( "203.0.113.5", !lan );
        test_ping( "192.168.50.9", !none && !remote );
        test_ping( "127.0.0.1", !remote );
        test_names();
        test_http();
        test_xbox_live();
        test_gamespy();
        if (remote) test_incoming();
        if (remote) test_others();
        if (remote) test_http_server();
    }
    printf( "%d checks, %d failed\n", checks, failures );
    return failures;
}
