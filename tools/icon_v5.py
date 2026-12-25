#!/usr/bin/env python3
"""CheckinHub v1.0.22 launcher art: 双签落印 / Two slips, one settled day.
Deterministic Pillow master. Same coordinates as Ui/AnimatorUtil.cs DaymarkArt.
Run from repo root: python tools/icon_v5.py   (add --check for read-only verification)
v4 is kept under docs/design/app-icon-v4 as history; do not run it over current assets.
"""
from pathlib import Path
from PIL import Image, ImageDraw
import argparse, hashlib, math

ROOT = Path(__file__).resolve().parent.parent
RES = ROOT / "src/CheckinHub.Android/Resources"
DOC = ROOT / "docs/design/app-icon-v5"
RENDERS = DOC / "renders"
PAPER = (243, 233, 215, 255)
PINE = (20, 61, 53, 255)
SEAL = (200, 75, 49, 255)
WHITE = (255, 255, 255, 255)
CLEAR = (255, 255, 255, 0)
TILE = (8.0, 8.0, 100.0, 100.0, 23.0)
REAR = (47.7, 54.0, 55.0, 12.5)
FRONT = (62.4, 54.0, 52.0, 11.5)
CHECK = [(48.8, 54.9), (57.8, 64.0), (75.6, 43.8)]
STROKE = 9.5
# Android adaptive icons reserve only the central 66/108 dp for essential art.
# Scale the two slips for foreground/monochrome so no launcher circle or squircle clips them;
# legacy raster icons keep the fuller optical size.
ADAPTIVE_SCALE = 0.74
DENSITIES = {"mdpi": 1.0, "hdpi": 1.5, "xhdpi": 2.0, "xxhdpi": 3.0, "xxxhdpi": 4.0}
KINDS = ("background", "foreground", "monochrome", "master", "legacy-square", "legacy-round")

def f(v): return ("%.4f" % v).rstrip("0").rstrip(".")

def around_hub(x, y, scale): return (54.0 + (x - 54.0) * scale, 54.0 + (y - 54.0) * scale)

def scaled_check(k, scale=1.0): return [(x * k, y * k) for x, y in (around_hub(px, py, scale) for px, py in CHECK)]

def draw_check(img, fill, erase=False, scale=1.0):
    w = img.width
    k = w / 108.0
    d = ImageDraw.Draw(img)
    pts = scaled_check(k, scale)
    d.line(pts, fill=fill, width=max(1, int(round(STROKE * scale * k))), joint="curve")
    r = STROKE * scale * k / 2.0
    for x, y in pts:
        d.ellipse((int(round(x-r)), int(round(y-r)), int(round(x+r)), int(round(y+r))), fill=fill)

def rotated_slip(size, spec, color, ss, scale=1.0):
    big = size * ss
    k = big / 108.0
    cx, cy, side, radius = spec
    cx, cy = around_hub(cx, cy, scale)
    side *= scale
    radius *= scale
    layer = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    half = side * k / 2.0
    d.rounded_rectangle((round(cx*k-half), round(cy*k-half), round(cx*k+half), round(cy*k+half)), radius=radius*k, fill=color)
    # Supersampled rotation about each slip centre. Pillow retains alpha while filtering.
    return layer.rotate(45.0, resample=Image.Resampling.BICUBIC, center=(cx*k, cy*k))

def render(size, kind, ss=8):
    big = size * ss
    k = big / 108.0
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    if kind == "background":
        return Image.new("RGBA", (big, big), PAPER).resize((size, size), Image.Resampling.LANCZOS)
    tile = kind in ("master", "legacy-square", "legacy-round")
    marks_only = kind in ("foreground", "monochrome")
    if tile:
        d = ImageDraw.Draw(img)
        if kind == "legacy-round":
            d.ellipse((2*k, 2*k, 106*k, 106*k), fill=PAPER)
        else:
            x0, y0, x1, y1, rad = TILE
            d.rounded_rectangle((x0*k, y0*k, x1*k, y1*k), radius=rad*k, fill=PAPER)
    mono = kind == "monochrome"
    mark_scale = ADAPTIVE_SCALE if marks_only else 1.0
    rear = rotated_slip(size, REAR, WHITE if mono else SEAL, ss, mark_scale)
    front = rotated_slip(size, FRONT, WHITE if mono else PINE, ss, mark_scale)
    img.alpha_composite(rear)
    img.alpha_composite(front)
    if mono:
        draw_check(img, CLEAR, erase=True, scale=mark_scale)
    else:
        # Cream ink: the settled check is paper-coloured on the pine slip.
        draw_check(img, PAPER, scale=mark_scale)
    return img.resize((size, size), Image.Resampling.LANCZOS)

