using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;

internal static partial class PsychicFieldRuntimeTests
{
    private static void ReserveHeadRules()
    {
        var prepare = (Action)Reserve.GetMethod("PrepareHeadExposure", All).CreateDelegate(typeof(Action));
        var exposure = (Func<int, float>)Reserve.GetMethod("HeadExposure", All).CreateDelegate(typeof(Func<int, float>));
        var visible = (bool[])Reserve.GetField("visible", All).GetValue(null);
        var histories = (Vector2[])Reserve.GetField("histories", All).GetValue(null);
        void Scene(int count, bool merged)
        {
            clearReserves(); Array.Clear(visible, 0, visible.Length);
            Reserve.GetField("viewMin", All).SetValue(null, new Vector2(-100000));
            Reserve.GetField("viewMax", All).SetValue(null, new Vector2(100000));
            for (int i = 0; i < count; i++)
            {
                object spirit = Spirits.GetValue(i);
                Vector2 position = new(64, merged ? 64 : i * 100);
                Set(spirit, "Active", true); Set(spirit, "Position", position); Set(spirit, "Age", 600);
                Set(spirit, "HistoryCount", 30); Set(spirit, "Cursor", 0);
                Spirits.SetValue(spirit, i); visible[i] = true;
                for (int age = 1; age <= 30; age++) histories[i * 30 + (30 - age) % 30] = position - new Vector2(age * 8, 0);
            }
        }
        Scene(4, false); prepare();
        Check(Enumerable.Range(0, 4).All(i => exposure(i) == 1f), "separated spirits retain their complete heads");
        Scene(20, true); prepare();
        Console.WriteLine("Coincident exposures: " + string.Join(",", Enumerable.Range(0, 4).Select(exposure)));
        Check(exposure(0) == 1f && Enumerable.Range(2, 18).All(i => exposure(i) == 0f),
            "coincident leading tips preserve one exposed tip and conceal interior heads across cell boundaries");
        Scene(2, true); prepare();
        Check(exposure(1) > 0f, "adjacent segments of one source do not accumulate as multiple trails");
        Scene(4, false); prepare();
        Check(Enumerable.Range(0, 4).All(i => exposure(i) == 1f), "revealed and reused spirit slots regain heads without stale cover");
        foreach (int count in new[] { 210, 512 })
        {
            Scene(count, true);
            for (int i = 0; i < 50; i++) prepare();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 1000; i++) prepare();
            double milliseconds = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency / 1000;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Console.WriteLine($"Merged head exposure {count}: {milliseconds:F4}ms/update, allocation={bytes}");
            Check(bytes == 0 && exposure(0) == 1f && exposure(count - 1) == 0f,
                "dense exposure filtering stays bounded and allocation-free: " + count);
        }
        clearReserves(); Array.Clear(visible, 0, visible.Length); prepare();
        Check(exposure(0) == 1f, "empty/offscreen head grid resets coverage and returns without trail work");
    }
}
