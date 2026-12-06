#!/usr/bin/env python3
"""Compare wine-pogue's WinRT classes with Windows' own DLLs, call by call.

Usage: winrt-difftest.py WINDOWS_SYSTEM32 DLL [DLL...] [--class NAME]... [--out DIR] [--jobs N]
  WINDOWS_SYSTEM32  a Windows 10/11 System32 directory (its files are only read, and copied into a throwaway prefix)
  DLL               a Windows DLL file name, e.g. Windows.Globalization.dll: the runtime classes it activates are tested
  --class NAME      only these classes
  --out DIR         reports (default build/compare/difftest): DIR/<dll>.md, the differences; DIR/<dll>.log, all output

For each class, tests/difftest/difftest.exe runs twice in a prefix under build/difftest (made with wine-pogue's Wine):
once with the Windows DLL loaded from C:\\native, once with the class as wine-pogue registers it. Each run lists which
of the class's interfaces its factory (statics) and a default-constructed instance answer to, and the value every
property getter returns. A line Windows prints that ours doesn't (or prints differently) is a difference. Values that
depend on the moment (clocks) differ on their own.
"""
import concurrent.futures, importlib.util, json, os, zlib, re, shutil, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from winmd2idl import Metadata, WinRT, attr_string   # noqa: E402

BUILD = os.path.join(REPO, 'build')
# Windows DLLs that Windows' own WinRT DLLs need in place of Wine's for the comparison to run at all
HELPERS = ['mfplat.dll']
WINMD = os.path.join(BUILD, 'winmd', 'Windows.winmd')
PRIM = {'boolean': 'b', 'INT8': 'i1', 'BYTE': 'u1', 'INT16': 'i2', 'UINT16': 'u2', 'WCHAR': 'w', 'INT32': 'i4',
        'UINT32': 'u4', 'INT64': 'i8', 'UINT64': 'u8', 'FLOAT': 'f4', 'DOUBLE': 'f8', 'HSTRING': 's', 'IInspectable': 'o',
        'GUID': 'g'}
SIZES = {'boolean': 1, 'WCHAR': 2, 'INT8': 1, 'BYTE': 1, 'INT16': 2, 'UINT16': 2, 'INT32': 4, 'UINT32': 4, 'INT64': 8,
         'UINT64': 8, 'FLOAT': 4, 'DOUBLE': 8, 'GUID': 16}


# texts given to a class's Parse static: the parsed object is compared like an instance (and its ToString)
SAMPLES = {
    'Windows.Web.Http.Headers.HttpMediaTypeHeaderValue': ['text/html', 'text/html; charset=utf-8', 'application/json; charset="UTF-8"; foo=bar', 'text', 'text/html; q=0.5', ''],
    'Windows.Web.Http.Headers.HttpNameValueHeaderValue': ['name', 'name=value', 'name="quoted value"', 'name = value', '=value', 'a=b=c'],
    'Windows.Web.Http.Headers.HttpChallengeHeaderValue': ['Basic', 'Basic realm="x"', 'Digest realm="r", nonce="n", qop=auth', 'Bearer abc123==', 'Negotiate'],
    'Windows.Web.Http.Headers.HttpCredentialsHeaderValue': ['Basic dXNlcjpwYXNz', 'Bearer abc.def.ghi', 'Digest username="u", realm="r"', 'Basic'],
    'Windows.Web.Http.Headers.HttpConnectionOptionHeaderValue': ['close', 'keep-alive', 'Upgrade', 'two words'],
    'Windows.Web.Http.Headers.HttpContentCodingHeaderValue': ['gzip', 'deflate', 'br', 'gzip; q=1'],
    'Windows.Web.Http.Headers.HttpContentCodingWithQualityHeaderValue': ['gzip', 'gzip;q=0.5', 'br; q=1.0', '*; q=0', 'gzip; q=2', 'gzip; q=0.123'],
    'Windows.Web.Http.Headers.HttpLanguageRangeWithQualityHeaderValue': ['en-US', 'en;q=0.8', '*', 'de-DE; q=0.25'],
    'Windows.Web.Http.Headers.HttpContentDispositionHeaderValue': ['attachment', 'attachment; filename="a.txt"', 'form-data; name="file"; filename="b.png"', 'inline; size=100', 'attachment; filename*=UTF-8\'\'na%C3%AFve.txt; x=y'],
    'Windows.Web.Http.Headers.HttpContentRangeHeaderValue': ['bytes 0-499/1234', 'bytes */1234', 'bytes 0-499/*', 'items 1-2/3', 'bytes 5-1/10'],
    'Windows.Web.Http.Headers.HttpCookiePairHeaderValue': ['a=b', 'session=abc123', 'flag', 'x=y z'],
    'Windows.Web.Http.Headers.HttpDateOrDeltaHeaderValue': ['120', 'Sun, 06 Nov 1994 08:49:37 GMT', 'Sunday, 06-Nov-94 08:49:37 GMT', 'soon'],
    'Windows.Web.Http.Headers.HttpExpectationHeaderValue': ['100-continue', 'a=b; c=d', 'x'],
    'Windows.Web.Http.Headers.HttpProductHeaderValue': ['Mozilla', 'Mozilla/5.0', 'a/b/c'],
    'Windows.Web.Http.Headers.HttpProductInfoHeaderValue': ['Mozilla/5.0', '(Windows NT 10.0)', 'Gecko'],
    'Windows.Web.Http.Headers.HttpTransferCodingHeaderValue': ['chunked', 'gzip; level=5', 'compress'],
}