def svg_document(kind):
    ns = "http://www.w3.org/2000/svg"
    out = [f"<svg xmlns={chr(34)}{ns}{chr(34)} viewBox={chr(34)}0 0 108 108{chr(34)} width={chr(34)}1024{chr(34)} height={chr(34)}1024{chr(34)}>"]
    out.append("  <title>CheckinHub 双签落印 / Two Slips, One Settled Day</title>")
    out.append("  <desc>Original launcher mark for a multi-game check-in hub: a vermilion rear day slip slides behind a pine front slip; one warm-paper check is stamped on top. Flat ink only.</desc>")
    if kind == "background":
        out.append("  <rect width={0} height={0} fill={1}/>".format(chr(34)+"108"+chr(34), chr(34)+"#F3E9D7"+chr(34)))
        return "\n".join(out + ["</svg>", ""])
    mono = kind == "monochrome"
    mark_scale = ADAPTIVE_SCALE if kind in ("foreground", "monochrome") else 1.0
    if kind in ("master", "legacy-square"):
        inset = 8 if kind == "master" else 2
        w = 108 - 2*inset
        out.append(f"  <rect x={chr(34)}{inset}{chr(34)} y={chr(34)}{inset}{chr(34)} width={chr(34)}{w}{chr(34)} height={chr(34)}{w}{chr(34)} rx={chr(34)}23{chr(34)} fill={chr(34)}#F3E9D7{chr(34)}/>")
    elif kind == "legacy-round":
        out.append("  <circle cx={0} cy={0} r={1} fill={2}/>".format(chr(34)+"54"+chr(34), chr(34)+"52"+chr(34), chr(34)+"#F3E9D7"+chr(34)))
    if mono:
        d = "M " + " L ".join(f"{f(x)},{f(y)}" for x,y in (around_hub(px, py, mark_scale) for px,py in CHECK))
        out.append("  <defs><mask id=cut maskUnits=userSpaceOnUse x=0 y=0 width=108 height=108><rect width=108 height=108 fill=#fff/><path d={0} fill=none stroke=#000 stroke-width={1} stroke-linecap=round stroke-linejoin=round/></mask></defs>".format(chr(34)+d+chr(34), f(STROKE*mark_scale)))
        out.append("  <g mask={0} fill={1}>".format(chr(34)+"url(#cut)"+chr(34), chr(34)+"#FFFFFF"+chr(34)))
    else:
        out.append("  <g>")
    for label, spec, color in (("rear day slip", REAR, "SEAL"), ("front day slip", FRONT, "PINE")):
        cx, cy, side, rad = spec
        cx, cy = around_hub(cx, cy, mark_scale)
        side *= mark_scale
        rad *= mark_scale
        paint = "#FFFFFF" if mono else ("#C84B31" if color == "SEAL" else "#143D35")
        out.append(f"    <!-- {label} -->")
        out.append(f"    <rect x={chr(34)}{f(cx-side/2)}{chr(34)} y={chr(34)}{f(cy-side/2)}{chr(34)} width={chr(34)}{f(side)}{chr(34)} height={chr(34)}{f(side)}{chr(34)} rx={chr(34)}{f(rad)}{chr(34)} fill={chr(34)}{paint}{chr(34)} transform={chr(34)}rotate(45 {f(cx)} {f(cy)}){chr(34)}/>")
    out.append("  </g>")
    if not mono:
        d = "M " + " L ".join(f"{f(x)},{f(y)}" for x,y in (around_hub(px, py, mark_scale) for px,py in CHECK))
        paint = "#FFFFFF" if kind == "foreground" else "#F3E9D7"
        stroke = "white"
        # Foreground is a self-contained coloured layer on the solid paper background.
        # Keep the check paper-coloured, not transparent: adaptive launchers composite it over Paper.
        paint = "#F3E9D7"
        out.append(f"  <path d={chr(34)}{d}{chr(34)} fill={chr(34)}none{chr(34)} stroke={chr(34)}{paint}{chr(34)} stroke-width={chr(34)}{f(STROKE*mark_scale)}{chr(34)} stroke-linecap={chr(34)}round{chr(34)} stroke-linejoin={chr(34)}round{chr(34)}/>")
    out.extend(["</svg>", ""])
    return "\n".join(out)

