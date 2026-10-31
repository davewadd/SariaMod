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
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// CPU-only command preparation using the actual production sampler/color APIs.
// No GPU, texture or TileBatch calls. --baseline works with the prior compiled
// assembly and measures its prepared dictionary sampler and per-corner tint.
internal static class HeatBandDrawCycleRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Type Renderer => typeof(HeatHazardFogRenderer);
    private static Action<bool> setup;
    private static Action rebuild, prepare, finish, clear;
    private static Action<uint> setTick;
    private static Func<IReadOnlyList<(int x, int y)>> cells;
    private static Func<int, int, float> preparedSample, liveSample;
    private static Func<uint, float> pulse;
    private static Func<float, float, Color> tint;
    private static Action<float> prepareColors;
    private static Func<int> quadCount;
    private static Func<int, Quad> quadAt;
    private static Func<int, float> indexedStrength;
    private static Func<int, Color> indexedColor;
    private static readonly Recorder expected = new(), actual = new();
    private static int checks;
    private static ulong sink;

    private readonly record struct Quad(int X, int Y, int TL, int TR, int BR, int BL);
    private readonly record struct Command(int X, int Y, int W, int H, int TL, int TR, int BR, int BL,
        uint CTL, uint CTR, uint CBR, uint CBL);
    private sealed class Recorder
    {
        internal readonly Command[] Commands = new Command[32768];
        internal bool Capture;
        internal int Count;
        internal ulong Hash;
        internal void Reset(bool capture) { Capture = capture; Count = 0; Hash = 14695981039346656037UL; }
        internal void Add(int x, int y, float tl, float tr, float br, float bl, Color ctl, Color ctr, Color cbr, Color cbl)
        {
            var command = new Command(Bits(x * 8 - GameMain.screenPosition.X), Bits(y * 8 - GameMain.screenPosition.Y),
                Bits(8f), Bits(8f), Bits(tl), Bits(tr), Bits(br), Bits(bl), ctl.PackedValue, ctr.PackedValue, cbr.PackedValue, cbl.PackedValue);
            if (Capture) Commands[Count] = command;
            Count++;
            // Consume position, source strengths and output colors identically
            // for both paths so the benchmark cannot discard command work.
            Hash = unchecked((Hash ^ (uint)command.X) * 1099511628211UL);
            Hash = unchecked((Hash ^ (uint)command.Y) * 1099511628211UL);
            Hash = unchecked((Hash ^ (uint)command.TL ^ ((ulong)(uint)command.TR << 32)) * 1099511628211UL);
            Hash = unchecked((Hash ^ (uint)command.BR ^ ((ulong)(uint)command.BL << 32)) * 1099511628211UL);
            Hash = unchecked((Hash ^ command.CTL ^ ((ulong)command.CTR << 32)) * 1099511628211UL);
            Hash = unchecked((Hash ^ command.CBR ^ ((ulong)command.CBL << 32)) * 1099511628211UL);
        }
    }
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: band draw cycle: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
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
        try
        {
            InitializePaths();
            if (args.Contains("--band-only")) HeatBandFinishPerformanceRuntimeTests.Run();
            else if (args.Contains("--replay-only")) HeatBandReplayRuntimeTests.Run();
            else Run(args.Contains("--baseline"));
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool baseline)
    {
        Console.WriteLine("Compiled mod: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        Console.WriteLine("JIT optimization disabled: " + (Heat.Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled ?? false));
        Initialize(baseline);
        if (!baseline) Regression();
        foreach (bool platforms in new[] { true, false }) Benchmark(baseline, platforms);
        Console.WriteLine($"Completed {checks} exact command, lifecycle and allocation checks.");
    }

    private static void Initialize(bool baseline)
    {
        setup = typeof(HeatVisualRebuildPerformanceRuntimeTests).GetMethod("SetUp", All).CreateDelegate<Action<bool>>();
        rebuild = Expression.Lambda<Action>(Expression.Block(
            Expression.Assign(Expression.Field(null, Heat.GetField("heatVisualTick", All)), Expression.Constant(int.MinValue)),
            Expression.Call(Heat.GetMethod("UpdateHeatVisualField", All)))).Compile();
        var tick = Expression.Parameter(typeof(uint), "tick");
        setTick = Expression.Lambda<Action<uint>>(Expression.Assign(Expression.Field(null, typeof(GameMain).GetField("_gameUpdateCount", All)), tick), tick).Compile();
        cells = Heat.GetProperty("HeatBandCells", All).GetMethod.CreateDelegate<Func<IReadOnlyList<(int x, int y)>>>();
        prepare = Heat.GetMethod("PrepareHeatBandDrawSamples", All).CreateDelegate<Action>();
        finish = Heat.GetMethod("FinishHeatHazardFogSample", All).CreateDelegate<Action>();
        clear = Heat.GetMethod("ClearHeatHazardFog", All).CreateDelegate<Action>();
        preparedSample = Heat.GetMethod("SampleHeatBandDrawNode", All).CreateDelegate<Func<int, int, float>>();
        liveSample = Heat.GetMethod("SampleHeatBandNode", All).CreateDelegate<Func<int, int, float>>();
        pulse = Renderer.GetMethod("HeatBandPulse", All).CreateDelegate<Func<uint, float>>();
        tint = Renderer.GetMethod("BandTintWithPulse", All).CreateDelegate<Func<float, float, Color>>();
        if (!baseline) InitializeIndexed();
    }

    private static void InitializeIndexed()
    {
        prepareColors = Heat.GetMethod("PrepareHeatBandDrawColors", All).CreateDelegate<Action<float>>();
        indexedStrength = Heat.GetMethod("GetHeatBandDrawStrength", All).CreateDelegate<Func<int, float>>();
        indexedColor = Heat.GetMethod("GetHeatBandDrawColor", All).CreateDelegate<Func<int, Color>>();
        PropertyInfo property = Heat.GetProperty("HeatBandDrawQuads", All);
        Type list = property.PropertyType, element = list.GetGenericArguments()[0];
        var collection = Expression.Property(null, property);
        var index = Expression.Parameter(typeof(int), "index");
        var item = Expression.Variable(element, "quad");
        quadCount = Expression.Lambda<Func<int>>(Expression.Property(
            Expression.Convert(collection, typeof(IReadOnlyCollection<>).MakeGenericType(element)), "Count")).Compile();
        quadAt = Expression.Lambda<Func<int, Quad>>(Expression.Block(new[] { item },
            Expression.Assign(item, Expression.Property(collection, "Item", index)),
            Expression.New(typeof(Quad).GetConstructors(All).Single(c => c.GetParameters().Length == 6),
                new[] { "X", "Y", "TL", "TR", "BR", "BL" }.Select(name => (Expression)Expression.Field(item, name)))), index).Compile();
    }

    private static void DrawLegacy(Recorder output, bool usePrepared)
    {
        if (usePrepared) prepare();
        float amount = pulse(GameMain.GameUpdateCount);
        var sample = usePrepared ? preparedSample : liveSample;
        IReadOnlyList<(int x, int y)> list = cells();
        for (int i = 0; i < list.Count; i++)
        {
            var cell = list[i];
            float tl = sample(cell.x, cell.y), tr = sample(cell.x + 1, cell.y);
            float br = sample(cell.x + 1, cell.y + 1), bl = sample(cell.x, cell.y + 1);
            if (tl + tr + br + bl <= 1f / 255f) continue;
            output.Add(cell.x, cell.y, tl, tr, br, bl, tint(tl, amount), tint(tr, amount), tint(br, amount), tint(bl, amount));
        }
    }

    private static void DrawIndexed(Recorder output)
    {
        prepare(); prepareColors(pulse(GameMain.GameUpdateCount));
        int count = quadCount();
        for (int i = 0; i < count; i++)
        {
            Quad quad = quadAt(i);
            float tl = indexedStrength(quad.TL), tr = indexedStrength(quad.TR);
            float br = indexedStrength(quad.BR), bl = indexedStrength(quad.BL);
            if (tl + tr + br + bl <= 1f / 255f) continue;
            output.Add(quad.X, quad.Y, tl, tr, br, bl,
                indexedColor(quad.TL), indexedColor(quad.TR), indexedColor(quad.BR), indexedColor(quad.BL));
        }
    }

    private static void Draw(bool baseline, bool capture = false)
    {
        actual.Reset(capture);
        if (baseline) DrawLegacy(actual, true); else DrawIndexed(actual);
        sink = actual.Hash;
    }
    private static void Cycle(bool baseline)
    {
        setTick(1000); rebuild();
        for (uint step = 0; step < 4; step++) { setTick(1000 + step); Draw(baseline); }
    }
    private static string Fingerprint(bool baseline)
    {
        var text = new StringBuilder();
        for (uint step = 0; step < 4; step++)
        {
            setTick(1000 + step); Draw(baseline, true);
            text.Append(actual.Count).Append(':');
            for (int i = 0; i < actual.Count; i++) text.Append(actual.Commands[i]).Append(';');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void Benchmark(bool baseline, bool platforms)
    {
        setup(platforms);
        for (int i = 0; i < 24; i++) Cycle(baseline);
        string fingerprint = Fingerprint(baseline);
        foreach (bool cycle in new[] { false, true })
        {
            setTick(1002);
            for (int i = 0; i < 24; i++) { if (cycle) Cycle(baseline); else Draw(baseline); }
            var elapsed = new double[96];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < elapsed.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                if (cycle) Cycle(baseline); else Draw(baseline);
                elapsed[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Array.Sort(elapsed);
            Console.WriteLine($"{(baseline ? "BEFORE" : "AFTER")} {(platforms ? "1056 platforms" : "1056 mixed shapes")} "
                + $"{(cycle ? "full rebuild + four band CPU draws" : "one band CPU draw")}: "
                + $"mean={elapsed.Average():F3} ms, median={elapsed[48]:F3} ms, p95={elapsed[91]:F3} ms, allocated={allocated} bytes/{allocated / (double)elapsed.Length:F2} per pass, checksum={sink:X16}.");
            Check(allocated == 0, "warm draw/cycle preparation allocates no managed memory");
        }
        Check(Fingerprint(baseline) == fingerprint, "repeated four-tick cycle preserves exact prepared commands");
        Console.WriteLine($"OUTPUT {(platforms ? "platforms" : "mixed")}: nodes={Map("heatBandCurrent").Count}, cells={cells().Count}, sha256={fingerprint}");
        FieldInfo stampPrograms = Heat.GetField("heatBandStampPrograms", All);
        if (stampPrograms != null)
        {
            int profiles = 0, programs = 0, originalNodes = 0, compiledNodes = 0;
            foreach (DictionaryEntry entry in (IDictionary)stampPrograms.GetValue(null))
            {
                profiles++; originalNodes += ((Array)entry.Key).Length;
                foreach (object program in (IEnumerable)entry.Value.GetType().GetField("Programs", All).GetValue(entry.Value))
                { programs++; compiledNodes += (int)program.GetType().GetField("Count", All).GetValue(program); }
            }
            Console.WriteLine($"Stamp plan fixture: profiles={profiles}, programs={programs}, originalProfileNodes={originalNodes}, totalCompiledNodes={compiledNodes}.");
        }
    }

    private static void Regression()
    {
        ResetScene();
        Place(80, 80); Place(81, 80); Place(82, 80);
        AddNode("heatBandCurrent", 160, 160, 80, 80, 0.83f);
        AddNode("heatBandCurrent", 161, 160, 80, 80, 0.27f);
        AddNode("heatBandCurrent", 162, 160, 80, 80, 0f);
        AddNode("heatBandCurrent", 161, 161, 82, 80, 0.65f);
        AddNode("heatBandCurrent", 162, 161, 80, 80, float.NaN);
        AddNode("heatBandCurrent", 163, 161, 80, 80, float.PositiveInfinity);
        AddNode("heatBandCurrent", 164, 161, 80, 80, float.NegativeInfinity);
        AddNode("heatBandPrevious", 160, 160, 81, 80, 0.64f);
        AddNode("heatBandPrevious", 160, 161, 81, 80, 0.95f);
        AddNode("heatBandPrevious", 162, 162, 80, 80, 0f);
        AddNode("heatBandPrevious", 163, 162, 81, 80, float.PositiveInfinity);
        AddNode("heatBandPrevious", 166, 163, 81, 80, 1f / 255f);
        finish();
        foreach (uint tick in new uint[] { 999, 1000, 1001, 1002, 1003, 1004, 1005 })
        { setTick(tick); Compare("blend tick " + tick + " including nonfinite nodes"); }
        Check(actual.Count > 0, "nonfinite fixture preserves visible and transparent submitted quads");
        setTick(1002); Draw(false);
        Map("heatedTiles").Remove((80, 80));
        Compare("cooling after an earlier draw in the same tick");
        Place(80, 80); Compare("reheat in the same tick");
        for (int shape = 0; shape <= 5; shape++)
        {
            Place(80, 80, shape, shape % 2 == 0);
            Compare("live platform/slope/half-block shape " + shape);
        }
        Tile tile = GameMain.tile[80, 80];
        tile.IsActuated = true; Compare("actuation after preparation");
        tile.IsActuated = false; tile.LiquidAmount = 100; Compare("liquid state after preparation");
        tile.LiquidAmount = 0;
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.sectionManager = new WorldSections(2, 2);
        Compare("unloaded multiplayer sections");
        Check(actual.Count == 0, "unloaded sections submit no quads");
        GameMain.sectionManager = null;
        GameMain.netMode = NetmodeID.SinglePlayer;
        Compare("section readiness returns without a topology rebuild");
        setTick(2201); Compare("source heat expiry");
        Check(actual.Count == 0, "expired sources submit no quads");
        setTick(1002); GameMain.gameMenu = true;
        Compare("menu gate suppresses sources"); GameMain.gameMenu = false;
        Map("heatBandCurrent").Clear(); Map("heatBandPrevious").Clear();
        AddNode("heatBandCurrent", 230, 170, 81, 80, 0.7f);
        finish(); Compare("replaced topology drops all old node references");
        clear(); Compare("world clear empties topology and prepared colors");
        Check(quadCount() == 0 && actual.Count == 0 && Bits(indexedStrength(-1)) == Bits(0f)
            && indexedColor(-1) == Color.Transparent, "cleared and missing indexed nodes have exact zero/transparent defaults");

        ResetScene();
        for (int y = 80; y < 88; y++)
        for (int x = 80; x < 88; x++) Place(x, y);
        for (int i = 0; i < 8192; i++)
        {
            float strength = i % 97 == 0 ? float.PositiveInfinity : i % 89 == 0 ? float.NaN
                : i % 7 == 0 ? 0f : (i % 103 + 1) / 104f;
            AddNode("heatBandCurrent", 20 + i % 128, 20 + i / 128, 80 + i % 8, 80 + i / 8 % 8, strength);
            AddNode("heatBandPrevious", 180 + i % 128, 20 + i / 128, 80 + (i + 1) % 8, 80 + i / 8 % 8, strength * 0.7f);
        }
        finish();
        Check(cells().Count == 16384, "fixture covers a union of two capacity-sized fields");
        foreach (uint tick in new uint[] { 1000, 1002, 1004 })
        { setTick(tick); Compare("16384-cell union, missing neighbors, blend " + tick); }
        for (int x = 80; x < 88; x += 2)
        for (int y = 80; y < 88; y++) Map("heatedTiles").Remove((x, y));
        Compare("large union revalidates cooled owners without rebuilding topology");
        clear(); Compare("large topology clears without stale commands");

        ResetScene(); Place(80, 80);
        foreach (var coordinate in new (int x, int y)[] {
            (160,160), (161,160), (500000,500000),
            (int.MaxValue,160), (int.MinValue,160), (int.MaxValue,161),
            (int.MinValue,161), (160,int.MaxValue), (160,int.MinValue) })
            AddNode("heatBandCurrent", coordinate.x, coordinate.y, 80, 80, 0.6f);
        finish(); setTick(1002);
        Check(!(bool)Heat.GetField("heatBandDrawDenseIndex", All).GetValue(null), "extreme sparse topology selects dictionary fallback");
        Compare("sparse extreme-coordinate topology keeps dictionary fallback and integer wrap");
        Check(Bits(preparedSample(160,160)) == Bits(liveSample(160,160))
            && Bits(preparedSample(499999,500000)) == Bits(0f),
            "fallback coordinate sampler preserves present and absent values");
        clear();
        AddNode("heatBandCurrent", 160, 160, 80, 80, 0.5f);
        AddNode("heatBandCurrent", 161, 160, 80, 80, 0.8f);
        AddNode("heatBandPrevious", 160, 161, 80, 80, 0.9f);
        finish();
        Check((bool)Heat.GetField("heatBandDrawDenseIndex", All).GetValue(null), "compact topology selects bounded dense lookup");
        Compare("dense topology resumes after sparse fallback and clear");
        Check(Bits(preparedSample(160,160)) == Bits(liveSample(160,160))
            && Bits(preparedSample(162,160)) == Bits(0f),
            "dense coordinate sampler preserves present and absent values");
        clear(); Compare("dense topology final clear drops old lookup slots");
    }

    private static void Compare(string message)
    {
        var before = cells().ToArray();
        expected.Reset(true); DrawLegacy(expected, false);
        Draw(false, true);
        bool exact = actual.Count == expected.Count;
        for (int i = 0; exact && i < actual.Count; i++) exact &= actual.Commands[i] == expected.Commands[i];
        Check(exact && before.SequenceEqual(cells()), message + ": exact positions, corner floats/RGBA, visibility and quad order");
        Check(Bits(indexedStrength(-1)) == Bits(0f) && indexedColor(-1) == Color.Transparent,
            message + ": missing vertex defaults");
    }

    private static void ResetScene()
    {
        setup(false); clear();
        Map("heatedTiles").Clear();
        Heat.GetField("heatVisualTick", All).SetValue(null, 1000);
        GameMain.screenPosition = new Vector2(640.375f, 479.25f);
        GameMain.netMode = NetmodeID.SinglePlayer;
        setTick(1000);
    }
    private static void Place(int x, int y, int shape = 0, bool platform = false)
    {
        Tile tile = GameMain.tile[x, y]; tile.ClearEverything();
        tile.HasTile = true; tile.TileType = platform ? TileID.Platforms : TileID.Stone;
        tile.Slope = shape < 5 ? (SlopeType)shape : SlopeType.Solid;
        tile.IsHalfBlock = shape == 5;
        Map("heatedTiles")[(x, y)] = new TileHeatData(950, 1200, 0f, 64f) { Intensity = 1f };
    }
    private static void AddNode(string field, int x, int y, int sourceX, int sourceY, float strength)
    {
        Type node = Heat.GetNestedType("HeatBandNode", All);
        object value = Activator.CreateInstance(node);
        node.GetField("SourceX", All).SetValue(value, sourceX);
        node.GetField("SourceY", All).SetValue(value, sourceY);
        node.GetField("Strength", All).SetValue(value, strength);
        Map(field)[(x, y)] = value;
    }
}
