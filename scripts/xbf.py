#!/usr/bin/env python3
"""XBF (compiled XAML, version 2) tool for wine-pogue's Windows.UI.Xaml work.

  xbf.py dump FILE.xbf            print the metadata tables and the node streams
  xbf.py decompile FILE.xbf [OUT]  write it back as XAML text (to read compiled markup, such as Windows' themes)
  xbf.py compile FILE.xaml OUT    compile a small XAML subset to XBF 2.1 (for test apps; see compile_xaml)

The format follows the MIT-licensed reader in github.com/microsoft/microsoft-ui-xaml
(dxaml/xcp/tools/XbfParser/WidgetSpinner). Built-in types and properties are referred to by "stable XBF
indexes"; the table is read from the Wine source (dlls/windows.ui.xaml/xbf_stable.h) or XBF_STABLE_H.
"""
import os, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
STABLE_H = os.environ.get('XBF_STABLE_H', os.path.join(HERE, '..', 'build', 'src', 'wine', 'dlls', 'windows.ui.xaml',
                                                       'xbf_stable.h'))


def load_stable():
    text = open(STABLE_H).read()
    def table(name):
        a = text.index(name)
        return re.findall(r'"([^"]*)"', text[a:text.index('};', a)])
    return table('xbf_stable_types'), table('xbf_stable_properties')


STABLE_TYPES, STABLE_PROPS = load_stable()

NODE_NAMES = {1: 'PushScope', 2: 'PopScope', 3: 'AddNamespace', 4: 'PushConstant', 7: 'SetValue', 8: 'AddToCollection',
              9: 'AddToDictionary', 10: 'AddToDictionaryWithKey', 11: 'CheckPeerType', 12: 'SetConnectionId',
              13: 'SetName', 14: 'GetResourcePropertyBag', 15: 'SetCustomRuntimeData', 17: 'SetDeferredProperty',
              18: 'PushScopeAddNamespace', 19: 'PushScopeGetValue', 20: 'PushScopeCreateTypeBeginInit',
              21: 'PushScopeCreateTypeWithConstantBeginInit', 22: 'PushScopeCreateTypeWithTypeConvertedConstantBeginInit',
              23: 'CreateTypeBeginInit', 24: 'CreateTypeWithConstantBeginInit',
              25: 'CreateTypeWithTypeConvertedConstantBeginInit', 26: 'SetValueConstant', 27: 'SetValueTypeConvertedConstant',
              28: 'SetValueTypeConvertedResolvedProperty', 29: 'SetValueTypeConvertedResolvedType',
              30: 'SetValueFromStaticResource', 31: 'SetValueFromTemplateBinding', 32: 'SetValueFromMarkupExtension',
              33: 'EndInitPopScope', 34: 'ProvideStaticResourceValue', 35: 'ProvideThemeResourceValue',
              36: 'SetValueFromThemeResource', 38: 'BeginConditionalScope', 39: 'EndConditionalScope',
              40: 'EndInitProvideValuePopScope'}
NODE = {v: k for k, v in NODE_NAMES.items()}

C_BOOL_FALSE, C_BOOL_TRUE, C_FLOAT, C_SIGNED, C_SHARED, C_THICKNESS, C_GRIDLENGTH, C_COLOR, C_UNIQUE, C_NULL, C_ENUM = range(1, 12)


class Reader:
    def __init__(self, data, pos=0, end=None):
        self.d, self.p, self.end = data, pos, len(data) if end is None else end

    def take(self, fmt):
        v = struct.unpack_from('<' + fmt, self.d, self.p)
        self.p += struct.calcsize('<' + fmt)
        return v if len(v) > 1 else v[0]

    def u7(self):
        result = shift = 0
        while True:
            b = self.d[self.p]
            self.p += 1
            result |= (b & 0x7f) << shift
            shift += 7
            if not b & 0x80: return result

    def string(self):
        n = self.take('I')
        s = self.d[self.p:self.p + 2 * n].decode('utf-16-le')
        self.p += 2 * n
        return s