def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest()

def generate():
    DOC.mkdir(parents=True, exist_ok=True)
    RENDERS.mkdir(exist_ok=True)
    written = []
    for density, scale in DENSITIES.items():
        adir = RES / ("drawable-" + density)
        for name, kind in (("ic_launcher_background.png", "background"), ("ic_launcher_foreground.png", "foreground"), ("ic_launcher_monochrome.png", "monochrome")):
            px = int(round(108 * scale))
            im = render(px, kind, ss=12 if scale <= 1.5 else 8)
            im.save(adir / name, "PNG", optimize=True)
            written.append(adir / name)
        mdir = RES / ("mipmap-" + density)
        for name, kind in (("ic_launcher.png", "legacy-square"), ("ic_launcher_round.png", "legacy-round")):
            px = int(round(48 * scale))
            im = render(px, kind, ss=12 if px <= 96 else 8)
            im.save(mdir / name, "PNG", optimize=True)
            written.append(mdir / name)
    for name, kind in (("app-icon-master.svg", "master"), ("ic_launcher_background.svg", "background"), ("ic_launcher_foreground.svg", "foreground"), ("ic_launcher_monochrome.svg", "monochrome"), ("app-icon-legacy-square.svg", "legacy-square"), ("app-icon-legacy-round.svg", "legacy-round")):
        (DOC / name).write_text(svg_document(kind), encoding="utf-8", newline="\n")
    render(1024, "master", ss=4).save(RENDERS / "icon-master-1024.png", optimize=True)
    for name, kind, px in (("layer-background-432.png", "background", 432), ("layer-foreground-432.png", "foreground", 432), ("layer-monochrome-432.png", "monochrome", 432), ("legacy-round-192.png", "legacy-round", 192)):
        render(px, kind, ss=8).save(RENDERS / name, optimize=True)
    for px in (192, 144, 96, 72, 48):
        render(px, "legacy-square", ss=8).save(RENDERS / ("legacy-square-%d.png" % px), optimize=True)
    # Real compositing preview of the adaptive layers inside Android's 72 dp viewport.
    circle = Image.new("RGBA", (432, 432), (0, 0, 0, 0))
    bg = render(432, "background", ss=1)
    fg = render(432, "foreground", ss=8)
    bg.alpha_composite(fg)
    mask = Image.new("L", (432, 432), 0)
    ImageDraw.Draw(mask).ellipse((72, 72, 360, 360), fill=255)
    bg.putalpha(mask)
    bg.save(RENDERS / "adaptive-circle-432.png", optimize=True)
    print("generated", len(written), "launcher PNGs; v5 masters and renders in", DOC.relative_to(ROOT))

