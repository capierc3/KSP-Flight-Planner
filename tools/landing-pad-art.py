"""
Makes the landing pad's art (mod/KspFlightPlanner.AddOns/LandingPad): the deck, ramp and metal textures, the letters the
pad paints its name and number with, and the crate's model and texture. Needs Pillow and numpy.

    python tools/landing-pad-art.py

deck.png's alpha is how much paint is left at each spot (wear and scorching), so letters painted in game wear with the rest.
"""
import math, os, struct, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'mod', 'KspFlightPlanner.AddOns', 'LandingPad')
ART = os.path.join(OUT, 'PluginData')          # read by the add-on itself; KSP's own loader skips PluginData
os.makedirs(ART, exist_ok=True)
WHITE, YEL, BLK, DECK, LINE = (226, 226, 220), (236, 178, 28), (24, 25, 27), (74, 78, 82), (52, 55, 59)
R = 8.0                                        # medium pad radius, m
rng = np.random.default_rng(4)

def font(px):
    f = ImageFont.truetype('C:/Windows/Fonts/bahnschrift.ttf', int(px)); f.set_variation_by_name('Bold'); return f

def noise(w, h, cell):
    n = Image.fromarray((rng.random((h // cell + 2, w // cell + 2)) * 255).astype('uint8')).resize((w, h), Image.BICUBIC)
    return np.asarray(n).astype(float) / 255

def text(im, s, cx, cy, px, col, rot=0):
    f = font(px); b = f.getbbox(s)
    t = Image.new('RGBA', (b[2] - b[0] + 8, b[3] - b[1] + 8)); ImageDraw.Draw(t).text((4 - b[0], 4 - b[1]), s, font=f, fill=col + (255,))
    t = t.rotate(rot, expand=True, resample=Image.BICUBIC); im.alpha_composite(t, (int(cx - t.width / 2), int(cy - t.height / 2)))

def hazard(w, h, period):
    im = Image.new('RGBA', (w, h), YEL + (255,)); d = ImageDraw.Draw(im)
    for x in np.arange(-h, w + h, period): d.polygon([(x, 0), (x + period / 2, 0), (x + period / 2 - h, h), (x - h, h)], fill=BLK + (255,))
    return im

def deck():
    n = 4096; K = n / (2 * R); c = n / 2; box = lambda r: [c - r * K, c - r * K, c + r * K, c + r * K]
    L = Image.new('RGBA', (n, n), DECK + (255,)); m = Image.new('L', (n, n), 255); ImageDraw.Draw(m).ellipse(box(R - .4), fill=0)
    L.paste(hazard(n, n, .7 * K), (0, 0), m); d = ImageDraw.Draw(L)
    for a in range(0, 360, 30):
        s, k = math.sin(math.radians(a + 15)), -math.cos(math.radians(a + 15))
        d.line([c + 2.4 * K * s, c + 2.4 * K * k, c + (R - .4) * K * s, c + (R - .4) * K * k], fill=LINE, width=10)
    for r in (2.4, 4.9): d.ellipse(box(r), outline=LINE, width=10)
    d.ellipse(box(R - .75), outline=WHITE, width=int(.22 * K))
    for a in range(0, 360, 10):
        if a % 90 == 0: continue
        s, k = math.sin(math.radians(a)), -math.cos(math.radians(a)); o = R - 1.05; l = .55 if a % 30 == 0 else .28
        d.line([c + s * o * K, c + k * o * K, c + s * (o - l) * K, c + k * (o - l) * K], fill=WHITE, width=int((.12 if a % 30 == 0 else .07) * K))
    for a, s in ((0, 'N'), (90, 'E'), (180, 'S'), (270, 'W')):
        text(L, s, c + math.sin(math.radians(a)) * (R - 1.55) * K, c - math.cos(math.radians(a)) * (R - 1.55) * K, .95 * K, YEL if a == 0 else WHITE, -a if a != 180 else 0)
    d.ellipse(box(4.3), outline=YEL, width=int(.42 * K))
    for a in (0, 90, 180, 270):
        s, k = math.sin(math.radians(a)), -math.cos(math.radians(a)); d.line([c + s * .55 * K, c + k * .55 * K, c + s * 1.9 * K, c + k * 1.9 * K], fill=WHITE, width=int(.3 * K))
    d.ellipse(box(.28), fill=YEL)
    n = 2048; a = np.asarray(L.resize((n, n), Image.LANCZOS)).astype(float); yy, xx = np.mgrid[0:n, 0:n]; dist = np.hypot(xx - n / 2, yy - n / 2) / (n / (2 * R))
    big, fine = noise(n, n, 80), noise(n, n, 6)
    keep = 1 - np.clip((big * .6 + fine * .6 - .72) * 2.2, 0, .55)
    shade = (1 - .30 * np.exp(-(dist / 2.6) ** 2) * (.5 + big)) * (.93 + .14 * fine)
    a[..., :3] = (a[..., :3] * keep[..., None] + np.array(DECK, float) * (1 - keep[..., None])) * shade[..., None]
    a[..., 3] = np.clip(keep * shade, 0, 1) * 255
    Image.fromarray(np.clip(a, 0, 255).astype('uint8'), 'RGBA').save(os.path.join(ART, 'deck.png'))

def worn(im, amount=.12, cell=5):
    a = np.asarray(im.convert('RGB')).astype(float); h, w = a.shape[:2]
    a *= (1 - amount / 2 + amount * (noise(w, h, cell) * .6 + noise(w, h, 60) * .4))[..., None]
    return Image.fromarray(np.clip(a, 0, 255).astype('uint8'))

def ramp():                                    # 4.4 m square, repeats along the ramp
    n = 1024; K = n / 4.4; im = Image.new('RGBA', (n, n), (62, 66, 70, 255)); d = ImageDraw.Draw(im)
    for i in range(11): y = (i + .5) * n / 11; d.line([0, y, n, y], fill=LINE, width=8)
    e = int(.35 * K); h = hazard(e, n, n / 8)
    im.paste(h, (0, 0)); im.paste(h.transpose(Image.FLIP_LEFT_RIGHT), (n - e, 0))
    worn(im).save(os.path.join(ART, 'ramp.png'))

def steel():
    n = 256; im = Image.new('RGBA', (n, n), (128, 132, 136, 255)); d = ImageDraw.Draw(im); d.line([0, n - 2, n, n - 2], fill=(88, 92, 96), width=4)
    worn(im, .16, 3).save(os.path.join(ART, 'steel.png'))

def letters():
    """A strip-packed sheet of letters (alpha) and where each is: char code, x, y, width, height, left, top, advance (px at 160 px em)."""
    f = font(160); n = 2048; im = Image.new('L', (n, n)); d = ImageDraw.Draw(im); x = y = 4; row = 0; lines = [str(f.getbbox('H')[1]) + ' ' + str(f.getbbox('H')[3])]
    for code in list(range(33, 127)) + list(range(0xC0, 0x180)):
        ch = chr(code); b = f.getbbox(ch); w, h = b[2] - b[0], b[3] - b[1]
        if w <= 0 or h <= 0: continue
        if x + w + 4 > n: x = 4; y += row + 6; row = 0
        if y + h + 4 > n: break
        d.text((x - b[0], y - b[1]), ch, font=f, fill=255)
        lines.append(' '.join(str(int(round(v))) for v in (code, x, y, w, h, b[0], b[1], f.getlength(ch)))); x += w + 6; row = max(row, h)
    rgba = Image.new('RGBA', (n, n), (255, 255, 255, 0)); rgba.putalpha(im); rgba.save(os.path.join(ART, 'letters.png'), optimize=True)
    open(os.path.join(ART, 'letters.txt'), 'w', newline='\n').write('\n'.join(lines) + '\n')

SIDE = 208 / 1024                              # the side strip's share of the crate's texture; the round top is below it
def crate_texture():
    n = 1024; im = Image.new('RGBA', (n, n), (60, 63, 67, 255)); d = ImageDraw.Draw(im)
    d.rectangle([0, 0, n, 207], fill=(150, 153, 156))
    im.paste(hazard(n, 34, n / 24), (0, 0)); im.paste(hazard(n, 34, n / 24), (0, 174))
    for i in range(4):
        x = i * 256; d.line([x, 34, x, 174], fill=(90, 93, 97), width=5)
        for y in (56, 150): d.rectangle([x + 16, y - 7, x + 40, y + 7], fill=(80, 83, 87)); d.rectangle([x + 216, y - 7, x + 240, y + 7], fill=(80, 83, 87))
    text(im, 'LANDING PAD', 256, 104, 58, BLK); text(im, 'THIS SIDE UP', 768, 88, 40, BLK)
    d.polygon([(700, 140), (720, 116), (740, 140)], fill=BLK); d.polygon([(796, 140), (816, 116), (836, 140)], fill=BLK); d.rectangle([714, 138, 726, 160], fill=BLK); d.rectangle([810, 138, 822, 160], fill=BLK)
    cx, cy, r = 404, 616, 400; q = lambda k: [cx - r * k, cy - r * k, cx + r * k, cy + r * k]
    d.ellipse(q(1), fill=(104, 108, 112))
    for a in range(0, 360, 45): s, k = math.sin(math.radians(a)), math.cos(math.radians(a)); d.line([cx + r * .52 * s, cy + r * .52 * k, cx + r * .97 * s, cy + r * .97 * k], fill=(70, 73, 77), width=6)
    d.ellipse(q(.97), outline=(150, 153, 156), width=12); d.ellipse(q(.52), fill=DECK, outline=YEL, width=16)
    text(im, 'H', cx, cy, 250, WHITE)
    worn(im).save(os.path.join(OUT, 'padCrate.png'))

def crate_model():
    """The folded crate, 2.5 m across and 0.8 m tall, as KSP's binary model (.mu; layout as PartReader in Assembly-CSharp reads it)."""
    N, r, h = 32, 1.25, .4; V, NN, U, T = [], [], [], []
    for i in range(N + 1):
        a = 2 * math.pi * i / N; s, c = math.sin(a), math.cos(a)
        for y in (-h, h): V.append((r * s, y, r * c)); NN.append((s, 0, c)); U.append((-2 * i / N, 1 - SIDE if y < 0 else 1))
    for i in range(N): a = 2 * i; T += [a, a + 2, a + 1, a + 1, a + 2, a + 3]
    for y in (h, -h):
        b = len(V)
        for i in range(N + 1):
            a = 2 * math.pi * i / N; s, c = (math.sin(a), math.cos(a)) if i < N else (0, 0)
            V.append((r * s, y, r * c)); NN.append((0, 1 if y > 0 else -1, 0)); U.append(((404 + 400 * s) / 1024, 1 - (616 - 400 * c) / 1024))
        for i in range(N): j = (i + 1) % N; T += [b + N, b + i, b + j] if y > 0 else [b + N, b + j, b + i]
    for i in range(0, len(T), 3):              # Unity draws triangles whose corners run clockwise seen from outside
        p, q, s = (np.array(V[k]) for k in T[i:i + 3]); assert np.dot(np.cross(q - p, s - p), np.array(NN[T[i]]) + np.array(NN[T[i + 1]])) > 0, i
    f32 = lambda *v: struct.pack('<%df' % len(v), *v); i32 = lambda *v: struct.pack('<%di' % len(v), *v); st = lambda s: bytes([len(s)]) + s.encode()
    flat = lambda vs: f32(*[float(x) for v in vs for x in v]); still = f32(0, 0, 0, 0, 0, 0, 1, 1, 1, 1)
    mesh = i32(13, len(V), 1) + i32(14) + flat(V) + i32(15) + flat(U) + i32(17) + flat(NN) + i32(19, len(T)) + i32(*T) + i32(22)
    child = st('crate') + still + i32(24) + st('Untagged') + i32(0) + i32(7) + mesh + i32(8) + bytes([1, 1]) + i32(1, 0) + i32(25) + bytes([0, 1]) + mesh + i32(1)
    material = st('padCrate') + st('KSP/Diffuse') + i32(1) + st('_MainTex') + i32(4) + i32(0) + f32(1, 1, 0, 0)
    root = st('padCrate') + still + i32(0) + child + i32(10, 1) + material + i32(12, 1) + st('padCrate.png') + i32(0)
    open(os.path.join(OUT, 'padCrate.mu'), 'wb').write(i32(76543, 5) + st('padCrate') + root)

deck(); ramp(); steel(); letters(); crate_texture(); crate_model()
