#!/usr/bin/env python3
"""The README's comparison card: what wine-pogue adds to Wine 12, per platform.

    python3 -I scripts/compare-card.py .github/wine-pogue-vs-wine.svg

Edit ROWS (and the README's alt text with it) when what wine-pogue supports changes.
"""
import sys, os
FONT = "'Segoe UI','Inter','Helvetica Neue',Helvetica,Arial,sans-serif"
ROWS = [  # platform, sub, wine, pogue, notes
    ("UWP / Microsoft Store", "Windows 10 and 11 apps", "no", "yes",
     ["CoreWindow and XAML apps and games", "Xbox Live sign-in answered offline, controller gyro"]),
    ("Windows 8.x apps", "Phone, .NET and native", "no", "yes",
     [".NET apps on CoreCLR, fetched for you", "Windows Phone 8.1 APIs, 32-bit and 64-bit"]),
    ("Windows 3.x", "16-bit programs", "yes", "plus",
     ["256-colour palette, MIDI synth, full-screen scaling", "controller as keys and mouse, VB runtimes fetched"]),
    ("DOS", "real and protected mode", "partial", "plus",
     ["DOSBox-X built in: CRT look, Sound Blaster 16, MIDI", "speed matched to the game's year, controller as keys"]),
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

LABEL = ("What wine-pogue adds to Wine 12: UWP and Windows 8.x apps, which Wine doesn't run, and enhanced Windows 3.x "
         "and DOS support beyond Wine's")

def a():
    """the card: one row per platform, Wine 12's mark, ours and what we add"""
    w, top, rh = 800, 112, 78
    h = top + rh * len(ROWS) + 22
    b = ['<text x="48" y="54" font-size="19" font-weight="700" letter-spacing="3.5" fill="#93c5fd">WHAT WINE-POGUE ADDS TO WINE 12</text>',
         '<text x="294" y="92" font-size="12" font-weight="700" letter-spacing="1.5" fill="#64748b" text-anchor="middle">WINE 12</text>',
         '<text x="374" y="92" font-size="12" font-weight="700" letter-spacing="1.5" fill="#a5b4fc" text-anchor="middle">WINE-POGUE</text>',
         '<text x="436" y="92" font-size="12" font-weight="700" letter-spacing="1.5" fill="#64748b">WHAT WE ADD</text>']
    for i, (p, sub, wn, pg, notes) in enumerate(ROWS):
        y = top + i * rh
        b.append(f'<rect x="32" y="{y}" width="736" height="{rh-8}" rx="14" fill="#ffffff" fill-opacity="{.06 if pg == "plus" else .035}"/>')
        b.append(f'<text x="52" y="{y+31}" font-size="18" font-weight="700" fill="#f8fafc">{p}</text>')
        b.append(f'<text x="52" y="{y+53}" font-size="13" fill="#94a3b8">{sub}</text>')
        b.append(mark(wn, 294, y + 35))
        b.append(mark(pg, 364, y + 35))
        for j, n in enumerate(notes):
            b.append(f'<text x="436" y="{y+30+j*21}" font-size="13.5" fill="{"#e2e8f0" if j == 0 else "#94a3b8"}">{n}</text>')
    return svg(w, h, "\n".join("    " + x for x in b), LABEL)

if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    with open(sys.argv[1], "w") as f:
        f.write(a())
