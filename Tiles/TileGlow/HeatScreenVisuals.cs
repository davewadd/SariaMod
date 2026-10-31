using System;
using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        // Read the existing proximity-smoothed value, without another timer or
        // a visual source that can independently activate gameplay heat.
        internal static float ScreenHeatVignetteAlpha => MathHelper.Clamp(
            localScreenHeatIntensity * MaximumScreenTintAlpha, 0f, MaximumScreenTintAlpha);
    }

    public sealed class HeatScreenVisuals : ModSystem
    {
        private const int TextureSize = 128;
        private static readonly Color EdgeColor = new Color(192, 19, 5);
        private Texture2D vignetteTexture;
        private LegacyGameInterfaceLayer vignetteLayer;

        private static bool CanDraw => !Main.dedServ && !Main.gameMenu && !Main.mapFullscreen
            && Main.LocalPlayer != null && Main.LocalPlayer.active
            && TileHeatManager.ScreenHeatVignetteAlpha > 0f;

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!CanDraw)
                return;

            // The interface owns the batch. None uses physical screen pixels,
            // independent of UI scale; the first layer leaves interface art untinted.
            vignetteLayer ??= new LegacyGameInterfaceLayer("SariaMod: Heat Vignette",
                DrawVignette, InterfaceScaleType.None);
            layers.Insert(0, vignetteLayer);
        }

        private bool DrawVignette()
        {
            if (!CanDraw || Main.screenWidth <= 0 || Main.screenHeight <= 0)
                return true;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatVignetteDraw);

            // Create/upload only in the draw callback. Resolution changes just
            // resize the same quad, with no replacement texture or extra pass.
            if (vignetteTexture == null || vignetteTexture.IsDisposed)
                vignetteTexture = CreateTexture();
            Main.spriteBatch.Draw(vignetteTexture,
                new Rectangle(0, 0, Main.screenWidth, Main.screenHeight),
                Color.White * TileHeatManager.ScreenHeatVignetteAlpha);
            return true;
        }

        // Fourth-power rounded rectangle: clear central focus, broad smooth
        // shoulders, and zero slope at both ends. Coordinates span -1 to 1.
        internal static float EdgeOpacity(float normalizedX, float normalizedY)
        {
            float x2 = normalizedX * normalizedX;
            float y2 = normalizedY * normalizedY;
            float radius = MathF.Sqrt(MathF.Sqrt(x2 * x2 + y2 * y2));
            float edge = MathHelper.Clamp((radius - 0.38f) / 0.62f, 0f, 1f);
            return edge * edge * (3f - 2f * edge);
        }

        private static Texture2D CreateTexture()
        {
            var pixels = new Color[TextureSize * TextureSize];
            for (int y = 0; y < TextureSize; y++)
            for (int x = 0; x < TextureSize; x++)
            {
                float nx = (x + 0.5f) * 2f / TextureSize - 1f;
                float ny = (y + 0.5f) * 2f / TextureSize - 1f;
                pixels[y * TextureSize + x] = EdgeColor * EdgeOpacity(nx, ny);
            }

            var texture = new Texture2D(Main.instance.GraphicsDevice, TextureSize, TextureSize);
            try
            {
                texture.SetData(pixels);
                return texture;
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }

        public override void Unload()
        {
            vignetteLayer = null;
            Texture2D texture = vignetteTexture;
            vignetteTexture = null;
            if (texture != null)
                Main.QueueMainThreadAction(() => texture.Dispose());
        }
    }
}
