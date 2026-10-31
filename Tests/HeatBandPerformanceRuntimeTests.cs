using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Headless fixture. The reference below retains the pre-optimization world-space
// algorithm, including float evaluation, stamp order, tie ownership and cap rules.
// --baseline runs against the previous compiled mod before production is rebuilt.
internal static class HeatBandPerformanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Action<int, int, float> build;
    private static Func<Tile, object> shapeFor;
    private static Func<object, int, int, bool> contains;
    private static Func<int, int, bool> isHazard;
    private static int checks;
    private static bool legacySkipZeroWeights;
    private static readonly Dictionary<(int x, int y), Node> reference = new();
    private readonly record struct Source(int X, int Y, float Strength);
    private readonly record struct Node(int SourceX, int SourceY, float Strength);
    private readonly record struct Snapshot(int X, int Y, int SourceX, int SourceY, int StrengthBits);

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
        try { InitializePaths(); Run(args.Contains("--baseline")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    private static object Call(string method, params object[] args) => Heat.GetMethod(method, All).Invoke(null, args);
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static T Field<T>(object record, string field) => (T)record.GetType().GetField(field, All).GetValue(record);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: heat-band equivalence: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool baseline)
    {
        Console.WriteLine("Compiled mod: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        InitializeDelegates();
        ResetWorld();
        if (!baseline)
        {
            HeatHazardFogRuntimeTests.Run();
            HeatMoltenTerrainRuntimeTests.Run();
            HeatEnvironmentRuntimeTests.Run();
            HeatArtworkHazardRuntimeTests.Run();
            HeatScreenVisualRuntimeTests.Run();
            TileThermalInteractionRuntimeTests.Run();
            HeatBandDrawRuntimeTests.Run();
            HeatArtworkPreparationRuntimeTests.Run();
            HeatBurialScanRuntimeTests.Run();
            HeatBandNeighborCacheRuntimeTests.Run();
        }
        CheckShapesAndNeighbors();
        CheckOverlapsAndCapacity();
        CheckWorldCoordinates();
        if (!baseline) { CheckProfileCache(); CheckStampPrograms(); CheckFinishBuildCache(); }
        Benchmark(baseline);
        Console.WriteLine($"Completed {checks} exact heat-band comparison and allocation checks.");
    }

    private static void InitializeDelegates()
    {
        // Compile non-allocating bridges to private types so measurements exclude
        // reflection argument arrays and boxing for every tile source.
        var x = Expression.Parameter(typeof(int), "x");
        var y = Expression.Parameter(typeof(int), "y");
        var strength = Expression.Parameter(typeof(float), "strength");
        Type source = Heat.GetNestedType("HeatHazardFogSource", All);
        var value = Expression.MemberInit(Expression.New(source),
            Expression.Bind(source.GetField("X"), x), Expression.Bind(source.GetField("Y"), y),
            Expression.Bind(source.GetField("Strength"), strength));
        build = Expression.Lambda<Action<int, int, float>>(
            Expression.Call(Heat.GetMethod("BuildHeatBandForTile", All), value), x, y, strength).Compile();
        var tile = Expression.Parameter(typeof(Tile), "tile");
        MethodInfo getShape = Heat.GetMethod("GetOptimizedShapeData", All);
        shapeFor = Expression.Lambda<Func<Tile, object>>(
            Expression.Convert(Expression.Call(getShape, tile), typeof(object)), tile).Compile();
        var shape = Expression.Parameter(typeof(object), "shape");
        contains = Expression.Lambda<Func<object, int, int, bool>>(
            Expression.Call(Expression.Convert(shape, getShape.ReturnType), getShape.ReturnType.GetMethod("ContainsPixel"), x, y),
            shape, x, y).Compile();
        isHazard = Heat.GetMethod("IsHeatHazardSource", All).CreateDelegate<Func<int, int, bool>>();
    }

    private static void ResetWorld(int width = 256, int height = 256)
    {
        GameMain.maxTilesX = width; GameMain.maxTilesY = height;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)width, (ushort)height }, null);
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        GameMain.sectionManager = null;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        GameMain.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 800, 600));
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = true; GameMain.gameMenu = false;
        Call("ClearAllHeat"); TileGlowManager.ClearAllGlows();
        Call("InitializeOptimizedTileHeatRenderer");
        GameMain.dedServ = false;
        GameMain.tileSolid[TileID.Stone] = true;
        GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
        GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = true;
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, 1000u);
        reference.Clear();
    }

    private static void Place(int x, int y, int shape, bool hot = true, bool platform = false)
    {
        Tile tile = GameMain.tile[x, y];
        tile.ClearEverything(); tile.HasTile = true;
        tile.TileType = platform ? TileID.Platforms : TileID.Stone;
        tile.Slope = (SlopeType)(shape < 5 ? shape : 0); tile.IsHalfBlock = shape == 5;
        if (hot) Map("heatedTiles")[(x, y)] = new TileHeatData(1000, 1200, 0f, 64f) { Intensity = 1f };
        else Map("heatedTiles").Remove((x, y));
    }

    private static void CheckShapesAndNeighbors()
    {
        var random = new Random(90619);
        for (int platform = 0; platform <= 1; platform++)
        for (int shape = 0; shape < 6; shape++)
        {
            ResetWorld();
            Place(100, 100, shape, platform: platform != 0);
            // Neighbors vary independently between air, cold terrain and hot
            // native geometry. Repeating strengths stresses exact cutoff bits.
            for (int neighbors = 0; neighbors < 16; neighbors++)
            {
                Place(99, 100, (shape + 1) % 6, (neighbors & 1) != 0, platform != 0);
                Place(101, 100, (shape + 2) % 6, (neighbors & 2) != 0, platform != 0);
                Place(100, 99, (shape + 3) % 6, (neighbors & 4) != 0, platform != 0);
                Place(100, 101, (shape + 4) % 6, (neighbors & 8) != 0, platform != 0);
                float[] strengths = { 0f, 1f / 255f, MathF.BitIncrement(1f / 255f), 0.5f, 1f, (float)random.NextDouble() };
                foreach (float strength in strengths)
                    Compare(new[] { new Source(100, 100, strength) }, $"shape={shape}, platform={platform}, neighbors={neighbors}, strength={strength:R}", false);
            }
            GameMain.tile[99, 100].ClearEverything(); GameMain.tile[101, 100].ClearEverything();
            GameMain.tile[100, 99].ClearEverything(); GameMain.tile[100, 101].ClearEverything();
            Compare(new[] { new Source(100, 100, 1f) }, $"shape {shape}, platform={platform}: air and all 16 hot/cold neighbor masks match exact node bits and order");
        }
    }

    private static void CheckOverlapsAndCapacity()
    {
        ResetWorld();
        var random = new Random(73191);
        var sources = new List<Source>();
        for (int i = 0; i < 180; i++)
        {
            int x = 50 + random.Next(18), y = 50 + random.Next(18);
            Place(x, y, random.Next(6), platform: random.Next(4) == 0);
            sources.Add(new Source(x, y, (float)random.NextDouble()));
        }
        Compare(sources, "random overlapping shapes and strengths retain identical winning sources and insertion order");
        sources.Reverse();
        Compare(sources, "reversing overlapping source order retains exact legacy tie and overwrite behavior");
        Place(100, 100, 0); Place(102, 100, 0);
        Compare(new[] { new Source(100, 100, 1f), new Source(102, 100, 1f), new Source(100, 100, 1f) },
            "equal-strength and repeated sources retain the first winner exactly");

        ResetWorld(); sources = CreateSources(false);
        Compare(sources, "525 separated hazard sources preserve admission and support-ring order at the node cap");
        Check(Map("heatBandCurrent").Count >= 8180 && Map("heatBandCurrent").Count <= 8192,
            "capacity case exercises the 8192-node limit");
        sources.Reverse();
        Compare(sources, "reversing a capped field preserves the legacy admission result");

        ResetWorld(); sources = CreateSources(true);
        Compare(sources, "525 adjacent hazard sources suppress interior seams exactly");
        TileGlowManager.ApplyGlowToTile(21, 21, 0f, 64f);
        Compare(sources, "cooling an interior source opens the same band boundary on the next build");
        Tile actuated = GameMain.tile[22, 21]; actuated.IsActuated = true;
        Compare(sources, "actuating terrain changes occupancy exactly as before");

        ResetWorld(); sources = CreatePlatformSources();
        Compare(sources, "1056 platforms retain exact strengths, winning sources and node order");
        sources.Reverse();
        Compare(sources, "reversed dense platform rows retain exact admission and tie behavior");
        for (int i = 0; i < sources.Count; i += 7)
        {
            Source source = sources[i];
            Map("heatedTiles").Remove((source.X, source.Y));
            sources[i] = source with { Strength = MathF.BitIncrement(1f / 255f) };
        }
        Compare(sources, "dense platform gaps and threshold strengths retain exact support and ownership");
    }

    private static void CheckWorldCoordinates()
    {
        ResetWorld(8400, 128);
        var random = new Random(90620);
        foreach ((int x, int y) in new[] { (0, 0), (1, 1), (2, 126), (4199, 63), (8398, 1), (8399, 127) })
        {
            var sources = new List<Source>();
            for (int shape = 0; shape < 6; shape++)
            {
                Place(x, y, shape);
                Compare(new[] { new Source(x, y, (float)random.NextDouble()) }, $"world position {x},{y}, shape {shape}", false);
            }
            Check(true, $"world position {x},{y} preserves float bits and out-of-world neighbor handling for all shapes");
        }
    }

    private static void CheckProfileCache()
    {
        ResetWorld();
        Place(100, 100, 0); Place(99, 100, 0); Place(101, 100, 0);
        Place(100, 99, 0); Place(100, 101, 0);
        var center = new[] { new Source(100, 100, 1f) };
        Compare(center, "enclosed profile matches legacy before any neighbor changes");
        Check(Map("heatBandProfiles").Count == 1 && Map("heatBandCurrent").Count == 0,
            "empty enclosed geometry is cached without introducing band nodes");

        TileGlowManager.ApplyGlowToTile(101, 100, 0f, 64f);
        Compare(center, "cooling immediately selects the exposed boundary profile");
        Check(Map("heatBandProfiles").Count == 2 && Map("heatBandCurrent").Count > 0,
            "a freshly cooled neighbor cannot retain the cached hot occupancy");
        Place(101, 100, 0);
        Compare(center, "reheating immediately restores the original enclosed profile");
        Check(Map("heatBandProfiles").Count == 2 && Map("heatBandCurrent").Count == 0,
            "restored occupancy reuses the original profile without creating another entry");

        Place(101, 100, 1);
        Compare(center, "a changed neighbor slope selects its current geometry");
        Place(100, 100, 5);
        Compare(center, "a changed source half-block selects its current geometry");
        Tile neighbor = GameMain.tile[101, 100]; neighbor.IsActuated = true;
        Compare(center, "actuating a neighbor removes its hot occupancy from a cached profile");
        neighbor.IsActuated = false;
        GameMain.sectionManager = new WorldSections(2, 2);
        Compare(center, "unloading native sections excludes their neighbor occupancy immediately");
        GameMain.sectionManager = null;
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, 5000u);
        Compare(center, "neighbor heat expiration immediately selects exposed geometry");
        Call("ClearHeatHazardFog");
        Check(Map("heatBandProfiles").Count == 0, "world heat cleanup releases every cached profile");

        ResetWorld(); Place(100, 100, 1);
        var random = new Random(91020);
        for (int i = 0; i < 120; i++)
        {
            float strength = i < 3 ? new[] { MathF.BitDecrement(1f / 255f), 1f / 255f,
                MathF.BitIncrement(1f / 255f) }[i] : (float)random.NextDouble();
            Compare(new[] { new Source(100, 100, strength) }, "cached profile with changed live strength", false);
        }
        Check(Map("heatBandProfiles").Count == 1,
            "one profile preserves exact admission across live strength and cutoff changes");

        ResetWorld(); Place(100, 100, 0);
        foreach (float strength in new[] { 0f, -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        {
            Map("heatBandCurrent").Clear();
            build(100, 100, strength);
        }
        Check(Map("heatBandProfiles").Count == 0,
            "nonfinite and nonpositive source strengths always use the uncached path");

        ResetWorld();
        for (int i = 0; i < 512; i++)
        {
            PlaceProfileCombination(i);
            Compare(new[] { new Source(100, 100, 0.7f) }, "bounded profile population " + i, false);
        }
        Check(Map("heatBandProfiles").Count == 512,
            "512 distinct live geometry combinations fill the fixed profile budget");
        PlaceProfileCombination(512);
        foreach (float strength in new[] { MathF.BitIncrement(1f / 255f), 0.37f, 1f })
            Compare(new[] { new Source(100, 100, strength) }, "full profile cache fallback", false);
        Check(Map("heatBandProfiles").Count == 512,
            "an unseen geometry beyond capacity falls back without changing nodes or growing the cache");
        PlaceProfileCombination(0);
        Compare(new[] { new Source(100, 100, 0.83f) }, "existing profile remains exact while the cache is full");
        Call("ClearHeatHazardFog");
        PlaceProfileCombination(512);
        Compare(new[] { new Source(100, 100, 0.37f) }, "previously uncached geometry is exact after world cleanup");
        Check(Map("heatBandProfiles").Count == 1, "cleanup makes the bounded profile budget available again");
    }

    private static int StampProgramCount => (int)Heat.GetField("heatBandStampProgramCount", All).GetValue(null);

    private static float[] ProfileThresholdStrengths(Array profile)
    {
        var result = new HashSet<float> { float.Epsilon, 1f / 255f, MathF.BitIncrement(1f / 255f), 0.5f, 1f };
        foreach (object entry in profile)
        {
            float weight = Field<float>(entry, "Weight");
            if (!(weight > 0f) || !float.IsFinite(weight)) continue;
            float crossing = (1f / 255f) / weight;
            result.Add(MathF.BitDecrement(MathF.BitDecrement(crossing)));
            result.Add(MathF.BitDecrement(crossing)); result.Add(crossing);
            result.Add(MathF.BitIncrement(crossing));
            result.Add(MathF.BitIncrement(MathF.BitIncrement(crossing)));
        }
        return result.OrderBy(value => value).ToArray();
    }

    private static void CheckStampPrograms()
    {
        int thresholdCases = 0;
        for (int platform = 0; platform <= 1; platform++)
        for (int shape = 0; shape < 6; shape++)
        {
            ResetWorld(); Place(100, 100, shape, platform: platform != 0);
            Compare(new[] { new Source(100, 100, 1f) }, "initial compiled stamp", false);
            Array profile = (Array)Map("heatBandProfiles").Values.Cast<object>().Single();
            float[] strengths = ProfileThresholdStrengths(profile);
            foreach (float strength in strengths)
            {
                Compare(new[] { new Source(100, 100, strength) },
                    $"stamp threshold shape={shape}, platform={platform}, strength={strength:R}", false);
                thresholdCases++;
            }
            // Returning through the same crossings in the opposite order
            // exercises replacement and reuse, rather than only compilation.
            foreach (float strength in strengths.Reverse())
                Compare(new[] { new Source(100, 100, strength) }, "reversed stamp threshold traversal", false);
            Check(StampProgramCount > 0 && StampProgramCount <= 8 && Map("heatBandStampPrograms").Count == 1,
                $"shape {shape}, platform={platform}: every rounded threshold crossing keeps bounded stamp variants");
            object cached = Map("heatBandStampPrograms").Values.Cast<object>().Single();
            IList programs = Field<IList>(cached, "Programs");
            var before = programs.Cast<object>().ToArray();
            Compare(new[] { new Source(100, 100, strengths[0]) }, "existing compiled stamp reuse", false);
            Check(before.SequenceEqual(programs.Cast<object>()),
                $"shape {shape}, platform={platform}: returning to the latest threshold interval reuses its program storage");
            foreach (object program in programs)
            {
                Array nodes = Field<Array>(program, "Nodes");
                Check(nodes.Length == 49 && Field<int>(program, "Count") <= 49,
                    "compiled stamp storage never exceeds the original seven-by-seven node footprint");
            }
            if (platform == 0 && shape == 0)
            {
                IDictionary field = Map("heatBandCurrent");
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int pass = 0; pass < 4; pass++)
                foreach (float strength in strengths)
                { field.Clear(); build(100, 100, strength); }
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Check(allocated == 0, "warmed changing threshold intervals reuse program storage without managed allocations");
            }
        }
        Check(thresholdCases > 100, "low-strength coverage exercises every profile-weight crossing and adjacent float values");

        ResetWorld(); Place(100, 100, 0); Place(102, 100, 0); Place(101, 102, 5);
        var changing = new List<Source> { new(100, 100, 0.5f), new(102, 100, 0.5f),
            new(101, 102, 0.5f), new(100, 100, 0.9f), new(102, 100, 0.9f), new(100, 100, 0.1f) };
        Compare(changing, "compiled stamps preserve exact ownership through ties, stronger repeats and weaker repeats");
        changing.Reverse();
        Compare(changing, "reversing repeated compiled stamps preserves source ownership and insertion order");

        var random = new Random(92726);
        for (int scenario = 0; scenario < 24; scenario++)
        {
            ResetWorld();
            int shape = scenario % 6;
            Place(100, 100, shape, platform: scenario % 2 == 0);
            Place(102, 100, (shape + 1) % 6, platform: scenario % 3 == 0);
            Place(101, 102, (shape + 2) % 6);
            // An almost-full field with holes around the source exercises the
            // exact first qualifying center and complete support-ring order.
            int count = 8183 + scenario % 10;
            SeedPartialBandRings(count, scenario);
            var sources = new[] { new Source(100, 100, scenario % 3 == 0 ? 0.006f : 0.83f),
                new Source(102, 100, scenario % 3 == 1 ? 0.008f : 0.83f),
                new Source(101, 102, 0.03f + (float)random.NextDouble() * 0.9f), new Source(100, 100, 0.94f) };
            if ((scenario & 1) != 0) Array.Reverse(sources);
            foreach (Source source in sources) { LegacyBuild(source); build(source.X, source.Y, source.Strength); }
            AssertCurrentMatchesReference($"partly admitted support rings at count {count}, scenario {scenario}");
        }
        Check(true, "compiled stamps retain support admission, float bits and ownership in 24 adversarial saturated fields");

        ResetWorld();
        for (int combination = 0; combination < 512 && StampProgramCount < 1024; combination++)
        {
            PlaceProfileCombination(combination);
            foreach (float strength in new[] { 1f, 0.1f, 0.025f, 0.012f, 0.006f, 0.004f, 0.002f })
            {
                Map("heatBandCurrent").Clear(); build(100, 100, strength);
                if (StampProgramCount >= 1024) break;
            }
        }
        Check(StampProgramCount == 1024, "varied live geometry and thresholds fill the fixed global stamp-program budget");
        int groups = Map("heatBandStampPrograms").Count;
        Array uncachedProfile = (Array)((Array)Map("heatBandProfiles").Values.Cast<object>().First()).Clone();
        Type sourceType = Heat.GetNestedType("HeatHazardFogSource", All);
        object uncachedSource = Activator.CreateInstance(sourceType);
        sourceType.GetField("X", All).SetValue(uncachedSource, 100);
        sourceType.GetField("Y", All).SetValue(uncachedSource, 100);
        sourceType.GetField("Strength", All).SetValue(uncachedSource, 0.83f);
        Map("heatBandCurrent").Clear();
        Check(!(bool)Call("TryStampHeatBandProfile", uncachedProfile, uncachedSource) && Map("heatBandCurrent").Count == 0,
            "an unregistered profile at the global stamp limit explicitly requests the untouched fallback path");
        PlaceProfileCombination(777);
        foreach (float strength in new[] { MathF.BitIncrement(1f / 255f), 0.017f, 0.83f })
            Compare(new[] { new Source(100, 100, strength) }, "full stamp-program budget fallback", false);
        Check(StampProgramCount == 1024 && Map("heatBandStampPrograms").Count == groups,
            "a new profile beyond the global stamp budget falls back without allocating another group");
        PlaceProfileCombination(1);
        Compare(new[] { new Source(100, 100, 0.003f), new Source(100, 100, 0.014f), new Source(100, 100, 0.77f) },
            "an existing stamp group remains exact while the global budget is full");
        Check(StampProgramCount == 1024, "replacing an existing threshold variant cannot grow a full global budget");

        ResetWorld(); Place(100, 100, 0); Place(102, 100, 4);
        legacySkipZeroWeights = true;
        try
        {
            foreach (float strength in new[] { 0f, -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
                Compare(new[] { new Source(100, 100, strength), new Source(102, 100, strength) },
                    "nonfinite or nonpositive source uses the original nonzero stencil sequence", false);
        }
        finally { legacySkipZeroWeights = false; }
        Check(StampProgramCount == 0 && Map("heatBandStampPrograms").Count == 0 && Map("heatBandProfiles").Count == 0,
            "nonfinite and nonpositive inputs never enter compiled stamp programs");
        Compare(new[] { new Source(100, 100, 1f) }, "finite source creates a stamp after invalid inputs", false);
        Call("BeginHeatHazardFogSample");
        Check(StampProgramCount > 0, "ordinary field refresh retains compiled stamp programs");
        Call("ClearHeatHazardFog");
        Check(StampProgramCount == 0 && Map("heatBandStampPrograms").Count == 0,
            "world heat cleanup releases compiled stamp programs and resets their budget");
    }

    private static void SeedPartialBandRings(int target, int variant)
    {
        Map("heatBandCurrent").Clear(); reference.Clear();
        for (int y = 197; y <= 207; y++)
        for (int x = 197; x <= 207; x++)
        {
            if ((x * 3 + y * 5 + variant) % 4 != 0) continue;
            Node node = (x + y + variant) % 3 == 0 ? new Node(73, 74, (variant % 4 + 1) * 0.17f) : default;
            reference.Add((x, y), node); SetNode("heatBandCurrent", x, y, node);
        }
        for (int index = 0; reference.Count < target; index++)
        {
            int x = -5000 + index % 100, y = -5000 + index / 100;
            Node node = index % 3 == 0 ? new Node(73, 74, 0.2f) : default;
            reference.Add((x, y), node); SetNode("heatBandCurrent", x, y, node);
        }
    }

    private static void AssertCurrentMatchesReference(string label)
    {
        Snapshot[] actual = ActualSnapshot();
        Snapshot[] expected = reference.Select(pair => new Snapshot(pair.Key.x, pair.Key.y,
            pair.Value.SourceX, pair.Value.SourceY, BitConverter.SingleToInt32Bits(pair.Value.Strength))).ToArray();
        if (actual.SequenceEqual(expected)) return;
        int index = Enumerable.Range(0, Math.Min(actual.Length, expected.Length)).FirstOrDefault(i => actual[i] != expected[i], -1);
        string mismatch = index >= 0 ? $"at {index}: actual={actual[index]}, expected={expected[index]}" : "different lengths";
        throw new InvalidOperationException($"FAIL: {label}: nodes actual={actual.Length}, expected={expected.Length}, {mismatch}");
    }

    private static void CheckFinishBuildCache()
    {
        ResetWorld();
        var random = new Random(92620);
        var sources = new List<Source>();
        for (int i = 0; i < 180; i++)
        {
            int x = 50 + random.Next(18), y = 50 + random.Next(18);
            Place(x, y, random.Next(6), platform: random.Next(4) == 0);
            float strength = i % 13 == 0 ? 0.5f : (float)random.NextDouble();
            sources.Add(new Source(x, y, strength));
        }
        CompareFinish(sources, "random dense Finish preserves exact source winners and insertion order");
        sources.Reverse();
        CompareFinish(sources, "reversed dense Finish preserves tie and overwrite order");

        ResetWorld(); sources = CreatePlatformSources();
        CompareFinish(sources, "actual Finish builds all 1056 platform sources exactly");
        sources.Reverse();
        CompareFinish(sources, "actual Finish keeps reversed platform admission order");
        for (int i = 0; i < sources.Count; i += 11)
        {
            Source source = sources[i]; Map("heatedTiles").Remove((source.X, source.Y));
            sources[i] = source with { Strength = MathF.BitIncrement(1f / 255f) };
        }
        CompareFinish(sources, "actual Finish preserves cooled platform gaps and cutoff strengths");

        ResetWorld(); sources = CreateSources(false);
        CompareFinish(sources, "actual Finish preserves complete zero-support rings at capacity");
        Check(Map("heatBandCurrent").Count >= 8180 && Map("heatBandCurrent").Count <= 8192,
            "dense Finish fixture reaches the original node cap");
        sources.Reverse();
        CompareFinish(sources, "capacity admission remains exact in reversed source order");

        ResetWorld(); sources.Clear();
        for (int i = 0; i < 2048; i++)
        {
            int x = 32 + i % 64, y = 20 + i / 64 * 2;
            Place(x, y, i % 6, platform: i % 5 == 0);
            sources.Add(new Source(x, y, i % 7 == 0 ? 0.5f : 0.2f + i % 31 * 0.025f));
        }
        CompareFinish(sources, "full 2048-source pack preserves bounded field and source ownership");

        ResetWorld(); Place(100, 100, 0); Place(102, 100, 1);
        sources = new List<Source>();
        foreach (float strength in new[] { 0f, -1f, 1f / 255f, MathF.BitIncrement(1f / 255f),
            0.5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            sources.Add(new Source(sources.Count % 2 == 0 ? 100 : 102, 100, strength));
        CompareFinish(sources, "actual Finish preserves zero, cutoff and nonfinite strength semantics");
        sources.Reverse();
        CompareFinish(sources, "nonfinite source order matches the pre-existing dictionary behavior");

        ResetWorld(); Place(100, 100, 0); Place(102, 100, 0);
        sources = new List<Source> { new(100, 100, 0.75f), new(102, 100, 0.5f) };
        SetNode("heatBandPrevious", 200, 200, new Node(102, 100, 0.9f));
        SetNode("heatBandPrevious", 190, 190, new Node(100, 100, 0.2f));
        CompareFinish(sources, "dense current field preserves prior-field data and union order");
        Call("BeginHeatHazardFogSample");
        sources.Reverse(); sources[0] = sources[0] with { Strength = 0.95f };
        CompareFinish(sources, "Begin/Finish swap retains the previous field and replaces scratch generation");
        Call("BeginHeatHazardFogSample");
        CompareFinish(Array.Empty<Source>(), "empty next sample retains the previous-only union", false);
        Call("BeginHeatHazardFogSample");
        CompareFinish(Array.Empty<Source>(), "second empty sample clears the previous union", false);
        Check(((ICollection)Heat.GetField("heatBandCells", All).GetValue(null)).Count == 0,
            "repeated empty Begin/Finish cannot leak old scratch cells");

        foreach (int count in new[] { 8183, 8184, 8191, 8192 })
        {
            ResetWorld(); Place(100, 100, 0);
            for (int i = 0; i < count; i++)
                SetNode("heatBandCurrent", i % 96, i / 96, i % 3 == 0 ? new Node(100, 100, 0.3f) : default);
            CompareFinish(new[] { new Source(100, 100, 1f) },
                "nonempty current fallback at count " + count, false, true);
        }
        ResetWorld(); Place(100, 100, 0);
        SetNode("heatBandCurrent", 200, 200, new Node(101, 100, 0.4f));
        SetNode("heatBandCurrent", 201, 200, default);
        CompareFinish(new[] { new Source(100, 100, 0.9f) },
            "nonempty current fallback retains positive and zero entries", false, true);

        ResetWorld(8400, 128);
        sources.Clear();
        foreach ((int x, int y) in new[] { (0, 0), (1, 1), (0, 5), (2, 126) })
        { Place(x, y, sources.Count % 6); sources.Add(new Source(x, y, 0.83f)); }
        CompareFinish(sources, "dense source bounds preserve negative support nodes at world edges");
        sources.Clear();
        foreach ((int x, int y) in new[] { (8398, 0), (8399, 1), (8399, 127) })
        { Place(x, y, sources.Count % 6, platform: sources.Count == 1); sources.Add(new Source(x, y, 0.83f)); }
        CompareFinish(sources, "dense source bounds preserve far world-coordinate float results");
        Place(0, 0, 0);
        sources.Add(new Source(0, 0, 0.8f));
        CompareFinish(sources, "oversized scattered bounds use exact dictionary fallback", false);

        ResetWorld();
        CheckScratchEligibility(Array.Empty<Source>(), false, "empty source list declines scratch");
        foreach (Source malformed in new[] { new Source(-1, 1, 1f), new Source(256, 1, 1f),
            new Source(1, -1, 1f), new Source(1, 256, 1f), new Source(int.MaxValue, int.MinValue, 1f) })
            CheckScratchEligibility(new[] { malformed }, false, "malformed source coordinates decline scratch before tile access");
        int savedWidth = GameMain.maxTilesX;
        try
        {
            GameMain.maxTilesX = int.MaxValue;
            CheckScratchEligibility(new[] { new Source(int.MaxValue - 1, 1, 1f) }, false,
                "source-to-node integer overflow declines scratch before tile access");
        }
        finally { GameMain.maxTilesX = savedWidth; }
    }

    private static void SetSources(IEnumerable<Source> sources)
    {
        IList list = (IList)Heat.GetField("heatHazardFogSources", All).GetValue(null);
        list.Clear();
        Type type = Heat.GetNestedType("HeatHazardFogSource", All);
        foreach (Source source in sources)
        {
            object value = Activator.CreateInstance(type);
            type.GetField("X", All).SetValue(value, source.X); type.GetField("Y", All).SetValue(value, source.Y);
            type.GetField("Strength", All).SetValue(value, source.Strength); list.Add(value);
        }
    }

    private static void CheckScratchEligibility(IEnumerable<Source> sources, bool expected, string label)
    {
        SetSources(sources);
        bool active = (bool)Call("TryBeginHeatBandBuildCache");
        try
        {
            Check(active == expected && (bool)Heat.GetField("heatBandBuildActive", All).GetValue(null) == expected, label);
        }
        finally { Call("CommitHeatBandBuildCache"); }
        Check(!(bool)Heat.GetField("heatBandBuildActive", All).GetValue(null), "scratch mode always ends after commit");
    }

    private static void CompareFinish(IEnumerable<Source> sources, string label, bool expectedScratch = true, bool preserveCurrent = false)
    {
        Source[] ordered = sources.ToArray();
        if (!preserveCurrent) Map("heatBandCurrent").Clear();
        Snapshot[] initial = ActualSnapshot();
        Snapshot[] previous = ActualSnapshot("heatBandPrevious");
        CheckScratchEligibility(ordered, expectedScratch, label + ": expected dense/fallback path");
        Check(ActualSnapshot().SequenceEqual(initial), label + ": probing scratch without writes preserves current data");
        reference.Clear();
        foreach (Snapshot value in initial)
            reference.Add((value.X, value.Y), new Node(value.SourceX, value.SourceY, BitConverter.Int32BitsToSingle(value.StrengthBits)));
        if (ordered.Any(source => !float.IsFinite(source.Strength)))
        {
            // The pre-existing cached stencil excludes zero-weight offsets.
            // Synthetic infinities/NaNs therefore use the actual pre-dense
            // dictionary path as their reference, not the older world kernel
            // whose zero * infinity terms would admit extra NaN cells.
            foreach (Source source in ordered) build(source.X, source.Y, source.Strength);
            reference.Clear();
            foreach (Snapshot value in ActualSnapshot())
                reference.Add((value.X, value.Y), new Node(value.SourceX, value.SourceY,
                    BitConverter.Int32BitsToSingle(value.StrengthBits)));
            Map("heatBandCurrent").Clear();
            foreach (Snapshot value in initial)
                SetNode("heatBandCurrent", value.X, value.Y, new Node(value.SourceX, value.SourceY,
                    BitConverter.Int32BitsToSingle(value.StrengthBits)));
        }
        else foreach (Source source in ordered) LegacyBuild(source);
        Call("FinishHeatHazardFogSample");
        Snapshot[] actual = ActualSnapshot();
        Snapshot[] expected = reference.Select(pair => new Snapshot(pair.Key.x, pair.Key.y,
            pair.Value.SourceX, pair.Value.SourceY, BitConverter.SingleToInt32Bits(pair.Value.Strength))).ToArray();
        if (!actual.SequenceEqual(expected))
        {
            int index = Enumerable.Range(0, Math.Min(actual.Length, expected.Length)).FirstOrDefault(i => actual[i] != expected[i], -1);
            string mismatch = index >= 0 ? $"at {index}: actual={actual[index]}, expected={expected[index]}" : "different lengths";
            throw new InvalidOperationException($"FAIL: {label}: nodes actual={actual.Length}, expected={expected.Length}, {mismatch}");
        }
        var union = expected.Select(n => (n.X, n.Y)).Concat(previous.Where(n => !reference.ContainsKey((n.X, n.Y))).Select(n => (n.X, n.Y)));
        var actualCells = ((IList)Heat.GetField("heatBandCells", All).GetValue(null)).Cast<(int, int)>();
        Check(ActualSnapshot("heatBandPrevious").SequenceEqual(previous) && actualCells.SequenceEqual(union),
            label + ": previous values and current-then-previous union are exact");
        var remaining = ((IList)Heat.GetField("heatHazardFogSources", All).GetValue(null)).Cast<object>()
            .Select(value => new Source(Field<int>(value, "X"), Field<int>(value, "Y"), Field<float>(value, "Strength"))).ToArray();
        Check(ordered.Select(s => (s.X, s.Y, BitConverter.SingleToInt32Bits(s.Strength))).SequenceEqual(
            remaining.Select(s => (s.X, s.Y, BitConverter.SingleToInt32Bits(s.Strength)))), label + ": source order and strengths remain unchanged");
        Check(true, label + ": exact float bits, ownership, support admission and insertion order");
    }

    private static void SetNode(string field, int x, int y, Node node)
    {
        Type type = Heat.GetNestedType("HeatBandNode", All);
        object value = Activator.CreateInstance(type);
        type.GetField("SourceX", All).SetValue(value, node.SourceX); type.GetField("SourceY", All).SetValue(value, node.SourceY);
        type.GetField("Strength", All).SetValue(value, node.Strength);
        Map(field)[(x, y)] = value;
    }

    private static void PlaceProfileCombination(int combination)
    {
        Place(100, 100, combination % 6);
        combination /= 6;
        foreach ((int x, int y) in new[] { (100, 99), (100, 101), (99, 100), (101, 100) })
        {
            int shape = combination % 7; combination /= 7;
            Place(x, y, shape % 6, hot: shape != 6);
        }
    }

    private static List<Source> CreateSources(bool enclosed)
    {
        var sources = new List<Source>();
        int spacing = enclosed ? 1 : 7;
        for (int y = 0; y < 21; y++)
        for (int x = 0; x < 25; x++)
        {
            int tileX = 20 + x * spacing, tileY = 20 + y * spacing;
            Place(tileX, tileY, 0);
            sources.Add(new Source(tileX, tileY, 0.85f + (x % 4) * 0.05f));
        }
        return sources;
    }

    private static List<Source> CreatePlatformSources()
    {
        var sources = new List<Source>();
        for (int y = 0; y < 22; y++)
        for (int x = 0; x < 48; x++)
        {
            int tileX = 20 + x, tileY = 20 + y * 2;
            Place(tileX, tileY, 0, platform: true);
            sources.Add(new Source(tileX, tileY, 0.85f + (x % 4) * 0.05f));
        }
        return sources;
    }

    private static void Compare(IEnumerable<Source> sources, string label, bool report = true)
    {
        Map("heatBandCurrent").Clear(); reference.Clear();
        foreach (Source source in sources) { LegacyBuild(source); build(source.X, source.Y, source.Strength); }
        Snapshot[] actual = ActualSnapshot();
        Snapshot[] expected = reference.Select(pair => new Snapshot(pair.Key.x, pair.Key.y,
            pair.Value.SourceX, pair.Value.SourceY, BitConverter.SingleToInt32Bits(pair.Value.Strength))).ToArray();
        if (!actual.SequenceEqual(expected))
        {
            int index = Enumerable.Range(0, Math.Min(actual.Length, expected.Length)).FirstOrDefault(i => actual[i] != expected[i], -1);
            string mismatch = index >= 0 ? $"at {index}: actual={actual[index]}, expected={expected[index]}" : "different lengths";
            throw new InvalidOperationException($"FAIL: {label}: nodes actual={actual.Length}, expected={expected.Length}, {mismatch}");
        }
        if (report) Check(true, label);
    }

    private static Snapshot[] ActualSnapshot(string fieldName = "heatBandCurrent")
    {
        var result = new List<Snapshot>();
        foreach (DictionaryEntry pair in Map(fieldName))
        {
            var key = ((int x, int y))pair.Key;
            result.Add(new Snapshot(key.x, key.y, Field<int>(pair.Value, "SourceX"), Field<int>(pair.Value, "SourceY"),
                BitConverter.SingleToInt32Bits(Field<float>(pair.Value, "Strength"))));
        }
        return result.ToArray();
    }

    private static void Benchmark(bool baseline)
    {
        for (int scenario = 0; scenario < 3; scenario++)
        {
            ResetWorld();
            List<Source> sources = scenario == 2 ? CreatePlatformSources() : CreateSources(scenario == 1);
            IDictionary field = Map("heatBandCurrent");
            Action pass = () =>
            {
                field.Clear();
                foreach (Source source in sources) build(source.X, source.Y, source.Strength);
            };
            for (int i = 0; i < 12; i++) pass();
            const int passes = 80;
            var durations = new double[passes];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < passes; i++)
            {
                long start = Stopwatch.GetTimestamp(); pass();
                durations[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Array.Sort(durations);
            string label = scenario == 2 ? "1056 platform sources" : scenario == 1 ? "525 adjacent sources" : "525 exposed sources";
            Console.WriteLine($"{(baseline ? "BEFORE" : "AFTER")} {label}: nodes={field.Count}, median={durations[passes / 2]:F3} ms, "
                + $"p95={durations[(int)(passes * .95)]:F3} ms, allocations={allocated / passes} bytes/pass.");
            Check(allocated == 0, label + " uses no managed allocations after warmup");
        }
    }

    // Original algorithm from HeatHazardFog.cs before the stencil optimization.
    // Keep this world-space reference separate from cached production geometry.
    private static bool LegacyHazardPixel(Source source, object shape, int localX, int localY)
    {
        if ((uint)localX < 16u && (uint)localY < 16u) return contains(shape, localX, localY);
        int worldX = source.X * 16 + localX, worldY = source.Y * 16 + localY;
        int x = (int)Math.Floor(worldX / 16f), y = (int)Math.Floor(worldY / 16f);
        return isHazard(x, y) && contains(shapeFor(GameMain.tile[x, y]), worldX - x * 16, worldY - y * 16);
    }

    private static void LegacyBuild(Source source)
    {
        object shape = shapeFor(GameMain.tile[source.X, source.Y]);
        Vector2 origin = new(source.X * 16f, source.Y * 16f);
        for (int y = 0; y < 16; y += 2)
        for (int x = 0; x < 16; x += 2)
        {
            if (!contains(shape, x + 1, y + 1)) continue;
            if (!LegacyHazardPixel(source, shape, x + 1, y - 1))
                LegacyStamp(origin + new Vector2(x, y), origin + new Vector2(x + 2, y), -Vector2.UnitY, source);
            if (!LegacyHazardPixel(source, shape, x + 1, y + 3))
                LegacyStamp(origin + new Vector2(x, y + 2), origin + new Vector2(x + 2, y + 2), Vector2.UnitY, source);
            if (!LegacyHazardPixel(source, shape, x - 1, y + 1))
                LegacyStamp(origin + new Vector2(x, y), origin + new Vector2(x, y + 2), -Vector2.UnitX, source);
            if (!LegacyHazardPixel(source, shape, x + 3, y + 1))
                LegacyStamp(origin + new Vector2(x + 2, y), origin + new Vector2(x + 2, y + 2), Vector2.UnitX, source);
        }
    }

    private static float LegacyFalloff(float distance, float signedDistance)
    {
        if (!float.IsFinite(distance) || !float.IsFinite(signedDistance)) return 0f;
        float width = signedDistance < 0f ? 8f : 16f;
        float t = Math.Clamp(distance / width, 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    private static float LegacyDistance(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 segment = end - start;
        float lengthSquared = segment.LengthSquared();
        if (lengthSquared <= 0.0001f) return Vector2.Distance(point, start);
        float amount = Vector2.Dot(point - start, segment) / lengthSquared;
        amount = MathHelper.Clamp(amount, 0f, 1f);
        return Vector2.Distance(point, start + segment * amount);
    }

    private static void LegacyStamp(Vector2 start, Vector2 end, Vector2 normal, Source source)
    {
        int left = (int)Math.Floor((Math.Min(start.X, end.X) - 16f) / 8);
        int right = (int)Math.Ceiling((Math.Max(start.X, end.X) + 16f) / 8);
        int top = (int)Math.Floor((Math.Min(start.Y, end.Y) - 16f) / 8);
        int bottom = (int)Math.Ceiling((Math.Max(start.Y, end.Y) + 16f) / 8);
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
        {
            Vector2 position = new(x * 8, y * 8);
            float distance = LegacyDistance(position, start, end);
            float weight = LegacyFalloff(distance, Vector2.Dot(position - start, normal));
            // The existing production stencils omit zero weights before
            // multiplication, including for synthetic NaN/infinity inputs.
            if (legacySkipZeroWeights && weight == 0f) continue;
            float strength = weight * source.Strength;
            LegacyAdd(x, y, strength, source.X, source.Y);
        }
    }

    private static void LegacyAdd(int x, int y, float strength, int sourceX, int sourceY)
    {
        if (strength <= 1f / 255f) return;
        var key = (x, y);
        if (reference.TryGetValue(key, out Node old) && old.Strength > 0f)
        {
            if (old.Strength < strength) reference[key] = new Node(sourceX, sourceY, strength);
            return;
        }
        int needed = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (!reference.ContainsKey((x + dx, y + dy))) needed++;
        if (reference.Count + needed > 8192) return;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++) reference.TryAdd((x + dx, y + dy), default);
        reference[key] = new Node(sourceX, sourceY, strength);
    }
}
