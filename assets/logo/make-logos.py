"""Tessa's logo marks, as 100×100 SVGs (full bleed; macOS masks the app icon's corners).

    python3 assets/logo/make-logos.py [scheme]      # schemes: see SCHEMES; default "midnight"

Three marks; Tessa's logo and app icon is mirror on midnight:
  mirror    lattice lines reflected across a twin boundary (a herringbone)
  grain     one grain with its twin lamellae
  laguerre  three weighted seeds and their exact power-diagram cells

Drawn to Apple's app-icon guidance (HIG, App icons): a simple solid or gradient background,
few filled shapes, the subject centred, no hairlines or sharp corners (every stroke and band
is at least 7 units, about 1 px at 16 px), and no shadows or highlights (the system adds them).
"""
import math
import pathlib
import sys

KLEIN = "#002FA7"

# Colour roles: bg (a colour, or a (top, bottom) vertical gradient), main (the grain, the
# lattice lines), lamella, boundary (the mirror plane), cells and rings (Laguerre), edge (the
# lines between Laguerre cells).
SCHEMES = {
    "ink": dict(name="Ink", bg="#1C1C1C", main="#FFFFFF", lamella=KLEIN, boundary="#4C77FF",
                cells=("#1C1C1C", "#B9B9B9", KLEIN), rings=("#FFFFFF", "#1C1C1C", "#FFFFFF"), edge="#F3F3F1"),
    "klein": dict(name="Klein field", bg=KLEIN, main="#FFFFFF", lamella=KLEIN, boundary="#8EA6FF",
                  cells=(KLEIN, "#8EA6FF", "#FFFFFF"), rings=("#FFFFFF", KLEIN, KLEIN), edge="#FFFFFF"),
    "midnight": dict(name="Midnight", bg=("#1A3A9C", "#071645"), main="#FFFFFF", lamella="#2F5BEA",
                     boundary="#6F92FF", cells=("#0B1E5B", "#8EA6FF", "#2F5BEA"),
                     rings=("#FFFFFF", "#0B1E5B", "#FFFFFF"), edge="#E9EEFF"),
    "sky": dict(name="Klein gradient", bg=("#4C77FF", KLEIN), main="#FFFFFF", lamella=KLEIN,
                boundary="#0B1E5B", cells=(KLEIN, "#7F9CFF", "#FFFFFF"), rings=("#FFFFFF", "#FFFFFF", KLEIN),
                edge="#FFFFFF"),
    "paper": dict(name="Paper", bg=("#FFFFFF", "#E6ECF8"), main=KLEIN, lamella="#FFFFFF", boundary=KLEIN,
                  lines="#9DB2F2", cells=(KLEIN, "#B8C7F7", "#EEF2FC"), rings=("#FFFFFF", KLEIN, KLEIN),
                  edge="#FFFFFF"),
}


def pts(*ps):
    return " ".join(f"{x:.2f},{y:.2f}" for x, y in ps)


def svg(body, defs=""):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><defs>{defs}</defs>{body}</svg>\n'


def background(s, prefix):
    if isinstance(s["bg"], tuple):
        top, bottom = s["bg"]
        grad = (f'<linearGradient id="{prefix}bg" x1="0" y1="0" x2="0" y2="1">'
                f'<stop offset="0" stop-color="{top}"/><stop offset="1" stop-color="{bottom}"/></linearGradient>')
        return f'<rect width="100" height="100" fill="url(#{prefix}bg)"/>', grad
    return f'<rect width="100" height="100" fill="{s["bg"]}"/>', ""


# The grain's outline, centred on its area centroid.
_RAW = [(31, 19), (66, 15), (85, 40), (76, 77), (41, 86), (15, 57)]


def _centred(poly):
    a = cx = cy = 0.0
    for (x0, y0), (x1, y1) in zip(poly, poly[1:] + poly[:1]):
        c = x0 * y1 - x1 * y0
        a += c
        cx += (x0 + x1) * c
        cy += (y0 + y1) * c
    cx, cy = cx / (3 * a), cy / (3 * a)
    return [(round(x - cx + 50, 2), round(y - cy + 50, 2)) for x, y in poly]


GRAIN = _centred(_RAW)
CORNER = 7  # stroke width that rounds the grain's corners
# Lamellae: (offset from the centre across the bands, width), at -32 degrees.
LAMELLAE = [(-18, 9), (0, 13), (17, 8)]


