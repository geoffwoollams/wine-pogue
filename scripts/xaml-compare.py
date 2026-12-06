#!/usr/bin/env python3
"""Compare wine-pogue's built-in XAML theme and default styles with Windows' own.

Usage: xaml-compare.py WINDOWS_SYSTEM32 [--version V] [--out DIR] [--check]
  WINDOWS_SYSTEM32  a Windows 10/11 System32 directory (or a copy of its Windows.UI.Xaml.Resources.*.dll files)
  --version V       the Windows resources to compare with: win8rtm, win81, th, rs1 .. rs5, 19h1, 21h1 (default: the
                    newest there). Windows gives an app the set for the SDK version it targets.
  --out DIR         where the extracted XBF, the decompiled XAML and the report go (default build/compare)
  --check           exit with status 1 when a theme resource or style setter that wine-pogue defines has a different
                    value from Windows'

Windows keeps its default styles and theme dictionaries as compiled markup (STYLES.XBF and THEMERESOURCES.XBF)
inside Windows.UI.Xaml.Resources.<version>.dll. These are read from the given directory, decompiled with
scripts/xbf.py, and compared with dlls/windows.ui.xaml/generic.xaml:
  - theme resources, per theme (Windows' Default is the Dark theme): values that differ (resolved through
    StaticResource/ThemeResource aliases down to colours, numbers, thicknesses), keys Windows has and we don't (by
    control), keys we have that Windows doesn't;
  - default styles: setters whose values differ, setters Windows' style has and ours doesn't, template part names
    (x:Name) and visual states missing from ours, and the styles Windows has that we don't;
  - how the values of the keys we define changed between Windows versions.
The report is written to OUT/report-<version>.md. Microsoft's files are only read: nothing taken from them is
written outside OUT, which is in the build directory and never committed.
"""
import os, re, struct, sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import xbf  # noqa: E402

PRES = '{http://schemas.microsoft.com/winfx/2006/xaml/presentation}'
XNS = '{http://schemas.microsoft.com/winfx/2006/xaml}'
KEY = XNS + 'Key'
NAME = XNS + 'Name'
VERSIONS = ['win8rtm', 'win81', 'th', 'rs1', 'rs2', 'rs3', 'rs4', 'rs5', '19h1', '21h1']


# ---------------------------------------------------------------- reading the DLLs

def pe_resources(path):
    """the PE file's resources: [([type, name, language], bytes)]"""
    d = open(path, 'rb').read()
    pe = struct.unpack_from('<I', d, 0x3c)[0]
    count = struct.unpack_from('<H', d, pe + 6)[0]
    opt_size = struct.unpack_from('<H', d, pe + 20)[0]
    magic = struct.unpack_from('<H', d, pe + 24)[0]
    dirs = pe + 24 + (96 if magic == 0x10b else 112)
    rsrc_rva = struct.unpack_from('<I', d, dirs + 2 * 8)[0]
    sections = []
    for i in range(count):
        o = pe + 24 + opt_size + i * 40
        vsize, va, rsize, raw = struct.unpack_from('<IIII', d, o + 8)
        sections.append((va, max(vsize, rsize), raw))

    def offset(rva):
        for va, size, raw in sections:
            if va <= rva < va + size: return rva - va + raw
        raise ValueError('rva %#x' % rva)

    base = offset(rsrc_rva)
    out = []

    def name_of(entry):
        if entry & 0x80000000:
            o = base + (entry & 0x7fffffff)
            n = struct.unpack_from('<H', d, o)[0]
            return d[o + 2:o + 2 + 2 * n].decode('utf-16le')
        return entry

    def walk(o, path):
        named, ids = struct.unpack_from('<HH', d, o + 12)
        for i in range(named + ids):
            entry, target = struct.unpack_from('<II', d, o + 16 + i * 8)
            if target & 0x80000000: walk(base + (target & 0x7fffffff), path + [name_of(entry)])
            else:
                rva, size = struct.unpack_from('<II', d, base + target)
                out.append((path + [name_of(entry)], d[offset(rva):offset(rva) + size]))
    walk(base, [])
    return out


