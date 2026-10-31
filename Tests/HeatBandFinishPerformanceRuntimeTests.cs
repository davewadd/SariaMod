using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using SariaMod.TileGlow;

// Isolate band construction and topology from the other visual rebuild stages.
// Both paths run the same loaded production assembly and fixed source field.
internal static class HeatBandFinishPerformanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    internal static void Run()
    {
        Type heat = typeof(TileHeatManager), fixture = typeof(HeatVisualRebuildPerformanceRuntimeTests);
        Action<bool> setup = fixture.GetMethod("SetUp", All).CreateDelegate<Action<bool>>();
        Func<string> fingerprint = fixture.GetMethod("Fingerprint", All).CreateDelegate<Func<string>>();
        Action clearPrograms = heat.GetMethod("ClearHeatBandStampCache", All).CreateDelegate<Action>();
        FieldInfo programCount = heat.GetField("heatBandStampProgramCount", All);
        int programLimit = (int)heat.GetField("MaximumHeatBandStampPrograms", All).GetRawConstantValue();
        FieldInfo current = heat.GetField("heatBandCurrent", All);
        MethodInfo clearReplay = heat.GetMethod("ClearHeatBandReplayCache", All);
        Action finish = Expression.Lambda<Action>(Expression.Block(
            clearReplay == null ? (Expression)Expression.Empty() : Expression.Call(clearReplay),
            Expression.Call(Expression.Field(null, current), current.FieldType.GetMethod("Clear")),
            Expression.Call(heat.GetMethod("FinishHeatHazardFogSample", All)))).Compile();
        Action rebuild = Expression.Lambda<Action>(Expression.Block(
            Expression.Assign(Expression.Field(null, heat.GetField("heatVisualTick", All)), Expression.Constant(int.MinValue)),
            Expression.Call(heat.GetMethod("UpdateHeatVisualField", All)))).Compile();
        Console.WriteLine("Compiled band Finish fixture: " + heat.Assembly.ManifestModule.ModuleVersionId);
        foreach (bool platforms in new[] { true, false })
        {
            setup(platforms);
            for (int i = 0; i < 16; i++) rebuild();
            string expected = fingerprint();
            var enabledTimes = new List<double>(192);
            var disabledTimes = new List<double>(192);
            long enabledBytes = 0, disabledBytes = 0;
            for (int round = 0; round < 6; round++)
            for (int order = 0; order < 2; order++)
            {
                bool enabled = ((round + order) & 1) == 0;
                clearPrograms();
                if (!enabled) programCount.SetValue(null, programLimit);
                for (int i = 0; i < 16; i++) finish();
                List<double> elapsed = enabled ? enabledTimes : disabledTimes;
                for (int i = 0; i < 32; i++)
                {
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    long start = Stopwatch.GetTimestamp();
                    finish();
                    long stop = Stopwatch.GetTimestamp();
                    long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                    elapsed.Add((stop - start) * 1000d / Stopwatch.Frequency);
                    if (enabled) enabledBytes += allocated;
                    else disabledBytes += allocated;
                }
                if (fingerprint() != expected)
                    throw new InvalidOperationException("Band Finish output changed with compiled stamps " + (enabled ? "enabled" : "disabled"));
                int count = (int)programCount.GetValue(null);
                if (enabled ? count <= 0 : count != programLimit)
                    throw new InvalidOperationException("Band Finish fixture did not select the expected stamp path.");
            }
            int nodes = ((IDictionary)current.GetValue(null)).Count;
            int sources = ((ICollection)heat.GetField("heatHazardFogSources", All).GetValue(null)).Count;
            Print(platforms, true, enabledTimes, enabledBytes, sources, nodes, expected);
            Print(platforms, false, disabledTimes, disabledBytes, sources, nodes, expected);
            if (enabledBytes != 0 || disabledBytes != 0)
                throw new InvalidOperationException("Band Finish allocated after warmup.");
            clearPrograms();
        }
    }

    private static void Print(bool platforms, bool enabled, List<double> values, long bytes, int sources, int nodes, string checksum)
    {
        values.Sort();
        Console.WriteLine($"Band Finish {(platforms ? "platforms" : "mixed")}, stamps={(enabled ? "compiled" : "original")}: "
            + $"median={values[values.Count / 2]:F3} ms, mean={values.Average():F3} ms, p95={values[(int)(values.Count * 0.95)]:F3} ms, "
            + $"sources={sources}, nodes={nodes}, warmBytes={bytes / values.Count}, sha256={checksum}");
    }
}
