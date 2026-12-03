#!/usr/bin/env python3
"""Generate dlls/windows.ui/composition_gen.c: Windows.UI.Composition classes that hold properties, from Windows metadata.

Usage: composition-gen.py WINDOWS.WINMD WINE_SOURCE_DIR > dlls/windows.ui/composition_gen.c

The Compositor makes these objects (gradient, nine-grid, mask and backdrop brushes, clips, drop shadows, lights,
geometries, shapes, view boxes); each keeps what the app puts in its properties and gives it back, starting from the
defaults Windows documents. animation.c includes the output, which builds on its composition object (struct cobj):
gen_create_<Class>( compositor, &object ) makes one. A collection property (ColorStops, Shapes, StrokeDashArray) is a
vector the object owns. Methods that aren't properties come from animation.c, named gen_custom_<Interface>_<Method>.
"""
import importlib.util, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location('xgen', os.path.join(HERE, 'xaml-statics-gen.py'))
xgen = importlib.util.module_from_spec(spec)
spec.loader.exec_module(xgen)
spec = importlib.util.spec_from_file_location('ogen', os.path.join(HERE, 'winrt-objects-gen.py'))
ogen = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ogen)

NS = 'Windows.UI.Composition.'
CLASSES = [
    'CompositionLinearGradientBrush', 'CompositionRadialGradientBrush', 'CompositionColorGradientStop',
    'CompositionNineGridBrush', 'CompositionMaskBrush', 'CompositionBackdropBrush', 'InsetClip', 'RectangleClip',
    'DropShadow', 'AmbientLight', 'DistantLight', 'PointLight', 'SpotLight', 'CompositionEllipseGeometry',
    'CompositionRectangleGeometry', 'CompositionRoundedRectangleGeometry', 'CompositionLineGeometry',
    'CompositionPathGeometry', 'CompositionViewBox', 'CompositionSpriteShape', 'CompositionContainerShape',
    'CompositionGeometricClip',
]
# the interfaces every composition object has from animation.c
SHARED = {'ICompositionObject', 'ICompositionObject2', 'ICompositionObject3', 'ICompositionObject4',
          'ICompositionObject5', 'IAnimationObject', 'IClosable'}
# defaults that aren't zero: property -> (C type, initializer)
DEFAULTS = {
    'Opacity': ('FLOAT', '1.0f'), 'Intensity': ('FLOAT', '1.0f'), 'BlurRadius': ('FLOAT', '9.0f'),
    'InnerConeIntensity': ('FLOAT', '1.0f'), 'OuterConeIntensity': ('FLOAT', '1.0f'),
    'ConstantAttenuation': ('FLOAT', '1.0f'), 'TrimEnd': ('FLOAT', '1.0f'), 'StrokeThickness': ('FLOAT', '1.0f'),
    'StrokeMiterLimit': ('FLOAT', '1.0f'), 'InnerConeAngleInDegrees': ('FLOAT', '45.0f'),
    'OuterConeAngleInDegrees': ('FLOAT', '90.0f'), 'InnerConeAngle': ('FLOAT', '0.7853982f'),
    'OuterConeAngle': ('FLOAT', '1.5707964f'), 'IsCenterHollow': ('boolean', 'FALSE'),
    'LeftInsetScale': ('FLOAT', '1.0f'), 'TopInsetScale': ('FLOAT', '1.0f'), 'RightInsetScale': ('FLOAT', '1.0f'),
    'BottomInsetScale': ('FLOAT', '1.0f'), 'IsEnabled': ('boolean', 'TRUE'), 'MaxDistance': ('FLOAT', '3.4e38f'),
}
# classes whose methods reach properties by name: the table animation.c uses
PROP_TABLES = {'CompositionNineGridBrush': 'nine_grid_props'}
DEFAULT_STRUCTS = {
    'Scale': ['1.0f', '1.0f', '1.0f'], 'Direction': ['0.0f', '0.0f', '-1.0f'], 'EllipseRadius': ['0.5f', '0.5f'],
    'EndPoint': ['1.0f', '0.0f'], 'Color': ['255', '255', '255', '255'],
}


