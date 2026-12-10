#!/usr/bin/env python3
"""Generate dlls/windows.ui.xaml/args_gen.c: event argument classes of Windows.UI.Xaml, as property bags.

Usage: xaml-args-gen.py WINDOWS.WINMD > dlls/windows.ui.xaml/args_gen.c

The event args XAML raises (HoldingRoutedEventArgs, GettingFocusEventArgs, BringIntoViewRequestedEventArgs, ...) are
mostly properties: the code raising an event sets them by name (args.c: args_new, args_set, ...), handlers read and set
them through the class's interfaces, and the code reads back what they set (Handled, Cancel, NewFocusedElement, ...).
Every interface of a class and of its base classes (IRoutedEventArgs) is on the object, with the IIDs and vtable order of
the metadata. A getter of an object of one of these classes makes it on first use (TranslationBehavior, DragUIOverride);
the few other methods are args.c's (GetPosition, TryGetPosition, Complete, TryCancel, TrySetNewFocusedElement,
GetDeferral), and methods returning nothing do nothing.
"""
import os, re, struct, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from winmd2idl import Metadata, WinRT, attr_string  # noqa: E402

CLASSES = '''
Input.HoldingRoutedEventArgs Input.ManipulationStartingRoutedEventArgs Input.ManipulationStartedRoutedEventArgs
Input.ManipulationDeltaRoutedEventArgs Input.ManipulationInertiaStartingRoutedEventArgs
Input.ManipulationCompletedRoutedEventArgs Input.InertiaTranslationBehavior Input.InertiaRotationBehavior
Input.InertiaExpansionBehavior Input.ContextRequestedEventArgs Input.AccessKeyDisplayRequestedEventArgs
Input.AccessKeyDisplayDismissedEventArgs Input.AccessKeyInvokedEventArgs Input.GettingFocusEventArgs
Input.LosingFocusEventArgs Input.NoFocusCandidateFoundEventArgs Input.CharacterReceivedRoutedEventArgs
Input.ProcessKeyboardAcceleratorEventArgs BringIntoViewRequestedEventArgs DragEventArgs DragStartingEventArgs
DropCompletedEventArgs DragUI DragUIOverride RoutedEventArgs Input.KeyboardAcceleratorInvokedEventArgs
DataContextChangedEventArgs Controls.Primitives.DragStartedEventArgs Controls.Primitives.DragDeltaEventArgs
Controls.Primitives.DragCompletedEventArgs EffectiveViewportChangedEventArgs
Controls.AnchorRequestedEventArgs Input.ExecuteRequestedEventArgs Input.CanExecuteRequestedEventArgs
'''.split()
NS = 'Windows.UI.Xaml.'

PRIM = {'boolean': ('boolean', 1), 'WCHAR': ('WCHAR', 2), 'INT8': ('INT8', 1), 'BYTE': ('BYTE', 1),
        'INT16': ('INT16', 2), 'UINT16': ('UINT16', 2), 'INT32': ('INT32', 4), 'UINT32': ('UINT32', 4),
        'INT64': ('INT64', 8), 'UINT64': ('UINT64', 8), 'FLOAT': ('FLOAT', 4), 'DOUBLE': ('DOUBLE', 8),
        'GUID': ('GUID', 16), 'HRESULT': ('HRESULT', 4)}
HAND = {  # methods args.c implements: name -> (C function, C parameters after iface)
    'GetPosition': 'args_get_position',
    'TryGetPosition': 'args_try_get_position',
    'Complete': 'args_complete',
    'TryCancel': 'args_try_cancel',
    'TrySetNewFocusedElement': 'args_try_set_new_focused_element',
    'GetDeferral': 'args_get_deferral',
}


def cid(name):
    return re.sub(r'\W', '_', name[len(NS):] if name.startswith(NS) else name.replace('Windows.', ''))


