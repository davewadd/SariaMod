using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SariaMod.TileGlow;
using GameMain = Terraria.Main;

// Exact pre-change reference methods, including support insertion order and
// consecutive strongest/newest exposure updates. No production helpers are
// used to compute expected values.
internal static class HeatVisualPreparationRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static int checks;
    private readonly record struct Exposure(int Tick, float Strength, int NewestTick, float NewestStrength)
    {
        internal Exposure Add(float value, int tick) => new(
            Strength <= 0f || value >= Strength ? tick : Tick,
            Strength <= 0f || value >= Strength ? value : Strength,
            NewestStrength <= 0f || tick > NewestTick ? tick : NewestTick,
            NewestStrength <= 0f || tick > NewestTick ? value : tick == NewestTick ? Math.Max(NewestStrength, value) : NewestStrength);
    }
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static IEnumerable<DictionaryEntry> Entries(IDictionary dictionary)
    {
        foreach (DictionaryEntry entry in dictionary) yield return entry;
    }
    private static IEnumerable<((int, int) key, int bits)> FloatEntries(IDictionary dictionary) =>
        Entries(dictionary).Select(e => (((int, int))e.Key, Bits((float)e.Value)));
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: heat visual preparation: " + message);
        checks++;
    }

    internal static void Run(bool baseline)
    {
        checks = 0;
        using var saved = new TileThermalFixtureState();
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY;
        try
        {
            GameMain.maxTilesX = GameMain.maxTilesY = 96;
            var add = Heat.GetMethod("AddHeatVisualSample", All).CreateDelegate<Action<int, int, float>>();
            foreach (int initial in new[] { 0, 4086, 4087, 4088, 4095, 4096 })
                CheckVisualCase(add, initial);
            if (!baseline) CheckArtworkPairs();
            Console.WriteLine($"Completed {checks} exact heat visual admission and ordered artwork-pair checks.");
        }
        finally { GameMain.maxTilesX = width; GameMain.maxTilesY = height; }
    }

    private static void CheckVisualCase(Action<int, int, float> add, int initial)
    {
        var actual = (Dictionary<(int x, int y), float>)Map("heatVisualCurrent");
        actual.Clear();
        var expected = new Dictionary<(int x, int y), float>();
        for (int i = 0; i < initial; i++)
        {
            var key = (i % 64, i / 64);
            float value = i % 3 == 0 ? 0.5f : i % 3 == 1 ? 0f : -0f;
            actual.Add(key, value); expected.Add(key, value);
        }
        void Write(int x, int y, float value)
        {
            LegacyVisual(expected, x, y, value);
            add(x, y, value);
        }
        void Compare(string step) => Check(FloatEntries(actual).SequenceEqual(FloatEntries(expected)),
            $"visual float bits and insertion order, initial={initial}, {step}");

        // 4087 + a complete nine-node ring is exactly 4096; 4088 rejects it.
        Write(80, 80, 0.4f); Compare("new interior ring");
        Write(80, 80, 0.2f); Write(80, 80, 0.9f); Compare("existing winner");
        // Existing positive and zero support nodes have different admission paths.
        Write(0, 0, 0.75f); Write(1, 0, 0.25f); Compare("positive and zero entries");
        Write(0, 95, 0.7f); Compare("bottom-left clipped ring");
        Write(95, 0, 0.3f); Compare("top-right clipped ring");
        Write(95, 95, 0.6f); Compare("bottom-right clipped ring");
        Write(0, 0, -0f); Write(0, 0, -1f); Compare("nonpositive update");
        Write(0, 0, float.NaN); Write(0, 0, 0.6f); Compare("nonfinite existing value");
        var random = new Random(92471 + initial);
        float[] special = { 0f, -0f, -1f, 1f / 255f, float.Epsilon, float.NaN,
            float.PositiveInfinity, float.NegativeInfinity };
        for (int i = 0; i < 512; i++)
        {
            int x = random.Next(96), y = random.Next(96);
            float value = i % 7 == 0 ? special[(i / 7) % special.Length] : (float)random.NextDouble();
            Write(x, y, value);
            if (i % 32 == 31) Compare("random block " + i);
        }
        Check(actual.Count <= 4096, "visual capacity stays bounded for valid tile coordinates");
        // Preserve the private helper's historical behavior even for invalid
        // coordinates: a distant center can be written without a support ring.
        Write(-100, -100, 0.5f); Compare("out-of-world center");
        Write(-200, -200, 0.6f); Compare("second out-of-world center after capacity");
        Write(1, 0, 0.25f); Compare("zero entry after out-of-world admission");
    }

    private static void LegacyVisual(Dictionary<(int x, int y), float> field, int x, int y, float value)
    {
        var key = (x, y);
        if (field.TryGetValue(key, out float old) && old > 0f)
        { field[key] = Math.Max(old, value); return; }
        if (value <= 0f) return;
        int needed = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (Inside(x + dx, y + dy) && !field.ContainsKey((x + dx, y + dy))) needed++;
        if (field.Count + needed > 4096) return;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (Inside(x + dx, y + dy)) field.TryAdd((x + dx, y + dy), 0f);
        field[key] = value;
    }
    private static bool Inside(int x, int y) => x >= 0 && y >= 0 && x < GameMain.maxTilesX && y < GameMain.maxTilesY;

    private static void CheckArtworkPairs()
    {
        var add = Heat.GetMethod("AddHeatArtworkPair", All).CreateDelegate<Action<int, int, float, int, float, int>>();
        foreach (int initial in new[] { 0, 4095, 4096 })
        {
            var actual = (Dictionary<(int x, int y), float>)Map("heatArtworkCurrent");
            IDictionary actualTicks = Map("heatArtworkTicks");
            actual.Clear(); actualTicks.Clear();
            var expected = new Dictionary<(int x, int y), float>();
            var expectedTicks = new Dictionary<(int x, int y), Exposure>();
            for (int i = 0; i < initial; i++)
            {
                var key = (i % 128, i / 128);
                var exposure = new Exposure(100, 0.8f, 300, 0.2f);
                actual.Add(key, 0.8f); actualTicks.Add(key, Box(exposure));
                expected.Add(key, 0.8f); expectedTicks.Add(key, exposure);
            }
            void Write(int x, int y, float value, int tick, float newest, int newestTick)
            {
                LegacyArtwork(expected, expectedTicks, (x, y), value, tick);
                LegacyArtwork(expected, expectedTicks, (x, y), newest, newestTick);
                add(x, y, value, tick, newest, newestTick);
            }
            void Compare(string step)
            {
                Check(FloatEntries(actual).SequenceEqual(FloatEntries(expected)), $"pair float bits/order, initial={initial}, {step}");
                var observed = Entries(actualTicks).Select(e => (((int, int))e.Key, ExposureBits(Read(e.Value))));
                var wanted = expectedTicks.Select(e => (e.Key, ExposureBits(e.Value)));
                Check(observed.SequenceEqual(wanted), $"paired exposure dates/bits/order, initial={initial}, {step}");
            }
            float threshold = 1f / 255f;
            Write(80, 80, threshold, 1, MathF.BitIncrement(threshold), 2); Compare("threshold admission");
            Write(80, 80, 0.9f, 100, 0.2f, 900); Compare("strong older and weak newer");
            Write(80, 80, 0.9f, 50, 0.6f, 900); Compare("strength and date ties");
            Write(0, 0, 0.6f, int.MinValue, 0.9f, 400); Compare("existing cell at full capacity");
            var random = new Random(5711 + initial);
            float[] values = { threshold, MathF.BitDecrement(threshold), MathF.BitIncrement(threshold),
                0f, -0f, -1f, 0.1f, 0.5f, 1f, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            int[] dates = { int.MinValue, -1, 0, 50, 100, 300, 900 };
            for (int i = 0; i < 512; i++)
            {
                int x = i % 3 == 0 ? 80 : random.Next(32), y = i % 3 == 0 ? 80 : random.Next(32);
                Write(x, y, values[random.Next(values.Length)], dates[random.Next(dates.Length)],
                    values[random.Next(values.Length)], dates[random.Next(dates.Length)]);
                if (i % 32 == 31) Compare("random block " + i);
            }
        }
    }

    private static void LegacyArtwork(Dictionary<(int x, int y), float> values, Dictionary<(int x, int y), Exposure> exposures,
        (int x, int y) key, float value, int stamp)
    {
        if (value <= 1f / 255f) return;
        if (values.TryGetValue(key, out float old)) values[key] = Math.Max(old, value);
        else if (values.Count < 4096) values.Add(key, value);
        if (values.ContainsKey(key)) exposures[key] = exposures.GetValueOrDefault(key).Add(value, stamp);
    }
    private static (int, int, int, int) ExposureBits(Exposure value) =>
        (value.Tick, Bits(value.Strength), value.NewestTick, Bits(value.NewestStrength));
    private static Exposure Read(object value)
    {
        Type type = value.GetType();
        return new Exposure((int)type.GetField("Tick", All).GetValue(value), (float)type.GetField("Strength", All).GetValue(value),
            (int)type.GetField("NewestTick", All).GetValue(value), (float)type.GetField("NewestStrength", All).GetValue(value));
    }
    private static object Box(Exposure exposure)
    {
        Type type = Heat.GetNestedType("ArtworkExposure", All);
        object value = Activator.CreateInstance(type);
        type.GetField("Tick", All).SetValue(value, exposure.Tick); type.GetField("Strength", All).SetValue(value, exposure.Strength);
        type.GetField("NewestTick", All).SetValue(value, exposure.NewestTick); type.GetField("NewestStrength", All).SetValue(value, exposure.NewestStrength);
        return value;
    }
}