class Xbf:
    def __init__(self, data):
        if data[:4] != b'XBF\0': raise ValueError('not an XBF file')
        r = Reader(data, 4)
        self.metadata_size, self.node_size = r.take('II')
        start = r.p
        self.major, self.minor = r.take('II')
        offsets = r.take('6Q')
        r.p += 64
        nul = (self.major, self.minor) >= (2, 1)

        def vector(fn):
            return [fn() for _ in range(r.take('I'))]

        def table_string():
            s = r.string()
            if nul: r.p += 2
            return s
        assert r.p == start + offsets[0], 'string table offset'
        self.strings = vector(table_string)
        self.assemblies = vector(lambda: r.take('II'))
        self.type_namespaces = vector(lambda: r.take('II'))
        self.types = vector(lambda: r.take('III'))          # flags, namespace, name
        self.properties = vector(lambda: r.take('III'))     # flags, declaring type, name
        self.xmlns = vector(lambda: r.take('I'))
        r.p = start + self.metadata_size
        table = vector(lambda: r.take('II'))
        base = r.p
        self.streams = []
        for i, (node_off, line_off) in enumerate(table):
            end = table[i + 1][0] if i + 1 < len(table) else len(data) - base
            self.streams.append((base + node_off, base + line_off, base + end))

    def type_name(self, node):
        idx, trusted = node & 0x7fff, node & 0x8000
        if trusted: return STABLE_TYPES[idx]
        flags, ns, name = self.types[idx]
        if flags & 2: return self.strings[self.xmlns[ns]] + ':' + self.strings[name]
        if flags & 1: return 'x:' + self.strings[name]
        return self.strings[self.type_namespaces[ns][1]] + '.' + self.strings[name]

    def property_name(self, node):
        idx, trusted = node & 0x7fff, node & 0x8000
        if trusted: return STABLE_PROPS[idx]
        flags, decl, name = self.properties[idx]
        if flags & 2: return 'x:' + self.strings[name]
        if flags & 4: return self.strings[name]
        return self.type_name(decl).split('.')[-1] + '.' + self.strings[name]

    def constant(self, r):
        t = r.take('B')
        if t == C_BOOL_FALSE: return False
        if t == C_BOOL_TRUE: return True
        if t == C_FLOAT: return r.take('f')
        if t == C_SIGNED: return r.take('i')
        if t == C_SHARED: return self.strings[r.take('H') & 0x7fff]
        if t == C_THICKNESS: return ('Thickness',) + r.take('4f')
        if t == C_GRIDLENGTH: return ('GridLength',) + r.take('If')
        if t == C_COLOR: return '#%08x' % r.take('I')
        if t == C_UNIQUE: return r.string()
        if t == C_NULL: return None
        if t == C_ENUM:
            ty, v = r.take('HI')
            return ('Enum', STABLE_TYPES[ty], v)
        raise ValueError('constant type %d' % t)

    def skip_custom_data(self, r):
        """Read a custom runtime data block (it must be consumed to reach the next node); return a summary."""
        kind = r.u7()
        tok = r.u7
        sstr = lambda: r.take('H')
        vec = lambda fn: [fn() for _ in range(r.u7())]      # all vectors here have 7-bit encoded lengths
        predicates = lambda: vec(lambda: (r.take('H'), r.take('H')))
        conditional = lambda: vec(lambda: (tok(), predicates()))
        if kind in (371, 7, 10, 12):   # ResourceDictionary v1..v4
            keys = []
            if kind == 12:
                for _ in range(r.u7()):
                    k = self.strings[sstr()]; flags = r.take('Q'); t = tok()
                    keys.append((k, t, bool(flags & 1)))
                vec(sstr)
                for _ in range(r.u7()):
                    sstr(); r.take('Q'); vec(tok)
                conditional()
            else:
                keys += [(self.strings[k], t, False) for k, t in vec(lambda: (sstr(), tok()))]
                vec(sstr)
                keys += [(self.strings[k], t, True) for k, t in vec(lambda: (sstr(), tok()))]
                if kind == 371:
                    vec(sstr); vec(sstr)
                elif kind == 7:
                    vec(sstr)
                else:
                    vec(lambda: (sstr(), vec(tok)))
                    vec(lambda: (sstr(), vec(tok)))
                    conditional()
            return ('ResourceDictionary', keys)
        if kind in (2, 8, 11):          # Style v1..v3
            structured = []
            def setter():
                flags = r.u7()
                desc = ['flags=%#x' % flags]
                prop = None
                if not flags & 0x40:
                    if flags & 0x10:                                                # resolved property
                        prop = self.property_name(r.take('H'))
                        desc.append(prop)
                    else:                                                           # name, declaring type
                        name = self.strings[sstr()]
                        decl = self.type_name(r.take('H'))
                        desc += [name, decl]
                        prop = decl.split('.')[-1].split(':')[-1] + '_' + name
                value = None
                if flags & 0x04:
                    value = ('string', self.strings[sstr()])
                    desc.append('string=' + value[1])
                elif flags & 0x20:
                    value = ('constant', self.constant(r))
                    desc.append('constant=%r' % (value[1],))
                elif flags & (0x01 | 0x02 | 0x08 | 0x40):                          # theme/static/object/self
                    value = ('token', tok())
                    desc.append('token=%d' % value[1])
                structured.append((flags, prop, value))
                return ' '.join(desc)
            setters = vec(setter)
            if kind == 11: conditional()
            return ('Style', setters, structured)
        if kind in (420, 1, 3, 4, 5):    # VisualStateGroupCollection v1..v5
            vec(r.u7)
            def state():
                sstr(); tok(); r.take('B')
                if kind != 420:
                    vec(tok); vec(lambda: vec(r.u7))
                    if kind != 1:
                        vec(tok); vec(tok)
                        if kind not in (3, 4): vec(tok)
            vec(state)
            vec(lambda: (sstr(), r.take('B'), tok()))
            vec(lambda: (sstr(), sstr(), tok()))
            r.take('B')
            vec(lambda: (r.u7(), r.u7(), r.u7()))
            vec(r.u7)
            tok()
            if kind in (4, 5): vec(sstr)
            return ('VisualStateGroupCollection',)
        if kind in (745, 6, 9):          # DeferredElement v1..v3
            name = self.strings[sstr()]
            if kind != 745:
                vec(lambda: (r.take('H'), self.constant(r)))
                if kind == 9: r.take('B')
            return ('DeferredElement', name)
        raise ValueError('custom runtime data type %d' % kind)

    def decode(self, data, index):
        start, end, _ = self.streams[index]
        r = Reader(data, start, end)
        out = []
        while r.p < end:
            off = r.p - start
            op = r.take('B')
            name = NODE_NAMES.get(op, 'op%d' % op)
            args = []
            if op in (3, 18):
                ns = r.take('H'); args = [r.string(), self.strings[self.xmlns[ns & 0x7fff]]]
            elif op in (4, 10, 12, 13, 14, 34, 35):
                args = [self.constant(r)]
            elif op in (7, 32, 19):
                args = [self.property_name(r.take('H'))]
            elif op == 11:
                args = [r.string()]
            elif op == 17:
                prop = self.property_name(r.take('H')); sub = r.u7(); ns, nt = r.u7(), r.u7()
                res = [self.strings[r.take('H') & 0x7fff] for _ in range(ns + nt)]
                args = [prop, 'stream %d' % sub, res]
            elif op == 15:
                sub = r.u7(); ns, nt = r.u7(), r.u7()
                for _ in range(ns + nt): r.take('H')
                args = ['stream %d' % sub, self.skip_custom_data(r)]
            elif op in (20, 23):
                args = [self.type_name(r.take('H'))]
            elif op in (21, 22, 24, 25):
                args = [self.type_name(r.take('H')), self.constant(r)]
            elif op in (26, 27, 30, 36):
                args = [self.property_name(r.take('H')), self.constant(r)]
            elif op == 29:
                args = [self.property_name(r.take('H')), self.type_name(r.take('H'))]
            elif op in (28, 31):
                args = [self.property_name(r.take('H')), self.property_name(r.take('H'))]
            elif op == 38:
                args = [self.type_name(r.take('H')), self.strings[r.take('H') & 0x7fff]]
            out.append((off, name, args))
        return out


def dump(path):
    data = open(path, 'rb').read()
    x = Xbf(data)
    print('XBF %d.%d: %d strings, %d types, %d properties, %d xmlns, %d streams' % (
        x.major, x.minor, len(x.strings), len(x.types), len(x.properties), len(x.xmlns), len(x.streams)))
    for i in range(len(x.streams)):
        print('[Stream %d]' % i)
        depth = 0
        for off, name, args in x.decode(data, i):
            if name in ('PopScope', 'EndInitPopScope', 'EndInitProvideValuePopScope'): depth -= 1
            print('%5d %s%s %s' % (off, '  ' * max(depth, 0), name, ', '.join(repr(a) for a in args) if args else ''))
            if name.startswith('PushScope'): depth += 1


