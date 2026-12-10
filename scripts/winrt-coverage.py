#!/usr/bin/env python3
"""Count how much of the Windows Runtime API a Wine source tree implements.

Usage: winrt-coverage.py WINDOWS.WINMD WINE_SOURCE_DIR [--json] [--by-namespace] [--by-class [PREFIX]]
       [--svg FILE [--winui2 DLL] [--phone WINMD...]]

--by-class lists the runtime classes that are partly implemented (their interfaces, statics and factories), the
most complete first, with the methods still missing; PREFIX limits it to classes whose name starts with it.
--svg FILE writes the card README.md shows (.github/winrt-methods.svg): the total, the UI frameworks and the Windows
Runtime by feature, each method in one row. --winui2 DLL is Microsoft's WinUI 2.8 Microsoft.UI.Xaml.dll (default: the
one in Pogue's framework store), whose Windows APIs make the WinUI 2 row; --phone WINMD... are the Windows Phone SDKs'
metadata for the Windows Phone row (default: build/phone-sdk/metadata).

Known: every method of every non-generic WinRT interface under Windows.* in the metadata (Windows.winmd from
github.com/microsoft/windows-rs, crates/libs/default/Windows.winmd). The six IUnknown and IInspectable methods every
interface starts with are not counted.
Implemented: methods of those interfaces that have a vtable in the tree's dlls/ (written in C, as Wine's own code is;
an untyped table of function pointers is tied to its interface by an IID used beside it, or by a comment
"/* implements Namespace.IInterface */" on the line before it)
whose function does something: a function that returns E_NOTIMPL, or is only a "stub!" FIXME, does not count.
"""
import collections, json, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from winmd2idl import Metadata, WinRT   # noqa: E402


def known_interfaces(path):
    md = Metadata(path)
    w = WinRT(md)
    out = {}   # full name -> method count
    for full, idx in w.types.items():
        if not full.startswith('Windows.') or '`' in full: continue
        if w.kind(idx) != 'interface': continue
        out[full] = len(w.methods(idx))
    return out


VTBL = re.compile(r'\b(?:static\s+)?(?:const\s+)?(?:struct\s+)?(\w+?)Vtbl\s+(\w+)\s*=\s*\{(.*?)\}\s*;', re.S)
ARRAY = re.compile(r'\b(?:static\s+)?(?:const\s+)?void\s*\*\s*(?:const\s+)?(\w+)\s*\[\s*\]\s*=\s*\{(.*?)\}\s*;', re.S)
DEFINE = re.compile(r'^#define\s+(\w+)\s+([^\n]*,[^\n]*)$', re.M)
FUNC_DEFINE = re.compile(r'^#define\s+(\w+)\(\s*(\w+)\s*\)\s+([^\n]*,[^\n]*)$', re.M)   # one argument: STATICS_HEAD( n )
COMMENT = re.compile(r'/\*.*?\*/|//[^\n]*', re.S)


def macros(text):
    """a file's list macros: name -> its entries, or for one taking an argument (#define HEAD( n ) n##_QueryInterface,
    ...) name -> (argument, entries); lines ending in a backslash joined"""
    text = text.replace('\\\n', ' ')
    out = {d.group(1): d.group(2) for d in DEFINE.finditer(text)}
    out.update({d.group(1): (d.group(2), d.group(3)) for d in FUNC_DEFINE.finditer(text)})
    return out


def expand(body, defines):
    """The entries of a table, with the file's list macros (#define BASE a, b, c) expanded."""
    out = []
    for e in COMMENT.sub('', body).split(','):
        e = e.strip()
        if not e: continue
        call = re.match(r'^(\w+)\(\s*(\w*)\s*\)$', e)
        if e in defines and isinstance(defines[e], str): out.extend(expand(defines[e], defines))
        elif call and isinstance(defines.get(call.group(1)), tuple):
            param, text = defines[call.group(1)]
            text = re.sub(r'\b%s\b' % param, call.group(2), text.replace('##', ' ## '))
            out.extend(expand(re.sub(r'\s*##\s*', '', text), defines))
        else: out.append(e)
    return out


def full_name(c_name):
    """__x_ABI_CWindows_CUI_CCore_CICoreWindow -> Windows.UI.Core.ICoreWindow; ICoreWindow stays short."""
    if c_name.startswith('__x_ABI_C'): return c_name[len('__x_ABI_C'):].replace('_C', '.')
    return c_name


