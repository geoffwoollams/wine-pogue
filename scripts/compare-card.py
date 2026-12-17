#!/usr/bin/env python3
"""The README's top card: what wine-pogue adds to Wine 12, feature by feature, ticks and crosses.

    python3 -I scripts/compare-card.py .github/wine-pogue-vs-wine.svg

Edit ROWS (and the README's alt text with it) when what wine-pogue runs changes.
"""
import sys, os
FONT = "'Segoe UI','Inter','Helvetica Neue',Helvetica,Arial,sans-serif"
# feature, Wine 12, wine-pogue: "yes", "plus" (yes, and much more), "partial" (partly), "no", "prog" (in progress)
ROWS = [
    ("Store licences, offline", "no", "yes"),
    ("Xbox Live, offline", "no", "yes"),
    ("Xbox achievements", "no", "prog"),
    ("DOS games", "partial", "plus"),
    ("Windows 3.x programs", "partial", "plus"),
    ("Windows 8 apps", "no", "yes"),
    ("UWP apps", "no", "yes"),
    ("WinRT APIs", "partial", "yes"),
    ("Live tiles", "no", "yes"),
    ("ARM apps on x86 PCs", "no", "yes"),
    ("Windows Phone 7 / 8.0", "no", "yes"),
    ("Phone 8.1 / 10 Mobile", "no", "yes"),
    ("Silverlight (phone)", "no", "yes"),
    ("XNA (phone)", "no", "yes"),
    ("WinUI 2", "no", "yes"),
    ("WinUI 3", "no", "prog"),
    ("GDK games", "no", "yes"),
    ("Controller support", "yes", "plus"),
]

def defs(w, h):
    return f'''<defs>
    <linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#0b1020"/><stop offset=".55" stop-color="#141634"/><stop offset="1" stop-color="#22123f"/></linearGradient>
    <radialGradient id="glowA" cx="0" cy="0" r="1" gradientUnits="userSpaceOnUse" gradientTransform="translate(120 20) scale(340 220)"><stop offset="0" stop-color="#22d3ee" stop-opacity=".26"/><stop offset="1" stop-color="#22d3ee" stop-opacity="0"/></radialGradient>
    <radialGradient id="glowB" cx="0" cy="0" r="1" gradientUnits="userSpaceOnUse" gradientTransform="translate({w-80} {h}) scale(380 260)"><stop offset="0" stop-color="#a855f7" stop-opacity=".30"/><stop offset="1" stop-color="#a855f7" stop-opacity="0"/></radialGradient>
    <linearGradient id="ink" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#67e8f9"/><stop offset=".5" stop-color="#a5b4fc"/><stop offset="1" stop-color="#f0abfc"/></linearGradient>
    <clipPath id="card"><rect width="{w}" height="{h}" rx="22"/></clipPath>
  </defs>
  <g clip-path="url(#card)"><rect width="{w}" height="{h}" fill="url(#bg)"/><rect width="{w}" height="{h}" fill="url(#glowA)"/><rect width="{w}" height="{h}" fill="url(#glowB)"/></g>
  <rect x=".5" y=".5" width="{w-1}" height="{h-1}" rx="21.5" fill="none" stroke="#ffffff" stroke-opacity=".10"/>'''

def mark(kind, cx, cy, r=13):
    if kind == "partial":   # amber ring, half filled: works only with something installed separately
        return (f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="#fbbf24" fill-opacity=".12" stroke="#fbbf24" stroke-opacity=".65"/>'
                f'<path d="M{cx} {cy-r*.62}A{r*.62} {r*.62} 0 0 0 {cx} {cy+r*.62}Z" fill="#fcd34d"/>'
                f'<circle cx="{cx}" cy="{cy}" r="{r*.62}" fill="none" stroke="#fcd34d" stroke-width="1.6"/>')
    if kind == "no":
        return (f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="#f87171" fill-opacity=".14" stroke="#f87171" stroke-opacity=".55"/>'
                f'<path d="M{cx-r*.38} {cy-r*.38}L{cx+r*.38} {cy+r*.38}M{cx+r*.38} {cy-r*.38}L{cx-r*.38} {cy+r*.38}" stroke="#fca5a5" stroke-width="2.4" stroke-linecap="round"/>')
    tick = (f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="#34d399" fill-opacity=".16" stroke="#34d399" stroke-opacity=".7"/>'
            f'<path d="M{cx-r*.45} {cy+r*.02}L{cx-r*.12} {cy+r*.36}L{cx+r*.48} {cy-r*.36}" fill="none" stroke="#6ee7b7" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"/>')
    if kind == "plus":
        tick += f'<text x="{cx+r+3}" y="{cy+r*.5}" font-size="{int(r*1.6)}" font-weight="900" fill="#f0abfc">++</text>'
    return tick