# ---------------------------------------------------------------- a small XAML -> XBF compiler for test apps

PRESENTATION = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
XAML = 'http://schemas.microsoft.com/winfx/2006/xaml'
# content properties of the built-in types the tests use
CONTENT = {'Grid': 'Panel_Children', 'StackPanel': 'Panel_Children', 'Border': 'Border_Child',
           'Button': 'ContentControl_Content', 'Page': 'UserControl_Content', 'UserControl': 'UserControl_Content',
           'Frame': 'ContentControl_Content', 'ContentPresenter': 'ContentPresenter_Content',
           'VisualStateGroup': 'VisualStateGroup_States', 'VisualState': 'VisualState_Storyboard',
           'Storyboard': 'Storyboard_Children', 'ObjectAnimationUsingKeyFrames': 'ObjectAnimationUsingKeyFrames_KeyFrames'}
COLLECTION_CONTENT = {'Panel_Children', 'VisualStateGroup_States', 'Storyboard_Children', 'ObjectAnimationUsingKeyFrames_KeyFrames',
                      'VisualState_Setters'}
ENUMS = {'HorizontalAlignment': ['Left', 'Center', 'Right', 'Stretch'], 'VerticalAlignment': ['Top', 'Center', 'Bottom', 'Stretch'],
         'Orientation': ['Vertical', 'Horizontal'], 'Visibility': ['Visible', 'Collapsed'],
         'TextWrapping': [None, 'NoWrap', 'Wrap', 'WrapWholeWords'], 'TextAlignment': ['Center', 'Left', 'Right', 'Justify'],
         'ApplicationTheme': ['Light', 'Dark'], 'ElementTheme': ['Default', 'Light', 'Dark']}
NAMED_COLORS = {'Red': 0xffff0000, 'Green': 0xff008000, 'Blue': 0xff0000ff, 'White': 0xffffffff, 'Black': 0xff000000,
                'Yellow': 0xffffff00, 'Transparent': 0x00ffffff, 'Gray': 0xff808080, 'Lime': 0xff00ff00}


