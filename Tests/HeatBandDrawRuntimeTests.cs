using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using GameMain = Terraria.Main;

// Compare the prepared draw values with the unchanged live sampler, including
// repeated draws in one tick after cooling or tile/section changes. No GPU.
internal static class HeatBandDrawRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager);
    private static readonly Type Renderer = typeof(HeatHazardFogRenderer);
    private static readonly Type Node = Heat.GetNestedType("HeatBandNode", All);
    private static Action prepare, finish;
    private static Func<int, int, float> legacySample, cachedSample;
    private static Func<float, uint, Color> tint;
    private static Func<float, float, Color> tintWithPulse;
    private static Func<uint, float> pulse;
    private static int checks;
    private static uint sink;

    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static IList Cells => (IList)Heat.GetField("heatBandCells", All).GetValue(null);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: heat-band draw reuse: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }
    private static void Tick(uint tick) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
    private static void Reset()
    {
        typeof(HeatBandPerformanceRuntimeTests).GetMethod("ResetWorld", All).Invoke(null, new object[] { 256, 256 });
        Heat.GetField("heatVisualTick", All).SetValue(null, 1000);
    }
    private static void Place(int x, int y)
        => typeof(HeatBandPerformanceRuntimeTests).GetMethod("Place", All).Invoke(null, new object[] { x, y, 0, true, false });
    private static void Add(string field, int x, int y, int sourceX, int sourceY, float strength)
    {
        object node = Activator.CreateInstance(Node);
        Node.GetField("SourceX", All).SetValue(node, sourceX);
        Node.GetField("SourceY", All).SetValue(node, sourceY);
        Node.GetField("Strength", All).SetValue(node, strength);
        Map(field)[(x, y)] = node;
    }

    internal static void Run()
    {
        checks = 0;
        prepare = Heat.GetMethod("PrepareHeatBandDrawSamples", All).CreateDelegate<Action>();
        finish = Heat.GetMethod("FinishHeatHazardFogSample", All).CreateDelegate<Action>();
        legacySample = Heat.GetMethod("SampleHeatBandNode", All).CreateDelegate<Func<int, int, float>>();
        cachedSample = Heat.GetMethod("SampleHeatBandDrawNode", All).CreateDelegate<Func<int, int, float>>();
        tint = Renderer.GetMethod("BandTint", All).CreateDelegate<Func<float, uint, Color>>();
        tintWithPulse = Renderer.GetMethod("BandTintWithPulse", All).CreateDelegate<Func<float, float, Color>>();
        pulse = Renderer.GetMethod("HeatBandPulse", All).CreateDelegate<Func<uint, float>>();
        CheckTint();
        CheckLiveChanges();
        DenseFixture(8192);
        Compare("capacity-sized union retains every shared vertex and submission order");
        Benchmark();
        Heat.GetMethod("ClearHeatHazardFog", All).Invoke(null, null);
        Check(Map("heatBandDrawSamples").Count == 0 && Map("heatBandDrawSources").Count == 0,
            "world cleanup clears both draw scratch buffers");
        Console.WriteLine($"Completed {checks} heat-band draw reuse checks.");
    }

    private static Color OriginalTint(float strength, uint tick)
    {
        if (!float.IsFinite(strength)) return Color.Transparent;
        float amount = 0.94f + MathF.Sin((tick % 3600u) * (MathHelper.TwoPi / 120f)) * 0.06f;
        Color color = new Color(255, 46, 6) * (Math.Clamp(strength, 0f, 1f) * 0.44f * amount);
        color.A = 0;
        return color;
    }

    private static void CheckTint()
    {
        bool exact = true;
        for (uint tick = 0; tick <= 7200; tick++)
        for (int strength = -2; strength <= 258; strength++)
        {
            float value = strength / 255f;
            Color expected = OriginalTint(value, tick);
            exact &= tint(value, tick) == expected && tintWithPulse(value, pulse(tick)) == expected;
        }
        foreach (float value in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            exact &= tint(value, uint.MaxValue) == OriginalTint(value, uint.MaxValue)
                && tintWithPulse(value, pulse(uint.MaxValue)) == OriginalTint(value, uint.MaxValue);
        Check(exact, "shared pulse preserves all tint bytes over two full cycles and invalid strengths");
    }

    private static void CheckLiveChanges()
    {
        Reset(); Place(80, 80); Place(81, 80);
        Add("heatBandCurrent", 160, 160, 80, 80, 0.83f);
        Add("heatBandCurrent", 161, 160, 80, 80, 0.27f);
        Add("heatBandCurrent", 162, 160, 80, 80, 0f);
        Add("heatBandCurrent", 161, 161, 82, 80, 0.65f);
        Add("heatBandCurrent", 162, 161, 80, 80, float.NaN);
        Add("heatBandPrevious", 160, 160, 81, 80, 0.64f);
        Add("heatBandPrevious", 160, 161, 81, 80, 0.95f);
        Add("heatBandPrevious", 162, 162, 80, 80, 0f);
        finish();
        for (uint tick = 1000; tick <= 1005; tick++)
        {
            Tick(tick);
            Compare($"live samples and tint bytes match at interpolation tick {tick}");
        }
        Tick(1002); prepare();
        Map("heatedTiles").Remove((80, 80));
        Compare("cooling is visible in another draw in the same tick");
        Place(80, 80);
        Compare("reheated source is visible immediately in the same tick");
        Tile tile = GameMain.tile[80, 80]; tile.IsActuated = true;
        Compare("actuated terrain is rechecked between draws in the same tick");
        tile.IsActuated = false; tile.LiquidAmount = 20;
        Compare("liquid occupancy is rechecked between draws in the same tick");
        tile.LiquidAmount = 0;
        GameMain.sectionManager = new WorldSections(2, 2);
        Compare("unloaded multiplayer sections suppress cached sources immediately");
        GameMain.sectionManager = null;
        Tick(2201);
        Compare("expired heat suppresses previous and current nodes");
        GameMain.gameMenu = true;
        Compare("menu state cannot retain live draw samples");
        GameMain.gameMenu = false;
    }

    private static void Compare(string message)
    {
        var keys = Cells.Cast<(int x, int y)>().ToArray();
        var before = keys.ToArray();
        prepare();
        bool exact = true;
        float amount = pulse(GameMain.GameUpdateCount);
        foreach (var cell in keys)
        {
            float oldSum = 0f, newSum = 0f;
            for (int corner = 0; corner < 4; corner++)
            {
                int x = cell.x + (corner == 1 || corner == 2 ? 1 : 0);
                int y = cell.y + (corner >= 2 ? 1 : 0);
                float old = legacySample(x, y), current = cachedSample(x, y);
                exact &= BitConverter.SingleToInt32Bits(old) == BitConverter.SingleToInt32Bits(current)
                    && OriginalTint(old, GameMain.GameUpdateCount) == tintWithPulse(current, amount);
                oldSum += old; newSum += current;
            }
            exact &= (oldSum <= 1f / 255f) == (newSum <= 1f / 255f);
        }
        exact &= before.SequenceEqual(Cells.Cast<(int x, int y)>())
            && cachedSample(-100, -100) == 0f;
        Check(exact, message);
    }

    private static void DenseFixture(int count)
    {
        Reset();
        for (int y = 80; y < 88; y++)
        for (int x = 80; x < 88; x++) Place(x, y);
        for (int index = 0; index < count; index++)
        {
            int x = 160 + index % 100, y = 160 + index / 100;
            float value = index % 7 == 0 ? 0f : (index % 97 + 1) / 100f;
            string field = index % 5 == 0 ? "heatBandPrevious" : "heatBandCurrent";
            Add(field, x, y, 80 + index % 8, 80 + index / 8 % 8, value);
            if (index % 3 == 0) Add("heatBandPrevious", x, y, 80 + (index + 1) % 8, 80 + index / 8 % 8, value * 0.7f);
        }
        finish(); Tick(1002);
    }

    private static uint DrawValues((int x, int y)[] keys, bool cached)
    {
        if (cached) prepare();
        float amount = cached ? pulse(GameMain.GameUpdateCount) : 0f;
        uint result = 0;
        foreach (var cell in keys)
        {
            float tl = cached ? cachedSample(cell.x, cell.y) : legacySample(cell.x, cell.y);
            float tr = cached ? cachedSample(cell.x + 1, cell.y) : legacySample(cell.x + 1, cell.y);
            float br = cached ? cachedSample(cell.x + 1, cell.y + 1) : legacySample(cell.x + 1, cell.y + 1);
            float bl = cached ? cachedSample(cell.x, cell.y + 1) : legacySample(cell.x, cell.y + 1);
            if (tl + tr + br + bl <= 1f / 255f) continue;
            result = unchecked(result + (cached ? tintWithPulse(tl, amount) : OriginalTint(tl, GameMain.GameUpdateCount)).PackedValue);
            result = unchecked(result + (cached ? tintWithPulse(tr, amount) : OriginalTint(tr, GameMain.GameUpdateCount)).PackedValue);
            result = unchecked(result + (cached ? tintWithPulse(br, amount) : OriginalTint(br, GameMain.GameUpdateCount)).PackedValue);
            result = unchecked(result + (cached ? tintWithPulse(bl, amount) : OriginalTint(bl, GameMain.GameUpdateCount)).PackedValue);
        }
        return result;
    }

    private static void Benchmark()
    {
        DenseFixture(3000);
        var keys = Cells.Cast<(int x, int y)>().ToArray();
        for (int pass = 0; pass < 12; pass++) { sink = DrawValues(keys, false); sink = DrawValues(keys, true); }
        Check(DrawValues(keys, false) == DrawValues(keys, true), "3000-node legacy and prepared draw submissions have identical colors");
        Check(Map("heatBandDrawSources").Count == 64,
            "3000 shared nodes reuse exactly 64 distinct current source checks");
        foreach (bool cached in new[] { false, true })
        {
            var times = new double[80];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int pass = 0; pass < times.Length; pass++)
            {
                long start = Stopwatch.GetTimestamp();
                sink = DrawValues(keys, cached);
                times[pass] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Array.Sort(times);
            Console.WriteLine($"Heat-band draw preparation benchmark: cached={cached}, nodes={keys.Length}, medianMs={times[times.Length / 2]:F3}, p95Ms={times[(int)(times.Length * 0.95)]:F3}, allocatedBytesPerDraw={allocated / times.Length}, checksum={sink}.");
            if (cached) Check(allocated == 0, "reused draw samples and source checks allocate zero bytes after warmup");
        }
    }
}
