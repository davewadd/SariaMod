using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Runs the compiled wall manager against the initialized disposable engine world.
// No GPU or native wall renderer is exercised. Main owns project/runner wiring.
internal static class IceWallGlowRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const float Epsilon = 0.000002f;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
    private static readonly Action<Vector2, float, int> Radius = Manager.GetMethod("ApplyWallGlowInRadius", Hidden)
        .CreateDelegate<Action<Vector2, float, int>>();
    private static readonly Action<int, int, float, float, int> Apply = Manager.GetMethod("ApplyWallGlowToTile", Hidden)
        .CreateDelegate<Action<int, int, float, float, int>>();
    private static readonly Action Update = Manager.GetMethod("UpdateWallGlows", Hidden).CreateDelegate<Action>();
    private static readonly Action Clear = Manager.GetMethod("ClearWallGlows", Hidden).CreateDelegate<Action>();
    private delegate bool WallSample(int x, int y, out float opacity);
    private static readonly WallSample Query = Manager.GetMethod("TryGetWallFrost", Hidden).CreateDelegate<WallSample>();
    private static readonly Func<float, float, float> MaterialOpacity = Manager.Assembly
        .GetType("SariaMod.TileGlow.IceFrostMaterial").GetMethod("Opacity", Hidden).CreateDelegate<Func<float, float, float>>();
    private static readonly Func<int, int, int, float> Crest = Manager.Assembly
        .GetType("SariaMod.TileGlow.FrostWave").GetMethod("Crest", Hidden).CreateDelegate<Func<int, int, int, float>>();
    private static IDictionary States => (IDictionary)Manager.GetField("wallGlows", Hidden).GetValue(null);
    private static int Active => (int)Manager.GetProperty("WallActiveCount", Hidden).GetValue(null);
    private static int Visible => (int)Manager.GetProperty("WallVisibleCount", Hidden).GetValue(null);
    private static int passed, lightCalls, dustCalls;

    private static T Get<T>(object value, string field) => (T)value.GetType().GetField(field, Hidden).GetValue(value);
    private static TileGlowData State(int x = 100, int y = 100) => Get<TileGlowData>(States[(x, y)], "Glow");
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Sample(int tick) { Tick(tick); Update(); }
    private static float Opacity(int x = 100, int y = 100) { Query(x, y, out float opacity); return opacity; }
    private static bool Near(float a, float b) => Math.Abs(a - b) <= Epsilon;
    private static void Assert(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException($"FAIL: wall frost: {name}; tick={Main.GameUpdateCount}, "
                + $"active={Active}, visible={Visible}, camera={Main.screenPosition}, lights={lightCalls}, dust={dustCalls}.");
        passed++;
        Console.WriteLine("PASS: wall frost: " + name);
    }

    private static Tile Put(int x = 100, int y = 100, ushort wall = 1)
    {
        Tile tile = Main.tile[x, y];
        tile.ClearEverything();
        tile.WallType = wall;
        return tile;
    }

    private static void Reset()
    {
        TileGlowManager.ClearAllGlows(); Clear();
        Main.dedServ = Main.gameMenu = false;
        Main.netMode = NetmodeID.SinglePlayer;
        Main.screenPosition = new Vector2(1200f, 1200f);
        Main.screenWidth = 1280; Main.screenHeight = 720;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.tileSolid[TileID.Stone] = Main.tileSolid[TileID.Platforms] = true;
        Main.tileSolid[TileID.Tables] = Main.tileSolidTop[TileID.Stone] = false;
        Main.tileSolidTop[TileID.Platforms] = true;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++)
        {
            Tile tile = Main.tile[x, y]; tile.ClearEverything();
        }
        Tick(1000);
    }

    private static void Settle()
    {
        Reset(); Put(); Apply(100, 100, 0f, 64f, 1500);
        for (int tick = 1000; tick <= 1120; tick += 6) Sample(tick);
        Tick(1126);
    }

    private static void Eligibility()
    {
        Reset();
        string[] names = { "dry air", "water", "lava", "honey", "shimmer", "solid block",
            "actuated block", "nonsolid furniture", "platform", "half block", "slope", "missing wall" };
        bool[] eligible = { true, true, false, false, false, false, true, true, true, true, true, false };
        for (int i = 0; i < names.Length; i++)
        {
            Tile tile = Put(70 + i, 100);
            if (i >= 1 && i <= 4) { tile.LiquidAmount = 255; tile.LiquidType = i - 1; }
            if (i >= 5 && i <= 10) { tile.HasTile = true; tile.TileType = TileID.Stone; }
            if (i == 0) tile.LiquidType = LiquidID.Lava; // Dry ignores a stale liquid-kind flag.
            if (i == 6) tile.IsActuated = true;
            if (i == 7) tile.TileType = TileID.Tables;
            if (i == 8) tile.TileType = TileID.Platforms;
            if (i == 9) tile.IsHalfBlock = true;
            if (i == 10) tile.Slope = SlopeType.SlopeDownRight;
            if (i == 11) tile.WallType = 0;
            Apply(70 + i, 100, 0f, 256f, 1500);
            Assert(States.Contains((70 + i, 100)) == eligible[i], "single-cell eligibility: " + names[i]);
        }
        Clear(); Radius(new Vector2(1208f, 1608f), 256f, 1500);
        bool same = Active == 7;
        for (int i = 0; i < names.Length; i++) same &= States.Contains((70 + i, 100)) == eligible[i];
        Assert(same, "radius and single-cell applications share every wall/liquid/foreground rule");
        Assert(TileGlowManager.GetGlowingTileCount() == 0, "wall-only admission creates no foreground lifetime state");
    }

    private static void NativeDrawsWallsEligibility()
    {
        // Compiled attempt 15 rejected native Glass (54) in both admission paths
        // despite DrawsWalls being true. Keep the native flag itself untouched.
        const ushort type = TileID.Glass;
        Assert(TileID.Sets.DrawsWalls[type] && !TileID.Sets.DrawsWalls[TileID.Stone],
            "native Glass exposes walls while ordinary Stone does not");
        bool savedSolid = Main.tileSolid[type], savedTop = Main.tileSolidTop[type];
        try
        {
            Main.tileSolid[type] = true;
            Main.tileSolidTop[type] = false;
            foreach (bool useRadius in new[] { false, true })
            {
                Reset();
                Tile tile = Put(); tile.HasTile = true; tile.TileType = type;
                string path = useRadius ? "radius" : "single-cell";
                void Admit()
                {
                    if (useRadius) Radius(new Vector2(1608f), 64f, 1500);
                    else Apply(100, 100, 0f, 64f, 1500);
                }
                Admit();
                Assert(Active == 1, path + " admits a wall behind a full solid native DrawsWalls tile");
                for (int tick = 1000; tick <= 1120; tick += 6) Sample(tick);
                Tick(1126);
                bool found = Query(100, 100, out float opacity);
                Console.WriteLine($"Wall DrawsWalls diagnostic: path={path}, type={type}, nativeFlag={TileID.Sets.DrawsWalls[type]}, "
                    + $"active={Active}, visible={Visible}, found={found}, opacity={opacity:R}.");
                Assert(Active == 1 && Visible == 1 && found && float.IsFinite(opacity) && opacity > 0f && opacity <= 0.429f + Epsilon,
                    path + " retains and displays the DrawsWalls wall through actual cache updates");
                tile.LiquidAmount = 255; tile.LiquidType = LiquidID.Water; Update();
                Assert(Active == 1 && State().StartTick == 1000 && Query(100, 100, out float wet) && Near(wet, opacity),
                    path + " preserves DrawsWalls coating and lifetime when flooded with water");

                bool liquidsRejected = true;
                foreach (int liquid in new[] { LiquidID.Lava, LiquidID.Honey, 3 })
                {
                    Clear(); tile.LiquidType = liquid; Admit();
                    liquidsRejected &= Active == 0 && !Query(100, 100, out _);
                }
                Assert(liquidsRejected, path + " DrawsWalls exception still excludes lava, honey and shimmer");
                Clear(); tile.LiquidAmount = 0; tile.WallType = 0; Admit();
                bool excluded = Active == 0;
                tile.WallType = 1; tile.TileType = TileID.Stone; Admit();
                Assert(excluded && Active == 0, path + " still excludes missing walls and unflagged full solid tiles");
            }
        }
        finally
        {
            Main.tileSolid[type] = savedSolid;
            Main.tileSolidTop[type] = savedTop;
        }
    }

    private static void RadiusAndGuards()
    {
        Reset(); Put(); Put(164, 100); Put(165, 100);
        Radius(new Vector2(1608f), float.MaxValue, 1500);
        Assert(Active == 2 && States.Contains((100, 100)) && States.Contains((164, 100)) && !States.Contains((165, 100)),
            "oversized radius admits the exact 1024-pixel boundary and excludes the next cell");
        Assert(State().MaxRadius == 1024f && State(164, 100).DistanceFromCenter == 1024f,
            "radius admission stores the clamped footprint and actual center distance");
        Clear();
        foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity }) Radius(new Vector2(1608f), invalid, 1500);
        Radius(new Vector2(float.NaN, 1608f), 64f, 1500);
        Radius(new Vector2(1608f, float.PositiveInfinity), 64f, 1500);
        Radius(new Vector2(1608f), 64f, 0);
        Apply(-1, 100, 0f, 64f, 1500); Apply(100, Main.maxTilesY, 0f, 64f, 1500);
        Apply(100, 100, float.NaN, 64f, 1500); Apply(100, 100, 0f, float.PositiveInfinity, 1500);
        Apply(100, 100, 0f, 64f, 0);
        Assert(Active == 0, "invalid coordinates, durations and nonfinite inputs do not admit walls");
        Apply(100, 100, -10f, float.MaxValue, 1500);
        Assert(State().DistanceFromCenter == 0f && State().MaxRadius == 1024f, "single-cell footprint is finite and radius bounded");
        Clear(); Main.dedServ = true; Main.netMode = NetmodeID.Server;
        Radius(new Vector2(1608f), 64f, 1500); Apply(100, 100, 0f, 64f, 1500); Update();
        new TileGlowManager().PreUpdatePlayers();
        Assert(Active == 1 && State().StartTick == 1000 && State().Duration == 1500
            && Visible == 0 && !Query(100, 100, out _),
            "dedicated server retains wall frost for late join without creating a display sample");
        Main.dedServ = false; Main.netMode = NetmodeID.SinglePlayer;
        Settle(); Main.gameMenu = true;
        Assert(!Query(100, 100, out float hidden) && hidden == 0f, "menu suppresses the cached wall coating");
        int cachedTick = Get<int>(State(), "DrawTick"); Sample(1132);
        Assert(Get<int>(State(), "DrawTick") == cachedTick, "menu skips wall simulation");
        Main.gameMenu = false;
    }

    private static void SmoothingAndRecharge()
    {
        Reset(); Put(); Apply(100, 100, 0f, 64f, 1500); Sample(1000);
        Assert(Visible == 1 && Opacity() == 0f, "new wall starts with zero displayed opacity");
        Sample(1006); Tick(1009);
        float half = Opacity(); Update();
        Assert(half > 0f && Near(half, Opacity()) && Get<int>(State(), "DrawTick") == 1006,
            "intermediate and duplicate calls retain the six-tick cache and smooth interpolation");
        Tick(1012); float end = Opacity(); Update();
        Assert(Near(end, half * 2f) && Near(Opacity(), end), "consecutive sample begins at the exact preceding display target");
        for (int tick = 1018; tick <= 1060; tick += 6) Sample(tick);
        float expected = MaterialOpacity(Get<Vector4>(State(), "visualState").W, Crest(100, 100, 1060)) * 0.65f;
        Tick(1063);
        TileGlowData before = State(); float displayed = Opacity();
        Apply(100, 100, 64f, 128f, 3000); Apply(100, 100, 64f, 128f, 3000);
        TileGlowData after = State();
        Assert(after.StartTick == 1063 && after.Duration == 3000 && after.DistanceFromCenter == 64f && after.MaxRadius == 128f,
            "duplicate recharge refreshes the one lifetime and footprint");
        Assert(Get<int>(after, "RampUpStartTick") == Get<int>(before, "RampUpStartTick")
            && Get<float>(after, "RampUpDuration") == Get<float>(before, "RampUpDuration"),
            "recharge preserves the original intro timing");
        Assert(Get<Vector4>(after, "DrawState") == Get<Vector4>(before, "DrawState")
            && Get<int>(after, "DrawTick") == 1060 && Near(Opacity(), displayed),
            "between-sample recharge preserves displayed history despite advancing simulation");
        Tick(1066); end = Opacity();
        Assert(Near(end, expected), "wall opacity is the shared material strength/crest result scaled by 0.65");
        Update();
        Assert(Near(Opacity(), end), "sample after recharge is continuous at its first displayed frame");
        bool bounded = true; float min = 1f, max = 0f;
        for (int tick = 1072; tick <= 1504; tick += 6)
        {
            Sample(tick); float opacity = Opacity();
            bounded &= float.IsFinite(opacity) && opacity >= 0f && opacity <= 0.429f + Epsilon;
            min = Math.Min(min, opacity); max = Math.Max(max, opacity);
        }
        Assert(bounded && max - min > 0.1f, "world-phase wave travels through bounded wall opacity without restarting on recharge");
        Console.WriteLine($"Wall diagnostic: recharge display={displayed:F6}, material={expected:F6}, wave range={min:F6}..{max:F6}.");

        Reset(); Put(); Apply(100, 100, 0f, 64f, 60); Sample(1060);
        Assert(Active == 1, "wall keeps the shared inclusive duration boundary");
        Tick(1061);
        Assert(!Query(100, 100, out _), "expired wall cannot display a stale cached sample before cleanup");
        Sample(1066);
        Assert(Active == 0 && Visible == 0, "expired lifetime is removed from active and visible wall state");
        Apply(100, 100, 0f, 64f, 6); Sample(1072); Tick(1073); Apply(100, 100, 0f, 64f, 1500);
        Assert(State().StartTick == 1073 && Get<int>(State(), "RampUpStartTick") == 1073
            && Get<Vector4>(State(), "visualState") == Vector4.Zero && Visible == 0,
            "expired entry recharged before cleanup starts fresh and clears cached history");
    }

    private static void FloodAndReplacement()
    {
        Settle(); Tile wall = Main.tile[100, 100]; wall.LiquidAmount = 255; wall.LiquidType = LiquidID.Water;
        float before = Opacity(); Update();
        Assert(before > 0f && Near(before, Opacity()) && Active == 1 && State().StartTick == 1000,
            "flooding a coated wall with water preserves coating, lifetime and sample continuity");
        wall.LiquidAmount = 0; Sample(1132);
        Assert(Query(100, 100, out _) && Active == 1, "draining water retains the same wall coating");
        var invalidations = new (string Name, Action<Tile> Change)[]
        {
            ("removal", tile => tile.WallType = 0),
            ("replacement type", tile => tile.WallType = 2),
            ("lava", tile => { tile.LiquidAmount = 255; tile.LiquidType = LiquidID.Lava; }),
            ("honey", tile => { tile.LiquidAmount = 255; tile.LiquidType = LiquidID.Honey; }),
            ("full foreground block", tile => { tile.HasTile = true; tile.TileType = TileID.Stone; })
        };
        foreach (var invalidation in invalidations)
        {
            Settle(); invalidation.Change(Main.tile[100, 100]);
            Assert(!Query(100, 100, out float opacity) && opacity == 0f,
                invalidation.Name + " suppresses the old sample immediately");
            Main.screenPosition = new Vector2(20000f); Update();
            Assert(Active == 0 && Visible == 0, invalidation.Name + " cleans active state even outside the viewport");
            Put(); Main.screenPosition = new Vector2(1200f); Sample(1132);
            Assert(Active == 0 && !Query(100, 100, out _), invalidation.Name + " restoration needs a new attack");
        }
        Settle(); wall = Main.tile[100, 100]; wall.WallType = 2; Apply(100, 100, 0f, 64f, 1500);
        Assert(Get<ushort>(States[(100, 100)], "WallType") == 2 && State().StartTick == 1126
            && Visible == 0 && Get<Vector4>(State(), "visualState") == Vector4.Zero,
            "new attack on a replacement wall cannot inherit old material history");
        Update();
        Assert(Opacity() == 0f, "replacement wall begins its own zero-opacity admission");
        Sample(1132); Tick(1138);
        Assert(Query(100, 100, out _), "replacement wall develops fresh coating after reapplication");
    }

    private static void CameraHistory()
    {
        Settle(); float before = Opacity(); Main.screenPosition = new Vector2(20000f); Update();
        Assert(before > 0f && Active == 1 && Visible == 0, "camera departure retains only the wall lifetime");
        Main.screenPosition = new Vector2(1200f); Sample(1132);
        Assert(Visible == 1 && Opacity() == 0f, "single-sample camera re-entry rejects stale displayed history");
        Tick(1135); float half = Opacity(); Tick(1138); float end = Opacity(); Update();
        Assert(half > 0f && Near(half * 2f, end) && Near(Opacity(), end),
            "camera re-entry fades from zero and rejoins consecutive interpolation smoothly");
        Sample(1198);
        Assert(Opacity() == 0f, "long cache gap also rejects history despite matching the prior sample identity");
        Main.screenPosition = new Vector2(20000f); Sample(2600);
        Assert(Active == 0 && Visible == 0, "offscreen wall lifetime expires without camera re-entry");
    }

    private static void Fill(int count, int duration = 1500)
    {
        for (int i = 0; i < count; i++)
        {
            int x = 20 + i % 64, y = 20 + i / 64;
            Put(x, y); Apply(x, y, 0f, 128f, duration);
        }
    }

    private static void FullView()
    {
        Main.screenPosition = Vector2.Zero;
        Main.screenWidth = Main.screenHeight = 4096;
    }

    private static void CapsAndIsolation()
    {
        Reset(); Fill(7000); FullView(); Sample(1006);
        Assert(Active == 6144 && Visible == 1024, "excess wall applications obey exact independent 6144/1024 caps");
        Tick(1012); Apply(20, 20, 0f, 256f, 3000);
        Assert(Active == 6144 && State(20, 20).StartTick == 1012 && State(20, 20).Duration == 3000,
            "existing wall refresh remains admitted at the active cap");
        for (int i = 0; i < 10000; i++)
        {
            int x = 120 + i % 100, y = 20 + i / 100;
            Tile tile = Put(x, y, 0); tile.HasTile = true; tile.TileType = TileID.Tables;
            TileGlowManager.ApplyGlowToTile(x, y, 0f, 128f);
        }
        Assert(TileGlowManager.GetGlowingTileCount() == 8192 && Active == 6144,
            "full wall storage cannot consume any of the 8192 foreground slots");
        Clear();
        Assert(Active == 0 && Visible == 0 && TileGlowManager.GetGlowingTileCount() == 8192,
            "wall cleanup leaves foreground lifetimes intact");
        Apply(20, 20, 0f, 128f, 1500); Update();
        Assert(Active == 1 && Visible == 1 && TileGlowManager.GetGlowingTileCount() == 8192,
            "full foreground storage cannot block wall admission");

        Reset(); Fill(6144, 10); FullView(); Sample(1006); Tick(1011); Put(200, 200); Apply(200, 200, 0f, 64f, 1500);
        Assert(Active == 1 && Visible == 0 && States.Contains((200, 200)),
            "full-cap admission reclaims expired walls and their cached samples before rejecting a new wall");
        Reset(); Fill(6144); Tile removed = Main.tile[20, 20]; removed.WallType = 0;
        Tick(1001); Put(200, 200); Apply(200, 200, 0f, 64f, 1500);
        Assert(Active == 6144 && !States.Contains((20, 20)) && States.Contains((200, 200)),
            "full-cap admission also reclaims an invalid wall without consuming a foreground slot");

        Reset(); Fill(1025); FullView();
        for (int tick = 1000; tick <= 1120; tick += 6) Sample(tick);
        Assert(Visible == 1024 && !Query(20, 36, out _), "visible-cap tail has no drawable sample");
        Main.screenPosition = new Vector2(0f, 36 * 16f); Sample(1126);
        Assert(Opacity(20, 36) == 0f && Visible < 1024, "previously capped wall starts from zero when it gains a display slot");
        Sample(1132);
        Assert(Query(20, 36, out _), "admitted tail wall brightens through normal cache interpolation");
        Main.screenPosition = Vector2.Zero; Sample(1138);
        Assert(Visible == 1024 && !Query(20, 36, out _), "restored broad viewport excludes the tail at the same hard cap");
        Main.screenPosition = new Vector2(0f, 36 * 16f); Sample(1144);
        Assert(Opacity(20, 36) == 0f, "cap re-entry rejects a 12-tick-old sample that missed the immediate predecessor");
        Console.WriteLine($"Wall diagnostic: active={Active}, cap-return visible={Visible}, previous-covered tail opacity={Opacity(20, 36):F6}.");
    }

    private static void CaptureLight(Vector2 position, float red, float green, float blue) => lightCalls++;
    private static void CaptureVectorLight(Vector2 position, Vector3 color) => lightCalls++;
    private static int CaptureDust(Vector2 position, int width, int height, int type, float speedX, float speedY,
        int alpha, Color color, float scale) { dustCalls++; return Main.maxDust; }
    private delegate int DustAllocation(Vector2 position, int width, int height, int type, float speedX, float speedY,
        int alpha, Color color, float scale);

    public static void Run()
    {
        passed = lightCalls = dustCalls = 0;
        Tilemap savedTiles = Main.tile;
        int savedX = Main.maxTilesX, savedY = Main.maxTilesY, savedWidth = Main.screenWidth, savedHeight = Main.screenHeight;
        Vector2 savedCamera = Main.screenPosition; var savedView = Main.GameViewMatrix;
        bool savedServer = Main.dedServ, savedMenu = Main.gameMenu;
        int savedMode = Main.netMode;
        object savedTick = Clock.GetValue(null);
        ushort[] kinds = { TileID.Stone, TileID.Tables, TileID.Platforms };
        bool[] savedSolid = Array.ConvertAll(kinds, type => Main.tileSolid[type]);
        bool[] savedTop = Array.ConvertAll(kinds, type => Main.tileSolidTop[type]);
        var hooks = new List<(MethodInfo Target, Delegate Handler)>();
        void Hook(Type type, string name, Type[] args, Delegate handler)
        {
            MethodInfo target = type.GetMethod(name, Hidden, null, args, null)
                ?? throw new MissingMethodException(type.FullName, name);
            HookEndpointManager.Add(target, handler); hooks.Add((target, handler));
        }
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), Hidden, null,
                new object[] { (ushort)256, (ushort)256 }, null);
            Hook(typeof(Lighting), "AddLight", new[] { typeof(Vector2), typeof(float), typeof(float), typeof(float) },
                (Action<Vector2, float, float, float>)CaptureLight);
            Hook(typeof(Lighting), "AddLight", new[] { typeof(Vector2), typeof(Vector3) },
                (Action<Vector2, Vector3>)CaptureVectorLight);
            Hook(typeof(Dust), "NewDust", new[] { typeof(Vector2), typeof(int), typeof(int), typeof(int), typeof(float),
                typeof(float), typeof(int), typeof(Color), typeof(float) }, (DustAllocation)CaptureDust);
            Eligibility(); NativeDrawsWallsEligibility(); RadiusAndGuards(); SmoothingAndRecharge(); FloodAndReplacement(); CameraHistory(); CapsAndIsolation();
            Assert(lightCalls == 0 && dustCalls == 0, "all wall application, refresh and update scenarios emit no light or particles");
            Reset(); Put(); Apply(100, 100, 0f, 64f, 1500); Sample(1006);
            Assert(TileGlowManager.GetGlowingTileCount() == 0
                && ((IList)Manager.GetField("edgeLights", Hidden).GetValue(null)).Count == 0
                && ((IList)Manager.GetField("shimmerTiles", Hidden).GetValue(null)).Count == 0
                && (float)Manager.GetProperty("NearbyFrost", Hidden).GetValue(null) == 0f,
                "wall samples create no foreground light, particle, or proximity sources");
            Clear(); Clear();
            Assert(Active == 0 && Visible == 0 && !Query(100, 100, out _), "wall clear is complete and repeatable");
            Apply(100, 100, 0f, 64f, 1500); Update();
            Assert(Active == 1 && Visible == 1, "clear resets the sampling clock for same-tick reuse");
            Console.WriteLine($"Completed {passed} wall frost checks (actual manager APIs, headless wall state/cache only).");
        }
        finally
        {
            for (int i = hooks.Count - 1; i >= 0; i--) HookEndpointManager.Remove(hooks[i].Target, hooks[i].Handler);
            TileGlowManager.ClearAllGlows(); Clear();
            Main.tile = savedTiles; Main.maxTilesX = savedX; Main.maxTilesY = savedY;
            Main.screenWidth = savedWidth; Main.screenHeight = savedHeight; Main.screenPosition = savedCamera;
            Main.GameViewMatrix = savedView; Main.dedServ = savedServer; Main.gameMenu = savedMenu;
            Main.netMode = savedMode;
            Clock.SetValue(null, savedTick);
            for (int i = 0; i < kinds.Length; i++) { Main.tileSolid[kinds[i]] = savedSolid[i]; Main.tileSolidTop[kinds[i]] = savedTop[i]; }
        }
    }
}
