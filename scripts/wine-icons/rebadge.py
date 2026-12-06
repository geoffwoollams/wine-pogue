# Replaces Wine's wine-glass badge in an icon sheet (SVG with icon:<size>-<depth> frames) with wine-pogue's glass.
# Vector frames: the glass is the run of elements around its wine (the elements coloured #490000), drawn over the base
# art; they are removed and the new glass is drawn over the same box. Raster frames (<image>) that show the glass are
# rendered again from the new vector frame of their size (or the nearest larger one) at their colour depth.
# Usage: rebadge.py in.svg out.svg glass.svg
import sys, re, io, base64, copy, subprocess, tempfile, os
from lxml import etree
from PIL import Image
sys.path.insert(0, os.path.dirname(__file__))
import elements as el
SVG='{http://www.w3.org/2000/svg}'; XL='{http://www.w3.org/1999/xlink}'
WINE='#490000'
# the new glass's drawn box in its own 256 x 256 space (strokes included)
GX0, GY0, GX1, GY1 = 56.5, 36.5, 199.5, 227.5

def inside(b, r): return b and b[0] >= r[0] and b[1] >= r[1] and b[2] <= r[2] and b[3] <= r[3]
def union(bs):
    bs=[b for b in bs if b]
    return (min(b[0] for b in bs), min(b[1] for b in bs), max(b[2] for b in bs), max(b[3] for b in bs))

def glass_parts(glass_svg):
    g=etree.parse(glass_svg).getroot()
    defs=g.find(SVG+'defs')
    body=[copy.deepcopy(e) for e in g if isinstance(e.tag,str) and e.tag.split('}')[-1] not in ('defs','title')]
    return copy.deepcopy(defs), body

def parse_transform(t):
    """An SVG transform attribute as a matrix (a,b,c,d,e,f)."""
    m=(1,0,0,1,0,0)
    def mul(p,q): return (p[0]*q[0]+p[2]*q[1], p[1]*q[0]+p[3]*q[1], p[0]*q[2]+p[2]*q[3], p[1]*q[2]+p[3]*q[3], p[0]*q[4]+p[2]*q[5]+p[4], p[1]*q[4]+p[3]*q[5]+p[5])
    import math
    for name,args in re.findall(r'(\w+)\s*\(([^)]*)\)', t or ''):
        v=[float(x) for x in re.split(r'[\s,]+', args.strip()) if x]
        if name=='matrix': q=tuple(v)
        elif name=='translate': q=(1,0,0,1,v[0],v[1] if len(v)>1 else 0)
        elif name=='scale': q=(v[0],0,0,v[1] if len(v)>1 else v[0],0,0)
        elif name=='rotate':
            a=math.radians(v[0]); q=(math.cos(a),math.sin(a),-math.sin(a),math.cos(a),0,0)
            if len(v)==3: q=mul(mul((1,0,0,1,v[1],v[2]),q),(1,0,0,1,-v[1],-v[2]))
        else: raise SystemExit('transform %s not handled' % name)
        m=mul(m,q)
    return m

def ctm(e):
    m=(1,0,0,1,0,0)
    for a in reversed(list(e.iterancestors())):
        if isinstance(a.tag,str) and a.get('transform'):
            t=parse_transform(a.get('transform'))
            m=(m[0]*t[0]+m[2]*t[1], m[1]*t[0]+m[3]*t[1], m[0]*t[2]+m[2]*t[3], m[1]*t[2]+m[3]*t[3], m[0]*t[4]+m[2]*t[5]+m[4], m[1]*t[4]+m[3]*t[5]+m[5])
    return m

def place(body, box, parent_ctm):
    """A group drawing the glass inside box (x0,y0,x1,y1, document coordinates): as large as fits, centred across it,
    standing on its bottom; in the user space of a parent whose transform to the document is parent_ctm."""
    x0,y0,x1,y1=box
    s=min((y1-y0)/(GY1-GY0), 1.15*(x1-x0)/(GX1-GX0))  # a little wider than the old glass, which is slimmer
    tx=(x0+x1)/2 - s*(GX0+GX1)/2; ty=y1 - s*GY1
    a,b,c,d,e,f=parent_ctm
    det=a*d-b*c
    inv=(d/det,-b/det,-c/det,a/det,(c*f-d*e)/det,(b*e-a*f)/det)
    q=(s,0,0,s,tx,ty)
    m=(inv[0]*q[0]+inv[2]*q[1], inv[1]*q[0]+inv[3]*q[1], inv[0]*q[2]+inv[2]*q[3], inv[1]*q[2]+inv[3]*q[3], inv[0]*q[4]+inv[2]*q[5]+inv[4], inv[1]*q[4]+inv[3]*q[5]+inv[5])
    grp=etree.Element(SVG+'g'); grp.set('id','wine-pogue-glass-%d-%d'%(round(x0),round(y0)))
    grp.set('transform','matrix(%.6f,%.6f,%.6f,%.6f,%.4f,%.4f)'%m)
    for e in body: grp.append(copy.deepcopy(e))
    return grp