def check():
    failures = []
    expected = []
    for density, scale in DENSITIES.items():
        for name in ("ic_launcher_background.png", "ic_launcher_foreground.png", "ic_launcher_monochrome.png"):
            expected.append((f"src/CheckinHub.Android/Resources/drawable-{density}/{name}", int(round(108*scale)), name))
        for name in ("ic_launcher.png", "ic_launcher_round.png"):
            expected.append((f"src/CheckinHub.Android/Resources/mipmap-{density}/{name}", int(round(48*scale)), name))
    for rel, px, name in expected:
        p = ROOT / rel
        if not p.exists(): failures.append("missing " + rel); continue
        im = Image.open(p)
        if im.size != (px, px) or im.mode != "RGBA": failures.append("bad size/mode " + rel)
        corner = im.getpixel((0, 0)); center = im.getpixel((px//2, px//2))
        if name.endswith("background.png"):
            if corner != PAPER or center != PAPER: failures.append("background not solid warm paper " + rel)
        elif name.endswith("monochrome.png"):
            rgb = {c[:3] for c in im.getdata() if c[3] > 0}
            if rgb != {(255,255,255)}: failures.append("monochrome is not pure white alpha mask " + rel)
            if corner[3] != 0: failures.append("monochrome corner not transparent " + rel)
            cut = around_hub(75.6, 43.8, ADAPTIVE_SCALE)
            if im.getpixel((round(px*cut[0]/108), round(px*cut[1]/108)))[3] > 8: failures.append("monochrome check not cut out " + rel)
        elif name.endswith("foreground.png"):
            if corner[3] != 0: failures.append("foreground corner not transparent " + rel)
            # Front pine and rear vermilion are visible on both sides of the composite.
            rear_pixel = im.getpixel((round(px*around_hub(15,54,ADAPTIVE_SCALE)[0]/108), round(px*around_hub(15,54,ADAPTIVE_SCALE)[1]/108)))
            if rear_pixel[0] < 130 or rear_pixel[3] < 245: failures.append("vermilion rear slip missing at left " + rel)
            front_pixel = im.getpixel((round(px*around_hub(70,34,ADAPTIVE_SCALE)[0]/108), round(px*around_hub(70,34,ADAPTIVE_SCALE)[1]/108)))
            if front_pixel[1] > 100 or front_pixel[3] < 245: failures.append("pine front slip missing at hub " + rel)
            check_pixel = im.getpixel((round(px*around_hub(57.8,64,ADAPTIVE_SCALE)[0]/108), round(px*around_hub(57.8,64,ADAPTIVE_SCALE)[1]/108)))
            if check_pixel[0] < 210 or check_pixel[3] < 245: failures.append("cream check ink missing " + rel)
        else:
            if corner[3] != 0: failures.append("legacy corner not transparent " + rel)
            if center[3] < 245: failures.append("legacy paper tile missing " + rel)
        print(rel.ljust(82), str(px).rjust(4), "RGBA", sha(p)[:16])
    for name in ("app-icon-master.svg", "ic_launcher_background.svg", "ic_launcher_foreground.svg", "ic_launcher_monochrome.svg", "app-icon-legacy-square.svg", "app-icon-legacy-round.svg"):
        p = DOC / name
        if not p.exists() or p.stat().st_size == 0: failures.append("missing or empty " + str(p))
    m = RENDERS / "icon-master-1024.png"
    if not m.exists() or Image.open(m).size != (1024,1024): failures.append("missing or bad master render")
    # Adaptive safe-zone: every non-transparent mark pixel must stay within 33/108 dp of centre.
    for density, scale in DENSITIES.items():
        im = Image.open(RES / ("drawable-" + density) / "ic_launcher_foreground.png").convert("RGBA")
        px = im.width
        alpha = im.getchannel("A")
        radius = max(math.hypot((x + .5 - px/2)*108/px, (y + .5 - px/2)*108/px) for y in range(px) for x in range(px) if alpha.getpixel((x,y)) > 0)
        if radius > 33.0: failures.append(f"foreground exceeds adaptive safe zone at {density}: radius {radius:.2f}dp")
        print(("adaptive safe-zone " + density).ljust(82), f"max radius {radius:.2f}/33 dp")
    if failures:
        print("FAIL: " + "; ".join(failures)); return 1
    print("PASS: 25 launcher PNGs (15 adaptive layers + 10 legacy), 6 vector sources and master render verified.")
    return 0

if __name__ == "__main__":
    ap = argparse.ArgumentParser(); ap.add_argument("--check", action="store_true"); a = ap.parse_args()
    if not a.check: generate()
    raise SystemExit(check())
