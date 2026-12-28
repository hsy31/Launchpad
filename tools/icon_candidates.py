# -*- coding: utf-8 -*-
"""启动台图标候选生成器：一次出 4 个方案，拼成对比图。
只画 1024 画布，最终由 build_ico() 打包成 BMP 条目的 .ico。
"""
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

S = 1024
SS = 2                      # 超采样倍数
W = S * SS
TOP = (24, 32, 52)
BOTTOM = (7, 9, 15)
BLUE = (86, 128, 255)
LIGHT = (214, 230, 255)
TEAL = (64, 210, 190)
VIOLET = (150, 120, 255)


def vgrad(size, top, bottom):
    h = size[1]
    t = np.linspace(0, 1, h)[:, None]
    arr = np.zeros((h, size[0], 3), dtype=np.float32)
    for i in range(3):
        arr[:, :, i] = top[i] + (bottom[i] - top[i]) * t
    return Image.fromarray(arr.astype(np.uint8), "RGB")


def radial(size, center, radius, color, peak=255):
    w, h = size
    y, x = np.mgrid[0:h, 0:w]
    d = np.sqrt((x - center[0]) ** 2 + (y - center[1]) ** 2) / radius
    a = np.clip(1 - d, 0, 1) ** 2 * peak
    layer = np.zeros((h, w, 4), dtype=np.uint8)
    layer[:, :, 0] = color[0]
    layer[:, :, 1] = color[1]
    layer[:, :, 2] = color[2]
    layer[:, :, 3] = a.astype(np.uint8)
    return Image.fromarray(layer, "RGBA")


def rounded(size, radius, fill=None, outline=None, width=0):
    img = Image.new("RGBA", size, (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], radius=radius,
                        fill=fill, outline=outline, width=width)
    return img


def base_plate(size):
    """深色圆角底板 + 内外光效"""
    mask_src = rounded((size, size), int(size * 0.232), fill=(255, 255, 255, 255))
    mask = mask_src.split()[3]
    grad = vgrad((size, size), TOP, BOTTOM).convert("RGBA")
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    img.paste(grad, (0, 0), mask)
    img.alpha_composite(radial((size, size), (int(size * 0.30), int(size * 0.22)),
                               int(size * 0.55), (70, 110, 200), peak=70))
    img.alpha_composite(radial((size, size), (int(size * 0.78), int(size * 0.86)),
                               int(size * 0.45), (40, 90, 190), peak=55))
    # 外描边
    img.alpha_composite(rounded((size, size), int(size * 0.232),
                                outline=(255, 255, 255, 46), width=max(1, int(size * 0.006))))
    # 左上高光弧
    arc = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ad = ImageDraw.Draw(arc)
    ad.arc([int(size * 0.03), int(size * 0.03), int(size * 0.97), int(size * 0.97)],
           start=155, end=250, fill=(255, 255, 255, 120), width=max(1, int(size * 0.008)))
    arc = arc.filter(ImageFilter.GaussianBlur(size * 0.004))
    img.alpha_composite(arc)
    return img


def scheme_halo(size):
    """方案 1：同心光环 + 中心亮点"""
    img = base_plate(size)
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    c = size / 2
    rings = [(0.345, 26, 255), (0.255, 20, 210), (0.165, 14, 170)]
    for i, (r, wd, a) in enumerate(rings):
        box = [c - size * r, c - size * r, c + size * r, c + size * r]
        d.arc(box, start=200 + i * 8, end=520 - i * 12,
              fill=(130, 168, 255, a), width=int(size * wd / 1024))
    layer = layer.filter(ImageFilter.GaussianBlur(size * 0.004))
    img.alpha_composite(layer)
    # 中心亮核
    img.alpha_composite(radial((size, size), (int(c), int(c)), int(size * 0.17),
                               (200, 225, 255), peak=255))
    core = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(core).ellipse(
        [c - size * 0.075, c - size * 0.075, c + size * 0.075, c + size * 0.075],
        fill=(255, 255, 255, 245))
    img.alpha_composite(core.filter(ImageFilter.GaussianBlur(size * 0.006)))
    return img