class Planner:
    def __init__(self):
        self.w = WinRT(Metadata(WINMD))

    def kind_of(self, name):
        idx = self.w.types.get(name)
        return self.w.kind(idx) if idx is not None else None

    def size(self, t):
        if t.kind == 'prim': return SIZES.get(t.name)
        if t.kind == 'named' and t.name == 'System.Guid': return 16
        if t.kind == 'named' and self.kind_of(t.name) == 'enum': return 4
        if t.kind == 'named' and self.kind_of(t.name) == 'struct':
            total, align = 0, 1
            for flags, _, ft, _ in self.w.fields(self.w.types[t.name]):
                if flags & 0x10: continue
                s = self.size(ft)
                if s is None: return None
                a = min(s, 8) if ft.kind == 'prim' or ft.name == 'System.Guid' else 8 if s >= 8 else 4
                if ft.kind == 'named' and self.kind_of(ft.name) == 'enum': a = 4
                total = (total + a - 1) // a * a + s
                align = max(align, a)
            return (total + align - 1) // align * align
        return None

    def code(self, t):
        if t.kind == 'prim': return PRIM.get(t.name)
        if t.kind == 'generic': return 'o'
        if t.kind == 'named':
            if t.name == 'System.Guid': return 'g'
            k = self.kind_of(t.name)
            if k in ('runtimeclass', 'interface', 'delegate'): return 'o'
            if k == 'enum': return 'e'
            if k == 'struct':
                s = self.size(t)
                return 'v%d' % s if s else None
        return None

    def iface_lines(self, kind, name):
        idx = self.w.types.get(name)
        if idx is None or self.w.kind(idx) != 'interface': return []
        out = ['I %s %s %s' % (kind, str(self.w.guid(idx)).lower(), name)]
        for i, m in enumerate(self.w.methods(idx)):
            if not m['name'].startswith('get_') or m['args']: continue
            c = self.code(m['ret'])
            if c: out.append('G %d %s %s' % (6 + i, c, m['name'][4:]))
        return out

    def plan(self, cls):
        idx = self.w.types[cls]
        statics, activatable = [], False
        for v in self.w.attr((0x02, idx + 1), 'StaticAttribute'):
            try: statics.append(attr_string(v, 2)[0])
            except Exception: pass
        for v in self.w.attr((0x02, idx + 1), 'ActivatableAttribute'):
            try: s = attr_string(v, 2)[0]
            except Exception: s = None
            if s and s in self.w.types: statics.append(s)   # a factory interface
            else: activatable = True
        lines = ['C %s %d' % (cls, activatable)]
        for s in statics: lines += self.iface_lines('s', s)
        instance = []
        for iface, _ in self.w.ifaces[idx]:
            t = self.w.typespec(iface)
            if t.kind == 'named': instance += self.iface_lines('i', t.name)
        if activatable: lines += instance
        for s in statics:
            sidx = self.w.types.get(s)
            if sidx is None or self.w.kind(sidx) != 'interface': continue
            for i, m in enumerate(self.w.methods(sidx)):
                if m['name'] != 'Parse' or len(m['args']) != 1 or m['args'][0][1].kind != 'prim' or \
                   m['args'][0][1].name != 'HSTRING': continue
                for text in SAMPLES.get(cls, []):
                    lines += self.iface_lines('s', s)[:1] + ['X %d %s' % (6 + i, text)] + instance
        return lines