def render(svg_path, box, size, tmp):
    x,y,w,h=box
    out=os.path.join(tmp,'r.png')
    big=os.path.join(tmp,'big.png')
    z=size/w
    subprocess.run(['rsvg-convert','-z','%f'%z,'-o',big,svg_path],check=True)
    im=Image.open(big).convert('RGBA')
    return im.crop((round(x*z),round(y*z),round(x*z)+size,round(y*z)+size))

def has_wine(im):
    px=im.convert('RGBA').getdata()
    return sum(1 for p in px if p[3]>128 and 0x30<=p[0]<=0xc0 and p[1]<0x20 and p[2]<0x20) >= 2

VGA=[0x000000,0x800000,0x008000,0x808000,0x000080,0x800080,0x008080,0xC0C0C0,0x808080,0xFF0000,0x00FF00,0xFFFF00,0x0000FF,0xFF00FF,0x00FFFF,0xFFFFFF]
def nearest(p, pal):
    return min(pal, key=lambda c: (c[0]-p[0])**2+(c[1]-p[1])**2+(c[2]-p[2])**2)
VGA_RGB=[(c>>16,(c>>8)&255,c&255) for c in VGA]

def glassy(p):
    """Could this pixel be part of Wine's glass: its wine (reds) or its glass (greys, white, black)?"""
    r,g,b=p[:3]
    return r > 1.6*max(g,b)+30 or max(r,g,b)-min(r,g,b) < 16

def quantized(new, d, orig):
    rgb=Image.new('RGB', new.size, (0,0,0)); rgb.paste(new.convert('RGB'), mask=new.getchannel('A').point(lambda v: 255 if v>=128 else 0))
    if d == 4:
        pal=Image.new('P',(1,1)); flat=[]
        for c in VGA_RGB: flat+=list(c)
        pal.putpalette(flat*16)
    else:
        cols=[c[1][:3] for c in (orig.convert('RGBA').getcolors(1<<16) or []) if c[1][3]>=128]
        both=Image.new('RGB',(len(cols)+new.size[0]*new.size[1],1))
        both.putdata(cols+list(rgb.getdata()))
        pal=both.quantize(colors=255, dither=Image.Dither.NONE)
    return rgb.quantize(palette=pal, dither=Image.Dither.NONE).convert('RGB')

def patch(orig, old, new, d, boxes=()):
    """orig: the frame's own pixels; old/new: the vector frame rendered before and after the glass changed. Pixels
    where old and new differ, and glass-coloured pixels in the glass's boxes, take new's colour (at the frame's depth,
    dithered); every other pixel stays as it was."""
    orig=orig.convert('RGBA'); out=orig.copy()
    po, pn, pd, pg = old.load(), new.load(), out.load(), orig.load()
    q=quantized(new, d, orig).load() if d < 24 else None
    for y in range(orig.size[1]):
        for x in range(orig.size[0]):
            a, b = po[x,y], pn[x,y]
            changed = max(abs(a[i]-b[i]) for i in range(4)) > 24
            inbox = any(bx[0] <= x+0.5 <= bx[2] and bx[1] <= y+0.5 <= bx[3] for bx in boxes)
            if not changed and not (inbox and (pg[x,y][3] < 128 or glassy(pg[x,y]))): continue
            if d >= 24: pd[x,y]=b; continue
            if b[3] < 128: pd[x,y]=(0,0,0,0); continue
            pd[x,y]=q[x,y]+(255,)
    if d >= 24: return out
    # at most 2^depth colours (transparent counted), or icotool stores the frame at a higher depth
    a=out.getchannel('A').point(lambda v: 255 if v>=128 else 0)
    rgb=Image.new('RGB', out.size, (0,0,0)); rgb.paste(out.convert('RGB'), mask=a)
    out=rgb.convert('RGBA'); out.putalpha(a)
    clear=Image.new('RGBA', out.size, (0,0,0,0)); clear.paste(out, mask=a); out=clear
    if d < 24 and len(out.getcolors(1<<16) or []) > (1<<d):
        out=rgb.quantize(colors=(1<<d)-1, dither=Image.Dither.NONE).convert('RGBA'); out.putalpha(a)
        clear=Image.new('RGBA', out.size, (0,0,0,0)); clear.paste(out, mask=a); out=clear
    return out

