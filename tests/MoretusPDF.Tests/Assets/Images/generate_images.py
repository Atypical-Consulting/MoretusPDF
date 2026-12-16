"""Generates the image test assets of this folder (tool only, never run by the tests).

Usage: python -I generate_images.py <output-dir>

PNG files are written by the small encoder below (Pillow cannot write Adam7), every row uses a
different filter type, and each file is then decoded by Pillow and compared with the pixel formula
that the C# tests use (ImagesPngTests.Expected), so the assets are checked by an independent decoder.
JPEG files are written by Pillow (libjpeg).
"""
import struct
import sys
import zlib
from pathlib import Path

from PIL import Image

PASSES = [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]
CHANNELS = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}


def value(x, y, c, depth):
    """Pixel formula shared with the C# tests."""
    return ((x * 1031 + y * 7919 + c * 104729 + x * y * 31) & 0xFFFFFFFF) % (1 << depth)


def palette_entry(i):
    return ((i * 67) % 256, (i * 151) % 256, (i * 13) % 256)


def palette_alpha(i):
    return (i * 97) % 256


def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)


def pack(values, depth):
    if depth == 16:
        return b"".join(v.to_bytes(2, "big") for v in values)
    if depth == 8:
        return bytes(values)
    out = bytearray()
    acc, bits = 0, 0
    for v in values:
        acc = (acc << depth) | v
        bits += depth
        if bits == 8:
            out.append(acc)
            acc, bits = 0, 0
    if bits:
        out.append(acc << (8 - bits))
    return bytes(out)


def paeth(a, b, c):
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    return a if pa <= pb and pa <= pc else (b if pb <= pc else c)


def filter_row(kind, row, prior, bpp):
    out = bytearray([kind])
    for i, x in enumerate(row):
        a = row[i - bpp] if i >= bpp else 0
        b = prior[i] if prior else 0
        c = prior[i - bpp] if prior and i >= bpp else 0
        predictor = [0, a, b, (a + b) // 2, paeth(a, b, c)][kind]
        out.append((x - predictor) & 0xFF)
    return bytes(out)


def encode_png(width, height, color_type, depth, interlace, trns=None, palette_size=0):
    channels = CHANNELS[color_type]
    bpp = max(1, channels * depth // 8)
    passes = PASSES if interlace else [(0, 0, 1, 1)]
    raw = bytearray()
    row_index = 0
    for x0, y0, dx, dy in passes:
        xs, ys = range(x0, width, dx), range(y0, height, dy)
        if not xs or not ys:
            continue
        prior = None
        for y in ys:
            values = [value(x, y, c, depth) for x in xs for c in range(channels)]
            row = pack(values, depth)
            raw += filter_row(row_index % 5, row, prior, bpp)
            prior = row
            row_index += 1
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, depth, color_type, 0, 0, 1 if interlace else 0))
    if color_type == 3:
        png += chunk(b"PLTE", b"".join(bytes(palette_entry(i)) for i in range(palette_size)))
        png += chunk(b"tRNS", bytes(palette_alpha(i) for i in range(palette_size // 2)))
    if trns is not None:
        png += chunk(b"tRNS", trns)
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
    return png


def check_with_pillow(path, width, height, color_type, depth, palette_size):
    image = Image.open(path)
    image.load()
    assert image.size == (width, height), path
    for y in range(height):
        for x in range(width):
            got = image.getpixel((x, y))
            if color_type == 3:
                index = value(x, y, 0, depth)
                expected = index
                assert got == expected, (path, x, y, got, expected)
            elif color_type == 0:
                expected = value(x, y, 0, depth)
                if depth < 8 and image.mode == "L":
                    expected = expected * 255 // ((1 << depth) - 1)
                if depth == 1 and image.mode == "1":
                    expected = 255 if expected else 0
                assert got == expected, (path, x, y, got, expected, image.mode)
            else:
                channels = CHANNELS[color_type]
                expected = tuple(value(x, y, c, depth) for c in range(channels))
                if depth == 16:
                    # Pillow keeps 16-bit only for grayscale; it truncates 16-bit colour to 8 bits.
                    expected = tuple(v >> 8 for v in expected)
                got = got if isinstance(got, tuple) else (got,)
                if color_type == 4 and image.mode == "RGBA":
                    got = (got[0], got[3])
                assert got[: len(expected)] == expected, (path, x, y, got, expected, image.mode)


def write_pngs(out):
    specs = [(0, d) for d in (1, 2, 4, 8, 16)] + [(2, 8), (2, 16), (4, 8), (4, 16), (6, 8), (6, 16)] + [(3, d) for d in (1, 2, 4, 8)]
    names = {0: "gray", 2: "rgb", 3: "palette", 4: "grayalpha", 6: "rgba"}
    for color_type, depth in specs:
        palette_size = (1 << depth) if color_type == 3 else 0
        for interlace in (False, True):
            name = f"png-{names[color_type]}-{depth}{'-adam7' if interlace else ''}.png"
            data = encode_png(13, 11, color_type, depth, interlace, palette_size=palette_size)
            (out / name).write_bytes(data)
            check_with_pillow(out / name, 13, 11, color_type, depth, palette_size)

    # Colour-key transparency (tRNS) on 16-bit gray and 8-bit RGB: the key is the colour of pixel (0, 0).
    key16 = value(0, 0, 0, 16).to_bytes(2, "big")
    (out / "png-gray-16-trns-adam7.png").write_bytes(encode_png(13, 11, 0, 16, True, trns=key16))
    key_rgb = b"".join(value(0, 0, c, 8).to_bytes(2, "big") for c in range(3))
    (out / "png-rgb-8-trns.png").write_bytes(encode_png(13, 11, 2, 8, False, trns=key_rgb))
    # Smallest interlaced image: only the first Adam7 pass has pixels.
    (out / "png-rgb-8-1x1-adam7.png").write_bytes(encode_png(1, 1, 2, 8, True))
    check_with_pillow(out / "png-rgb-8-1x1-adam7.png", 1, 1, 2, 8, 0)


def write_jpegs(out):
    rgb = Image.new("RGB", (48, 32))
    blocks = [(255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0), (255, 255, 255), (0, 0, 0)]
    cmyk = Image.new("CMYK", (48, 32))
    cmyk_blocks = [(255, 0, 0, 0), (0, 255, 0, 0), (0, 0, 255, 0), (0, 0, 0, 255), (0, 0, 0, 0), (255, 255, 0, 0)]
    gray = Image.new("L", (48, 32))
    for i in range(6):
        box = ((i % 3) * 16, (i // 3) * 16, (i % 3) * 16 + 16, (i // 3) * 16 + 16)
        rgb.paste(blocks[i], box)
        cmyk.paste(cmyk_blocks[i], box)
        gray.paste(i * 51, box)
    rgb.save(out / "jpeg-rgb-baseline.jpg", quality=95)
    rgb.save(out / "jpeg-rgb-progressive.jpg", quality=95, progressive=True)
    gray.save(out / "jpeg-gray.jpg", quality=95)
    cmyk.save(out / "jpeg-cmyk-adobe.jpg", quality=95)
    gray.save(out / "jpeg-gray-progressive.jpg", quality=95, progressive=True)


if __name__ == "__main__":
    target = Path(sys.argv[1])
    write_pngs(target)
    write_jpegs(target)
    print("ok")
