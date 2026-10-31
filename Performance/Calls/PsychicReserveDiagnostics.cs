using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal struct PsychicSceneTotals
    {
        private int sarias, others, waterCores, waterFields, rovaCores;
        internal void Observe(Projectile projectile)
        {
            if (projectile.ModProjectile is Items.Sapphire.WaterSummon) waterCores++;
            if (projectile.ModProjectile is Items.Sapphire.WaterSummonField) waterFields++;
            if (projectile.ModProjectile is Items.Ruby.RovaCenter) rovaCores++;
            if (projectile.ModProjectile is Saria) sarias++;
            else if (projectile.ModProjectile is not PsychicFieldProjectile) others++;
        }
        internal void Publish()
        {
            PerformanceProfiler.SetCounter(PerformanceCounter.ActiveSarias, sarias);
            PerformanceProfiler.SetCounter(PerformanceCounter.OtherProjectiles, others);
            PerformanceProfiler.SetCounter(PerformanceCounter.EntitySampleTick, (long)Main.GameUpdateCount);
            PerformanceProfiler.SetCounter(PerformanceCounter.WaterSummonCores, waterCores);
            PerformanceProfiler.SetCounter(PerformanceCounter.WaterSummonFields, waterFields);
            PerformanceProfiler.SetCounter(PerformanceCounter.RovaCenters, rovaCores);
        }
    }

    internal static class PsychicReserveDiagnostics
    {
        internal static PerformanceScope MeasureUpdate() => PerformanceProfiler.Measure(PerformanceCategory.PsychicReserveUpdate);
        internal static PerformanceScope MeasureDraw() => PerformanceProfiler.Measure(PerformanceCategory.PsychicReserveDraw);
        internal static PerformanceScope MeasureFieldDraw() => PerformanceProfiler.Measure(PerformanceCategory.PsychicFieldDraw);
        internal static PerformanceScope MeasureTileUpdate() => PerformanceProfiler.Measure(PerformanceCategory.PsychicTileUpdate);
        internal static PerformanceScope MeasureTileDraw() => PerformanceProfiler.Measure(PerformanceCategory.PsychicTileDraw);
        internal static PerformanceScope MeasureTilePrepare() => PerformanceProfiler.Measure(PerformanceCategory.PsychicTilePrepare);
        internal static PerformanceScope MeasureTileMaterial(bool relief) => PerformanceProfiler.Measure(relief
            ? PerformanceCategory.PsychicTileRelief : PerformanceCategory.PsychicTileFoundation);
        internal static PerformanceScope MeasureTileFlush() => PerformanceProfiler.Measure(PerformanceCategory.PsychicTileFlush);
        internal static PerformanceScope MeasureEnemyMarks() => PerformanceProfiler.Measure(PerformanceCategory.PsychicFieldEnemyMarks);
        internal static PerformanceScope MeasureEnemyDrawing() => PerformanceProfiler.Measure(PerformanceCategory.PsychicFieldEnemyDraw);
        internal static PerformanceScope MeasureCrossings() => PerformanceProfiler.Measure(PerformanceCategory.PsychicFieldCrossings);
        internal static void RecordTiles(int candidates, int samples)
        {
            if (!PerformanceProfiler.Enabled) return;
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicTileCandidates, candidates);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicTileSamples, samples);
        }
        internal static void RecordTileQuads(int count)
        {
            if (PerformanceProfiler.Enabled) PerformanceProfiler.SetCounter(PerformanceCounter.PsychicTileQuads, count);
        }
        internal static void RecordFieldScene(List<Projectile> fields, int closing)
        {
            if (!PerformanceProfiler.Enabled) return;
            int moving = 0, opening = 0;
            foreach (Projectile projectile in fields)
                if (projectile.ModProjectile is PsychicFieldProjectile field)
                {
                    if (Vector2.DistanceSquared(field.DrawingCenter, projectile.Center) > .01f) moving++;
                    if (field.VisualAge < 72) opening++;
                }
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldsActive, fields.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldsMoving, moving);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldsOpening, opening);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldsClosing, closing);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldZoomPermille, (long)(Main.GameViewMatrix.Zoom.X * 1000f));
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldClockMilliseconds, (long)(Main.GlobalTimeWrappedHourly * 1000f));
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldCameraX, (long)Main.screenPosition.X);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFieldCameraY, (long)Main.screenPosition.Y);
        }
        internal static void RecordFieldLayer(bool available)
            => SariaDebug.LogSilent("PsychicFieldLayer", available
                ? "Liquid field background is installed before walls and terrain."
                : "The liquid field background hook was not found; using the foreground fallback.");
        internal static void RecordFieldForeground(bool available)
            => SariaDebug.LogSilent("PsychicFieldForeground", available
                ? "Thin field edge is installed after players, NPCs and projectile drawing."
                : "The late field edge hook was not found; using the tile-stage fallback.");
        internal static void RecordDraw(int active, int visible, int heads, int samples, int batches, int hidden)
        {
            if (!PerformanceProfiler.Enabled) return;
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicReserveActive, active);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicReserveVisible, visible);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicReserveHeads, heads);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicReserveSamples, samples);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicReserveBatches, batches);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicReserveHiddenSegments, hidden);
        }
    }
}
