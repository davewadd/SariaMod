"""Video-paced Psychic preview from existing textures, with code-driven color fades.

No source PNG or gameplay file is changed. All outputs are temporary review files.
"""
from pathlib import Path
import argparse
import hashlib
import json
import math
import subprocess
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Performance/Temporary/Reports/PsychicPreview"
REFERENCE = Path("C:/Users/david/Downloads/memes/Psychic Example.mp4")
FFMPEG = Path("C:/Program Files/Shotcut/ffmpeg.exe")
SIZE, ZOOM = 512, 2.24
CENTER = (SIZE / 2, SIZE / 2 + 13)
HEADER, FOOTER = 42, 42
FPS, END, BURST, TAU = 24, 9.6, 5.05, math.tau


def smooth(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def ramp(t, a, b):
    return smooth((t - a) / (b - a))


def window(t, start, attack, release, end):
    return ramp(t, start, attack) * (1 - ramp(t, release, end))


def mix(a, b, t):
    if isinstance(a, (tuple, list, np.ndarray)):
        return tuple(float(x + (y - x) * t) for x, y in zip(a, b))
    return a + (b - a) * t


def polar(a, r, flatten=1):
    return (math.cos(a) * r, math.sin(a) * r * flatten)


def add(a, b):
    return (a[0] + b[0], a[1] + b[1])


class Preview:
    def __init__(self):
        self.source_hashes = {}
        self.textures = {i: self.load(f"Items/Strange/Psychic{i}.png").crop((0, 0, 88, 88)) for i in range(1, 12)}
        self.textures["dust"] = self.load("Dusts/StaticDustNormalBlue.png").crop((0, 0, 8, 8))
        self.textures["shimmer"] = self.load("Dusts/PsychicShimmerDust.png").crop((0, 44, 22, 66))
        dummy = OUT / "VideoReference/TargetDummy.png"
        self.textures["target"] = Image.open(dummy).convert("RGBA").crop((0, 0, 32, 50))
        yy, xx = np.mgrid[:88, :88]
        self.angle = np.arctan2(yy - 43.5, xx - 43.5)
        self.x, self.y = xx - 43.5, yy - 43.5
        self.radial = np.sqrt(self.x * self.x + self.y * self.y)
        self.halves = {(i, side): self.mask(self.textures[i], (side * self.x >= 0).astype(float))
                       for i in (9, 10) for side in (-1, 1)}
        # Fade the thick curl along its own curvature; no rectangular cuts or ends.
        curl_weight = np.clip((np.cos(self.angle - 0.25) + 0.45) / 1.45, 0, 1)
        curl_weight = curl_weight * curl_weight * (3 - 2 * curl_weight)
        self.tapered_curl = self.mask(self.textures[8], curl_weight)
        self.background = self.make_background()
        self.font = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 15)
        self.small_font = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 11)
        self.audit = []
        rng = np.random.default_rng(711)
        self.dusts = [dict(birth=float(b), angle=float(rng.uniform(0, TAU)),
                          radius=float(rng.uniform(76, 108)), life=float(rng.uniform(0.65, 1.1)),
                          twist=float(rng.uniform(-0.42, 0.42)), size=float(rng.uniform(0.29, 0.47)))
                      for b in np.arange(0.85, 5.05, 0.065)]
        # Large filled circles travel inward separately from the small image-11 rings.
        self.incoming = [
            dict(birth=1.35, start=(-100, -29), end=(-13, -6), radius=43, life=2.65, depth=-0.6),
            dict(birth=1.64, start=(96, 26), end=(14, 5), radius=37, life=2.75, depth=0.5),
            dict(birth=1.93, start=(-86, 43), end=(-7, 13), radius=36, life=2.65, depth=0.6),
            dict(birth=2.22, start=(78, -48), end=(10, -16), radius=40, life=2.6, depth=-0.5),
        ]
        self.rings = [
            dict(birth=1.05, center=(-21, -6), size=15, phase=0.2, depth=-0.7, fade=(2.85, 4.0)),
            dict(birth=1.36, center=(18, -18), size=9, phase=2.1, depth=0.4, fade=(3.25, 4.45)),
            dict(birth=1.7, center=(10, 14), size=7, phase=4.4, depth=0.8, fade=(3.65, 4.85)),
            dict(birth=2.05, center=(-29, -3), size=25, phase=3.2, depth=-0.4, fade=(6.45, 9.05)),
            dict(birth=2.3, center=(18, -28), size=13, phase=5.3, depth=-0.5, fade=(6.23, 8.83)),
            dict(birth=2.58, center=(29, 10), size=20, phase=1.6, depth=0.6, fade=(6.36, 8.96)),
            dict(birth=2.86, center=(-9, 24), size=11, phase=0.7, depth=0.7, fade=(6.2, 8.8)),
            dict(birth=3.12, center=(-29, 22), size=8, phase=3.8, depth=-0.6, fade=(6.14, 8.74)),
            dict(birth=3.42, center=(35, -11), size=6, phase=5.8, depth=0.5, fade=(6.11, 8.71)),
        ]

    def load(self, relative):
        path = ROOT / relative
        self.source_hashes[relative] = hashlib.sha256(path.read_bytes()).hexdigest()
        return Image.open(path).convert("RGBA")

    @staticmethod
    def mask(image, alpha):
        a = np.array(image)
        a[..., 3] = np.round(a[..., 3] * alpha).astype(np.uint8)
        return Image.fromarray(a)

    @staticmethod
    def tint(source, color):
        if color is None:
            return source
        a = np.array(source)
        value = a[..., :3].max(axis=2).astype(float) / 255
        a[..., :3] = np.round(value[..., None] * np.array(color)).clip(0, 255).astype(np.uint8)
        return Image.fromarray(a)

    def make_background(self):
        yy, xx = np.mgrid[:SIZE, :SIZE]
        radius = np.sqrt((xx - SIZE / 2) ** 2 + (yy - SIZE / 2) ** 2)
        light = np.clip(1 - radius / 480, 0, 1)
        pixels = np.zeros((SIZE, SIZE, 3), np.uint8)
        for i, (lo, hi) in enumerate(((20, 35), (28, 45), (44, 66))):
            pixels[..., i] = lo + (hi - lo) * light
        image = Image.fromarray(pixels).convert("RGBA")
        ground = Image.new("RGBA", image.size)
        d = ImageDraw.Draw(ground)
        floor = CENTER[1] + 25 * ZOOM
        d.line((0, floor + 3, SIZE, floor + 3), fill=(133, 146, 167, 22), width=1)
        d.ellipse((CENTER[0] - 65, floor - 10, CENTER[0] + 65, floor + 13), fill=(4, 8, 20, 100))
        return Image.alpha_composite(image, ground.filter(ImageFilter.GaussianBlur(1)))

    def light_blend(self, sprite, position, strength):
        x, y = position
        x0, y0 = max(0, x), max(0, y)
        x1, y1 = min(SIZE, x + sprite.width), min(SIZE, y + sprite.height)
        if x1 <= x0 or y1 <= y0:
            return
        s = np.asarray(sprite.crop((x0 - x, y0 - y, x1 - x, y1 - y)), dtype=np.float32)
        d = np.array(self.canvas.crop((x0, y0, x1, y1)))
        amount = s[..., 3:4] / 255 * strength
        d[..., :3] = np.clip(255 - (255 - d[..., :3]) * (1 - s[..., :3] / 255 * amount), 0, 255)
        self.canvas.paste(Image.fromarray(d), (x0, y0))

    def draw(self, source, p=(0, 0), scale=1, rotation=0, alpha=1, aspect=1,
             tint=None, light=0, halo=0, tag=""):
        if alpha <= 0.0001 or scale <= 0.001:
            return
        image = self.textures[source] if isinstance(source, (int, str)) else source
        image = self.tint(image, tint)
        w, h = max(1, round(image.width * scale * ZOOM)), max(1, round(image.height * scale * aspect * ZOOM))
        image = image.convert("RGBa").resize((w, h), Image.Resampling.BICUBIC)
        if abs(rotation) > 0.0001:
            image = image.rotate(-math.degrees(rotation), Image.Resampling.BICUBIC, expand=True)
        image = image.convert("RGBA")
        alpha = min(1, max(0, alpha))
        image.putalpha(image.getchannel("A").point(lambda a: round(a * alpha)))
        x = round(CENTER[0] + p[0] * ZOOM - image.width / 2)
        y = round(CENTER[1] + p[1] * ZOOM - image.height / 2)
        bounds = image.getchannel("A").getbbox()
        if bounds is None:
            return
        padding = math.ceil(3.4 * ZOOM * 3) if halo else 0
        crop = (max(0, bounds[0] - padding), max(0, bounds[1] - padding),
                min(image.width, bounds[2] + padding), min(image.height, bounds[3] + padding))
        image = image.crop(crop)
        x, y = x + crop[0], y + crop[1]
        if halo:
            self.light_blend(image.filter(ImageFilter.GaussianBlur(3.4 * ZOOM)), (x, y), halo)
        if light > 0:
            self.light_blend(image, (x, y), light)
        else:
            self.canvas.alpha_composite(image, (x, y))
        if tag:
            self.events.append((tag, round(alpha, 5)))

    @staticmethod
    def depth_weight(depth, front):
        amount = smooth((depth + 0.23) / 0.46)
        return amount if front else 1 - amount

    def target(self, t):
        lift = -2.1 * window(t, 0.4, 1.1, 6.3, 7.4)
        colored = window(t, 1.05, 1.8, 5.7, 7.0)
        self.draw("target", p=(0, lift), alpha=1)
        self.draw("target", p=(0, lift), alpha=colored * 0.58,
                  tint=mix((255, 40, 50), (255, 75, 220), ramp(t, 2.3, 4.3)))

    def background_volume(self, t):
        build, fade = ramp(t, 0.7, 1.65), 1 - ramp(t, 6.5, 8.9)
        red = window(t, 1.1, 1.6, 3.4, 4.7)
        color = mix(mix((65, 7, 75), (93, 0, 23), red), (83, 13, 137), ramp(t, 2.45, 3.65))
        self.draw(4, (0, -7), scale=3.2 * mix(0.9, 1, build), alpha=0.44 * build * fade, tint=color)
        self.draw(7, (-16, -14), scale=2.55, alpha=0.25 * build * fade, tint=(72, 4, 52))
        self.draw(3, (0, -7), scale=2.38, alpha=0.18 * build * fade, tint=(98, 8, 103))

    def shell(self, t, front):
        build, expansion, fade = ramp(t, 0, 0.9), ramp(t, BURST, 7.5), 1 - ramp(t, 6.2, 9.3)
        radius_scale = mix(0.87, 1, build) * (1 + expansion * 0.18)
        for i in range(8):
            angle = i * TAU / 8 + t * (0.29 + i % 3 * 0.045)
            weight = self.depth_weight(math.sin(angle), front)
            offset = add(polar(angle, 9 + 7 * expansion, 0.7), (0, -7))
            side = 1 if i % 2 else -1
            color = mix((91, 45, 255), (235, 54, 232), (math.sin(angle + 1) + 1) / 2)
            opacity = (0.19 + 0.045 * math.sin(t * 1.1 + i)) * ramp(t, 0.45, 1.3) * fade * weight
            self.draw(self.halves[9 if i % 3 == 0 else 10, side], offset,
                      scale=(2.25 + 0.12 * i) * radius_scale, rotation=angle * 0.7,
                      aspect=0.78 + 0.16 * math.sin(angle + 0.8), alpha=opacity,
                      tint=color, light=0.8, halo=0.3, tag=f"shell-{i}-{front}")
        coordinate = self.x * math.cos(t * 0.22) + self.y * math.sin(t * 0.22)
        left = np.clip((11 - coordinate) / 22, 0, 1)
        left = left * left * (3 - 2 * left)
        pink = np.asarray(self.tint(self.textures[2], (255, 40, 222)), dtype=float)
        blue = np.asarray(self.tint(self.textures[5], (65, 85, 255)), dtype=float)
        mixed = Image.fromarray(np.uint8(pink * left[..., None] + blue * (1 - left[..., None])))
        coverage = 0.35 + 0.65 * np.sin(self.angle * 2 - t * 0.64) ** 2
        rim = self.mask(mixed, coverage)
        self.draw(rim, (0, -7), scale=2.48 * radius_scale,
                  alpha=0.72 * build * fade * (0.48 if front else 0.52), light=0.8, halo=0.2)
        if front:
            self.draw(1, (0, -7), scale=2.65 * radius_scale, alpha=0.14 * build * fade,
                      tint=(209, 218, 255), light=0.8)

    def flares(self, t, front):
        fade, release = window(t, 1.05, 2.1, 6.2, 9.5), ramp(t, BURST, 8.8)
        for i in range(7):
            a = i * 2.39996 + t * 0.43
            weight = self.depth_weight(math.sin(a), front)
            p = add(polar(a, 32 + 10 * math.sin(i * 3.2) + release * 25, 0.9), (0, -8 - release * 8))
            color = mix((109, 13, 125), (207, 80, 224), release)
            scale = (1.7 + 0.3 * math.sin(i * 2.4)) * (1 + release * 0.16)
            self.draw(self.tapered_curl, p, scale, a + 0.9, fade * weight * 0.52,
                      aspect=1.05, tint=color, light=0.7, halo=0.1, tag=f"curl-{i}-{front}")
            self.draw(self.halves[10, 1 if i % 2 else -1], p, scale * 0.95,
                      a + 1.2, fade * weight * 0.23, aspect=1.12,
                      tint=mix((169, 39, 213), (232, 151, 250), release), light=0.8)

    def incoming_state(self, circle, t):
        u = (t - circle["birth"]) / circle["life"]
        if not 0 < u < 1:
            return None
        travel = smooth(u)
        center = mix(circle["start"], circle["end"], travel)
        alpha = smooth(u / 0.2) * (1 - ramp(u, 0.58, 1))
        hollow = ramp(u, 0.3, 0.84)
        color = mix(mix((255, 226, 82), (255, 67, 76), ramp(u, 0.12, 0.48)),
                    (207, 37, 206), ramp(u, 0.35, 0.78))
        return center, circle["radius"] * (1 + 0.12 * travel), alpha, hollow, color

    def incoming_circles(self, t, front):
        for i, circle in enumerate(self.incoming):
            state = self.incoming_state(circle, t)
            if state is None:
                continue
            p, radius, alpha, hollow, color = state
            alpha *= self.depth_weight(circle["depth"], front)
            # Remove the filled center with a soft radial fade while preserving the rim.
            inner = np.clip((25 - self.radial) / 9, 0, 1)
            inner = inner * inner * (3 - 2 * inner)
            disc = self.mask(self.textures[6], 1 - inner * hollow)
            self.draw(disc, p, radius / 27, alpha=alpha * 0.62,
                      tint=color, light=1.0, halo=0.48, tag=f"incoming-fill-{i}-{front}")
            self.draw(11, p, radius / 31, alpha=alpha * hollow * 0.4,
                      tint=color, light=0.8, halo=0.3, tag=f"incoming-rim-{i}-{front}")

    def ring_state(self, ring, t):
        onset = ramp(t, ring["birth"], ring["birth"] + 0.44)
        if onset <= 0:
            return None
        warm = window(t, ring["birth"] + 0.22, ring["birth"] + 0.5, ring["birth"] + 1.0, ring["birth"] + 1.65)
        mature = ramp(t, ring["birth"] + 0.85, ring["birth"] + 1.65)
        x, y = ring["center"]
        orbit = min(max(0, t - 4.25), 0.85) ** 2 * 0.85
        c, s = math.cos(orbit), math.sin(orbit)
        center = add((x * c - y * s, x * s + y * c),
                     (3.4 * math.sin(t * 0.75 + ring["phase"]), 2.2 * math.cos(t * 0.6 + ring["phase"])))
        release = ramp(t, BURST + 0.13, 7.85)
        a = math.atan2(center[1], center[0])
        center = add(center, polar(a + release * 0.23, release * (27 + ring["size"] * 0.4)))
        growth = ramp(t, ring["birth"], ring["birth"] + 3.4)
        radius = ring["size"] * (1 + 0.7 * growth) * (1 + 0.16 * release)
        fade = 1 - ramp(t, *ring["fade"])
        depth = ring["depth"] + 0.14 * math.sin(t * 0.65 + ring["phase"])
        return center, radius, onset * fade, warm, mature, release, depth

    def circles(self, t, front):
        for i, ring in enumerate(self.rings):
            state = self.ring_state(ring, t)
            if state is None:
                continue
            p, radius, alpha, warm, mature, release, depth = state
            alpha *= self.depth_weight(depth, front)
            color = mix(mix((239, 238, 255), (245, 108, 111), warm), (181 + 24 * math.sin(i), 64, 211), mature)
            full = 1 - ramp(release, 0.32, 0.88)
            self.draw(11, p, radius / 31, alpha=alpha * 0.66 * full,
                      tint=color, light=0.8, halo=0.55, tag=f"ring-{i}-{front}")
            for side in (-1, 1):
                a = ring["phase"] + release * 0.75
                offset = polar(a + (0 if side == 1 else math.pi), release * radius * 0.32)
                self.draw(self.halves[9 if side == -1 else 10, side], add(p, offset),
                          radius / 27 * (1 + release * 0.15), a,
                          alpha * (1 - full) * 0.7, tint=color, light=0.8, halo=0.35)

    def blue_absorption(self, t, front):
        for i, d in enumerate(self.dusts):
            u = (t - d["birth"]) / d["life"]
            if not 0 < u < 1:
                continue
            fade = smooth(u / 0.18) * (1 - smooth((u - 0.62) / 0.38)) * (1 - ramp(t, 4.9, 5.75))
            a = d["angle"] + d["twist"] * smooth(u)
            radius = mix(d["radius"], 7, u * u)
            alpha = fade * self.depth_weight(math.sin(d["angle"]), front)
            self.draw("dust", polar(a, radius, 0.92), d["size"] * mix(1.15, 0.65, u), a + math.pi / 2,
                      alpha * 0.9, aspect=2.8 + 3.2 * u, light=1.0, halo=0.8, tag=f"dust-{i}-{front}")
            self.draw("dust", polar(a, radius + 4, 0.92), d["size"] * 0.46,
                      a + math.pi / 2, alpha * 0.28, aspect=12, tint=(45, 137, 255), light=0.8)

    def eruption(self, t):
        flash = window(t, 4.85, 5.17, 5.42, 6.23)
        progress = ramp(t, 4.85, 6.7)
        sphere = window(t, 5.05, 5.5, 6.1, 7.55)
        radius = mix(9, 77, progress)
        self.draw(6, (0, -1), radius / 27, alpha=flash * 0.95,
                  tint=mix((255, 244, 226), (245, 153, 255), progress), light=1.0, halo=1.4, tag="eruption-core")
        self.draw(4, (0, -1), radius / 20, alpha=sphere * 0.42, tint=(172, 69, 245), light=0.9, halo=0.7)
        self.draw(11, (0, -1), radius / 31, alpha=sphere * 0.38,
                  tint=(232, 144, 255), light=1.0, halo=0.65, tag="eruption-shell")
        sparkle = window(t, 4.9, 5.16, 5.48, 6.42)
        self.draw("shimmer", (0, -1), mix(0.3, 3.6, ramp(t, 4.9, 5.46)),
                  t * 0.2, sparkle, tint=(255, 245, 235), light=1.0, halo=0.9)
        for i in range(6):
            a = i * TAU / 6 + 0.17
            self.draw("dust", polar(a, 13 + 13 * progress), 0.22, a + math.pi / 2,
                      sparkle * 0.36, aspect=15, tint=(255, 203, 239), light=0.8)

    def frame(self, t, labels=True):
        self.canvas, self.events = self.background.copy(), []
        self.background_volume(t)
        self.shell(t, False)
        self.flares(t, False)
        self.incoming_circles(t, False)
        self.circles(t, False)
        self.blue_absorption(t, False)
        self.target(t)
        self.shell(t, True)
        self.flares(t, True)
        self.incoming_circles(t, True)
        self.circles(t, True)
        self.blue_absorption(t, True)
        self.eruption(t)
        self.audit.append({"time": round(t, 4), "effects": dict(self.events)})
        result = self.canvas.convert("RGB")
        if not labels:
            return result
        card = Image.new("RGB", (SIZE, SIZE + HEADER + FOOTER), (17, 23, 36))
        card.paste(result, (0, HEADER))
        d = ImageDraw.Draw(card)
        d.text((16, 10), "PSYCHIC / CIRCLE TRANSITIONS", font=self.font, fill=(228, 222, 240))
        d.text((SIZE - 16, 13), "REFERENCE PACING", font=self.small_font, fill=(151, 165, 185), anchor="ra")
        phases = [(0, 0.9, "EDGES"), (0.9, 2.7, "DEPTH / INWARD"), (2.7, BURST, "RINGS EXPAND"),
                  (BURST, 6.65, "ERUPT"), (6.65, END, "DISPERSE")]
        for begin, end, name in phases:
            x0, x1 = 16 + begin / END * (SIZE - 32), 13 + end / END * (SIZE - 32)
            active = begin <= t < end and t > 0
            d.rectangle((x0, SIZE + HEADER + 3, x1, SIZE + HEADER + 6), fill=(213, 119, 231) if active else (57, 61, 81))
            d.text(((x0 + x1) / 2, SIZE + HEADER + 12), name, font=self.small_font,
                   fill=(229, 213, 240) if active else (136, 145, 164), anchor="ma")
        return card

    def save(self, stills=False):
        OUT.mkdir(parents=True, exist_ok=True)
        moments = [(0.5, "Colored edges form first"), (1.3, "Purple depth follows"),
                   (2.15, "Large yellow circles move inward"), (2.85, "Red-purple color merges inward"),
                   (3.8, "Image 11 grows / oldest rings fade"), (4.75, "Later rings continue expanding"),
                   (6.5, "Eruption and outward release"), (8.0, "Curved remnants fade")]
        sheet = Image.new("RGB", (1280, 684), (17, 23, 36))
        d = ImageDraw.Draw(sheet)
        for i, (t, label) in enumerate(moments):
            x, y = i % 4 * 320, i // 4 * 342
            sheet.paste(self.frame(t, False).resize((320, 320), Image.Resampling.LANCZOS), (x, y))
            d.text((x + 160, y + 324), label, font=self.small_font, anchor="ma", fill=(215, 218, 231))
        sheet.save(OUT / "PsychicCirclesSequence.png")
        self.frame(3.8, False).save(OUT / "PsychicCirclesMidAttack.png")
        if stills:
            print("Saved video-based review frames.", flush=True)
            return
        frames = []
        for i in range(math.ceil(END * FPS) + 1):
            t = min(END, i / FPS)
            frames.append(self.frame(t))
            if i % FPS == 0:
                print(f"Rendered {t:.1f}s / {END:.1f}s", flush=True)
        atlas = Image.new("RGB", (192 * 12, 218 * math.ceil(len(frames) / 12)))
        for i, frame in enumerate(frames):
            atlas.paste(frame.resize((192, 218)), (i % 12 * 192, i // 12 * 218))
        palette = atlas.quantize(colors=256, method=Image.Quantize.MEDIANCUT)
        indexed = [frame.quantize(palette=palette, dither=Image.Dither.NONE) for frame in frames]
        durations = [round((i + 1) * 100 / FPS) * 10 - round(i * 100 / FPS) * 10 for i in range(len(frames))]
        durations[-1] += 600
        indexed[0].save(OUT / "PsychicCirclesPreview.gif", save_all=True, append_images=indexed[1:],
                        duration=durations, disposal=1, loop=0, optimize=True)
        encoder = subprocess.Popen([str(FFMPEG), "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo",
                                    "-pixel_format", "rgb24", "-video_size", f"{SIZE}x{SIZE + HEADER + FOOTER}",
                                    "-framerate", str(FPS), "-i", "-", "-an", "-c:v", "libx264", "-crf", "16",
                                    "-pix_fmt", "yuv420p", "-movflags", "+faststart", str(OUT / "PsychicCirclesPreview.mp4")],
                                   stdin=subprocess.PIPE)
        for frame in frames:
            encoder.stdin.write(frame.tobytes())
        encoder.stdin.close()
        assert encoder.wait() == 0
        for name, old_hash in self.source_hashes.items():
            assert hashlib.sha256((ROOT / name).read_bytes()).hexdigest() == old_hash, name
        manifest = {"preview_only": True, "reference": str(REFERENCE), "duration_seconds": END,
                    "fps": FPS, "gameplay_timing_changed": False, "sources_unchanged": self.source_hashes,
                    "target": "Terraria NPC_488, exported from installed game for preview only",
                    "phase_times": {"edges": [0, 0.9], "depth_inward": [0.9, 2.7], "rings_expand": [2.7, BURST],
                                    "eruption": [BURST, 6.65], "disperse": [6.65, END]},
                    "incoming_circles": self.incoming, "internal_image11_rings": self.rings,
                    "fade_audit": self.audit}
        (OUT / "CirclesPreviewManifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
        print("Saved GIF and MP4; original textures unchanged.", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stills", action="store_true")
    Preview().save(parser.parse_args().stills)
