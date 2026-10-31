using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    internal static class WaterBallLiquidReadDiagnostics
    {
        private static int snapshots;

        internal static void RecordHooks(string assembly, int count)
            => SariaDebug.LogSilent("WaterBallLiquidReads", $"Shared tile-liquid readers installed: assembly={assembly}, methods={count}; writable references, map storage, native light scanning and terrain drawing stay native.");

        internal static void RecordSnapshot(int volumes, int cells)
        {
            if (snapshots++ >= 8) return;
            SariaDebug.LogSilent("WaterBallLiquidReads", $"Liquid volume snapshot rebuilt: volumes={volumes}, coveredCells={cells}; unchanged volumes reuse the previous snapshot.");
        }
    }
}
