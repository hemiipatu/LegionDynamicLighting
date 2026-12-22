#!/usr/bin/env -S python3 -I
"""Draws the app icon, four lit keys in the WASD shape, at every size the app and its package use.

    make-icons.py

Writes src/companion/App/app.ico and the logos in src/companion/Package/Assets. Needs Pillow.
Each size is drawn on its own at 16 times its size and scaled down, so small ones stay sharp.
"""
import pathlib

from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = pathlib.Path(__file__).resolve().parent.parent
ASSETS = ROOT / "src/companion/Package/Assets"
ICO = ROOT / "src/companion/App/app.ico"

# Pink, orange, teal and blue, from each key's lower left to its upper right.
STOPS = [(0.0, (255, 61, 127)), (0.35, (255, 138, 61)), (0.65, (61, 214, 196)), (1.0, (91, 108, 255))]
SUPER = 16


def colour(t):
    for (a, ca), (b, cb) in zip(STOPS, STOPS[1:]):
        if t <= b:
            f = (t - a) / (b - a)
            return tuple(round(x + (y - x) * f) for x, y in zip(ca, cb))
    return STOPS[-1][1]


def gradient(w, h):
    """A key-sized block shading diagonally through the colours."""
    small = 64
    img = Image.new("RGB", (small, small))
    img.putdata([colour((x + (small - 1 - y)) / (2 * (small - 1))) for y in range(small) for x in range(small)])
    return img.resize((w, h), Image.BILINEAR)


def layout(size):
    """Key width and height, gap and the top left of the upper row, in pixels of the finished icon.

    Small sizes snap to whole pixels, keep one clear pixel between keys and make the keys a pixel
    taller, so the icon fills more of the notification area."""
    if size <= 32:
        gap = 1 if size <= 24 else 2
        key = (size - 2 * gap) // 3
        tall = key + (1 if size <= 24 else 0)
    else:
        key, gap = size * 78 / 256, size * 5 / 256
        tall = key
    width, height = 3 * key + 2 * gap, 2 * tall + gap
    left = (size - width) / 2
    top = (size - height) / 2 + (0 if size <= 32 else size * 4 / 256)
    if size <= 32:
        left, top = int(left), int(top)
    return key, tall, gap, left, top


def draw(size):
    key, tall, gap, left, top = layout(size)
    big = size * SUPER
    k, t, g = round(key * SUPER), round(tall * SUPER), round(gap * SUPER)
    x0, y0 = round(left * SUPER), round(top * SUPER)
    keys = [(x0 + k + g, y0), (x0, y0 + t + g), (x0 + k + g, y0 + t + g), (x0 + 2 * (k + g), y0 + t + g)]
    radius = round(k * 0.26)
    fill, highlight = gradient(k, t), size >= 32

    mask = Image.new("L", (k, t))
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, k - 1, t - 1), radius, fill=255)
    shine = Image.new("L", (k, t))
    if highlight:
        # A soft light on the top of each key, as on a keycap.
        ImageDraw.Draw(shine).rounded_rectangle(
            (round(k * 0.1), round(t * 0.08), round(k * 0.9), round(t * 0.52)), round(radius * 0.75), fill=90)
        shine = ImageChops.multiply(shine.filter(ImageFilter.GaussianBlur(k * 0.04)), mask)

    out = Image.new("RGBA", (big, big))
    if size >= 48:
        # A faint shadow under the keys, so they lift off light backgrounds.
        shadow = Image.new("L", (big, big))
        for x, y in keys:
            shadow.paste(mask, (x, y + round(big * 0.02)))
        shadow = shadow.filter(ImageFilter.GaussianBlur(big * 0.022)).point(lambda v: v * 70 // 255)
        out.paste((0, 0, 0, 255), (0, 0), shadow)
    for x, y in keys:
        tile = fill.convert("RGBA")
        tile.paste((255, 255, 255, 255), (0, 0), shine)
        tile.putalpha(mask)
        out.alpha_composite(tile, (x, y))
    # Box averaging keeps the snapped edges of small sizes crisp; Lanczos keeps large ones smooth.
    return out.resize((size, size), Image.BOX if size <= 32 else Image.LANCZOS)


def main():
    cache = {}

    def icon(size):
        if size not in cache:
            cache[size] = draw(size)
        return cache[size]

    def save(name, size):
        icon(size).save(ASSETS / name, optimize=True)

    scales = {100: 1, 125: 1.25, 150: 1.5, 200: 2, 400: 4}
    # Tiles and Store logos keep the icon to the middle of the square, as Windows expects.
    for base, logo, share in [("Square150x150Logo", 150, 0.8), ("StoreLogo", 50, 0.92)]:
        for scale, factor in scales.items():
            side = round(logo * factor)
            inner = icon(round(side * share))
            tile = Image.new("RGBA", (side, side))
            tile.alpha_composite(inner, ((side - inner.width) // 2, (side - inner.height) // 2))
            tile.save(ASSETS / f"{base}.scale-{scale}.png", optimize=True)
            if scale == 100:
                tile.save(ASSETS / f"{base}.png", optimize=True)
    for scale, factor in scales.items():
        save(f"Square44x44Logo.scale-{scale}.png", round(44 * factor))
    save("Square44x44Logo.png", 44)
    for size in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        for form in ("", "_altform-unplated", "_altform-lightunplated"):
            save(f"Square44x44Logo.targetsize-{size}{form}.png", size)

    sizes = (16, 20, 24, 32, 48, 64, 256)
    icon(256).save(ICO, sizes=[(s, s) for s in sizes], append_images=[icon(s) for s in sizes[:-1]])


if __name__ == "__main__":
    main()
