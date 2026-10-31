using SariaMod.Performance;
namespace SariaMod.Diagnostics
{
    internal static class PsychicAttackDiagnostics
    {
        internal static PerformanceScope MeasureBody() => PerformanceProfiler.Measure(PerformanceCategory.PsychicBodyUpdate);
        internal static PerformanceScope MeasureGroup() => PerformanceProfiler.Measure(PerformanceCategory.PsychicGroupUpdate);
        internal static PerformanceScope MeasurePellet() => PerformanceProfiler.Measure(PerformanceCategory.PsychicPelletUpdate);
        internal static void RecordBatch(int count, int stored)
        {
            LocatorVisualDiagnostics.Count(PerformanceCounter.PsychicPelletsCreated, count);
        }
        internal static void RecordShot(int remaining) => LocatorVisualDiagnostics.Count(PerformanceCounter.PsychicPelletsReleased);
        internal static void RecordRegroup(int count) => LocatorVisualDiagnostics.Count(PerformanceCounter.PsychicRegroups);
        internal static void RecordRecovery(int stored) => LocatorVisualDiagnostics.Count(PerformanceCounter.PsychicPelletsRecovered);
    }
}
