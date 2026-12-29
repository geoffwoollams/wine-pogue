# the far side: TCP and UDP answers on port 7000, HTTP on 8000, and a list of what arrives for the outside addresses
import os,re,socket,threading,sys,time
log=open(sys.argv[1],'a',buffering=1)
def tcp(fam,a):
    s=socket.socket(fam,socket.SOCK_STREAM); s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
    if fam==socket.AF_INET6: s.setsockopt(41,26,1)
    s.bind((a,7000)); s.listen(50)
    while True:
        c,_=s.accept(); c.sendall(b'hello'); c.close()
def udp(fam,a):
    s=socket.socket(fam,socket.SOCK_DGRAM)
    if fam==socket.AF_INET6: s.setsockopt(41,26,1)
    s.bind((a,7000))
    while True:
        d,f=s.recvfrom(2000); s.sendto(b'echo '+d,f)
def http():
    s=socket.socket(socket.AF_INET6); s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1); s.setsockopt(41,26,0); s.bind(('::',8000)); s.listen(50)
    media=open(sys.argv[2],'rb').read() if sys.argv[2] else b''
    def one(c):
        try:
            q=c.recv(65536).decode('latin1'); path=q.split(' ')[1]; host=[l[6:] for l in q.split('\r\n') if l.lower().startswith('host: ')]
            log.write('HTTP %s %s on %s\n'%(host,path,c.getsockname()[0].replace('::ffff:','')))
            if path=='/redirect': c.sendall(b'HTTP/1.1 302 x\r\nLocation: http://outside.test:8000/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n')
            else:
                b=media if path.endswith('.mp4') else b'<title>page '+c.getsockname()[0].replace('::ffff:','').encode()+b'</title>ok'
                t=b'video/mp4' if path.endswith('.mp4') else b'text/html'
                c.sendall(b'HTTP/1.1 200 OK\r\nAccess-Control-Allow-Origin: *\r\nContent-Type: '+t+b'\r\nContent-Length: %d\r\nConnection: close\r\n\r\n'%len(b)+b)
        except Exception as e: pass
        c.close()
    while True: threading.Thread(target=one,args=(s.accept()[0],),daemon=True).start()
# answers come from the address that was asked, which an app may look at
for f,a in ((socket.AF_INET,''),(socket.AF_INET6,'::')): threading.Thread(target=tcp,args=(f,a),daemon=True).start()
for f,a in [(socket.AF_INET6 if ':' in a else socket.AF_INET,a) for a in sys.argv[3].split()]:
    threading.Thread(target=udp,args=(f,a),daemon=True).start()
threading.Thread(target=http,daemon=True).start()
# with DNS in the environment, a name server that gives every name the outside address, and on port 7001 orders to connect or send: "tcp|udp|get ADDRESS PORT"
if 'DNS' in os.environ:
    def dns(t):
        s=socket.socket(socket.AF_INET,t); s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1); s.bind(('192.168.50.9',53))
        if t==socket.SOCK_STREAM:
            s.listen(5)
            while True: s.accept()[0].close()
        while True:
            q,f=s.recvfrom(2000); e=q.index(b'\0',12)+5; a=q[e-4:e-2]==b'\0\1'
            s.sendto(q[:2]+b'\x81\x80\0\1'+(b'\0\1' if a else b'\0\0')+b'\0\0\0\0'+q[12:e]+(b'\xc0\x0c\0\1\0\1\0\0\0\5\0\4'+bytes((203,0,113,5)) if a else b''),f)
    def orders():
        s=socket.socket(); s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1); s.bind(('203.0.113.5',7001)); s.listen(50)
        while True:
            c,_=s.accept(); k,a,n=c.recv(100).decode().split(); six=':' in a; t=socket.socket(socket.AF_INET6 if six else socket.AF_INET,socket.SOCK_DGRAM if k=='udp' else socket.SOCK_STREAM)
            try:
                t.bind((a,0)); t.settimeout(1); t.connect(('2001:db8:50::2' if six else '192.168.50.2',int(n))); t.sendall(b'GET / HTTP/1.1\r\nHost: x:7500\r\n\r\n' if k=='get' else b'hello')
                if k!='udp': time.sleep(.3 if k=='get' else .05)
            except OSError as e: log.write('ORDER %s %s\n'%(a,e))
            t.close(); c.sendall(b'.'); c.close()
    for each in ((dns,(socket.SOCK_DGRAM,)),(dns,(socket.SOCK_STREAM,)),(orders,())): threading.Thread(target=each[0],args=each[1],daemon=True).start()
p=socket.socket(socket.AF_PACKET,socket.SOCK_RAW,socket.htons(3)); log.write('ready\n')
NEAR='DNS' in os.environ
six=socket.inet_pton(socket.AF_INET6,'2001:db8:1::9')
while True:
    d,(i,_,kind,*_)=p.recvfrom(3000)
    if kind==4: continue
    if d[12:14]==b'\x08\x00' and d[23]==17 and d[36:38]==b'\0\x35': log.write('DNS %s\n'%'.'.join(re.findall('[a-z0-9_-]+',d[54:].split(b'\0')[0].decode('latin1'),re.I)))
    if d[12:14]==b'\x08\x00' and d[30:33]==bytes((203,0,113)): log.write('OUTSIDE v4 proto %d %s\n'%(d[23],socket.inet_ntoa(d[30:34])))
    # what a local network would see of an app that has nothing to do there: the outside addresses' packets apart, those of its name server, and answers of the system itself to connections that come in on 7200 and 7500
    if NEAR and d[12:14]==b'\x08\x00' and d[26:30]==bytes((192,168,50,2)) and d[30:33]!=bytes((203,0,113)) and d[34:36] not in (b'\x1c\x20',b'\x1d\x4c') and not(d[30:34]==bytes((192,168,50,9)) and b'\0\x35' in (d[34:36],d[36:38])): log.write('NEAR %s proto %d %s\n'%(socket.inet_ntoa(d[30:34]),d[23],d[34:38].hex()))
    if d[12:14]==b'\x86\xdd' and d[38:54]==six: log.write('OUTSIDE v6 proto %d\n'%d[20])