def extract(windows, out):
    """decompiles each version's STYLES.XBF and THEMERESOURCES.XBF to OUT/<version>-{styles,themeresources}.xaml"""
    found = []
    os.makedirs(os.path.join(out, 'xbf'), exist_ok=True)
    for v in VERSIONS:
        dll = os.path.join(windows, 'Windows.UI.Xaml.Resources.%s.dll' % v)
        if not os.path.exists(dll): continue
        for path, data in pe_resources(dll):
            if not (isinstance(path[1], str) and path[1].endswith('.XBF')): continue
            kind = 'styles' if path[1].startswith('STYLES') else 'themeresources'
            target = os.path.join(out, '%s-%s.xaml' % (v, kind))
            if not os.path.exists(target) or os.path.getmtime(target) < os.path.getmtime(dll) or \
               os.path.getmtime(target) < os.path.getmtime(xbf.__file__):
                raw = os.path.join(out, 'xbf', '%s-%s.xbf' % (v, kind))
                open(raw, 'wb').write(data)
                open(target, 'w').write(xbf.decompile_text(raw))
        found.append(v)
    return found


# ---------------------------------------------------------------- resource model

def local(tag):
    return tag.split('}')[-1]


class Resources:
    """a ResourceDictionary's theme dictionaries and other entries"""
    def __init__(self):
        self.themes = {}       # theme -> {key: element}
        self.globals = {}      # key -> element (implicit styles keyed 'implicit:TargetType')

    def add_dictionary(self, root):
        for child in root:
            if local(child.tag) == 'ResourceDictionary.ThemeDictionaries':
                for d in child:
                    entries = self.themes.setdefault(d.get(KEY), {})
                    for e in d: self.add_entry(entries, e)
            elif local(child.tag).startswith('ResourceDictionary.'):
                continue
            else:
                self.add_entry(self.globals, child)

    @staticmethod
    def add_entry(entries, e):
        key = e.get(KEY)
        if key is None and local(e.tag) == 'Style': key = 'implicit:' + (e.get('TargetType') or '?').split(':')[-1]
        if key is not None: entries.setdefault(key, e)

    fallback = None   # where keys Windows takes from the system (the accent colours) are looked up

    def lookup(self, key, theme):
        if theme in self.themes and key in self.themes[theme]: return self.themes[theme][key]
        if key in self.globals or self.fallback is None or not SYSTEM_KEYS.match(key or ''): return self.globals.get(key)
        return self.fallback.lookup(key, 'Dark' if theme == 'Default' else theme)


def windows_resources(out, version):
    r = Resources()
    for kind in ('themeresources', 'styles'):
        path = os.path.join(out, '%s-%s.xaml' % (version, kind))
        if os.path.exists(path): r.add_dictionary(ET.parse(path).getroot())
    return r


def our_resources():
    path = os.path.join(REPO, 'build', 'src', 'wine', 'dlls', 'windows.ui.xaml', 'generic.xaml')
    r = Resources()
    r.add_dictionary(ET.parse(path).getroot())
    return r, path


# resources Windows makes from the user's settings rather than its markup: compared through ours
SYSTEM_KEYS = re.compile(r'^(SystemAccentColor|SystemColor\w+Color$|SystemListAccent)')
MARKUP = re.compile(r'^\{(StaticResource|ThemeResource)\s+(?:ResourceKey=)?([^}\s]+)\s*\}$')


def norm_color(text):
    t = text.strip()
    if re.fullmatch(r'#[0-9a-fA-F]{8}', t): return t.upper()
    if re.fullmatch(r'#[0-9a-fA-F]{6}', t): return '#FF' + t[1:].upper()
    if re.fullmatch(r'#[0-9a-fA-F]{3,4}', t):
        h = t[1:] if len(t) == 5 else 'f' + t[1:]
        return '#' + ''.join(c * 2 for c in h).upper()
    return t