class Gen:
    def __init__(self, path):
        self.w = WinRT(Metadata(path))
        self.classes = [NS + c for c in CLASSES]

    def kind(self, t):
        if t.kind == 'prim': return 'string' if t.name == 'HSTRING' else 'object' if t.name == 'IInspectable' else 'prim'
        if t.kind == 'generic': return 'object'
        if t.kind == 'byref': return 'byref'
        if t.kind != 'named': return 'other'
        n = t.name
        if n not in self.w.types: return 'object'
        k = self.w.kind(self.w.types[n])
        return {'enum': 'enum', 'struct': 'struct', 'runtimeclass': 'object', 'interface': 'object',
                'delegate': 'object'}.get(k, 'other')

    def layout(self, t):
        """(size, alignment) of a value type"""
        k = self.kind(t)
        if k == 'prim': return PRIM[t.name][1], min(PRIM[t.name][1], 8) if t.name != 'GUID' else 4
        if k == 'enum': return 4, 4
        if k == 'string' or k == 'object': return 8, 8
        if k == 'struct':
            size, align = 0, 1
            for flags, name, ft, _ in self.w.fields(self.w.types[t.name]):
                if flags & 0x10: continue   # static
                s, a = self.layout(ft)
                size = (size + a - 1) // a * a + s
                align = max(align, a)
            return (size + align - 1) // align * align, align
        raise ValueError(t.name)

    def ctype(self, t):
        k = self.kind(t)
        if k == 'prim': return PRIM[t.name][0]
        if k == 'enum': return 'INT32'
        if k == 'string': return 'HSTRING'
        if k == 'object': return 'IInspectable *'
        if k == 'struct':
            size, align = self.layout(t)
            return 'args_struct%d_%d' % (size, align)
        raise ValueError(t.kind)

    def class_ifaces(self, n):
        """the interfaces of a class and of its base classes, the class's default first"""
        out = []
        while n and n in self.w.types:
            i = self.w.types[n]
            ifs = self.w.ifaces[i]
            first = [ifc for ifc, ii in ifs if self.w.attr(ii, 'DefaultAttribute')]
            for ifc in first + [ifc for ifc, ii in ifs if ifc not in first]:
                t = self.w.typespec(ifc)
                if t.kind == 'named' and t.name not in out: out.append(t.name)
            r = self.w.md.tables[0x02][i]
            n = self.w.typename_of(r[3]) if r[3][1] else None
        return out

    def emit(self):
        out, tables, structs, entries = [], [], set(), []
        guids = {}
        for n in self.classes:
            c = cid(n)
            ifaces = self.class_ifaces(n)
            slots = []   # (name, kind, size, auto class)
            for iface in ifaces:
                for m in self.w.methods(self.w.types[iface]):
                    if m['name'].startswith('get_') and not m['args']:
                        p = m['name'][4:]
                        if p in [s[0] for s in slots]: continue
                        k = self.kind(m['ret'])
                        size = self.layout(m['ret'])[0] if k in ('prim', 'enum', 'struct') else 0
                        auto = 'NULL'
                        if k == 'object' and m['ret'].kind == 'named' and m['ret'].name in self.classes:
                            auto = '&args_class_%s' % cid(m['ret'].name)
                        slots.append((p, k, size, auto))
                    elif m['name'] in ('GetPosition', 'TryGetPosition') and 'Position' not in [s[0] for s in slots]:
                        slots.append(('Position', 'prim', 8, 'NULL'))
            for extra in ('HasPosition', 'Completed'):
                slots.append((extra, 'prim', 1, 'NULL'))
            names = [s[0] for s in slots]
            vtbls = []
            for iface in ifaces:
                ic = cid(iface)
                guids['IID_args_' + ic] = self.w.guid(self.w.types[iface])
                fns = []
                for m in self.w.methods(self.w.types[iface]):
                    fname = m['name']
                    if 'OverloadAttribute' in m['attrs']: fname = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
                    fn = 'args_%s_%s_%s' % (c, ic.split('_')[-1], fname)
                    params = ['void *iface']
                    for a, t, f in m['args']:
                        if t.kind == 'byref': params.append('%s*%s' % (self.ctype(t.inner).rstrip() + ' ', a))
                        else: params.append('%s %s' % (self.ctype(t), a))
                    ret = m['ret']
                    void = ret.kind == 'prim' and ret.name == 'void'
                    if not void: params.append('%s*value' % (self.ctype(ret).rstrip() + ' '))
                    for p in params:
                        mm = re.match(r'(args_struct\d+_\d+)', p)
                        if mm: structs.add(mm.group(1))
                    rt = self.ctype(ret) if not void else None
                    if rt and rt.startswith('args_struct'): structs.add(rt)
                    body = '    TRACE( "iface %p.\\n", iface );\n'
                    name = m['name']
                    if name.startswith('get_') and not m['args'] and name[4:] in names:
                        i = names.index(name[4:])
                        k = slots[i][1]
                        if k == 'string': body += '    return args_get_string( iface, %d, value );\n' % i
                        elif k == 'object': body += '    return args_get_object( iface, %d, value );\n' % i
                        else: body += '    return args_get_value( iface, %d, value, sizeof(*value) );\n' % i
                    elif name.startswith('put_') and len(m['args']) == 1 and name[4:] in names:
                        i = names.index(name[4:])
                        k = slots[i][1]
                        a = m['args'][0][0]
                        if k == 'string': body += '    return args_put_string( iface, %d, %s );\n' % (i, a)
                        elif k == 'object': body += '    return args_put_object( iface, %d, %s );\n' % (i, a)
                        else: body += '    return args_put_value( iface, %d, &%s, sizeof(%s) );\n' % (i, a, a)
                    elif name in HAND:
                        body += '    return %s( %s );\n' % (HAND[name], ', '.join(p.split()[-1].lstrip('*') for p in params))
                    elif void:
                        body += '    return S_OK;\n'
                    else:
                        body = '    FIXME( "iface %%p: %s not implemented.\\n", iface );\n    return E_NOTIMPL;\n' % name
                    out.append('static HRESULT WINAPI %s( %s )\n{\n%s}\n' % (fn, ', '.join(params), body))
                    fns.append(fn)
                vt = 'args_vtbl_%s_%s' % (c, ic)
                out.append('/* implements %s */\nstatic const void *const %s[] =\n{\n    ARGS_HEAD,\n%s};\n\n' % (
                    iface, vt, ''.join('    %s,\n' % f for f in fns)))
                vtbls.append((ic, vt))
            tables.append(
                'static const GUID *const args_iids_%s[] = { %s };\n' % (c, ', '.join('&IID_args_' + ic for ic, _ in vtbls)) +
                'static const void *const *const args_vtbls_%s[] = { %s };\n' % (c, ', '.join(v for _, v in vtbls)) +
                'static const WCHAR *const args_names_%s[] = { %s };\n' % (c, ', '.join('L"%s"' % s[0] for s in slots)) +
                'static const BYTE args_kinds_%s[] = { %s };\n' % (c, ', '.join(
                    {'string': 'ARG_STRING', 'object': 'ARG_OBJECT'}.get(s[1], 'ARG_VALUE') for s in slots)) +
                'static const struct args_class *const args_autos_%s[] = { %s };\n' % (c, ', '.join(s[3] for s in slots)) +
                'const struct args_class args_class_%s = { L"%s", %d, args_iids_%s, args_vtbls_%s, %d, args_names_%s, '
                'args_kinds_%s, args_autos_%s };\n\n' % (c, n, len(vtbls), c, c, len(slots), c, c, c))
            entries.append('    &args_class_%s,\n' % c)
        head = ['/* Generated by scripts/xaml-args-gen.py from Windows metadata: do not edit, run the script again. */\n\n'
                '#include "private.h"\n#include "args.h"\n\nWINE_DEFAULT_DEBUG_CHANNEL(xaml);\n\n']
        for s in sorted(structs):
            size, align = map(int, re.match(r'args_struct(\d+)_(\d+)', s).groups())
            elem = {1: 'BYTE', 2: 'UINT16', 4: 'UINT32', 8: 'UINT64'}[align]
            head.append('typedef struct { %s v[%d]; } %s;\n' % (elem, size // align, s))
        head.append('\n')
        for n, g in sorted(guids.items()):
            a = __import__('uuid').UUID(g)
            head.append('static const GUID %s = {0x%08x,0x%04x,0x%04x,{%s}};\n' % (
                n, a.fields[0], a.fields[1], a.fields[2], ','.join('0x%02x' % x for x in a.bytes[8:])))
        head.append('\n')
        head += ['const struct args_class args_class_%s;\n' % cid(n) for n in self.classes] + ['\n']
        return ''.join(head + out + tables) + 'const struct args_class *const args_classes[] =\n{\n%s    NULL\n};\n' % ''.join(entries)


if __name__ == '__main__':
    sys.stdout.write(Gen(sys.argv[1]).emit())
