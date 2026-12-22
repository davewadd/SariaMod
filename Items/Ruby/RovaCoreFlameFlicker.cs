using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SariaMod.Items.Ruby
{
    internal static class RovaCoreFlameFlicker
    {
        private static readonly Texture2D[] Masks = new Texture2D[15];
        private static readonly Texture2D[] Sources = new Texture2D[15];

        internal static bool IsFlameColor(Color color)
            => color.A > 0 && color.R >= 180 && color.G >= 95 && color.R >= color.G && color.G > color.B;

        internal static void Draw(SpriteBatch batch, Texture2D texture, Vector2 center,
            RovaCoreLayerAnimation.LayerPose pose, int layer, int identity, int age)
        {
            DrawSprite(batch, texture, center, null, pose.Rotation, texture.Size() * 0.5f,
                new Vector2(pose.Scale), layer, identity, age, pose.Opacity);
        }

        internal static void PrepareMask(Texture2D texture, int layer)
        {
            if (Masks[layer] == null || Masks[layer].IsDisposed || Sources[layer] != texture)
            {
                Masks[layer]?.Dispose();
                Color[] pixels = new Color[texture.Width * texture.Height];
                texture.GetData(pixels);
                for (int i = 0; i < pixels.Length; i++)
                    if (!IsFlameColor(pixels[i])) pixels[i] = Color.Transparent;
                Masks[layer] = new Texture2D(texture.GraphicsDevice, texture.Width, texture.Height);
                Masks[layer].SetData(pixels);
                Sources[layer] = texture;
            }
        }

        internal static void DrawSprite(SpriteBatch batch, Texture2D texture, Vector2 position, Rectangle? source,
            float rotation, Vector2 origin, Vector2 scale, int layer, int identity, int age, float opacity, int? shimmerGroup = null)
        {
            PrepareMask(texture, layer);
            DrawPreparedMask(batch, Masks[layer], position, source, rotation, origin, scale,
                shimmerGroup ?? layer, identity, age, opacity);
        }

        internal static void DrawPreparedMask(SpriteBatch batch, Texture2D mask, Vector2 position, Rectangle? source,
            float rotation, Vector2 origin, Vector2 scale, int shimmerGroup, int identity, int age, float opacity)
        {
            // Match SariaFireHairDraw's four upward-biased shimmer copies and six-tick cadence.
            ulong seed = (ulong)(age / 6) ^ (uint)identity ^ (uint)(shimmerGroup * 397);
            for (int copy = 0; copy < 4; copy++)
            {
                float x = Utils.RandomInt(ref seed, -10, 11) * 0.12f;
                float y = Utils.RandomInt(ref seed, -12, 5) * 0.15f;
                batch.Draw(mask, position + new Vector2(x, y), source,
                    new Color(120, 80, 30, 0) * (0.25f * opacity), rotation, origin,
                    scale, SpriteEffects.None, 0f);
            }
        }

        internal static void Unload()
        {
            for (int i = 0; i < Masks.Length; i++)
            {
                Texture2D old = Masks[i];
                Masks[i] = null;
                if (old != null) Main.QueueMainThreadAction(old.Dispose);
                Sources[i] = null;
            }
        }
    }
}
