using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Runs against either the previous compiled mod (--baseline) or the new one.
// The reference retains the original eight dictionary reads and float order.
// No graphics device, native hooks, world files or game loop are involved.
internal static class HeatArtworkSampleRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Type Frost => typeof(TileGlowManager);
    private static FieldInfo Clock => typeof(GameMain).GetField("_gameUpdateCount", All);
    private static Type FrostHistoryType => Frost.GetNestedType("ArtworkFrostState", All);
    private static Func<int, int, bool, float> sample;
    private static Func<int, int, bool, int> frostTick;
    private static Func<float> blend;
    private static Action<int, int, float, int> add;
    private static ObjectSample objectSample, wallSample;
    private static int checks;
    private static uint sink;
    private static Dictionary<(int x, int y), Exposure> previous = new(), current = new();
    private delegate bool ObjectSample(int x, int y, out float opacity);
    private readonly record struct Exposure(int Tick, float Strength, int NewestTick, float NewestStrength)
    {
        internal float After(int frost) => Math.Max(
            frost == int.MinValue || Tick > frost ? Strength : 0f,
            frost == int.MinValue || NewestTick > frost ? NewestStrength : 0f);
    }

    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault(arg => !arg.StartsWith("--"))
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(args.Contains("--baseline"), args.Contains("--previous")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static IDictionary Map(string name) => Map(Heat, name);
    private static object Call(string name, params object[] args) => Heat.GetMethod(name, All).Invoke(null, args);
    private static void Tick(int value) => Clock.SetValue(null, Convert.ChangeType(value, Clock.FieldType));
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: artwork sample reuse: " + message);
        checks++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool baseline, bool previousBuild)
    {
        using var saved = new TileThermalFixtureState();
        var savedTiles = GameMain.tile; var savedSections = GameMain.sectionManager; var savedProjectiles = GameMain.projectile;
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY, mode = GameMain.netMode;
        bool server = GameMain.dedServ, menu = GameMain.gameMenu;
        object tick = Clock.GetValue(null);
        bool[] solids = (bool[])GameMain.tileSolid.Clone(), tops = (bool[])GameMain.tileSolidTop.Clone();
        bool[] important = (bool[])GameMain.tileFrameImportant.Clone();
        try
        {
            GameMain.maxTilesX = GameMain.maxTilesY = 256;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            GameMain.sectionManager = null; GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = true;
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            Heat.Assembly.GetType("SariaMod.TileGlow.ThermalArtworkClock", true).GetMethod("Reset", All).Invoke(null, null);
            sample = Heat.GetMethod("SampleLayerHeatArtwork", All).CreateDelegate<Func<int, int, bool, float>>();
            frostTick = Frost.GetMethod("GetArtworkFrostTick", All).CreateDelegate<Func<int, int, bool, int>>();
            blend = Heat.GetProperty("HeatVisualBlend", All).GetMethod.CreateDelegate<Func<float>>();
            add = Heat.GetMethod("AddHeatArtworkValue", All).CreateDelegate<Action<int, int, float, int>>();
            objectSample = Heat.GetMethod("TryGetObjectHeat", All).CreateDelegate<ObjectSample>();
            wallSample = Heat.GetMethod("TryGetWallHeat", All).CreateDelegate<ObjectSample>();
            Console.WriteLine($"Artwork sample fixture: baseline={baseline}, previousBuild={previousBuild}, mod={Heat.Assembly.ManifestModule.ModuleVersionId}.");
            CheckValuesAndBlend();
            CheckLiveCoolingAndWalls();
            CheckFieldMutations();
            CheckEligibility();
            if (!baseline) CheckBoundedGeneration();
            CheckSeparatedPasses();
            if (!baseline && !previousBuild) CheckDenseSampleViews();
            Benchmark(baseline);
            BenchmarkSeparatedPasses(baseline);
            Console.WriteLine($"Completed {checks} exact artwork-sample, mutation, cooling and allocation checks.");
        }
        finally
        {
            GameMain.tile = savedTiles; GameMain.sectionManager = savedSections; GameMain.projectile = savedProjectiles;
            GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.netMode = mode;
            GameMain.dedServ = server; GameMain.gameMenu = menu; Clock.SetValue(null, tick);
            Array.Copy(solids, GameMain.tileSolid, solids.Length); Array.Copy(tops, GameMain.tileSolidTop, tops.Length);
            Array.Copy(important, GameMain.tileFrameImportant, important.Length);
        }
    }

    private static void Reset()
    {
        Call("ClearHeatArtworkField"); Map("heatArtworkHistory").Clear();
        Map(Frost, "artworkFrostHistory").Clear(); Map(Frost, "glowingTiles").Clear(); Map(Frost, "wallGlows").Clear();
        Tick(1000); Heat.GetField("heatVisualTick", All).SetValue(null, 1000);
    }

    private static void Populate()
    {
        Reset();
        for (int y = 39; y <= 65; y++)
        for (int x = 39; x <= 90; x++)
        {
            if ((x + y) % 7 == 0) continue;
            add(x, y, (x % 11 + 1) / 17f, 200);
            add(x, y, (y % 9 + 1) / 21f, 700);
        }
        Call("BeginHeatArtworkSample");
        for (int y = 39; y <= 65; y++)
        for (int x = 39; x <= 90; x++)
        {
            if ((x + y) % 5 == 0) continue;
            add(x, y, (y % 13 + 1) / 15f, 800);
            add(x, y, (x % 7 + 1) / 18f, 950);
        }
        CopyFields();
    }

    private static void CopyFields()
    {
        previous = Copy(Map("previousHeatArtworkTicks")); current = Copy(Map("heatArtworkTicks"));
    }

    private static Dictionary<(int x, int y), Exposure> Copy(IDictionary source)
    {
        var result = new Dictionary<(int x, int y), Exposure>();
        foreach (DictionaryEntry entry in source)
            result[((int, int))entry.Key] = new Exposure(Field<int>(entry.Value, "Tick"), Field<float>(entry.Value, "Strength"),
                Field<int>(entry.Value, "NewestTick"), Field<float>(entry.Value, "NewestStrength"));
        return result;
    }

    private static float Layer(Dictionary<(int x, int y), Exposure> field, int tileX, int tileY, int frost)
    {
        float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
        int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
        return MathHelper.Lerp(MathHelper.Lerp(field.GetValueOrDefault((x, y)).After(frost),
            field.GetValueOrDefault((x + 1, y)).After(frost), px - x),
            MathHelper.Lerp(field.GetValueOrDefault((x, y + 1)).After(frost),
            field.GetValueOrDefault((x + 1, y + 1)).After(frost), px - x), py - y);
    }

    private static float Legacy(int x, int y, bool wall)
    {
        int frost = frostTick(x, y, wall);
        float before = Layer(previous, x, y, frost), after = Layer(current, x, y, frost);
        return MathHelper.Lerp(before, after, blend());
    }

    private static void Compare(int x, int y, bool wall, string message)
    {
        float expected = Legacy(x, y, wall), actual = sample(x, y, wall);
        Check(Bits(expected) == Bits(actual), message + $" ({x},{y}, wall={wall}, expected={expected:R}, actual={actual:R})");
        foreach (float visibility in new[] { 1f, 37f / 255f, 1f / 255f })
        {
            float multiplier = wall ? 0.58f : 0.76f;
            Check(Color.White * (expected * multiplier * visibility) == Color.White * (actual * multiplier * visibility),
                message + " keeps coating bytes");
        }
    }

    private static void CheckValuesAndBlend()
    {
        Populate();
        foreach (int tick in new[] { 1000, 1001, 1002, 1003, 1004, 1007, 999 })
        {
            Tick(tick);
            for (int y = 77; y <= 132; y += 3)
            for (int x = 77; x <= 182; x += 3)
            {
                Compare(x, y, false, "support boundaries, missing nodes and interpolation remain exact");
                Compare(x, y, false, "repeated native callback remains exact");
            }
        }
        Heat.GetField("heatVisualTick", All).SetValue(null, int.MinValue);
        Compare(100, 100, false, "uninitialized visual clock still uses previous values");
        Heat.GetField("heatVisualTick", All).SetValue(null, 1000); Tick(1002);
        for (int i = 0; i < 1800; i++) Compare(80 + i % 100, 80 + i / 100, false, "cache collisions preserve full coordinate identity");
        Compare(100, 100, false, "returning to an evicted coordinate recomputes exactly");
        Compare(-1, -1, false, "negative interpolation support remains zero");
        Compare(8400, 2400, false, "distant missing support remains zero");
    }

    private static void RememberFrost(int x, int y, bool wall, int stamp, int expiry = 3000)
    {
        object value = Activator.CreateInstance(FrostHistoryType);
        FrostHistoryType.GetField("Tick", All).SetValue(value, stamp);
        FrostHistoryType.GetField("Expiry", All).SetValue(value, expiry);
        Map(Frost, "artworkFrostHistory")[(x, y, wall)] = value;
    }

    private static void CheckLiveCoolingAndWalls()
    {
        Populate(); Tick(1002);
        float initial = sample(100, 100, false);
        foreach (int stamp in new[] { 200, 700, 800, 949, 950, 1002 })
        {
            RememberFrost(100, 100, false, stamp);
            Compare(100, 100, false, "same-tick frost application immediately changes the heat sample");
            Compare(100, 100, true, "foreground frost leaves wall history independent");
        }
        Check(initial > 0f && sample(100, 100, false) == 0f && sample(100, 100, true) > 0f,
            "same-tick cooling suppresses foreground heat without suppressing the wall");
        RememberFrost(100, 100, true, 1002);
        Compare(100, 100, true, "equal foreground and wall stamps may share exact sample values");
        RememberFrost(100, 100, false, 800); RememberFrost(100, 100, true, 950);
        for (int i = 0; i < 5; i++)
        {
            Compare(100, 100, false, "alternating foreground stamp remains exact");
            Compare(100, 100, true, "alternating wall stamp remains exact");
        }
        Map(Frost, "glowingTiles")[(100, 100)] = new TileGlowData(1002, 1500, 0f, 64f);
        Compare(100, 100, false, "live logical frost overrides an older remembered stamp without a cache rebuild");
        Check(sample(100, 100, false) == 0f, "fresh live logical frost suppresses the old heat pair");
        Map(Frost, "glowingTiles").Clear();
        RememberFrost(100, 100, false, 1002, 1002);
        Compare(100, 100, false, "frost history remains effective at its exact expiry tick");
        Tick(1003);
        Compare(100, 100, false, "expired frost history is rechecked even when artwork has not rebuilt");
        Check(sample(100, 100, false) > 0f, "expiry cannot retain a cached suppression result");
    }

    private static void CheckFieldMutations()
    {
        Populate(); Tick(1002);
        Compare(100, 100, false, "cache is populated before a field addition");
        add(50, 50, 0.99f, 1002); CopyFields();
        Compare(100, 100, false, "accepted additions invalidate prior interpolations in the same tick");
        RememberFrost(100, 100, false, 1002);
        Compare(100, 100, false, "equal-date cooling filters the added exposure");
        add(50, 50, 0.83f, 1003); CopyFields();
        Compare(100, 100, false, "a newer heat contribution reappears immediately without advancing the local tick");
        Check(sample(100, 100, false) > 0f, "newer heat survives the remembered cold stamp");
        Call("BeginHeatArtworkSample"); CopyFields();
        Compare(100, 100, false, "begin swaps current and previous fields without stale samples");
        Compare(101, 101, true, "a wall sample can be queried between begin and rebuild");
        Call("AddHeatArtworkSeed", 100, 100, 0.67f);
        Call("BuildHeatArtworkField", 0, 0, 255, 255); CopyFields();
        Compare(101, 101, true, "normal field rebuild invalidates samples taken between begin and build");
        Call("ClearHeatArtworkField"); CopyFields();
        Compare(100, 100, false, "clear cannot retain old samples");
        Check(sample(100, 100, false) == 0f, "cleared artwork samples are zero");
        add(50, 50, 0.75f, 1100); CopyFields();
        Compare(100, 100, false, "re-adding after clear cannot retain cached zero");
    }

    private static void CheckEligibility()
    {
        Populate(); Tick(1002);
        Tile tile = GameMain.tile[100, 100]; tile.ClearEverything();
        tile.HasTile = true; tile.TileType = TileID.Platforms; tile.WallType = WallID.Stone;
        float expected = Legacy(100, 100, false) * 0.76f;
        Check(objectSample(100, 100, out float opacity) && Bits(opacity) == Bits(expected), "platform query keeps original opacity and eligibility");
        tile.IsActuated = true;
        Check(!objectSample(100, 100, out opacity) && opacity == 0f, "actuation is checked after the same coordinate was cached");
        tile.IsActuated = false; tile.TileType = TileID.Stone;
        Check(!objectSample(100, 100, out opacity) && opacity == 0f, "native object coating still excludes solid terrain");
        tile.TileType = TileID.Platforms;
        Check(wallSample(100, 100, out opacity) && Bits(opacity) == Bits(Legacy(100, 100, true) * 0.58f), "wall multiplier remains exact");
        tile.WallType = 0;
        Check(!wallSample(100, 100, out opacity) && opacity == 0f, "removed walls cannot reuse an earlier sample");
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.sectionManager = new WorldSections(2, 2);
        Check(!objectSample(100, 100, out opacity) && opacity == 0f, "unloaded sections still reject native coatings");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.sectionManager = null;
        GameMain.gameMenu = true;
        Check(!objectSample(100, 100, out opacity) && opacity == 0f, "menu state remains live");
        GameMain.gameMenu = false; GameMain.dedServ = true;
        Check(!objectSample(100, 100, out opacity) && opacity == 0f, "server state remains live");
        GameMain.dedServ = false;
    }

    private static void CheckBoundedGeneration()
    {
        Populate(); Tick(1002); sample(100, 100, false);
        var generation = Heat.GetField("heatArtworkSampleGeneration", All);
        uint before = (uint)generation.GetValue(null);
        for (int i = 0; i < 1000; i++) add(50, 50, 0.81f, 1002);
        uint after = (uint)generation.GetValue(null);
        Check(after == unchecked(before + 1), "a thousand contributions after drawing advance the generation only once");
        CopyFields(); Compare(100, 100, false, "batched invalidation retains exact output");
        Array entries = (Array)Heat.GetField("heatArtworkSamples", All).GetValue(null);
        Check(entries.Length == 512, "sample reuse remains bounded independently of visible tile count");
        generation.SetValue(null, uint.MaxValue);
        sample(100, 100, false);
        add(50, 50, 0.97f, 1100); CopyFields();
        Check((uint)generation.GetValue(null) == 1u, "generation wrap resets cached entry validity");
        Compare(100, 100, false, "generation wrap cannot recover a stale first-generation sample");
    }

    private static void CheckSeparatedPasses()
    {
        Populate(); Tick(1002);
        for (int pass = 0; pass < 3; pass++)
        for (int i = 0; i < 3000; i++)
        {
            int x = 80 + i % 100, y = 80 + i / 100;
            float expected = Legacy(x, y, false), actual = sample(x, y, false);
            Check(Bits(expected) == Bits(actual), "separate native passes retain every sampled float bit");
        }

        foreach (var coordinate in new[] { (50, 50), (int.MinValue, int.MinValue), (int.MaxValue, int.MaxValue) })
        {
            Reset();
            add(coordinate.Item1, coordinate.Item2, 0.67f, 700);
            add(51, 51, 0.31f, 800);
            CopyFields();
            Compare(100, 100, false, "scattered exposure bounds preserve the dictionary fallback");
            Compare(102, 102, false, "scattered exposure fallback retains nearby values");
            Compare(int.MinValue, int.MinValue, false, "extreme negative sample coordinates retain old arithmetic");
            Compare(int.MaxValue, int.MaxValue, true, "extreme positive sample coordinates retain old arithmetic");
        }

        Reset(); add(50, 50, 0.57f, 700);
        Call("BeginHeatArtworkSample"); add(100050, 100050, 0.87f, 800); CopyFields();
        Compare(100, 100, false, "distant previous and current bounds retain the previous field");
        Compare(200100, 200100, false, "distant previous and current bounds retain the current field");
        Compare(90000, 90000, false, "a camera teleport leaves the intervening region empty");

        Reset();
        add(49, 49, float.NaN, 700); add(50, 50, float.PositiveInfinity, 900);
        add(51, 49, 0.67f, int.MinValue); CopyFields();
        for (int y = 96; y <= 104; y++)
        for (int x = 96; x <= 104; x++)
        {
            float expected = Legacy(x, y, false), actual = sample(x, y, false);
            Check(Bits(expected) == Bits(actual), "nonfinite exposure interpolation preserves exact float bits");
        }
    }

    private static void CheckDenseSampleViews()
    {
        Populate(); Tick(1002); sample(100, 100, false);
        int width = (int)Heat.GetField("denseHeatArtworkSampleWidth", All).GetValue(null);
        int height = (int)Heat.GetField("denseHeatArtworkSampleHeight", All).GetValue(null);
        Array entries = (Array)Heat.GetField("denseHeatArtworkSamples", All).GetValue(null);
        Check(width > 0 && height > 0 && entries.Length >= width * height && entries.Length <= 131072,
            "normal visible fields use a bounded collision-free tile cache");
        foreach (string name in new[] { "previousHeatArtworkSampleView", "currentHeatArtworkSampleView" })
        {
            object view = Heat.GetField(name, All).GetValue(null);
            Check(Field<bool>(view, "IsDense") && ((Array)view.GetType().GetField("values", All).GetValue(view)).Length <= 65536,
                "each exposure view is dense and independently bounded");
        }

        var currentOnly = Heat.GetMethod("SampleCurrentLayerHeatArtwork", All).CreateDelegate<Func<int, int, int, float>>();
        Reset(); add(50, 50, 0.25f, 700); CopyFields();
        uint generation = (uint)Heat.GetField("heatArtworkSampleGeneration", All).GetValue(null);
        Check(Bits(currentOnly(100, 100, int.MinValue)) == Bits(Layer(current, 100, 100, int.MinValue)),
            "terrain transfer helper prepares exact current exposure samples");
        Check(!(bool)Heat.GetField("heatArtworkSamplesPopulated", All).GetValue(null),
            "terrain-only sampling does not pretend that native pair samples were populated");
        add(50, 50, 0.9f, 900); CopyFields();
        Check((uint)Heat.GetField("heatArtworkSampleGeneration", All).GetValue(null) == generation,
            "terrain-only mutation does not require advancing the native cache generation");
        Check(Bits(currentOnly(100, 100, int.MinValue)) == Bits(Layer(current, 100, 100, int.MinValue)),
            "accepted mutation invalidates dense exposure views even before native samples exist");
        Compare(100, 100, false, "native sampling after terrain-only invalidation sees the updated exposure");

        // Reusing the same dense allocation at a new origin cannot reuse a
        // previous coordinate that happened to have the same flat index.
        Reset(); add(100, 100, 0.13f, 750); CopyFields();
        Compare(200, 200, false, "new dense origin invalidates old flat-index samples");
        Call("BeginHeatArtworkSample"); add(101, 101, 0.87f, 900); CopyFields();
        Compare(202, 202, false, "overlapping shifted fields retain both interpolation endpoints");
        Call("ClearHeatArtworkField"); CopyFields();
        Compare(202, 202, false, "empty fields cannot retain a dense sample from a prior region");

        Reset(); add(0, 0, 0.37f, 700); add(int.MaxValue, int.MaxValue, 0.61f, 900); CopyFields();
        Compare(0, 0, false, "oversized dense exposure rectangles use the original fallback");
        Check((int)Heat.GetField("denseHeatArtworkSampleWidth", All).GetValue(null) == 0,
            "oversized exposure rectangles do not allocate a dense tile cache");
    }

    private static uint DrawValues(bool reference, bool mixedWalls, int repeats)
    {
        uint result = 0;
        for (int i = 0; i < 3000; i++)
        {
            int x = 80 + i % 100, y = 80 + i / 100;
            for (int repeat = 0; repeat < repeats; repeat++)
            {
                bool wall = mixedWalls && repeat == repeats - 1;
                float value = reference ? Legacy(x, y, wall) : sample(x, y, wall);
                result = unchecked(result * 31 + (uint)Bits(value));
            }
        }
        return result;
    }

    private static uint DrawSeparatedValues(bool reference, bool mixedWalls, int repeats)
    {
        uint result = 0;
        for (int repeat = 0; repeat < repeats; repeat++)
        for (int i = 0; i < 3000; i++)
        {
            int x = 80 + i % 100, y = 80 + i / 100;
            bool wall = mixedWalls && repeat == repeats - 1;
            float value = reference ? Legacy(x, y, wall) : sample(x, y, wall);
            result = unchecked(result * 31 + (uint)Bits(value));
        }
        return result;
    }

    private static void BenchmarkSeparatedPasses(bool baseline)
    {
        Populate(); Tick(1002);
        Action invalidate = Heat.GetMethod("InvalidateHeatArtworkSamples", All).CreateDelegate<Action>();
        for (int i = 0; i < 3000; i += 3)
        {
            int x = 80 + i % 100, y = 80 + i / 100;
            RememberFrost(x, y, false, 700); RememberFrost(x, y, true, 950);
        }
        foreach (var scenario in new[] { (name: "separate-native-passes", cold: false, walls: false),
            (name: "cold-refresh-native-passes", cold: true, walls: false),
            (name: "cold-refresh-mixed-wall-passes", cold: true, walls: true) })
        {
            for (int warmup = 0; warmup < 12; warmup++)
            {
                invalidate();
                sink = DrawSeparatedValues(false, scenario.walls, 3);
                sink = DrawSeparatedValues(true, scenario.walls, 3);
            }
            Check(DrawSeparatedValues(true, scenario.walls, 3) == DrawSeparatedValues(false, scenario.walls, 3),
                scenario.name + " benchmark retains every sampled float bit");
            foreach (bool reference in new[] { true, false })
            {
                var times = new double[60];
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int pass = 0; pass < times.Length; pass++)
                {
                    if (scenario.cold) invalidate();
                    long start = Stopwatch.GetTimestamp();
                    sink = DrawSeparatedValues(reference, scenario.walls, 3);
                    times[pass] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                }
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Array.Sort(times);
                Console.WriteLine($"Artwork sample benchmark: baseline={baseline}, reference={reference}, scenario={scenario.name}, tiles=3000, repeats=3, medianMs={times[times.Length / 2]:F3}, p95Ms={times[(int)(times.Length * 0.95)]:F3}, allocatedBytesPerDraw={allocated / times.Length}, checksum={sink}.");
                Check(allocated == 0, "warmed " + scenario.name + " sample loop allocates zero bytes, reference=" + reference);
            }
        }
    }

    private static void Benchmark(bool baseline)
    {
        Populate(); Tick(1002);
        for (int i = 0; i < 3000; i += 3)
        {
            int x = 80 + i % 100, y = 80 + i / 100;
            RememberFrost(x, y, false, 700); RememberFrost(x, y, true, 950);
        }
        foreach (var scenario in new[] { (name: "unique", repeats: 1, walls: false),
            (name: "native-pre-single-post", repeats: 3, walls: false), (name: "mixed-foreground-wall", repeats: 4, walls: true) })
        {
            for (int i = 0; i < 12; i++) { sink = DrawValues(true, scenario.walls, scenario.repeats); sink = DrawValues(false, scenario.walls, scenario.repeats); }
            Check(DrawValues(true, scenario.walls, scenario.repeats) == DrawValues(false, scenario.walls, scenario.repeats),
                scenario.name + " benchmark retains every sampled float bit");
            foreach (bool reference in new[] { true, false })
            {
                var times = new double[60];
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int pass = 0; pass < times.Length; pass++)
                {
                    long start = Stopwatch.GetTimestamp();
                    sink = DrawValues(reference, scenario.walls, scenario.repeats);
                    times[pass] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                }
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Array.Sort(times);
                Console.WriteLine($"Artwork sample benchmark: baseline={baseline}, reference={reference}, scenario={scenario.name}, tiles=3000, repeats={scenario.repeats}, medianMs={times[times.Length / 2]:F3}, p95Ms={times[(int)(times.Length * 0.95)]:F3}, allocatedBytesPerDraw={allocated / times.Length}, checksum={sink}.");
                Check(allocated == 0, "warmed " + scenario.name + " sample loop allocates zero bytes, reference=" + reference);
            }
        }
    }
}
