using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed partial class SariaAttackArmVisuals : ModSystem
    {
        private const int Padding = 4;
        // The attack arm lives on F44 to F57 of the charge mask sheets.
        internal const int FirstAttackFrame = 43, LastAttackFrame = 56;
        internal static bool IsAttackFrame(int frame) => frame >= FirstAttackFrame && frame <= LastAttackFrame;
        private sealed class ArmFrames
        {
            internal Texture2D Texture;
            internal Texture2D Accent;
            internal Texture2D Solid;
            internal bool[] SolidFrames;
            internal Rectangle[] Frames;
        }
        private static readonly Dictionary<(Texture2D Source, int Style), ArmFrames> cache = new();

        public override void PostSetupContent()
        {
            if (Main.dedServ) return;
            Main.QueueMainThreadAction(() =>
            {
                for (int form = 1; form <= 7; form++)
                    foreach (string side in new[] { "Left", "Right" })
                    {
                        // One sheet per side holds the charging arm and the attack arm (99 frames, built from the
                        // condensed sheet by SariaChargingMaskComposite).
                        Texture2D charge = global::SariaMod.Items.Strange.SariaChargingMaskComposite.GetMask(form - 1, side == "Right");
                        GetStyledFrame(charge, 0, 99, form - 1, out _);
                        GetChargingPrepared(charge, 99, form - 1);
                    }
                for (int form = 0; form < 7; form++)
                {
                    Texture2D electricity = ModContent.Request<Texture2D>(
                        $"SariaMod/Items/Strange/{form + 1}SariaAnimations/{form + 1}ChargingSpark", AssetRequestMode.ImmediateLoad).Value;
                    GetElectricityPrepared(electricity);
                    Texture2D body = SariaBodyComposite.GetBody(form);
                    if (body != null)
                        GetChargingBodyPrepared(body, 99, form);
                    // A form with its own left body sheet (the zora's left tunic) gets that one ready too.
                    Texture2D leftBody = SariaBodyComposite.GetBody(form, left: true);
                    if (leftBody != null && leftBody != body)
                        GetChargingBodyPrepared(leftBody, 99, form);
                }
            });
        }

        internal static Texture2D GetFrame(Texture2D source, int frame, int frameCount, out Rectangle rectangle)
            => GetStyledFrame(source, frame, frameCount, -1, out rectangle);

        internal static Texture2D GetStyledFrame(Texture2D source, int frame, int frameCount, int form, out Rectangle rectangle)
        {
            ArmFrames prepared = GetPrepared(source, frameCount, form);
            rectangle = prepared.Frames[Math.Clamp(frame, 0, prepared.Frames.Length - 1)];
            return rectangle.Width == 0 ? null : prepared.Texture;
        }

        private static ArmFrames GetPrepared(Texture2D source, int frameCount, int form)
        {
            int style = form == 2 || form == 4 || form == 6 ? form : 0;
            var key = (source, style);
            if (!cache.TryGetValue(key, out ArmFrames prepared))
            {
                prepared = Prepare(source, frameCount, style);
                cache.Add(key, prepared);
            }
            return prepared;
        }

        private static float BlurWeight(int offset, bool wide)
        {
            int distance = Math.Abs(offset);
            return wide ? distance switch { 0 => 0.227f, 1 => 0.1946f, 2 => 0.1216f, 3 => 0.0541f, _ => 0.0162f }
                : distance == 0 ? 0.375f : distance == 1 ? 0.234375f : distance == 2 ? 0.0625f : 0.015625f;
        }

        private static ArmFrames Prepare(Texture2D source, int frameCount, int style, HashSet<uint> energyPalette = null, bool composite = false)
        {
            int height = source.Height / frameCount, width = source.Width;
            var pixels = new Color[source.Width * source.Height];
            source.GetData(pixels);
            bool straightAlpha = false;
            foreach (Color p in pixels)
                if (p.R > p.A || p.G > p.A || p.B > p.A) { straightAlpha = true; break; }
            var occupied = new bool[frameCount];
            int count = 0;
            for (int f = 0; f < frameCount; f++)
                for (int i = f * height * width; i < (f + 1) * height * width; i++)
                    if (pixels[i].A > 0) { occupied[f] = true; count++; break; }
            var frames = new Rectangle[frameCount];
            if (count == 0) return new ArmFrames { Frames = frames };
            int cellWidth = width + Padding * 2, cellHeight = height + Padding * 2;
            var output = new Color[cellWidth * cellHeight * count];
            var solid = energyPalette == null ? null : new Color[output.Length];
            var solidFrames = energyPalette == null ? null : new bool[frameCount];
            bool hasSolid = false;
            var input = new Vector3[cellWidth * cellHeight];
            var horizontal = new Vector3[input.Length];
            bool ghost = style == 6, fire = style == 2, wide = false;
            int radius = 3;
            float smoothing = 0.72f;
            bool charging = energyPalette != null || composite;
            var coverage = ghost || charging ? new float[input.Length] : null;
            var horizontalCoverage = ghost ? new float[input.Length] : null;
            var flame = fire ? new Vector3[input.Length] : null;
            var horizontalFlame = fire ? new Vector3[input.Length] : null;
            var accent = ghost || fire ? new Color[output.Length] : null;
            int slot = 0;
            for (int f = 0; f < frameCount; f++)
            {
                if (!occupied[f]) continue;
                Array.Clear(input, 0, input.Length);
                if (coverage != null) Array.Clear(coverage, 0, coverage.Length);
                if (fire) Array.Clear(flame, 0, flame.Length);
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        Color p = pixels[(f * height + y) * width + x];
                        int index = (y + Padding) * cellWidth + x + Padding;
                        Vector3 color = p.ToVector3() * (straightAlpha ? p.A / 255f : 1f);
                        if (energyPalette != null && p.A > 0 && !energyPalette.Contains(ColorKey(p)))
                        {
                            solid[slot * cellHeight * cellWidth + index] = new Color(color.X, color.Y, color.Z, p.A / 255f);
                            hasSolid = solidFrames[f] = true;
                            continue;
                        }
                        input[index] = color;
                        if (coverage != null) coverage[index] = p.A / 255f;
                        if (fire && RovaCoreFlameFlicker.IsFlameColor(p))
                            flame[index] = color;
                    }
                // Blur the existing color ramps once. A narrow bright center and a
                // wider dim edge use the same additive treatment as Locator tails.
                for (int y = 0; y < cellHeight; y++)
                    for (int x = 0; x < cellWidth; x++)
                    {
                        Vector3 sum = Vector3.Zero;
                        Vector3 flameSum = Vector3.Zero;
                        float alphaSum = 0f;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int sample = x + k;
                            if ((uint)sample >= cellWidth) continue;
                            float weight = BlurWeight(k, wide);
                            sum += input[y * cellWidth + sample] * weight;
                            if (fire) flameSum += flame[y * cellWidth + sample] * weight;
                            if (ghost) alphaSum += coverage[y * cellWidth + sample] * weight;
                        }
                        horizontal[y * cellWidth + x] = sum;
                        if (fire) horizontalFlame[y * cellWidth + x] = flameSum;
                        if (ghost) horizontalCoverage[y * cellWidth + x] = alphaSum;
                    }
                for (int y = 0; y < cellHeight; y++)
                    for (int x = 0; x < cellWidth; x++)
                    {
                        Vector3 blur = Vector3.Zero;
                        Vector3 flameBlur = Vector3.Zero;
                        float alphaBlur = 0f;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int sample = y + k;
                            if ((uint)sample >= cellHeight) continue;
                            float weight = BlurWeight(k, wide);
                            blur += horizontal[sample * cellWidth + x] * weight;
                            if (fire) flameBlur += horizontalFlame[sample * cellWidth + x] * weight;
                            if (ghost) alphaBlur += horizontalCoverage[sample * cellWidth + x] * weight;
                        }
                        int index = y * cellWidth + x;
                        int outputIndex = slot * cellHeight * cellWidth + index;
                        Vector3 color = Vector3.Lerp(input[index], blur, smoothing);
                        float alpha = 0f;
                        if (charging)
                        {
                            // Match the normal arm's softened back pass, authored
                            // solid center, and softened front pass in one cached draw.
                            float coreAlpha = coverage[index];
                            color += (input[index] + color * (1f - coreAlpha)) * (1f - alpha);
                            alpha += (coreAlpha + alpha * (1f - coreAlpha)) * (1f - alpha);
                        }
                        output[outputIndex] = new Color(color.X, color.Y, color.Z, alpha);
                        if (ghost) accent[outputIndex] = new Color(28, 20, 20) * (alphaBlur * 0.55f);
                        if (fire)
                        {
                            Vector3 softFlame = Vector3.Lerp(flame[index], flameBlur, smoothing);
                            accent[outputIndex] = new Color(softFlame.X, softFlame.Y, softFlame.Z, 0f);
                        }
                    }
                frames[f] = new Rectangle(0, slot++ * cellHeight, cellWidth, cellHeight);
            }
            var texture = new Texture2D(source.GraphicsDevice, cellWidth, cellHeight * count);
            texture.SetData(output);
            Texture2D accentTexture = null;
            if (accent != null)
            {
                accentTexture = new Texture2D(source.GraphicsDevice, cellWidth, cellHeight * count);
                accentTexture.SetData(accent);
            }
            Texture2D solidTexture = null;
            if (hasSolid)
            {
                solidTexture = new Texture2D(source.GraphicsDevice, cellWidth, cellHeight * count);
                solidTexture.SetData(solid);
            }
            return new ArmFrames { Texture = texture, Accent = accentTexture, Solid = solidTexture, SolidFrames = solidFrames, Frames = frames };
        }

        internal static void Draw(Projectile projectile, Texture2D source, int form, Color lightColor)
            => DrawStyledArm(projectile, source, form, lightColor, false);

        internal static void DrawCharging(Projectile projectile, Texture2D source, int form, Color lightColor)
            => DrawStyledArm(projectile, source, form, lightColor, true);

        private static void DrawStyledArm(Projectile projectile, Texture2D source, int form, Color lightColor, bool charging)
        {
            ArmFrames prepared = charging ? GetChargingPrepared(source, Main.projFrames[projectile.type], form)
                : GetPrepared(source, Main.projFrames[projectile.type], form);
            int visualFrame = charging ? ChargingVisualFrame(projectile) : projectile.frame;
            if (!charging && !IsAttackFrame(visualFrame)) return;
            int frameIndex = Math.Clamp(visualFrame, 0, prepared.Frames.Length - 1);
            Rectangle frame = prepared.Frames[frameIndex];
            if (frame.Width == 0) return;
            if (prepared.Solid != null && prepared.SolidFrames[frameIndex])
                SariaDrawingExtensions.DrawChargingArm(projectile, prepared.Solid, frame, lightColor);
            Vector2 position = projectile.Center - Main.screenPosition + new Vector2(0f, projectile.gfxOffY + 1f);
            if (form == 6)
            {
                float phase = Main.GlobalTimeWrappedHourly * 3f + projectile.whoAmI * 0.31f;
                Vector2 drift = new Vector2(MathF.Sin(phase) * 0.8f, -0.75f + MathF.Cos(phase) * 0.35f) * projectile.scale;
                Color shadow = Color.White * (0.65f * (1f - projectile.alpha / 255f));
                Main.spriteBatch.Draw(prepared.Accent, position + drift, frame, shadow, projectile.rotation,
                    frame.Size() * 0.5f, projectile.scale, SpriteEffects.None, 0f);
                Main.spriteBatch.Draw(prepared.Accent, position - drift, frame, shadow, projectile.rotation,
                    frame.Size() * 0.5f, projectile.scale, SpriteEffects.None, 0f);
                if (charging) SariaDrawingExtensions.DrawChargingArm(projectile, prepared.Texture, frame, lightColor);
                else SariaDrawingExtensions.DrawAttackArm(projectile, prepared.Texture, frame, lightColor);
                return;
            }
            if (charging) SariaDrawingExtensions.DrawChargingArm(projectile, prepared.Texture, frame, lightColor);
            else SariaDrawingExtensions.DrawAttackArm(projectile, prepared.Texture, frame, lightColor);
            if (form == 2)
                RovaCoreFlameFlicker.DrawPreparedMask(Main.spriteBatch, prepared.Accent, position, frame, projectile.rotation,
                    frame.Size() * 0.5f, new Vector2(projectile.scale), 0, projectile.whoAmI,
                    (int)(Main.GameUpdateCount % int.MaxValue), 1.5f * (1f - projectile.alpha / 255f));
        }

        public override void Unload()
        {
            Main.QueueMainThreadAction(() =>
            {
                foreach (ArmFrames frames in cache.Values)
                {
                    frames.Texture?.Dispose();
                    frames.Accent?.Dispose();
                }
                cache.Clear();
                UnloadChargingFrames();
            });
        }
    }
}
