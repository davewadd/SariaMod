using System.Diagnostics;

namespace SariaMod.Diagnostics
{
    internal static class WaterSummonStartupDiagnostics
    {
        private static int fieldSamples;
        internal static void Reset() => fieldSamples = 0;
        internal static long StartField() => fieldSamples++ < 4 ? Start() : 0;
        internal static void FinishField(long started)
        {
            if (started != 0) Record("first field draw", started);
        }
        internal static long Start() => Stopwatch.GetTimestamp();

        internal static void Record(string phase, long started)
            => SariaDebug.LogSilent("WaterSummonStartup", $"{phase}: {(Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency:F2} ms.");
    }
}
