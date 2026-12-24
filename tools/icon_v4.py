#!/usr/bin/env python3
"""CheckinHub app icon v4 — Three-leaf Daymark (三叶合签).

Deterministic, original vector geometry drawn from the same cubic control points as
DaymarkArt in src/CheckinHub.Android/Ui/AnimatorUtil.cs. Generates Android adaptive layers,
legacy mipmaps, design masters and SVG sources. Only Pillow is required.

    python tools/icon_v4.py
    python tools/icon_v4.py --check
"""
from __future__ import annotations
import argparse
import hashlib
import math
import shutil
import sys
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
RES = ROOT / "src/CheckinHub.Android/Resources"
DOC = ROOT / "docs/design/app-icon-v4"
RENDERS = DOC / "renders"
PAPER = (243, 233, 215, 255)   # #F3E9D7 warm rice paper
PINE = (20, 61, 53, 255)       # #143D35 pine ink
SEAL = (200, 75, 49, 255)      # #C84B31 cinnabar accent
WHITE = (255, 255, 255, 255)
DENSITIES = {"mdpi": 1.0, "hdpi": 1.5, "xhdpi": 2.0, "xxhdpi": 3.0, "xxxhdpi": 4.0}
HUB_RADIUS = 2.9
TILE_RADIUS = 23.0
LEGACY_INSET = 2.0


def cubic(p0, p1, p2, p3, steps=36):
    out = []
    for i in range(1, steps + 1):
        t = i / steps
        u = 1.0 - t
        out.append((u**3 * p0[0] + 3 * u*u*t * p1[0] + 3 * u*t*t * p2[0] + t**3 * p3[0],
                    u**3 * p0[1] + 3 * u*u*t * p1[1] + 3 * u*t*t * p2[1] + t**3 * p3[1]))
    return out


def leaf_points():
    # Local coords: hub at (0,0), blade toward +x. Scale .68 matches DaymarkArt.BuildLeaf().
    s = 0.68
    segs = [
        ((0, 0), (7, -9.54), (19, -12.93), (31, -9.12)),
        ((31, -9.12), (37, -7.21), (42, -2.65), (46, 0)),
        ((46, 0), (42, 2.65), (37, 7.21), (31, 9.12)),
        ((31, 9.12), (19, 12.93), (7, 9.54), (0, 0)),
    ]
    pts = [(0.0, 0.0)]
    for seg in segs:
        pts += cubic(*seg)
    # drop duplicate joins, return points about the local origin at 108-viewBox scale
    return [(54.0 + x * s, 54.0 + y * s) for x, y in pts[:-1]]


LEAF = leaf_points()
# (rotation degrees clockwise on screen, colour). Pine blades first; cinnabar is the single accent.
BLADES = [(150.0, PINE), (-90.0, PINE), (30.0, SEAL)]


def rotate(points, deg):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    out = []
    for x, y in points:
        dx, dy = x - 54.0, y - 54.0
        out.append((54.0 + dx*c - dy*s, 54.0 + dx*s + dy*c))
    return out


def render(size: int, kind: str, ss: int | None = None) -> Image.Image:
    """Rasterise one layer at size x size px. Geometry is expressed in a 108-unit artboard."""
    if ss is None:
        ss = 8 if size <= 216 else (6 if size <= 512 else 4)
    big = size * ss
    k = big / 108.0
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    def scaled(points):
        return [(x * k, y * k) for x, y in points]

    if kind == "background":
        d.rectangle((0, 0, big - 1, big - 1), fill=PAPER)
        return img.resize((size, size), Image.Resampling.BOX)
    if kind in ("master", "legacy-square"):
        inset = 8.0 if kind == "master" else LEGACY_INSET
        d.rounded_rectangle((inset*k, inset*k, (108-inset)*k, (108-inset)*k),
                            radius=TILE_RADIUS*k, fill=PAPER)
    elif kind == "legacy-round":
        inset = LEGACY_INSET
        d.ellipse((inset*k, inset*k, (108-inset)*k, (108-inset)*k), fill=PAPER)

    # Mark and tile are rendered separately. The mark's alpha comes from an L mask with the hub
    # erased in the mask itself (drawing RGBA transparent over RGBA would alpha-blend, not knock out).
    marks = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    md = ImageDraw.Draw(marks)
    mask = Image.new("L", (big, big), 0)
    mk = ImageDraw.Draw(mask)
    for deg, color in BLADES:
        fill = color if kind in ("foreground", "master", "legacy-square", "legacy-round") else WHITE
        pts = scaled(rotate(LEAF, deg))
        md.polygon(pts, fill=fill)
        mk.polygon(pts, fill=255)
    cx, cy, r = 54.0*k, 54.0*k, HUB_RADIUS*k
    mk.ellipse((cx-r, cy-r, cx+r, cy+r), fill=0)
    marks.putalpha(mask)
    if kind in ("foreground", "monochrome"):
        img = marks
    else:
        img.alpha_composite(marks)
    return img.resize((size, size), Image.Resampling.BOX)

