# -*- coding: utf-8 -*-
"""Launchpad clear liquid-glass icon generator with a colored center emblem.

The glass body is genuinely translucent: most interior pixels carry only a
little alpha, thicker curved rims catch cyan/white light, and the background
shows through the body. Colour pools and wet highlights are composited in
premultiplied RGBA, then supersampled down to the master. The old white orbit
mark is gone; the center is now four glossy, saturated app tiles (ice blue,
violet, coral and mint) with a soft contact shadow.

Usage (needs Pillow + numpy):
    python tools\\make_launchpad_icon.py

Outputs: public/launchpad-icon.png, icon/launchpad.ico, icon/launchpad-clear.ico,
         icon/launchpad-liquid.ico, icon/launchpad-color.ico,
         public/launchpad-icon.ico, public/favicon.ico
The ICOs store 32-bit DIB frames (not PNG-in-ICO) so Explorer, the taskbar
and Launchpad.cs can all read the same icon on this machine.
"""
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

S = 2048
ROOT = Path(__file__).resolve().parent.parent
PUBLIC = ROOT / "public"
ICON_DIR = ROOT / "icon"


def smoothstep(lo, hi, v):
    t = np.clip((v - lo) / (hi - lo), 0, 1)
    return t * t * (3 - 2 * t)


def over(pm, alpha, rgb, layer_alpha):
    """Source-over one RGBA layer on a premultiplied floating-point canvas."""
    a = np.clip(layer_alpha, 0, 1).astype(np.float32)
    rgb = np.asarray(rgb, np.float32)
    pm = pm * (1 - a[..., None]) + rgb * a[..., None]
    alpha = alpha * (1 - a) + a
    return pm, alpha


def down_premult(pm, alpha, size):
    """Resize premultiplied RGBA without dark fringes, then return straight RGBA."""
    out_a = np.asarray(Image.fromarray(np.round(np.clip(alpha, 0, 1) * 255).astype(np.uint8), "L")
                       .resize((size, size), Image.LANCZOS), np.float32) / 255.0
    chans = []
    for i in range(3):
        p = np.round(np.clip(pm[..., i] / 255.0, 0, 1) * 255).astype(np.uint8)
        chans.append(np.asarray(Image.fromarray(p, "L").resize((size, size), Image.LANCZOS),
                                np.float32) / 255.0)
    prem_out = np.stack(chans, axis=-1)
    rgb_out = np.where(out_a[..., None] > 1e-5, prem_out / np.maximum(out_a[..., None], 1e-5), 0)
    rgba = np.dstack([np.clip(rgb_out * 255, 0, 255), np.clip(out_a * 255, 0, 255)]).round().astype(np.uint8)
    return Image.fromarray(rgba, "RGBA")


# ---------------------------------------------------------------- geometry
yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
xx += 0.5
yy += 0.5
xn = xx / S
yn = yy / S
C = S / 2.0

half = 0.4705 * S          # rounded-square body, almost filling the canvas
radius = 0.253 * S         # large continuous-corner-like curvature
qx = np.abs(xx - C) - (half - radius)
qy = np.abs(yy - C) - (half - radius)
sdf = np.minimum(np.maximum(qx, qy), 0) + np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qy, 0) ** 2) - radius
del qx, qy
inside = np.clip(-sdf, 0, None)       # px inward from the outer edge
body = np.clip(0.5 - sdf, 0, 1)      # antialiased silhouette mask
del sdf

pm = np.zeros((S, S, 3), np.float32)  # premultiplied linear-ish sRGB floats
alpha = np.zeros((S, S), np.float32)

# v4: thin smoked-blue glass. The tint is darker and cooler than the milky orb,
# so desktop colours stay visible through a clear pane, not a pale frost.
stops = [(0.00, (116, 194, 238)), (0.50, (146, 201, 239)), (1.00, (172, 166, 242))]
t = np.clip((xn * 0.5299 + yn * 0.8480) / (0.5299 + 0.8480), 0, 1)
glass_tint = np.zeros((S, S, 3), np.float32)
for k in range(3):
    glass_tint[..., k] = np.interp(t, [s[0] for s in stops], [s[1][k] for s in stops])
del t

# Thin in the middle, slightly thicker toward the curved perimeter.
thickness = 1 - np.exp(-((inside / (0.095 * S)) ** 1.40))
base_a = (0.108 + 0.040 * yn + 0.065 * thickness) * body
pm, alpha = over(pm, alpha, glass_tint, base_a)
del thickness, base_a, glass_tint