class CompGen(ogen.ObjGen):
    def class_ifaces(self, name):
        out, seen = [], set()
        while name and name.startswith(NS):
            idx = self.w.types[name]
            for iface, ii in self.w.ifaces[idx]:
                t = self.w.typespec(iface)
                if t.kind != 'named' or t.name not in self.w.types: continue
                short = t.name.rsplit('.', 1)[1]
                if short in SHARED or t.name in seen: continue
                seen.add(t.name)
                out.append(t.name)
            ext = self.w.md.tables[0x02][idx][3]
            name = self.w.typename_of(ext) if ext[1] else None
            if name == NS + 'CompositionObject': break
        return out

    def collection_iid(self, t):
        """For a read-only collection property: the C name of its IVector<object> IID, 'UNORDERED', or None."""
        if t.kind == 'generic': d = t
        elif t.kind == 'named' and self.kind_of(t.name) == 'runtimeclass':
            if t.name == NS + 'VisualUnorderedCollection': return 'UNORDERED'
            d = None
            for iface, ii in self.w.ifaces[self.w.types[t.name]]:
                x = self.w.typespec(iface)
                if x.kind == 'generic' and x.name.startswith('Windows.Foundation.Collections.IVector`'): d = x
            if d is None: return None
        else: return None
        if d.kind != 'generic' or not d.name.startswith('Windows.Foundation.Collections.IVector`'): return None
        if self.prop_kind(d.args[0]) != 'OBJ': return None
        name = 'gen_PIID_' + d.args[0].name.rsplit('.', 1)[-1]
        self.guids[name] = self.piid(d)
        return name

    def run_classes(self):
        bodies, tables, creators, protos = [], [], [], []
        for cls in CLASSES:
            full = NS + cls
            if full not in self.w.types: continue
            props = {}   # name -> (index, kind, ctype)
            iface_entries = []
            defaults = []
            for iname in self.class_ifaces(full):
                short = iname.rsplit('.', 1)[1]
                ms = self.w.methods(self.w.types[iname])
                fns = []
                for m in ms:
                    if 'OverloadAttribute' in m['attrs']: m = dict( m, name=xgen.attr_string( m['attrs']['OverloadAttribute'], 2 )[0] )
                    fn = 'gen_%s_%s_%s' % (cls, short, m['name'])
                    fns.append(fn)
                    params = ''.join(', ' + p for p in self.params(m))
                    sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, params)
                    mm = re.match(r'^(get|put)_(\w+)$', m['name'])
                    if not mm or not (m['flags'] & 0x0800):
                        custom = 'gen_custom_%s_%s' % (short, m['name'])
                        args = ''.join(', ' + p.split()[-1].lstrip('*') for p in self.params(m))
                        protos.append('static HRESULT gen_custom_%s_%s( struct pobj *obj%s );' % (short, m['name'], params))
                        bodies.append('%s\n{\n    return %s( POBJ( iface )%s );\n}\n' % (sig, custom, args))
                        continue
                    op, prop = mm.groups()
                    t = m['ret'] if op == 'get' else m['args'][0][1]
                    vec = self.collection_iid(t) if op == 'get' else None
                    if vec: kind = 'VEC' if vec != 'UNORDERED' else 'UNO'
                    elif t.kind == 'generic': kind = None
                    else: kind = self.prop_kind(t)
                    if kind is None:
                        bodies.append('%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig)
                        continue
                    if prop not in props: props[prop] = (len(props), kind, self.ctype(t), t)
                    i, pkind, ct, _ = props[prop]
                    if pkind != kind or (kind == 'VAL' and ct != self.ctype(t)):
                        bodies.append('%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig)
                        continue
                    if kind == 'VAL': bodies.append('PH_%s_VAL( %s, %d, %s )\n' % (op.upper(), fn, i, ct))
                    elif kind == 'VEC': bodies.append('PH_GET_VEC( %s, %d, &%s )\n' % (fn, i, vec))
                    elif kind == 'UNO': bodies.append('PH_GET_UNORDERED( %s, %d )\n' % (fn, i))
                    else: bodies.append('PH_%s_%s( %s, %d )\n' % (op.upper(), kind, fn, i))
                cguid = 'gen_IID_' + iname.replace('.', '_')
                self.guids[cguid] = self.w.guid(self.w.types[iname])
                tables.append('/* implements %s */\nstatic const void *const gen_%s_%s_vtbl[] =\n{\n    GEN_HEAD,\n%s\n};\n' % (
                    iname, cls, short, ''.join('    %s,\n' % f for f in fns)))
                iface_entries.append((cguid, 'gen_%s_%s_vtbl' % (cls, short)))
            for prop, (i, kind, ct, t) in props.items():
                if kind == 'VAL' and prop in DEFAULTS and DEFAULTS[prop][0] == ct:
                    defaults.append('    { %s v = %s; memcpy( obj->values[%d].bytes, &v, sizeof(v) ); }\n' % (ct, DEFAULTS[prop][1], i))
                elif kind == 'VAL' and prop in DEFAULTS_STRUCTS_OK(self, prop, t):
                    vals = DEFAULT_STRUCTS[prop]
                    defaults.append('    { %s v = { %s }; memcpy( obj->values[%d].bytes, &v, sizeof(v) ); }\n' % (ct, ', '.join(vals), i, ))
            if cls in PROP_TABLES:
                creators.append('static const struct { const char *name; UINT32 index; } %s[] =\n{\n%s};\n\n' % (
                    PROP_TABLES[cls], ''.join('    { "%s", %d },\n' % (n, i) for n, (i, k, c, t) in props.items() if k == 'VAL')))
            kinds = ', '.join({'VAL': 'PH_VAL', 'STR': 'PH_STR', 'OBJ': 'PH_OBJ', 'VEC': 'PH_OBJ', 'UNO': 'PH_OBJ'}[k]
                              for _, (i, k, c, t) in sorted(props.items(), key=lambda x: x[1][0])) or 'PH_VAL'
            creators.append('''static const BYTE gen_%(c)s_kinds[] = { %(kinds)s };

static HRESULT gen_create_%(c)s( ICompositor *compositor, void **out )
{
    struct pobj *obj;

    *out = NULL;
    if (!(obj = pobj_alloc( compositor, L"%(full)s", gen_%(c)s_kinds, %(n)d ))) return E_OUTOFMEMORY;
%(adds)s    cobj_finish( &obj->obj );
%(defaults)s    *out = &obj->obj.slots[0];
    return S_OK;
}
''' % {'c': cls, 'full': full, 'kinds': kinds, 'n': max(len(props), 1), 'defaults': ''.join(defaults),
       'adds': ''.join('    cobj_add( &obj->obj, &%s, %s );\n' % e for e in iface_entries)})
        return protos, bodies, tables, creators


def DEFAULTS_STRUCTS_OK(gen, prop, t):
    if prop not in DEFAULT_STRUCTS or t.kind != 'named': return ()
    n = len([f for f in gen.w.fields(gen.w.types[t.name]) if not f[0] & 0x10]) if t.name in gen.w.types else 0
    return (prop,) if n == len(DEFAULT_STRUCTS[prop]) else ()


HEADER = '''/* Generated by scripts/composition-gen.py from Windows metadata: do not edit, run the script again.
 * Included by animation.c: Windows.UI.Composition objects that hold properties. */
'''


def main():
    winmd, tree = sys.argv[1], sys.argv[2]
    g = CompGen(winmd, tree)
    protos, bodies, tables, creators = g.run_classes()
    out = [HEADER, '\n#define GEN_HEAD cobj_QueryInterface, cobj_AddRef, cobj_Release, cobj_GetIids, cobj_GetRuntimeClassName, cobj_GetTrustLevel\n\ntypedef TimeSpan gen_TimeSpan;\n', g.struct_defs(), '\n']
    out += [xgen.guid_c(c, v) + '\n' for c, v in g.guids.items()]
    out.append('\n')
    out += [p + '\n' for p in protos]
    out.append('\n')
    out += bodies
    out.append('\n')
    out += tables
    out.append('\n')
    out += creators
    sys.stdout.write(''.join(out))


if __name__ == '__main__':
    main()
