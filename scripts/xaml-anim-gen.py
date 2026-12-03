#!/usr/bin/env python3
"""Generate dlls/windows.ui.xaml/anim_gen.c: the interfaces of the Windows.UI.Xaml.Media.Animation classes that XAML
keeps as markup property bags (storyboards, animations, key frames, easing functions, key splines), from metadata.

Usage: xaml-anim-gen.py WINDOWS.WINMD > dlls/windows.ui.xaml/anim_gen.c

The markup engine (xbf.c) keeps these objects as bags of named values, and the storyboard player (animation.c) reads
them back by name. This gives the same bags every interface of their class, with the IIDs and vtable order of the
metadata, so an app can make them in code (new Storyboard(), new DoubleAnimation { To = 1 }) and read or change the
ones markup made: a property's getter and setter read and write the bag's value of that name (anim.c converts it,
durations and key times as text the player parses), collection properties (Children, KeyFrames) are vectors, events
are kept (Completed is raised when the storyboard completes), and other methods do nothing.
"""
import importlib.util, os, sys, uuid

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location('bag_gen', os.path.join(HERE, 'winrt-bag-gen.py'))
bag_gen = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bag_gen)
Type, cid = bag_gen.Type, bag_gen.cid

NS = 'Windows.UI.Xaml.Media.Animation.'
BASES = ('Timeline', 'DoubleKeyFrame', 'ColorKeyFrame', 'PointKeyFrame', 'ObjectKeyFrame', 'EasingFunctionBase')
STRUCTS = {'Windows.Foundation.TimeSpan': 'TIMESPAN', NS + 'KeyTime': 'TIMESPAN', 'Windows.UI.Xaml.Duration': 'DURATION',
           NS + 'RepeatBehavior': 'REPEAT', 'Windows.UI.Color': 'COLOR', 'Windows.Foundation.Point': 'POINT'}
PRIMS = {'boolean': 'BOOL', 'DOUBLE': 'DOUBLE', 'FLOAT': 'FLOAT', 'INT32': 'INT', 'UINT32': 'INT'}
HAND = {'IEasingFunctionBase.Ease': 'anim_ease'}


