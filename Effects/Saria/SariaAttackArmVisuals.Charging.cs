using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed partial class SariaAttackArmVisuals
    {
        private static readonly Dictionary<Texture2D, ArmFrames> chargingCache = new();
        private static readonly Dictionary<Texture2D, ArmFrames> chargingBodyCache = new();
        private static readonly Dictionary<Texture2D, ArmFrames> electricityCache = new();

        private static uint ColorKey(Color color) => color.PackedValue & 0x00ffffff;

        internal static bool IsChargingArmVisible(Projectile projectile, int channelState, int isCharging)
            => channelState > 0 && (projectile.frame < 20 || isCharging >= 1)
                || projectile.ModProjectile is Saria saria && saria.HasReleasedChargingArm;

        // The frames the charging masks hold the magic arm on: charging F5 to F12, walking, running and
        // flying F37 to F43, falling F98 and F99.
        internal static bool IsChargingArmFrame(int frame)
            => frame >= 4 && frame <= 11 || frame >= 36 && frame <= 42 || frame == 97 || frame == 98;

        // Facing left while charging, the left charging mask replaces the left arm sheet only on the
        // charging arm frames (and on the attack frames, as before). On every other frame the left arm
        // sheet draws as usual.
        internal static bool HidesLeftArm(bool chargingArmVisible, int frame)
            => chargingArmVisible && (IsChargingArmFrame(frame) || IsAttackFrame(frame));

        internal static bool HidesLeftArm(Projectile projectile, int channelState, int isCharging)
            => HidesLeftArm(IsChargingArmVisible(projectile, channelState, isCharging), ChargingVisualFrame(projectile));

        internal static int ChargingVisualFrame(Projectile projectile)
            => projectile.ModProjectile is Saria saria && saria.HasReleasedChargingArm
                ? saria.ChargingArmFrame : projectile.frame;

        private static ArmFrames GetElectricityPrepared(Texture2D source)
        {
            if (!electricityCache.TryGetValue(source, out ArmFrames prepared))
            {
                prepared = Prepare(source, 14, 0, composite: true);
                electricityCache.Add(source, prepared);
            }
            return prepared;
        }

        internal static void DrawChargingElectricity(Projectile projectile, Texture2D source,
            Color lightColor, int offsetX, int offsetY)
        {
            ArmFrames prepared = GetElectricityPrepared(source);
            Rectangle frame = prepared.Frames[(int)(Main.GameUpdateCount / 3 % 14)];
            if (frame.Width == 0) return;
            Vector2 position = projectile.Center - Main.screenPosition
                + new Vector2(offsetX, projectile.gfxOffY + offsetY);
            Color color = Color.Lerp(lightColor, Color.WhiteSmoke, 100f);
            Main.spriteBatch.Draw(prepared.Texture, position, frame, projectile.GetAlpha(color),
                projectile.rotation, frame.Size() * 0.5f, projectile.scale, SpriteEffects.None, 0f);
        }

        private static HashSet<uint> ChargingPalette(Texture2D source, int frameCount)
        {
            // The held-charge pose contains the energy ramp without the ordinary
            // arm pixels present in the startup and left-facing mask frames.
            int height = source.Height / frameCount;
            var pixels = new Color[source.Width * height];
            source.GetData(0, new Rectangle(0, 9 * height, source.Width, height), pixels, 0, pixels.Length);
            var palette = new HashSet<uint>();
            foreach (Color color in pixels)
                if (color.A > 0) palette.Add(ColorKey(color));
            return palette;
        }

        private static ArmFrames GetChargingPrepared(Texture2D source, int frameCount, int form)
        {
            if (!chargingCache.TryGetValue(source, out ArmFrames prepared))
            {
                int style = form == 2 || form == 4 || form == 6 ? form : 0;
                prepared = Prepare(source, frameCount, style, ChargingPalette(source, frameCount));
                chargingCache.Add(source, prepared);
            }
            return prepared;
        }

        internal static Texture2D GetChargingFrame(Texture2D source, int frame, int frameCount, int form, out Rectangle rectangle)
        {
            ArmFrames prepared = GetChargingPrepared(source, frameCount, form);
            rectangle = prepared.Frames[Math.Clamp(frame, 0, prepared.Frames.Length - 1)];
            return rectangle.Width == 0 ? null : prepared.Texture;
        }

        private static ArmFrames GetChargingBodyPrepared(Texture2D body, int frameCount, int form)
        {
            if (chargingBodyCache.TryGetValue(body, out ArmFrames prepared)) return prepared;
            // The 99 frame charging masks, built from the condensed sheets (SariaChargingMaskComposite).
            Texture2D right = global::SariaMod.Items.Strange.SariaChargingMaskComposite.GetMask(form, true);
            Texture2D left = global::SariaMod.Items.Strange.SariaChargingMaskComposite.GetMask(form, false);
            return PrepareChargingBody(body, right, left, frameCount);
        }

        private static ArmFrames PrepareChargingBody(Texture2D body, Texture2D right, Texture2D left, int frameCount)
        {
            if (chargingBodyCache.TryGetValue(body, out ArmFrames cached)) return cached;
            var palette = ChargingPalette(right, frameCount);
            palette.UnionWith(ChargingPalette(left, frameCount));
            int width = body.Width, height = body.Height / frameCount;
            const int firstFrame = 4, frameTotal = 8;
            var bodyPixels = new Color[width * height * frameTotal];
            var maskPixels = new Color[bodyPixels.Length];
            var region = new Rectangle(0, firstFrame * height, width, height * frameTotal);
            body.GetData(0, region, bodyPixels, 0, bodyPixels.Length);
            right.GetData(0, region, maskPixels, 0, maskPixels.Length);
            var frames = new Rectangle[frameCount];
            bool anyChanged = false;
            for (int f = 0; f < frameTotal; f++)
            {
                int minX = width, minY = height, maxX = -1, maxY = -1;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        Color color = maskPixels[(f * height + y) * width + x];
                        if (color.A == 0 || !palette.Contains(ColorKey(color))) continue;
                        minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                        maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                    }
                if (maxX < 0) continue;
                // The body's embedded arm can extend a few pixels past the mask.
                // Only its energy colors inside this local arm region are replaced.
                bool changed = false;
                for (int y = Math.Max(0, minY - Padding); y <= Math.Min(height - 1, maxY + Padding); y++)
                    for (int x = Math.Max(0, minX - Padding); x <= Math.Min(width - 1, maxX + Padding); x++)
                    {
                        int index = (f * height + y) * width + x;
                        Color color = bodyPixels[index];
                        if (color.A == 0 || !palette.Contains(ColorKey(color))) continue;
                        bodyPixels[index] = Color.Transparent;
                        changed = anyChanged = true;
                    }
                if (changed) frames[firstFrame + f] = new Rectangle(0, f * height, width, height);
            }
            Texture2D texture = null;
            if (anyChanged)
            {
                texture = new Texture2D(body.GraphicsDevice, width, height * frameTotal);
                texture.SetData(bodyPixels);
            }
            var prepared = new ArmFrames { Texture = texture, Frames = frames };
            chargingBodyCache.Add(body, prepared);
            return prepared;
        }

        internal static void DrawBody(Projectile projectile, Texture2D body, int form, bool charging,
            Color lightColor, bool glow = false, float glowStrength = 1f)
        {
            if (charging && projectile.frame >= 4 && projectile.frame <= 11)
            {
                ArmFrames prepared = GetChargingBodyPrepared(body, Main.projFrames[projectile.type], form);
                Rectangle frame = prepared.Frames[projectile.frame];
                if (frame.Width > 0)
                {
                    SariaDrawingExtensions.DrawChargingBody(projectile, prepared.Texture, frame, lightColor, glow, glowStrength);
                    return;
                }
            }
            projectile.SariaMaindraw(body, glow, true, false, 1, 1, lightColor, glowStrength: glowStrength);
        }

        private static void UnloadChargingFrames()
        {
            foreach (ArmFrames prepared in chargingCache.Values)
            {
                prepared.Texture?.Dispose();
                prepared.Accent?.Dispose();
                prepared.Solid?.Dispose();
            }
            foreach (ArmFrames prepared in chargingBodyCache.Values) prepared.Texture?.Dispose();
            foreach (ArmFrames prepared in electricityCache.Values) prepared.Texture?.Dispose();
            chargingCache.Clear();
            chargingBodyCache.Clear();
            electricityCache.Clear();
        }
    }
}
