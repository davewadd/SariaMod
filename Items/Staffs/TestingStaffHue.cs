using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SariaMod.Items.Strange
{
    // Recolors the Testing Staff sprite to match its selected projectile. Every
    // pixel's hue turns by the same amount, so the shaft and crystal keep their
    // relative palette. Each staff saves its own shift (TestingStaff.HueShift).
    internal static class TestingStaffHue
    {
        // Measured average hue of the purple crystal in TestingStaff.png.
        private const float CrystalHue = 303f;

        // Target hue per TestingStaffUISystem.ProjectileNames index, mostly
        // measured from each projectile's sprite. Psychic options sit near the
        // crystal's own purple, so they keep the original look.
        private static readonly float[] ProjectileHues =
        {
            203f, // ColdWaveCenter
            33f,  // Flame
            299f, // Locator
            299f, // LocatorPellet
            299f, // LocatorLoop
            33f,  // Explosion
            20f,  // Explosion2
            8f,   // Explosion3
            272f, // IceBarrier
            272f, // IceBarrierDummy
            187f, // WaterBall
            200f, // IceImbuedWaterBall
            215f, // IceBurst
            272f, // FlashBarrier
            0f,   // Barrier incoming shot
            50f,  // Barrier reflected shot
            299f, // Psychic
            260f, // SlowedPsychic
            330f, // oldpsychic
            285f, // Psychic Field
            250f, // Combined barrier test
            120f, // Test Saria
            45f,  // Tile effect area
        };

        // One recolored copy per whole-degree shift; there are only a handful.
        private static readonly Dictionary<int, Texture2D> shiftedTextures = new();
        private static Color[] sourcePixels;

        internal static float GetShift(int projectileIndex)
        {
            if (projectileIndex < 0 || projectileIndex >= ProjectileHues.Length)
                return 0f;
            return NormalizeShift(ProjectileHues[projectileIndex] - CrystalHue);
        }

        internal static float NormalizeShift(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f)
                degrees -= 360f;
            else if (degrees <= -180f)
                degrees += 360f;
            return degrees;
        }

        // Draw thread only. Returns the original when no shift is needed.
        internal static Texture2D GetTexture(Texture2D original, float hueShift)
        {
            int degrees = (int)System.MathF.Round(NormalizeShift(hueShift));
            if (degrees == 0 || original == null)
                return original;
            if (shiftedTextures.TryGetValue(degrees, out Texture2D cached) && !cached.IsDisposed)
                return cached;

            int pixelCount = original.Width * original.Height;
            if (sourcePixels == null || sourcePixels.Length != pixelCount)
            {
                sourcePixels = new Color[pixelCount];
                original.GetData(sourcePixels);
            }

            float turn = degrees / 360f;
            Color[] pixels = new Color[pixelCount];
            for (int i = 0; i < pixelCount; i++)
            {
                Color pixel = sourcePixels[i];
                if (pixel.A == 0)
                    continue;
                Vector3 hsl = Main.rgbToHsl(pixel);
                float hue = hsl.X + turn;
                hue -= (float)System.Math.Floor(hue);
                pixels[i] = Main.hslToRgb(hue, hsl.Y, hsl.Z, pixel.A);
            }

            Texture2D shifted = new Texture2D(original.GraphicsDevice, original.Width, original.Height);
            shifted.SetData(pixels);
            shiftedTextures[degrees] = shifted;
            return shifted;
        }

        internal static void Unload()
        {
            if (shiftedTextures.Count == 0)
                return;
            Texture2D[] textures = new Texture2D[shiftedTextures.Count];
            shiftedTextures.Values.CopyTo(textures, 0);
            shiftedTextures.Clear();
            sourcePixels = null;
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in textures)
                    texture.Dispose();
            });
        }
    }
}
