from PIL import Image, ImageDraw, ImageFilter
import math

S = 1024
c1 = (96, 114, 255)
c2 = (30, 209, 238)

# diagonal gradient on small canvas then upscale
g = Image.new('RGB', (256, 256))
px = g.load()
for y in range(256):
    for x in range(256):
        t = (x + y) / 510.0
        t = t * t * (3 - 2 * t) * 0.35 + t * 0.65
        px[x, y] = (
            int(c1[0] + (c2[0] - c1[0]) * t),
            int(c1[1] + (c2[1] - c1[1]) * t),
            int(c1[2] + (c2[2] - c1[2]) * t),
        )
g = g.resize((S, S), Image.BICUBIC).convert('RGBA')

mask = Image.new('L', (S, S), 0)
d = ImageDraw.Draw(mask)
M = 36
R = 228
d.rounded_rectangle((M, M, S - M, S - M), radius=R, fill=255)

base = Image.new('RGBA', (S, S), (0, 0, 0, 0))
base.paste(g, (0, 0), mask)

# glossy top sheen + subtle bottom shade
sheen = Image.new('RGBA', (S, S), (0, 0, 0, 0))
sd = ImageDraw.Draw(sheen)
sd.rounded_rectangle((M, M, S - M, S - M), radius=R, fill=(255, 255, 255, 0))
# top highlight arc: ellipse clipped by mask
hl = Image.new('RGBA', (S, S), (0, 0, 0, 0))
hd = ImageDraw.Draw(hl)
hd.ellipse((-260, -820, S + 260, 470), fill=(255, 255, 255, 34))
hl.putalpha(Image.composite(hl.getchannel('A'), Image.new('L', (S, S), 0), mask))
base = Image.alpha_composite(base, hl)

# glyph
gl = Image.new('RGBA', (S, S), (0, 0, 0, 0))
gd = ImageDraw.Draw(gl)
u = S / 24.0
def P(x, y):
    return (x * u, y * u)

def stroke(points, width, alpha):
    col = (255, 255, 255, alpha)
    gd.line(points, fill=col, width=int(width), joint='curve')
    r = width / 2.0
    for (x, y) in points:
        gd.ellipse((x - r, y - r, x + r, y + r), fill=col)

# outer rounded frame (brand svg rect 3,5 -> 21,19, rx 3, opacity .5)
frame = Image.new('RGBA', (S, S), (0, 0, 0, 0))
fd = ImageDraw.Draw(frame)
x1, y1 = P(3.0, 5.0); x2, y2 = P(21.0, 19.0)
fd.rounded_rectangle((x1, y1, x2, y2), radius=3.0 * u, outline=(255, 255, 255, 132), width=int(1.55 * u))
gl = Image.alpha_composite(gl, frame)
gd = ImageDraw.Draw(gl)

# center split line
stroke([P(12, 3.2), P(12, 20.8)], 1.72 * u, 255)
# chevrons
stroke([P(8.3, 10.3), P(5.8, 12.8), P(8.3, 15.3)], 1.72 * u, 255)
stroke([P(15.7, 10.3), P(18.2, 12.8), P(15.7, 15.3)], 1.72 * u, 255)

# soft shadow under glyph for depth
shadow = Image.new('RGBA', (S, S), (0, 0, 0, 0))
sh = gl.getchannel('A').point(lambda a: int(a * 0.28))
shadow.putalpha(sh)
shadow = shadow.filter(ImageFilter.GaussianBlur(14))
shadow_off = Image.new('RGBA', (S, S), (0, 0, 0, 0))
shadow_off.paste((10, 20, 60, 255), (0, 10), shadow.getchannel('A'))
base = Image.alpha_composite(base, shadow_off)

base = Image.alpha_composite(base, gl)

big = base.resize((512, 512), Image.LANCZOS)
big.save('res/app-512.png')
base.save('res/app-256.png')
base.save('res/app.ico', format='ICO', sizes=[(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (24, 24), (16, 16)])

ico = Image.open('res/app.ico')
print('ico sizes:', sorted(ico.ico.sizes()))
print('ico bytes:', __import__('os').path.getsize('res/app.ico'))