def scheme_cards(size):
    """方案 2：三层斜叠卡片"""
    img = base_plate(size)
    w, h = int(size * 0.44), int(size * 0.30)
    specs = [(-11, -0.055, -0.045, (120, 160, 255, 130)),
             (-3, 0.0, 0.0, (150, 185, 255, 175)),
             (7, 0.055, 0.045, None)]
    for ang, dx, dy, col in specs:
        if col is None:
            card = vgrad((w, h), LIGHT, BLUE).convert("RGBA")
            mask = rounded((w, h), int(h * 0.26)).split()[3]
            card.putalpha(mask)
        else:
            card = rounded((w, h), int(h * 0.26), fill=col)
        card = card.rotate(ang, resample=Image.BICUBIC, expand=True)
        px = int((size - card.width) / 2 + dx * size)
        py = int((size - card.height) / 2 + dy * size)
        # 投影
        shadow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        shadow.paste((0, 0, 0, 150), (px, py + int(size * 0.015)), card.split()[3])
        shadow = shadow.filter(ImageFilter.GaussianBlur(size * 0.018))
        img.alpha_composite(shadow)
        img.alpha_composite(card, (px, py))
    return img


def scheme_play(size):
    """方案 3：玻璃启动三角"""
    img = base_plate(size)
    tri_mask = Image.new("L", (size, size), 0)
    pts = [(size * 0.375, size * 0.275),
           (size * 0.375, size * 0.725),
           (size * 0.735, size * 0.5)]
    ImageDraw.Draw(tri_mask).polygon(pts, fill=255)
    tri_mask = tri_mask.filter(ImageFilter.GaussianBlur(size * 0.006))
    tri = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    tri.paste(vgrad((size, size), (255, 255, 255), (170, 200, 255)).convert("RGBA"),
              (0, 0), tri_mask)
    # 外发光
    glow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    glow.paste((120, 160, 255, 190), (0, 0), tri_mask)
    glow = glow.filter(ImageFilter.GaussianBlur(size * 0.045))
    img.alpha_composite(glow)
    img.alpha_composite(glow)
    img.alpha_composite(tri)
    return img


def scheme_hex(size):
    """方案 4：双层六边形（呼应旧图标）"""
    img = base_plate(size)
    c = size / 2
    def hexpts(r, rot=0):
        import math
        return [(c + r * math.cos(math.radians(60 * i + rot)),
                 c + r * math.sin(math.radians(60 * i + rot))) for i in range(6)]
    layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.polygon(hexpts(size * 0.33), outline=(140, 178, 255, 235))
    d.line(hexpts(size * 0.33) + [hexpts(size * 0.33)[0]],
           fill=(140, 178, 255, 235), width=int(size * 0.030))
    d.line(hexpts(size * 0.20) + [hexpts(size * 0.20)[0]],
           fill=(110, 150, 240, 150), width=int(size * 0.018))
    glow = layer.filter(ImageFilter.GaussianBlur(size * 0.03))
    img.alpha_composite(glow)
    img.alpha_composite(layer)
    img.alpha_composite(radial((size, size), (int(c), int(c)), int(size * 0.22),
                               (90, 140, 255), peak=90))
    return img


SCHEMES = [
    ("1-光环", scheme_halo),
    ("2-层叠卡", scheme_cards),
    ("3-玻璃三角", scheme_play),
    ("4-六边形", scheme_hex),
]


def main():
    out_dir = r"D:\dsh\app-launcher\build\icons"
    os.makedirs(out_dir, exist_ok=True)
    finals = []
    for name, fn in SCHEMES:
        big = fn(W)
        img = big.resize((S, S), Image.LANCZOS)
        path = os.path.join(out_dir, name.split("-")[0] + ".png")
        img.save(path)
        finals.append((name, img, path))
        print("saved", path)

    # 对比图
    pad = 40
    cell = 256
    sheet = Image.new("RGB", (pad + len(finals) * (cell + pad), cell + pad * 2 + 30), (18, 20, 26))
    from PIL import ImageFont
    try:
        font = ImageFont.truetype(r"C:\Windows\Fonts\msyh.ttc", 24)
    except Exception:
        font = ImageFont.load_default()
    d = ImageDraw.Draw(sheet)
    for i, (name, img, _) in enumerate(finals):
        t = img.resize((cell, cell), Image.LANCZOS)
        x = pad + i * (cell + pad)
        sheet.paste(t, (x, pad), t)
        d.text((x + 6, cell + pad + 4), name, font=font, fill=(190, 195, 210))
    sheet.save(r"D:\dsh\icon-candidates.png")
    print("sheet -> D:\\dsh\\icon-candidates.png")


if __name__ == "__main__":
    main()