class Gen(bag_gen.Gen):
    def __init__(self, path):
        super().__init__(path, 'anim', [])
        w = self.w
        for n, i in sorted(w.types.items()):
            if not n.startswith(NS) or '.' in n[len(NS):] or w.kind(i) != 'runtimeclass': continue
            if not w.attr((0x02, i + 1), 'ActivatableAttribute'): continue
            if n.endswith('ThemeTransition') or n.endswith('NavigationTransitionInfo'): continue
            chain, b = [], n
            while b in w.types:
                r = w.md.tables[0x02][w.types[b]]
                b = w.typename_of(r[3]) if r[3][1] else None
                if b: chain.append(b)
            if any(NS + base in chain for base in BASES) or n == NS + 'KeySpline': self.classes.append(n)
        self.vectors = {}

    def is_vector(self, t):
        if t.kind == 'generic': return t.name == 'Windows.Foundation.Collections.IVector`1' and t
        if t.kind == 'named' and t.name in self.w.types and self.w.kind(self.w.types[t.name]) == 'runtimeclass':
            d = self.default_iface(self.w.types[t.name])
            return d is not None and d.kind == 'generic' and d.name == 'Windows.Foundation.Collections.IVector`1' and d
        return False

    def vector_iids(self, t):
        """a struct vector_iids for a collection property's type"""
        v = self.is_vector(t)
        elem = v.args[0]
        key = cid(elem.name)
        if key in self.vectors: return self.vectors[key][0]
        name = 'anim_vector_%s' % key
        iids = [self.iid_of(Type('generic', 'Windows.Foundation.Collections.%s`1' % c, [elem]))
                for c in ('IVector', 'IVectorView', 'IIterable', 'IIterator')]
        eiid = self.iid_of(self.default_iface(self.w.types[elem.name]) if self.w.kind(self.w.types[elem.name]) == 'runtimeclass'
                           else elem)
        cls = 'L"%s"' % t.name if t.kind == 'named' else 'NULL'
        self.vectors[key] = (name, 'static const struct vector_iids %s = { %s, %s };\n' % (
            name, ', '.join('&' + i for i in iids + [eiid]), cls))
        return name

    def akind(self, t):
        k = self.kind(t)
        if k == 'prim': return PRIMS.get(t.name)
        if k == 'enum': return 'INT'
        if k == 'string': return 'STRING'
        if k == 'struct': return STRUCTS.get(t.name)
        if t.kind == 'generic' and t.name == 'Windows.Foundation.IReference`1':
            inner = self.akind(t.args[0])
            return inner in ('DOUBLE', 'TIMESPAN', 'COLOR', 'POINT') and 'REF_' + inner
        return 'OBJECT'

    def method(self, fn, m, slots, target=None, iface_name=None):
        params = ['void *iface']
        for a, t, f in m['args']:
            a = a if a != 'value' or m['name'].startswith('put_') else 'value_in'
            if t.kind == 'byref': params.append('%s*%s' % (self.ctype(t.inner).rstrip() + ' ', a))
            elif t.kind == 'array': params.append('UINT32 %s_count, %s*%s' % (a, self.ctype(t.inner).rstrip() + ' ', a))
            else: params.append('%s %s' % (self.ctype(t), a))
        ret = m['ret']
        rk = self.kind(ret)
        if rk == 'array': params.append('UINT32 *value_count, %s**value' % (self.ctype(ret.inner).rstrip() + ' '))
        elif rk != 'void': params.append('%s*value' % (self.ctype(ret).rstrip() + ' '))
        args = [p.split()[-1].lstrip('*') for p in params[1:]]
        name = m['name']
        hand = HAND.get('%s.%s' % (iface_name.rsplit('.', 1)[-1], name))
        body, decls = [], []
        if hand:
            decls.append('extern HRESULT %s( %s );' % (hand, ', '.join(params)))
            body.append('return %s( %s );' % (hand, ', '.join(['iface'] + args)))
        elif name.startswith('get_') and not m['args'] and self.is_vector(ret):
            body.append('return anim_get_vector( iface, L"%s", &%s, (void **)value );' % (name[4:], self.vector_iids(ret)))
        elif name.startswith('get_') and not m['args'] and self.akind(ret):
            body.append('return anim_get( iface, L"%s", ANIM_%s, value );' % (name[4:], self.akind(ret)))
        elif name.startswith('put_') and len(m['args']) == 1 and self.akind(m['args'][0][1]):
            body.append('return anim_put( iface, L"%s", ANIM_%s, &%s );' % (name[4:], self.akind(m['args'][0][1]), args[0]))
        elif name.startswith('add_') and len(m['args']) == 1:
            body.append('return anim_add_event( iface, L"%s", (IUnknown *)%s, value );' % (name[4:], args[0]))
        elif name.startswith('remove_') and len(m['args']) == 1:
            body.append('return anim_remove_event( iface, L"%s", %s );' % (name[7:], args[0]))
        else:
            body.append('FIXME( "iface %p stub!\\n", iface );')
            if rk == 'array': body += ['*value_count = 0;', '*value = NULL;']
            elif rk != 'void': body.append('memset( value, 0, sizeof(*value) );')
            body.append('return S_OK;')
        return 'static HRESULT WINAPI %s( %s )\n{\n%s    TRACE( "iface %%p.\\n", iface );\n%s}\n' % (
            fn, ', '.join(params), ''.join('    %s\n' % d for d in decls), ''.join('    %s\n' % b for b in body))

    def emit(self):
        body, entries = [], []
        for n in self.classes:
            key = cid(n)
            vt = []
            for t in self.class_ifaces(n):
                fns = []
                for m in self.methods_of(t):
                    mname = m['name']
                    if 'OverloadAttribute' in m['attrs']: mname = bag_gen.attr_string(m['attrs']['OverloadAttribute'], 2)[0]
                    fn = 'anim_%s_%s_%s' % (n.rsplit('.', 1)[1], t.name.rsplit('.', 1)[1], mname)
                    body.append(self.method(fn, m, [], None, t.name))
                    fns.append(fn)
                v = 'anim_vtbl_%s_%s' % (n.rsplit('.', 1)[1], t.name.rsplit('.', 1)[1])
                body.append('/* implements %s */\nstatic const void *const %s[] =\n{\n    ANIM_HEAD,\n%s};\n\n' % (
                    t.name, v, ''.join('    %s,\n' % f for f in fns)))
                vt.append((self.iid_of(t), v))
            body.append('static const GUID *const anim_iids_%s[] = { %s };\n' % (key, ', '.join('&' + i for i, _ in vt)))
            body.append('static const void *const *const anim_vtbls_%s[] = { %s };\n\n' % (key, ', '.join(v for _, v in vt)))
            entries.append('    { L"%s", %d, anim_iids_%s, anim_vtbls_%s },\n' % (n, len(vt), key, key))
        head = ['/* Generated by scripts/xaml-anim-gen.py from Windows metadata: do not edit, run the script again. */\n\n'
                '#include "private.h"\n#include "wine/debug.h"\n\nWINE_DEFAULT_DEBUG_CHANNEL(xaml);\n\n']
        for s in sorted(self.structs):
            import re
            size, align = map(int, re.match(r'bag_struct(\d+)_(\d+)', s).groups())
            elem = {1: 'BYTE', 2: 'UINT16', 4: 'UINT32', 8: 'UINT64'}[align]
            head.append('typedef struct { %s v[%d]; } %s;\n' % (elem, size // align, s))
        head.append('\n')
        for n, g in sorted(self.guids.items()):
            a = uuid.UUID(g)
            head.append('static const GUID %s = {0x%08x,0x%04x,0x%04x,{%s}};\n' % (
                n, a.fields[0], a.fields[1], a.fields[2], ','.join('0x%02x' % x for x in a.bytes[8:])))
        head.append('\n')
        head += [v for _, v in sorted(self.vectors.values())]
        head.append('\n')
        out = ''.join(head) + ''.join(body)
        out += 'const struct anim_class anim_classes[] =\n{\n%s};\n' % ''.join(entries)
        out += 'const UINT32 anim_class_count = ARRAY_SIZE(anim_classes);\n\n'
        out += 'const struct vector_iids *const anim_vectors[] =\n{\n%s};\n' % ''.join(
            '    &%s,\n' % n for n, _ in sorted(self.vectors.values()))
        out += 'const UINT32 anim_vector_count = ARRAY_SIZE(anim_vectors);\n'
        out += 'const struct vector_iids *const anim_children_iids = &anim_vector_%s;\n' % cid(NS + 'Timeline')
        return out


if __name__ == '__main__':
    if len(sys.argv) != 2: sys.exit(__doc__)
    sys.stdout.write(Gen(sys.argv[1]).emit())
