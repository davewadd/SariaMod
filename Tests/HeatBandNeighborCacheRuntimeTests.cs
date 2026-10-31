using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static class HeatBandNeighborCacheRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static int checks;
    private static Func<int, int, object> sample, live;
    private static Action<int, int, float> build;
    private static Func<bool> begin;
    private static Action clear, finish;
    private static object sink;
    private readonly record struct Source(int X, int Y, float Strength);
    private readonly record struct Node(int X, int Y, int SourceX, int SourceY, int StrengthBits);

    private static object Call(string name, params object[] args) => Heat.GetMethod(name, All).Invoke(null, args);
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static T State<T>(string name) => (T)Heat.GetField(name, All).GetValue(null);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: heat band neighbor cache: " + message);
        checks++;
    }

    internal static void Run()
    {
        using var saved = new TileThermalFixtureState();
        Tilemap tiles = GameMain.tile; int width = GameMain.maxTilesX, height = GameMain.maxTilesY, mode = GameMain.netMode;
        bool server = GameMain.dedServ, menu = GameMain.gameMenu;
        var sections = GameMain.sectionManager;
        bool solid = GameMain.tileSolid[TileID.Stone], top = GameMain.tileSolidTop[TileID.Stone];
        bool important = GameMain.tileFrameImportant[TileID.Stone];
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All); object tick = clock.GetValue(null);
        try
        {
            checks = 0;
            GameMain.maxTilesX = GameMain.maxTilesY = 256;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)256, (ushort)256 }, null);
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.sectionManager = null;
            GameMain.dedServ = GameMain.gameMenu = false;
            GameMain.tileSolid[TileID.Stone] = true;
            GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
            clock.SetValue(null, Convert.ChangeType(1000, clock.FieldType));
            Initialize();
            CheckReuseAndLiveBoundaries();
            CheckBounds();
            CheckFinishMutations(clock);
            CheckFailureCleanup();
            CheckWarmAllocations();
            Console.WriteLine($"Completed {checks} heat band neighbor reuse, mutation, bounds, exception and allocation checks.");
        }
        finally
        {
            clear?.Invoke();
            GameMain.tile = tiles; GameMain.maxTilesX = width; GameMain.maxTilesY = height; GameMain.netMode = mode;
            GameMain.dedServ = server; GameMain.gameMenu = menu; GameMain.sectionManager = sections;
            GameMain.tileSolid[TileID.Stone] = solid; GameMain.tileSolidTop[TileID.Stone] = top;
            GameMain.tileFrameImportant[TileID.Stone] = important; clock.SetValue(null, tick);
        }
    }

    private static void Initialize()
    {
        var x = Expression.Parameter(typeof(int));
        var y = Expression.Parameter(typeof(int));
        sample = Expression.Lambda<Func<int, int, object>>(Expression.Convert(
            Expression.Call(Heat.GetMethod("HeatBandNeighborShape", All), x, y), typeof(object)), x, y).Compile();
        live = Expression.Lambda<Func<int, int, object>>(Expression.Convert(
            Expression.Call(Heat.GetMethod("ReadHeatBandNeighborShape", All), x, y), typeof(object)), x, y).Compile();
        var strength = Expression.Parameter(typeof(float));
        Type source = Heat.GetNestedType("HeatHazardFogSource", All);
        var value = Expression.MemberInit(Expression.New(source), Expression.Bind(source.GetField("X"), x),
            Expression.Bind(source.GetField("Y"), y), Expression.Bind(source.GetField("Strength"), strength));
        build = Expression.Lambda<Action<int, int, float>>(
            Expression.Call(Heat.GetMethod("BuildHeatBandForTile", All), value), x, y, strength).Compile();
        begin = Heat.GetMethod("TryBeginHeatBandNeighborCache", All).CreateDelegate<Func<bool>>();
        clear = Heat.GetMethod("ClearHeatBandNeighborCache", All).CreateDelegate<Action>();
        finish = Heat.GetMethod("FinishHeatHazardFogSample", All).CreateDelegate<Action>();
    }

    private static void Set(int x, int y, int shape = 0, bool hot = true)
    {
        Tile tile = GameMain.tile[x, y]; tile.ClearEverything(); tile.HasTile = true; tile.TileType = TileID.Stone;
        tile.Slope = (SlopeType)(shape < 5 ? shape : 0); tile.IsHalfBlock = shape == 5;
        if (hot) Map("heatedTiles")[(x, y)] = new TileHeatData(1000, 1200, 0f, 64f) { Intensity = 1f };
        else Map("heatedTiles").Remove((x, y));
    }

    private static void Sources(params Source[] sources)
    {
        IList values = (IList)Heat.GetField("heatHazardFogSources", All).GetValue(null); values.Clear();
        Type type = Heat.GetNestedType("HeatHazardFogSource", All);
        foreach (Source source in sources)
        {
            object value = Activator.CreateInstance(type);
            type.GetField("X", All).SetValue(value, source.X); type.GetField("Y", All).SetValue(value, source.Y);
            type.GetField("Strength", All).SetValue(value, source.Strength); values.Add(value);
        }
    }

    private static void CheckReuseAndLiveBoundaries()
    {
        Sources(new Source(100, 100, 1f)); Set(99, 100); Set(101, 100, hot: false);
        Check(begin(), "a bounded source activates one-build neighbor reuse");
        object hot = sample(99, 100), cold = sample(101, 100);
        Check(ReferenceEquals(hot, live(99, 100)) && ReferenceEquals(cold, live(101, 100)),
            "initial hot and cold classification matches the original live lookup");
        // Controlled mutation inside a manually opened cache proves both
        // positive and empty results are reused. The real scope is synchronous.
        Set(99, 100, hot: false); Set(101, 100, 4);
        Check(ReferenceEquals(hot, sample(99, 100)) && ReferenceEquals(cold, sample(101, 100)),
            "repeated coordinates reuse both hot and empty results inside one build");
        clear();
        Check(ReferenceEquals(sample(99, 100), live(99, 100)) && ReferenceEquals(sample(101, 100), live(101, 100)),
            "outside a build every neighbor query immediately returns current world state");
        Check(begin(), "the next build obtains a fresh neighbor table");
        Check(!ReferenceEquals(hot, sample(99, 100)) && !ReferenceEquals(cold, sample(101, 100)),
            "the next build discards previous hot and cold classifications");
        Set(150, 150, 2);
        Check(ReferenceEquals(sample(150, 150), live(150, 150)) && ReferenceEquals(sample(-1, 100), live(-1, 100)),
            "outside-cache and outside-world coordinates retain the original lookup");
        clear();
    }

    private static void CheckBounds()
    {
        Sources(); Check(!begin(), "empty source lists decline caching");
        foreach (Source source in new[] { new Source(-1, 0, 1f), new Source(256, 0, 1f),
            new Source(0, -1, 1f), new Source(0, 256, 1f), new Source(int.MaxValue, int.MinValue, 1f) })
        {
            Sources(source); Check(!begin() && !State<bool>("heatBandNeighborActive"), "malformed sources decline caching");
        }
        Sources(new Source(0, 0, 1f), new Source(255, 255, 1f));
        Check(!begin(), "two sources cannot trigger clearing a sparse 65536-slot rectangle");
        var dense = new Source[1024];
        for (int i = 0; i < dense.Length; i++) dense[i] = new Source(i % 2 == 0 ? 0 : 126, i % 2 == 0 ? 0 : 126, 1f);
        Sources(dense);
        Check(begin() && State<int>("heatBandNeighborWidth") == 128 && State<int>("heatBandNeighborHeight") == 128,
            "a rectangle at the density budget is bounded and clipped at world edges");
        Check(((Array)Heat.GetField("heatBandNeighborShapes", All).GetValue(null)).Length <= 65536,
            "the neighbor array cannot exceed its fixed cap");
        clear();
        GameMain.maxTilesX = GameMain.maxTilesY = 1024;
        try
        {
            Sources(new Source(0, 0, 1f), new Source(1023, 1023, 1f));
            Check(!begin() && !State<bool>("heatBandNeighborActive"), "widely separated source bounds retain the uncached path");
        }
        finally { GameMain.maxTilesX = GameMain.maxTilesY = 256; }
    }

    private static Node[] Snapshot()
    {
        var result = new List<Node>();
        foreach (DictionaryEntry entry in Map("heatBandCurrent"))
        {
            var key = ((int x, int y))entry.Key;
            result.Add(new Node(key.x, key.y, Field<int>(entry.Value, "SourceX"), Field<int>(entry.Value, "SourceY"),
                BitConverter.SingleToInt32Bits(Field<float>(entry.Value, "Strength"))));
        }
        return result.ToArray();
    }

    private static void CompareFinish(Source[] sources, string message)
    {
        clear(); Map("heatBandCurrent").Clear();
        foreach (Source source in sources) build(source.X, source.Y, source.Strength);
        Node[] expected = Snapshot();
        Map("heatBandCurrent").Clear(); Sources(sources); finish();
        Check(Snapshot().SequenceEqual(expected), message + ": exact weights, support order and source ownership");
        Check(!State<bool>("heatBandNeighborActive"), message + ": cache scope ends before drawing");
    }

    private static void CheckFinishMutations(FieldInfo clock)
    {
        var sources = new[] { new Source(100, 100, 0.85f), new Source(101, 100, 0.7f),
            new Source(100, 101, 0.95f), new Source(100, 100, 0.85f) };
        Set(100, 100); Set(101, 100, 1); Set(100, 101, 5); Set(100, 99); Set(99, 100);
        CompareFinish(sources, "repeated and adjacent sources");
        Set(100, 99, hot: false); CompareFinish(sources, "cooling between builds");
        Set(100, 99, 3); CompareFinish(sources, "reheating with a new slope between builds");
        Tile tile = GameMain.tile[100, 99]; tile.IsActuated = true;
        CompareFinish(sources, "actuation between builds"); tile.IsActuated = false;
        GameMain.sectionManager = new WorldSections(2, 2);
        CompareFinish(sources, "unloaded sections between builds"); GameMain.sectionManager = null;
        clock.SetValue(null, Convert.ChangeType(5000, clock.FieldType));
        CompareFinish(sources, "expired heat between builds");
        clock.SetValue(null, Convert.ChangeType(1000, clock.FieldType));
    }

    private static void CheckFailureCleanup()
    {
        Sources(new Source(100, 100, 1f)); Set(100, 100); Set(100, 99);
        Map("heatBandCurrent").Clear();
        bool[] solid = GameMain.tileSolid;
        bool failed = false;
        try
        {
            // Force an ordinary classification failure after Finish opens its
            // cache, then restore the engine table before any other work.
            GameMain.tileSolid = null;
            try { finish(); }
            catch (NullReferenceException) { failed = true; }
        }
        finally { GameMain.tileSolid = solid; }
        Check(failed && !State<bool>("heatBandNeighborActive"), "a failed build cannot leave neighbor reuse active");
    }

    private static void CheckWarmAllocations()
    {
        var sources = new List<Source>();
        var queries = new List<(int x, int y)>();
        for (int y = 30; y < 38; y++)
        for (int x = 30; x < 62; x++)
        {
            Set(x, y, (x + y) % 6, hot: (x + y) % 5 != 0);
            sources.Add(new Source(x, y, 0.8f));
            queries.Add((x, y - 1)); queries.Add((x, y + 1)); queries.Add((x - 1, y)); queries.Add((x + 1, y));
        }
        Sources(sources.ToArray());
        (int x, int y)[] points = queries.ToArray();
        for (int warmup = 0; warmup < 8; warmup++)
        { begin(); foreach (var point in points) sink = sample(point.x, point.y); clear(); }
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int pass = 0; pass < 64; pass++)
        { begin(); foreach (var point in points) sink = sample(point.x, point.y); clear(); }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(allocated == 0, "warmed neighbor classification allocates zero bytes across fresh build scopes");
    }
}
