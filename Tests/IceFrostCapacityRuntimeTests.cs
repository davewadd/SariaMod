using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Installed-engine state/cache checks. Main owns runner/project wiring.
// These checks do not claim GPU rendering, frame-rate, or visual acceptance.
internal static class IceFrostCapacityRuntimeTests
{
    private const BindingFlags Hidden = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const float Epsilon = 0.000002f;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", Hidden);
    private static readonly FieldInfo Fading = typeof(TileGlowData).GetField("PressureFading", Hidden);
    private static readonly FieldInfo FadeStart = typeof(TileGlowData).GetField("PressureFadeStartTick", Hidden);
    private static readonly MethodInfo BeginFade = typeof(TileGlowData).GetMethod("BeginPressureFade", Hidden);
    private static readonly MethodInfo Chill = typeof(TileGlowData).GetMethod("GetChillStrength", Hidden);
    private static readonly MethodInfo Update = Manager.GetMethod("UpdateGlowingTiles", Hidden);
    private static readonly Action<int, int, float, float, int> ApplyWall = Manager.GetMethod("ApplyWallGlowToTile", Hidden)
        .CreateDelegate<Action<int, int, float, float, int>>();
    private static readonly Action ClearWalls = Manager.GetMethod("ClearWallGlows", Hidden).CreateDelegate<Action>();
    private delegate bool TileSample(int x, int y, out Vector4 visual, out float crest);
    private delegate bool WallSample(int x, int y, out float opacity);
    private static readonly TileSample QueryTile = Manager.GetMethod("TryGetDrawSample", Hidden).CreateDelegate<TileSample>();
    private static readonly WallSample QueryWall = Manager.GetMethod("TryGetWallFrost", Hidden).CreateDelegate<WallSample>();
    private static readonly TileGlowManager Instance = new TileGlowManager();
    private static int passed;
    private static string scenario;

