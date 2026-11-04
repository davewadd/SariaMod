namespace SariaMod.Performance
{
    // One update and one draw total per tile effect (fire, ice, psychic), so
    // each effect can be followed on its own in the PERF panel, the sample CSV
    // and the spike frames. Every total is the sum of top-level categories that
    // never nest in each other, filled when an update or a frame is committed.
    // Not included: TileHeatCollision (runs inside TileHeatUpdate and from
    // projectile hits), ThermalSpriteCoating and FrostNativeLighting (the per
    // tile hooks inside Terraria's tile redraw, which the profiler counts as
    // "Thermal tile lookups" instead of timing).
    internal static class TileEffectRollups
    {
        private static readonly PerformanceCategory[] FireUpdate = { PerformanceCategory.TileHeatUpdate };
        private static readonly PerformanceCategory[] FireDraw =
        {
            PerformanceCategory.HeatTerrainDraw,
            PerformanceCategory.HeatHazardBandDraw,
            PerformanceCategory.HeatVignetteDraw,
        };
        private static readonly PerformanceCategory[] IceUpdate =
        {
            PerformanceCategory.FrostUpdate,
            PerformanceCategory.FrostScreenUpdate,
        };
        private static readonly PerformanceCategory[] IceDraw =
        {
            PerformanceCategory.FrostMaterialDraw,
            PerformanceCategory.FrostMistDraw,
            PerformanceCategory.FrostVignetteDraw,
        };
        private static readonly PerformanceCategory[] PsychicUpdate = { PerformanceCategory.PsychicTileUpdate };
        private static readonly PerformanceCategory[] PsychicDraw =
        {
            PerformanceCategory.PsychicTileDraw,
            PerformanceCategory.PsychicSpriteCoating,
        };

        internal static void FillUpdate(long[] ticks, int[] calls)
        {
            Fill(ticks, calls, PerformanceCategory.FireTileUpdate, FireUpdate);
            Fill(ticks, calls, PerformanceCategory.IceTileUpdate, IceUpdate);
            Fill(ticks, calls, PerformanceCategory.PsychicTileUpdateTotal, PsychicUpdate);
        }

        internal static void FillRender(long[] ticks, int[] calls)
        {
            Fill(ticks, calls, PerformanceCategory.FireTileDraw, FireDraw);
            Fill(ticks, calls, PerformanceCategory.IceTileDraw, IceDraw);
            Fill(ticks, calls, PerformanceCategory.PsychicTileDrawTotal, PsychicDraw);
        }

        internal static PerformanceCategory[] PartsOf(PerformanceCategory total) => total switch
        {
            PerformanceCategory.FireTileUpdate => FireUpdate,
            PerformanceCategory.FireTileDraw => FireDraw,
            PerformanceCategory.IceTileUpdate => IceUpdate,
            PerformanceCategory.IceTileDraw => IceDraw,
            PerformanceCategory.PsychicTileUpdateTotal => PsychicUpdate,
            PerformanceCategory.PsychicTileDrawTotal => PsychicDraw,
            _ => System.Array.Empty<PerformanceCategory>(),
        };

        // One call per update or frame in which any part ran, so the panel's
        // per call figure is the total for that update or frame.
        private static void Fill(long[] ticks, int[] calls, PerformanceCategory total, PerformanceCategory[] parts)
        {
            long sum = 0L;
            int ran = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                sum += ticks[(int)parts[i]];
                ran += calls[(int)parts[i]];
            }
            ticks[(int)total] = sum;
            calls[(int)total] = ran > 0 ? 1 : 0;
        }
    }
}
