using System;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using SariaMod.Tiles.TerrainRedraw;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.TileGlow
{
    // One connected maximum-combined surface band, not overlapping cloud sprites.
    public sealed class HeatHazardFogRenderer : ModSystem
    {
        private LegacyGameInterfaceLayer hazeLayer;
        internal static bool CanDrawWorld() => !Main.dedServ && !Main.gameMenu && !Main.mapFullscreen;

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!CanDrawWorld() || TileHeatManager.HeatBandCells.Count == 0) return;
            hazeLayer ??= new LegacyGameInterfaceLayer("SariaMod: Molten Surface Band", DrawHaze, InterfaceScaleType.Game);
            layers.Insert(0, hazeLayer);
        }

        internal static Color BandTint(float strength, uint tick)
            => BandTintWithPulse(strength, HeatBandPulse(tick));

        internal static float HeatBandPulse(uint tick)
            => 0.94f + MathF.Sin((tick % 3600u) * (MathHelper.TwoPi / 120f)) * 0.06f;

        internal static Color BandTintWithPulse(float strength, float pulse)
        {
            if (!float.IsFinite(strength)) return Color.Transparent;
            Color color = new Color(255, 46, 6) * (Math.Clamp(strength, 0f, 1f) * 0.44f * pulse);
            color.A = 0; // Emission over native terrain, not an opaque red cloud.
            return color;
        }

        private bool DrawHaze()
        {
            if (!CanDrawWorld()) return true;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatHazardBandDraw);
            int submitted = 0;
            bool begun = false;
            TileBatch batch = Main.tileBatch;
            TileHeatManager.PrepareHeatBandDrawSamples();
            float pulse = HeatBandPulse(Main.GameUpdateCount);
            TileHeatManager.PrepareHeatBandDrawColors(pulse);
            if (ThermalRework.Debug)
            {
                submitted = DrawBand();
                if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatBandDraws, submitted);
                return true;
            }
            try
            {
                var quads = TileHeatManager.HeatBandDrawQuads;
                for (int i = 0; i < quads.Count; i++)
                {
                    var cell = quads[i];
                    float tl = TileHeatManager.GetHeatBandDrawStrength(cell.TL);
                    float tr = TileHeatManager.GetHeatBandDrawStrength(cell.TR);
                    float br = TileHeatManager.GetHeatBandDrawStrength(cell.BR);
                    float bl = TileHeatManager.GetHeatBandDrawStrength(cell.BL);
                    if (tl + tr + br + bl <= 1f / 255f) continue;
                    // Gate previous/current vertices before all graphics work.
                    if (!begun)
                    {
                        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                            DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
                        begun = true;
                    }
                    var colors = new VertexColors(TileHeatManager.GetHeatBandDrawColor(cell.TL), TileHeatManager.GetHeatBandDrawColor(cell.TR),
                        TileHeatManager.GetHeatBandDrawColor(cell.BR), TileHeatManager.GetHeatBandDrawColor(cell.BL));
                    const int spacing = TileHeatManager.HeatBandSpacing;
                    batch.Draw(TextureAssets.MagicPixel.Value,
                        new Vector4(cell.X * spacing - Main.screenPosition.X, cell.Y * spacing - Main.screenPosition.Y, spacing, spacing),
                        new Rectangle(0, 0, 1, 1), colors);
                    submitted++;
                }
            }
            finally
            {
                if (begun)
                {
                    using var flush = PerformanceProfiler.Measure(PerformanceCategory.HeatHazardBandFlush);
                    batch.End();
                }
                if (PerformanceProfiler.Enabled)
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatBandDraws, submitted);
            }
            return true;
        }

        private static TerrainQuads bandQuads;

        // DEBUG (2026-12-22): the same quads written straight into one buffer. Through
        // Terraria's tile batch they took about 1 ms of every frame over a screen of heated
        // ground. Returns how many were drawn.
        private static int DrawBand()
        {
            const int spacing = TileHeatManager.HeatBandSpacing;
            var quads = TileHeatManager.HeatBandDrawQuads;
            bandQuads ??= new TerrainQuads();
            bandQuads.Begin(quads.Count);
            // Whole pixels near the camera, so the positions stay exact far from the world's corner.
            int originX = (int)Main.screenPosition.X, originY = (int)Main.screenPosition.Y, count = 0;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float right = 1f / pixel.Width, bottom = 1f / pixel.Height;
            for (int i = 0; i < quads.Count; i++)
            {
                var cell = quads[i];
                if (TileHeatManager.GetHeatBandDrawStrength(cell.TL) + TileHeatManager.GetHeatBandDrawStrength(cell.TR)
                    + TileHeatManager.GetHeatBandDrawStrength(cell.BR) + TileHeatManager.GetHeatBandDrawStrength(cell.BL) <= 1f / 255f) continue;
                bandQuads.SetQuad(count++, new Rectangle(cell.X * spacing - originX, cell.Y * spacing - originY, spacing, spacing), 0f, 0f, right, bottom,
                    new VertexColors(TileHeatManager.GetHeatBandDrawColor(cell.TL), TileHeatManager.GetHeatBandDrawColor(cell.TR),
                        TileHeatManager.GetHeatBandDrawColor(cell.BR), TileHeatManager.GetHeatBandDrawColor(cell.BL)));
            }
            if (count == 0) return 0;
            bandQuads.AddRun(pixel, count);
            using var flush = PerformanceProfiler.Measure(PerformanceCategory.HeatHazardBandFlush);
            bandQuads.Upload(Matrix.CreateTranslation(originX - Main.screenPosition.X, originY - Main.screenPosition.Y, 0f) * Main.GameViewMatrix.TransformationMatrix);
            bandQuads.DrawRuns(BlendState.AlphaBlend, SamplerState.PointClamp);
            return count;
        }

        public override void OnWorldUnload() => hazeLayer = null;

        public override void Unload()
        {
            hazeLayer = null;
            TerrainQuads owned = bandQuads;
            bandQuads = null;
            if (owned != null) Main.QueueMainThreadAction(owned.Dispose);
        }
    }
}
