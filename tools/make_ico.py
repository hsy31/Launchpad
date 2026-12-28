# -*- coding: utf-8 -*-
"""PNG -> ICO（纯 BMP/DIB 条目），Windows 任务栏/资源管理器最稳的格式。

用法：python make_ico.py <源png> <输出ico> [尺寸列表，逗号分隔]
"""
import struct
import sys
from PIL import Image


def dib_entry(im, size):
    im = im.convert("RGBA").resize((size, size), Image.LANCZOS)
    px = im.tobytes("raw", "BGRA", 0, 1)          # 顶行在上
    rows = [px[y * size * 4:(y + 1) * size * 4] for y in range(size)]
    pixels = b"".join(reversed(rows))              # DIB 需要自下而上
    mask_row = ((size + 31) // 32) * 4
    mask = b"\x00" * (mask_row * size)
    hdr = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0,
                      len(pixels), 0, 0, 0, 0)
    return hdr + pixels + mask


def build_ico(src_png, out_ico, sizes=(16, 24, 32, 40, 48, 64, 128, 256)):
    base = Image.open(src_png).convert("RGBA")
    entries = [(s, dib_entry(base, s)) for s in sizes]
    n = len(entries)
    header = struct.pack("<HHH", 0, 1, n)
    offset = 6 + 16 * n
    dirs, blobs = b"", b""
    for s, blob in entries:
        dirs += struct.pack("<BBBBHHII", s if s < 256 else 0, s if s < 256 else 0,
                            0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
        blobs += blob
    data = header + dirs + blobs
    with open(out_ico, "wb") as f:
        f.write(data)
    return len(data)


def main():
    if len(sys.argv) < 3:
        print("用法: make_ico.py <源png> <输出ico> [16,32,48,256]")
        return
    sizes = (16, 24, 32, 40, 48, 64, 128, 256)
    if len(sys.argv) > 3:
        sizes = tuple(int(x) for x in sys.argv[3].split(","))
    n = build_ico(sys.argv[1], sys.argv[2], sizes)
    print("ico ok: %s (%d bytes, %d sizes)" % (sys.argv[2], n, len(sizes)))


if __name__ == "__main__":
    main()
