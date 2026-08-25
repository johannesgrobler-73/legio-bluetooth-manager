#!/usr/bin/env python3
"""Generate the btflick tray icons.

Kept as a script rather than committing opaque binaries: the icons are a
handful of lines, and regenerating them beats hand-editing an .ico.

Draws the Bluetooth rune as a single polyline, supersampled 4x for smooth
edges, into a multi-resolution .ico so Windows picks the right size per DPI.

Usage: python scripts/make-icons.py [output_dir]
"""
import struct
import sys
from pathlib import Path

SIZES = (16, 24, 32, 48, 64)
SS = 4  # supersample factor

# The Bluetooth rune as a normalised polyline, in the standard construction.
GLYPH = [
    (0.26, 0.31), (0.72, 0.70), (0.50, 0.93),
    (0.50, 0.07), (0.72, 0.30), (0.26, 0.69),
]

ACTIVE = (0x2F, 0x9B, 0xFF)   # bright blue - at least one device connected
IDLE = (0x9A, 0xA4, 0xB2)     # muted grey - nothing connected


def draw_line(cov, w, x0, y0, x1, y1, half):
    """Accumulate coverage for a round-capped line segment."""
    lo_x = max(0, int(min(x0, x1) - half - 1))
    hi_x = min(w - 1, int(max(x0, x1) + half + 1))
    lo_y = max(0, int(min(y0, y1) - half - 1))
    hi_y = min(w - 1, int(max(y0, y1) + half + 1))

    dx, dy = x1 - x0, y1 - y0
    length_sq = dx * dx + dy * dy

    for py in range(lo_y, hi_y + 1):
        for px in range(lo_x, hi_x + 1):
            cx, cy = px + 0.5, py + 0.5
            if length_sq == 0:
                t = 0.0
            else:
                t = max(0.0, min(1.0, ((cx - x0) * dx + (cy - y0) * dy) / length_sq))
            nx, ny = x0 + t * dx, y0 + t * dy
            if (cx - nx) ** 2 + (cy - ny) ** 2 <= half * half:
                cov[py * w + px] = 1


def render(size, rgb):
    """Render one BGRA bitmap, bottom-up, as Windows icons expect."""
    big = size * SS
    cov = [0] * (big * big)
    half = max(1.0, big * 0.075)

    pts = [(x * big, y * big) for x, y in GLYPH]
    for i in range(len(pts) - 1):
        draw_line(cov, big, pts[i][0], pts[i][1], pts[i + 1][0], pts[i + 1][1], half)

    # Box-downsample the supersampled coverage into an alpha channel.
    r, g, b = rgb
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            total = 0
            for sy in range(SS):
                base = (y * SS + sy) * big + x * SS
                total += sum(cov[base:base + SS])
            alpha = round(255 * total / (SS * SS))
            # Premultiplication is not used by the ICO format; straight alpha.
            row += bytes((b, g, r, alpha))
        rows.append(bytes(row))

    return b"".join(reversed(rows))


def build_image(size, rgb):
    pixels = render(size, rgb)
    header = struct.pack(
        "<IiiHHIIiiII",
        40, size, size * 2, 1, 32, 0, len(pixels), 0, 0, 0, 0,
    )
    # 1bpp AND mask, rows padded to 4 bytes. Fully opaque - the alpha channel
    # does the real work on every Windows version we care about.
    mask_row = ((size + 31) // 32) * 4
    return header + pixels + bytes(mask_row * size)


def build_ico(rgb):
    images = [build_image(s, rgb) for s in SIZES]
    offset = 6 + 16 * len(images)
    out = struct.pack("<HHH", 0, 1, len(images))
    for size, data in zip(SIZES, images):
        out += struct.pack(
            "<BBBBHHII",
            size if size < 256 else 0, size if size < 256 else 0,
            0, 0, 1, 32, len(data), offset,
        )
        offset += len(data)
    return out + b"".join(images)


def main():
    target = Path(sys.argv[1] if len(sys.argv) > 1 else "src/BtFlick.App/Assets")
    target.mkdir(parents=True, exist_ok=True)
    for name, rgb in (("btflick-active.ico", ACTIVE), ("btflick-idle.ico", IDLE)):
        path = target / name
        path.write_bytes(build_ico(rgb))
        print(f"wrote {path} ({path.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
