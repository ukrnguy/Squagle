"""Builds src/Squagle/Assets/Squagle.ico and the Store logos from the same paths as the in-app logo (MainWindow.BuildLogo).

Orange feather nib drawing a squiggle on a near-black rounded square. Run: python tools/make_icon.py
"""
from pathlib import Path
from PIL import Image, ImageDraw

ORANGE = (0xFF, 0x7A, 0x1A, 255)
BLACK = (0x0A, 0x0A, 0x0B, 255)

# Same paths as BuildLogo, in a 24x24 box. Each entry: start point, then segments ("C", c1, c2, end) or ("L", end).
PATHS = [
    [(20, 2.5), ("C", (14, 3.5), (10, 8), (8.5, 14.5)), ("L", (7.5, 17))],
    [(20, 2.5), ("C", (19.2, 8), (15.5, 12), (9.5, 13.5))],
    [(2.5, 21), ("C", (4.1, 18.4), (5.7, 22.2), (7.3, 19.5)), ("C", (8.9, 16.8), (10.5, 20.7), (12.1, 18)),
     ("C", (13.7, 15.3), (15.3, 19.2), (16.9, 17.2))],
]


def points(path, steps=48):
    out = [path[0]]
    cur = path[0]
    for seg in path[1:]:
        if seg[0] == "L":
            out.append(seg[1])
            cur = seg[1]
            continue
        _, c1, c2, end = seg
        for i in range(1, steps + 1):
            t = i / steps
            u = 1 - t
            x = u**3 * cur[0] + 3 * u * u * t * c1[0] + 3 * u * t * t * c2[0] + t**3 * end[0]
            y = u**3 * cur[1] + 3 * u * u * t * c1[1] + 3 * u * t * t * c2[1] + t**3 * end[1]
            out.append((x, y))
        cur = end
    return out


def render(size):
    ss = 8  # supersample for smooth edges
    big = size * ss
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((0, 0, big - 1, big - 1), radius=big * 0.22, fill=BLACK)
    # Logo occupies the middle 76% so it reads at 16 px.
    inset = big * 0.12
    scale = (big - 2 * inset) / 24
    # Thicker strokes at small sizes so the mark survives downscaling.
    width = (1.6 if size >= 64 else 2.1 if size >= 32 else 2.6) * scale
    for path in PATHS:
        pts = [(inset + x * scale, inset + y * scale) for x, y in points(path)]
        # Stamp round dots densely along the path: even width and round caps and joins.
        r = width / 2
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            n = max(1, int(((x1 - x0) ** 2 + (y1 - y0) ** 2) ** 0.5 / (r * 0.25)))
            for i in range(n + 1):
                x = x0 + (x1 - x0) * i / n
                y = y0 + (y1 - y0) * i / n
                d.ellipse((x - r, y - r, x + r, y + r), fill=ORANGE)
    return img.resize((size, size), Image.LANCZOS)


def main():
    root = Path(__file__).resolve().parent.parent
    assets = root / "src" / "Squagle" / "Assets"
    assets.mkdir(parents=True, exist_ok=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [render(s) for s in sizes]
    images[-1].save(assets / "Squagle.ico", sizes=[(s, s) for s in sizes], append_images=images[:-1])
    images[-1].save(assets / "Squagle.png")
    print("wrote", assets / "Squagle.ico")
    store_logos(assets / "Store")


def store_logos(folder):
    """Tiles and taskbar icons for the Store package (Package.appxmanifest)."""
    folder.mkdir(exist_ok=True)
    render(50).save(folder / "StoreLogo.png")
    for size in (44, 150):
        render(size).save(folder / f"Square{size}x{size}Logo.png")
        render(size * 2).save(folder / f"Square{size}x{size}Logo.scale-200.png")
    for size in (16, 24, 32, 48, 256):
        render(size).save(folder / f"Square44x44Logo.targetsize-{size}_altform-unplated.png")


if __name__ == "__main__":
    main()