# Refracted coloured light drifting inside the clear slab (low opacity only).
def pool(cx, cy, rx, ry, rgb, strength):
    global pm, alpha
    a = strength * np.exp(-(((xn - cx) / rx) ** 2 + ((yn - cy) / ry) ** 2)) * body
    pm, alpha = over(pm, alpha, rgb, a)

pool(0.19, 0.24, 0.31, 0.25, (116, 224, 250), 0.054)     # icy aqua upper-left
pool(0.82, 0.80, 0.32, 0.29, (184, 140, 255), 0.062)     # orchid lower-right
pool(0.20, 0.78, 0.25, 0.22, (136, 232, 246), 0.030)     # cool caustic lower-left

# ---------------------------------------------------------------- glass thickness / curved inner walls
# Soft deeper-blue shaded wall on the lower/right side: this is transmitted
# colour, not a fill — alpha peaks around 15% at the bevel and fades inward.
near = np.exp(-(inside / (0.060 * S)) ** 1.30) * body
depth_dir = smoothstep(0.38, 0.985, 0.40 * xn + 0.60 * yn)
pm, alpha = over(pm, alpha, (48, 84, 178), 0.105 * near * depth_dir)
del near, depth_dir

# Lavender secondary reflection following the lower-right glass wall.
band2 = np.exp(-((inside / S - 0.033) / 0.0185) ** 2) * body
br = smoothstep(0.48, 0.94, 0.46 * xn + 0.54 * yn)
wall_tint = np.zeros((S, S, 3), np.float32)
wall_tint[..., 0] = 214 + 30 * (1 - br)
wall_tint[..., 1] = 197 + 42 * (1 - br)
wall_tint[..., 2] = 255
pm, alpha = over(pm, alpha, wall_tint, 0.115 * band2 * (0.20 + 0.80 * br))
del band2, br, wall_tint

# ---------------------------------------------------------------- polished luminous rim
# A broad icy/white bevel catches light from upper-left; the lower-right side
# stays thinner and lavender rather than turning opaque.
diag = smoothstep(0.10, 0.92, 0.55 * xn + 0.45 * yn)
lightness = 1 - diag
band = np.exp(-((inside / S - 0.0105) / 0.0100) ** 2) * body
rim_rgb = np.zeros((S, S, 3), np.float32)
rim_rgb[..., 0] = 207 + 38 * lightness
rim_rgb[..., 1] = 190 + 62 * lightness
rim_rgb[..., 2] = 255
pm, alpha = over(pm, alpha, rim_rgb, band * (0.135 + 0.335 * lightness))
del band, rim_rgb

# Hairline outer specular: bright enough to trace the silhouette on dark
# surfaces without enclosing it in a solid border.
edge = np.exp(-((inside / S - 0.0020) / 0.0035) ** 2) * body
pm, alpha = over(pm, alpha, (250, 253, 255), edge * (0.22 + 0.42 * lightness))
del edge, lightness, diag

# ---------------------------------------------------------------- broad wet highlights
# Soft window-like dome glow across the top; mostly transmitted white.
cx, cy, rx, ry, ang = 0.28, 0.150, 0.50, 0.265, np.deg2rad(-16)
dx, dy = xn - cx, yn - cy
u = dx * np.cos(ang) + dy * np.sin(ang)
v = -dx * np.sin(ang) + dy * np.cos(ang)
rr = np.sqrt((u / rx) ** 2 + (v / ry) ** 2)
hot = np.exp(-(rr / 0.41) ** 2)
pm, alpha = over(pm, alpha, (248, 253, 255), 0.170 * hot * body)
del dx, dy, u, v, rr, hot

# Wide gelatinous top sheen, like light sliding over a curved water drop.
elx, ely, erx, ery = 0.47, 0.205, 0.345, 0.165
ed = np.sqrt(((xn - elx) / erx) ** 2 + ((yn - ely) / ery) ** 2)
dome = np.exp(-((ed - 0.42) / 0.31) ** 2) * smoothstep(0.38, 0.92, 1 - yn)
pm, alpha = over(pm, alpha, (255, 255, 255), 0.068 * dome * body)
del ed, dome

# Small pearly glint inside the upper-left lip.
glint = np.exp(-(((xn - 0.165) / 0.070) ** 2 + ((yn - 0.205) / 0.045) ** 2))
pm, alpha = over(pm, alpha, (255, 255, 255), 0.135 * glint * body)
del glint

# ---------------------------------------------------------------- clear-edge halo? none: outside stays alpha 0

