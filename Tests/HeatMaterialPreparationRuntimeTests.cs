using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

internal static class HeatMaterialPreparationRuntimeLoader
{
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
        try { InitializePaths(); RunTests(args.Contains("--baseline")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunTests(bool baseline) => HeatMaterialPreparationRuntimeTests.Run(baseline);
}

// Baseline and optimized runs call the same real CacheHeatMaterialCells method.
// The reference below retains its original dictionary sampling and arithmetic.
// Timings include eligibility, map traversal, view preparation and list writes,
// and exclude rendering, reflection-based comparisons and fixture construction.
internal static class HeatMaterialPreparationRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Action prepare;
    private static int checks;
    private static long floatComparisons;
    private static readonly HashSet<(int x, int y)> touchedTiles = new();
    private static Dictionary<(int x, int y), float> Current => (Dictionary<(int x, int y), float>)Heat.GetField("heatVisualCurrent", All).GetValue(null);
    private static Dictionary<(int x, int y), float> Previous => (Dictionary<(int x, int y), float>)Heat.GetField("heatVisualPrevious", All).GetValue(null);
    private static IList Output => (IList)Heat.GetField("heatMaterialCells", All).GetValue(null);
    private readonly record struct Grid(float Center, Vector4 Edges, Vector4 Corners);
    private readonly record struct Cell(int X, int Y, int Shape, Grid Previous, Grid Current);
    private static T Value<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: material preparation: " + message);
        checks++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(bool baseline)
    {
        var savedTiles = GameMain.tile; var savedSections = GameMain.sectionManager;
        int width = GameMain.maxTilesX, height = GameMain.maxTilesY, mode = GameMain.netMode;
        bool server = GameMain.dedServ, menu = GameMain.gameMenu;
        bool[] solids = (bool[])GameMain.tileSolid.Clone(), tops = (bool[])GameMain.tileSolidTop.Clone();
        bool[] important = (bool[])GameMain.tileFrameImportant.Clone();
        object oldCurrent = Current, oldPrevious = Previous;
        object[] oldOutput = new object[Output.Count]; Output.CopyTo(oldOutput, 0);
        try
        {
            GameMain.maxTilesX = GameMain.maxTilesY = 512;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.sectionManager = null; GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = true;
            GameMain.tileFrameImportant[TileID.Plants] = true;
            Heat.GetField("heatVisualCurrent", All).SetValue(null, new Dictionary<(int, int), float>());
            Heat.GetField("heatVisualPrevious", All).SetValue(null, new Dictionary<(int, int), float>());
            prepare = Heat.GetMethod("CacheHeatMaterialCells", All).CreateDelegate<Action>();
            Console.WriteLine($"Material fixture: baseline={baseline}, mod={Heat.Assembly.ManifestModule.ModuleVersionId}.");
            CheckValuesAndChanges();
            CheckEligibilityAndOrder();
            CheckBoundsAndCap(baseline);
            foreach (int materials in new[] { 0, 16, 17, 32, 252, 727, 4096 }) Benchmark(baseline, materials, false);
            Benchmark(baseline, 4096, true);
            Console.WriteLine($"Completed {checks} material preparation checks and {floatComparisons:N0} exact float comparisons.");
        }
        finally
        {
            GameMain.tile = savedTiles; GameMain.sectionManager = savedSections;
            GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.netMode = mode;
            GameMain.dedServ = server; GameMain.gameMenu = menu;
            Array.Copy(solids, GameMain.tileSolid, solids.Length); Array.Copy(tops, GameMain.tileSolidTop, tops.Length);
            Array.Copy(important, GameMain.tileFrameImportant, important.Length);
            Heat.GetField("heatVisualCurrent", All).SetValue(null, oldCurrent);
            Heat.GetField("heatVisualPrevious", All).SetValue(null, oldPrevious);
            Output.Clear(); foreach (object cell in oldOutput) Output.Add(cell);
            touchedTiles.Clear();
        }
    }

    private static void Reset()
    {
        foreach (var position in touchedTiles) { Tile tile = GameMain.tile[position.x, position.y]; tile.ClearEverything(); }
        touchedTiles.Clear(); Current.Clear(); Previous.Clear();
        GameMain.sectionManager = null; GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.dedServ = GameMain.gameMenu = false;
    }

    private static void TileAt(int x, int y, int shape = 0, bool platform = false)
    {
        if (x < 0 || y < 0 || x >= GameMain.maxTilesX || y >= GameMain.maxTilesY) return;
        Tile tile = GameMain.tile[x, y]; tile.ClearEverything(); tile.HasTile = true;
        tile.TileType = platform ? TileID.Platforms : TileID.Stone;
        tile.Slope = (SlopeType)(shape == 5 ? 0 : shape); tile.IsHalfBlock = shape == 5;
        touchedTiles.Add((x, y));
    }

    private static float Sample(Dictionary<(int x, int y), float> field, int x, int y)
        => field.TryGetValue((x, y), out float value) ? value : 0f;

    private static Grid LegacyGrid(Dictionary<(int x, int y), float> field, int x, int y)
    {
        float c = Sample(field, x, y), l = Sample(field, x - 1, y), r = Sample(field, x + 1, y);
        float t = Sample(field, x, y - 1), b = Sample(field, x, y + 1);
        return new Grid(c * 0.80f, new Vector4(c + l, c + r, c + t, c + b) * 0.40f,
            new Vector4(c + l + t + Sample(field, x - 1, y - 1),
                c + r + t + Sample(field, x + 1, y - 1),
                c + l + b + Sample(field, x - 1, y + 1),
                c + r + b + Sample(field, x + 1, y + 1)) * 0.20f);
    }

    private static List<Cell> Legacy()
    {
        var result = new List<Cell>();
        var current = Current; var previous = Previous;
        void Add(int x, int y)
        {
            if (result.Count >= 8192 || GameMain.dedServ || GameMain.gameMenu
                || x < 0 || y < 0 || x >= GameMain.maxTilesX || y >= GameMain.maxTilesY) return;
            // The only multiplayer fixture uses wholly unloaded sections.
            if (GameMain.netMode == NetmodeID.MultiplayerClient && GameMain.sectionManager != null
                && !GameMain.sectionManager.TileLoaded(x, y)) return;
            Tile tile = GameMain.tile[x, y];
            if (!tile.HasTile || tile.IsActuated || !GameMain.tileSolid[tile.TileType]
                || GameMain.tileSolidTop[tile.TileType] || GameMain.tileFrameImportant[tile.TileType]
                || tile.TileType == TileID.Platforms) return;
            result.Add(new Cell(x, y, tile.IsHalfBlock ? 5 : (int)tile.Slope,
                LegacyGrid(previous, x, y), LegacyGrid(current, x, y)));
        }
        foreach (var entry in current) Add(entry.Key.x, entry.Key.y);
        foreach (var entry in previous) if (!current.ContainsKey(entry.Key)) Add(entry.Key.x, entry.Key.y);
        return result;
    }

    private static Grid ReadGrid(object grid) => new(Value<float>(grid, "Center"), Value<Vector4>(grid, "Edges"), Value<Vector4>(grid, "Corners"));
    private static void Equal(float expected, float actual, string message)
    {
        floatComparisons++;
        if (BitConverter.SingleToInt32Bits(expected) != BitConverter.SingleToInt32Bits(actual))
            throw new InvalidOperationException($"FAIL: {message}: expected={expected:R} ({BitConverter.SingleToInt32Bits(expected):X8}), actual={actual:R} ({BitConverter.SingleToInt32Bits(actual):X8}).");
    }

    private static void Equal(Grid expected, Grid actual, string message)
    {
        Equal(expected.Center, actual.Center, message + " center");
        Equal(expected.Edges.X, actual.Edges.X, message + " left"); Equal(expected.Edges.Y, actual.Edges.Y, message + " right");
        Equal(expected.Edges.Z, actual.Edges.Z, message + " top"); Equal(expected.Edges.W, actual.Edges.W, message + " bottom");
        Equal(expected.Corners.X, actual.Corners.X, message + " top left"); Equal(expected.Corners.Y, actual.Corners.Y, message + " top right");
        Equal(expected.Corners.Z, actual.Corners.Z, message + " bottom left"); Equal(expected.Corners.W, actual.Corners.W, message + " bottom right");
    }

    private static void Compare(string message)
    {
        List<Cell> expected = Legacy();
        prepare();
        IList actual = Output;
        Check(expected.Count == actual.Count, message + " cell count");
        for (int i = 0; i < expected.Count; i++)
        {
            object cell = actual[i]; Cell reference = expected[i];
            Check(reference.X == Value<int>(cell, "X") && reference.Y == Value<int>(cell, "Y")
                && reference.Shape == Value<int>(cell, "Shape"), message + " insertion order and shape " + i);
            Equal(reference.Previous, ReadGrid(Value<object>(cell, "Previous")), message + " previous " + i);
            Equal(reference.Current, ReadGrid(Value<object>(cell, "Current")), message + " current " + i);
        }
    }

    private static void CheckValuesAndChanges()
    {
        Reset(); Compare("empty fields");
        var random = new Random(20260920);
        float[] special = { 0f, -0f, 1f / 255f, -0.7f, 1.7f, float.PositiveInfinity, float.NegativeInfinity,
            BitConverter.Int32BitsToSingle(unchecked((int)0x7fc00127)) };
        for (int scene = 0; scene < 12; scene++)
        {
            Reset();
            for (int y = -2; y < 40; y++)
            for (int x = -2; x < 48; x++)
            {
                TileAt(x, y, (x + y + 12) % 6);
                if (random.Next(5) != 0) Current[(x, y)] = random.Next(13) == 0 ? special[random.Next(special.Length)] : (float)random.NextDouble();
                if (random.Next(4) != 0) Previous[(x, y)] = random.Next(13) == 0 ? special[random.Next(special.Length)] : (float)random.NextDouble();
            }
            Compare("random missing support, negative coordinates and float bits " + scene);
        }
        Reset();
        for (int i = 0; i < 900; i++) { int x = 40 + i % 30, y = 40 + i / 30; TileAt(x, y); Current[(x, y)] = 13f; }
        Compare("populate reusable storage");
        Current.Clear();
        for (int i = 0; i < 96; i++) { int x = 39 + i * 2; TileAt(x, 50); Current[(x, 50)] = i / 95f; }
        Current[(232, 110)] = 0f; TileAt(232, 110);
        Compare("larger changed stride clears prior values and all holes");
        Previous[(50, 50)] = -0f; Current[(50, 50)] = 0.43f;
        Compare("same-tick changed strengths remain live");
        var current = Current; var previous = Previous;
        Heat.GetField("heatVisualCurrent", All).SetValue(null, previous);
        Heat.GetField("heatVisualPrevious", All).SetValue(null, current);
        Compare("swapped maps retain separate previous and current grids");
        Current.Clear(); Previous.Clear(); Compare("clear does not retain prepared values");
    }

    private static void CheckEligibilityAndOrder()
    {
        Reset();
        for (int i = 0; i < 120; i++)
        {
            int x = 20 + i % 20, y = 20 + i / 20;
            TileAt(x, y, i % 6); Current[(x, y)] = i / 119f;
            Previous[(x + 1, y)] = (119 - i) / 119f; TileAt(x + 1, y, (i + 1) % 6);
        }
        Compare("six shapes and overlapping fields");
        int index = 0;
        foreach (var key in Current.Keys)
        {
            Tile tile = GameMain.tile[key.x, key.y];
            switch (index++ % 6)
            {
                case 0: tile.HasTile = false; break;
                case 1: tile.IsActuated = true; break;
                case 2: tile.TileType = TileID.Platforms; break;
                case 3: tile.TileType = TileID.Plants; break;
                case 4: tile.IsHalfBlock = !tile.IsHalfBlock; break;
            }
        }
        Compare("live removal, actuation, platform, decorative and shape edits");
        GameMain.gameMenu = true; Compare("menu state"); GameMain.gameMenu = false;
        GameMain.dedServ = true; Compare("server state"); GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.sectionManager = new WorldSections(3, 4);
        Compare("unloaded world sections");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.sectionManager = null;
        Compare("section eligibility is reevaluated on the next preparation");
    }

    private static void CheckBoundsAndCap(bool baseline)
    {
        Reset();
        for (int i = 0; i < 32; i++)
        {
            TileAt(i, 0); Current[(i, 0)] = i / 31f;
            TileAt(480 + i, 511); Previous[(480 + i, 511)] = (31 - i) / 31f;
        }
        Compare("world edges and distant previous/current rectangles");
        if (!baseline) Check(Dense("currentHeatMaterialSamples") && Dense("previousHeatMaterialSamples"), "distant fields keep independent dense bounds");
        Current[(255, 255)] = 0.83f; TileAt(255, 255); Compare("exact 65536-slot rectangle");
        if (!baseline) Check(Dense("currentHeatMaterialSamples"), "65536 slots remain within the bounded dense view");
        Current[(256, 255)] = 0.91f; TileAt(256, 255); Compare("larger rectangle falls back");
        if (!baseline) Check(!Dense("currentHeatMaterialSamples") && Dense("previousHeatMaterialSamples"), "only the oversized current view falls back");
        Current[(int.MinValue, int.MinValue)] = 0.62f; Current[(int.MaxValue, int.MaxValue)] = 0.82f;
        Previous[(-700000, 500000)] = -0f; Compare("full integer coordinate extents cannot overflow dense allocation");
        if (!baseline)
        {
            Check(!Dense("currentHeatMaterialSamples") && !Dense("previousHeatMaterialSamples"), "both oversized fields use the original sparse path");
            foreach (string name in new[] { "currentHeatMaterialSamples", "previousHeatMaterialSamples" })
                Check(((Array)Heat.GetField(name, All).GetValue(null).GetType().GetField("values", All)
                    .GetValue(Heat.GetField(name, All).GetValue(null))).Length <= 65536, "view storage stays bounded");
        }
        Reset();
        for (int i = 0; i < 10000; i++)
        {
            int x = 30 + i % 100, y = 30 + i / 100;
            TileAt(x, y, i % 6); (i < 5000 ? Current : Previous)[(x, y)] = i / 9999f;
        }
        Compare("full 8192-material cap retains first admitted cells");
        Check(Output.Count == 8192, "material list keeps the existing cap");
    }

    private static bool Dense(string field)
    {
        object view = Heat.GetField(field, All).GetValue(null);
        return (bool)view.GetType().GetField("IsDense", All).GetValue(view);
    }

    private static void Benchmark(bool baseline, int materials, bool sparse)
    {
        Reset();
        for (int i = 0; i < 4096; i++)
        {
            int x = 40 + i % 64, y = 40 + i / 64;
            TileAt(x, y, i % 6, platform: i >= materials);
            Current[(x, y)] = 0.1f + i % 31 * 0.027f;
            Previous[(x, y)] = i % 5 == 0 ? 0f : 0.08f + i % 23 * 0.031f;
        }
        if (sparse) { Current[(450, 450)] = 0.4f; Previous[(460, 460)] = 0.3f; }
        Compare("benchmark fixture " + materials + (sparse ? " sparse" : " dense"));
        Check(Output.Count == materials, "benchmark retains its requested material count");
        for (int i = 0; i < 96; i++) prepare();
        var times = new double[384]; var batchMeans = new double[12];
        long allocated = 0;
        for (int batch = 0; batch < 12; batch++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            double total = 0;
            for (int pass = 0; pass < 32; pass++)
            {
                long start = Stopwatch.GetTimestamp(); prepare();
                double elapsed = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                times[batch * 32 + pass] = elapsed; total += elapsed;
            }
            allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            batchMeans[batch] = total / 32;
        }
        Check(allocated == 0, "warmed material preparation allocates zero bytes");
        Array.Sort(times); Array.Sort(batchMeans);
        Console.WriteLine($"{(baseline ? "BEFORE" : "AFTER")} material preparation CPU, fields={Current.Count}+{Previous.Count}, materials={materials}, sparse={sparse}: "
            + $"median={times[192]:F3} ms, p95={times[364]:F3} ms, batchMedian={batchMeans[6]:F3} ms, batchP95={batchMeans[11]:F3} ms, allocated={allocated} bytes, sha256={Fingerprint()}.");
    }

    private static string Fingerprint()
    {
        var text = new StringBuilder();
        void Number(float value) => text.Append(BitConverter.SingleToInt32Bits(value)).Append(',');
        void GridBits(Grid grid)
        {
            Number(grid.Center); Number(grid.Edges.X); Number(grid.Edges.Y); Number(grid.Edges.Z); Number(grid.Edges.W);
            Number(grid.Corners.X); Number(grid.Corners.Y); Number(grid.Corners.Z); Number(grid.Corners.W);
        }
        foreach (object cell in Output)
        {
            text.Append(Value<int>(cell, "X")).Append(',').Append(Value<int>(cell, "Y")).Append(',').Append(Value<int>(cell, "Shape")).Append(':');
            GridBits(ReadGrid(Value<object>(cell, "Previous"))); GridBits(ReadGrid(Value<object>(cell, "Current")));
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
