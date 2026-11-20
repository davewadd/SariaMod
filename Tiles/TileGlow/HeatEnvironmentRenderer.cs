using System;
using SariaMod.Performance;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // Retained as a pure reference for the previous material's regression checks.
    // The live renderer below no longer creates or draws this grain atlas.
    internal static class HeatEnvironmentMaterial
    {
        internal static Color Pattern(int worldX, int worldY)
        {
            int x = worldX & 63, y = worldY & 63;
            uint hash = (uint)x * 374761393u + (uint)y * 668265263u;
            hash = (hash ^ (hash >> 13)) * 1274126177u;
            float grain = ((hash ^ (hash >> 16)) & 255) / 255f;
            // Broad veins continue across cell boundaries. Only sparse flecks
            // turn orange; the body stays red with dark, readable relief.
            float vein = MathF.Abs(MathF.Sin(x * MathHelper.TwoPi / 32f
                + MathF.Sin(y * MathHelper.TwoPi / 64f) * 1.7f));
            bool ember = vein > 0.97f && grain > 0.70f;
            Color tint = ember ? new Color(255, 114, 28)
                : Color.Lerp(new Color(112, 8, 5), new Color(233, 31, 9), grain * 0.65f + vein * 0.35f);
            return tint * (ember ? 0.94f : 0.65f + grain * 0.22f);
        }

        internal static Color[] CreatePixels()
        {
            var pixels = new Color[IceFrostMaterial.AtlasWidth * IceFrostMaterial.AtlasHeight];
            for (int shape = 0; shape < IceFrostMaterial.ShapeCount; shape++)
            for (int py = 0; py < 4; py++)
            for (int px = 0; px < 4; px++)
            {
                Rectangle source = IceFrostMaterial.Source(px, py, shape);
                for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    if (IceFrostMaterial.Contains(shape, x, y))
                        pixels[(source.Y + y) * IceFrostMaterial.AtlasWidth + source.X + x] = Pattern(px * 16 + x, py * 16 + y);
            }
            return pixels;
        }
    }

    public sealed class HeatEnvironmentRenderer : ModSystem
    {
        public override void PostDrawTiles()
        {
            if (Main.dedServ || Main.gameMenu || TileHeatManager.HeatMaterialCells.Count == 0) return;
            // DEBUG: drawn by the graphics card (HeatMoltenTerrain.Gpu.cs).
            if (TileHeatManager.TryDrawHeatGpuGlow()) return;
            TileBatch batch = Main.tileBatch;
            if (batch == null) return;
            // The cached image is composited when it is usable (HeatMoltenTerrain.Cache.cs).
            if (TileHeatManager.TryDrawMoltenCache()) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainDraw);
            using var prepared = TileHeatManager.PrepareMoltenDraw();
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            try
            {
                TileHeatManager.DrawMoltenTerrain(batch);
            }
            finally
            {
                using var flush = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainFlush);
                batch.End();
            }
            // Foundation is complete before any relief. Texture sorting this
            // additive-only pass groups native artwork without repainting it.
            batch.Begin(SpriteSortMode.Texture, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            try { TileHeatManager.DrawMoltenTerrainRelief(batch); }
            finally
            {
                using var flush = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainFlush);
                batch.End();
            }
        }
    }
}
