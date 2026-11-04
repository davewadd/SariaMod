using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using Terraria.UI;
using SariaMod.Dusts;

// Installed-engine terrain/state checks plus the exact procedural field math.
// No GPU rendering, client frame-rate or visual acceptance is claimed.
internal static class IceTileFogRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly MethodInfo Update = Manager.GetMethod("UpdateGlowingTiles", Hidden);
    private static readonly MethodInfo Depth = Manager.GetMethod("GetBuriedDepth", Hidden);
    private static readonly MethodInfo Kernel = typeof(IceTileSpriteRenderer).GetMethod("EvaluateKernel", Hidden);
    private static readonly MethodInfo Vignette = typeof(IceTileSpriteRenderer).GetMethod("VignetteOpacity", Hidden);
    private static readonly Dictionary<(int x, int y), TileGlowData> Tiles =
        (Dictionary<(int x, int y), TileGlowData>)Manager.GetField("glowingTiles", Hidden).GetValue(null);
    private static int passed;
    private sealed class AlwaysSpawnRandom : UnifiedRandom
    {
        public override int Next(int maximum) => 0;
    }

    private static IList Visible => (IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null);
    private static int Value(string field) => (int)Manager.GetField(field, Hidden).GetValue(null);
    private static int D(int x, int y) => (int)Depth.Invoke(null, new object[] { x, y });
    private static float K(float x, float y, float radius) => (float)Kernel.Invoke(null, new object[] { x, y, radius });
    private static void Tick(int tick) => typeof(Main).GetField("_gameUpdateCount", Hidden).SetValue(null, (uint)tick);
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        passed++;
        Console.WriteLine("PASS: " + message);
    }
    private static void Solid(int x, int y, bool solid = true)
    {
        Tile tile = Main.tile[x, y];
        tile.HasTile = solid;
        tile.TileType = TileID.Stone;
        tile.IsActuated = false;
        tile.LiquidAmount = 0;
        tile.Slope = SlopeType.Solid;
        tile.IsHalfBlock = false;
    }
    private static void Reset()
    {
        TileGlowManager.ClearAllGlows();
        Main.dedServ = false;
        Main.netMode = NetmodeID.SinglePlayer;
        Main.gameMenu = false;
        Main.screenWidth = 1280;
        Main.screenHeight = 720;
        Main.screenPosition = new Vector2(1000, 1200);
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.tileSolid[TileID.Stone] = true;
        Main.tileSolid[TileID.Platforms] = true;
        Main.tileSolidTop[TileID.Platforms] = true;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++) Solid(x, y, false);
        Tick(1000);
    }
    private static void Ground()
    {
        for (int x = 20; x < 236; x++)
        for (int y = 100; y < 236; y++) Solid(x, y);
    }
    private static void TerrainAndRecharge()
    {
        Reset(); Ground();
        Assert(D(100, 100) == 0 && D(100, 101) == 1 && D(100, 102) == 2
            && D(100, 103) == 3 && D(100, 200) == 3, "only the first three ground layers qualify");
        TileGlowManager.ApplyGlowInRadius(new Vector2(1608, 1608), 160f);
        Assert(Tiles.ContainsKey((100, 100)) && Tiles.ContainsKey((100, 102)) && !Tiles.ContainsKey((100, 103)),
            "radius application excludes the fourth and all deeper layers");
        TileGlowManager.ApplyGlowToTile(100, 103, 0, 64);
        Assert(!Tiles.ContainsKey((100, 103)), "single-tile/network application uses the same depth limit");
        Solid(100, 150, false);
        Assert(D(100, 151) == 0 && D(100, 152) == 1 && D(100, 153) == 2 && D(100, 154) == 3,
            "small caves expose their own three-layer shell");
        Assert(D(101, 151) == 0 && D(102, 152) == 1, "irregular and diagonal boundaries remain connected");
        Tile shaped = Main.tile[100, 160];
        shaped.Slope = SlopeType.SlopeDownRight;
        Assert(D(100, 160) == 0 && D(100, 161) == 0, "slopes expose their partial-tile air space");
        shaped.Slope = SlopeType.Solid; shaped.IsHalfBlock = true;
        Assert(D(100, 160) == 0, "half blocks are treated as exposed surfaces");
        shaped.IsHalfBlock = false; shaped.TileType = TileID.Platforms;
        Assert(D(100, 160) == 0, "platforms do not behave like deep solid terrain");
        shaped.TileType = TileID.Tables;
        Assert(D(100, 160) == 0, "nonsolid furniture supports fog without texture reconstruction");
        Tick(1012); Update.Invoke(new TileGlowManager(), null);
        int count = Tiles.Count;
        Tick(1020); TileGlowManager.ApplyGlowToTile(100, 100, 10f, 80f);
        Assert(Tiles.Count == count && Tiles[(100, 100)].StartTick == 1020,
            "overlaps refresh one entry instead of stacking fog contributions");
        for (int t = 1025; t <= 1060; t += 5)
        {
            Tick(t); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
            Update.Invoke(new TileGlowManager(), null);
        }
        int nextDepth = (int)typeof(TileGlowData).GetField("NextDepthTick", Hidden).GetValue(Tiles[(100, 100)]);
        Assert(nextDepth <= 1090, "frequent recharge does not indefinitely defer terrain revalidation");
        Tile destroyed = Main.tile[100, 100]; destroyed.HasTile = false;
        Tick(1066); Update.Invoke(new TileGlowManager(), null);
        Assert(!Tiles.ContainsKey((100, 100)), "destroyed terrain retires without stale fog");
    }

    private static void KernelAndVignette()
    {
        bool symmetric = true, bounded = true, continuous = true;
        float maximum = 0f;
        for (int y = 0; y <= 32; y++)
        for (int x = 0; x <= 32; x++)
        {
            float haze = 0f;
            for (int j = -3; j <= 5; j++)
            for (int i = -3; i <= 5; i++)
            {
                haze += K(x - i * 16, y - j * 16, 32);
            }
            symmetric &= Math.Abs(K(x, y, 32) - K(MathF.Sqrt(x*x + y*y), 0, 32)) < 0.00001f;
            float contribution = haze * 0.045f;
            maximum = Math.Max(maximum, contribution);
            bounded &= contribution >= 0f && contribution < 0.15f;
        }
        for (int x = -32; x < 48; x++)
        {
            float a = K(x, 0, 32) + 0.3f * K(x - 16, 0, 32);
            float b = K(x + 0.01f, 0, 32) + 0.3f * K(x + 0.01f - 16, 0, 32);
            continuous &= Math.Abs(a - b) < 0.001f;
        }
        Assert(symmetric, "radial haze has equal axial and diagonal falloff, without square corners");
        Assert(continuous, "unequal strengths and missing neighbors have no tile-boundary jump");
        Assert(bounded, "unit radial kernel remains smooth under dense sampling; normalized96px mist bound tested separately; sample=" + maximum);
        Assert(K(16, 0, 16) == 0 && K(24, 0, 24) == 0 && K(0, 0, 0) == 0,
            "body and haze have finite support with transparent outer boundaries");
        Assert(K(0, 48, 32) == 0 && K(31.99f, 0, 32) < 0.000000001f,
            "surface haze is zero beyond two tiles and approaches its boundary with zero slope");
        Func<float, float, float> v = (x, y) => (float)Vignette.Invoke(null, new object[] { x, y });
        Assert(v(0, 0) == 0 && v(0.4f, 0.2f) == 0 && v(1, 1) <= 0.070001f,
            "vignette leaves a clear center and caps edges at seven percent");
        Assert(Math.Abs(v(-0.8f, 0.6f) - v(0.8f, -0.6f)) < 0.000001f,
            "white-cyan vignette is symmetric");
    }

    private static void BudgetsAndLifecycle()
    {
        Reset();
        // A dense patch of nonsolid, eligible objects, past the former hard caps
        // (8192 active, 2048 visible), exercises the soft target.
        for (int x = 20; x < 120; x++)
        for (int y = 20; y < 120; y++)
        {
            Solid(x, y);
            Tile tile = Main.tile[x, y]; tile.TileType = TileID.Tables;
            TileGlowManager.ApplyGlowToTile(x, y, 0, 128);
        }
        Assert(Tiles.Count == 10000, "every application past the former active cap is admitted");
        Tick(1020); TileGlowManager.ApplyGlowToTile(20, 20, 0, 128);
        Assert(Tiles[(20, 20)].StartTick == 1020, "existing entries can recharge");
        Main.screenPosition = Vector2.Zero;
        Main.screenWidth = Main.screenHeight = 4096;
        var manager = new TileGlowManager();
        Tick(1030); Update.Invoke(manager, null);
        Assert(Visible.Count == 10000 && ((IList)Manager.GetField("edgeLights", Hidden).GetValue(null)).Count <= 64,
            "every active tile in view is drawn and cached edge lights keep their own cap");
        Assert(Value("lastGeometryChecks") == 10000, "geometry refresh processes every visible tile");
        Tick(1036); Update.Invoke(manager, null);
        Assert(Value("lastGeometryChecks") == 0, "unchanged terrain reuses the thirty-tick geometry cache");
        int beforeTick = Value("lastVisualTick");
        Main.gameMenu = true;
        manager.PreUpdatePlayers();
        Assert(Value("lastVisualTick") == beforeTick, "menu does not run frost effects");
        Main.gameMenu = false;
        // The private update's allocation should stabilize after lists have grown.
        for (int i = 0; i < 6; i++) { Tick(1042 + i * 6); Update.Invoke(manager, null); }
        Tick(1120); Update.Invoke(manager, null);
        FieldInfo pressure = typeof(TileGlowData).GetField("PressureFading", Hidden);
        int retiring = 0;
        foreach (TileGlowData data in Tiles.Values) if ((bool)pressure.GetValue(data)) retiring++;
        Assert(Tiles.Count == 10000 && retiring == 10000 - 3584
            && !(bool)pressure.GetValue(Tiles[(20, 20)]) && Tiles[(20, 20)].StartTick == 1020,
            "pressure schedules exactly the excess without removing entries or selecting the recently refreshed tile");
        long allocations = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 60; i++) { Tick(1126 + i * 6); Update.Invoke(manager, null); }
        timer.Stop();
        allocations = GC.GetAllocatedBytesForCurrentThread() - allocations;
        Console.WriteLine($"Diagnostic: 10000 admitted, {retiring} pressure retirements, {Tiles.Count} active / {Visible.Count} visible after 60 cached updates: {timer.Elapsed.TotalMilliseconds:F2}ms, allocated={allocations}B (includes reflection/tick fixture).");
        Assert(allocations < 65536, "heavy cached updates do not allocate per active tile");
        retiring = 0;
        foreach (TileGlowData data in Tiles.Values) if ((bool)pressure.GetValue(data)) retiring++;
        int drawn = 0;
        foreach (object entry in Visible) if (!(bool)entry.GetType().GetField("Fringe", Hidden).GetValue(entry)) drawn++;
        Assert(Tiles.Count == 3584 && retiring == 0 && drawn == 3584 && Tiles.ContainsKey((20, 20)),
            "completed pressure tails leave exactly the soft target, all of it drawn, and preserve the recharged tile");
        Main.screenPosition = new Vector2(20000, 20000);
        Tick(1486); Update.Invoke(manager, null);
        Assert(Visible.Count == 0 && Tiles.Count == 3584 && Value("lastGeometryChecks") == 0,
            "offscreen survivors retain lifetime at the soft target but perform no geometry or drawing work");
        Tick(3000); Update.Invoke(manager, null);
        Assert(Tiles.Count == 0 && Visible.Count == 0, "offscreen entries expire without leaving cached fog");
        typeof(MonoModHooks).GetMethod("Initialize", Hidden).Invoke(null, null);
        var renderer = new IceTileSpriteRenderer();
        renderer.Load(); renderer.Unload(); renderer.Load(); renderer.Unload();
        Assert(typeof(IceTileSpriteRenderer).GetField("hooks", Hidden) == null,
            "replacement renderer has no native sprite hook registration path");
        var native = (HashSet<Assembly>)typeof(MonoModHooks).GetField("NativeDetouringGranted", Hidden).GetValue(null);
        Assert(!native.Contains(typeof(IceTileSpriteRenderer).Assembly), "load and reload never request native permission");
        Main.dedServ = true;
        Main.netMode = NetmodeID.Server;
        TileGlowManager.ApplyGlowToTile(20, 20, 0, 64);
        int serverVisualTick = Value("lastVisualTick");
        manager.PreUpdatePlayers();
        Assert(Tiles.Count == 1 && Tiles[(20, 20)].StartTick == 3000 && Visible.Count == 0
            && Value("lastVisualTick") == serverVisualTick
            && ((IList)Manager.GetField("edgeLights", Hidden).GetValue(null)).Count == 0
            && ((IList)Manager.GetField("shimmerTiles", Hidden).GetValue(null)).Count == 0,
            "dedicated server retains frost lifetime for late join without building visual sources");
        Main.dedServ = false;
        Main.netMode = NetmodeID.SinglePlayer;
        manager.OnWorldUnload();
        Assert(Visible.Count == 0 && (float)Manager.GetProperty("NearbyFrost", Hidden).GetValue(null) == 0,
            "world unload clears visible fog and proximity state");
    }

    public static void Run()
    {
        int savedMode = Main.netMode;
        bool savedServer = Main.dedServ;
        try
        {
            TerrainAndRecharge();
            KernelAndVignette();
            BudgetsAndLifecycle();
            ReviewRegressions();
            AmbientAndCadence();
            Console.WriteLine($"Completed {passed} shallow-frost fog checks.");
        }
        finally
        {
            Main.netMode = savedMode;
            Main.dedServ = savedServer;
        }
    }

    private static void ReviewRegressions()
    {
        Reset(); Solid(100, 100);
        TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        var manager = new TileGlowManager();
        Tick(1006); Update.Invoke(manager, null);
        object sample = Visible[0];
        Vector4 lastTarget = (Vector4)sample.GetType().GetField("Current").GetValue(sample);
        Tick(1009); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        Tick(1012); Update.Invoke(manager, null);
        sample = Visible[0];
        Vector4 nextPrevious = (Vector4)sample.GetType().GetField("Previous").GetValue(sample);
        bool continuous = Vector4.Distance(lastTarget, nextPrevious) < 0.000001f;

        Reset();
        for (int x = 20; x < 120; x++)
        for (int y = 20; y < 120; y++)
        {
            Solid(x, y);
            Tile tile = Main.tile[x, y]; tile.TileType = TileID.Tables;
            TileGlowManager.ApplyGlowToTile(x, y, 0, 128);
        }
        Assert(Tiles.Count == 10000, "the regression fixture holds every applied tile, past the former hard cap");
        Main.screenPosition = Vector2.Zero;
        Main.screenWidth = Main.screenHeight = 4096;
        Main.myPlayer = 0;
        Main.player[0] = new Player { active = true, dead = false, width = 20, height = 42 };
        Main.player[0].Center = new Vector2(70 * 16f, 90 * 16f);
        Tick(1200); Update.Invoke(manager, null);
        float nearby = (float)Manager.GetProperty("NearbyFrost", Hidden).GetValue(null);
        bool hasVignette = nearby > 0.5f;
        Tick(2490); TileGlowManager.ApplyGlowToTile(20, 20, 0, 64);
        Tick(2501); Solid(120, 120);
        TileGlowManager.ApplyGlowToTile(120, 120, 0, 64);
        bool admitted = Tiles.ContainsKey((120, 120));
        Update.Invoke(manager, null);
        Console.WriteLine($"Diagnostic: review regressions, recharge sample continuous={continuous}, saturated nearby={nearby:F3}, admission past expired entries={admitted}.");
        Assert(continuous, "recharge between cached samples preserves the displayed boundary value");
        Assert(hasVignette, "player-adjacent frost contributes to the vignette");
        Assert(admitted, "expired entries cannot reject a fresh one-shot application");
        Assert(Tiles.Count == 2 && Tiles.ContainsKey((20, 20)) && Tiles.ContainsKey((120, 120)),
            "the next update removes the expired entries and keeps the live tiles");
        TileGlowManager.ClearAllGlows();
    }

    private static void AmbientAndCadence()
    {
        Reset(); Ground();
        Main.player[Main.myPlayer].Center = new Vector2(1608, 1570);
        // The deterministic RNG selects the first candidate. Test the emitter
        // cadence on the strong core, not the intentionally transparent boundary.
        TileGlowManager.ApplyGlowToTile(100, 100, 0f, 160f);
        TileGlowManager.ApplyGlowInRadius(new Vector2(1608, 1608), 160);
        var shimmer = new IceShimmerDust();
        typeof(SnowfallDustRuntimeTests).GetMethod("Register", Hidden).Invoke(null, new object[] { shimmer });
        typeof(SnowfallDustRuntimeTests).GetMethod("Register", Hidden).Invoke(null, new object[] { new Snow2() });
        typeof(SnowfallDustRuntimeTests).GetMethod("Register", Hidden).Invoke(null, new object[] { new Cold4() });
        typeof(DustLoader).GetMethod("ResizeArrays", Hidden).Invoke(null, null);
        for (int i = 0; i < Main.dust.Length; i++) Main.dust[i] = new Dust { dustIndex = i };
        Main.maxDustToDraw = 6000;
        Main.rand = new AlwaysSpawnRandom();
        var limiter = Manager.Assembly.GetType("SariaMod.VisualDustLimiter");
        limiter.GetMethod("RefreshCapacityCount", Hidden).Invoke(null, null);
        var manager = new TileGlowManager();
        Tick(1100); Update.Invoke(manager, null);
        for (int tick = 1101; tick <= 1160; tick++)
        {
            Tick(tick);
            manager.PreUpdatePlayers();
            manager.PreUpdatePlayers(); // Duplicate hook invocation must not multiply emissions.
        }
        int emitted = 0;
        foreach (Dust dust in Main.dust) if (dust.active && dust.type == shimmer.Type) emitted++;
        Assert(emitted == 8, "actual IceShimmerDust spawning is capped at eight in sixty ticks even with duplicate updates");
        Assert(Value("lastVisualTick") == 1160, "visual samples update on the six-tick cadence");
        Tick(1163);
        Assert(Math.Abs((float)Manager.GetProperty("VisualFrameBlend", Hidden).GetValue(null) - 0.5f) < 0.00001f,
            "intermediate frames interpolate between cached samples");
        for (int i = 0; i < Main.maxDust; i++) Main.dust[i].active = true;
        limiter.GetMethod("RefreshCapacityCount", Hidden).Invoke(null, null);
        Tick(1173); manager.PreUpdatePlayers();
        Assert(Value("shimmerSpawns") == 8, "ambient shimmers respect the shared full-dust admission limit");
        var renderer = new IceTileSpriteRenderer();
        renderer.PostUpdateEverything();
        FieldInfo strength = typeof(IceTileSpriteRenderer).GetField("vignetteStrength", Hidden);
        float initial = (float)strength.GetValue(renderer);
        Assert(initial > 0f && initial < 0.06f, "nearby vignette begins with a small eased step");
        for (int i = 0; i < 90; i++) renderer.PostUpdateEverything();
        float settled = (float)strength.GetValue(renderer);
        var layers = new List<GameInterfaceLayer>();
        renderer.ModifyInterfaceLayers(layers);
        Assert(settled > 0.5f && layers.Count == 2 && layers[0].Name == "SariaMod: Frost Mist"
            && layers[1].Name == "SariaMod: Frost Vignette",
            "nearby frost draws world mist and vignette before interface artwork");
        TileGlowManager.ClearAllGlows();
        renderer.PostUpdateEverything();
        Assert((float)strength.GetValue(renderer) < settled && (float)strength.GetValue(renderer) > 0f,
            "leaving frost eases the vignette out rather than snapping off");
        renderer.OnWorldUnload();
        Assert((float)strength.GetValue(renderer) == 0f, "world unload immediately clears the vignette");

        // Ordinary coverage state timings, separate from graphics or client FPS.
        TileGlowManager.ApplyGlowInRadius(new Vector2(1608, 1608), 160);
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 120; i++) { Tick(1180 + i * 6); Update.Invoke(manager, null); }
        timer.Stop();
        Console.WriteLine($"Diagnostic: normal three-layer patch ({Tiles.Count} entries), 120 cached updates: {timer.Elapsed.TotalMilliseconds:F2}ms.");
        TileGlowManager.ClearAllGlows();
    }
}