def svg(w, h, body, label):
    return f'''<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}" role="img" aria-label="{label}">
  {defs(w, h)}
  <g font-family="{FONT}">
{body}
  </g>
</svg>
'''

def _alt():
    words = {"yes": "yes", "plus": "yes, extended", "partial": "partly", "no": "no", "prog": "in progress"}
    return ("wine-pogue vs Wine 12, feature by feature. "
            + "; ".join(f"{n}: Wine {words[w]}, wine-pogue {words[p]}" for n, w, p in ROWS))
LABEL = _alt()

def progress(cx, cy, r=13):
    """in progress: a dashed violet ring with three dots"""
    return (f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="#a78bfa" fill-opacity=".12" stroke="#a78bfa" stroke-opacity=".7" stroke-dasharray="3 3"/>'
            + "".join(f'<circle cx="{cx+d}" cy="{cy}" r="1.9" fill="#c4b5fd"/>' for d in (-5, 0, 5)))

def cell(kind, cx, cy, r=11):
    return progress(cx, cy, r) if kind == "prog" else mark(kind, cx, cy, r)

def a():
    """the card: one table of features, Wine 12 against wine-pogue"""
    top, rh = 166, 30
    w, h = 640, top + len(ROWS) * rh + 52
    x0, wx, px = 64, 430, 520
    b = [f'<text x="{w/2}" y="56" font-size="30" font-weight="800" text-anchor="middle" fill="url(#ink)">What wine-pogue adds to Wine</text>',
         f'<text x="{w/2}" y="86" font-size="15" text-anchor="middle" fill="#94a3b8">Forty years of Windows on Linux, from DOS to the Store and phones</text>',
         f'<text x="{w/2}" y="110" font-size="13" font-style="italic" text-anchor="middle" fill="#c4b5fd">Still playing when the servers shut down, the AIs take over or WW3 kicks off</text>',
         f'<text x="{wx}" y="{top - 18}" font-size="13" font-weight="700" fill="#94a3b8" text-anchor="middle">Wine 12</text>',
         f'<text x="{px}" y="{top - 18}" font-size="13" font-weight="800" fill="#f0abfc" text-anchor="middle">wine-pogue</text>']
    for i, (name, wine, pogue) in enumerate(ROWS):
        y = top + i * rh
        if i % 2 == 0:
            b.append(f'<rect x="{x0 - 16}" y="{y}" width="{w - 2 * (x0 - 16)}" height="{rh}" rx="8" fill="#ffffff" fill-opacity=".04"/>')
        cy = y + rh / 2
        b.append(f'<text x="{x0}" y="{cy + 5}" font-size="14" font-weight="700" fill="#f8fafc">{name}</text>')
        b.append(cell(wine, wx, cy, 10))
        b.append(cell(pogue, px, cy, 10))
    ly = h - 24
    b.append(f'<g font-size="12" fill="#94a3b8">'
             f'{mark("yes", 116, ly, 7)}<text x="129" y="{ly + 4}">yes</text>'
             f'{mark("plus", 176, ly, 7)}<text x="211" y="{ly + 4}">yes, and much more</text>'
             f'{mark("partial", 344, ly, 7)}<text x="357" y="{ly + 4}">partly</text>'
             f'{progress(420, ly, 7)}<text x="433" y="{ly + 4}">in progress</text>'
             f'{mark("no", 520, ly, 7)}<text x="533" y="{ly + 4}">no</text></g>')
    return svg(w, h, "\n".join("    " + x for x in b), LABEL)

if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    with open(sys.argv[1], "w") as f:
        f.write(a())