def norm_numbers(text, n):
    parts = [float(p) for p in re.split(r'[,\s]+', text.strip()) if p]
    if len(parts) == 1: parts *= n
    elif len(parts) == 2 and n == 4: parts = parts * 2
    return tuple(parts)


def resolve_text(text, model, theme, depth=0):
    """a setter or attribute value: a reference resolved to its final value, else the text"""
    if text is None: return None
    m = MARKUP.match(text.strip())
    if m and depth < 20:
        e = model.lookup(m.group(2), theme)
        return resolve(e, model, theme, depth + 1) if e is not None else ('missing', m.group(2))
    return text.strip()


def resolve(e, model, theme, depth=0):
    """an entry's final value, comparable between Windows' markup and ours"""
    if e is None or depth > 20: return None
    tag = local(e.tag)
    if tag in ('StaticResource', 'ThemeResource'):
        target = model.lookup(e.get('ResourceKey'), theme)
        return resolve(target, model, theme, depth + 1) if target is not None else ('missing', e.get('ResourceKey'))
    text = (e.text or '').strip()
    if tag == 'Color': return ('Color', norm_color(text))
    if tag in ('Double', 'x:Double'): return ('Double', float(text))
    if tag == 'Thickness': return ('Thickness', norm_numbers(text, 4))
    if tag == 'CornerRadius': return ('CornerRadius', norm_numbers(text, 4))
    if tag in ('Boolean', 'x:Boolean'): return ('Boolean', text.lower())
    if tag in ('String', 'x:String', 'FontFamily', 'FontWeight', 'x:Int32', 'Int32'): return (tag.replace('x:', ''), text)
    if tag == 'SolidColorBrush':
        color = e.get('Color')
        if color is None:
            for c in e:
                if local(c.tag) == 'SolidColorBrush.Color' and len(c): color = (c[0].text or '').strip()
        color = resolve_text(color, model, theme, depth + 1) if color is not None else None
        if isinstance(color, tuple) and color[0] in ('Color', 'Brush'): color = color[1]   # a brush gives its Color
        elif isinstance(color, str): color = norm_color(color)
        opacity = float(e.get('Opacity', '1'))
        return ('Brush', color, opacity) if opacity != 1 else ('Brush', color)
    if tag == 'AcrylicBrush':
        fallback = resolve_text(e.get('FallbackColor'), model, theme, depth + 1)
        if isinstance(fallback, tuple) and fallback[0] == 'Color': fallback = fallback[1]
        return ('Acrylic', fallback)
    return ('Object', tag)


def show(value):
    if value is None: return '(none)'
    if isinstance(value, tuple):
        if value[0] == 'missing': return '{%s, not defined}' % value[1]
        if value[0] in ('Thickness', 'CornerRadius'): return '%s %s' % (value[0], ','.join('%g' % v for v in value[1]))
        if value[0] == 'Double': return '%g' % value[1]
        if value[0] == 'Brush': return 'brush %s%s' % (value[1], ' opacity %g' % value[2] if len(value) > 2 else '')
        return ' '.join(str(v) for v in value)
    return str(value)


def transparent(v):
    return isinstance(v, tuple) and v[0] in ('Brush', 'Color') and isinstance(v[1], str) and v[1].startswith('#00') and \
        (len(v) < 3 or True)