def compile_xaml(src, out):
    """Compile a small XAML subset to XBF 2.1 the way Microsoft's compiler lays it out: built-in types and properties
    by stable index, x:Class types through the type table, Click/Checked/Unchecked/Indeterminate handlers and x:Name through connection ids,
    {StaticResource} as SetValueFromStaticResource, Application/FrameworkElement.Resources as a ResourceDictionary
    custom-runtime-data block with its entries in a second node stream. Good enough for wine-pogue's test apps."""
    import xml.etree.ElementTree as ET
    root = ET.parse(src).getroot()
    strings, types, props, xmlns_list, type_ns, assemblies = [], [], [], [], [], []

    def s(v):
        if v not in strings: strings.append(v)
        return strings.index(v)
    stable_type = {n: i for i, n in enumerate(STABLE_TYPES) if n}
    stable_prop = {n: i for i, n in enumerate(STABLE_PROPS) if n}

    def type_ref(ns, name):
        if ns == PRESENTATION:
            return 0x8000 | stable_type[name]
        # a custom type, "using:Namespace"
        assert ns.startswith('using:'), ns
        nsname = ns[len('using:'):]
        if not assemblies: assemblies.append((2, s('')))   # tpkManaged-like: the app's own metadata provider
        key = (0, s(nsname))
        if key not in type_ns: type_ns.append(key)
        entry = (0, type_ns.index(key), s(name))
        if entry not in types: types.append(entry)
        return types.index(entry)

    bases = {'DiscreteObjectKeyFrame': ['ObjectKeyFrame'], 'DoubleAnimation': ['Timeline'], 'ColorAnimation': ['Timeline'],
             'ObjectAnimationUsingKeyFrames': ['Timeline'], 'Storyboard': ['Timeline'],
             'Button': ['ButtonBase', 'ContentControl', 'Control'], 'Frame': ['ContentControl', 'Control'],
             'Page': ['UserControl', 'Control'], 'UserControl': ['Control'], 'Grid': ['Panel'], 'StackPanel': ['Panel'],
             'ContentControl': ['Control'], 'Rectangle': ['Shape'], 'Ellipse': ['Shape'], 'Path': ['Shape'],
             'ToggleButton': ['ButtonBase', 'ContentControl', 'Control'],
             'CheckBox': ['ToggleButton', 'ButtonBase', 'ContentControl', 'Control'],
             'RadioButton': ['ToggleButton', 'ButtonBase', 'ContentControl', 'Control']}

    def prop_ref(type_name, name):
        """the stable index of Type.Name, looking through the type's base classes like the compiler does"""
        chain = [type_name] + bases.get(type_name, []) + ['FrameworkElement', 'UIElement', 'DependencyObject']
        for t in chain + ['Application', 'RowDefinition', 'ColumnDefinition', 'SolidColorBrush', 'Grid', 'TextBlock', 'Border']:
            c = '%s_%s' % (t, name)
            if c in stable_prop: return 0x8000 | stable_prop[c], c
        raise KeyError('no stable property for %s.%s' % (type_name, name))

    streams = [bytearray()]   # the main node stream; dictionaries and styles add their own
    conn = [0]
    connections = []

    def w(stream, fmt, *v):
        stream.extend(struct.pack('<' + fmt, *v))

    def u7(stream, v):
        while True:
            b = v & 0x7f
            v >>= 7
            stream.append(b | (0x80 if v else 0))
            if not v: break

    def ustring(stream, v):
        w(stream, 'I', len(v)); stream.extend(v.encode('utf-16-le'))

    def constant(stream, value, prop):
        short = prop.split('_')[-1]
        enum_type = {'HorizontalAlignment': 'HorizontalAlignment', 'VerticalAlignment': 'VerticalAlignment',
                     'Orientation': 'Orientation', 'Visibility': 'Visibility', 'TextWrapping': 'TextWrapping',
                     'TextAlignment': 'TextAlignment', 'RequestedTheme': 'ApplicationTheme' if prop.startswith('Application') else 'ElementTheme',
                     'HorizontalContentAlignment': 'HorizontalAlignment', 'VerticalContentAlignment': 'VerticalAlignment'}.get(short)
        if enum_type:
            w(stream, 'BHI', C_ENUM, stable_type[enum_type], ENUMS[enum_type].index(value)); return
        if short in ('Margin', 'Padding', 'BorderThickness'):
            v = [float(x) for x in value.split(',')]
            v = v * 4 if len(v) == 1 else (v * 2 if len(v) == 2 else v)
            w(stream, 'B4f', C_THICKNESS, *v); return
        if short in ('Height', 'Width') and prop.split('_')[0] in ('RowDefinition', 'ColumnDefinition'):
            if value == 'Auto': w(stream, 'BIf', C_GRIDLENGTH, 0, 1.0)
            elif value.endswith('*'): w(stream, 'BIf', C_GRIDLENGTH, 2, float(value[:-1] or 1))
            else: w(stream, 'BIf', C_GRIDLENGTH, 1, float(value))
            return
        if short in ('FontSize', 'Width', 'Height', 'Opacity'):
            w(stream, 'Bf', C_FLOAT, float(value)); return
        if short in ('Row', 'Column', 'RowSpan', 'ColumnSpan'):
            w(stream, 'Bi', C_SIGNED, int(value)); return
        if short in ('IsEnabled', 'IsChecked', 'IsThreeState'):
            w(stream, 'B', C_BOOL_TRUE if value.lower() == 'true' else C_BOOL_FALSE); return
        if short in ('Color', 'Foreground', 'Background', 'BorderBrush'):
            c = NAMED_COLORS.get(value)
            if c is None:
                h = value.lstrip('#'); c = int(h, 16) | (0xff000000 if len(h) == 6 else 0)
            w(stream, 'BI', C_COLOR, c); return
        w(stream, 'BH', C_SHARED, s(value))

    def new_stream():
        streams.append(bytearray())
        return len(streams) - 1

    def header(stream, el):
        xclass = el.attrib.get('{%s}Class' % XAML)
        w(stream, 'BH', NODE['PushScopeAddNamespace'], xmlns(PRESENTATION)); ustring(stream, '')
        w(stream, 'BH', NODE['AddNamespace'], xmlns(XAML)); ustring(stream, 'x')
        if xclass:
            w(stream, 'B', NODE['CheckPeerType']); ustring(stream, xclass)

    def value_node(stream, pref, pfull, value):
        m = re.match(r'\{StaticResource (\w+)\}', value)
        m2 = re.match(r'\{ThemeResource (\w+)\}', value)
        if m: w(stream, 'BHBH', NODE['SetValueFromStaticResource'], pref, C_SHARED, s(m.group(1)))
        elif m2: w(stream, 'BHBH', NODE['SetValueFromThemeResource'], pref, C_SHARED, s(m2.group(1)))
        else:
            w(stream, 'BH', NODE['SetValueTypeConvertedConstant'], pref); constant(stream, value, pfull)

    template_target = []   # the TargetType while compiling a ControlTemplate's content

    def element(stream, el, is_root):
        ns, name = el.tag[1:].split('}')
        if name == 'ResourceDictionary': return dictionary_element(stream, el, is_root)
        if name == 'Style': return style_element(stream, el)
        if name == 'ControlTemplate': return template_element(stream, el)
        attrs = dict(el.attrib)
        attrs.pop('{%s}Class' % XAML, None)
        attrs.pop('{%s}Key' % XAML, None)
        if is_root:
            header(stream, el)
            w(stream, 'BH', NODE['CreateTypeBeginInit'], type_ref(ns, name))
        else:
            w(stream, 'BH', NODE['PushScopeCreateTypeBeginInit'], type_ref(ns, name))
        xname = attrs.pop('{%s}Name' % XAML, None) or attrs.pop('Name', None)
        if xname:
            w(stream, 'BBH', NODE['SetName'], C_SHARED, s(xname))
        events = {k: attrs.pop(k) for k in list(attrs) if k in ('Click', 'Checked', 'Unchecked', 'Indeterminate')}
        if (xname or events) and not template_target:   # template parts aren't connected to the page
            conn[0] += 1
            w(stream, 'BBi', NODE['SetConnectionId'], C_SIGNED, conn[0])
            connections.append((conn[0], xname, events))
        for key, value in attrs.items():
            if key.startswith('{'): continue
            owner, _, pname = key.rpartition('.')
            pref, pfull = prop_ref(owner or name, pname)
            m = re.match(r'\{TemplateBinding (\w+)\}', value)
            if m:
                w(stream, 'BHH', NODE['SetValueFromTemplateBinding'], pref, prop_ref(template_target[-1], m.group(1))[0])
                continue
            value_node(stream, pref, pfull, value)
        content = []
        for child in el:
            cns, cname = child.tag[1:].split('}')
            if '.' in cname:     # property element
                owner, pname = cname.split('.')
                pref, pfull = prop_ref(owner, pname)
                items = list(child)
                if pname == 'Resources':
                    if len(items) == 1 and items[0].tag.endswith('}ResourceDictionary') and \
                       '{%s}Key' % XAML not in items[0].attrib:
                        dictionary_element(stream, items[0], False)
                    else:
                        dictionary_element(stream, None, False, entries=items)
                    w(stream, 'BH', NODE['SetValue'], pref)
                    continue
                if pfull == 'VisualStateManager_VisualStateGroups':
                    visual_state_groups(stream, items)
                    continue
                if pfull in ('Grid_RowDefinitions', 'Grid_ColumnDefinitions', 'VisualState_Setters'):
                    w(stream, 'BH', NODE['PushScopeGetValue'], pref)
                    for item in items:
                        element(stream, item, False); w(stream, 'B', NODE['AddToCollection'])
                    w(stream, 'B', NODE['PopScope'])
                    continue
                for item in items:
                    element(stream, item, False)
                    w(stream, 'BH', NODE['SetValue'], pref)
                continue
            content.append(child)
        if content or (el.text and el.text.strip()):
            prop = CONTENT[name]
            pref = 0x8000 | stable_prop[prop]
            if prop in COLLECTION_CONTENT:
                w(stream, 'BH', NODE['PushScopeGetValue'], pref)
                for c in content:
                    element(stream, c, False); w(stream, 'B', NODE['AddToCollection'])
                w(stream, 'B', NODE['PopScope'])
            elif content:
                element(stream, content[0], False); w(stream, 'BH', NODE['SetValue'], pref)
            else:
                w(stream, 'BH', NODE['SetValueConstant'], pref); w(stream, 'BH', C_SHARED, s(el.text.strip()))
        w(stream, 'B', NODE['EndInitPopScope'])

    def template_element(stream, el):
        """A ControlTemplate: its content goes in its own node stream, set as the deferred FrameworkTemplate.Template."""
        target = el.attrib['TargetType']
        w(stream, 'BH', NODE['PushScopeCreateTypeBeginInit'], 0x8000 | stable_type['ControlTemplate'])
        w(stream, 'BHH', NODE['SetValueTypeConvertedResolvedType'], 0x8000 | stable_prop['ControlTemplate_TargetType'],
          type_ref(PRESENTATION, target))
        sub = new_stream()
        template_target.append(target)
        element(streams[sub], list(el)[0], False)
        template_target.pop()
        w(stream, 'BH', NODE['SetDeferredProperty'], 0x8000 | stable_prop['FrameworkTemplate_Template'])
        u7(stream, sub); u7(stream, 0); u7(stream, 0)
        w(stream, 'B', NODE['EndInitPopScope'])

    def visual_state_groups(stream, groups):
        """VisualStateManager.VisualStateGroups: VisualStateGroupCollection_v1 custom data whose 'entire collection'
        token points at the groups as ordinary objects in its own node stream, after a repeat of the GetValue node."""
        vsg = 0x8000 | stable_prop['VisualStateManager_VisualStateGroups']
        sub = new_stream()
        w(streams[sub], 'B', NODE['PushScope'])
        token = len(streams[sub])
        w(streams[sub], 'BH', NODE['PushScopeGetValue'], vsg)
        for g in groups:
            element(streams[sub], g, False); w(streams[sub], 'B', NODE['AddToCollection'])
        w(streams[sub], 'B', NODE['PopScope'])
        w(streams[sub], 'B', NODE['PopScope'])
        w(stream, 'BH', NODE['PushScopeGetValue'], vsg)
        w(stream, 'B', NODE['SetCustomRuntimeData']); u7(stream, sub); u7(stream, 0); u7(stream, 0)
        u7(stream, 420)                                       # VisualStateGroupCollection_v1
        for _ in range(4): u7(stream, 0)                      # state->group map, states, groups, transitions
        w(stream, 'B', 0)                                     # unexpected tokens
        u7(stream, 0); u7(stream, 0)                          # transition lookup
        u7(stream, token)                                     # the entire collection
        w(stream, 'B', NODE['PopScope'])

    def dictionary_element(stream, el, is_root, entries=None):
        """A ResourceDictionary: Source, MergedDictionaries, ThemeDictionaries, and its entries in their own node
        stream described by ResourceDictionary_v2 custom runtime data (explicit keys, then implicit styles)."""
        rd = 0x8000 | stable_type['ResourceDictionary']
        if is_root:
            header(stream, el)
            w(stream, 'BH', NODE['CreateTypeBeginInit'], rd)
        else:
            w(stream, 'BH', NODE['PushScopeCreateTypeBeginInit'], rd)
        if el is not None:
            if 'Source' in el.attrib:
                w(stream, 'BHBH', NODE['SetValueTypeConvertedConstant'], 0x8000 | stable_prop['ResourceDictionary_Source'],
                  C_SHARED, s(el.attrib['Source']))
            entries = []
            for child in el:
                cname = child.tag[1:].split('}')[1]
                if cname == 'ResourceDictionary.MergedDictionaries':
                    w(stream, 'BH', NODE['PushScopeGetValue'], 0x8000 | stable_prop['ResourceDictionary_MergedDictionaries'])
                    for d in child:
                        dictionary_element(stream, d, False); w(stream, 'B', NODE['AddToCollection'])
                    w(stream, 'B', NODE['PopScope'])
                elif cname == 'ResourceDictionary.ThemeDictionaries':
                    w(stream, 'BH', NODE['PushScopeGetValue'], 0x8000 | stable_prop['ResourceDictionary_ThemeDictionaries'])
                    for d in child:
                        key = d.attrib['{%s}Key' % XAML]
                        dictionary_element(stream, d, False)
                        w(stream, 'BBH', NODE['AddToDictionaryWithKey'], C_SHARED, s(key))
                    w(stream, 'B', NODE['PopScope'])
                else:
                    entries.append(child)
        if entries:
            sub = new_stream()
            explicit, implicit = [], []
            for item in entries:
                key = item.attrib.get('{%s}Key' % XAML)
                off = len(streams[sub])
                if key: explicit.append((key, off))
                else: implicit.append(('Windows.UI.Xaml.Controls.' + item.attrib['TargetType'], off))
                element(streams[sub], item, False)
            w(stream, 'B', NODE['SetCustomRuntimeData']); u7(stream, sub); u7(stream, 0); u7(stream, 0)
            u7(stream, 7)                                    # ResourceDictionary_v2
            u7(stream, len(explicit))
            for key, off in explicit:
                w(stream, 'H', s(key)); u7(stream, off)
            u7(stream, 0)                                    # resources with x:Name
            u7(stream, len(implicit))
            for key, off in implicit:
                w(stream, 'H', s(key)); u7(stream, off)
            u7(stream, 0)                                    # (v2 trailer)
        w(stream, 'B', NODE['EndInitPopScope'])

    def style_element(stream, el):
        """A Style: TargetType, BasedOn, and Style_v2 custom runtime data with its setters; resource references go
        in the style's own node stream, as single nodes setting Setter.Value."""
        target = el.attrib['TargetType']
        w(stream, 'BH', NODE['PushScopeCreateTypeBeginInit'], 0x8000 | stable_type['Style'])
        w(stream, 'BHH', NODE['SetValueTypeConvertedResolvedType'], 0x8000 | stable_prop['Style_TargetType'],
          type_ref(PRESENTATION, target))
        m = re.match(r'\{StaticResource (\w+)\}', el.attrib.get('BasedOn', ''))
        if m:
            w(stream, 'BHBH', NODE['SetValueFromStaticResource'], 0x8000 | stable_prop['Style_BasedOn'], C_SHARED, s(m.group(1)))
        sub = new_stream()
        w(streams[sub], 'B', NODE['PushScope'])
        data = bytearray()
        setters = [c for c in el if c.tag.endswith('}Setter')]
        u7(data, len(setters))
        setter_value = 0x8000 | stable_prop['Setter_Value']
        for setter in setters:
            owner, _, pname = setter.attrib['Property'].rpartition('.')
            pref, pfull = prop_ref(owner or target, pname)
            if 'Value' not in setter.attrib:
                # <Setter.Value><ControlTemplate .../></Setter.Value>: an object value in the style's node stream
                obj = list(list(setter)[0])[0]
                u7(data, 0x10 | 0x08); w(data, 'H', pref); u7(data, len(streams[sub]))
                element(streams[sub], obj, False)
                w(streams[sub], 'BH', NODE['SetValue'], setter_value)
                continue
            value = setter.attrib['Value']
            m = re.match(r'\{(Static|Theme)Resource (\w+)\}', value)
            if m:
                u7(data, 0x10 | (0x02 if m.group(1) == 'Static' else 0x01)); w(data, 'H', pref)
                u7(data, len(streams[sub]))
                w(streams[sub], 'BHBH', NODE['SetValueFrom%sResource' % m.group(1)], setter_value, C_SHARED, s(m.group(2)))
            else:
                u7(data, 0x10 | 0x20); w(data, 'H', pref); constant(data, value, pfull)
        w(streams[sub], 'B', NODE['PopScope'])
        w(stream, 'B', NODE['SetCustomRuntimeData']); u7(stream, sub); u7(stream, 0); u7(stream, 0)
        u7(stream, 8)                                        # Style_v2
        stream.extend(data)
        w(stream, 'B', NODE['EndInitPopScope'])

    def xmlns(uri):
        if s(uri) not in xmlns_list: xmlns_list.append(s(uri))
        return xmlns_list.index(s(uri))

    element(streams[0], root, True)

    meta = bytearray()
    def vec(items, fn):
        meta.extend(struct.pack('<I', len(items)))
        for it in items: fn(it)
    header_size = 8 + 6 * 8 + 64
    offs = []
    body = bytearray()
    def mark(): offs.append(header_size + len(body))
    # string table (2.1: null terminated)
    tmp = meta; meta = body
    mark(); vec(strings, lambda v: (meta.extend(struct.pack('<I', len(v)) + v.encode('utf-16-le') + b'\0\0')))
    mark(); vec(assemblies, lambda v: meta.extend(struct.pack('<II', *v)))
    mark(); vec(type_ns, lambda v: meta.extend(struct.pack('<II', *v)))
    mark(); vec(types, lambda v: meta.extend(struct.pack('<III', *v)))
    mark(); vec(props, lambda v: meta.extend(struct.pack('<III', *v)))
    mark(); vec(xmlns_list, lambda v: meta.extend(struct.pack('<I', v)))
    metadata = struct.pack('<II6Q', 2, 1, *offs) + bytes(64) + bytes(body)
    table = bytearray(struct.pack('<I', len(streams)))
    blob = bytearray()
    for st in streams:
        node_off = len(blob); blob.extend(st); line_off = len(blob)
        table.extend(struct.pack('<II', node_off, line_off))
    nodes = bytes(table) + bytes(blob)
    with open(out, 'wb') as f:
        f.write(b'XBF\0' + struct.pack('<II', len(metadata), len(nodes)) + metadata + nodes)
    return connections