def grain(s, prefix="g"):
    bg, defs = background(s, prefix)
    outline = pts(*GRAIN)
    bands = "".join(f'<rect x="-40" y="{50 + o - w / 2}" width="180" height="{w}" fill="{s["lamella"]}"/>'
                    for o, w in LAMELLAE)
    body = (bg + f'<polygon points="{outline}" fill="{s["main"]}" stroke="{s["main"]}" '
            f'stroke-width="{CORNER}" stroke-linejoin="round"/>'
            f'<g clip-path="url(#{prefix}c)"><g transform="rotate(-32 50 50)">{bands}</g></g>')
    # The bands stop inside the rounded outline, so the clip is the outline grown by the stroke.
    clip = (f'<clipPath id="{prefix}c"><polygon points="{outline}"/>'
            f'<polygon points="{outline}" stroke-width="{CORNER}"/></clipPath>')
    return svg(body, defs + clip)


# The app icon (packaging/macos/icon/render-icon.cs) draws the same mirror.
def mirror(s, prefix="m"):
    bg, defs = background(s, prefix)
    lines = "".join(f'<path d="M 0 {y} L 50 {y + 24} L 100 {y}" fill="none" stroke="{s.get("lines", s["main"])}" '
                    f'stroke-width="7" stroke-linecap="butt"/>' for y in range(-40, 100, 14))
    body = (bg + f'<g clip-path="url(#{prefix}c)">{lines}</g>'
            f'<rect x="46" y="12" width="8" height="76" rx="4" fill="{s["boundary"]}"/>')
    return svg(body, defs + f'<clipPath id="{prefix}c"><circle cx="50" cy="50" r="36"/></clipPath>')


def laguerre(s, prefix="l"):
    seeds = [(28, 30, 17), (76, 28, 11), (54, 76, 14)]  # x, y, weight (radius)

    def axis(i, j):  # radical axis a·x + b·y = c of seeds i and j
        (x1, y1, r1), (x2, y2, r2) = seeds[i], seeds[j]
        return 2 * (x2 - x1), 2 * (y2 - y1), (x2 * x2 + y2 * y2 - r2 * r2) - (x1 * x1 + y1 * y1 - r1 * r1)

    a1, b1, c1 = axis(0, 1)
    a2, b2, c2 = axis(0, 2)
    det = a1 * b2 - a2 * b1
    vx, vy = (c1 * b2 - c2 * b1) / det, (a1 * c2 - a2 * c1) / det  # the radical centre

    def power(m, x, y):
        return (x - seeds[m][0]) ** 2 + (y - seeds[m][1]) ** 2 - seeds[m][2] ** 2

    def ray(i, j, k):  # the edge between cells i and j runs away from seed k
        a, b, _ = axis(i, j)
        n = math.hypot(a, b)
        dx, dy = -b / n, a / n
        px, py = vx + 200 * dx, vy + 200 * dy
        if power(k, px, py) < power(i, px, py):
            px, py = vx - 200 * dx, vy - 200 * dy
        return px, py

    e01, e02, e12 = ray(0, 1, 2), ray(0, 2, 1), ray(1, 2, 0)
    v = (vx, vy)
    c = s["cells"]
    body = (f'<g clip-path="url(#{prefix}c)">'
            f'<polygon points="{pts(v, e01, (-200, -200), (-200, 300), e02)}" fill="{c[0]}"/>'
            f'<polygon points="{pts(v, e01, (300, -200), (300, 300), e12)}" fill="{c[1]}"/>'
            f'<polygon points="{pts(v, e02, (-200, 300), (300, 300), e12)}" fill="{c[2]}"/>'
            f'<g stroke="{s["edge"]}" stroke-width="5">'
            + "".join(f'<line x1="{vx:.2f}" y1="{vy:.2f}" x2="{x:.2f}" y2="{y:.2f}"/>' for x, y in (e01, e02, e12))
            + "</g></g>"
            + "".join(f'<circle cx="{x}" cy="{y}" r="{r}" fill="none" stroke="{col}" stroke-width="5"/>'
                      for (x, y, r), col in zip(seeds, s["rings"])))
    return svg(body, f'<clipPath id="{prefix}c"><rect width="100" height="100"/></clipPath>')


MARKS = {"grain": grain, "mirror": mirror, "laguerre": laguerre}

if __name__ == "__main__":
    scheme = SCHEMES[sys.argv[1] if len(sys.argv) > 1 else "midnight"]
    here = pathlib.Path(__file__).resolve().parent
    for name, draw in MARKS.items():
        (here / f"{name}.svg").write_text(draw(scheme))
    print("wrote", ", ".join(f"{n}.svg" for n in MARKS), "in", scheme["name"])