def function_bodies(text):
    """name -> body of every function defined in a C file."""
    bodies = {}
    for m in re.finditer(r'\b(\w+)\s*\(([^;{}()]|\([^()]*\))*\)\s*\{', text):
        name, start, depth, i = m.group(1), m.end(), 1, m.end()
        if name in ('if', 'for', 'while', 'switch', 'return', 'sizeof'): continue
        while depth and i < len(text):
            c = text[i]
            if c == '{': depth += 1
            elif c == '}': depth -= 1
            i += 1
        bodies[name] = text[start:i - 1]
    return bodies


def is_stub(body):
    if body is None: return False   # made by a macro (or another file): assume it does something
    if 'E_NOTIMPL' in body: return True
    statements = body.count(';')
    return bool(re.search(r'(?<!semi-)stub', body)) and statements <= 2


def scan(tree, known):
    by_short = collections.defaultdict(list)
    for full in known: by_short[full.rsplit('.', 1)[1]].append(full)
    implemented = {}   # full interface name -> set of implemented method slots
    # list macros of the headers (a DLL's private.h: ANIM_HEAD, GENERIC_HEAD; Wine's own: BAG_HEAD), with line breaks joined
    def header_defines(paths):
        out = {}
        for path in paths:
            try:
                text = open(path, encoding='utf-8', errors='replace').read().replace('\\\n', ' ')
            except OSError:
                continue
            out.update(macros(text))
        return out
    wine_include = os.path.join(tree, 'include', 'wine')
    common = header_defines(os.path.join(wine_include, f) for f in os.listdir(wine_include) if f.endswith('.h')) \
        if os.path.isdir(wine_include) else {}
    for root, _, files in os.walk(os.path.join(tree, 'dlls')):
        if os.sep + 'tests' in root: continue
        dir_defines = dict(common)
        dir_defines.update(header_defines(os.path.join(root, f) for f in files if f.endswith('.h')))
        for f in files:
            if not f.endswith('.c'): continue
            text = open(os.path.join(root, f), encoding='utf-8', errors='replace').read()
            if 'Vtbl' not in text and 'void *' not in text: continue
            bodies = None
            defines = dict(dir_defines)
            defines.update(macros(text))
            tables = []   # (interface name, entries): typed vtables, then untyped tables of function pointers
            for m in VTBL.finditer(text):
                tables.append((full_name(m.group(1)), m.group(3)))
            arrays = list(ARRAY.finditer(text))
            if arrays:
                # an untyped table is tied to an interface by the IID beside it where it is used: the lines naming an
                # IID, by the identifiers on them
                iid_lines = collections.defaultdict(list)
                for line in re.finditer(r'[^\n]*&IID_\w+[^\n]*', text):
                    for word in set(re.findall(r'\w+', line.group(0))): iid_lines[word].append(line)
            for m in arrays:
                # or by comments on the lines before it: /* implements Windows.Services.Store.IStoreProduct */, one
                # per interface when a table serves several of the same layout
                notes = re.search(r'(?:/\*\s*implements\s+[\w.]+\s*\*/\s*)+$', text[max(0, m.start() - 400):m.start()])
                if notes:
                    for name in re.findall(r'implements\s+([\w.]+)', notes.group(0)): tables.append((name, m.group(2)))
                for use in iid_lines.get(m.group(1), ()):
                    iid = re.search(r'&IID_(\w+)', use.group(0))
                    if iid and use.start() != m.start():
                        tables.append((full_name(iid.group(1)), m.group(2)))
            for name, body in tables:
                entries = expand(body, defines)
                if '.' in name: candidates = [name] if name in known else []
                else: candidates = by_short.get(name, [])
                methods = entries[6:]
                cands = [c for c in candidates if known[c] == len(methods)]
                if not cands: continue
                if bodies is None: bodies = function_bodies(text)
                slots = implemented.setdefault(cands[0], set())
                for i, e in enumerate(methods):
                    fn = re.sub(r'^\(.*?\)\s*', '', e)   # a cast in front of the function
                    if fn == 'NULL' or not re.match(r'^\w+$', fn): continue
                    if not is_stub(bodies.get(fn)): slots.add(i)
    return implemented