# ---------------------------------------------------------------- luminous four-tile emblem
# The old white orbit mark is removed completely. The center is now a rich,
# opaque four-app tile grid, floating above the clear glass with a soft contact
# shadow. Each tile is its own glossy colour gradient so the mark still reads
# at 16 px (four distinct colour pixels) and at taskbar sizes.
tile = 0.224 * S
gap = 0.041 * S
step = tile + gap
corner = 0.307 * tile
tiles = [
    # cx offset, cy offset, light edge, deep edge
    (-step / 2, -step / 2, (101, 231, 255), (40, 112, 247)),   # ice blue
    ( step / 2, -step / 2, (226, 167, 255), (130, 87, 244)),   # orchid violet
    (-step / 2,  step / 2, (255, 196, 102), (255, 98, 131)),   # amber coral
    ( step / 2,  step / 2, (117, 248, 213), (21, 169, 178)),   # mint teal
]
layers = []
union = np.zeros((S, S), np.float32)
for offx, offy, light, deep in tiles:
    tx, ty = C + offx, C + offy
    qx = np.abs(xx - tx) - (tile / 2 - corner)
    qy = np.abs(yy - ty) - (tile / 2 - corner)
    sdf = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - corner
    mask = np.clip(0.5 - sdf, 0, 1)
    layers.append((tx, ty, light, deep, mask))
    union = np.maximum(union, mask)

# One soft drop shadow under the whole emblem keeps it seated on the glass.
shadow_img = Image.fromarray(np.round(union * 255).astype(np.uint8), "L")
shadow_img = shadow_img.filter(ImageFilter.GaussianBlur(0.030 * S))
shadow_blur = np.asarray(shadow_img, np.float32) / 255.0
drop = np.zeros_like(shadow_blur)
shift = int(round(0.025 * S))
drop[shift:, :] = shadow_blur[:-shift, :]
pm, alpha = over(pm, alpha, (9, 19, 43), 0.500 * drop)
del shadow_img, shadow_blur, drop, union

# Jewel-like tile shading: saturated diagonal gradient plus a curved wet
# highlight in the upper-left of every tile. A restrained inner rim reflects
# the tile colour instead of adding any more white glyph strokes.
for tx, ty, light, deep, mask in layers:
    lx = (xx - tx) / tile
    ly = (yy - ty) / tile
    t = np.clip(0.50 + 0.47 * (0.46 * lx + 0.79 * ly), 0, 1)
    lrgb = np.asarray(light, np.float32)
    drgb = np.asarray(deep, np.float32)
    rgb = lrgb * (1 - t[..., None]) + drgb * t[..., None]
    hl = np.exp(-(((lx + 0.105) / 0.300) ** 2 + ((ly + 0.185) / 0.155) ** 2))
    rgb = rgb + (255 - rgb) * (0.43 * hl[..., None])
    # Saturated darkening near the lower-right gives the coloured tiles depth.
    depth = np.clip((lx * 0.42 + ly * 0.68 + 0.12), 0, 1)
    rgb = rgb * (1 - 0.12 * depth[..., None])
    pm, alpha = over(pm, alpha, rgb, 0.985 * mask)
    del mask, lx, ly, t, rgb, hl, depth
del layers, tiles, xx, yy

# ---------------------------------------------------------------- downsample & save
out_a = np.clip(alpha, 0, 1)
rgb_straight = pm / np.maximum(out_a[..., None], 1e-5)
master = down_premult(rgb_straight * out_a[..., None], out_a, 1024)
PUBLIC.mkdir(parents=True, exist_ok=True)
ICON_DIR.mkdir(parents=True, exist_ok=True)

master_path = PUBLIC / "launchpad-icon.png"
master.save(master_path, optimize=True)
a8 = np.asarray(master.getchannel("A"), np.float32) / 255.0
print("saved", master_path, master.size)
print("alpha: center %.3f, mean inside %.3f, opaque %.1f%%, fully clear %.1f%%" %
      (a8[512, 512], a8[a8 > 0.02].mean(), (a8 >= .98).mean() * 100, (a8 == 0).mean() * 100))

# Multi-resolution Windows icon. bitmap_format="bmp" is essential: Pillow's
# default would emit PNG-compressed entries, which the taskbar rejects here.
ICO_SIZES = [(16, 16), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)]
# launchpad-clear.ico is the fresh path used by the desktop shortcut (Explorer
# caches icons by path + size, so a new name makes the change appear at once).
# launchpad.ico stays the stable runtime path loaded by Launchpad.cs.
for path in (ICON_DIR / "launchpad.ico", ICON_DIR / "launchpad-clear.ico",
             ICON_DIR / "launchpad-liquid.ico", ICON_DIR / "launchpad-color.ico",
             PUBLIC / "launchpad-icon.ico", PUBLIC / "favicon.ico"):
    master.save(path, format="ICO", bitmap_format="bmp", sizes=ICO_SIZES)
    print("saved", path, path.stat().st_size, "bytes")
