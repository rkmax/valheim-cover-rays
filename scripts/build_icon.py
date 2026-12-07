"""Draws package/thunderstore/icon.png (256x256, the size Thunderstore asks for)."""
import math
from pathlib import Path

from PIL import Image, ImageDraw

S, K = 256, 4  # drawn at 4x and scaled down, for smooth edges
INK = (10, 12, 16, 255)
img = Image.new("RGBA", (S * K, S * K), (38, 44, 52, 255))
d = ImageDraw.Draw(img)


def xy(pts):
    return [(x * K, y * K) for x, y in pts]


def stroke(pts, color, w, border=10):
    """Bright line over a dark border, with round ends."""
    for c, width in ((INK, w + border), (color, w)):
        d.line(xy(pts), fill=c, width=round(width * K), joint="curve")
        for x, y in (pts[0], pts[-1]):
            r = width / 2
            d.ellipse(xy([(x - r, y - r), (x + r, y + r)]), fill=c)


def ring(cx, cy, rx, color, w, ry=None, start=0, end=360):
    """Ring of width w centred on the radius, over a dark border."""
    ry = rx if ry is None else ry
    for c, width in ((INK, w + 10), (color, w)):
        ax, ay = rx + width / 2, ry + width / 2
        d.arc(xy([(cx - ax, cy - ay), (cx + ax, cy + ay)]), start, end, fill=c, width=round(width * K))


# map grid
for i in range(0, S, 32):
    d.line(xy([(i, 0), (i, S)]), fill=(52, 60, 70, 255), width=2 * K)
    d.line(xy([(0, i), (S, i)]), fill=(52, 60, 70, 255), width=2 * K)

GREEN = (110, 210, 90, 255)
RED = (232, 76, 61, 255)
WALL = (150, 160, 174, 255)
WOOD = (166, 108, 58, 255)
BAND = (96, 62, 36, 255)
ox, oy = 128, 172

# 17 cover rays over the piece: green ones stop at a wall, red ones go out in the open
rays = []
for i in range(17):
    a = math.radians(180 + i * 180 / 16)
    c, s = math.cos(a), math.sin(a)
    blocked = i < 12
    r1 = 76 if blocked else 100
    rays.append(([(ox + c * 40, oy + s * 40), (ox + c * r1, oy + s * r1)], GREEN if blocked else RED))
for pts, color in rays:
    stroke(pts, INK, 14, border=0)
for pts, color in rays:
    stroke(pts, color, 7, border=0)
ring(ox, oy, 88, WALL, 12, start=176, end=308)

# the piece: a barrel
d.rounded_rectangle(xy([(100, 150), (156, 214)]), radius=12 * K, fill=WOOD, outline=INK, width=5 * K)
for y in (168, 196):
    d.line(xy([(103, y), (153, y)]), fill=BAND, width=5 * K)

out = Path(__file__).resolve().parent.parent / "package" / "thunderstore" / "icon.png"
out.parent.mkdir(parents=True, exist_ok=True)
img.resize((S, S), Image.LANCZOS).save(out)
print(out)