def same(a, b):
    if a == b: return True
    if transparent(a) and transparent(b) and a[0] == b[0]: return True   # #00000000 and #00FFFFFF draw the same
    if isinstance(a, tuple) and isinstance(b, tuple) and {a[0], b[0]} == {'Brush', 'Acrylic'}:
        return a[1] == b[1]   # an AcrylicBrush as its FallbackColor, which Windows draws when acrylic is off
    if isinstance(a, tuple) and isinstance(b, tuple) and a[0] == b[0] == 'FontFamily':
        return a[1].split(',')[0].strip() == b[1].split(',')[0].strip()   # ours may list fallbacks
    if isinstance(a, tuple) and isinstance(b, tuple) and a and b and a[0] == b[0]:
        if a[0] == 'Double': return abs(a[1] - b[1]) < 1e-6
        if a[0] in ('Thickness', 'CornerRadius'): return all(abs(x - y) < 1e-6 for x, y in zip(a[1], b[1]))
    if isinstance(a, tuple) and isinstance(b, str) or isinstance(b, tuple) and isinstance(a, str):
        t, s = (a, b) if isinstance(a, tuple) else (b, a)   # a literal setter value against a resolved one
        try:
            if t[0] == 'Double': return abs(float(s) - t[1]) < 1e-6
            if t[0] in ('Thickness', 'CornerRadius'): return all(abs(x - y) < 1e-6 for x, y in zip(norm_numbers(s, 4), t[1]))
            if t[0] in ('Color',): return norm_color(s) == t[1]
            if t[0] in ('FontWeight', 'String', 'FontFamily', 'Boolean', 'Int32'): return s.lower() == t[1].lower()
        except ValueError:
            return False
    return False


def control_of(key):
    """the control a theme key belongs to: its leading words up to a state or part name"""
    m = re.match(r'(SystemControl|SystemAccent|System|[A-Z][a-z0-9]+(?:[A-Z][a-z0-9]+)?)', key)
    return m.group(1) if m else key


# ---------------------------------------------------------------- styles

def style_setters(style, model):
    """property -> value text (Setter.Value objects as their tag), following BasedOn"""
    setters = {}
    based = style.get('BasedOn')
    if based:
        m = MARKUP.match(based)
        parent = model.globals.get(m.group(2)) if m else None
        if parent is not None and parent is not style: setters.update(style_setters(parent, model))
    for s in style.iter():
        if local(s.tag) != 'Setter': continue
        prop = s.get('Property')
        if prop is None: continue
        value = s.get('Value')
        if value is None:
            for c in s:
                if local(c.tag) == 'Setter.Value' and len(c): value = '<%s>' % local(c[0].tag)
        setters[prop.split('.')[-1] if prop.startswith(('Control.', 'FrameworkElement.')) else prop] = value
        if s is not style and any(local(p.tag) == 'ControlTemplate' for p in []): pass
    # only the style's own setters (not those of styles nested in its template)
    return {p: v for p, v in setters.items()}


def own_setters(style):
    out = []
    for child in style:
        if local(child.tag) == 'Style.Setters':
            out += [s for s in child if local(s.tag) == 'Setter']
        elif local(child.tag) == 'Setter':
            out.append(child)
    return out


def style_values(style, model):
    setters = {}
    based = style.get('BasedOn')
    if based:
        m = MARKUP.match(based)
        parent = model.globals.get(m.group(2)) if m else None
        if parent is not None and parent is not style: setters.update(style_values(parent, model))
    for s in own_setters(style):
        prop = s.get('Property')
        value = s.get('Value')
        if value is None:
            for c in s:
                if local(c.tag) == 'Setter.Value' and len(c): value = '<%s>' % local(c[0].tag)
        setters[prop] = value
    return setters


def template_of(style):
    for s in own_setters(style):
        if s.get('Property') == 'Template':
            for c in s.iter():
                if local(c.tag) == 'ControlTemplate': return c
    return None


def names_in(template):
    parts, states = set(), set()
    if template is None: return parts, states
    for e in template.iter():
        n = e.get(NAME)
        if not n: continue
        if local(e.tag) in ('VisualState',): states.add(n)
        elif local(e.tag) in ('VisualStateGroup', 'VisualTransition'): continue
        else: parts.add(n)
    return parts, states


# ---------------------------------------------------------------- the report