# The card's rows. Each Windows Runtime interface is counted in the first feature whose namespace prefixes claim it,
# so the rows add up to the total.
FEATURES = [
    ('UWP XAML', ['Windows.UI.Xaml'], ()),
    ('App model, windows & storage',
     ['Windows.ApplicationModel', 'Windows.UI.Core', 'Windows.UI.ViewManagement', 'Windows.Storage', 'Windows.System',
      'Windows.Foundation', 'Windows.UI.Popups', 'Windows.UI.StartScreen', 'Windows.UI.Notifications',
      'Windows.Globalization', 'Windows.UI.Shell', 'Windows.UI.WindowManagement', 'Windows.Management', 'Windows.Data',
      'Windows.UI.Text', 'Windows.UI.UIAutomation', 'Windows.UI.Accessibility', 'Windows.Embedded', 'Windows.UI.WebUI'],
     ('Windows.ApplicationModel.Store', 'Windows.ApplicationModel.Contacts', 'Windows.ApplicationModel.Email',
      'Windows.ApplicationModel.Appointments', 'Windows.ApplicationModel.Calls', 'Windows.ApplicationModel.Chat',
      'Windows.ApplicationModel.UserDataAccounts', 'Windows.ApplicationModel.UserDataTasks',
      'Windows.ApplicationModel.Wallet', 'Windows.ApplicationModel.SocialInfo')),
    ('Xbox Live & gaming', ['Windows.Gaming.XboxLive', 'Windows.Gaming.UI', 'Windows.Gaming.Preview', 'Windows.Xbox',
                            'Windows.Services.Store', 'Windows.ApplicationModel.Store'], ()),
    ('Input, controllers & sensors', ['Windows.Gaming.Input', 'Windows.Devices.Sensors', 'Windows.UI.Input',
                                      'Windows.Devices.HumanInterfaceDevice', 'Windows.Devices.Haptics',
                                      'Windows.Devices.Input', 'Windows.Devices.Lights'], ()),
    ('Media', ['Windows.Media'], ()),
    ('Networking & web', ['Windows.Networking', 'Windows.Web'], ()),
    ('Security & accounts', ['Windows.Security'], ()),
    ('Composition', ['Windows.UI.Composition'], ()),
    ('Graphics, display & printing', ['Windows.Graphics', 'Windows.Perception', 'Windows.UI'], ()),
    ('Devices', ['Windows.Devices'], ()),
    ('Apps & services', ['Windows.Services', 'Windows.ApplicationModel'], ()),
    ('AI & machine learning', ['Windows.AI'], ()),
]
# shown as ticks under the rows: what wine-pogue adds that is not counted in methods
EXTRAS = ['DOS games (DOSBox-X)', 'Windows 3.x and VB runtimes', 'Direct3D 9–12', '.NET apps (CoreCLR)',
          'Audio &amp; video (FFmpeg)', 'Video recording (H.264)', 'Controllers, gyro, touch']


def tally(ifs, known, implemented):
    return (sum(min(known[i], len(implemented.get(i, ()))) for i in ifs), sum(known[i] for i in ifs))


def feature_rows(known, implemented):
    claimed, rows = set(), []
    for title, prefixes, skip in FEATURES:
        ifs = [i for i in known if i not in claimed and any(i.startswith(p + '.') for p in prefixes)
               and not any(i.startswith(s + '.') for s in skip)]
        claimed.update(ifs)
        rows.append((title,) + tally(ifs, known, implemented))
    rest = [i for i in known if i not in claimed]
    if rest: rows.append(('Other',) + tally(rest, known, implemented))
    return rows


def interfaces_used_by(binaries, winmd, known):
    """the interfaces of known whose IID one of these binaries holds (the Windows APIs a framework calls)"""
    import uuid
    data = b''.join(open(p, 'rb').read() for p in binaries)
    w = WinRT(Metadata(winmd))
    out = set()
    for i in known:
        g = w.guid(w.types[i]) if i in w.types else None
        try:
            if g and uuid.UUID(g.strip('{}')).bytes_le in data: out.add(i)
        except ValueError:
            pass
    return out


def default_winui2():
    """Microsoft's WinUI 2.8 DLL from Pogue's framework store, if it was fetched"""
    store = os.path.join(os.environ.get('XDG_DATA_HOME') or os.path.expanduser('~/.local/share'), 'wine-pogue', 'frameworks')
    try:
        for d in sorted(os.listdir(store), reverse=True):
            if d.startswith('Microsoft.UI.Xaml.2.8_') and d.endswith('_x64'):
                p = os.path.join(store, d, 'Microsoft.UI.Xaml.dll')
                if os.path.exists(p): return p
    except OSError:
        pass
    return None


