#!/usr/bin/env python3
"""Generate dlls/windows.ui.xaml/generic_gen.c: factories for the Windows.UI.Xaml element classes the DLL has no
factory of its own for (Pivot, HyperlinkButton, NavigationView, MenuFlyoutItem, ...), from Windows metadata.

Usage: xaml-generic-gen.py WINDOWS.WINMD WINE_SOURCE_DIR > dlls/windows.ui.xaml/generic_gen.c

Each class gets the closest element the DLL has (a ContentControl, a Control, an ItemsControl, a ListView for
Selectors, a Panel, or a Control for other FrameworkElements) with the class's own name, so its other interfaces
come from statics_gen.c's tear-offs and an app can derive from it. Its composable factory interface gets a vtable
with the metadata's exact signatures: CreateInstance(outer, inner, value) makes one (value is its default interface,
as the caller uses it), other methods do nothing.
A class main.c already has a factory for is left out (it is looked for by name in main.c).
"""
import importlib.util, os, re, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location('bag_gen', os.path.join(HERE, 'winrt-bag-gen.py'))
bag_gen = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bag_gen)
attr_string, cid = bag_gen.attr_string, bag_gen.cid


# DependencyObject classes nothing else in the DLL makes (markup builds others as bags under their short names, and
# peer_gen.c makes the automation peers): made as a DependencyObject with their generated interfaces
DOBJECTS = {
    'Input.KeyboardAccelerator', 'Input.XamlUICommand', 'Input.StandardUICommand', 'Input.InputScope',
    'Input.InputScopeName', 'Controls.SwipeItem', 'Controls.SwipeItems', 'Controls.IconSource',
    'Controls.SymbolIconSource', 'Controls.FontIconSource', 'Controls.BitmapIconSource', 'Controls.PathIconSource',
    'Controls.RatingItemInfo', 'Controls.RatingItemFontInfo', 'Controls.RatingItemImageInfo', 'Controls.TreeViewNode',
    'Controls.NavigationViewTemplateSettings', 'Controls.TreeViewItemTemplateSettings',
    'Media.Imaging.RenderTargetBitmap', 'Media.Imaging.SoftwareBitmapSource', 'Media.Imaging.SvgImageSource',
    'Media.ThemeShadow', 'Media.PlaneProjection', 'Media.Matrix3DProjection', 'Media.Media3D.PerspectiveTransform3D',
    'Media.Media3D.CompositeTransform3D', 'Media.RevealBackgroundBrush', 'Media.RevealBorderBrush',
    'Media.XamlLight', 'Media.BitmapCache',
}

# option classes apps fill in and pass to a method (FlyoutBase.ShowAt, Frame.NavigateToType, FocusManager's
# FindNextElement, UIElement.StartBringIntoView): not DependencyObjects on Windows, but their properties are kept
# the same way
OPTIONS = {
    'Controls.Primitives.FlyoutShowOptions', 'Navigation.FrameNavigationOptions', 'Input.FindNextElementOptions',
    'BringIntoViewOptions',
}


