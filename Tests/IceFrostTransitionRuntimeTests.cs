using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Uses the initialized, disposable engine fixture. Main wires/runs these; no GPU calls.
internal static class IceFrostTransitionRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const float Epsilon = 0.000002f;
    private static int passed;
    private static readonly Type Manager = typeof(TileGlowManager), Material = Manager.Assembly.GetType("SariaMod.TileGlow.IceFrostMaterial");
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
    private static readonly Dictionary<(int x, int y), TileGlowData> Tiles = (Dictionary<(int, int), TileGlowData>)Manager.GetField("glowingTiles", Hidden).GetValue(null);
    private static T Get<T>(object value, string name) => (T)(value.GetType().GetField(name, Hidden) ?? throw new MissingFieldException(value.GetType().FullName, name)).GetValue(value);
    private static Dictionary<(int x, int y), object> Cache() => ((IEnumerable)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null)).Cast<object>().ToDictionary(t => (Get<int>(t, "X"), Get<int>(t, "Y")));
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Sample(int tick)
    {
        Tick(tick); Manager.GetField("nextDiagnosticTick", Hidden).SetValue(null, int.MaxValue);
        Manager.GetMethod("UpdateGlowingTiles", Hidden).Invoke(new TileGlowManager(), null); // Force even at the admission tick.
    }
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: frost transition: " + message);
        passed++;
        Console.WriteLine("PASS: frost transition: " + message);
    }
    private static void Put(int x, int y, ushort type = TileID.Stone)
    {
        Tile tile = Main.tile[x, y]; tile.ClearEverything(); tile.HasTile = true; tile.TileType = type;
    }
    private static void Apply(int x, int y, float distance = 0) => TileGlowManager.ApplyGlowToTile(x, y, distance, 64);
    private static void Reset()
    {
        TileGlowManager.ClearAllGlows(); Tick(6000);
        for (int x = 96; x <= 105; x++) for (int y = 96; y <= 105; y++) { Tile tile = Main.tile[x, y]; tile.ClearEverything(); }
    }
    private static void Settle()
    {
        Reset(); Put(100, 100); Apply(100, 100);
        for (int tick = 6000; tick <= 6120; tick += 6) Sample(tick);
    }
    private static void Bury() { for (int x = 97; x <= 103; x++) for (int y = 97; y <= 103; y++) Put(x, y); }
    private static float At(object grid, int x, int y) => (float)grid.GetType().GetMethod("At", new[] { typeof(int), typeof(int) }).Invoke(grid, new object[] { x, y });
    private static bool Same(object a, object b) => Enumerable.Range(0, 9).All(i => Math.Abs(At(a, i % 3, i / 3) - At(b, i % 3, i / 3)) <= Epsilon);
    private static float Display(object tile, int x, int y, float blend) => MathHelper.Lerp(At(Get<object>(tile, "PreviousMaterial"), x, y), At(Get<object>(tile, "CurrentMaterial"), x, y), blend);
    private static float Target(Dictionary<(int, int), object> cache, int x, int y) => cache.TryGetValue((x, y), out object tile) && Get<int>(tile, "MaterialShape") >= 0
        ? (float)Material.GetMethod("Opacity", Hidden).Invoke(null, new object[] { Get<Vector4>(tile, "Current").W, Get<float>(tile, "CurrentCrest") }) : 0f;
    private static void Verify(Dictionary<(int x, int y), object> cache, int tick, Dictionary<(int x, int y), object> previous = null)
    {
        foreach (var entry in cache)
        {
            var p = entry.Key; object tile = entry.Value, grid = Get<object>(tile, "CurrentMaterial");
            bool correct = true;
            for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++)
            {
                float expected = Target(cache, p.x, p.y);
                for (int dx = x == 0 ? -1 : 0; dx <= (x == 2 ? 1 : 0); dx++)
                for (int dy = y == 0 ? -1 : 0; dy <= (y == 2 ? 1 : 0); dy++) expected = Math.Min(expected, Target(cache, p.x + dx, p.y + dy));
                correct &= float.IsFinite(At(grid, x, y)) && Math.Abs(At(grid, x, y) - expected) <= Epsilon;
            }
            Assert(correct, $"tick={tick} tile={p}: center opacity, two-cell edges and four-cell corners");
            if (Get<int>(tile, "MaterialShape") >= 0 && previous != null && previous.TryGetValue(p, out object old))
                Assert(Same(Get<object>(tile, "PreviousMaterial"), Get<object>(old, "CurrentMaterial")), $"tick={tick} tile={p}: previous grid is saved display target");
        }
        bool seams = true;
        for (int frame = 0; frame <= 6; frame++)
        {
            Tick(tick + frame); float blend = (float)Manager.GetProperty("VisualFrameBlend", Hidden).GetValue(null);
            seams &= Math.Abs(blend - frame / 6f) <= Epsilon;
            foreach (var entry in cache.Where(e => Get<int>(e.Value, "MaterialShape") >= 0))
            for (int vertex = 0; vertex < 3; vertex++)
            {
                if (cache.TryGetValue((entry.Key.x + 1, entry.Key.y), out object right) && Get<int>(right, "MaterialShape") >= 0)
                    seams &= Math.Abs(Display(entry.Value, 2, vertex, blend) - Display(right, 0, vertex, blend)) <= Epsilon;
                if (cache.TryGetValue((entry.Key.x, entry.Key.y + 1), out object below) && Get<int>(below, "MaterialShape") >= 0)
                    seams &= Math.Abs(Display(entry.Value, vertex, 2, blend) - Display(below, vertex, 0, blend)) <= Epsilon;
            }
        }
        Assert(seams, $"tick={tick}: shared edges and meeting corners agree throughout all six interpolation ticks");
    }
    public static void RunBaseline() => Fixture(() =>
    {
        Settle(); object before = Cache()[(100, 100)]; Put(101, 100); Apply(101, 100); Sample(6120);
        var after = Cache();
        float Feather(object tile)
        {
            Rectangle source = Get<Rectangle>(tile, "MaterialSource");
            int edges = (source.Y / 18 * 32 + source.X / 18) / (6 * 16);
            return (float)Material.GetMethod("Feather", Hidden).Invoke(null, new object[] { 15, 8, edges });
        }
        float oldEdge = Feather(before), newEdge = Feather(after[(100, 100)]), neighbor = Get<Vector4>(after[(101, 100)], "Current").W;
        Console.WriteLine($"Baseline: source {Get<Rectangle>(before, "MaterialSource")} -> {Get<Rectangle>(after[(100, 100)], "MaterialSource")}; edge={oldEdge:F6}->{newEdge:F6}, neighborCurrent.W={neighbor:F6}.");
        Assert(Math.Abs(oldEdge - 0.04296875f) < Epsilon && newEdge == 1f && neighbor == 0f, "Attempt 8 zero-strength admission reproduces binary edge jump");
        Bury(); Sample(6150); object buried = Cache()[(100, 100)];
        Console.WriteLine($"Baseline burial: depth={Get<int>(buried, "Depth")}, shape={Get<int>(buried, "MaterialShape")}, Current.W={Get<Vector4>(buried, "Current").W:F6}.");
        Assert(Get<int>(buried, "Depth") == 3 && Get<int>(buried, "MaterialShape") == -1 && Get<Vector4>(buried, "Current").W > 0, "Attempt 8 burial suppresses still-visible retiring material");
    });
    public static void Run() => Fixture(() =>
    {
        Type draw = Manager.GetNestedType("FrostDrawTile", Hidden), gridType = draw.GetField("CurrentMaterial", Hidden)?.FieldType;
        Assert(gridType != null && gridType == Material.GetNestedType("Grid", Hidden) && draw.GetField("PreviousMaterial", Hidden)?.FieldType == gridType, "Attempt 9 material grid API is available");
        object contract = Activator.CreateInstance(gridType);
        gridType.GetField("Center").SetValue(contract, 0.5f); gridType.GetField("Edges").SetValue(contract, new Vector4(0.1f, 0.2f, 0.3f, 0.4f));
        gridType.GetField("Corners").SetValue(contract, new Vector4(0.6f, 0.7f, 0.8f, 0.9f));
        float[] values = { 0.6f, 0.3f, 0.7f, 0.1f, 0.5f, 0.2f, 0.8f, 0.4f, 0.9f };
        Assert(values.Select((v, i) => At(contract, i % 3, i / 3) == v).All(v => v), "public Grid.At maps LRTopBottom edges and TLTRBLBR corners");
        VerifyCacheReentry();
        VerifyCapReentry();
        Settle(); var old = Cache(); Put(101, 100); Apply(101, 100); Sample(6120); var admitted = Cache();
        Assert(Get<Vector4>(admitted[(101, 100)], "Current").W == 0 && Same(Get<object>(old[(100, 100)], "CurrentMaterial"), Get<object>(admitted[(100, 100)], "CurrentMaterial")), "zero-strength neighbor admission preserves existing material coverage");
        Put(100, 101); Apply(100, 101, 16); Put(101, 101); Apply(101, 101, 32); Sample(6120); old = Cache();
        for (int tick = 6126; tick <= 6150; tick += 6) { Sample(tick); var next = Cache(); Verify(next, tick, old); old = next; }
        Tick(6153); object state = Get<object>(Tiles[(100, 100)], "MaterialDrawState"); int savedTick = Get<int>(Tiles[(100, 100)], "MaterialDrawTick");
        float displayed = Display(old[(100, 100)], 2, 1, 0.5f); Apply(100, 100, 48); Apply(100, 100, 48);
        Assert(Same(state, Get<object>(Tiles[(100, 100)], "MaterialDrawState")) && savedTick == Get<int>(Tiles[(100, 100)], "MaterialDrawTick")
            && displayed == Display(Cache()[(100, 100)], 2, 1, 0.5f), "duplicate recharge between samples preserves material state, timestamp and displayed edge");
        Sample(6156); var recharged = Cache(); Verify(recharged, 6156, old);
        Tile destroyed = Main.tile[101, 101]; destroyed.ClearEverything(); Sample(6162); var removed = Cache();
        Assert(!removed.ContainsKey((101, 101)) && !Tiles.ContainsKey((101, 101)), "destroyed terrain has no cached overlay"); Verify(removed, 6162, recharged);
        Put(100, 101, TileID.Tables); Sample(6168); var excluded = Cache();
        Assert(Get<int>(excluded[(100, 101)], "MaterialShape") == -1, "excluded replacement has no drawable overlay"); Verify(excluded, 6168, removed);
        Put(100, 101); Sample(6174); var restored = Cache();
        Console.WriteLine($"Diagnostic: restored material top edge previous={Display(restored[(100, 101)], 1, 0, 0):F6}, adjacent previous={Display(restored[(100, 100)], 1, 2, 0):F6}.");
        Verify(restored, 6174, excluded);
        Settle(); Bury(); old = Cache(); bool sawFade = false, retired = false;
        for (int tick = 6126; tick <= 6240; tick += 6)
        {
            TileGlowData predicted = Tiles[(100, 100)]; float retiring = predicted.AdvanceVisual(tick, 3).W;
            Sample(tick); var next = Cache();
            if (!next.TryGetValue((100, 100), out object tile)) { Assert(sawFade && retiring < 1f / 255f && !Tiles.ContainsKey((100, 100)), $"burial retires only near zero, W={retiring:F6}"); retired = true; break; }
            if (Get<int>(tile, "Depth") == 3)
            {
                float strength = Get<Vector4>(tile, "Current").W;
                Assert(Get<int>(tile, "MaterialShape") == 0 && strength > 0 && strength < Get<Vector4>(old[(100, 100)], "Current").W, $"depth 3 keeps valid solid shape during fade, tick={tick}, W={strength:F6}"); sawFade = true;
            }
            Verify(next, tick, old); old = next;
        }
        Assert(retired, "burial fade completes within the bounded fixture");
    });
    private static void VerifyCacheReentry()
    {
        Settle(); Put(101, 100); Apply(101, 100);
        for (int tick = 6126; tick <= 6180; tick += 6) Sample(tick);
        Main.screenPosition = new Vector2(1744, 1200); Sample(6186); var culled = Cache();
        Assert(!culled.ContainsKey((100, 100)) && culled.ContainsKey((101, 100)), "viewport culls one material cell but retains its neighbor");
        Main.screenPosition = new Vector2(1200); Sample(6192); var returned = Cache();
        Console.WriteLine($"Diagnostic: viewport re-entry previous edge={Display(returned[(100, 100)], 2, 1, 0):F6}, adjacent previous={Display(returned[(101, 100)], 0, 1, 0):F6}.");
        Verify(returned, 6192, culled);
    }
    private static void VerifyCapReentry()
    {
        int width = Main.screenWidth, height = Main.screenHeight; Vector2 position = Main.screenPosition;
        var fillers = Enumerable.Range(0, 2047).Select(i => (x: 10 + i % 64, y: 10 + i / 64)).ToArray();
        try
        {
            Reset(); Main.screenPosition = Vector2.Zero; Main.screenWidth = Main.screenHeight = 4096;
            Put(100, 100); Apply(100, 100); Put(101, 100); Apply(101, 100);
            foreach (var p in fillers) { Put(p.x, p.y); Tile tile = Main.tile[p.x, p.y]; tile.IsHalfBlock = true; Apply(p.x, p.y); }
            for (int tick = 6000; tick <= 6120; tick += 6) Sample(tick);
            var snapshot = Tiles.ToArray(); Tiles.Clear();
            foreach (var entry in snapshot.Where(e => e.Key != (100, 100))) Tiles.Add(entry.Key, entry.Value);
            Tiles.Add((100, 100), snapshot.Single(e => e.Key == (100, 100)).Value);
            Sample(6126); var culled = Cache();
            Assert(culled.Count == 2048 && !culled.ContainsKey((100, 100)) && culled.ContainsKey((101, 100)), "visible cap omits one previously displayed cell but keeps its neighbor");
            snapshot = Tiles.ToArray(); Tiles.Clear();
            Tiles.Add((100, 100), snapshot.Single(e => e.Key == (100, 100)).Value);
            foreach (var entry in snapshot.Where(e => e.Key != (100, 100))) Tiles.Add(entry.Key, entry.Value);
            Sample(6132); var returned = Cache().Where(e => e.Key == (100, 100) || e.Key == (101, 100)).ToDictionary(e => e.Key, e => e.Value);
            Console.WriteLine($"Diagnostic: cap re-entry previous edge={Display(returned[(100, 100)], 2, 1, 0):F6}, adjacent previous={Display(returned[(101, 100)], 0, 1, 0):F6}.");
            Verify(returned, 6132, culled);
        }
        finally
        {
            foreach (var p in fillers) { Tile tile = Main.tile[p.x, p.y]; tile.ClearEverything(); }
            Reset(); Main.screenWidth = width; Main.screenHeight = height; Main.screenPosition = position;
        }
    }
    private static void Fixture(Action test)
    {
        passed = 0;
        bool server = Main.dedServ, menu = Main.gameMenu; int mode = Main.netMode, width = Main.screenWidth, height = Main.screenHeight;
        var position = Main.screenPosition; var view = Main.GameViewMatrix; object tick = Clock.GetValue(null);
        ushort[] types = { TileID.Stone, TileID.Tables };
        bool[][] flags = types.Select(t => new[] { Main.tileSolid[t], Main.tileSolidTop[t], Main.tileFrameImportant[t], TileID.Sets.NotReallySolid[t] }).ToArray();
        try
        {
            Main.dedServ = Main.gameMenu = false; Main.netMode = NetmodeID.SinglePlayer;
            Main.screenPosition = new Vector2(1200, 1200); Main.screenWidth = 1280; Main.screenHeight = 720;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            foreach (ushort t in types) { Main.tileSolid[t] = t == TileID.Stone; Main.tileSolidTop[t] = t == TileID.Tables; Main.tileFrameImportant[t] = t == TileID.Tables; TileID.Sets.NotReallySolid[t] = false; }
            test();
        }
        finally
        {
            Reset();
            for (int i = 0; i < types.Length; i++) { ushort t = types[i]; Main.tileSolid[t] = flags[i][0]; Main.tileSolidTop[t] = flags[i][1]; Main.tileFrameImportant[t] = flags[i][2]; TileID.Sets.NotReallySolid[t] = flags[i][3]; }
            Main.dedServ = server; Main.gameMenu = menu; Main.netMode = mode; Main.screenWidth = width; Main.screenHeight = height;
            Main.screenPosition = position; Main.GameViewMatrix = view; Clock.SetValue(null, tick);
        }
        Console.WriteLine($"Completed {passed} frost transition checks (no GPU rendering).");
    }
}