def write_svg(path, winmd, tree, known, implemented, winui2=None, phone=()):
    """The README's card, in its own colours (it reads the same in light and dark): the total, then one bar per feature
    (the UI frameworks, the Windows Runtime by feature), then what is built in without being methods.
    WinUI 2 counts the Windows APIs Microsoft's WinUI 2.8 DLL calls; Windows Phone the Windows.Phone methods of the
    Phone SDKs' metadata (PHONE files); WinUI 3 is shown as partially implemented (its apps start and draw, but don't take clicks yet)."""
    done, total = tally(known, known, implemented)
    frameworks = [('UWP XAML',) + tally([i for i in known if i.startswith('Windows.UI.Xaml.')], known, implemented)]
    if winui2:
        frameworks.append(('WinUI 2',) + tally(interfaces_used_by([winui2], winmd, known), known, implemented))
    frameworks.append(('WinUI 3', None, None))
    if phone:
        pk = {}
        for p in phone:
            for n, c in known_interfaces(p).items():
                if n.startswith('Windows.Phone.'): pk[n] = max(pk.get(n, 0), c)
        frameworks.append(('Windows Phone 8.x',) + tally(pk, pk, scan(tree, pk)))
    features = [r for r in feature_rows(known, implemented) if r[0] != 'UWP XAML']
    GREEN, TRACK = '#22c55e', '#1e293b'
    W, x0, x1, bar_x, bar_w = 800, 40, 760, 300, 300
    out = []

    def text(x, y, s, size=13, fill='#e2e8f0', weight=400, anchor='start'):
        out.append(f'<text x="{x}" y="{y}" font-size="{size}" font-weight="{weight}" fill="{fill}" '
                   f'text-anchor="{anchor}">{s.replace(" & ", " &amp; ")}</text>')

    def bar(x, y, w, h, d, t):
        out.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{h / 2:g}" fill="{TRACK}"/>')
        if d: out.append(f'<rect x="{x}" y="{y}" width="{max(h, w * d / t):.1f}" height="{h}" rx="{h / 2:g}" fill="{GREEN}"/>')

    text(x0, 44, 'WINDOWS RUNTIME METHODS IMPLEMENTED', 12, '#94a3b8', 700)
    text(x0, 92, f'{done:,}', 40, '#f8fafc', 800)
    text(x0 + 24 * len(f'{done:,}') + 8, 92, f'/ {total:,}', 18, '#94a3b8')
    text(x1, 92, f'{100 * done / total:.1f}%', 32, '#f8fafc', 800, 'end')
    bar(x0, 108, x1 - x0, 14, done, total)
    y = 162
    for head, rows in (('UI FRAMEWORKS', frameworks), ('WINDOWS RUNTIME BY FEATURE', features)):
        text(x0, y, head, 11, '#64748b', 700)
        y += 26
        for title, d, t in rows:
            text(x0, y, title, 14, '#f1f5f9', 600)
            if t:
                bar(bar_x, y - 10, bar_w, 10, d, t)
                text(x1 - 50, y, f'{d:,} / {t:,}', 12, '#94a3b8', anchor='end')
                text(x1, y, f'{100 * d / t:.0f}%', 14, '#f8fafc', 700, 'end')
            else:
                text(bar_x, y, 'partially implemented', 13, '#94a3b8')
            y += 27
        y += 10
    text(x0, y, 'ALSO BUILT IN', 11, '#64748b', 700)
    y += 24
    cx = x0
    for e in EXTRAS:
        wd = len(e.replace('&amp;', '&')) * 7.2 + 30
        if cx + wd > x1: cx, y = x0, y + 30
        out.append(f'<rect x="{cx}" y="{y - 15}" width="{wd:.0f}" height="22" rx="11" fill="#0f172a" stroke="#334155"/>')
        out.append(f'<text x="{cx + 13}" y="{y}" font-size="12" fill="#e2e8f0"><tspan fill="{GREEN}">✓</tspan> {e}</text>')
        cx += wd + 8
    y += 34
    text(x0, y, 'Each method counted once, against Windows 11’s metadata (Windows Phone: the Phone 8.0 and 8.1 SDKs). '
         'Written in Wine’s C.', 11, '#64748b')
    H = y + 22
    with open(path, 'w', encoding='utf-8') as f:
        f.write(f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}" role="img" '
                f'font-family="Segoe UI,Helvetica,Arial,sans-serif" aria-label="{done:,} of {total:,} Windows Runtime '
                f'methods implemented ({100 * done / total:.1f}%), by feature">\n'
                f'<rect width="{W}" height="{H}" rx="16" fill="#0b1220"/>\n' + '\n'.join(out) + '\n</svg>\n')
    return frameworks, features


