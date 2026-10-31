using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonFieldTextures : ModSystem
    {
        private static readonly Dictionary<Texture2D, Texture2D> textures = new();
        internal static readonly Color LightWater = new Color(43, 214, 239);
        internal static readonly Color DarkWater = new Color(6, 126, 144);

        private static float Luminance(Color pixel)
            => pixel.A == 0 ? 0f : (pixel.R * 0.2126f + pixel.G * 0.7152f + pixel.B * 0.0722f) / pixel.A;

        internal static Color RecolorWaterPixel(Color pixel, float minimum, float maximum)
        {
            if (pixel.A == 0)
                return Color.Transparent;
            float shade = MathHelper.Clamp((Luminance(pixel) - minimum) / Math.Max(0.001f, maximum - minimum), 0f, 1f);
            return Color.Lerp(DarkWater, LightWater, shade) * (pixel.A / 255f);
        }

        internal static Texture2D GetWaterTexture(Texture2D source)
        {
            if (textures.TryGetValue(source, out Texture2D texture))
                return texture;

            Color[] pixels = new Color[source.Width * source.Height];
            source.GetData(pixels);
            float minimum = 1f, maximum = 0f;
            foreach (Color pixel in pixels)
            {
                if (pixel.A == 0) continue;
                float luminance = Luminance(pixel);
                minimum = Math.Min(minimum, luminance);
                maximum = Math.Max(maximum, luminance);
            }
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = RecolorWaterPixel(pixels[i], minimum, maximum);
            texture = new Texture2D(source.GraphicsDevice, source.Width, source.Height);
            texture.SetData(pixels);
            textures.Add(source, texture);
            return texture;
        }

        public override void Unload()
        {
            var ownedTextures = new List<Texture2D>(textures.Values);
            textures.Clear();
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in ownedTextures)
                    texture.Dispose();
            });
        }
    }
}
