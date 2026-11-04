using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Actual compiled cache/eligibility and producer wiring, no whole player/Saria AI
// or GPU simulation. Existing breath dust emission settings are unchanged.
internal static class IceFrostBreathRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly Func<Vector2, bool> Near = Manager.GetMethod("HasNearbyFrost", All).CreateDelegate<Func<Vector2, bool>>();
    private static readonly Func<Player, bool> Breath = Manager.GetMethod("HasFrostBreath", All).CreateDelegate<Func<Player, bool>>();
    private static readonly Action<int, int, float> Cache = Manager.GetMethod("CacheBreathSource", All).CreateDelegate<Action<int, int, float>>();
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static readonly MethodInfo Update = Manager.GetMethod("UpdateGlowingTiles", All);
    private static readonly TileGlowManager Instance = new();
    private static int passed;
    private static int Sources => ((IList)Manager.GetField("breathSources", All).GetValue(null)).Count;
    private static float Nearby => (float)Manager.GetProperty("NearbyFrost", All).GetValue(null);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Sample(int tick) { Tick(tick); Update.Invoke(Instance, null); }
    private static void Assert(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: frost breath: {label}; sources={Sources}, nearby={Nearby}, tick={Main.GameUpdateCount}");
        passed++;
        Console.WriteLine("PASS: frost breath: " + label);
    }
    private static Vector2 Point(int x, int y) => new(x * 16f + 8f, y * 16f + 8f);
    private static void Put(int x, int y, int duration = 1500)
    {
        Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Tables;
        TileGlowManager.ApplyGlowToTile(x, y, 0f, 400f, duration);
    }
    private static void Reset()
    {
        TileGlowManager.ClearAllGlows(); Main.dedServ = Main.gameMenu = false;
        Main.screenPosition = Vector2.Zero; Main.screenWidth = Main.screenHeight = 4096;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.myPlayer = 0;
        Main.player[0] = new Player { active = true, whoAmI = 0, width = 20, height = 42 };
        Main.player[0].Center = Point(100, 100);
        Main.tileSolid[TileID.Tables] = Main.tileSolidTop[TileID.Tables] = false;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++) { Tile tile = Main.tile[x, y]; tile.ClearEverything(); }
        Tick(1000);
    }

    private static void BucketChecks()
    {
        Reset(); Cache(100, 100, 0f);
        Assert(Sources == 0 && !Near(Point(100, 100)), "zero-strength samples do not enable breath");
        Cache(100, 100, 0.01f);
        Vector2 center = Point(100, 100);
        Assert(Sources == 1 && Near(center), "source index zero is valid, with no extra intensity threshold");
        foreach (Vector2 offset in new[] { new Vector2(239, 0), new Vector2(-239, 0), new Vector2(0, 239),
            new Vector2(0, -239), new Vector2(169, 169), new Vector2(-169, -169), new Vector2(169, -169) })
            Assert(Near(center + offset), "nearby query crosses bucket boundaries at " + offset);
        foreach (Vector2 offset in new[] { new Vector2(240, 0), new Vector2(-240, 0), new Vector2(0, 240),
            new Vector2(0, -240), new Vector2(170, 170), new Vector2(500, 0) })
            Assert(!Near(center + offset), "strict circular range excludes " + offset);
        Assert(!Near(new Vector2(float.NaN, 1)) && !Near(new Vector2(float.PositiveInfinity, 1)), "nonfinite positions are rejected");

        Reset(); var points = new List<Vector2>();
        foreach (var key in new[] { (15, 15), (16, 16), (17, 16), (31, 31), (32, 32), (100, 100) })
        { Cache(key.Item1, key.Item2, 1f); points.Add(Point(key.Item1, key.Item2)); }
        bool matches = true;
        for (int x = -32; x < 1900; x += 17)
        for (int y = -32; y < 1900; y += 29)
        {
            Vector2 query = new(x, y);
            bool expected = points.Any(p => Vector2.DistanceSquared(p, query) < 240f * 240f);
            matches &= Near(query) == expected;
        }
        Assert(matches, "buckets and linked entries match brute-force circular proximity across thousands of positions");
        for (int i = 0; i < 8500; i++) Cache(100, 100, 1f);
        Assert(Sources == 8506, "cached sources keep every visible tile past the former 8192 active cap");
        for (int i = 0; i < 100; i++) Near(center);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) Near(center);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert(allocated == 0, "repeated nearby queries allocate no objects");
        Console.WriteLine($"Frost breath diagnostic: queryAllocations={allocated}B/10000 calls, boundedSources={Sources}.");
    }

    private static void VignetteAndEntities()
    {
        Reset(); Put(100, 100); Sample(1000);
        Assert(Nearby == 0f && !Breath(Main.LocalPlayer) && Sources == 0, "new zero-strength frost does not precede vignette eligibility");
        int tick = 1006;
        foreach (Vector2 offset in new[] { Vector2.Zero, new Vector2(239, 0), new Vector2(240, 0),
            new Vector2(169, 169), new Vector2(170, 170), new Vector2(-239, 0) })
        {
            Main.LocalPlayer.Center = Point(100, 100) + offset; Sample(tick); tick += 6;
            Assert(Breath(Main.LocalPlayer) == (Nearby > 0f) && Near(Main.LocalPlayer.Center) == (Nearby > 0f),
                "player breath and positional query agree with actual vignette at " + offset);
        }
        var remote = new Player { whoAmI = 1, active = true, width = 20, height = 42 };
        Main.LocalPlayer.Center = Point(180, 180); remote.Center = Point(100, 100); Sample(tick); tick += 6;
        Assert(!Breath(Main.LocalPlayer) && Breath(remote) && Near(remote.Center), "remote players and Saria-position queries do not inherit a distant owner's state");
        remote.Center = Point(180, 180); Main.LocalPlayer.Center = Point(100, 100); Sample(tick); tick += 6;
        Assert(Breath(Main.LocalPlayer) && !Breath(remote) && !Near(remote.Center), "nearby owner does not give distant entities frost breath");
        remote.Center = Point(100, 100); remote.dead = true;
        Assert(!Breath(remote), "dead players cannot gain new frost breath");
        remote.dead = false; remote.active = false;
        Assert(!Breath(remote) && !Breath(null), "inactive and missing players are excluded");
        Main.LocalPlayer.dead = true; Sample(tick); tick += 6;
        Assert(!Breath(Main.LocalPlayer) && Near(Point(100, 100)), "Saria's area remains available independently of the local player's living state");
        Main.dedServ = true;
        Assert(!Near(Point(100, 100)) && !Breath(remote), "server cannot enable cosmetic breath");
        Main.dedServ = false; Main.gameMenu = true;
        Assert(!Near(Point(100, 100)) && !Breath(remote), "menu cannot reuse old area state");
        Main.gameMenu = false;
        Tile destroyed = Main.tile[100, 100]; destroyed.HasTile = false; Sample(tick);
        Assert(Sources == 0 && !Near(Point(100, 100)), "removing the final source clears breath eligibility at the next cache sample");
        Reset(); Put(100, 100, 12); Sample(1006); Sample(1018);
        Assert(Sources == 0 && !Breath(Main.LocalPlayer), "expired frost stops area breath with the vignette source");
        Reset(); Put(100, 100); Sample(1012); Main.screenPosition = new Vector2(20000); Sample(1018);
        Assert(Sources == 0, "camera cache rebuild drops offscreen sources");
        Reset(); Put(100, 100); Sample(1012); Instance.OnWorldUnload();
        Assert(Sources == 0 && !Near(Point(100, 100)) && !Breath(Main.LocalPlayer), "world unload clears both proximity representations");
    }

    private static void VisibleCapAndWiring()
    {
        Reset();
        for (int i = 0; i < 2048; i++) Put(20 + i % 64, 20 + i / 64);
        Put(200, 200); Main.LocalPlayer.Center = Point(200, 200); Sample(1012);
        IDictionary indices = (IDictionary)Manager.GetField("visibleTileIndices", All).GetValue(null);
        Assert(indices.Contains((200, 200)) && Sources == 2049 && Nearby > 0f && Near(Point(200, 200))
            && Breath(Main.LocalPlayer), "a tile past the former drawing cap is drawn and enables breath wherever it enables the vignette");
        MethodInfo refs = typeof(IceFrostProducerRuntimeTests).GetMethod("References", All);
        List<MethodBase> Calls(MethodInfo method) => (List<MethodBase>)refs.Invoke(null, new object[] { method, 1000000 });
        var playerCalls = Calls(typeof(FairyPlayerMiscEffects).GetMethod("MiscEffects", All));
        var sariaCalls = Calls(typeof(Saria).GetMethod("AI", All));
        Assert(playerCalls.Count(m => m.DeclaringType == Manager && m.Name == "HasFrostBreath") == 2,
            "compiled local and remote player emission paths both use frost breath eligibility");
        Assert(sariaCalls.Count(m => m.DeclaringType == Manager && m.Name == "HasNearbyFrost") == 1,
            "compiled Saria AI uses one positional area query in its existing breath path");
        Assert(!Calls(Manager.GetMethod("HasFrostBreath", All)).Any(m => m.Name == "GetPacket" || m.Name == "NewDust"),
            "area eligibility itself sends no packet and does not duplicate dust emission");
    }

    public static void Run()
    {
        Tilemap savedTiles = Main.tile; int savedX = Main.maxTilesX, savedY = Main.maxTilesY, savedPlayerIndex = Main.myPlayer;
        Player savedPlayer = Main.player[0]; int savedWidth = Main.screenWidth, savedHeight = Main.screenHeight;
        Vector2 savedCamera = Main.screenPosition; var savedView = Main.GameViewMatrix;
        bool savedServer = Main.dedServ, savedMenu = Main.gameMenu, solid = Main.tileSolid[TileID.Tables], top = Main.tileSolidTop[TileID.Tables];
        object savedTick = Clock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            BucketChecks(); VignetteAndEntities(); VisibleCapAndWiring();
            Console.WriteLine($"Completed {passed} frost-area breath checks (actual cache and compiled producer wiring, no GPU).");
        }
        finally
        {
            TileGlowManager.ClearAllGlows(); Main.tile = savedTiles; Main.maxTilesX = savedX; Main.maxTilesY = savedY;
            Main.myPlayer = savedPlayerIndex; Main.player[0] = savedPlayer; Main.screenWidth = savedWidth; Main.screenHeight = savedHeight;
            Main.screenPosition = savedCamera; Main.GameViewMatrix = savedView; Main.dedServ = savedServer; Main.gameMenu = savedMenu;
            Main.tileSolid[TileID.Tables] = solid; Main.tileSolidTop[TileID.Tables] = top; Clock.SetValue(null, savedTick);
        }
    }
}