# ---------------------------------------------------------------- XBF -> XAML text, for reading compiled markup

# owners of attached properties: their properties are written Owner.Name; others by name only
ATTACHED_OWNERS = {'VisualStateManager', 'AutomationProperties', 'Grid', 'Canvas', 'ToolTipService', 'ScrollViewer',
                   'Storyboard', 'RelativePanel', 'Typography', 'FlyoutBase', 'ToolTip', 'AutomationProperties',
                   'Control', 'Windows.UI.Xaml.Controls.Control', 'TextOptions', 'XamlRoot', 'ElementCompositionPreview',
                   'NavigationViewItem', 'BackdropMaterial', 'Interaction', 'UIElement_Attached', 'VariableSizedWrapGrid',
                   'KeyboardNavigation', 'Validation', 'ScrollViewer'}
# properties that are attached even though their owner also has members applied directly (Control.IsTemplateFocusTarget)
ATTACHED_PROPS = {'Control_IsTemplateFocusTarget', 'Control_IsTemplateKeyTipTarget'}


class Obj:
    def __init__(self, type_name, value=None):
        self.type = type_name
        self.value = value            # a type-converted or constant construction value
        self.props = {}               # property -> value (str, Obj or list)
        self.items = []               # content: (key or None, value)
        self.name = None
        self.key = None


