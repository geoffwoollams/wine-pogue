#!/usr/bin/env python3
"""controls-card.py OUT.svg: README's picture of a controller's default layout in DOS and Windows 3.x games
(programs/winevdm/pad.c's defaults, View and the D-pad's numbers, View and B's in-game menu)."""
import sys
from xml.sax.saxutils import escape

W, H = 960, 560
CX = 480
FONT = "font-family=\"Segoe UI, system-ui, -apple-system, Helvetica, Arial, sans-serif\""

# (label side, y of the label, the input's point on the controller, name, key, note)
LEFT = [
    (96, (402, 147), "LT", "Page Up", "Windows 3.x: right click"),
    (150, (398, 172), "LB", "Shift", None),
    (204, (452, 213), "View", "Tab", "when let go by itself"),
    (258, (402, 222), "Left stick", "Arrows", "click: Y"),
    (312, (438, 270), "D-pad", "Arrows", None),
]
RIGHT = [
    (96, (558, 147), "RT", "Page Down", "Windows 3.x: left click"),
    (150, (562, 172), "RB", "F1", None),
    (204, (508, 213), "Start", "Esc", None),
    (248, (560, 196), "Y", "Ctrl", None),
    (284, (541, 215), "X", "Space", None),
    (320, (579, 215), "B", "Alt", None),
    (356, (560, 234), "A", "Enter", None),
    (392, (522, 270), "Right stick", "click: N", "Windows 3.x: moves the mouse"),
]
FACE = {"A": "#22c55e", "B": "#ef4444", "X": "#3b82f6", "Y": "#eab308"}


def text(x, y, s, size=15, fill="#e2e8f0", anchor="start", weight="400"):
    return (f'<text x="{x}" y="{y}" {FONT} font-size="{size}" font-weight="{weight}" fill="{fill}" '
            f'text-anchor="{anchor}">{escape(s)}</text>')


def label(side, y, pt, name, key, note):
    out = []
    right = side == "right"
    x = 668 if right else 292
    anchor = "start" if right else "end"
    # the line from the input to its label
    lx = x - 8 if right else x + 8
    out.append(f'<path d="M{pt[0]},{pt[1]} L{lx - 14 if right else lx + 14},{y - 5} L{lx},{y - 5}" fill="none" '
               f'stroke="#22d3ee" stroke-opacity=".55" stroke-width="1.2"/>')
    out.append(f'<circle cx="{pt[0]}" cy="{pt[1]}" r="2.6" fill="#22d3ee"/>')
    # two columns: the input's name next to the controller, its key beyond it
    kx = x + 88 if right else x - 96
    chip = FACE.get(name)
    if chip:
        # a face button's own colour as its name
        cx = x + 9 if right else x - 9
        out.append(f'<circle cx="{cx}" cy="{y - 5}" r="9" fill="{chip}"/>')
        out.append(text(cx, y, name, 12, "#0b1020", "middle", "700"))
    else:
        out.append(text(x, y, name, 13, "#94a3b8", anchor))
    out.append(text(kx, y, key, 16, "#f8fafc", anchor, "600"))
    if note:
        out.append(text(kx, y + 17, note, 12, "#7dd3fc", anchor))
    return out


