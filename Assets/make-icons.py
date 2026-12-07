# Draws Launchpad's icons into this folder:
#   AppIcon.ico, for the app, its shortcuts and the taskbar: nine rounded squares in nine colours with no tile
#     behind them, as Windows 11 draws its own icons (Gu chose it from four styles on 7 Dec 2026, over the
#     purple tile with white squares it had before);
#   TrayDark.ico and TrayLight.ico, for the tray: the same grid in one colour, dark for a light taskbar and
#     white for a dark one (the design system: the same symbol as the app icon).
# Each size up to 48 px is drawn on whole pixels, so the small ones stay sharp; the app icon has the sizes
# Windows asks for at every scale (42 px is the taskbar at 175%). Run it once; the .ico files are kept in git.
#     python Assets\make-icons.py [--preview <folder>]
# --preview also writes icons-preview.png there: every size on light and dark, the small ones at 4x.
import io, math, os, struct, sys

import numpy as np
from PIL import Image, ImageDraw

OUT = os.path.dirname(os.path.abspath(__file__))
K = 8  # drawn this many times larger, then averaged down

APP_SIZES = [16, 20, 24, 28, 30, 32, 36, 40, 42, 48, 64, 96, 256]
TRAY_SIZES = [16, 20, 24, 32, 40, 48]

# Top and bottom of each square, row by row: red, orange, yellow; pink, purple, green; indigo, blue, teal.
COLOURS = [
    ((255, 110, 110), (232, 64, 72)),
    ((255, 178, 74), (245, 128, 20)),
    ((255, 220, 90), (246, 186, 20)),
    ((245, 104, 160), (214, 46, 112)),
    ((190, 120, 255), (140, 62, 220)),
    ((90, 220, 130), (30, 170, 84)),
    ((140, 130, 255), (92, 80, 230)),
    ((100, 170, 255), (40, 120, 240)),
    ((80, 215, 225), (16, 168, 190)),
]


def grid_for(size, fraction, centred):
    """Square side, gap and where the grid starts, for a grid about `fraction` of `size` wide. Up to 48 px
    all three are whole pixels; above that they keep their proportions exactly. `centred` keeps the margins
    equal; without it a margin may be a pixel wider on one side, which keeps every size's squares and gaps
    in proportion (28 px: squares of 7 and gaps of 2, not 6 and 3)."""
    if size > 48:
        side = size * fraction
        s = side / (3 + 2 * 0.3)
        return s, 0.3 * s, (size - side) / 2
    best, score = None, 1e9
    for s in range(2, size // 3 + 1):
        # Gaps of one pixel look cramped from 24 px up.
        for gap in range(2 if size >= 24 else 1, max(2, round(s * 0.6)) + 1):
            total = 3 * s + 2 * gap
            if total > size or (centred and (size - total) % 2):
                continue
            cost = abs(total - fraction * size) + 8 * abs(gap / s - 0.3)
            if cost < score:
                score, best = cost, (s, gap, (size - total) // 2)
    return best


def squares(size, fraction, centred):
    s, g, at = grid_for(size, fraction, centred)
    return [(at + col * (s + g), at + row * (s + g), s) for row in range(3) for col in range(3)]


def draw_grid(size, fraction, fill, centred=True):
    """The 3 x 3 grid at `size` px; `fill(i, top, bottom)` gives square i's colours (RGBA) in the large drawing."""
    big = size * K
    picture = np.zeros((big, big, 4), np.float32)
    for i, (x, y, s) in enumerate(squares(size, fraction, centred)):
        mask = Image.new('L', (big, big), 0)
        r = s * 0.28 if s >= 4 else 0
        X, Y, S = x * K, y * K, s * K
        ImageDraw.Draw(mask).rounded_rectangle([X, Y, X + S - 1, Y + S - 1], radius=r * K, fill=255)
        a = np.asarray(mask, np.float32)[..., None] / 255
        colour = fill(i, int(Y), int(Y + S))
        picture = picture * (1 - a) + colour * a
    image = Image.fromarray(picture.clip(0, 255).astype(np.uint8), 'RGBA')
    return image.resize((size, size), Image.BOX)


def app_icon(size):
    big = size * K
    rows = np.arange(big, dtype=np.float32)[:, None]

    def fill(i, top, bottom):
        (r0, g0, b0), (r1, g1, b1) = COLOURS[i]
        t = np.clip((rows - top) / max(1, bottom - top), 0, 1)
        out = np.zeros((big, big, 4), np.float32)
        out[..., 0] = r0 + (r1 - r0) * t
        out[..., 1] = g0 + (g1 - g0) * t
        out[..., 2] = b0 + (b1 - b0) * t
        out[..., 3] = 255
        return out

    # 88 to 95% of the square at every size, its gaps about 0.3 of a square.
    return draw_grid(size, 0.92, fill, centred=False)


def tray_icon(size, ink):
    big = size * K
    solid = np.zeros((big, big, 4), np.float32)
    solid[...] = (*ink, 255)
    return draw_grid(size, 0.88, lambda i, top, bottom: solid)


def write_ico(path, images):
    """An .ico file: a short header, one 16-byte entry per size, then each picture as a PNG."""
    pngs = []
    for image in images:
        buffer = io.BytesIO()
        image.save(buffer, 'PNG', optimize=True)
        pngs.append(buffer.getvalue())
    out = bytearray(struct.pack('<HHH', 0, 1, len(images)))
    offset = 6 + 16 * len(images)
    for image, png in zip(images, pngs):
        n = image.width if image.width < 256 else 0
        out += struct.pack('<BBBBHHII', n, n, 0, 0, 1, 32, len(png), offset)
        offset += len(png)
    for png in pngs:
        out += png
    with open(path, 'wb') as f:
        f.write(out)


def preview(folder, app):
    sheet = Image.new('RGBA', (1240, 700), (243, 243, 243, 255))
    sheet.paste((32, 32, 32, 255), (0, 350, 1240, 700))
    for band, ink in ((0, (26, 26, 26)), (350, (255, 255, 255))):
        x = 16
        for image in app[:-1]:
            sheet.alpha_composite(image, (x, band + 16))
            x += image.width + 12
        sheet.alpha_composite(app[-1], (960, band + 40))
        x = 16
        for image in app[:4]:
            zoomed = image.resize((image.width * 4, image.height * 4), Image.NEAREST)
            sheet.alpha_composite(zoomed, (x, band + 130))
            x += zoomed.width + 16
        x = 520
        for n in TRAY_SIZES:
            sheet.alpha_composite(tray_icon(n, ink), (x, band + 130))
            x += n + 12
    sheet.convert('RGB').save(os.path.join(folder, 'icons-preview.png'))


def main():
    app = [app_icon(n) for n in APP_SIZES]
    write_ico(os.path.join(OUT, 'AppIcon.ico'), app)
    write_ico(os.path.join(OUT, 'TrayDark.ico'), [tray_icon(n, (26, 26, 26)) for n in TRAY_SIZES])
    write_ico(os.path.join(OUT, 'TrayLight.ico'), [tray_icon(n, (255, 255, 255)) for n in TRAY_SIZES])
    if '--preview' in sys.argv:
        preview(sys.argv[sys.argv.index('--preview') + 1], app)
    print('wrote AppIcon.ico, TrayDark.ico, TrayLight.ico')


if __name__ == '__main__':
    main()
