using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    /// <summary>
    /// Short fire tail behind Rova shower meteors. Like the pellet tails it is
    /// one vertex-colored mesh with no texture: a few samples, five bands.
    /// </summary>
    internal sealed class RovaMeteorTail : ModSystem
    {
        internal const int HistoryLength = 10;
        private const int MaxSamples = HistoryLength + 1;
        private const float HeadHalfWidth = 9f;
        private static readonly float[] bandOffsets = { -1f, -0.45f, 0f, 0.45f, 1f };
        private static readonly float[] bandStrengths = { 0f, 0.55f, 1f, 0.55f, 0f };
        private static readonly VertexPositionColor[] vertices = new VertexPositionColor[MaxSamples * 5];
        private static readonly short[] indices = CreateIndices();
        private static readonly Vector2[] samples = new Vector2[MaxSamples];
        // Alpha stays zero so the colors add light like the pellet tails.
        private static readonly Color HeadCore = new Color(255, 244, 190, 0);
        private static readonly Color HeadEdge = new Color(255, 140, 35, 0);
        private static readonly Color TailCore = new Color(255, 92, 22, 0);
        private static readonly Color TailEdge = new Color(150, 28, 8, 0);
        private static BasicEffect effect;

        private static short[] CreateIndices()
        {
            var result = new short[(MaxSamples - 1) * 4 * 6];
            int n = 0;
            for (int i = 1; i < MaxSamples; i++)
                for (int band = 0; band < 4; band++)
                {
                    short a = (short)((i - 1) * 5 + band), b = (short)(i * 5 + band);
                    result[n++] = a; result[n++] = b; result[n++] = (short)(b + 1);
                    result[n++] = a; result[n++] = (short)(b + 1); result[n++] = (short)(a + 1);
                }
            return result;
        }

        internal static void Record(Vector2[] history, ref int count, Vector2 center)
        {
            int kept = Math.Min(count, HistoryLength - 1);
            Array.Copy(history, 0, history, 1, kept);
            history[0] = center;
            count = kept + 1;
        }

        internal static void Draw(Projectile projectile, Vector2[] history, int count)
        {
            if (Main.dedServ) return;
            int sampleCount = 1;
            samples[0] = projectile.Center;
            for (int i = 0; i < count && sampleCount < MaxSamples; i++)
            {
                if (Vector2.DistanceSquared(samples[sampleCount - 1], history[i]) < 0.25f) continue;
                samples[sampleCount++] = history[i];
            }
            if (sampleCount < 2) return;

            float opacity = MathHelper.Clamp(1f - projectile.alpha / 255f, 0f, 1f);
            for (int i = 0; i < sampleCount; i++)
            {
                float progress = i / (float)(sampleCount - 1);
                float fade = (1f - progress) * opacity;
                Vector2 tangent = (samples[Math.Max(0, i - 1)] - samples[Math.Min(sampleCount - 1, i + 1)])
                    .SafeNormalize(Vector2.UnitY);
                Vector2 normal = new Vector2(-tangent.Y, tangent.X);
                float halfWidth = HeadHalfWidth * projectile.scale * MathHelper.Lerp(1f, 0.25f, progress);
                Vector2 center = samples[i] - Main.screenPosition;
                Color core = Color.Lerp(HeadCore, TailCore, progress);
                Color edge = Color.Lerp(HeadEdge, TailEdge, progress);
                for (int band = 0; band < bandOffsets.Length; band++)
                {
                    Color color = (band == 2 ? core : edge) * (bandStrengths[band] * fade);
                    Vector2 point = center + normal * (bandOffsets[band] * halfWidth);
                    vertices[i * 5 + band] = new VertexPositionColor(new Vector3(point, 0f), color);
                }
            }

            GraphicsDevice device = Main.spriteBatch.GraphicsDevice;
            effect ??= new BasicEffect(device) { VertexColorEnabled = true };
            Main.spriteBatch.End();
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;
                effect.World = Main.GameViewMatrix.TransformationMatrix;
                effect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, 0, 1);
                foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, sampleCount * 5,
                        indices, 0, (sampleCount - 1) * 4 * 2);
                }
            }
            finally
            {
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                    DepthStencilState.None, Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            }
        }

        public override void Unload()
        {
            Main.QueueMainThreadAction(() =>
            {
                effect?.Dispose();
                effect = null;
            });
        }
    }
}
