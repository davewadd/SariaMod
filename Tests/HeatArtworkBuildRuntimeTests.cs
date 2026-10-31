using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Independent pre-scratch pair and terrain/history references. Compare float
// bits, exposure dates, capacity admission and enumeration order together.
internal static class HeatArtworkBuildRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static int checks;
    private static readonly Dictionary<(int x, int y), float> expectedValues = new();
    private static readonly Dictionary<(int x, int y), Exposure> expectedTicks = new();
    private readonly record struct Exposure(int Tick, float Strength, int NewestTick, float NewestStrength)
    {
        internal Exposure Add(float value, int tick) => new(
            Strength <= 0f || value >= Strength ? tick : Tick,
            Strength <= 0f || value >= Strength ? value : Strength,
            NewestStrength <= 0f || tick > NewestTick ? tick : NewestTick,
            NewestStrength <= 0f || tick > NewestTick ? value : tick == NewestTick ? Math.Max(NewestStrength, value) : NewestStrength);
    }
    private static object Call(string name, params object[] args) => Heat.GetMethod(name, All).Invoke(null, args);
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static T State<T>(string name) => (T)Heat.GetField(name, All).GetValue(null);
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static IEnumerable<DictionaryEntry> Entries(IDictionary map) { foreach (DictionaryEntry entry in map) yield return entry; }
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: dense artwork construction: " + message);
        checks++;
    }
    private static object Box(Exposure e)
    {
        Type type = Heat.GetNestedType("ArtworkExposure", All); object value = Activator.CreateInstance(type);
        type.GetField("Tick", All).SetValue(value, e.Tick); type.GetField("Strength", All).SetValue(value, e.Strength);
        type.GetField("NewestTick", All).SetValue(value, e.NewestTick); type.GetField("NewestStrength", All).SetValue(value, e.NewestStrength);
        return value;
    }
    private static Exposure Read(object value)
    {
        Type type = value.GetType();
        return new Exposure((int)type.GetField("Tick", All).GetValue(value), (float)type.GetField("Strength", All).GetValue(value),
            (int)type.GetField("NewestTick", All).GetValue(value), (float)type.GetField("NewestStrength", All).GetValue(value));
    }
    private static (int, int, int, int) ExposureBits(Exposure e) => (e.Tick, Bits(e.Strength), e.NewestTick, Bits(e.NewestStrength));

    internal static void Run()
    {
        checks = 0;
        using var saved = new TileThermalFixtureState();
        var projectiles = GameMain.projectile; int mode = GameMain.netMode;
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All); object tick = clock.GetValue(null);
        try
        {
            GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1]; GameMain.netMode = NetmodeID.SinglePlayer;
            clock.SetValue(null, Convert.ChangeType(1000, clock.FieldType));
            CheckPairs(); CheckBoundsAndLifecycle();
            CheckWholeBuild(0); CheckWholeBuild(8192); CheckPartialCommit(); CheckAuthority();
            Console.WriteLine($"Completed {checks} exact dense artwork construction checks.");
        }
        finally { GameMain.projectile = projectiles; GameMain.netMode = mode; clock.SetValue(null, tick); }
    }

    private static void Reset()
    {
        Call("ClearHeatArtworkField"); Map("heatArtworkHistory").Clear();
        Heat.GetField("recordingAuthoritativeArtwork", All).SetValue(null, false);
        expectedValues.Clear(); expectedTicks.Clear();
    }
    private static bool Begin(int left, int top, int right, int bottom) => (bool)Call("TryBeginHeatArtworkBuildCache", left, top, right, bottom);
    private static void LegacyAdd((int x, int y) key, float value, int stamp)
    {
        if (value <= 1f / 255f) return;
        if (expectedValues.TryGetValue(key, out float old)) expectedValues[key] = Math.Max(old, value);
        else if (expectedValues.Count < 4096) expectedValues.Add(key, value);
        if (expectedValues.ContainsKey(key)) expectedTicks[key] = expectedTicks.GetValueOrDefault(key).Add(value, stamp);
    }
    private static void Write(int x, int y, float value, int stamp, float newest, int newestTick)
    {
        LegacyAdd((x, y), value, stamp); LegacyAdd((x, y), newest, newestTick);
        Call("AddHeatArtworkPair", x, y, value, stamp, newest, newestTick);
    }
    private static void Compare(string message)
    {
        var values = Entries(Map("heatArtworkCurrent")).Select(e => (((int, int))e.Key, Bits((float)e.Value)));
        var ticks = Entries(Map("heatArtworkTicks")).Select(e => (((int, int))e.Key, ExposureBits(Read(e.Value))));
        Check(values.SequenceEqual(expectedValues.Select(e => (e.Key, Bits(e.Value)))), message + ": exact float bits and insertion order");
        Check(ticks.SequenceEqual(expectedTicks.Select(e => (e.Key, ExposureBits(e.Value)))), message + ": exact ordered exposure dates and strengths");
        Check(!State<bool>("heatArtworkBuildActive") && State<int>("heatArtworkBuildCount") == 0, message + ": scratch is inactive and empty");
    }

    private static void CheckPairs()
    {
        Reset();
        // Prime an empty sampling result to verify accepted scratch writes
        // invalidate it before the completed field becomes visible.
        Call("SampleLayerHeatArtwork", 20, 20, false);
        Check(State<bool>("heatArtworkSamplesPopulated"), "fixture primes artwork sampling cache");
        Check(Begin(0, 0, 127, 127), "ordinary empty fields activate dense scratch");
        float threshold = 1f / 255f;
        Write(10, 10, threshold, 1, MathF.BitIncrement(threshold), 2);
        Check(!State<bool>("heatArtworkSamplesPopulated"), "accepted scratch write invalidates prepared artwork samples");
        Write(10, 10, 0.9f, 100, 0.2f, 900); Write(10, 10, 0.9f, 50, 0.6f, 900);
        var random = new Random(92026);
        float[] values = { 0f, -0f, -1f, threshold, MathF.BitDecrement(threshold), MathF.BitIncrement(threshold),
            0.1f, 0.8f, 1f, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
        int[] dates = { int.MinValue, -1, 0, 50, 100, 900 };
        for (int i = 0; i < 1024; i++)
            Write(random.Next(24), random.Next(24), values[random.Next(values.Length)], dates[random.Next(dates.Length)],
                values[random.Next(values.Length)], dates[random.Next(dates.Length)]);
        Check(Map("heatArtworkCurrent").Count == 0 && Map("heatArtworkTicks").Count == 0,
            "construction keeps both public fields unmaterialized until commit");
        Call("CommitHeatArtworkBuildCache"); Compare("random pairs including nonfinite values");
        Call("SampleLayerHeatArtwork", 20, 20, false);
        float actual = (float)Call("SampleLayerHeatArtwork", 20, 20, false);
        Call("InvalidateHeatArtworkSamples");
        Check(Bits(actual) == Bits((float)Call("SampleLayerHeatArtwork", 20, 20, false)), "committed field sampling has no stale cached result");

        Reset(); Check(Begin(0, 0, 255, 255), "maximum slot rectangle activates scratch");
        for (int i = 0; i < 4100; i++) Write(i % 128, i / 128, 0.4f, i, 0.2f, i + 1);
        Write(0, 0, 0.95f, 5000, 0.3f, 6000);
        Call("CommitHeatArtworkBuildCache"); Compare("4096-cell capacity preserves existing updates and rejects new keys");
        Check(Map("heatArtworkCurrent").Count == 4096, "artwork cap remains exactly 4096");
    }

    private static void CheckBoundsAndLifecycle()
    {
        Reset(); Check(Begin(-2, -3, 2, 3), "negative coarse coordinates activate bounded scratch");
        Write(-2, -3, 0.7f, 100, 0.2f, 200); Write(2, 3, 0.8f, 100, 0.3f, 200);
        Write(3, 3, 0.6f, 90, 0.4f, 210);
        Check(!State<bool>("heatArtworkBuildActive"), "unexpected outside coordinate commits prefix and disables scratch");
        Write(-2, -3, 0.95f, 80, 0.5f, 230); Call("CommitHeatArtworkBuildCache"); Compare("outside coordinate dictionary fallback");
        Reset(); Check(Begin(int.MaxValue - 2, int.MinValue, int.MaxValue, int.MinValue + 2), "bounded extreme coordinates activate scratch");
        Write(int.MaxValue, int.MinValue, 0.6f, 1, 0.3f, 2);
        Write(int.MinValue, int.MinValue, 0.8f, 3, 0f, 0);
        Call("CommitHeatArtworkBuildCache"); Compare("extreme coordinates do not wrap into the dense rectangle");
        foreach (var bounds in new[] { (0, 0, 256, 255), (1, 0, 0, 5), (0, 2, 5, 1), (int.MinValue, 0, int.MaxValue, 0) })
        { Reset(); Check(!Begin(bounds.Item1, bounds.Item2, bounds.Item3, bounds.Item4), "oversized or reversed bounds decline scratch"); }
        Reset(); Map("heatArtworkCurrent")[(0, 0)] = 0.4f;
        Check(!Begin(0, 0, 10, 10), "nonempty float field keeps original dictionary path");
        Reset(); Map("heatArtworkTicks")[(0, 0)] = Box(new Exposure(1, 0.4f, 2, 0.2f));
        Check(!Begin(0, 0, 10, 10), "nonempty exposure field keeps original dictionary path");
        Reset(); Begin(0, 0, 10, 10); Write(1, 1, 0.7f, 10, 0.4f, 20);
        Call("ClearHeatArtworkField"); Call("CommitHeatArtworkBuildCache");
        Check(Map("heatArtworkCurrent").Count == 0 && Map("heatArtworkTicks").Count == 0
            && !State<bool>("heatArtworkBuildActive"), "world clear discards pending scratch without reviving it");
        Reset(); Begin(0, 0, 10, 10); Write(1, 1, 0.7f, 10, 0.4f, 20);
        Call("BeginHeatArtworkSample"); Call("CommitHeatArtworkBuildCache");
        Check(Map("heatArtworkCurrent").Count == 0 && Map("heatArtworkTicks").Count == 0
            && !State<bool>("heatArtworkBuildActive"), "new sample clears pending scratch generation");
    }

    private static float Fade(int age)
    {
        float t = MathHelper.Clamp((age - 1200 * 0.75f) / (1200 * 0.25f), 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }
    private static void ExpectedSeed((int x, int y) key, Exposure exposure)
    {
        for (int dy = -4; dy <= 4; dy++)
        for (int dx = -4; dx <= 4; dx++)
        {
            int x = key.x + dx, y = key.y + dy;
            if (x < 0 || y < 0 || x > 127 || y > 127) continue;
            float t = MathHelper.Clamp(MathF.Sqrt(dx * dx + dy * dy) * 32 / 144f, 0f, 1f);
            float weight = 1f - t * t * (3f - 2f * t);
            LegacyAdd((x, y), exposure.Strength * weight, exposure.Tick);
            LegacyAdd((x, y), exposure.NewestStrength * weight, exposure.NewestTick);
        }
    }
    private static void CheckWholeBuild(int historyCount)
    {
        Reset();
        for (int i = 0; i < historyCount; i++)
        {
            var key = (i % 128, i / 128); var exposure = new Exposure(0, 0.7f, 500, 0.25f);
            Map("heatArtworkHistory").Add(key, Box(exposure));
            LegacyAdd(key, exposure.Strength * Fade(1000 - exposure.Tick), exposure.Tick);
            LegacyAdd(key, exposure.NewestStrength * Fade(1000 - exposure.NewestTick), exposure.NewestTick);
        }
        for (int i = 0; i < 500; i++)
        {
            var key = (20 + i % 50, 25 + i / 50 * 2); var exposure = new Exposure(200 + i % 11, 0.8f, 600 + i % 17, 0.35f);
            Map("heatArtworkSeeds").Add(key, exposure.Strength); Map("heatArtworkSeedTicks").Add(key, Box(exposure));
            ExpectedSeed(key, exposure);
        }
        Call("BuildHeatArtworkField", 0, 0, 255, 255);
        Compare("actual field build with 500 seeds and history=" + historyCount);
        Check(Map("heatArtworkHistory").Count == historyCount, "field construction preserves retained history");
    }
    private static void CheckPartialCommit()
    {
        Reset(); var exposure = new Exposure(200, 0.8f, 600, 0.35f);
        Map("heatArtworkSeeds").Add((20, 20), exposure.Strength); Map("heatArtworkSeedTicks").Add((20, 20), Box(exposure));
        Map("heatArtworkSeeds").Add((30, 30), 0.5f); ExpectedSeed((20, 20), exposure);
        bool threw = false;
        try { Call("BuildHeatArtworkField", 0, 0, 255, 255); }
        catch (TargetInvocationException exception) when (exception.InnerException is KeyNotFoundException) { threw = true; }
        Check(threw, "malformed seed fixture exercises construction exception");
        Compare("exception commits the same completed prefix and disables scratch");
    }
    private static void CheckAuthority()
    {
        Reset();
        Call("RecordBeamArtworkSegment", new Vector2(320, 320), new Vector2(640, 320), 0.8f, 0, 0, 127, 127);
        Check(Map("heatArtworkHistory").Count > 0 && Map("heatArtworkCurrent").Count == 0
            && Map("heatArtworkTicks").Count == 0 && !State<bool>("heatArtworkBuildActive"),
            "authoritative beam recording remains separate from camera construction");
    }
}