def dll_classes(system32, dll, planner):
    """the classes Windows registers for the DLL (build/compare/activatable.tsv, from the exported
    HKLM\\SOFTWARE\\Microsoft\\WindowsRuntime\\ActivatableClassId), else the class names found in the file"""
    runtime = {n for n, i in planner.w.types.items() if planner.w.kind(i) == 'runtimeclass'}
    reg = os.path.join(BUILD, 'compare', 'activatable.tsv')
    if os.path.exists(reg):
        names = [l.split('\t')[0] for l in open(reg) if l.split('\t')[1].lower() == dll.lower()]
        return sorted(n for n in names if n in runtime)
    spec = importlib.util.spec_from_file_location('cmp', os.path.join(HERE, 'winrt-dll-compare.py'))
    cmp = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(cmp)
    data = open(os.path.join(system32, dll), 'rb').read()
    return sorted(cmp.class_names(data, runtime))


def wine_env(prefix):
    root = os.path.join(BUILD, 'wine-root', 'usr', 'local')
    env = dict(os.environ, WINEPREFIX=prefix, WINEDEBUG='-all', WINEDLLOVERRIDES='mscoree,mshtml=d')
    env['PATH'] = os.path.join(root, 'bin') + ':' + env['PATH']
    return env


def run(env, cwd, args, timeout=40):
    try:
        p = subprocess.run(['wine'] + args, env=env, cwd=cwd, capture_output=True, timeout=timeout)
        out = p.stdout.decode('utf-8', 'replace').replace('\r', '')
    except subprocess.TimeoutExpired as e:
        out = (e.stdout or b'').decode('utf-8', 'replace').replace('\r', '') + 'TIMEOUT\n'
    return [l for l in out.split('\n') if l.strip()]


def our_class_dlls():
    """class name -> the wine-pogue DLL whose file names it (UTF-16), to tell 'not registered' from 'missing'"""
    lib = os.path.join(BUILD, 'wine-root', 'usr', 'local', 'lib', 'wine', 'x86_64-windows')
    found = {}
    pat = re.compile(rb'((?:[A-Za-z0-9_]\x00){2,}(?:\.\x00(?:[A-Za-z0-9_]\x00)+){2,})')
    for f in sorted(os.listdir(lib)):
        if not f.endswith('.dll'): continue
        data = open(os.path.join(lib, f), 'rb').read()
        if b'W\x00i\x00n\x00d\x00o\x00w\x00s\x00.\x00' not in data: continue
        for m in pat.finditer(data):
            found.setdefault(m.group(1).decode('utf-16-le'), f)
    return found


def copy_over(src, dst):
    """copy a System32 file (read-only) over an earlier copy"""
    if os.path.exists(dst): os.chmod(dst, 0o644)
    shutil.copyfile(src, dst)