def main():
    winmd, src = sys.argv[1], sys.argv[2]
    g = bag_gen.Gen(winmd, 'generic', [])
    w = g.w
    main_c = open(os.path.join(src, 'dlls', 'windows.ui.xaml', 'main.c')).read()
    # what the DLL's other sources implement (bags, arguments, animations...): a DependencyObject class is made here
    # only if none of them names it
    dll = os.path.join(src, 'dlls', 'windows.ui.xaml')
    others = ''.join(open(os.path.join(dll, f), errors='replace').read() for f in sorted(os.listdir(dll))
                     if f.endswith(('.c', '.h')) and f not in ('statics_gen.c', 'generic_gen.c', 'peer_gen.c'))

    def base(n):
        if n not in w.types: return None
        r = w.md.tables[0x02][w.types[n]]
        return w.typename_of(r[3]) if r[3][1] else None

    def chain(n):
        c, b = [], base(n)
        while b and b in w.types:
            c.append(b)
            b = base(b)
        return c

    rows, body = [], []
    for n, i in sorted(w.types.items()):
        if not n.startswith('Windows.UI.Xaml.') or w.kind(i) != 'runtimeclass': continue
        c = chain(n)
        plain = ('Windows.UI.Xaml.DependencyObject' in c and 'Windows.UI.Xaml.UIElement' not in c and
                 'Windows.UI.Xaml.Controls.Primitives.FlyoutBase' not in c and n != 'Windows.UI.Xaml.UIElement') or \
                n[len('Windows.UI.Xaml.'):] in OPTIONS
        if 'Windows.UI.Xaml.FrameworkElement' not in c and 'Windows.UI.Xaml.Controls.Primitives.FlyoutBase' not in c \
                and not plain:
            continue
        if ('RuntimeClass_' + n.replace('.', '_')) in main_c or ('L"%s"' % n) in main_c: continue
        if plain and n[len('Windows.UI.Xaml.'):] not in DOBJECTS | OPTIONS: continue
        if plain and (('RuntimeClass_' + n.replace('.', '_')) in others or ('L"%s"' % n) in others): continue
        if plain and not (w.attr((0x02, i + 1), 'ActivatableAttribute') or w.attr((0x02, i + 1), 'ComposableAttribute')):
            continue
        if plain: kind = 'GENERIC_DOBJECT'
        elif 'Windows.UI.Xaml.Controls.Primitives.FlyoutBase' in c: kind = 'GENERIC_FLYOUT'
        elif 'Windows.UI.Xaml.Controls.Primitives.Selector' in c: kind = 'GENERIC_SELECTOR'
        elif 'Windows.UI.Xaml.Controls.ItemsControl' in c: kind = 'GENERIC_ITEMS'
        elif 'Windows.UI.Xaml.Controls.ContentControl' in c: kind = 'GENERIC_CONTENT'
        elif 'Windows.UI.Xaml.Controls.Panel' in c: kind = 'GENERIC_PANEL'
        else: kind = 'GENERIC_CONTROL'
        activatable, factory = False, None
        for v in w.attr((0x02, i + 1), 'ActivatableAttribute'):
            try:
                f = attr_string(v, 2)[0]
                if f in w.types and w.kind(w.types[f]) == 'interface': continue
            except Exception:
                pass
            activatable = True
        for v in w.attr((0x02, i + 1), 'ComposableAttribute'):
            try:
                f = attr_string(v, 2)[0]
                if f in w.types and w.kind(w.types[f]) == 'interface': factory = f
            except Exception:
                pass
        key = cid(n)
        vt = 'NULL'
        if factory:
            fns = []
            for m in w.methods(w.types[factory]):
                params = ['void *iface']
                for a, t, f in m['args']:
                    if t.kind == 'byref': params.append('%s*%s' % (g.ctype(t.inner).rstrip() + ' ', a))
                    else: params.append('%s %s' % (g.ctype(t), a))
                ret = m['ret']
                params.append('%s*value' % (g.ctype(ret).rstrip() + ' '))
                fn = 'generic_%s_%s' % (n.rsplit('.', 1)[1], m['name'])
                names = [a for a, _, _ in m['args']]
                if len(m['args']) == 2 and m['args'][1][1].kind == 'byref':
                    call = '    return generic_create( &generic_classes[%d], %s, %s, (void **)value );\n' % (
                        len(rows), names[0], names[1])
                else:
                    call = ('    FIXME( "%s.%s is not implemented.\\n" );\n    *value = NULL;\n    return E_NOTIMPL;\n' %
                            (factory.rsplit('.', 1)[1], m['name']))
                body.append('static HRESULT WINAPI %s( %s )\n{\n%s}\n\n' % (fn, ', '.join(params), call))
                fns.append(fn)
            vt = 'generic_vtbl_%s' % key
            body.append('/* implements %s */\nstatic const void *const %s[] =\n{\n    GENERIC_HEAD,\n%s};\n\n' % (
                factory, vt, ''.join('    %s,\n' % f for f in fns)))
            iid = g.iid_of(bag_gen.Type('named', factory))
        default = 'NULL'
        for iface, ii in w.ifaces[i]:
            t = w.typespec(iface)
            if w.attr(ii, 'DefaultAttribute') and t.kind == 'named' and t.name in w.types:
                default = '&' + g.iid_of(bag_gen.Type('named', t.name))
        rows.append('    { L"%s", %s, %s, %s, %s, %s },\n' % (
            n, kind, '&' + g.iid_of(bag_gen.Type('named', factory)) if factory else 'NULL', vt,
            'TRUE' if activatable else 'FALSE', default))
    out = ['/* Generated by scripts/xaml-generic-gen.py from Windows metadata: do not edit, run the script again. */\n\n'
           '#include "private.h"\n\n']
    if any('FIXME' in b for b in body): out.append('WINE_DEFAULT_DEBUG_CHANNEL(xaml);\n\n')
    for s in sorted(g.structs):
        size, align = map(int, re.match(r'bag_struct(\d+)_(\d+)', s).groups())
        elem = {1: 'BYTE', 2: 'UINT16', 4: 'UINT32', 8: 'UINT64'}[align]
        out.append('typedef struct { %s v[%d]; } %s;\n' % (elem, size // align, s))
    for name, gd in sorted(g.guids.items()):
        a = uuid.UUID(gd)
        out.append('static const GUID %s = {0x%08x,0x%04x,0x%04x,{%s}};\n' % (
            name, a.fields[0], a.fields[1], a.fields[2], ','.join('0x%02x' % x for x in a.bytes[8:])))
    out.append('\nconst struct generic_class generic_classes[%d];\n\n' % len(rows))
    out += body
    out.append('const struct generic_class generic_classes[%d] =\n{\n%s};\n' % (len(rows), ''.join(rows)))
    out.append('const UINT32 generic_class_count = ARRAY_SIZE(generic_classes);\n')
    sys.stdout.write(''.join(out))


if __name__ == '__main__':
    if len(sys.argv) != 3: sys.exit(__doc__)
    main()