    private static Dictionary<(int x, int y), TileGlowData> Tiles =>
        (Dictionary<(int x, int y), TileGlowData>)Manager.GetField("glowingTiles", Hidden).GetValue(null);
    private static IDictionary Walls => (IDictionary)Manager.GetField("wallGlows", Hidden).GetValue(null);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, Hidden).GetValue(value);
    private static int Constant(Type type, string name) => (int)(type.GetField(name, Hidden)
        ?? throw new MissingFieldException(type.FullName, name)).GetRawConstantValue();
    private static int Target(bool wall) => wall ? 1792 : 3584;
    private static int Count(bool wall) => wall ? Walls.Count : Tiles.Count;
    private static (int x, int y) Key(int index) => (20 + index % 100, 20 + index / 100);
    private static bool IsFading(TileGlowData data) => (bool)Fading.GetValue(data);
    private static int Start(TileGlowData data) => (int)FadeStart.GetValue(data);
    private static float Strength(TileGlowData data, int tick) => (float)Chill.Invoke(data, new object[] { tick });
    private static TileGlowData Data(bool wall, (int x, int y) key) => wall ? Field<TileGlowData>(Walls[key], "Glow") : Tiles[key];
    private static bool Contains(bool wall, (int x, int y) key) => wall ? Walls.Contains(key) : Tiles.ContainsKey(key);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Sample(int tick) { Tick(tick); Update.Invoke(Instance, null); }
    private static bool Near(float a, float b) => Math.Abs(a - b) <= Epsilon;

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"FAIL: frost capacity ({scenario}): {message}; tick={Main.GameUpdateCount}, "
                + $"tiles={Tiles.Count}, walls={Walls.Count}, tileRetirements={Retiring(false)}, wallRetirements={Retiring(true)}.");
        passed++;
        Console.WriteLine($"PASS: frost capacity ({scenario}): {message}");
    }

    private static IEnumerable<KeyValuePair<(int x, int y), TileGlowData>> Entries(bool wall)
    {
        if (wall)
        {
            foreach (DictionaryEntry entry in Walls)
                yield return new KeyValuePair<(int x, int y), TileGlowData>((ValueTuple<int, int>)entry.Key,
                    Field<TileGlowData>(entry.Value, "Glow"));
        }
        else
        {
            foreach (var entry in Tiles) yield return entry;
        }
    }

    private static int Retiring(bool wall)
    {
        if (Fading == null) return -1;
        int count = 0;
        foreach (var entry in Entries(wall)) if (IsFading(entry.Value)) count++;
        return count;
    }

    private static HashSet<(int x, int y)> RetiringKeys(bool wall)
    {
        var result = new HashSet<(int x, int y)>();
        foreach (var entry in Entries(wall)) if (IsFading(entry.Value)) result.Add(entry.Key);
        return result;
    }

    private static TileGlowData Pressure(TileGlowData data, int tick)
    {
        // TileGlowData is a value type; retrieve the mutated box after reflection.
        object boxed = data;
        BeginFade.Invoke(boxed, new object[] { tick });
        return (TileGlowData)boxed;
    }

    private static void Store(bool wall, (int x, int y) key, TileGlowData data)
    {
        if (!wall) { Tiles[key] = data; return; }
        object state = Walls[key];
        state.GetType().GetField("Glow", Hidden).SetValue(state, data);
        Walls[key] = state;
    }

    private static void Apply(bool wall, (int x, int y) key, int duration = 1500)
    {
        Tile tile = Main.tile[key.x, key.y];
        if (wall)
        {
            tile.WallType = 1;
            ApplyWall(key.x, key.y, 0f, 128f, duration);
        }
        else
        {
            tile.HasTile = true;
            tile.TileType = TileID.Tables;
            TileGlowManager.ApplyGlowToTile(key.x, key.y, 0f, 128f, duration);
        }
    }

    private static void Fill(bool wall, int count, bool reverse = false, int duration = 1500)
    {
        for (int i = 0; i < count; i++) Apply(wall, Key(reverse ? count - i - 1 : i), duration);
    }

    private static void Select(bool wall, int tick)
    {
        Tick(tick);
        Manager.GetMethod(wall ? "ApplyWallCapacityPressure" : "ApplyTileCapacityPressure", Hidden)
            .Invoke(null, new object[] { tick });
    }

    private static float Display(bool wall, (int x, int y) key)
    {
        if (wall) { QueryWall(key.x, key.y, out float opacity); return opacity; }
        QueryTile(key.x, key.y, out Vector4 visual, out _);
        return visual.W;
    }

    private static void Reset(bool visible = false)
    {
        TileGlowManager.ClearAllGlows();
        Main.dedServ = Main.gameMenu = false;
        Main.netMode = NetmodeID.SinglePlayer;
        Main.screenPosition = visible ? Vector2.Zero : new Vector2(20000f);
        Main.screenWidth = Main.screenHeight = 4096;
        Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        Main.tileSolid[TileID.Tables] = Main.tileSolidTop[TileID.Tables] = false;
        for (int x = 0; x < Main.maxTilesX; x++)
        for (int y = 0; y < Main.maxTilesY; y++)
        {
            Tile tile = Main.tile[x, y]; tile.ClearEverything();
        }
        Tick(1000);
    }

    private static void Contract()
    {
        scenario = "contract";
        Assert(Constant(Manager, "FormerMaximumActiveTiles") == 8192 && Constant(Manager, "FormerMaximumActiveWalls") == 6144
            && Constant(Manager, "TargetActiveTiles") == 3584 && Constant(Manager, "TargetActiveWalls") == 1792,
            "the former hard caps stay as notes and the soft targets keep their independent values");
        Assert(Constant(Manager, "FormerMaximumVisibleTiles") == 2048 && Constant(Manager, "FormerMaximumVisibleWalls") == 1024
            && Manager.GetField("MaximumActiveTiles", Hidden) == null && Manager.GetField("MaximumVisibleTiles", Hidden) == null
            && Manager.GetField("MaximumActiveWalls", Hidden) == null && Manager.GetField("MaximumVisibleWalls", Hidden) == null,
            "the former visible budgets stay as notes and no hard cap constant remains");
        Assert(Fading != null && Fading.IsAssembly && Fading.FieldType == typeof(bool)
            && FadeStart != null && FadeStart.IsAssembly && FadeStart.FieldType == typeof(int)
            && BeginFade != null && Constant(typeof(TileGlowData), "PressureFadeTicks") == 120
            && Constant(typeof(TileGlowData), "PressureFadeTailTicks") == 36,
            "shared data exposes the pressure state and 120-tick fade plus 36-tick tail");
        foreach (bool wall in new[] { false, true })
        {
            MethodInfo method = Manager.GetMethod(wall ? "ApplyWallCapacityPressure" : "ApplyTileCapacityPressure", Hidden);
            Assert(method != null && method.IsPrivate && method.IsStatic && method.ReturnType == typeof(void)
                && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(int),
                (wall ? "wall" : "foreground") + " pressure uses the expected private tick-based manager entry point");
        }
        TileGlowData fresh = new TileGlowData(1000, 1500, 0f, 128f);
        Assert(!IsFading(fresh) && Start(fresh) == 0, "constructor clears pressure state");
    }

    private static void SharedFade()
    {
        scenario = "shared fade";
        // Start late in the natural fade, so replacing natural strength with the
        // pressure envelope (instead of multiplying it) cannot pass this check.
        TileGlowData natural = new TileGlowData(1000, 1000, 0f, 128f);
        TileGlowData fading = Pressure(natural, 1800);
        float maximumError = 0f;
        for (int elapsed = 0; elapsed <= 156; elapsed++)
        {
            float u = Math.Clamp(elapsed / 120f, 0f, 1f);
            float envelope = 1f - u * u * (3f - 2f * u);
            maximumError = Math.Max(maximumError,
                Math.Abs(Strength(fading, 1800 + elapsed) - Strength(natural, 1800 + elapsed) * envelope));
        }
        Assert(maximumError < Epsilon && Strength(fading, 1860) > 0f,
            "every fade tick multiplies natural chill by the smoothstep envelope");
        Assert(fading.StartTick == 1000 && fading.Duration == 1000 && Start(fading) == 1800
            && !fading.IsExpired(1956) && fading.IsExpired(1957),
            "pressure preserves last-hit lifetime and expires only after the inclusive 156-tick tail");
        TileGlowData nearlyExpired = Pressure(new TileGlowData(1000, 810, 0f, 128f), 1800);
        Assert(!nearlyExpired.IsExpired(1810) && nearlyExpired.IsExpired(1811),
            "natural expiry still wins when it precedes pressure expiry");

        TileGlowData visual = new TileGlowData(1000, 5000, 0f, 128f);
        for (int tick = 1006; tick <= 1600; tick += 6) visual.AdvanceVisual(tick, 0);
        Vector4 before = Field<Vector4>(visual, "visualState");
        visual = Pressure(visual, 1600);
        Assert(visual.AdvanceVisual(1600, 0) == before, "selection does not alter the displayed contribution on its first tick");
        float previous = before.W, maximumDrop = 0f, atFadeEnd = 0f, atTailEnd = 0f;
        bool monotone = true;
        for (int elapsed = 6; elapsed <= 156; elapsed += 6)
        {
            float current = visual.AdvanceVisual(1600 + elapsed, 0).W;
            monotone &= float.IsFinite(current) && current >= 0f && current <= previous + Epsilon;
            maximumDrop = Math.Max(maximumDrop, previous - current);
            if (elapsed == 120) atFadeEnd = current;
            if (elapsed == 156) atTailEnd = current;
            previous = current;
        }
        Console.WriteLine($"Capacity fade diagnostic: envelopeError={maximumError:R}, maxSixTickDrop={maximumDrop:R}, "
            + $"fadeEnd={atFadeEnd:R}, tailEnd={atTailEnd:R}.");
        Assert(monotone && maximumDrop < 0.08f && atFadeEnd > 1f / 255f && atTailEnd < 1f / 255f,
            "the visual smoother decays continuously and the tail outlives its visible residual");
    }

    private static void SelectionAndGrace(bool wall)
    {
        scenario = wall ? "wall selection" : "foreground selection";
        foreach (bool reverse in new[] { false, true })
        {
            Reset(); Fill(wall, Target(wall) + 4, reverse);
            Tick(1050); Apply(wall, Key(0)); // Oldest insertion remains mature but has a newer last hit.
            Select(wall, 1200);
            var expected = new HashSet<(int x, int y)> { (20, 21), (20, 22), (20, 23), (20, 24) };
            bool lifetimesUnchanged = true;
            foreach (var entry in Entries(wall))
                lifetimesUnchanged &= entry.Value.StartTick == (entry.Key == Key(0) ? 1050 : 1000)
                    && entry.Value.Duration == 1500 && (!IsFading(entry.Value) || Start(entry.Value) == 1200);
            Assert(Count(wall) == Target(wall) + 4 && RetiringKeys(wall).SetEquals(expected) && lifetimesUnchanged,
                $"exactly four oldest last-refresh entries retire with stable coordinate ties (reverse insertion={reverse})");
        }
        Reset(); Fill(wall, Target(wall)); Select(wall, 1200);
        Assert(Retiring(wall) == 0 && Count(wall) == Target(wall), "the exact soft target never starts pressure fading");
        Reset(); Fill(wall, Target(wall) + 3); Select(wall, 1119);
        Assert(Retiring(wall) == 0 && Count(wall) == Target(wall) + 3, "age 119 remains protected even above target");
        Reset(); Fill(wall, Target(wall) + 3); Select(wall, 1120);
        Assert(Retiring(wall) == 3, "age 120 is eligible at the exact grace boundary");
        Reset(); Tick(900); Fill(wall, Target(wall)); Tick(1000);
        for (int i = 0; i < 3; i++) Apply(wall, Key(Target(wall) + i));
        Select(wall, 1119);
        bool freshProtected = true;
        for (int i = 0; i < 3; i++) freshProtected &= !IsFading(Data(wall, Key(Target(wall) + i)));
        Assert(Retiring(wall) == 3 && freshProtected, "mature excess can retire without selecting fresh entries");
    }

    private static void PendingRetirements(bool wall)
    {
        scenario = wall ? "wall pending retirements" : "foreground pending retirements";
        Reset(); Fill(wall, Target(wall) + 8);
        for (int i = 0; i < 6; i++)
        {
            TileGlowData data = Data(wall, Key(i));
            if (i < 2) data.Duration = 356; // Exactly 156 ticks remain at selection.
            if (i == 4) data.Duration = 350; // Natural and pressure retirement must count once.
            if (i == 5) data.Duration = 357; // Outside the natural retirement window.
            if (i >= 2 && i <= 4) data = Pressure(data, 1190);
            Store(wall, Key(i), data);
        }
        var already = RetiringKeys(wall);
        Select(wall, 1200);
        var added = RetiringKeys(wall); added.ExceptWith(already);
        Assert(Count(wall) == Target(wall) + 8 && Retiring(wall) == 6 && added.Count == 3
            && !IsFading(Data(wall, Key(0))) && !IsFading(Data(wall, Key(1)))
            && Start(Data(wall, Key(2))) == 1190 && Start(Data(wall, Key(4))) == 1190,
            "two natural and three existing pressure retirements leave only three new selections, without double counting");
        var selected = RetiringKeys(wall);
        for (int tick = 1206; tick <= 1260; tick += 6)
        {
            Sample(tick);
            Assert(RetiringKeys(wall).SetEquals(selected) && Count(wall) == Target(wall) + 8,
                $"pending retirements prevent a cascade at update {tick}");
        }
    }

    private static void UpdateCadenceAndCleanup(bool wall)
    {
        scenario = wall ? "wall cadence" : "foreground cadence";
        Reset(); Fill(wall, Target(wall) + 3); Sample(1120);
        Assert(Retiring(wall) == 3, "normal cache update invokes pressure after the grace period");
        var revived = Key(0);
        Assert(IsFading(Data(wall, revived)), "cadence fixture selects the coordinate that will be refreshed");
        Tick(1121); Apply(wall, revived);
        var pending = RetiringKeys(wall);
        for (int tick = 1126; tick <= 1144; tick += 6)
        {
            Sample(tick);
            Assert(Retiring(wall) == 2 && RetiringKeys(wall).SetEquals(pending),
                $"pressure does not run again before 30 ticks ({tick})");
        }
        Sample(1150);
        int later = 0;
        foreach (var entry in Entries(wall)) if (IsFading(entry.Value) && Start(entry.Value) == 1150) later++;
        Assert(Retiring(wall) == 3 && later == 1 && !IsFading(Data(wall, revived)),
            "the next 30-tick check fills only the retirement deficit, respecting refreshed grace");
        Sample(1150);
        Assert(Retiring(wall) == 3, "duplicate cache updates do not multiply retirements");
        for (int tick = 1156; tick <= 1306; tick += 6) Sample(tick);
        Assert(Count(wall) == Target(wall) + 1 && Retiring(wall) == 1,
            "completed early tails leave only the later retirement pending");
        Sample(1312);
        Assert(Count(wall) == Target(wall) && Retiring(wall) == 0 && Contains(wall, revived)
            && Data(wall, revived).StartTick == 1121,
            "repeated updates converge exactly to target and keep the refreshed lifetime");

        Reset(); Fill(wall, Target(wall) + 3);
        for (int i = Target(wall); i < Target(wall) + 2; i++)
        {
            var key = Key(i); Tile tile = Main.tile[key.x, key.y];
            if (wall) tile.WallType = 0; else tile.HasTile = false;
        }
        var expiredKey = Key(Target(wall) + 2);
        TileGlowData expired = Data(wall, expiredKey); expired.Duration = 199; Store(wall, expiredKey, expired);
        Sample(1200);
        Assert(Count(wall) == Target(wall) && Retiring(wall) == 0,
            "invalid and expired entries are removed before calculating excess");
    }

    private static void RefreshAndDisplayedTail(bool wall)
    {
        scenario = wall ? "wall refresh and display" : "foreground refresh and display";
        Reset(true); Fill(wall, Target(wall) + 1);
        for (int tick = 1000; tick <= 1180; tick += 6) Sample(tick);
        var key = Key(0);
        TileGlowData before = Data(wall, key);
        Assert(IsFading(before) && Start(before) == 1120, "refresh fixture is halfway through its pressure fade");
        Tick(1183); float displayed = Display(wall, key); Apply(wall, key);
        TileGlowData refreshed = Data(wall, key);
        Assert(!IsFading(refreshed) && Start(refreshed) == 0 && refreshed.StartTick == 1183 && refreshed.Duration == 1500
            && !refreshed.IsExpired(2683) && refreshed.IsExpired(2684) && Near(Strength(refreshed, 1183), 1f),
            "a rehit cancels pressure and restores the full normal duration and natural strength");
        Assert(displayed > 0f && Near(Display(wall, key), displayed)
            && Field<Vector4>(refreshed, "DrawState") == Field<Vector4>(before, "DrawState")
            && Field<int>(refreshed, "DrawTick") == Field<int>(before, "DrawTick")
            && Field<int>(refreshed, "RampUpStartTick") == Field<int>(before, "RampUpStartTick")
            && Field<float>(refreshed, "RampUpDuration") == Field<float>(before, "RampUpDuration"),
            "a between-sample rehit preserves displayed history and the original intro");
        Tick(1186); float boundary = Display(wall, key); Sample(1186);
        Assert(Near(Display(wall, key), boundary), "the first post-rehit cache boundary remains continuous");
        for (int tick = 1192; tick <= 1282; tick += 6) Sample(tick);
        Assert(Contains(wall, key) && !IsFading(Data(wall, key)) && Data(wall, key).StartTick == 1183,
            "the former pressure deadline cannot remove the revived entry");

        Reset(true); Fill(wall, Target(wall) + 1);
        for (int tick = 1000; tick <= 1120; tick += 6) Sample(tick);
        Assert(IsFading(Data(wall, key)), "tail fixture enters pressure through the normal cache update");
        float maximumJump = 0f, beforeRemoval = 0f;
        for (int tick = 1121; tick <= 1282; tick++)
        {
            Tick(tick);
            if ((tick - 1000) % 6 != 0) continue;
            float prior = Display(wall, key);
            Sample(tick);
            if (tick <= 1276) maximumJump = Math.Max(maximumJump, Math.Abs(Display(wall, key) - prior));
            if (tick == 1276)
                Assert(Contains(wall, key) && !Data(wall, key).IsExpired(tick), "entry survives through the inclusive fade tail");
            if (tick == 1282) beforeRemoval = prior;
        }
        Console.WriteLine($"Capacity display diagnostic: layer={(wall ? "wall" : "tile")}, "
            + $"maxBoundaryJump={maximumJump:R}, lastCachedOpacity={beforeRemoval:R}.");
        Assert(maximumJump < Epsilon && beforeRemoval < 1f / 255f && !Contains(wall, key) && Display(wall, key) == 0f,
            "pressure uses continuous cache boundaries and removes the entry only below visible alpha");
    }

    private static void LayerAndLifecycleIsolation()
    {
        scenario = "layer and lifecycle isolation";
        Reset(); Fill(false, Target(false) + 2); Fill(true, Target(true)); Sample(1200);
        Assert(Retiring(false) == 2 && Retiring(true) == 0 && Count(true) == Target(true),
            "foreground excess cannot pressure a wall layer at target");
        Reset(); Fill(false, Target(false)); Fill(true, Target(true) + 3); Sample(1200);
        Assert(Retiring(false) == 0 && Retiring(true) == 3 && Count(false) == Target(false),
            "wall excess cannot pressure a foreground layer at target");

        Reset(); Fill(false, Target(false) + 2); Fill(true, Target(true) + 3); Sample(1200);
        var selectedTiles = RetiringKeys(false);
        ClearWalls();
        Assert(Count(true) == 0 && RetiringKeys(false).SetEquals(selectedTiles),
            "wall clear leaves foreground retirements intact");
        Tick(1000); Fill(true, Target(true) + 3);
        Tick(1200); Manager.GetMethod("UpdateWallGlows", Hidden).Invoke(null, null);
        Assert(Retiring(true) == 3, "wall clear resets its pressure cadence for same-tick reuse");
        foreach (Action unload in new Action[] { Instance.OnWorldUnload, Instance.Unload })
        {
            unload(); unload();
            Assert(Count(false) == 0 && Count(true) == 0
                && ((IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null)).Count == 0
                && (int)Manager.GetProperty("WallVisibleCount", Hidden).GetValue(null) == 0,
                "unload clears both active layers and their caches, and is repeatable");
            Tick(1000); Fill(false, Target(false) + 2); Fill(true, Target(true) + 3); Sample(1200);
            Assert(Retiring(false) == 2 && Retiring(true) == 3,
                "unload resets both pressure clocks so a new world can reuse the same tick");
        }
        Reset(); Main.dedServ = true; Main.netMode = NetmodeID.Server;
        Fill(false, Target(false) + 2); Fill(true, Target(true) + 3);
        TileGlowManager.ApplyGlowInRadius(new Vector2(1000f), 400f);
        Tick(1200); Instance.PreUpdatePlayers();
        Assert(Count(false) == Target(false) + 2 && Count(true) == Target(true) + 3
            && Retiring(false) == 2 && Retiring(true) == 3
            && ((IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null)).Count == 0
            && (int)Manager.GetProperty("WallVisibleCount", Hidden).GetValue(null) == 0
            && ((IList)Manager.GetField("edgeLights", Hidden).GetValue(null)).Count == 0
            && ((IList)Manager.GetField("shimmerTiles", Hidden).GetValue(null)).Count == 0,
            "dedicated-server applications retain capped lifetimes and pressure retirement without visual sources");
        Main.dedServ = false; Main.netMode = NetmodeID.SinglePlayer;
    }

    private static void TwoBurstHeadroom()
    {
        scenario = "two radius-400 bursts";
        Reset(true); Fill(false, 4096); Fill(true, 2048);
        var bursts = new List<HashSet<(int x, int y)>>();
        foreach (int centerX in new[] { 70, 170 })
        {
            var expected = new HashSet<(int x, int y)>();
            for (int x = centerX - 25; x <= centerX + 25; x++)
            for (int y = 115; y <= 165; y++)
            {
                int dx = x - centerX, dy = y - 140;
                if (dx * dx + dy * dy > 25 * 25) continue;
                Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Tables; tile.WallType = 1;
                expected.Add((x, y));
            }
            bursts.Add(expected);
            Tick(1000 + bursts.Count * 10);
            TileGlowManager.ApplyGlowInRadius(new Vector2(centerX * 16f + 8f, 140 * 16f + 8f), 400f);
            bool admitted = true;
            foreach (var key in expected)
                admitted &= Contains(false, key) && Contains(true, key)
                    && Data(false, key).StartTick == (int)Main.GameUpdateCount
                    && Data(true, key).StartTick == (int)Main.GameUpdateCount;
            Assert(expected.Count == 1961 && admitted, $"actual burst {bursts.Count} admits all 1961 eligible foreground and wall cells");
        }
        Sample(1026);
        int drawn = 0;
        foreach (object entry in (IList)Manager.GetProperty("VisibleTiles", Hidden).GetValue(null))
            if (!Field<bool>(entry, "Fringe")) drawn++;
        Assert(Count(false) == 8018 && Count(true) == 5970 && Retiring(false) == 0 && Retiring(true) == 0
            && drawn == 8018 && (int)Manager.GetProperty("WallVisibleCount", Hidden).GetValue(null) == 5970,
            "two radius-400 bursts on top of the former caps are all kept and, in view, all drawn");
        Sample(1146);
        Assert(Count(false) == 8018 && Count(true) == 5970 && Retiring(false) == 4434 && Retiring(true) == 4178,
            "burst excess starts independent gradual retirements after the fresh grace period");
        var tileRetirements = RetiringKeys(false); var wallRetirements = RetiringKeys(true);
        int nativeDraws = (int)Manager.GetField("NativeTintCount", Hidden).GetValue(null);
        int materialDraws = (int)Manager.GetField("FrostMaterialDrawCount", Hidden).GetValue(null);
        for (int i = 0; i < 100; i++)
        {
            Display(false, Key(i)); Display(true, Key(i));
        }
        Assert(RetiringKeys(false).SetEquals(tileRetirements) && RetiringKeys(true).SetEquals(wallRetirements)
            && (int)Manager.GetField("NativeTintCount", Hidden).GetValue(null) == nativeDraws
            && (int)Manager.GetField("FrostMaterialDrawCount", Hidden).GetValue(null) == materialDraws,
            "cached draw queries do not select retirements or submit new draw work");
        for (int tick = 1152; tick <= 1308; tick += 6) Sample(tick);
        Assert(Count(false) == 3584 && Count(true) == 1792 && Retiring(false) == 0 && Retiring(true) == 0,
            "both burst layers converge exactly to their own soft targets");
        Console.WriteLine("Capacity burst diagnostic: baseline=4096/2048, two disks=1961+1961, peak=8018/5970, settled=3584/1792.");
    }

    private static void TailRecoveryAndReducedPressure(bool wall)
    {
        scenario = wall ? "wall tail recovery" : "foreground tail recovery";
        Reset(true); Apply(wall, Key(0));
        for (int tick = 1000; tick <= 1204; tick += 6) Sample(tick);
        Store(wall, Key(0), Pressure(Data(wall, Key(0)), 1204));
        for (int tick = 1210; tick <= 1348; tick += 6) Sample(tick);
        Assert(IsFading(Data(wall, Key(0))) && Strength(Data(wall, Key(0)), 1348) == 0f,
            "existing pressure continues below target through the smoothing tail");
        Tick(1351); float before = Display(wall, Key(0)); Apply(wall, Key(0));
        Assert(!IsFading(Data(wall, Key(0))) && Data(wall, Key(0)).StartTick == 1351
            && Near(before, Display(wall, Key(0))), "a tail rehit restores normal lifetime without changing current display");
        Sample(1366); Sample(1372);
        Assert(Contains(wall, Key(0)) && !IsFading(Data(wall, Key(0))) && Display(wall, Key(0)) > 0f,
            "tail rehit survives the old deadline even after a skipped cache sample");

        Reset(true); Apply(wall, Key(0)); Sample(1100);
        Store(wall, Key(0), Pressure(Data(wall, Key(0)), 1100));
        Sample(1260);
        Assert(!Contains(wall, Key(0)) && Display(wall, Key(0)) == 0f,
            "a long skipped sample cannot resurrect an expired pressure entry");
    }

    private static void FullCapUpdateCost()
    {
        scenario = "bounded update cost";
        foreach (var limits in new[] { (Tiles: 4096, Walls: 2048), (Tiles: 8192, Walls: 6144) })
        {
            Reset(true); Fill(false, limits.Tiles, duration: 5000); Fill(true, limits.Walls, duration: 5000);
            for (int tick = 1000; tick <= 1078; tick += 6) Sample(tick);
            var timer = new Stopwatch();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            timer.Start();
            // Finish before any pressure deadline. Both pools stay saturated,
            // including during geometry checks and oldest-first selection.
            for (int i = 0; i < 20; i++) Sample(1084 + i * 6);
            timer.Stop();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert(Tiles.Count == limits.Tiles && Walls.Count == limits.Walls && allocated < 32768,
                $"{limits.Tiles}/{limits.Walls} records remain resident with bounded update allocations");
            Console.WriteLine($"Capacity CPU diagnostic: active={limits.Tiles}/{limits.Walls}, updates=20, "
                + $"mean={timer.Elapsed.TotalMilliseconds / 20:F3}ms, allocated={allocated}B, no GPU or FPS measurement.");
        }
    }

    public static void Run()
    {
        passed = 0;
        Tilemap savedTiles = Main.tile;
        int savedX = Main.maxTilesX, savedY = Main.maxTilesY, savedWidth = Main.screenWidth, savedHeight = Main.screenHeight;
        Vector2 savedCamera = Main.screenPosition; var savedView = Main.GameViewMatrix;
        bool savedServer = Main.dedServ, savedMenu = Main.gameMenu;
        int savedMode = Main.netMode;
        bool savedSolid = Main.tileSolid[TileID.Tables], savedTop = Main.tileSolidTop[TileID.Tables];
        object savedTick = Clock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), Hidden, null,
                new object[] { (ushort)256, (ushort)256 }, null);
            Reset(); Contract(); SharedFade();
            foreach (bool wall in new[] { false, true })
            {
                SelectionAndGrace(wall);
                PendingRetirements(wall);
                UpdateCadenceAndCleanup(wall);
                RefreshAndDisplayedTail(wall);
                TailRecoveryAndReducedPressure(wall);
            }
            LayerAndLifecycleIsolation(); TwoBurstHeadroom();
            FullCapUpdateCost();
            Console.WriteLine($"Completed {passed} frost capacity checks (installed engine, state and cache only).");
        }
        finally
        {
            TileGlowManager.ClearAllGlows();
            Main.tile = savedTiles; Main.maxTilesX = savedX; Main.maxTilesY = savedY;
            Main.screenWidth = savedWidth; Main.screenHeight = savedHeight; Main.screenPosition = savedCamera;
            Main.GameViewMatrix = savedView; Main.dedServ = savedServer; Main.gameMenu = savedMenu;
            Main.netMode = savedMode;
            Main.tileSolid[TileID.Tables] = savedSolid; Main.tileSolidTop[TileID.Tables] = savedTop;
            Clock.SetValue(null, savedTick);
        }
    }
}