def main():
    args, classes, out_dir, jobs = [], [], os.path.join(BUILD, 'compare', 'difftest'), 4
    it = iter(sys.argv[1:])
    for a in it:
        if a == '--class': classes.append(next(it))
        elif a == '--out': out_dir = next(it)
        elif a == '--jobs': jobs = int(next(it))
        else: args.append(a)
    if len(args) < 2: sys.exit(__doc__)
    system32, dlls = args[0], args[1:]
    # the registry export's names may differ in case from the files (wpc.dll is Wpc.dll)
    files = {f.lower(): f for f in os.listdir(system32)}
    dlls = [files.get(d.lower(), d) for d in dlls]
    exe = os.path.join(BUILD, 'tests', 'difftest', 'difftest.exe')
    if not os.path.exists(exe): sys.exit('build it first: tests/difftest/build.sh')
    prefix = os.path.join(BUILD, 'difftest', 'prefix')
    env = wine_env(prefix)
    # (re)register everything the current build has, so new classes are found
    subprocess.run(['wineboot', '-i' if not os.path.isdir(prefix) else '-u'], env=env, capture_output=True)
    subprocess.run(['wineserver', '-w'], env=env)
    drive = os.path.join(prefix, 'drive_c')
    os.makedirs(os.path.join(drive, 'native'), exist_ok=True)
    os.makedirs(os.path.join(drive, 'plans'), exist_ok=True)
    # under a name of its own: a run still going may be using the last one
    exe_name = 'difftest-%08x.exe' % zlib.crc32(open(exe, 'rb').read())
    if not os.path.exists(os.path.join(drive, exe_name)): shutil.copy(exe, os.path.join(drive, exe_name))
    os.makedirs(out_dir, exist_ok=True)
    cache_dir = os.path.join(out_dir, 'cache')
    os.makedirs(cache_dir, exist_ok=True)
    planner = Planner()
    ours_by_name = our_class_dlls()
    summary = open(os.path.join(out_dir, 'summary.txt'), 'a')
    for dll in dlls:
        src = os.path.join(system32, dll)
        # under its own name Wine would load its builtin of the same name instead
        copy_over(src, os.path.join(drive, 'native', 'win-' + dll))
        names = classes or dll_classes(system32, dll, planner)
        plan = []
        for c in names: plan += planner.plan(c)
        plan_name = 'plans\\' + dll + '.txt'
        open(os.path.join(drive, 'plans', dll + '.txt'), 'w').write('\n'.join(plan) + '\n')
        # Windows' results only change with the DLL or the plan: kept between runs
        key = 'v2 %d %d %d' % (os.path.getsize(src), int(os.path.getmtime(src)), zlib.crc32('\n'.join(plan).encode()))
        # Windows' DLL runs with Windows' own copies of the helpers it can't do without under Wine (Windows.Media.dll
        # aborts in Wine's mfplat on its private call-stack tracing export): from a folder of their own, so only
        # Windows' side loads them
        data = open(src, 'rb').read().lower()
        helpers = [h for h in HELPERS if h.encode() in data and os.path.exists(os.path.join(system32, h))]
        their_cwd, their_env = drive, env
        if helpers:
            key += ' h:' + ','.join(helpers)
            their_cwd = os.path.join(drive, 'helpers', dll)
            os.makedirs(their_cwd, exist_ok=True)
            for h in helpers: copy_over(os.path.join(system32, h), os.path.join(their_cwd, h))
            shutil.copy(os.path.join(drive, exe_name), os.path.join(their_cwd, exe_name))
            their_env = dict(env, WINEDLLOVERRIDES=';'.join(h[:-4] + '=n' for h in helpers))
        their_plan = 'C:\\' + plan_name
        cache_file = os.path.join(cache_dir, dll + '.json')
        try:
            cache = json.load(open(cache_file))
            if cache.get('key') != key: cache = {'key': key}
        except Exception: cache = {'key': key}

        def one(c):
            if c in cache: theirs = cache[c]
            else:
                first = run(their_env, their_cwd, [exe_name, their_plan, c, 'C:\\native\\win-' + dll])
                if not first or not first[0].startswith('factory 0x0') and first[0] != 'factory 0':
                    theirs = None   # the DLL names the class but doesn't make it
                elif any(l.startswith('CRASH') or l == 'TIMEOUT' for l in first):
                    theirs = None   # Windows' DLL doesn't run here: nothing to compare with
                else:
                    again = set(run(their_env, their_cwd, [exe_name, their_plan, c, 'C:\\native\\win-' + dll]))
                    # a value Windows itself gives differently each time (a clock) is left out
                    volatile = {l.split(' = ')[0] for l in first if l not in again and ' = ' in l}
                    theirs = [l for l in first if ' = ' not in l or l.split(' = ')[0] not in volatile]
            if theirs and any(l.startswith('CRASH') or l == 'TIMEOUT' for l in theirs): theirs = None
            # a class an app can neither make nor call statics on: Windows gives an empty factory, nothing to compare
            if theirs and all(l == 'factory 0' or l.startswith('activate 0x') for l in theirs): theirs = None
            if theirs is None: return c, None, None, None
            ours = run(env, drive, [exe_name, plan_name, c])
            unregistered = None
            if ours and ours[0] == 'factory 0x80040154' and c in ours_by_name:
                direct = run(env, drive, [exe_name, plan_name, c, 'C:\\windows\\system32\\' + ours_by_name[c]])
                if direct and direct[0] == 'factory 0': unregistered, ours = ours_by_name[c], direct
            # a static Windows' DLL only answers on a XAML thread (RPC_E_WRONG_THREAD): unknown, not compared
            wrong_thread = {l.split(' = ')[0] for l in theirs if l.endswith(' = hr 0x8001010e')}
            # a static that crashes Windows' DLL here (a service it calls isn't there): unknown, not compared
            wrong_thread |= {l.split(' = ')[0] for l in theirs if ' = CRASH ' in l}
            theirs = [l for l in theirs if ' = ' not in l or l.split(' = ')[0] not in wrong_thread]
            got = {l.split(' = ')[0] for l in theirs if ' = ' in l}
            ours = [l for l in ours if ' = ' not in l or l.split(' = ')[0] in got]
            return c, theirs, ours, unregistered
        report, log, stats, skipped, unreg = [], [], [0, 0, 0], 0, []
        with concurrent.futures.ThreadPoolExecutor(jobs) as pool:
            for c, theirs, ours, unregistered in pool.map(one, names):
                cache[c] = theirs
                if theirs is None:
                    skipped += 1
                    continue
                log += ['## ' + c, '# theirs'] + theirs + ['# ours'] + ours
                ours_set = set(ours)
                diff = [l for l in theirs if l not in ours_set]
                extra = [l for l in ours if l not in set(theirs)]
                # Windows couldn't make an instance here (a service it needs): our instance isn't compared
                if any(l.startswith('activate 0x') for l in theirs):
                    theirs = [l for l in theirs if not l.startswith('activate')]
                    diff = [l for l in diff if not l.startswith('activate')]
                    extra = [l for l in extra if not l.startswith(('activate', 'i ', '  '))]
                if unregistered: unreg.append('%s (%s)' % (c, unregistered))
                stats[0] += len(theirs)
                stats[1] += len(theirs) - len(diff) - (1 if unregistered else 0)
                if diff or extra or unregistered:
                    stats[2] += 1
                    report += ['### ' + c, '']
                    if unregistered: report.append('- not registered (%s makes it when asked directly)' % unregistered)
                    report += ['- Windows: `%s`' % l for l in diff]
                    report += ['- wine-pogue: `%s`' % l for l in extra]
                    report.append('')
        json.dump(cache, open(cache_file, 'w'))
        pct = 100.0 * stats[1] / stats[0] if stats[0] else 100.0
        tested = len(names) - skipped
        head = ['# %s: wine-pogue against Windows' % dll, '',
                '%d classes made by this DLL, %d with differences; %d of %d result lines the same (%.1f%%).' %
                (tested, stats[2], stats[1], stats[0], pct), '']
        if unreg: head += ['Implemented but not registered: ' + ', '.join(unreg), '']
        if not classes:
            open(os.path.join(out_dir, dll + '.md'), 'w').write('\n'.join(head + report) + '\n')
            open(os.path.join(out_dir, dll + '.log'), 'w').write('\n'.join(log) + '\n')
        else:
            print('\n'.join(head + report))
        line = '%s: %d classes, %d differ, %d of %d lines (%.1f%%), %d unregistered' % (
            dll, tested, stats[2], stats[1], stats[0], pct, len(unreg))
        print(line, flush=True)
        if not classes: summary.write(line + '\n'); summary.flush()
    subprocess.run(['wineserver', '-k'], env=env)


if __name__ == '__main__':
    main()
