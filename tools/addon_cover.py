#!/usr/bin/env python3
# tools/addon_cover.py <real render> <out.jpg>  (used: python3 -I tools/addon_cover.py /home/triton/builds/z-anatomy-xr/selftest/b65-cellular-electron-transport-atp-synthase-stage-4.jpg unity/Assets/Anatomy/Resources/AnatomyCubeAddonCellular.jpg)
# Cover for the "Cellular Mechanisms" add-on card: a real app render (the respiratory chain film, stage 4:
# a crista with complexes I-IV and the ATP synthase rows), 512x288, with an ASCII title band.
import sys
from PIL import Image, ImageDraw, ImageFont
src, out = sys.argv[1], sys.argv[2]
im = Image.open(src).convert("RGB")
w, h = im.size
im = im.crop((0, 100, 512, 388)) if (w, h) == (512, 512) else im.resize((512, 288), Image.LANCZOS)
W, H = im.size
band = Image.new("L", (W, H), 0); d = ImageDraw.Draw(band)
for y in range(H):   # dark gradient over the lower third so the title reads
    a = max(0.0, (y - H * 0.55) / (H * 0.45)); d.line([(0, y), (W, y)], fill=int(215 * a ** 1.2))
dark = Image.new("RGB", (W, H), (8, 10, 14))
im = Image.composite(dark, im, band)
d = ImageDraw.Draw(im)
bold = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", 30)
small = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", 14)
d.text((18, H - 66), "CELLULAR MECHANISMS", font=bold, fill=(255, 255, 255))
d.text((19, H - 28), "ADD-ON   |   NARRATED FILMS, BODY TO MOLECULES", font=small, fill=(200, 210, 220))
# a thin rim, like the panel's glass edge
d.rectangle([0, 0, W - 1, H - 1], outline=(220, 225, 230))
im.save(out, quality=90)
print(out, im.size)
