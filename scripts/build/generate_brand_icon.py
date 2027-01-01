from pathlib import Path
import math
from PIL import Image, ImageDraw
import numpy as np

ROOT = Path.cwd()
BRAND = ROOT / "assets/brand"
RES = ROOT / "clients/android/app/src/main/res"
SIZE = 1080

def rgb(hex_value):
    return tuple(bytes.fromhex(hex_value))

def gradient(first, second, field):
    start, end = np.array(rgb(first)), np.array(rgb(second))
    return Image.fromarray(np.uint8(start + field[:, :, None] * (end - start)), "RGB")

def backdrop():
    y, x = np.mgrid[0:SIZE, 0:SIZE] / SIZE
    field = np.clip(0.20 + 0.55 * x + 0.38 * y, 0, 1)
    return gradient("253B71", "0B1329", field).convert("RGBA")

def point(angle):
    theta = math.radians(angle - 32)
    return (54 + 26 * math.cos(theta), 54 + 26 * math.sin(theta))

def path_mask(points, width):
    mask = Image.new("L", (SIZE, SIZE), 0)
    draw = ImageDraw.Draw(mask)
    pts = [(round(x * 10), round(y * 10)) for x, y in points]
    pixel_width = round(width * 10)
    draw.line(pts, fill=255, width=pixel_width, joint="curve")
    radius = pixel_width / 2
    # Overlapping round samples avoid small raster gaps in curved strokes.
    for x, y in pts:
        draw.ellipse((x-radius,y-radius,x+radius,y+radius), fill=255)
    return mask

def tint(mask, first, second):
    y, x = np.mgrid[0:SIZE, 0:SIZE] / SIZE
    field = np.clip((0.65*x + 0.35*y - 0.2) / 0.6, 0, 1)
    image = gradient(first, second, field).convert("RGBA")
    image.putalpha(mask)
    return image

def mark():
    result = Image.new("RGBA", (SIZE, SIZE))
    arcs = [(-152, -8, "A5FFF1", "40BCE9"), (28, 172, "8DA5FF", "5972F2")]
    for begin, end, first, second in arcs:
        points = [point(t) for t in np.linspace(begin, end, 151)]
        result.alpha_composite(tint(path_mask(points, 8), first, second))
    result.alpha_composite(tint(path_mask([(44, 63), (64, 45)], 7), "E4FFF9", "C3DAFF"))
    return result

def rounded_tile(background, foreground):
    tile = background.copy()
    tile.alpha_composite(foreground)
    mask = Image.new("L", tile.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0,0,SIZE-1,SIZE-1), radius=224, fill=255)
    tile.putalpha(mask)
    return tile

def save_png(image, path, size):
    path.parent.mkdir(parents=True, exist_ok=True)
    image.resize((size,size), Image.Resampling.LANCZOS).save(path, optimize=True)

def main():
    background, foreground = backdrop(), mark()
    tile = rounded_tile(background, foreground)
    BRAND.mkdir(parents=True, exist_ok=True)
    save_png(tile, BRAND/"orbireach-icon.png", 512)
    tile.resize((256,256), Image.Resampling.LANCZOS).save(
        BRAND/"OrbiReach.ico", sizes=[(16,16),(32,32),(48,48),(64,64),(128,128),(256,256)])
    save_png(background, RES/"drawable-nodpi/orbireach_icon_background.png", 432)
    save_png(foreground, RES/"drawable-nodpi/orbireach_icon_foreground.png", 432)
    for density, size in (("mdpi",48),("hdpi",72),("xhdpi",96),("xxhdpi",144),("xxxhdpi",192)):
        save_png(tile, RES/f"mipmap-{density}/ic_launcher.png",size)

if __name__ == "__main__":
    main()