class Markup:
    """A markup extension value: {ThemeResource X}, {StaticResource X}, {TemplateBinding X}"""
    def __init__(self, text):
        self.text = text

    def __repr__(self):
        return self.text


ENUM_NAMES = {}


def enum_name(type_name, value):
    """an enum value's name, from Windows.winmd (build/winmd/Windows.winmd or XBF_WINMD)"""
    if not ENUM_NAMES:
        try:
            sys.path.insert(0, HERE)
            from winmd2idl import Metadata, WinRT
            md = os.environ.get('XBF_WINMD', os.path.join(HERE, '..', 'build', 'winmd', 'Windows.winmd'))
            w = WinRT(Metadata(md))
            consts = {}
            for typ, parent, blob in w.md.tables.get(0x0B, []):
                if parent[0] == 0x04: consts[parent[1]] = struct.unpack('<i' if (typ & 0xff) == 0x08 else '<I', blob[:4])[0]
            for full, idx in w.types.items():
                if not full.startswith('Windows.UI') or w.kind(idx) != 'enum': continue
                short = full.split('.')[-1]
                names = {}
                for flags, fname, t, f in w.fields(idx):
                    if flags & 0x10 and f in consts: names.setdefault(consts[f], fname)
                ENUM_NAMES.setdefault(short, names)
        except Exception as e:
            ENUM_NAMES['?'] = {}
            sys.stderr.write('enum names unavailable: %s\n' % e)
    return ENUM_NAMES.get(type_name, {}).get(value, str(value))


def format_constant(c):
    if c is None: return Markup('{x:Null}')
    if c is True: return 'True'
    if c is False: return 'False'
    if isinstance(c, float): return ('%.6g' % c)
    if isinstance(c, int): return str(c)
    if isinstance(c, str):
        if re.fullmatch(r'#[0-9a-f]{8}', c): return c.upper().replace('#', '#')
        return c
    if c[0] == 'Thickness':
        l, t, r, b = ('%g' % v for v in c[1:])
        return l if l == t == r == b else '%s,%s' % (l, t) if (l, t) == (r, b) else '%s,%s,%s,%s' % (l, t, r, b)
    if c[0] == 'GridLength':
        kind, v = c[1], c[2]
        return 'Auto' if kind == 0 else ('%g' % v) if kind == 1 else ('*' if v == 1 else '%g*' % v)
    if c[0] == 'Enum': return enum_name(c[1], c[2])
    return repr(c)


