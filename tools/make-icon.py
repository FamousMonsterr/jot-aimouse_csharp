"""Draws the app icon (a pill outline with three bars, Jot's glyph) and writes app.ico.
Usage: python tools/make-icon.py   (pure stdlib: PNG writer + ICO container)"""
import struct
import sys
import zlib

OUT = r"C:\Users\famou\AiMouseDictation\src\AiMouseDictation.App\app.ico"
BACKGROUND = (0x1E, 0x1F, 0x20)      # dark surface circle, so the white glyph is visible on any taskbar
GLYPH = (0xFF, 0xFF, 0xFF)


def png(size, rows):
    raw = b"".join(b"\x00" + bytes(r) for r in rows)

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def inside_rounded_rect(x, y, left, top, right, bottom, radius):
    if x < left or x > right or y < top or y > bottom:
        return False
    cx = min(max(x, left + radius), right - radius)
    cy = min(max(y, top + radius), bottom - radius)
    return (x - cx) ** 2 + (y - cy) ** 2 <= radius ** 2


def glyph_at(x, y):
    """Coordinates in a 18x18 design grid; returns True when the glyph covers the point."""
    # pill outline: rect (1, 3.5, 17, 14.5) with radius 5.5 and line width 1.5
    outer = inside_rounded_rect(x, y, 0.25, 2.75, 17.75, 15.25, 6.25)
    inner = inside_rounded_rect(x, y, 1.75, 4.25, 16.25, 13.75, 4.75)
    if outer and not inner:
        return True
    # three bars 1.8 wide at x = 5.1, 8.1, 11.1, centred on y = 9, heights 3.5, 6, 3.5, round caps
    for i, h in enumerate((3.5, 6.0, 3.5)):
        left = 5.1 + i * 3
        if inside_rounded_rect(x, y, left, 9 - h / 2, left + 1.8, 9 + h / 2, 0.9):
            return True
    return False


def render(size, supersample=4):
    rows = []
    big = size * supersample
    for py in range(size):
        row = bytearray()
        for px in range(size):
            bg_hits = glyph_hits = 0
            for sy in range(supersample):
                for sx in range(supersample):
                    x, y = px * supersample + sx + 0.5, py * supersample + sy + 0.5
                    cx, cy = big / 2, big / 2
                    on_bg = (x - cx) ** 2 + (y - cy) ** 2 <= (big / 2 - 0.5 * supersample) ** 2
                    gx = (x - big * 0.5) / (big / 20.0) + 9          # map the 18x18 grid into the circle with a margin
                    gy = (y - big * 0.5) / (big / 20.0) + 9
                    on_glyph = on_bg and glyph_at(gx, gy)
                    bg_hits += on_bg
                    glyph_hits += on_glyph
            total = supersample * supersample
            bg_a = bg_hits / total
            if bg_a <= 0:
                row += bytes((0, 0, 0, 0))
            else:
                g = glyph_hits / max(1, bg_hits)
                r = int(BACKGROUND[0] * (1 - g) + GLYPH[0] * g)
                gch = int(BACKGROUND[1] * (1 - g) + GLYPH[1] * g)
                b = int(BACKGROUND[2] * (1 - g) + GLYPH[2] * g)
                row += bytes((r, gch, b, int(255 * bg_a)))
        rows.append(row)
    return png(size, rows)


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [render(s, supersample=4 if s <= 64 else 2) for s in sizes]
data = b""
offset = 6 + 16 * len(images)
for s, image in zip(sizes, images):
    data += struct.pack("<BBBBHHII", s if s < 256 else 0, s if s < 256 else 0, 0, 0, 1, 32, len(image), offset)
    offset += len(image)
with open(OUT, "wb") as f:
    f.write(struct.pack("<HHH", 0, 1, len(images)) + data + b"".join(images))
print("icon written:", OUT, [len(i) for i in images], file=sys.stderr)
if "--png" in sys.argv:
    with open(sys.argv[sys.argv.index("--png") + 1], "wb") as f:
        f.write(images[-2])
