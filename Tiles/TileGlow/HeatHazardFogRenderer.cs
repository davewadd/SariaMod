using System;
using SariaMod.Performance;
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

        public override void OnWorldUnload() => hazeLayer = null;
        public override void Unload() => hazeLayer = null;
    }
}