class Decompiler:
    def __init__(self, data):
        self.data = data
        self.x = Xbf(data)
        self.nodes = {}

    def stream(self, index):
        if index not in self.nodes: self.nodes[index] = self.x.decode(self.data, index)
        return self.nodes[index]

    def run(self, index, start=0, state=None, until=None):
        """Run the nodes of a stream from node offset start; returns the last completed value."""
        nodes = self.stream(index)
        i = next(k for k, n in enumerate(nodes) if n[0] >= start)
        st = state if state is not None else {'objects': [], 'scopes': [], 'pending': None, 'root': None}
        objects, scopes = st['objects'], st['scopes']

        def target():
            return objects[-1] if objects else None

        def put(prop, value, obj=None):
            obj = obj or target()
            if obj is None:
                st['root'] = value
                return
            obj.props[prop] = value

        def add(value, key=None):
            if key is not None and isinstance(value, Obj): value.key = key
            if scopes and scopes[-1][0] == 'get':
                _, owner, prop = scopes[-1]
                lst = owner.props.setdefault(prop, [])
                if not isinstance(lst, list):
                    lst = owner.props[prop] = [lst]
                lst.append((key, value))
            elif target() is not None:
                target().items.append((key, value))

        while i < len(nodes):
            off, op, args = nodes[i]
            i += 1
            if op in ('PushScope', 'PushScopeAddNamespace'):
                scopes.append(('ns',))
            elif op == 'AddNamespace' or op in ('SetConnectionId', 'CheckPeerType', 'BeginConditionalScope',
                                                'EndConditionalScope', 'GetResourcePropertyBag'):
                pass
            elif op == 'PopScope':
                if scopes: scopes.pop()
                if until == 'scope' and not scopes: return st
            elif op == 'PushScopeGetValue':
                scopes.append(('get', target(), args[0]))
            elif op in ('PushScopeCreateTypeBeginInit', 'CreateTypeBeginInit', 'PushScopeCreateTypeWithConstantBeginInit',
                        'CreateTypeWithConstantBeginInit', 'PushScopeCreateTypeWithTypeConvertedConstantBeginInit',
                        'CreateTypeWithTypeConvertedConstantBeginInit'):
                obj = Obj(args[0], format_constant(args[1]) if len(args) > 1 else None)
                objects.append(obj)
                if op.startswith('PushScope'): scopes.append(('obj',))
            elif op in ('EndInitPopScope', 'EndInitProvideValuePopScope'):
                obj = objects.pop() if objects else None
                if scopes: scopes.pop()
                st['pending'] = obj
                if not objects: st['root'] = obj
                if until == 'value' and len(objects) == st.get('base_depth', 0): return st
            elif op == 'SetValue' or op == 'SetValueFromMarkupExtension':
                put(args[0], st['pending'])
                if until == 'setter' and args[0] == 'Setter_Value': return st
            elif op == 'AddToCollection':
                add(st['pending'])
            elif op in ('AddToDictionary', 'AddToDictionaryWithKey'):
                key = args[0] if args else None
                add(st['pending'], key if key is not None else getattr(st['pending'], 'key', None))
            elif op in ('SetValueConstant', 'SetValueTypeConvertedConstant'):
                put(args[0], format_constant(args[1]))
                if until == 'setter' and args[0] == 'Setter_Value': return st
            elif op == 'SetValueTypeConvertedResolvedType':
                put(args[0], args[1].rpartition(':')[2].split('.')[-1] if '/' in args[1] else args[1].split('.')[-1])
            elif op == 'SetValueTypeConvertedResolvedProperty':
                put(args[0], prop_short(args[1]))
            elif op in ('SetValueFromThemeResource', 'SetValueFromStaticResource'):
                kind = 'ThemeResource' if op == 'SetValueFromThemeResource' else 'StaticResource'
                put(args[0], Markup('{%s %s}' % (kind, args[1])))
                if until == 'setter' and args[0] == 'Setter_Value': return st
            elif op == 'SetValueFromTemplateBinding':
                put(args[0], Markup('{TemplateBinding %s}' % prop_short(args[1])))
            elif op in ('ProvideThemeResourceValue', 'ProvideStaticResourceValue'):
                kind = 'ThemeResource' if op == 'ProvideThemeResourceValue' else 'StaticResource'
                st['pending'] = Markup('{%s %s}' % (kind, args[0]))
                if until == 'single': return st
            elif op == 'PushConstant':
                st['pending'] = format_constant(args[0])
                if until == 'single': return st
            elif op == 'SetName':
                if target() is not None: target().name = args[0]
            elif op == 'SetDeferredProperty':
                sub = int(args[1].split()[1])
                put(args[0], self.run(sub)['root'])
            elif op == 'SetCustomRuntimeData':
                sub = int(args[0].split()[1])
                summary = args[1]
                if summary[0] == 'Style':
                    self.style_setters(sub, summary[2], target())
                elif summary[0] == 'ResourceDictionary':
                    # each entry from its node offset in the sub-stream; an implicit style's key is its TargetType
                    owner = target()
                    if owner is not None:
                        for key, token, implicit in sorted(summary[1], key=lambda e: e[1]):
                            value = self.value_at(sub, token)
                            if isinstance(value, Obj): value.key = None if implicit else key
                            owner.items.append((None if implicit else key, value))
                elif summary[0] == 'VisualStateGroupCollection':
                    self.run(sub, 0, {'objects': [target()] if target() else [], 'scopes': [], 'pending': None, 'root': None})
                elif summary[0] == 'DeferredElement':
                    inner = self.run(sub)['root']
                    if inner is not None and target() is not None:
                        target().items.append((None, inner))
            else:
                sys.stderr.write('decompile: node %s not handled\n' % op)
        return st

    def value_at(self, sub, token):
        """the value whose nodes start at offset token of stream sub"""
        st = {'objects': [], 'scopes': [], 'pending': None, 'root': None, 'base_depth': 0}
        nodes = self.stream(sub)
        i = next(k for k, n in enumerate(nodes) if n[0] >= token)
        op = nodes[i][1]
        if op in ('ProvideThemeResourceValue', 'ProvideStaticResourceValue', 'PushConstant'):
            self.run(sub, token, st, until='single')
            return st['pending']
        self.run(sub, token, st, until='value')
        return st['pending']

    def style_setters(self, sub, setters, style):
        if style is None: return
        out = []
        for flags, prop, value in setters:
            if value is None: continue
            if value[0] == 'string': v = value[1]
            elif value[0] == 'constant': v = format_constant(value[1])
            else:
                setter = Obj('Setter')
                st = {'objects': [setter], 'scopes': [], 'pending': None, 'root': None, 'base_depth': 1}
                try:
                    self.run(sub, value[1], st, until='setter')
                except StopIteration:
                    pass
                v = setter.props.get('Setter_Value', st['pending'])
            out.append((prop, v))
        style.props['Style_Setters'] = [(None, ('Setter', p, v)) for p, v in out]