def controller():
    body = ("M372,186 C388,166 436,160 480,163 C524,160 572,166 588,186 L628,290 C648,342 630,378 600,370 "
            "C580,364 566,334 548,318 L412,318 C394,334 380,364 360,370 C330,378 312,342 332,290 Z")
    g = [f'<path d="{body}" fill="url(#body)" stroke="#64748b" stroke-width="1.6"/>',
         # shoulders and triggers
         '<rect x="380" y="140" width="44" height="16" rx="7" fill="#2b3245" stroke="#64748b"/>',
         '<rect x="536" y="140" width="44" height="16" rx="7" fill="#2b3245" stroke="#64748b"/>',
         '<path d="M376,176 Q392,162 424,164 L424,172 Q398,172 384,182 Z" fill="#475069" stroke="#64748b"/>',
         '<path d="M584,176 Q568,162 536,164 L536,172 Q562,172 576,182 Z" fill="#475069" stroke="#64748b"/>',
         # sticks
         '<circle cx="402" cy="222" r="21" fill="#161b29" stroke="#64748b" stroke-width="1.5"/>',
         '<circle cx="402" cy="222" r="13" fill="#2b3245"/>',
         '<circle cx="522" cy="270" r="21" fill="#161b29" stroke="#64748b" stroke-width="1.5"/>',
         '<circle cx="522" cy="270" r="13" fill="#2b3245"/>',
         # D-pad
         '<path d="M431,251 h14 v12 h12 v14 h-12 v12 h-14 v-12 h-12 v-14 h12 Z" fill="#161b29" stroke="#64748b" '
         'stroke-width="1.3" transform="translate(0,-1)"/>',
         # View and Start
         '<rect x="444" y="206" width="16" height="11" rx="5" fill="#161b29" stroke="#94a3b8"/>',
         '<rect x="500" y="206" width="16" height="11" rx="5" fill="#161b29" stroke="#94a3b8"/>',
         '<circle cx="480" cy="190" r="10" fill="#161b29" stroke="#64748b"/>']
    for name, (x, y) in {"Y": (560, 196), "X": (541, 215), "B": (579, 215), "A": (560, 234)}.items():
        g.append(f'<circle cx="{x}" cy="{y}" r="9" fill="{FACE[name]}" fill-opacity=".9"/>')
        g.append(text(x, y + 4, name, 10, "#0b1020", "middle", "700"))
    return g


def combo(x, w, title, body1, body2):
    return [f'<rect x="{x}" y="440" width="{w}" height="86" rx="12" fill="#0f172a" fill-opacity=".7" '
            f'stroke="#334155"/>',
            text(x + 16, 466, title, 15, "#f8fafc", "start", "600"),
            text(x + 16, 488, body1, 12.5, "#cbd5e1"),
            text(x + 16, 507, body2, 12.5, "#cbd5e1")]


def main(out):
    alt = ("A controller in DOS and Windows 3.x games, by default: the D-pad and left stick are the arrows; A Enter, "
           "B Alt, X Space, Y Ctrl; Start Esc; View Tab; LB Shift, RB F1; the left stick's click Y and the right "
           "stick's N; LT Page Up and RT Page Down (in Windows 3.x programs right and left click, and the right stick "
           "moves the mouse). View and B open the in-game menu; View and the D-pad's up, right, down and left type "
           "1, 2, 3 and 4.")
    s = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}" role="img" '
         f'aria-label="{escape(alt)}"><defs>',
         '<linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#0b1020"/>'
         '<stop offset=".55" stop-color="#141634"/><stop offset="1" stop-color="#22123f"/></linearGradient>',
         '<linearGradient id="body" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3b4256"/>'
         '<stop offset="1" stop-color="#232838"/></linearGradient>',
         '<radialGradient id="glow"><stop offset="0" stop-color="#22d3ee" stop-opacity=".22"/>'
         '<stop offset="1" stop-color="#22d3ee" stop-opacity="0"/></radialGradient></defs>',
         f'<rect x="1" y="1" width="{W - 2}" height="{H - 2}" rx="18" fill="url(#bg)" stroke="#334155" '
         'stroke-width="1.5"/>',
         text(40, 48, "A controller in DOS and Windows 3.x games", 22, "#f8fafc", "start", "700"),
         text(40, 72, "wine-pogue's layout, for games made for the keyboard. Pogue changes it per game.", 14,
              "#94a3b8"),
         f'<ellipse cx="{CX}" cy="262" rx="230" ry="150" fill="url(#glow)"/>']
    s += controller()
    for y, pt, name, key, note in LEFT:
        s += label("left", y, pt, name, key, note)
    for y, pt, name, key, note in RIGHT:
        s += label("right", y, pt, name, key, note)
    s += combo(40, 280, "View + B", "The in-game menu: Resume, Quit Game", "(Shift+Esc on the keyboard)")
    s += combo(340, 280, "View + D-pad ↑ → ↓ ←", "Types 1, 2, 3, 4: the questions games", "open on (\"1 for VGA, 2 for EGA\")")
    s += combo(640, 280, "Joystick games", "DOS games that read a joystick get", "the controller as their joystick")
    s.append(text(CX, 546, "PlayStation: ✕ ○ □ △ are A B X Y, Create is View, Options is Start", 12, "#64748b",
                  "middle"))
    s.append("</svg>\n")
    open(out, "w").write("".join(s))


if __name__ == "__main__":
    main(sys.argv[1])