def f(v):
    return ("%.4f" % v).rstrip("0").rstrip(".")


def path_d():
    s = 0.68
    def p(x, y): return f(54.0 + x*s) + "," + f(54.0 + y*s)
    return ("M " + p(0,0) + " C " + p(7,-9.54) + " " + p(19,-12.93) + " " + p(31,-9.12) +
            " C " + p(37,-7.21) + " " + p(42,-2.65) + " " + p(46,0) +
            " C " + p(42,2.65) + " " + p(37,7.21) + " " + p(31,9.12) +
            " C " + p(19,12.93) + " " + p(7,9.54) + " " + p(0,0) + " Z")


def svg_document(kind: str) -> str:
    d = path_d()
    ns = 'xmlns="http://www.w3.org/2000/svg" viewBox="0 0 108 108" width="1024" height="1024"'
    mask = '  <defs><mask id="hub" maskUnits="userSpaceOnUse" x="0" y="0" width="108" height="108">\n    <rect width="108" height="108" fill="#fff"/><circle cx="54" cy="54" r="2.9" fill="#000"/>\n  </mask></defs>\n'
    title = '  <title>CheckinHub 三叶合签 / Three-leaf Daymark</title>\n  <desc>Original mark: three day-slips gather at one hub; one cinnabar leaf marks today. Flat fills only.</desc>\n'
    if kind == "background":
        return f'<svg {ns}>\n{title}  <rect width="108" height="108" fill="#F3E9D7"/>\n</svg>\n'
    tile = ""
    if kind in ("master", "legacy-square"):
        inset = 8 if kind == "master" else LEGACY_INSET
        w = 108 - 2*inset
        tile = f'  <rect x="{f(inset)}" y="{f(inset)}" width="{f(w)}" height="{f(w)}" rx="23" fill="#F3E9D7"/>\n'
    elif kind == "legacy-round":
        tile = '  <circle cx="54" cy="54" r="52" fill="#F3E9D7"/>\n'
    mono = kind == "monochrome"
    blades = ""
    for deg, col in BLADES:
        fill = "#FFFFFF" if mono else ("#%02X%02X%02X" % col[:3])
        blades += f'    <path d="{d}" fill="{fill}" transform="rotate({f(deg)} 54 54)"/>\n'
    return f'<svg {ns}>\n{title}{tile}{mask}  <g mask="url(#hub)">\n{blades}  </g>\n</svg>\n'