def main(src, dst, glass_svg):
    tmp=tempfile.mkdtemp(dir=os.environ.get('TMPD'))
    tree,root,ids=el.load(src)
    ls=el.leaves(root); n=0
    for e in ls:
        if not e.get('id'): e.set('id','ptl%d'%n); n+=1
    work=os.path.join(tmp,'ids.svg'); tree.write(work)
    bb=el.bboxes(work,[e.get('id') for e in ls])
    byid={e.get('id'):e for e in ls}
    frames=el.frames(root)
    gdefs, gbody = glass_parts(glass_svg)
    for d in gdefs: d.set('id','wpg-'+d.get('id'))
    def fix(e):
        for k in ('clip-path','fill','stroke'):
            v=e.get(k)
            if v and 'url(#' in v: e.set(k, v.replace('url(#','url(#wpg-'))
        for c in e: fix(c)
    for e in gbody: fix(e)
    for d in gdefs.iter():
        if d.get(XL+'href'): d.set(XL+'href', d.get(XL+'href').replace('#','#wpg-'))
    defs=root.find(SVG+'defs')
    if defs is None: defs=etree.SubElement(root,SVG+'defs'); root.insert(0,defs)
    for d in gdefs: defs.append(d)
    report=[]; gboxes={}
    for fr in frames:
        if fr['tag']!='rect': continue
        R0=(fr['x'],fr['y'],fr['x']+fr['w'],fr['y']+fr['h'])
        E=[e.get('id') for e in ls if bb[e.get('id')] and R0[0]<=(bb[e.get('id')][0]+bb[e.get('id')][2])/2<=R0[2] and R0[1]<=(bb[e.get('id')][1]+bb[e.get('id')][3])/2<=R0[3]]
        L=[i for i,x in enumerate(E) if WINE in el.colours(ids,byid[x])]
        if not L: continue
        lb=union([bb[E[i]] for i in L]); w=lb[2]-lb[0]; h=lb[3]-lb[1]
        R=(lb[0]-0.3*w, lb[1]-1.4*h, lb[2]+0.3*w, lb[3]+1.7*h)
        a,b=min(L),max(L)
        while a>0 and inside(bb[E[a-1]],R): a-=1
        while b+1<len(E) and inside(bb[E[b+1]],R): b+=1
        run=E[a:b+1]
        box=union([bb[x] for x in run])
        report.append('%s: removed %d of %d elements, glass box %s' % (fr['id'], len(run), len(E), [round(v,1) for v in box]))
        gboxes[fr['id']]=box
        first=byid[run[0]]
        parent=first.getparent()
        parent.insert(parent.index(first), place(gbody, box, ctm(first)))
        for x in run:
            e=byid[x]; e.getparent().remove(e)
    out_vec=os.path.join(tmp,'new.svg'); tree.write(out_vec)
    vec={int(fr['id'].split(':')[1].split('-')[0]):fr for fr in frames if fr['tag']=='rect' and fr['id'].endswith('-32')}
    for e in root.iter(SVG+'image'):
        m=re.match(r'icon:(\d+)-(\d+)$', e.get('id') or '')
        if not m: continue
        size,dep=int(m.group(1)),int(m.group(2))
        data=e.get(XL+'href') or ''
        if not data.startswith('data:image/png;base64'): continue
        im=Image.open(io.BytesIO(base64.b64decode(data.split(',',1)[1] if ',' in data else data[len('data:image/png;base64'):])))
        if not has_wine(im): continue
        cand=sorted(s for s in vec if s>=size)
        if not cand: report.append('%s: has the glass but no vector frame to render from' % e.get('id')); continue
        f=vec[cand[0]]
        fb=(f['x'],f['y'],f['w'],f['h'])
        k=size/f['w']; bx=gboxes.get(f['id'])
        boxes=[((bx[0]-f['x'])*k-1, (bx[1]-f['y'])*k-1, (bx[2]-f['x'])*k+1, (bx[3]-f['y'])*k+1)] if bx and dep < 24 else []
        if dep < 24:
            # the frame's own glass, which may sit a pixel or two away from the vector frame's: around its wine
            rgba=im.convert('RGBA'); px=rgba.load()
            wine=[(x,y) for y in range(rgba.size[1]) for x in range(rgba.size[0]) if px[x,y][3]>128 and 0x30<=px[x,y][0]<=0xc0 and px[x,y][1]<0x20 and px[x,y][2]<0x20]
            if wine:
                x0=min(p[0] for p in wine); x1=max(p[0] for p in wine)+1; y0=min(p[1] for p in wine); y1=max(p[1] for p in wine)+1
                w=x1-x0; h=y1-y0
                boxes.append((x0-0.35*w-1, y0-1.4*h-1, x1+0.35*w+1, y1+1.8*h+1))
        new=patch(im, render(work,fb,size,tmp), render(out_vec,fb,size,tmp), dep, boxes)
        buf=io.BytesIO(); new.save(buf,'PNG')
        e.set(XL+'href','data:image/png;base64,'+base64.b64encode(buf.getvalue()).decode())
        report.append('%s: glass pixels from icon:%d-32' % (e.get('id'), cand[0]))
    # drop the ptl ids we added
    for e in root.iter():
        if isinstance(e.tag,str) and re.match(r'ptl\d+$', e.get('id') or ''): del e.attrib['id']
    tree.write(dst, xml_declaration=True, encoding='UTF-8')
    print('\n'.join(report))

if __name__=='__main__': main(*sys.argv[1:4])
