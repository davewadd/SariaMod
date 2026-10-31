using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Dusts;
using SariaMod.TileGlow;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    internal sealed class RovaCoreHeatVisual
    {
        private const int MaximumParticles = 24;
        private static readonly ModDust[] DustBehaviors = { new FlameDust(), new SmokeDust6(), new SmokeDust() };
        private static readonly string[] DustNames = { "FlameDust", "SmokeDust6", "SmokeDust" };
        private static readonly Asset<Texture2D>[] DustTextures = new Asset<Texture2D>[3];
        private const int GlowExtent = 80;
        private const int GlowSpacing = TileHeatManager.HeatBandSpacing;
        private const int GlowRowSize = GlowExtent * 2 / GlowSpacing + 1;
        private static readonly Vector2[] GlowGeometry = CreateGlowGeometry();
        // Drawing is synchronous on the graphics thread; reuse the corner colors
        // between adjacent quads without retaining state from a previous center.
        private static readonly Color[] GlowColors = new Color[GlowRowSize * GlowRowSize];
        private readonly List<(Dust Dust, int Kind)> particles = new(MaximumParticles);

        internal static void PrepareAssets()
        {
            for (int kind = 0; kind < DustTextures.Length; kind++)
                DustTextures[kind] ??= ModContent.Request<Texture2D>(
                    "SariaMod/Dusts/" + DustNames[kind], AssetRequestMode.ImmediateLoad);
        }

        private static Vector2[] CreateGlowGeometry()
        {
            var vertices = new Vector2[GlowRowSize * GlowRowSize];
            int index = 0;
            for (int y = -GlowExtent; y <= GlowExtent; y += GlowSpacing)
            for (int x = -GlowExtent; x <= GlowExtent; x += GlowSpacing)
            {
                float px = x, py = y;
                vertices[index++] = new Vector2(MathF.Atan2(py, px) * 3f, MathF.Sqrt(px * px + py * py));
            }
            return vertices;
        }

        private static Color[] PrepareGlowColors(int age, float opacity, float pulse)
        {
            for (int i = 0; i < GlowGeometry.Length; i++)
            {
                Vector2 vertex = GlowGeometry[i];
                float radius = 56f + MathF.Sin(vertex.X + age * 0.025f) * 2f;
                float distance = vertex.Y - radius;
                float width = distance < 0f ? TileHeatManager.HeatBandInnerWidth : TileHeatManager.HeatBandOuterWidth;
                float strength = Math.Clamp(1f - MathF.Abs(distance) / width, 0f, 1f);
                strength = strength * strength * (3f - 2f * strength);
                GlowColors[i] = HeatHazardFogRenderer.BandTintWithPulse(strength * opacity, pulse);
            }
            return GlowColors;
        }

        internal void Update(Vector2 center, float scale, float opacity)
        {
            if (Main.dedServ) return;
            for (int i = particles.Count - 1; i >= 0; i--)
            {
                var particle = particles[i];
                DustBehaviors[particle.Kind].Update(particle.Dust);
                if (!particle.Dust.active || particle.Dust.alpha >= 255 || particle.Dust.scale < 0.01f)
                    particles.RemoveAt(i);
            }

            // About one quarter of the terrain emission around an equivalent circumference.
            if (particles.Count >= MaximumParticles || Main.rand.NextFloat() >= 0.12f * opacity) return;
            int choice = Main.rand.Next(6);
            int kind = choice < 3 ? 0 : choice < 5 ? 1 : 2;
            Vector2 position = center + Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(40f, 60f) * scale;
            Vector2 velocity = kind switch
            {
                0 => new Vector2(Main.rand.NextFloat(-0.45f, 0.45f), Main.rand.NextFloat(-1.45f, -0.35f)),
                1 => new Vector2(Main.rand.NextFloat(-0.8f, 0.8f), Main.rand.NextFloat(-2.4f, -0.8f)),
                _ => new Vector2(Main.rand.NextFloat(-0.25f, 0.25f), Main.rand.NextFloat(-0.7f, -0.15f))
            };
            // Private dust instances use the existing dust behavior and artwork, but cannot
            // enter Terraria's foreground dust pass above the core's ribbons.
            var dust = new Dust { active = true, position = position, velocity = velocity,
                frame = new Rectangle(0, Main.rand.Next(3) * 10, 8, 8), noGravity = true };
            DustBehaviors[kind].OnSpawn(dust);
            dust.velocity = velocity;
            if (kind == 2) dust.fadeIn = 0.25f;
            particles.Add((dust, kind));
        }

        internal void Draw(Vector2 worldCenter, Vector2 drawCenter, float scale, float opacity, int age)
        {
            if (Main.dedServ || opacity <= 0.005f) return;
            DrawGlow(drawCenter, scale, opacity, age);
            foreach (var particle in particles)
            {
                Texture2D texture = (DustTextures[particle.Kind] ??= ModContent.Request<Texture2D>(
                    "SariaMod/Dusts/" + DustNames[particle.Kind], AssetRequestMode.ImmediateLoad)).Value;
                Dust dust = particle.Dust;
                Color color = DustBehaviors[particle.Kind].GetAlpha(dust, Color.White)
                    ?? Color.White * MathHelper.Clamp(1f - dust.alpha / 255f, 0f, 1f);
                Main.spriteBatch.Draw(texture, drawCenter + dust.position - worldCenter, dust.frame,
                    color * opacity, dust.rotation, new Vector2(4f), dust.scale, SpriteEffects.None, 0f);
            }
        }

        private static void DrawGlow(Vector2 center, float scale, float opacity, int age)
        {
            TileBatch tiles = Main.tileBatch;
            if (tiles == null) return;
            SpriteBatch sprites = Main.spriteBatch;
            var previous = new RovaCoreLayerWarp.BatchState(sprites);
            sprites.End();
            bool begun = false;
            try
            {
                tiles.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, previous.Rasterizer, null, previous.Transform);
                begun = true;
                float pulse = HeatHazardFogRenderer.HeatBandPulse(Main.GameUpdateCount);
                Color[] colors = PrepareGlowColors(age, opacity, pulse);
                for (int row = 0; row < GlowRowSize - 1; row++)
                for (int column = 0; column < GlowRowSize - 1; column++)
                {
                    int corner = row * GlowRowSize + column;
                    var tl = colors[corner]; var tr = colors[corner + 1];
                    var br = colors[corner + GlowRowSize + 1]; var bl = colors[corner + GlowRowSize];
                    if (tl.R + tr.R + br.R + bl.R == 0) continue;
                    int x = column * GlowSpacing - GlowExtent, y = row * GlowSpacing - GlowExtent;
                    tiles.Draw(TextureAssets.MagicPixel.Value,
                        new Vector4(center.X + x * scale, center.Y + y * scale, GlowSpacing * scale, GlowSpacing * scale),
                        new Rectangle(0, 0, 1, 1), new VertexColors(tl, tr, br, bl));
                }
            }
            finally
            {
                try { if (begun) tiles.End(); }
                finally { previous.Restore(sprites); }
            }
        }

        internal static void Unload() => Array.Clear(DustTextures, 0, DustTextures.Length);
    }
}
