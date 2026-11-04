using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Run in the existing initialized engine fixture. Cache integration only, no GPU or particle updates.
internal static class IceFrostCoatingIntegrationTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly MethodInfo Update = Manager.GetMethod("UpdateGlowingTiles", Hidden);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
    private static readonly Func<int, int, int, Rectangle> Source = Manager.Assembly
        .GetType("SariaMod.TileGlow.IceFrostMaterial").GetMethod("Source", Hidden)
        .CreateDelegate<Func<int, int, int, Rectangle>>();
    private static IList Visible => (IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null);
    private static T Field<T>(object tile, string name) => (T)tile.GetType().GetField(name, Hidden).GetValue(tile);
    private static Dictionary<Point, object> Cache() => Visible.Cast<object>().ToDictionary(
        tile => new Point(Field<int>(tile, "X"), Field<int>(tile, "Y")));
    private static int passed;
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: frost cache: " + message);
        passed++; Console.WriteLine("PASS: frost cache: " + message);
    }
    private static void Sample(TileGlowManager manager, uint tick)
    {
        Clock.SetValue(null, tick);
        Manager.GetField("nextDiagnosticTick", Hidden).SetValue(null, int.MaxValue);
        Update.Invoke(manager, null);
    }
    private static Tile Put(int x, int y, ushort type = TileID.Stone, int shape = 0)
    {
        Tile tile = Main.tile[x, y]; tile.ClearEverything();
        tile.HasTile = true; tile.TileType = type;
        tile.Slope = (SlopeType)(shape == 5 ? 0 : shape); tile.IsHalfBlock = shape == 5;
        return tile;
    }
    private static void Apply(int x, int y) => TileGlowManager.ApplyGlowToTile(x, y, 0, 64);
    private static void Reset()
    {
        TileGlowManager.ClearAllGlows(); Clock.SetValue(null, 6000u);
        for (int x = 88; x <= 164; x++)
        for (int y = 88; y <= 164; y++) { Tile tile = Main.tile[x, y]; tile.ClearEverything(); }
    }

    public static void Run()
    {
        passed = 0;
        bool server = Main.dedServ, menu = Main.gameMenu;
        int mode = Main.netMode, width = Main.screenWidth, height = Main.screenHeight;
        var position = Main.screenPosition; var view = Main.GameViewMatrix; object tick = Clock.GetValue(null);
        ushort[] types = { TileID.Stone, TileID.MinecartTrack, TileID.Platforms, TileID.Tables, TileID.ClosedDoor };
        bool[][] flags = types.Select(t => new[] { Main.tileSolid[t], Main.tileSolidTop[t],
            Main.tileFrameImportant[t], TileID.Sets.NotReallySolid[t] }).ToArray();
        var manager = new TileGlowManager();
        try
        {
            Main.dedServ = Main.gameMenu = false; Main.netMode = NetmodeID.SinglePlayer;
            Main.screenPosition = new Vector2(1200, 1200); Main.screenWidth = 1280; Main.screenHeight = 720;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            foreach (ushort t in types)
            {
                Main.tileSolid[t] = t == TileID.Stone || t == TileID.Platforms || t == TileID.ClosedDoor;
                Main.tileSolidTop[t] = t == TileID.Platforms || t == TileID.Tables;
                Main.tileFrameImportant[t] = t != TileID.Stone;
                TileID.Sets.NotReallySolid[t] = t == TileID.MinecartTrack;
            }
            Reset();
            for (int x = 96; x <= 112; x++) for (int y = 100; y <= 110; y++) Put(x, y);
            for (int x = 99; x <= 105; x++) for (int y = 100; y <= 103; y++) Apply(x, y);
            string[] untouched = { "NativeTintCount", "frostAccentSpawns", "oldSnowSpawns", "oldColdSpawns",
                "tileSnowSpawns", "nextShimmerTick", "nextFrostAccentTick", "nextTileSnowTick", "nextColdWispTick" };
            foreach (string name in untouched) Manager.GetField(name, Hidden).SetValue(null, 17);
            FieldInfo[] dustFields = typeof(Dust).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Dust[] dust = (Dust[])Main.dust.Clone();
            object[][] dustState = dust.Select(d => d == null ? null : dustFields.Select(f => f.GetValue(d)).ToArray()).ToArray();
            Sample(manager, 6060); var ground = Cache();
            int directGround = ground.Values.Count(t => !Field<bool>(t, "Fringe"));
            Console.WriteLine($"Diagnostic: material ground direct={directGround}, fringe={ground.Count - directGround}.");
            Assert(directGround == 21 && TileGlowManager.GetGlowingTileCount() == 21
                && ground.All(e => e.Key.Y < 103),
                "ground admits exactly three layers; the display-only fringe also rejects the fourth");
            foreach (var entry in ground)
            {
                Point p = entry.Key;
                Assert(Field<int>(entry.Value, "Depth") == p.Y - 100 && Field<int>(entry.Value, "MaterialShape") == 0
                    && Field<Rectangle>(entry.Value, "MaterialSource") == Source(p.X, p.Y, 0),
                    $"ground {p}: cached full-block source keeps its world phase");
            }
            Assert(untouched.All(name => (int)Manager.GetField(name, Hidden).GetValue(null) == 17)
                && dust.Select((d, i) => ReferenceEquals(Main.dust[i], d)
                    && (d == null || dustFields.Select(f => f.GetValue(d)).SequenceEqual(dustState[i]))).All(v => v),
                "cache construction preserves native tint accounting, particle schedules and existing dust fields");
            Assert(Field<Rectangle>(ground[new Point(100, 101)], "MaterialSource") == Field<Rectangle>(ground[new Point(104, 101)], "MaterialSource")
                && Field<Rectangle>(ground[new Point(100, 101)], "MaterialSource") != Field<Rectangle>(ground[new Point(101, 101)], "MaterialSource"),
                "adjacent cells advance world phase and four-tile offsets repeat it");
            Main.screenPosition = new Vector2(-4096); Sample(manager, 6066);
            Assert(Visible.Count == 0 && TileGlowManager.GetGlowingTileCount() == 21, "camera departure clears visible material and retains active ground");
            Main.screenPosition = new Vector2(1207, 1205); Sample(manager, 6072); var returned = Cache();
            Assert(returned.Count == ground.Count && ground.All(e => returned.ContainsKey(e.Key)
                && Field<Rectangle>(returned[e.Key], "MaterialSource") == Field<Rectangle>(e.Value, "MaterialSource")),
                "camera return and sub-tile camera movement preserve world material sources");

            Reset();
            for (int i = 0; i < 10; i++) { Put(120 + i, 100, i < 6 ? TileID.Stone : types[i - 5], i < 6 ? i : 0); Apply(120 + i, 100); }
            Sample(manager, 6060); var shapes = Cache();
            Assert(shapes.Count == 10, "terrain and excluded native objects remain in the shared visible cache");
            for (int i = 0; i < 10; i++)
            {
                object entry = shapes[new Point(120 + i, 100)]; int shape = i < 6 ? i : -1;
                Assert(Field<int>(entry, "MaterialShape") == shape && Field<Rectangle>(entry, "MaterialSource")
                    == (shape < 0 ? default(Rectangle) : Source(120 + i, 100, shape)),
                    $"shape fixture {i}: material={shape}, excluded objects get no source");
            }
            Reset();
            int former = (int)Manager.GetField("FormerMaximumVisibleTiles", Hidden).GetRawConstantValue();
            Assert(former == 2048, "the former 2048-entry visible budget is kept as a note");
            for (int i = 0; i <= former; i++) { int x = 90 + i % 64, y = 90 + i / 64; Put(x, y, TileID.Stone, 5); Apply(x, y); }
            Sample(manager, 6060);
            var direct = Visible.Cast<object>().Where(t => !Field<bool>(t, "Fringe")).ToList();
            Assert(TileGlowManager.GetGlowingTileCount() == former + 1 && direct.Count == former + 1
                && direct.All(t => Field<int>(t, "MaterialShape") == 5 && Field<Rectangle>(t, "MaterialSource").Width == 16),
                "eligible terrain past the former visible budget is still drawn");
            foreach (Action clear in new Action[] { TileGlowManager.ClearAllGlows, manager.OnWorldLoad, manager.OnWorldUnload })
            {
                clear(); Assert(Visible.Count == 0 && TileGlowManager.GetGlowingTileCount() == 0, clear.Method.Name + " clears material and active state");
                Apply(90, 90); Sample(manager, 6072);
                Assert(Visible.Cast<object>().Count(t => !Field<bool>(t, "Fringe")) == 1 && Visible.Count <= 5,
                    "material cache repopulates one direct tile and at most its one-ring fringe after " + clear.Method.Name);
            }
            TileGlowManager.ClearAllGlows(); Main.dedServ = true; Main.netMode = NetmodeID.Server;
            Apply(90, 90); Clock.SetValue(null, 6080u); manager.PreUpdatePlayers();
            Console.WriteLine($"Diagnostic: server coating route=PreUpdatePlayers, mode={Main.netMode}, "
                + $"dedServ={Main.dedServ}, active={TileGlowManager.GetGlowingTileCount()}, visible={Visible.Count}.");
            Assert(Visible.Count == 0 && TileGlowManager.GetGlowingTileCount() == 1,
                "dedicated server retains the current frost entry without building material samples");
            Console.WriteLine($"Completed {passed} frost coating cache integration checks (no GPU rendering).");
        }
        finally
        {
            TileGlowManager.ClearAllGlows();
            for (int i = 0; i < types.Length; i++)
            {
                ushort t = types[i]; Main.tileSolid[t] = flags[i][0]; Main.tileSolidTop[t] = flags[i][1];
                Main.tileFrameImportant[t] = flags[i][2]; TileID.Sets.NotReallySolid[t] = flags[i][3];
            }
            Main.dedServ = server; Main.gameMenu = menu; Main.netMode = mode;
            Main.screenWidth = width; Main.screenHeight = height; Main.screenPosition = position;
            Main.GameViewMatrix = view; Clock.SetValue(null, tick);
        }
    }
}