def compare(windows, version, out, check):
    found = extract(windows, out)
    if not found: sys.exit('no Windows.UI.Xaml.Resources.*.dll in %s' % windows)
    version = version or found[-1]
    if version not in found: sys.exit('no %s resources there (found %s)' % (version, ', '.join(found)))
    win = windows_resources(out, version)
    ours, our_path = our_resources()
    win.fallback = ours
    lines, failures = [], 0
    w = lines.append
    w('# wine-pogue XAML theme and styles compared with Windows (%s)\n' % version)
    w('Windows: %s/Windows.UI.Xaml.Resources.%s.dll; wine-pogue: %s.\n' % (windows, version, os.path.relpath(our_path, REPO)))

    # theme resources
    w('## Theme resources\n')
    pairs = [('Light', 'Light'), ('Dark', 'Default')]
    summary = []
    for our_theme, win_theme in pairs:
        wkeys = set(win.themes.get(win_theme, {}))
        okeys = set(ours.themes.get(our_theme, {}))
        # theme keys we define globally count too
        diffs = []
        for key in sorted(okeys | {k for k in ours.globals if k in wkeys}):
            if key not in wkeys and key not in win.globals: continue
            ov = resolve(ours.lookup(key, our_theme), ours, our_theme)
            wv = resolve(win.lookup(key, win_theme), win, win_theme)
            if ov and ov[0] in ('Object',) or wv and wv[0] in ('Object',): continue
            if not same(ov, wv): diffs.append((key, ov, wv))
        missing = sorted(wkeys - okeys - set(ours.globals))
        extra = sorted(k for k in okeys if k not in wkeys and k not in win.globals)
        failures += len(diffs)
        summary.append('%s: %d Windows keys, %d of ours, %d values differ, %d missing, %d not in Windows' % (
            our_theme, len(wkeys), len(okeys), len(diffs), len(missing), len(extra)))
        w('### %s (Windows "%s")\n' % (our_theme, win_theme))
        w('%d keys in Windows, %d in ours; %d values differ, %d keys missing, %d of ours not in Windows.\n' % (
            len(wkeys), len(okeys), len(diffs), len(missing), len(extra)))
        if diffs:
            w('Values that differ:\n')
            w('| key | wine-pogue | Windows |\n|---|---|---|')
            for key, ov, wv in diffs: w('| %s | %s | %s |' % (key, show(ov), show(wv)))
            w('')
        if extra:
            w('Keys of ours Windows doesn\'t have: %s\n' % ', '.join(extra))
        if missing:
            groups = {}
            for k in missing: groups.setdefault(control_of(k), []).append(k)
            w('Keys missing, by control (count):\n')
            w(', '.join('%s %d' % (g, len(v)) for g, v in sorted(groups.items(), key=lambda x: -len(x[1]))) + '\n')
    hc = win.themes.get('HighContrast', {})
    w('### HighContrast\n')
    w('Windows has %d HighContrast keys; wine-pogue has no HighContrast theme dictionary.\n' % len(hc))

    # resources.c's built-in brushes, for keys generic.xaml doesn't have
    w('## resources.c\'s built-in theme brushes\n')
    rows = []
    src = open(os.path.join(os.path.dirname(our_path), 'resources.c')).read()
    for key, light, dark in re.findall(r'\{ L"(\w+)", 0x([0-9a-fA-F]{8}), 0x([0-9a-fA-F]{8}) \}', src):
        for theme, win_theme, argb in (('Light', 'Light', light), ('Dark', 'Default', dark)):
            wv = resolve(win.lookup(key, win_theme), win, win_theme)
            ov = ('Brush', '#' + argb.upper())
            if not same(ov, wv):
                rows.append((key + ' (%s)' % theme, show(ov), show(wv)))
                failures += 1
    if rows:
        w('| key | wine-pogue | Windows |\n|---|---|---|')
        for r in rows: w('| %s | %s | %s |' % r)
        w('')
    else:
        w('All match.\n')

    # global (theme-independent) resources we define
    w('## Other resources we define\n')
    rows = []
    for key in sorted(ours.globals):
        if key.startswith('implicit:'): continue
        oe = ours.globals[key]
        if local(oe.tag) == 'Style': continue
        we = win.lookup(key, 'Light')
        if we is None: rows.append((key, show(resolve(oe, ours, 'Light')), '(not in Windows\' resources)'))
        else:
            ov, wv = resolve(oe, ours, 'Light'), resolve(we, win, 'Light')
            if not same(ov, wv):
                rows.append((key, show(ov), show(wv)))
                failures += 1
    if rows:
        w('| key | wine-pogue | Windows |\n|---|---|---|')
        for r in rows: w('| %s | %s | %s |' % r)
        w('')
    else:
        w('All match.\n')

    # styles
    w('## Default styles\n')
    win_styles = {k: v for k, v in win.globals.items() if local(v.tag) == 'Style'}
    our_styles = {k: v for k, v in ours.globals.items() if local(v.tag) == 'Style'}
    for key in sorted(our_styles):
        ws = win_styles.get(key)
        w('### %s\n' % key.replace('implicit:', 'implicit style for '))
        if ws is None:
            w('Windows has no such style.\n')
            continue
        ov, wv = style_values(our_styles[key], ours), style_values(ws, win)
        rows = []
        for prop in sorted(set(ov) | set(wv)):
            if prop == 'Template': continue
            a = resolve_text(ov.get(prop), ours, 'Light') if prop in ov else None
            b = resolve_text(wv.get(prop), win, 'Light') if prop in wv else None
            if prop in ov and prop in wv and not same(a, b):
                rows.append((prop, show(a) if not isinstance(a, str) else a, show(b) if not isinstance(b, str) else b))
                failures += 1
            elif prop not in ov:
                rows.append((prop, '(not set)', show(b) if not isinstance(b, str) else b))
        if rows:
            w('| setter | wine-pogue | Windows |\n|---|---|---|')
            for r in rows: w('| %s | %s | %s |' % r)
            w('')
        op, os_ = names_in(template_of(our_styles[key]))
        wp, ws_ = names_in(template_of(ws))
        if wp - op: w('Template parts Windows has and ours doesn\'t: %s\n' % ', '.join(sorted(wp - op)))
        if op - wp: w('Template parts of ours Windows doesn\'t have: %s\n' % ', '.join(sorted(op - wp)))
        if ws_ - os_: w('Visual states Windows has and ours doesn\'t: %s\n' % ', '.join(sorted(ws_ - os_)))
    missing_styles = sorted(k for k in win_styles if k not in our_styles)
    w('### Styles Windows has and generic.xaml doesn\'t (%d)\n' % len(missing_styles))
    w('Some of these controls are drawn by code in wine-pogue rather than by a template.\n')
    w(', '.join(k.replace('implicit:', '') for k in missing_styles) + '\n')

    # versions
    w('## Our keys across Windows versions\n')
    w('Values (Light theme) of the theme keys wine-pogue defines, where they differ between versions:\n')
    models = {v: windows_resources(out, v) for v in found}
    for m in models.values(): m.fallback = ours
    w('| key | ' + ' | '.join(found) + ' |\n|---|' + '---|' * len(found))
    for key in sorted(set(ours.themes.get('Light', {})) | {k for k, e in ours.globals.items() if local(e.tag) != 'Style'}):
        vals = [resolve(models[v].lookup(key, 'Light'), models[v], 'Light') for v in found]
        defined = [x for x in vals if x is not None]
        if any(not same(defined[0], x) for x in defined[1:]):
            w('| %s | %s |' % (key, ' | '.join(show(x) if x is not None else '' for x in vals)))
    w('')

    report = os.path.join(out, 'report-%s.md' % version)
    open(report, 'w').write('\n'.join(lines) + '\n')
    for s in summary: print(s)
    print('%d differences in values wine-pogue defines; report: %s' % (failures, os.path.relpath(report)))
    return 1 if check and failures else 0


def main():
    args = sys.argv[1:]
    if not args or args[0].startswith('-'): sys.exit(__doc__)
    windows, version, out, check = args.pop(0), None, os.path.join(REPO, 'build', 'compare'), False
    while args:
        a = args.pop(0)
        if a == '--version': version = args.pop(0)
        elif a == '--out': out = args.pop(0)
        elif a == '--check': check = True
        else: sys.exit(__doc__)
    sys.exit(compare(windows, version, out, check))


if __name__ == '__main__':
    main()
