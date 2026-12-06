# For scripts/wine-icons/build.sh (runs in its container). Lists an icon sheet's drawn elements in document order: id, frame, colours, ink bbox in document coordinates.
import sys, re, json
import gi; gi.require_version('Rsvg','2.0'); from gi.repository import Rsvg
from lxml import etree
SVG='{http://www.w3.org/2000/svg}'; XL='{http://www.w3.org/1999/xlink}'
NONDRAW=('defs','clipPath','mask','pattern','marker','linearGradient','radialGradient','symbol','metadata','namedview')
def load(src):
    tree=etree.parse(src); root=tree.getroot()
    ids={e.get('id'):e for e in root.iter() if isinstance(e.tag,str) and e.get('id')}
    return tree, root, ids
def stops(ids, ref, depth=0):
    g=ids.get(ref)
    if g is None or depth>5: return []
    out=[]
    for st in g.iter(SVG+'stop'):
        c=st.get('stop-color') or (re.search(r'stop-color:([^;]+)', st.get('style') or '') or [None,None])[1]
        if c: out.append(c)
    h=g.get(XL+'href')
    if h: out+=stops(ids,h[1:],depth+1)
    return out
def colours(ids,e):
    txt=' '.join(filter(None,[e.get('fill'),e.get('stroke'),e.get('style')]))
    out=re.findall(r'#[0-9a-fA-F]{3,6}\b',txt)
    for m in re.findall(r'url\(#([^)]+)\)',txt): out+=stops(ids,m)
    return sorted(set(c.lower() for c in out))
def frames(root):
    out=[]
    for e in root.iter():
        if not isinstance(e.tag,str): continue
        m=re.match(r'icon:(\d+)-(\d+)$', e.get('id') or '')
        if m: out.append(dict(id=e.get('id'),tag=e.tag.replace(SVG,''),x=float(e.get('x',0)),y=float(e.get('y',0)),w=float(e.get('width')),h=float(e.get('height'))))
    return out
def leaves(root):
    out=[]
    for e in root.iter():
        if not isinstance(e.tag,str): continue
        t=e.tag.replace(SVG,'')
        if t not in ('path','rect','ellipse','circle','polygon','polyline','line','use','text','image'): continue
        if any(isinstance(a.tag,str) and a.tag.split('}')[-1] in NONDRAW for a in e.iterancestors()): continue
        if re.match(r'icon:', e.get('id') or ''): continue
        out.append(e)
    return out
def bboxes(path, idlist):
    h=Rsvg.Handle.new_from_file(path)
    vp=Rsvg.Rectangle(); vp.x=0; vp.y=0; vp.width=h.props.width; vp.height=h.props.height
    out={}
    for i in idlist:
        ok,ink,log=h.get_geometry_for_layer('#'+i, vp)
        out[i]=(ink.x,ink.y,ink.x+ink.width,ink.y+ink.height) if ok and ink.width>0 else None
    return out
if __name__=='__main__':
    tree,root,ids=load(sys.argv[1])
    ls=leaves(root); n=0
    for e in ls:
        if not e.get('id'): e.set('id','ptl%d'%n); n+=1
    tmp=sys.argv[2]; tree.write(tmp)
    bb=bboxes(tmp,[e.get('id') for e in ls])
    print(json.dumps(dict(frames=frames(root),leaves=[dict(id=e.get('id'),tag=e.tag.replace(SVG,''),c=colours(ids,e),bb=bb[e.get('id')]) for e in ls])))
