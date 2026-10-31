using System;
using System.Collections.Generic;
using System.Reflection;
using SariaMod.TileGlow;
using Terraria;

// Independent copy of the original dictionary admission rules. Run the same
// ordered inputs against the actual AddHeatVisualSample API in both DLLs.
internal static class HeatVisualBuildRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Action<int, int, float> add;
    private static Action<int, int, int, int> begin;
    private static Action finish, clear;
    private static Dictionary<(int x, int y), float> current, expected;
    private static bool baseline;
    private static int checks;
    private readonly record struct Input(int X, int Y, float Value);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: heat visual construction: " + message);
        checks++;
    }

    internal static void Run(bool oldDll)
    {
        baseline = oldDll;
        var map = Heat.GetField("heatVisualCurrent", All);
        object saved = map.GetValue(null);
        int width = Main.maxTilesX, height = Main.maxTilesY;
        try
        {
            add = Heat.GetMethod("AddHeatVisualSample", All).CreateDelegate<Action<int, int, float>>();
            begin = baseline ? (_, _, _, _) => { } : Heat.GetMethod("BeginHeatVisualBuild", All).CreateDelegate<Action<int, int, int, int>>();
            finish = baseline ? () => { } : Heat.GetMethod("FinishHeatVisualBuild", All).CreateDelegate<Action>();
            clear = baseline ? () => { } : Heat.GetMethod("ClearHeatVisualBuild", All).CreateDelegate<Action>();
            current = new Dictionary<(int, int), float>(); expected = new Dictionary<(int, int), float>();
            map.SetValue(null, current);
            CheckRandomized();
            CheckCapacity();
            CheckFallbackAndLifecycle();
            CheckAllocation();
            Console.WriteLine($"Completed {checks:N0} exact visual construction, support-order, fallback and allocation checks, baseline={baseline}.");
        }
        finally
        {
            clear?.Invoke();
            map.SetValue(null, saved); Main.maxTilesX = width; Main.maxTilesY = height;
        }
    }

    private static bool InWorld(int x, int y) => x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY;

    private static void Legacy(int x, int y, float value)
    {
        var key = (x, y);
        if (expected.TryGetValue(key, out float old) && old > 0f)
        { expected[key] = Math.Max(old, value); return; }
        if (value <= 0f) return;
        int needed = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (InWorld(x + dx, y + dy) && !expected.ContainsKey((x + dx, y + dy))) needed++;
        if (expected.Count + needed > 4096) return;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (InWorld(x + dx, y + dy)) expected.TryAdd((x + dx, y + dy), 0f);
        expected[key] = value;
    }

    private static void Push(int x, int y, float value)
    { Legacy(x, y, value); add(x, y, value); }

    private static void Reset(int width = 256, int height = 256)
    {
        clear(); current.Clear(); expected.Clear(); Main.maxTilesX = width; Main.maxTilesY = height;
    }

    private static void Compare(string message)
    {
        finish();
        Check(current.Count == expected.Count, message + " count");
        using var actual = current.GetEnumerator();
        foreach (var reference in expected)
        {
            Check(actual.MoveNext() && actual.Current.Key == reference.Key, message + " insertion order");
            Check(BitConverter.SingleToInt32Bits(actual.Current.Value) == BitConverter.SingleToInt32Bits(reference.Value),
                message + " exact value at " + reference.Key);
        }
        Check(!actual.MoveNext(), message + " final count");
        if (!baseline) Check(!(bool)Heat.GetField("heatVisualBuildActive", All).GetValue(null), message + " disabled after finish");
    }

    private static void CheckRandomized()
    {
        float[] values = { 0f, -0f, -0.8f, 1f / 255f, 0.01f, 0.27f, 0.75f, 1f, 2f,
            float.PositiveInfinity, float.NegativeInfinity, BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00123)),
            BitConverter.Int32BitsToSingle(unchecked((int)0xffc00567)) };
        var random = new Random(20260921);
        for (int scene = 0; scene < 24; scene++)
        {
            Reset();
            bool active = scene % 3 != 0;
            if (active) begin(0, 0, 255, 255);
            for (int i = 0; i < 2400; i++)
            {
                int x = random.Next(scene % 2 == 0 ? 32 : 128), y = random.Next(scene % 2 == 0 ? 32 : 128);
                float value = random.Next(3) == 0 ? values[random.Next(values.Length)] : (float)random.NextDouble();
                Push(x, y, value);
                if (i % 11 == 0) Push(x, y, values[i % values.Length]);
            }
            Compare("random scene " + scene + (active ? " active" : " direct"));
        }
        Reset(1, 1); begin(0, 0, 0, 0);
        foreach (float value in values) Push(0, 0, value);
        Compare("single-tile world and repeated nonfinite updates");
        Reset(); begin(0, 0, 255, 255);
        foreach (int y in new[] { 0, 1, 254, 255 })
        foreach (int x in new[] { 0, 1, 254, 255 })
        foreach (float value in values) Push(x, y, value);
        Compare("all near-world edges with unchanged support order");
    }

    private static void CheckCapacity()
    {
        Reset(128, 128); begin(0, 0, 127, 127);
        for (int y = 0; y <= 62; y += 2)
        for (int x = 0; x <= 62; x += 2) Push(x, y, 0.4f);
        // The clipped lower/left edge makes this support union exactly 64x64.
        Check(expected.Count == 4096, "capacity fixture reaches the exact existing cap");
        Push(80, 80, 0.9f); // Missing center cannot fit.
        Push(1, 1, 0.75f); // A zero center with a complete ring can become positive.
        Push(63, 63, 0.99f); // An incomplete zero-center ring must stay zero.
        foreach (float value in new[] { float.NaN, -0.3f, 0.9f, float.PositiveInfinity, float.NaN, 0.62f })
            Push(2, 2, value);
        Compare("full-cap positive/zero/missing centers and nonfinite values");
        Check(current[(1, 1)] == 0.75f && current[(63, 63)] == 0f && !current.ContainsKey((80, 80)),
            "full support admission is atomic");
        // Preserve the old unusual out-of-world behavior after leaving scratch.
        Push(-200, -200, 0.5f); Push(-210, -210, 0.6f);
        Compare("full dictionary's out-of-world over-cap behavior");
    }

    private static void CheckFallbackAndLifecycle()
    {
        Reset(); begin(20, 20, 40, 40);
        for (int i = 0; i < 20; i++) Push(20 + i, 20 + i, 0.2f + i / 50f);
        Push(80, 80, 0.7f); Push(-1, -1, 0.8f); Push(25, 25, 0.9f);
        Push(int.MinValue, int.MinValue, 0.3f); Push(int.MaxValue, int.MaxValue, float.NaN);
        Compare("fallback preserves a populated prefix and unusual coordinates");

        Reset(512, 512); begin(0, 0, 511, 511);
        if (!baseline) Check(!(bool)Heat.GetField("heatVisualBuildActive", All).GetValue(null), "oversized view keeps the original path");
        for (int i = 0; i < 1200; i++) Push(i % 200, i / 200 * 20, i / 1200f);
        Compare("oversized sparse fallback");

        Reset(); Push(12, 12, 0.4f); begin(0, 0, 255, 255);
        if (!baseline) Check(!(bool)Heat.GetField("heatVisualBuildActive", All).GetValue(null), "nonempty current map is never hidden by scratch");
        Push(13, 13, 0.8f); Compare("prepopulated map retains dictionary behavior");

        Reset(); begin(-50, -50, 50, 50); Push(0, 0, 0.7f); Push(50, 50, 0.8f);
        Main.maxTilesX = Main.maxTilesY = 32;
        Push(31, 31, 0.6f); Push(50, 50, 0.9f);
        Compare("world dimensions changed during construction trigger fallback");

        Reset(); begin(0, 0, 255, 255); Push(100, 100, 0.7f);
        clear(); current.Clear(); expected.Clear();
        begin(0, 0, 127, 127); Push(30, 30, 0.2f);
        Compare("clear while active discards the old prefix and clears reused slots");
        Check(!current.ContainsKey((100, 100)), "cleared pending samples cannot return");

        Reset(); begin(40, 40, 80, 80);
        try { Push(60, 60, 0.87f); throw new InvalidOperationException("fixture interruption"); }
        catch (InvalidOperationException exception) when (exception.Message == "fixture interruption") { }
        finally { finish(); }
        Compare("finally materializes partial construction and disables scratch");
        begin(0, 0, -1, -1); Push(61, 61, 0.91f); Compare("empty bounds preserve normal additions");
        if (!baseline)
        {
            Check(((Array)Heat.GetField("heatVisualBuildSlots", All).GetValue(null)).Length <= 65536,
                "slot storage remains bounded");
            Check(((Array)Heat.GetField("heatVisualBuildCoordinates", All).GetValue(null)).Length == 4096,
                "ordered entries keep the original capacity");
        }
    }

    private static void CheckAllocation()
    {
        Reset();
        var inputs = new Input[8192];
        for (int i = 0; i < inputs.Length; i++) inputs[i] = new Input(20 + i % 90, 20 + i / 90, 0.1f + i % 23 * 0.035f);
        void Build()
        {
            current.Clear(); begin(0, 0, 255, 255);
            foreach (Input input in inputs) add(input.X, input.Y, input.Value);
            finish();
        }
        for (int i = 0; i < 20; i++) Build();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++) Build();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(allocated == 0, "warmed complete construction allocates zero bytes");
        foreach (Input input in inputs) Legacy(input.X, input.Y, input.Value);
        Compare("warmed construction keeps the exact final field");
    }
}