def prop_short(prop):
    """Control_Background -> Background; VisualStateManager_VisualStateGroups -> VisualStateManager.VisualStateGroups"""
    if prop is None: return '?'
    if '/' in prop: prop = prop.rpartition(':')[2]           # a non-built-in type's: uri:Owner.Name
    if '_' not in prop and '.' in prop: prop = prop.replace('.', '_', 1)
    owner, _, name = prop.rpartition('_')
    if not owner: return prop
    if name.startswith('Deleted') and '_' in owner:   # Control_UseSystemFocusVisuals_Deleted0
        owner, _, name = owner.rpartition('_')
    if owner in ATTACHED_OWNERS and prop not in ('Control_Background',) and owner != 'Control' or prop in ATTACHED_PROPS:
        return owner + '.' + name
    return name


def xaml_escape(s):
    return str(s).replace('&', '&amp;').replace('<', '&lt;').replace('"', '&quot;')


NS_PREFIX = {}   # namespace URI -> prefix, for types in namespaces other than the presentation one


def xml_tag(type_name):
    if type_name.startswith('x:'): return type_name
    uri, sep, name = type_name.rpartition(':')
    if sep and ('/' in uri or uri.startswith('using')):
        if uri == PRESENTATION: return name
        if uri == XAML: return 'x:' + name
        if uri not in NS_PREFIX: NS_PREFIX[uri] = 'ns%d' % (len(NS_PREFIX) + 1)
        return NS_PREFIX[uri] + ':' + name
    return type_name.split('.')[-1]


def write_xaml(value, out, indent=0, key=None, prop_owner=None):
    pad = '    ' * indent
    if isinstance(value, tuple) and value and value[0] == 'Setter':
        _, prop, v = value
        name = prop_short(prop) if prop else '?'
        if isinstance(v, Obj):
            out.append('%s<Setter Property="%s">' % (pad, name))
            out.append('%s    <Setter.Value>' % pad)
            write_xaml(v, out, indent + 2)
            out.append('%s    </Setter.Value>' % pad)
            out.append('%s</Setter>' % pad)
        else:
            out.append('%s<Setter Property="%s" Value="%s" />' % (pad, name, xaml_escape(v)))
        return
    if not isinstance(value, Obj):
        text = xaml_escape(value)
        keyattr = ' x:Key="%s"' % xaml_escape(key) if key is not None else ''
        m = re.fullmatch(r'\{(StaticResource|ThemeResource) (.*)\}', value.text) if isinstance(value, Markup) else None
        if m: out.append('%s<%s%s ResourceKey="%s" />' % (pad, m.group(1), keyattr, xaml_escape(m.group(2))))
        elif isinstance(value, Markup): out.append('%s<!-- %s%s -->' % (pad, keyattr, text))
        else: out.append('%s<x:String%s>%s</x:String>' % (pad, keyattr, text))
        return
    tag = xml_tag(value.type)
    attrs = []
    k = key if key is not None else value.key
    if k is not None: attrs.append('x:Key="%s"' % xaml_escape(k))
    if value.name: attrs.append('x:Name="%s"' % xaml_escape(value.name))
    children = []
    for prop, v in value.props.items():
        if isinstance(v, (str, Markup)) and not isinstance(v, list):
            attrs.append('%s="%s"' % (prop_short(prop), xaml_escape(v)))
        else:
            children.append((prop, v))
    head = '%s<%s%s' % (pad, tag, ''.join(' ' + a for a in attrs))
    if value.value is not None and not children and not value.items:
        out.append('%s>%s</%s>' % (head, xaml_escape(value.value), tag))
        return
    if not children and not value.items:
        out.append(head + ' />')
        return
    out.append(head + '>')
    if value.value is not None: out.append('%s    %s' % (pad, xaml_escape(value.value)))
    for prop, v in children:
        ptag = '%s.%s' % (tag, prop_short(prop)) if '.' not in prop_short(prop) else prop_short(prop)
        out.append('%s    <%s>' % (pad, ptag))
        if isinstance(v, list):
            for k2, item in v: write_xaml(item, out, indent + 2, k2)
        else:
            write_xaml(v, out, indent + 2)
        out.append('%s    </%s>' % (pad, ptag))
    for k2, item in value.items: write_xaml(item, out, indent + 1, k2)
    out.append('%s</%s>' % (pad, tag))


def decompile(path):
    """the XBF as an Obj tree"""
    return Decompiler(open(path, 'rb').read()).run(0)['root']


def decompile_text(path):
    data = open(path, 'rb').read()
    d = Decompiler(data)
    out = ['<!-- decompiled from %s by scripts/xbf.py -->' % os.path.basename(path)]
    spaces = {'': PRESENTATION, 'x': XAML}
    NS_PREFIX.clear()
    for _, op, args in d.stream(0):
        if op in ('AddNamespace', 'PushScopeAddNamespace'):
            spaces.setdefault(args[0], args[1])
            if args[0]: NS_PREFIX.setdefault(args[1], args[0])
    write_xaml(d.run(0)['root'], out)
    # the namespaces, on the root element
    for uri, prefix in NS_PREFIX.items(): spaces.setdefault(prefix, uri)
    decl = ''.join(' xmlns%s="%s"' % (':' + p if p else '', u) for p, u in spaces.items())
    out[1] = re.sub(r'^(\s*<[\w:.]+)', lambda m: m.group(1) + decl, out[1], count=1)
    return '\n'.join(out) + '\n'


def main():
    if len(sys.argv) >= 3 and sys.argv[1] == 'dump':
        dump(sys.argv[2])
    elif len(sys.argv) in (3, 4) and sys.argv[1] == 'decompile':
        text = decompile_text(sys.argv[2])
        if len(sys.argv) == 4: open(sys.argv[3], 'w').write(text)
        else: sys.stdout.write(text)
    elif len(sys.argv) == 4 and sys.argv[1] == 'compile':
        for cid, name, events in compile_xaml(sys.argv[2], sys.argv[3]):
            print('connection %d: name %s, events %s' % (cid, name, events))
    else:
        sys.exit(__doc__)


if __name__ == '__main__':
    main()
