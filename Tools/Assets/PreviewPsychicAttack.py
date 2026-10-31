"""Preview the user's Psychic1..11 sprites without changing any mod assets.

Run with the bundled Python, Pillow and numpy. The composition stays in memory;
GIFs and review frames are written only to Performance/Temporary/Reports.
"""
from pathlib import Path
import argparse
import hashlib
import json
import math
import re

import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Performance/Temporary/Reports/PsychicPreview"
ZOOM = 3
SIZE = 600
CENTER = (SIZE / 2, SIZE / 2 + 4)
HEADER = 50
FOOTER = 46
TAU = math.tau


def smooth(value):
    value = max(0.0, min(1.0, value))
    return value * value * (3.0 - 2.0 * value)


def lerp(a, b, t):
    return a + (b - a) * t


def polar(angle, radius, y_scale=1.0):
    return (math.cos(angle) * radius, math.sin(angle) * radius * y_scale)


def plus(a, b):
    return (a[0] + b[0], a[1] + b[1])


class Preview:
    def __init__(self):
        source = (ROOT / "Items/Strange/Psychic.cs").read_text()
        self.formation = int(re.search(r"FormationTicks = (\d+)", source)[1])
        self.hold = int(re.search(r"HoldTicks = (\d+)", source)[1])
        self.implosion = int(re.search(r"ImplosionTicks = (\d+)", source)[1])
        self.fade = float(re.search(r"FadeTicks = (\d+)f", source)[1])
        self.gather = self.formation + self.hold
        self.burst = self.gather + self.implosion
        self.end = self.burst + self.fade
        self.sprites = {}
        self.hashes = {}
        for i in range(1, 12):
            path = ROOT / f"Items/Strange/Psychic{i}.png"
            self.sprites[i] = Image.open(path).convert("RGBA")
            self.hashes[str(path.relative_to(ROOT))] = hashlib.sha256(path.read_bytes()).hexdigest()
        # All authored rings share a center at (44,44), with two spare rows below.
        # Light filtered sampling keeps the original art readable during rotation.
        # This only touches in-memory copies; the editable PNGs stay byte-identical.
        self.sprites = {i: im.crop((0, 0, 88, 88)).convert("RGBa")
                        .filter(ImageFilter.GaussianBlur(0.22))
                        .convert("RGBA") for i, im in self.sprites.items()}
        yy, xx = np.mgrid[:88, :88]
        self.x = xx - 43.5
        self.y = yy - 43.5
        left = np.clip((9.0 - self.x) / 18.0, 0, 1)
        left = left * left * (3 - 2 * left)
        self.pink = np.asarray(self.sprites[2]).astype(float)
        self.blue = np.asarray(self.sprites[5]).astype(float)
        # Normalized overlap keeps a purple transition instead of a dark seam.
        blend = self.pink * left[..., None] + self.blue * (1 - left[..., None])
        self.main_ring = Image.fromarray(np.uint8(np.round(blend)))
        self.halves = {}
        for i in (1, 9, 10):
            for side in (-1, 1):
                # These sprites already have two separate arcs and a clear center
                # gap. Selecting either original arc does not cut through artwork.
                weight = (side * self.x >= 0).astype(float)
                self.halves[i, side] = self.mask(self.sprites[i], weight)
        self.font = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 16)
        self.small = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 12)
        self.background = self.make_background()
        self.audit = []

    @staticmethod
    def mask(sprite, weight):
        pixels = np.array(sprite)
        pixels[..., 3] = np.round(pixels[..., 3] * weight).astype(np.uint8)
        return Image.fromarray(pixels)

    def colored_ring(self, angle):
        # Rotate the half-color blend, not the silhouette of a circular billboard.
        coordinate = self.x * math.cos(angle) + self.y * math.sin(angle)
        pink_weight = np.clip((9.0 - coordinate) / 18.0, 0, 1)
        pink_weight = pink_weight * pink_weight * (3 - 2 * pink_weight)
        colors = self.pink * pink_weight[..., None] + self.blue * (1 - pink_weight[..., None])
        return Image.fromarray(np.uint8(np.round(colors)))

    def make_background(self):
        yy, xx = np.mgrid[:SIZE, :SIZE]
        radial = np.clip(1 - np.sqrt((xx - SIZE / 2) ** 2 + (yy - SIZE / 2) ** 2) / 420, 0, 1)
        colors = np.empty((SIZE, SIZE, 3), dtype=np.uint8)
        for c, (dark, light) in enumerate(((21, 44), (27, 48), (43, 69))):
            colors[..., c] = dark + radial * (light - dark)
        # A quiet reference grid makes transparency and travel visible.
        grid = Image.new("RGBA", (SIZE, SIZE))
        gd = ImageDraw.Draw(grid)
        for p in range(12, SIZE, 48):
            gd.line((p, 0, p, SIZE), fill=(103, 107, 139, 14))
            gd.line((0, p, SIZE, p), fill=(103, 107, 139, 14))
        result = Image.alpha_composite(Image.fromarray(colors).convert("RGBA"), grid)
        return result

    def draw(self, sprite, position=(0, 0), scale=1.0, rotation=0.0, opacity=1.0,
             stretch=1.0, glow=0.0, record=True):
        if opacity <= 0.002 or scale <= 0.005:
            return
        if isinstance(sprite, int):
            sprite = self.sprites[sprite]
        width = max(1, round(sprite.width * scale * ZOOM))
        height = max(1, round(sprite.height * scale * stretch * ZOOM))
        # Premultiplication prevents dark borders when rotating transparent art.
        transformed = sprite.convert("RGBa").resize((width, height), Image.Resampling.BICUBIC)
        transformed = transformed.rotate(-math.degrees(rotation), Image.Resampling.BICUBIC, expand=True).convert("RGBA")
        opacity = max(0, min(1, opacity))
        transformed.putalpha(transformed.getchannel("A").point(lambda a: round(a * opacity)))
        x = round(CENTER[0] + position[0] * ZOOM - transformed.width / 2)
        y = round(CENTER[1] + position[1] * ZOOM - transformed.height / 2)
        if glow > 0:
            halo = transformed.filter(ImageFilter.GaussianBlur(ZOOM * 1.8))
            halo.putalpha(halo.getchannel("A").point(lambda a: round(a * glow)))
            self.scene.alpha_composite(halo, (x, y))
        self.scene.alpha_composite(transformed, (x, y))
        if record:
            bounds = transformed.getbbox()
            if bounds:
                self.bounds.append((x + bounds[0], y + bounds[1], x + bounds[2], y + bounds[3]))

    def spin(self, age):
        # Continuous angular velocity, then a smooth rush during the gathering.
        t = max(0, min(1, (age - self.gather) / self.implosion))
        return age * 0.047 + 1.65 * t * t

    def envelope(self, age):
        form = smooth(age / self.formation)
        gather = smooth((age - self.gather) / self.implosion)
        return lerp(0.08, 1.0, form) * lerp(1.0, 0.48, gather)

    def orbit_state(self, i, age):
        spawn = (0, 4, 9, 14, 20, 27, 34)[i]
        reveal = smooth((age - spawn) / 9)
        radius = (34, 42, 52, 27, 58, 38, 47)[i]
        base_angle = (-2.70, -0.65, -1.65, 1.35, 2.15, 0.45, 2.8)[i]
        speed = (0.006, 0.009, 0.014, 0.012, -0.011, -0.008, 0.013)[i]
        collapse = smooth((age - self.gather) / self.implosion)
        a = base_angle + min(age, self.gather) * speed + collapse * 2.65
        approach = 1 + 0.65 * (1 - reveal)
        # Circles occupy separate regions until the deliberate final gathering.
        spacing = lerp(0.6, 1, smooth(age / self.formation)) * lerp(1, 0.17, collapse)
        pos = polar(a, radius * approach * spacing, 0.88)
        base_scale = (1.02, 0.66, 0.15, 0.40, 0.12, 0.29, 0.21)[i]
        scale = base_scale * (0.88 + 0.12 * math.sin(age * 0.045 + i)) * lerp(0.6, 1, reveal)
        scale *= lerp(1.0, 0.60, collapse)
        return pos, scale, a, reveal

    def outer_ribbons(self, age):
        collapse = smooth((min(age, self.burst) - self.gather) / self.implosion)
        q = max(0, (age - self.burst) / self.fade)
        sample_age = min(age, self.burst)
        env = self.envelope(sample_age)
        formed = smooth(age / self.formation)
        for i in range(4):
            a = i * TAU / 4 + self.spin(sample_age) * 0.58
            a += q * (0.45 + i % 3 * 0.12)
            radius = (13 + (i % 3) * 4) * env + 30 * smooth(q)
            p = polar(a, radius, 0.96)
            scale = (2.1, 1.45, 1.9, 1.55)[i] * lerp(1, 0.76, collapse) * (1 + 0.24 * q)
            opacity = (0.70 + 0.10 * math.sin(age * 0.045 + i * 1.3)) * formed * (1 - smooth(q))
            self.draw(8, p, scale,
                      a + math.pi / 2 + 0.16 * math.sin(age * 0.037 + i), opacity,
                      stretch=1.05 + 0.08 * math.sin(i), glow=0.06)
        # Two long open curved ribbons add depth without closing another ring.
        for i in range(2):
            a = -self.spin(sample_age) * 0.65 + math.pi * i + 0.4
            p = polar(a, 18 * env + 34 * smooth(q))
            self.draw(self.halves[9, -1 if i else 1], p, (1.96 + i * 0.12) * lerp(1, 0.68, collapse),
                      a + 0.55, 0.43 * formed * (1 - smooth(q)), stretch=0.83)

    def core_spots(self, age, front=False):
        form = smooth(age / self.formation)
        collapse = smooth((min(age, self.burst) - self.gather) / self.implosion)
        q = max(0, (age - self.burst) / self.fade)
        env = self.envelope(min(age, self.burst))
        if not front:
            # Existing purple and wine-colored discs remain translucent.
            self.draw(4, (-23 * env, -17 * env), 2.0 * env, 0,
                      0.25 * form * (1 - smooth(q)))
            self.draw(7, (28 * env, -5 * env), 1.70 * env, 0,
                      0.34 * form * (1 - smooth(q)))
        for i in range(3):
            a = self.spin(min(age, self.burst)) * 0.45 + i * 2.5
            p = plus(polar(a, (6 + i * 3) * env), (0, (10 - i * 5) * env))
            if q:
                p = plus(p, polar(a + q * 0.7, (6 + i * 4) * smooth(q)))
            scale = (0.78, 0.39, 0.24)[i] * lerp(1, 0.68, collapse) * (1 + 0.28 * q)
            alpha = (0.80, 0.60, 0.55)[i] * form * (1 - smooth(q))
            if not front:
                self.draw(6, p, scale, 0, alpha, glow=0.18)
            if front and q > 0:
                # The remaining spots trail out into curved pieces as they fade.
                for side in (-1, 1):
                    p2 = plus(p, polar(a + side * 0.9 + q, (12 + 17 * q) * q))
                    self.draw(self.halves[10 if i % 2 else 9, side], p2,
                              scale * (0.64 + 1.25 * q), a + side * q * 1.9,
                              0.6 * math.sin(math.pi * q) * (1 - q), stretch=0.65 + 0.4 * q)

    def orbit_ring(self, i, age, front):
        base_age = min(age, self.burst)
        p, scale, a, reveal = self.orbit_state(i, base_age)
        if (math.sin(a) >= 0) != front:
            return
        q = max(0, (age - self.burst) / self.fade)
        opacity = reveal * (1 - smooth(q))
        if q:
            p = plus(p, polar(a + q * 0.85, 37 * smooth(q), 0.84))
        ring_alpha = opacity * (1 - smooth(q / 0.52))
        self.draw(11, p, scale, 0, ring_alpha * (0.58 if front else 0.44), glow=0.12)
        if q <= 0:
            return
        for side in (-1, 1):
            angle = a + side * math.pi / 3
            p2 = plus(p, polar(angle, 9 * smooth(q)))
            index = 10 if side == 1 else 9
            self.draw(self.halves[index, side], p2, scale * (1.07 + q * 0.8),
                      a * 0.7 + side * q * 0.8, opacity * smooth(q / 0.28) * (0.7 if front else 0.55),
                      stretch=lerp(1, 0.68, q), glow=0.16 if index == 10 else 0)

    def body(self, age):
        base_age = min(age, self.burst)
        env = self.envelope(base_age)
        form = smooth(age / self.formation)
        q = max(0, (age - self.burst) / self.fade)
        rotation = -0.24 + base_age * 0.013 + smooth((base_age - self.gather) / self.implosion) * 0.62
        scale = 1.4 * env * (1 + 0.017 * math.sin(base_age * 0.14))
        opacity = form * (1 - smooth(q))
        # The solid bands always remain complete circles, including their fade.
        # Departing arcs are the user's already-open sprites 9/10, never sliced 2/5.
        round_fade = opacity * (1 - smooth(q / 0.82))
        expanded = scale * (1 + 1.1 * smooth(q))
        self.draw(3, scale=expanded * 1.1, opacity=round_fade * 0.72)
        self.draw(self.colored_ring(rotation + q * 0.65), scale=expanded, opacity=round_fade, glow=0.24)
        self.draw(1, scale=expanded * 1.05,
                  opacity=round_fade * 0.32, glow=0.16)
        if q > 0:
            for side in (-1, 1):
                a = rotation + (0 if side == 1 else math.pi) + q * 0.65
                p = polar(a, 26 * smooth(q))
                release_opacity = opacity * smooth(q / 0.3)
                self.draw(self.halves[10 if side == 1 else 9, side], p,
                          expanded * 1.08, rotation + q * 0.65,
                          release_opacity * 0.9, glow=0.15)

    def frame(self, age, caption=True):
        self.scene = self.background.copy()
        self.bounds = []
        if 0 <= age <= self.end:
            self.outer_ribbons(age)
            self.core_spots(age)
            for i in range(7):
                self.orbit_ring(i, age, False)
            self.body(age)
            for i in range(7):
                self.orbit_ring(i, age, True)
            self.core_spots(age, front=True)
        if self.bounds:
            bound = (min(b[0] for b in self.bounds), min(b[1] for b in self.bounds),
                     max(b[2] for b in self.bounds), max(b[3] for b in self.bounds))
            self.audit.append({"tick": age, "visible_bounds": bound, "draws": len(self.bounds)})
            assert min(bound[:2]) >= 0 and max(bound[2:]) <= SIZE, (age, bound)
        if not caption:
            return self.scene.convert("RGB")
        result = Image.new("RGB", (SIZE, SIZE + HEADER + FOOTER), (14, 17, 29))
        result.paste(self.scene.convert("RGB"), (0, HEADER))
        d = ImageDraw.Draw(result)
        d.text((20, 12), "PSYCHIC  /  SPRITE MOTION PREVIEW", font=self.font, fill=(226, 224, 242))
        d.text((SIZE - 20, 16), "YOUR 11 SPRITES", font=self.small, fill=(148, 145, 172), anchor="ra")
        phases = ((0, self.formation, "FORM"), (self.formation, self.gather, "ORBIT"),
                  (self.gather, self.burst, "GATHER"), (self.burst, self.end, "RELEASE"))
        for start, stop, label in phases:
            x = 20 + start / self.end * (SIZE - 40)
            end_x = 20 + stop / self.end * (SIZE - 40) - 3
            active = age > 0 and start <= age < stop
            d.rectangle((x, SIZE + HEADER + 4, end_x, SIZE + HEADER + 7), fill=(212, 98, 236) if active else (58, 48, 79))
            d.text(((x + end_x) / 2, SIZE + HEADER + 13), label, font=self.small,
                   fill=(225, 209, 237) if active else (125, 120, 148), anchor="ma")
        return result

    def save(self, only_stills=False):
        OUT.mkdir(parents=True, exist_ok=True)
        moments = (6, 22, 43, 61, 72, 79)
        labels = ("Forming", "Overlapping rings", "Mid attack", "Fast inward orbit", "Breaking apart", "Ribbons fading")
        sheet = Image.new("RGB", (900, 650), (14, 17, 29))
        d = ImageDraw.Draw(sheet)
        for n, (tick, label) in enumerate(zip(moments, labels)):
            frame = self.frame(tick, caption=False)
            x, y = n % 3 * 300, n // 3 * 325
            sheet.paste(frame.resize((300, 300), Image.Resampling.LANCZOS), (x, y))
            d.text((x + 150, y + 303), f"{label}  /  {tick / 60:.2f}s", font=self.small,
                   fill=(211, 197, 227), anchor="ma")
        sheet.save(OUT / "PsychicSequence.png")
        self.frame(43, caption=False).save(OUT / "PsychicMidAttack.png")
        release = Image.new("RGB", (1200, 325), (14, 17, 29))
        rd = ImageDraw.Draw(release)
        for i, tick in enumerate((69, 74, 79, 84)):
            release.paste(self.frame(tick, caption=False).resize((300, 300), Image.Resampling.LANCZOS), (i * 300, 0))
            rd.text((i * 300 + 150, 303), f"Release +{tick - self.burst} ticks", font=self.small,
                    fill=(211, 197, 227), anchor="ma")
        release.save(OUT / "PsychicReleaseReview.png")
        if only_stills:
            print("Saved stills", flush=True)
            return
        frames = [self.frame(tick) for tick in range(0, int(self.end) + 2, 2)]
        # One palette across the entire loop avoids colors flickering frame to frame.
        palette_sheet = Image.new("RGB", (240 * 8, 278 * math.ceil(len(frames) / 8)))
        for i, frame in enumerate(frames):
            palette_sheet.paste(frame.resize((240, 278)), (i % 8 * 240, i // 8 * 278))
        palette = palette_sheet.quantize(colors=256, method=Image.Quantize.MEDIANCUT)
        quantized = [frame.quantize(palette=palette, dither=Image.Dither.NONE) for frame in frames]
        # Alternate GIF hundredths to represent the 30 fps sample exactly.
        durations = [round((i + 1) * 100 / 30) * 10 - round(i * 100 / 30) * 10 for i in range(len(frames))]
        durations[-1] += 500
        quantized[0].save(OUT / "PsychicAttack.gif", save_all=True, append_images=quantized[1:],
                          duration=durations, loop=0, disposal=1, optimize=True)
        quantized[0].save(OUT / "PsychicAttackSlow.gif", save_all=True, append_images=quantized[1:],
                          duration=[d * 2 for d in durations], loop=0, disposal=1, optimize=True)
        manifest = {
            "description": "Preview only, composited from the user's existing Psychic1..11 PNGs.",
            "gameplay_changed": False, "mod_assets_changed": False,
            "source_sha256": self.hashes,
            "phases_ticks": {"formation": self.formation, "hold": self.hold, "gather": self.implosion, "fade": self.fade},
            "roles": {"1": "One translucent accent on the main ring at 32%, no repeated white inner edges", "2+5": "Pink/blue half-ring with purple overlap",
                      "3": "Dark body ring", "4+7": "Larger translucent background circles", "6": "Warm center spots",
                      "8": "Whole purple curls at different sizes, no straight cuts", "9+10": "Original separate half-ring ribbons",
                      "11": "Inner orbit rings with over 8:1 size range"},
            "release_geometry": "Full thick rings stay round while fading. Only the original disconnected arcs of 1, 9 and 10 separate.",
            "frame_bounds": self.audit,
        }
        for relative, original in self.hashes.items():
            assert hashlib.sha256((ROOT / relative).read_bytes()).hexdigest() == original, relative
        (OUT / "PreviewManifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
        for name in ("PsychicAttack.gif", "PsychicAttackSlow.gif"):
            with Image.open(OUT / name) as gif:
                print(name, gif.size, gif.n_frames, (OUT / name).stat().st_size, "bytes", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stills", action="store_true")
    args = parser.parse_args()
    Preview().save(args.stills)