def sha(path: Path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def generate():
    DOC.mkdir(parents=True, exist_ok=True)
    RENDERS.mkdir(exist_ok=True)
    report = []
    for density, scale in DENSITIES.items():
        adir = RES / ("drawable-" + density)
        adir.mkdir(parents=True, exist_ok=True)
        for name, kind in (("ic_launcher_background.png", "background"),
                           ("ic_launcher_foreground.png", "foreground"),
                           ("ic_launcher_monochrome.png", "monochrome")):
            im = render(int(round(108 * scale)), kind, ss=12 if scale <= 1.5 else 8)
            im.save(adir / name, "PNG", optimize=True)
            report.append((adir / name).relative_to(ROOT))
        mdir = RES / ("mipmap-" + density)
        mdir.mkdir(parents=True, exist_ok=True)
        legacy = int(round(48 * scale))
        for name, kind in (("ic_launcher.png", "legacy-square"), ("ic_launcher_round.png", "legacy-round")):
            im = render(legacy, kind, ss=12 if legacy <= 96 else 8)
            im.save(mdir / name, "PNG", optimize=True)
            report.append((mdir / name).relative_to(ROOT))

    # Vector sources (exact artboard and cubic path used by the Android Canvas renderer).
    for name, kind in (("app-icon-master.svg", "master"),
                       ("ic_launcher_background.svg", "background"),
                       ("ic_launcher_foreground.svg", "foreground"),
                       ("ic_launcher_monochrome.svg", "monochrome"),
                       ("app-icon-legacy-square.svg", "legacy-square"),
                       ("app-icon-legacy-round.svg", "legacy-round")):
        (DOC / name).write_text(svg_document(kind), encoding="utf-8", newline="\n")

    # Design masters and actual-layer previews. Rendered independently at target size, not upscaled screenshots.
    render(1024, "master").save(RENDERS / "icon-master-1024.png", optimize=True)
    for name, kind, px in (("layer-background-432.png", "background", 432),
                           ("layer-foreground-432.png", "foreground", 432),
                           ("layer-monochrome-432.png", "monochrome", 432),
                           ("legacy-round-192.png", "legacy-round", 192)):
        render(px, kind).save(RENDERS / name, optimize=True)
    for px in (192, 144, 96, 72, 48):
        render(px, "legacy-square").save(RENDERS / ("legacy-square-%d.png" % px), optimize=True)
    return report


def check():
    failures = []
    expected = []
    for density, scale in DENSITIES.items():
        for name in ("ic_launcher_background.png", "ic_launcher_foreground.png", "ic_launcher_monochrome.png"):
            expected.append((f"src/CheckinHub.Android/Resources/drawable-{density}/{name}", int(round(108*scale)), name))
        for name in ("ic_launcher.png", "ic_launcher_round.png"):
            expected.append((f"src/CheckinHub.Android/Resources/mipmap-{density}/{name}", int(round(48*scale)), name))
    print("asset".ljust(82), "px".rjust(5), "mode", "alpha bbox", "corner", "center", "sha256")
    for rel, px, name in expected:
        p = ROOT / rel
        if not p.exists():
            failures.append("missing " + rel); continue
        im = Image.open(p)
        ok = im.size == (px, px) and im.mode == "RGBA"
        bbox = im.getchannel("A").getbbox()
        corner = im.getpixel((0, 0))
        center = im.getpixel((px//2, px//2))
        if not ok: failures.append("bad size/mode " + rel)
        if "monochrome" in name:
            if center[3] != 0: failures.append("hub not transparent in " + rel)
            data = list(im.get_flattened_data()) if hasattr(im, "get_flattened_data") else list(im.getdata())
            rgb = {c[:3] for c in data if c[3] > 0}
            if rgb != {(255,255,255)}: failures.append("mono not white mask " + rel)
        elif name.endswith("foreground.png"):
            if center[3] != 0: failures.append("hub not transparent in " + rel)
            if corner[3] != 0: failures.append("foreground not transparent at corner " + rel)
        elif name.endswith("background.png"):
            if corner != PAPER or center != PAPER: failures.append("background not flat paper " + rel)
        else:
            if corner[3] != 0: failures.append("legacy corner not transparent " + rel)
            # 48px mdpi: 2.9-unit hole is subpixel; allow ≤3/255 blend from antialiased neighbours.
            if center[3] != 255 or max(abs(center[i] - PAPER[i]) for i in range(3)) > 3:
                failures.append("legacy hub not paper " + rel)
        print(rel.ljust(82), str(px).rjust(5), im.mode.rjust(4), str(bbox).ljust(23), str(corner).ljust(20), str(center).ljust(20), sha(p)[:16])
    for rel in ("docs/design/app-icon-v4/app-icon-master.svg", "docs/design/app-icon-v4/ic_launcher_foreground.svg",
                "docs/design/app-icon-v4/renders/icon-master-1024.png"):
        p = ROOT / rel
        if not p.exists() or p.stat().st_size == 0: failures.append("missing docs " + rel)
        else: print(rel, p.stat().st_size, sha(p)[:16])
    if failures:
        print("FAIL: " + "; ".join(failures)); return 1
    print("PASS: 25 launcher PNGs (15 adaptive layers + 10 legacy), vector sources and design masters verified.")
    return 0


if __name__ == "__main__":
    ap = argparse.ArgumentParser(); ap.add_argument("--check", action="store_true"); a = ap.parse_args()
    if not a.check:
        generated = generate(); print("generated", len(generated), "Android PNG resources")
    sys.exit(check())