def class_report(path, implemented, prefix):
    """the partly implemented runtime classes, most complete first, and what each still lacks"""
    w = WinRT(Metadata(path))
    rows = []
    for full, idx in w.types.items():
        if not full.startswith('Windows.') or not full.startswith(prefix) or w.kind(idx) != 'runtimeclass': continue
        ifaces = [w.typespec(i).name for i, _ in w.ifaces[idx]]
        for attr in ('StaticAttribute', 'ActivatableAttribute', 'ComposableAttribute'):
            for v in w.attr((0x02, idx + 1), attr):
                try:
                    from winmd2idl import attr_string
                    name = attr_string(v, 2)[0]
                    if name in w.types and w.kind(w.types[name]) == 'interface': ifaces.append(name)
                except Exception:
                    pass
        total, done, missing = 0, 0, []
        for name in dict.fromkeys(ifaces):
            if not name or '`' in name or name not in w.types: continue
            methods = [m['name'] for m in w.methods(w.types[name])]
            have = implemented.get(name, set())
            total += len(methods)
            done += sum(1 for i in range(len(methods)) if i in have)
            missing += ['%s.%s' % (name.rsplit('.', 1)[1], m) for i, m in enumerate(methods) if i not in have]
        if done and total: rows.append((done / total, full, done, total, missing))
    for frac, full, done, total, missing in sorted(rows, key=lambda r: (-r[0], -r[3])):
        if frac >= 1: continue
        print(f'{100 * frac:5.1f}%  {done:4}/{total:<4} {full}')
        print('        missing: ' + ', '.join(missing[:12]) + (' ...' if len(missing) > 12 else ''))


def main():
    argv = sys.argv[1:]
    svg = None
    if '--svg' in argv:
        i = argv.index('--svg')
        if i + 1 >= len(argv): sys.exit(__doc__)
        svg = argv[i + 1]
        del argv[i:i + 2]
    def option(name, many=False):
        if name not in argv: return [] if many else None
        i = argv.index(name)
        j = i + 1
        while j < len(argv) and not argv[j].startswith('--') and (many or j == i + 1): j += 1
        vals = argv[i + 1:j]
        del argv[i:j]
        return vals if many else (vals[0] if vals else None)
    winui2 = option('--winui2')
    phone = option('--phone', many=True)
    by_class = None
    if '--by-class' in argv:
        i = argv.index('--by-class')
        by_class = argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith('--') and \
            not os.path.exists(argv[i + 1]) else ''
        del argv[i:i + (2 if by_class else 1)]
    args = [a for a in argv if not a.startswith('--')]
    if len(args) != 2: sys.exit(__doc__)
    known = known_interfaces(args[0])
    implemented = scan(args[1], known)
    total = sum(known.values())
    done = sum(len(s) for s in implemented.values())
    ifaces = sum(1 for s in implemented.values() if s)
    if svg:
        phone_dir = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'build', 'phone-sdk', 'metadata')
        phone = phone or ([os.path.join(phone_dir, f) for f in sorted(os.listdir(phone_dir)) if 'Phone' in f or f.startswith('wp')]
                          if os.path.isdir(phone_dir) else [])
        fw, feat = write_svg(svg, args[0], args[1], known, implemented, winui2 or default_winui2(), phone)
        for t, d, n in fw + feat:
            print(f'  {t:32} ' + (f'{d:6} / {n:6}  {100 * d / n:5.1f}%' if n else 'partially implemented'))
    if '--json' in sys.argv:
        print(json.dumps(dict(known_methods=total, implemented_methods=done, known_interfaces=len(known),
                              implemented_interfaces=ifaces)))
    else:
        print(f'{done} of {total} WinRT methods ({100 * done / total:.1f}%), in {ifaces} of {len(known)} interfaces')
    if by_class is not None:
        class_report(args[0], implemented, by_class)
    if '--by-namespace' in sys.argv:
        ns_total, ns_done = collections.Counter(), collections.Counter()
        for full, n in known.items():
            ns = '.'.join(full.split('.')[:-1][:3])
            ns_total[ns] += n
            ns_done[ns] += len(implemented.get(full, ()))
        for ns, n in sorted(ns_total.items(), key=lambda x: -ns_done[x[0]]):
            if ns_done[ns]: print(f'  {ns:40} {ns_done[ns]:6} / {n:6}  {100 * ns_done[ns] / n:5.1f}%')


if __name__ == '__main__':
    main()
