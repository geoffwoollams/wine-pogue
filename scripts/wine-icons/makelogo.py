# Draws a whole-logo icon sheet afresh with wine-pogue's glass: the same size and frames (icon:<size>-<depth>) as the
# original, the glass in every frame. Vector frames hold the glass itself; raster frames (<image>) a rendering of it at
# the frame's colour depth. Usage: makelogo.py original.svg out.svg glass.svg
import sys, re, io, os, base64, copy, tempfile, subprocess
from lxml import etree
from PIL import Image
sys.path.insert(0, os.path.dirname(__file__))
import rebadge as rb
SVG='{http://www.w3.org/2000/svg}'; XL='{http://www.w3.org/1999/xlink}'
NS={None:'http://www.w3.org/2000/svg','xlink':'http://www.w3.org/1999/xlink'}

def place_whole(body, box, m):
    """The glass as large as fits in box (no widening: the frame is all its own)."""
    x0,y0,x1,y1=box
    s=min((y1-y0)/(rb.GY1-rb.GY0), (x1-x0)/(rb.GX1-rb.GX0))
    h=s*(rb.GY1-rb.GY0); w=s*(rb.GX1-rb.GX0)
    cy=(y0+y1)/2
    return rb.place(body, ((x0+x1)/2-w/2/1.15, cy-h/2, (x0+x1)/2+w/2/1.15, cy+h/2), m)

def fit(fr, pad):
    x,y,w,h=fr['x'],fr['y'],fr['w'],fr['h']
    p=min(w,h)*pad
    return (x+p, y+p, x+w-p, y+h-p)

def main(src, dst, glass_svg):
    orig=etree.parse(src).getroot()
    frames=rb.el.frames(orig)
    root=etree.Element(SVG+'svg', nsmap=NS)
    for k in ('width','height'): root.set(k, orig.get(k))
    root.set('version','1.1')
    gdefs, gbody = rb.glass_parts(glass_svg)
    root.append(gdefs)
    vec=[f for f in frames if f['tag']=='rect']
    for f in vec:
        r=etree.SubElement(root, SVG+'rect'); r.set('id',f['id'])
        for k in ('x','y','w','h'): r.set({'w':'width','h':'height'}.get(k,k), '%g'%f[k])
        r.set('fill','none')
        root.append(place_whole(gbody, fit(f, 0.03 if f['w'] >= 32 else 0.0), (1,0,0,1,0,0)))
    tmp=tempfile.mkdtemp(dir=os.environ.get('TMPD'))
    work=os.path.join(tmp,'vec.svg'); etree.ElementTree(root).write(work)
    for f in frames:
        if f['tag']!='image': continue
        size,dep=[int(v) for v in f['id'].split(':')[1].split('-')]
        # a rendering of just the glass at this size, from a scratch sheet holding one frame
        one=etree.Element(SVG+'svg', nsmap=NS); one.set('width','%g'%f['w']); one.set('height','%g'%f['h'])
        one.append(copy.deepcopy(gdefs))
        one.append(place_whole(gbody, fit(dict(x=0,y=0,w=f['w'],h=f['h']), 0.03 if f['w'] >= 32 else 0.0), (1,0,0,1,0,0)))
        p=os.path.join(tmp,'one.svg'); etree.ElementTree(one).write(p)
        png=os.path.join(tmp,'one.png'); subprocess.run(['rsvg-convert','-o',png,p],check=True)
        im=Image.open(png).convert('RGBA')
        if dep < 24:
            q=rb.quantized(im, dep, im)
            a=im.getchannel('A').point(lambda v: 255 if v>=128 else 0)
            im=q.convert('RGBA'); im.putalpha(a)
        buf=io.BytesIO(); im.save(buf,'PNG')
        e=etree.SubElement(root, SVG+'image'); e.set('id',f['id'])
        for k in ('x','y','w','h'): e.set({'w':'width','h':'height'}.get(k,k), '%g'%f[k])
        e.set(XL+'href','data:image/png;base64,'+base64.b64encode(buf.getvalue()).decode())
    etree.ElementTree(root).write(dst, xml_declaration=True, encoding='UTF-8', pretty_print=True)

if __name__=='__main__': main(*sys.argv[1:4])
