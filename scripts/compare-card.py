#!/usr/bin/env python3
"""The README's top card: the Windows platforms wine-pogue runs, as a timeline, with those in progress.

    python3 -I scripts/compare-card.py .github/wine-pogue-vs-wine.svg

Edit ROWS (and the README's alt text with it) when what wine-pogue runs changes.
"""
import sys, os
FONT = "'Segoe UI','Inter','Helvetica Neue',Helvetica,Arial,sans-serif"
ROWS = [  # year, platform, state: "yes" runs, "prog" in progress
    ("1981", "DOS", "yes"),
    ("1990", "Windows 3.x", "yes"),
    ("1995", "Windows 95/98", "yes"),
    ("2010", "Windows Phone 7/8", "prog"),
    ("2012", "Windows 8 apps", "yes"),
    ("2014", "Phone 8.1 / 10 Mobile", "yes"),
    ("2015", "UWP", "yes"),
    ("2021", "WinUI 3", "prog"),
    ("2022", "GDK", "prog"),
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

LABEL = ("wine-pogue: forty years of Windows on Linux. Runs: DOS, Windows 3.x, Windows 95/98, Windows 8 apps, "
         "Windows Phone 8.1 and 10 Mobile, UWP. In progress: Windows Phone 7/8, WinUI 3, GDK")

def progress(cx, cy, r=13):
    """in progress: a dashed violet ring with three dots"""
    return (f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="#a78bfa" fill-opacity=".12" stroke="#a78bfa" stroke-opacity=".7" stroke-dasharray="3 3"/>'
            + "".join(f'<circle cx="{cx+d}" cy="{cy}" r="1.9" fill="#c4b5fd"/>' for d in (-5, 0, 5)))

def a():
    """the card: a timeline of the Windows platforms wine-pogue runs, with the ones in progress"""
    w, h, n = 800, 300, len(ROWS)
    b = ['<text x="400" y="62" font-size="30" font-weight="800" text-anchor="middle" fill="url(#ink)">Forty years of Windows, on Linux</text>',
         '<text x="400" y="92" font-size="15" text-anchor="middle" fill="#94a3b8">wine-pogue: Wine 12 with what it lacks for DOS, Windows 3.x, the Store, phones and more</text>',
         '<line x1="70" y1="178" x2="730" y2="178" stroke="#a5b4fc" stroke-opacity=".35" stroke-width="3"/>']
    for i, (year, name, state) in enumerate(ROWS):
        x = round(70 + i * 660 / (n - 1), 1)
        b.append(mark("yes", x, 178, 12) if state == "yes" else progress(x, 178, 12))
        b.append(f'<text x="{x}" y="146" font-size="12" font-weight="700" fill="#64748b" text-anchor="middle">{year}</text>')
        b.append(f'<text x="{x}" y="{216 if i % 2 == 0 else 236}" font-size="13" font-weight="700" fill="#f8fafc" text-anchor="middle">{name}</text>')
    b.append(f'<g font-size="12" fill="#94a3b8">{mark("yes", 300, 276, 7)}<text x="313" y="280">runs</text>'
             f'{progress(380, 276, 7)}<text x="393" y="280">in progress</text></g>')
    return svg(w, h, "\n".join("    " + x for x in b), LABEL)

if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    with open(sys.argv[1], "w") as f:
        f.write(a())
