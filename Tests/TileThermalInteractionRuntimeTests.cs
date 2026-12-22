using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Compiled manager entrypoints and in-memory packet readers. No full AI, GPU,
// sockets, content registration, native hooks or ClearAllHeat side effects.
internal static class TileThermalInteractionRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const float Epsilon = 0.000002f;
    private static readonly Type HeatManager = typeof(TileHeatManager), FrostManager = typeof(TileGlowManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static IDictionary Heat => (IDictionary)HeatManager.GetField("heatedTiles", All).GetValue(null);
    private static IDictionary Frost => (IDictionary)FrostManager.GetField("glowingTiles", All).GetValue(null);
    private static IDictionary Walls => (IDictionary)FrostManager.GetField("wallGlows", All).GetValue(null);
    private static IDictionary HeatVisuals => (IDictionary)HeatManager.GetField("visualHeatStates", All).GetValue(null);
    private static TileGlowData Cold => (TileGlowData)Frost[(100, 100)];
    private static TileGlowData Wall => Field<TileGlowData>(Walls[(100, 100)], "Glow");
    private static TileHeatData Hot => (TileHeatData)Heat[(100, 100)];
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Tick(int tick) => Clock.SetValue(null, Convert.ChangeType(tick, Clock.FieldType));
    private static void Role(int mode) { Main.netMode = mode; Main.dedServ = mode == NetmodeID.Server; }
    private static bool Near(float a, float b) => Math.Abs(a - b) <= Epsilon;
    private static float Chill(TileGlowData data, int tick) => (float)typeof(TileGlowData)
        .GetMethod("GetChillStrength", All, null, new[] { typeof(int) }, null).Invoke(data, new object[] { tick });
    private static float HeatStrength() => (float)HeatManager.GetMethod("GetCurrentHeatStrength", All,
        null, new[] { typeof(int), typeof(int) }, null).Invoke(null, new object[] { 100, 100 });
    private static void ApplyHeat(float distance = 0f) => TileHeatManager.ApplyHeatToTile(100, 100, distance, 64f, owner: 0, damage: 50);
    private static void ApplyCold(float distance = 0f) => TileGlowManager.ApplyGlowToTile(100, 100, distance, 64f);
    private static void AdvanceHeatVisuals() => HeatManager.GetMethod("UpdateVisualHeatStates", All).Invoke(null, null);
    private static bool Damaging() => (bool)HeatManager.GetMethod("HasExactHeatInArea", All,
        null, new[] { typeof(Rectangle), typeof(int), typeof(float) }, null).Invoke(null,
            new object[] { new Rectangle(1600, 1600, 16, 16), 0, TileHeatManager.HeatDamageIntensityThreshold });
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"FAIL: thermal: {message}; tick={Main.GameUpdateCount}, mode={Main.netMode}, "
                + $"heat={Heat.Count}, frost={Frost.Count}, walls={Walls.Count}, heatStrength={HeatStrength():R}.");
        checks++;
        Console.WriteLine("PASS: thermal: " + message);
    }

    private static void Reset(ushort type = TileID.Platforms, int mode = NetmodeID.SinglePlayer, int tick = 1000)
    {
        TileGlowManager.ClearAllGlows(); Heat.Clear(); HeatVisuals.Clear();
        ((IDictionary)HeatManager.GetField("buriedDepthCache", All).GetValue(null)).Clear();
        ((IDictionary)HeatManager.GetField("optimizedHeatChunks", All).GetValue(null))?.Clear();
        HeatManager.GetField("optimizedIndexedVisualStateCount", All).SetValue(null, 0);
        Tile tile = Main.tile[100, 100]; tile.ClearEverything();
        tile.HasTile = true; tile.TileType = type; tile.WallType = WallID.Stone;
        Role(mode); Tick(tick);
    }

    internal static void Run()
    {
        checks = 0;
        using var savedState = new TileThermalFixtureState();
        var savedTiles = Main.tile; var savedSections = Main.sectionManager;
        int savedX = Main.maxTilesX, savedY = Main.maxTilesY, savedMode = Main.netMode;
        bool savedServer = Main.dedServ, savedMenu = Main.gameMenu;
        object savedTick = Clock.GetValue(null);
        bool stoneSolid = Main.tileSolid[TileID.Stone], stoneTop = Main.tileSolidTop[TileID.Stone];
        bool stoneImportant = Main.tileFrameImportant[TileID.Stone];
        bool platformSolid = Main.tileSolid[TileID.Platforms], platformTop = Main.tileSolidTop[TileID.Platforms];
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.sectionManager = null; Main.gameMenu = false;
            Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = false;
            Main.tileFrameImportant[TileID.Stone] = false;
            Main.tileSolid[TileID.Platforms] = Main.tileSolidTop[TileID.Platforms] = true;
            Console.WriteLine($"Thermal fixture: clock={Clock.FieldType.Name}, mod={HeatManager.Assembly.ManifestModule.ModuleVersionId}.");
            foreach (ushort type in new[] { (ushort)TileID.Stone, (ushort)TileID.Platforms })
            {
                bool wallEligible = type == TileID.Platforms;
                Reset(type); ApplyHeat();
                Assert(HeatStrength() == 1f && TileHeatManager.IsTileHeated(100, 100) && Damaging(),
                    $"fresh core heats real terrain and its damage query, type={type}");
                ApplyCold();
                Assert(!Heat.Contains((100, 100)) && HeatStrength() == 0f && !Damaging()
                    && !TileHeatManager.IsTileHeated(100, 100) && Cold.Intensity == 1f
                    && Walls.Contains((100, 100)) == wallEligible,
                    $"cold core removes damaging heat with correct wall eligibility, type={type}");
                ApplyHeat();
                Assert(HeatStrength() == 1f && Cold.Intensity == 0f && Chill(Cold, 1000) == 0f
                    && Field<bool>(Cold, "PressureFading") && (!wallEligible || Wall.Intensity == 0f),
                    $"heat core zeros foreground and eligible wall frost, type={type}");
                Tick(1010); ApplyHeat();
                Assert(Field<int>(Cold, "PressureFadeStartTick") == 1000
                    && (!wallEligible || Field<int>(Wall, "PressureFadeStartTick") == 1000),
                    $"repeated heat does not restart retirement, type={type}");
            }
            CheckSoftEdges();
            CheckVisualTails();
            CheckSnapshotCoexistence();
            CheckOrderedPackets();
            CheckCapacityCooling();
            CheckFastUpdatePasses();
            CheckSharedSweep();
            Console.WriteLine($"Completed {checks} thermal interaction checks (no GPU or sockets).");
        }
        finally
        {
            Main.tile = savedTiles; Main.sectionManager = savedSections;
            Main.maxTilesX = savedX; Main.maxTilesY = savedY;
            Main.netMode = savedMode; Main.dedServ = savedServer; Main.gameMenu = savedMenu;
            Main.tileSolid[TileID.Stone] = stoneSolid; Main.tileSolidTop[TileID.Stone] = stoneTop;
            Main.tileFrameImportant[TileID.Stone] = stoneImportant;
            Main.tileSolid[TileID.Platforms] = platformSolid; Main.tileSolidTop[TileID.Platforms] = platformTop;
            Clock.SetValue(null, savedTick);
        }
    }

    private static void CheckSoftEdges()
    {
        Reset(); ApplyHeat(); ApplyCold(56f);
        const float softChill = 0.36875f; // 0.875 radius: 0.7375 spatial strength times 0.5 boundary weight.
        Assert(Near(Chill(Cold, 1000), softChill) && Near(Hot.Intensity, 1f - softChill)
            && Near(HeatStrength(), 1f - softChill) && Near(Wall.Intensity, 1f),
            "soft frost cools heat once even when foreground and wall both receive it");
        ApplyCold(56f); Tick(1010); ApplyCold(56f);
        Assert(Near(Hot.Intensity, 1f - softChill), "repeated soft frost clamps instead of subtracting again");
        Tick(1020); AdvanceHeatVisuals();
        Assert(Near(Hot.Intensity, 1f - softChill) && Cold.Intensity == 1f,
            "elapsed time and visual updates do not apply another thermal attack");
        ApplyHeat(64f);
        Assert(Hot.Intensity == 1f && HeatStrength() == 1f && Near(Cold.Intensity, 0.3f)
            && Near(Wall.Intensity, 0.3f),
            "same-owner heat restores its retained core but warms frost only by the incoming soft heat");

        Reset(); ApplyCold(); ApplyHeat(32f);
        Assert(Near(Cold.Intensity, 0.15f) && Near(HeatStrength(), 0.85f), "partial heat and existing core frost can coexist");
        float incoming = Chill(new TileGlowData(1000, 1500, 62.72f, 64f), 1000);
        ApplyCold(62.72f);
        Assert(Cold.DistanceFromCenter == 0f && Cold.Intensity == 1f && Wall.Intensity == 1f
            && Near(Hot.Intensity, 1f - incoming) && Damaging(),
            "soft frost cools with new attack strength before preserving an older stronger core");
        MethodInfo intensity = HeatManager.GetMethod("GetHeatIntensity", All, null,
            new[] { typeof(TileHeatData), typeof(int) }, null);
        var reduced = new TileHeatData(1000, 1200, 0f, 64f) { Intensity = 0.4f };
        Assert(Near((float)intensity.Invoke(null, new object[] { reduced, 1000 }), 0.4f)
            && Near((float)intensity.Invoke(null, new object[] { reduced, 2020 }), 0.2f),
            "private heat intensity uses its retained multiplier before and during lifetime fade");
        var full = new TileGlowData(1000, 1500, 0f, 64f);
        var partial = full; partial.Intensity = 0.4f;
        Assert(Near(Chill(partial, 1060), Chill(full, 1060) * 0.4f)
            && Near(partial.AdvanceVisual(1060, 0).W, full.AdvanceVisual(1060, 0).W * 0.4f),
            "retained frost factor scales both logical strength and the visual target");
    }

    private static void CheckVisualTails()
    {
        Reset(); ApplyHeat(); AdvanceHeatVisuals();
        float before = Field<float>(HeatVisuals[(100, 100)], "Intensity");
        ApplyCold();
        Assert(!Heat.Contains((100, 100)) && HeatVisuals.Contains((100, 100))
            && Field<float>(HeatVisuals[(100, 100)], "Intensity") == before,
            "cold core removes logical heat while preserving its current visual cache");
        Tick(1001); AdvanceHeatVisuals();
        float after = Field<float>(HeatVisuals[(100, 100)], "Intensity");
        Assert(after > 0f && after < before, "removed heat smoothly fades on its next visual update");

        Reset(); ApplyCold(); Tick(1060);
        TileGlowData tile = Cold, wall = Wall;
        float tileBefore = tile.AdvanceVisual(1060, 0).W, wallBefore = wall.AdvanceVisual(1060, 0).W;
        Frost[(100, 100)] = tile;
        object wallState = Walls[(100, 100)]; wallState.GetType().GetField("Glow", All).SetValue(wallState, wall);
        Walls[(100, 100)] = wallState; ApplyHeat();
        tile = Cold; wall = Wall;
        Assert(tile.AdvanceVisual(1060, 0).W == tileBefore && wall.AdvanceVisual(1060, 0).W == wallBefore
            && Chill(tile, 1060) == 0f && Chill(wall, 1060) == 0f,
            "zeroed frost keeps the displayed sample while logical chill ends immediately");
        float decay = (float)Math.Exp(-1d);
        Assert(Near(tile.AdvanceVisual(1072, 0).W, tileBefore * decay)
            && Near(wall.AdvanceVisual(1072, 0).W, wallBefore * decay),
            "zeroed foreground and wall frost use the twelve-tick visual smoothing constant");
        Role(NetmodeID.Server); Tick(1216);
        FrostManager.GetMethod("UpdateServerFrostState", All).Invoke(null, new object[] { true });
        Assert(Frost.Count == 1 && Walls.Count == 1, "zeroed frost remains through the inclusive 156-tick retirement endpoint");
        Tick(1217); FrostManager.GetMethod("UpdateServerFrostState", All).Invoke(null, new object[] { true });
        Assert(Frost.Count == 0 && Walls.Count == 0, "zeroed frost retires after 156 ticks on both layers");
    }

    private static void CheckSnapshotCoexistence()
    {
        Reset(mode: NetmodeID.Server); ApplyHeat(); ApplyCold(56f); Tick(1100);
        TileHeatData serverHeat = Hot; TileGlowData serverCold = Cold, serverWall = Wall;
        IList captured = (IList)FrostManager.GetMethod("CaptureFrostSnapshot", All).Invoke(null, null);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write((byte)3); writer.Write((ushort)captured.Count);
            foreach (object entry in captured)
                entry.GetType().GetMethod("Write", All).Invoke(entry, new object[] { writer, 1100 });
        }
        TileGlowManager.ClearAllGlows(); Role(NetmodeID.MultiplayerClient); Tick(50);
        TileHeatData clientHeat = serverHeat; clientHeat.StartTick = -50;
        Heat[(100, 100)] = clientHeat;
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        TileGlowNetworking.HandlePacket(reader, 0);
        Assert(Cold.StartTick == -50 && Wall.StartTick == -50
            && Cold.Intensity == serverCold.Intensity && Wall.Intensity == serverWall.Intensity
            && Near(Chill(Cold, 50), Chill(serverCold, 1100)) && Near(Chill(Wall, 50), Chill(serverWall, 1100)),
            "rebased snapshot restores retained coexistence exactly once without another heat clamp");
        Assert(Hot.Equals(clientHeat), "snapshot import is not a frost attack and never cools existing heat");
        TileGlowData first = Cold; stream.Position = 0; TileGlowNetworking.HandlePacket(reader, 0);
        Assert(Cold.Equals(first) && Hot.Equals(clientHeat), "duplicate snapshot leaves live frost and heat unchanged");
        Tick(60); ApplyHeat();
        Assert(Cold.Intensity == 0f && Wall.Intensity == 0f, "heat received after snapshot still weakens both imported layers");
    }

    private static void CheckOrderedPackets()
    {
        bool[] heat = { true, false, true, false, true, false };
        float[] distances = { 0f, 56f, 64f, 0f, 0f, 62.72f };
        var expected = new List<float[]>();
        foreach (int role in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
        {
            int origin = role == NetmodeID.Server ? 4000 : 50;
            Reset(mode: role, tick: origin);
            for (int i = 0; i < heat.Length; i++)
            {
                Tick(origin + i / 2 * 10);
                Vector2 center = new Vector2(1608f - distances[i], 1608f);
                if (role == NetmodeID.Server)
                {
                    if (heat[i]) TileHeatManager.ApplyHeatInRadius(center, 64f, 1200, 0, 50);
                    else TileGlowManager.ApplyGlowInRadius(center, 64f, 1500);
                }
                else
                {
                    using var stream = new MemoryStream();
                    using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                    {
                        writer.Write((byte)0); writer.Write(center.X); writer.Write(center.Y); writer.Write(64f);
                        writer.Write(heat[i] ? 1200 : 1500);
                        if (heat[i]) { writer.Write(0); writer.Write(50); }
                        writer.Write(4000 + i / 2 * 10);
                    }
                    stream.Position = 0; using var reader = new BinaryReader(stream);
                    if (heat[i]) TileHeatNetworking.HandlePacket(reader, 0);
                    else TileGlowNetworking.HandlePacket(reader, 0);
                }
                float[] actual = SampleState();
                if (role == NetmodeID.Server) expected.Add(actual);
                else
                {
                    bool same = actual.Length == expected[i].Length;
                    for (int j = 0; j < actual.Length; j++) same &= Near(actual[j], expected[i][j]);
                    Assert(same, $"ordered server/client event {i + 1} matches on rebased clocks, "
                        + $"expected=[{string.Join(",", expected[i])}], actual=[{string.Join(",", actual)}]");
                }
            }
        }
    }

    private static void CheckCapacityCooling()
    {
        Reset(TileID.Stone, NetmodeID.Server);
        Tile target = Main.tile[100, 100]; target.WallType = 0;
        int former = (int)FrostManager.GetField("FormerMaximumActiveTiles", All).GetRawConstantValue();
        for (int i = 0; i < former; i++)
            Frost[(i % 128, i / 128)] = new TileGlowData(1000, 1500, 0f, 64f);
        ApplyHeat();
        Assert(Damaging() && !Frost.Contains((100, 100)), "full cache fixture has fresh damaging heat outside frost entries");
        ApplyCold();
        Assert(!Damaging() && !Heat.Contains((100, 100)) && Frost.Contains((100, 100))
            && Frost.Count == former + 1 && Walls.Count == 0,
            "past the former foreground cap, frost still cools heat and is still admitted");
    }

    // The DEBUG heat passes (Tiles/TileGlow/HeatTileSweep.cs, HeatVisualSweep.cs)
    // against the originals on the same heated ground with the camera over it.
    private static void CheckFastUpdatePasses()
    {
        Type mode = HeatManager.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        bool saved = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        void Debug(bool on) { if ((bool)mode.GetProperty("Enabled", All).GetValue(null) != on) mode.GetMethod("Toggle", All).Invoke(null, null); }
        // "Debug" above is the rework that is now always on (ThermalRework). Its
        // second round (the DEBUG button work of 2026-11-19 and 11-20, always on
        // since 11-21) is off for those comparisons and on for the ones after.
        bool savedButton = (bool)mode.GetProperty("SecondEnabled", All).GetValue(null);
        void Button(bool on) { if ((bool)mode.GetProperty("SecondEnabled", All).GetValue(null) != on) mode.GetMethod("ToggleSecond", All).Invoke(null, null); }
        Button(false);
        // The third round (on the DEBUG button through 2026-11-21, kept since: ThermalRework.Third)
        // is off until the checks made for it.
        Type fastType = HeatManager.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        bool savedFast = (bool)fastType.GetProperty("ThirdEnabled", All).GetValue(null);
        void Fast(bool on) { if ((bool)fastType.GetProperty("ThirdEnabled", All).GetValue(null) != on) fastType.GetMethod("ToggleThird", All).Invoke(null, null); }
        Fast(false);
        MethodInfo updateTiles = HeatManager.GetMethod("UpdateHeatedTiles", All);
        MethodInfo updateField = HeatManager.GetMethod("UpdateHeatVisualField", All);
        MethodInfo clearField = HeatManager.GetMethod("ClearHeatVisualField", All);
        var hasAirAbove = (Func<int, int, bool>)Delegate.CreateDelegate(typeof(Func<int, int, bool>), HeatManager.GetMethod("HasAirAbove", All));
        var instance = new TileHeatManager();
        Vector2 savedCamera = Main.screenPosition;
        int savedWidth = Main.screenWidth, savedHeight = Main.screenHeight, savedX = Main.maxTilesX, savedY = Main.maxTilesY;
        var savedTiles = Main.tile; var savedView = Main.GameViewMatrix; var savedRand = Main.rand; Player savedPlayer = Main.player[0];
        var lights = new Dictionary<Vector2, Vector3>();
        double particleChance = 0; int embers = 0;
        using var lightFixture = new MonoMod.RuntimeDetour.Hook(typeof(Lighting).GetMethod("AddLight", new[] { typeof(Vector2), typeof(Vector3) }),
            (Action<Vector2, Vector3>)((position, color) => lights[position] = color));
        using var particleFixture = new MonoMod.RuntimeDetour.Hook(HeatManager.GetMethod("SpawnHeatSurfaceParticles", All),
            (Action<int, int, float, float, Color, float>)((x, y, intensity, distance, color, chance) => { if (hasAirAbove(x, y)) particleChance += chance; }));
        using var emberFixture = new MonoMod.RuntimeDetour.Hook(HeatManager.GetMethod("SpawnFallingTileEmber", All),
            (Func<int, int, TileHeatData, bool>)((x, y, data) => { embers++; return true; }));
        void View(int width, int height)
        {
            Main.screenWidth = width; Main.screenHeight = height;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            Main.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, width, height));
        }
        void Begin(bool debug, int left, int right, int top, int bottom, int start, Func<int, int, int> duration, int owner = -1, int damage = 0)
        {
            Debug(debug); Heat.Clear(); HeatVisuals.Clear(); clearField.Invoke(null, null);
            ((IDictionary)HeatManager.GetField("buriedDepthCache", All).GetValue(null)).Clear();
            ((IDictionary)HeatManager.GetField("optimizedHeatChunks", All).GetValue(null)).Clear();
            HeatManager.GetField("optimizedIndexedVisualStateCount", All).SetValue(null, 0);
            Tick(start);
            for (int x = left; x < right; x++)
            for (int y = top; y < bottom; y++)
                if (Main.tile[x, y].HasTile)
                    TileHeatManager.ApplyHeatToTile(x, y, (x + y) % 7 * 10f, 100f, duration(x, y), owner, damage);
        }
        void Step(int tick) { lights.Clear(); Tick(tick); updateTiles.Invoke(instance, null); AdvanceHeatVisuals(); updateField.Invoke(null, null); }
        Dictionary<(int, int), float> Floats(string name)
        {
            var result = new Dictionary<(int, int), float>();
            foreach (DictionaryEntry entry in (IDictionary)HeatManager.GetField(name, All).GetValue(null))
                result[((int, int))entry.Key] = (float)entry.Value;
            return result;
        }
        Dictionary<(int, int), float> States(string name)
        {
            var result = new Dictionary<(int, int), float>();
            foreach (DictionaryEntry entry in HeatVisuals) result[((int, int))entry.Key] = Field<float>(entry.Value, name);
            return result;
        }
        Dictionary<(int, int), float> Sources()
        {
            var result = new Dictionary<(int, int), float>();
            foreach (object source in (IList)HeatManager.GetField("heatHazardFogSources", All).GetValue(null))
                result[(Field<int>(source, "X"), Field<int>(source, "Y"))] = Field<float>(source, "Strength");
            return result;
        }
        // The largest difference inside what the original builds; a value only
        // one side has counts in full.
        double Worst(Dictionary<(int, int), float> original, Dictionary<(int, int), float> fast, Rectangle area)
        {
            double worst = 0;
            foreach (var pair in original)
                if (area.Contains(pair.Key.Item1, pair.Key.Item2)) worst = Math.Max(worst, Math.Abs(pair.Value - fast.GetValueOrDefault(pair.Key)));
            foreach (var pair in fast)
                if (area.Contains(pair.Key.Item1, pair.Key.Item2) && !original.ContainsKey(pair.Key)) worst = Math.Max(worst, Math.Abs(pair.Value));
            return worst;
        }
        object[] routeArguments = new object[3];
        MethodInfo route = HeatManager.GetMethod("TryGetHeatRoute", All);
        bool Routed(int x, int y, out bool buried)
        {
            routeArguments[0] = x; routeArguments[1] = y; routeArguments[2] = false;
            bool routed = (bool)route.Invoke(null, routeArguments);
            buried = (bool)routeArguments[2];
            return routed;
        }
        try
        {
            Main.rand = new Terraria.Utilities.UnifiedRandom(4210);
            Main.maxTilesX = 400; Main.maxTilesY = 300;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)400, (ushort)300 }, null);
            Reset(TileID.Stone, NetmodeID.SinglePlayer, 1000);
            Main.tile[100, 100].ClearEverything();
            for (int x = 0; x < 400; x++)
            for (int y = 30; y < 300; y++)
                if (x % 16 >= 5 || y % 16 >= 4) { Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
            HeatManager.GetMethod("InitializeOptimizedTileHeatRenderer", All).Invoke(null, null);

            // The same history through both, compared while the glow is rising,
            // while it is steady, while it fades and after the heat has expired.
            View(480, 320); Main.screenPosition = new Vector2(1200f, 800f);
            int[] marks = { 57, 129, 337, 641 };
            var field = new Dictionary<(int, int), float>[2][]; var intensity = new Dictionary<(int, int), float>[2][];
            var reveal = new Dictionary<(int, int), float>[2][]; var sources = new Dictionary<(int, int), float>[2];
            var lightMaps = new Dictionary<Vector2, Vector3>[2]; var particles = new double[2];
            var coats = new Dictionary<(int, int), float>[2];
            MethodInfo layerArtwork = HeatManager.GetMethod("SampleLayerHeatArtwork", All);
            Rectangle area = default;
            for (int run = 0; run < 2; run++)
            {
                field[run] = new Dictionary<(int, int), float>[marks.Length]; intensity[run] = new Dictionary<(int, int), float>[marks.Length];
                reveal[run] = new Dictionary<(int, int), float>[marks.Length];
                Begin(run == 1, 60, 130, 30, 90, 3000, (x, y) => 400 + (x * 3 + y) % 200);
                Step(3001);
                // The screen. Past it the original has no artwork from the heat
                // beyond its 160 px margin, where DEBUG, built to 320, does.
                if (run == 0)
                {
                    area = (Rectangle)HeatManager.GetField("heatVisualBuilt", All).GetValue(null);
                    area.Inflate(-10, -10);
                }
                particleChance = 0;
                for (int t = 2; t <= 641; t++)
                {
                    Step(3000 + t);
                    if (t == 58) lightMaps[run] = new Dictionary<Vector2, Vector3>(lights);
                    if (t == 300) particles[run] = particleChance;
                    if (t == 57) sources[run] = Sources();
                    int mark = Array.IndexOf(marks, t);
                    if (mark < 0) continue;
                    field[run][mark] = Floats("heatVisualCurrent");
                    intensity[run][mark] = States("Intensity"); reveal[run][mark] = States("Reveal");
                    if (mark != 1) continue;
                    // What object and wall sprites are coated with (TryGetObjectHeat).
                    coats[run] = new Dictionary<(int, int), float>();
                    for (int x = area.Left; x < area.Right; x++)
                    for (int y = area.Top; y < area.Bottom; y++)
                        coats[run][(x, y)] = (float)layerArtwork.Invoke(null, new object[] { x, y, false });
                }
            }
            double worstCoat = Worst(coats[0], coats[1], area);
            float strongest = 0f; foreach (float value in coats[0].Values) strongest = Math.Max(strongest, value);
            Console.WriteLine($"Heat DEBUG vs original, sprite coat strength while steady: strongest {strongest:F3}, worst difference {worstCoat:F4}");
            Assert(strongest > 0.3f && worstCoat <= 0.04, "object and wall sprites get the same heat coat");
            string[] names = { "rising", "steady", "fading", "expired" };
            double[] limits = { 0.08, 0.03, 0.08, 0.03 };
            for (int mark = 0; mark < marks.Length; mark++)
            {
                double worstField = Worst(field[0][mark], field[1][mark], area), worstState = Worst(intensity[0][mark], intensity[1][mark], area);
                double worstReveal = Worst(reveal[0][mark], reveal[1][mark], area);
                Console.WriteLine($"Heat DEBUG vs original, {names[mark]} (tick {marks[mark]}): field {worstField:F4}, intensity {worstState:F4}, reveal {worstReveal:F4}, states {intensity[0][mark].Count} and {intensity[1][mark].Count}");
                Assert(worstField <= limits[mark] && worstState <= limits[mark] && worstReveal <= limits[mark],
                    $"{names[mark]} heat: the DEBUG display field and states match the originals within {limits[mark]}");
            }
            Assert(field[0][1].Count > 200 && intensity[0][3].Count > 0, "the comparison saw real glow, and states still fading after the heat expired");
            double worstSource = Worst(sources[0], sources[1], area);
            Console.WriteLine($"Heat DEBUG vs original, hazard sources {sources[0].Count} and {sources[1].Count}: worst {worstSource:F4}");
            Assert(sources[0].Count > 0 && worstSource <= 0.03, "the hazard bands have the same sources and strengths");
            double worstLight = 0; int missingLights = 0;
            foreach (var pair in lightMaps[0])
                if (lightMaps[1].TryGetValue(pair.Key, out Vector3 color)) worstLight = Math.Max(worstLight, (pair.Value - color).Length());
                else missingLights++;
            Console.WriteLine($"Heat DEBUG vs original, lights {lightMaps[0].Count} and {lightMaps[1].Count}: worst {worstLight:F4}, missing {missingLights}");
            Assert(lightMaps[0].Count > 0 && missingLights == 0 && worstLight <= 0.05, "every light the original adds is added with the same color");
            Console.WriteLine($"Heat DEBUG vs original, surface particle chance over 300 ticks: {particles[0]:F0} and {particles[1]:F0}");
            Assert(particles[0] > 0 && Math.Abs(particles[1] - particles[0]) <= particles[0] * 0.15, "surface particles are rolled at the original's rate");

            // The last run was DEBUG on, so its route is still in place.
            Begin(true, 60, 130, 30, 90, 4000, (x, y) => 400);
            Step(4001);
            Assert(Routed(85, 49, out bool surfaceBuried) && !surfaceBuried, "a heated surface tile draws as four pieces");
            Assert(Routed(90, 56, out bool deepBuried) && deepBuried, "a heated buried tile draws as one piece");
            Assert(!Routed(57, 40, out _) && !Routed(85, 49 + 400, out _), "a tile that is not heated keeps Terraria's own choice");
            Debug(false);
            Assert(!Routed(85, 49, out _), "with DEBUG off nothing is routed");

            // Camera: inside the built margin nothing rebuilds, past it the field
            // does, and only a jump off the built area rebuilds every layer.
            Debug(true);
            FieldInfo visualTick = HeatManager.GetField("heatVisualTick", All), artworkTick = HeatManager.GetField("heatArtworkTick", All);
            View(480, 320); Heat.Clear(); HeatVisuals.Clear(); clearField.Invoke(null, null);
            Main.screenPosition = new Vector2(1200f);
            Tick(5100); updateField.Invoke(null, null);
            Assert((int)visualTick.GetValue(null) == 5100, "the display field is built with the camera at rest");
            Main.screenPosition = new Vector2(1200f + 128f, 1200f); Tick(5102); updateField.Invoke(null, null);
            Assert((int)visualTick.GetValue(null) == 5100, "a camera move inside the built margin keeps the field");
            Main.screenPosition = new Vector2(1200f + 300f, 1200f); Tick(5103); updateField.Invoke(null, null);
            Assert((int)visualTick.GetValue(null) == 5103 && (int)artworkTick.GetValue(null) == 5100, "a move past the built margin rebuilds it at once, without the slower layers");
            Main.screenPosition = new Vector2(3000f, 1200f); Tick(5104); updateField.Invoke(null, null);
            Assert((int)artworkTick.GetValue(null) == 5104, "a jump off the built area rebuilds every layer");
            for (int tick = 5105; tick < 5140; tick++) { Tick(tick); updateField.Invoke(null, null); }
            int artworkAt = (int)artworkTick.GetValue(null), bandAt = (int)HeatManager.GetField("heatBandTick", All).GetValue(null);
            Assert(artworkAt > 5120 && bandAt > 5120 && artworkAt != bandAt && (artworkAt - 5104) % 8 != 0 && (bandAt - 5104) % 8 != 0,
                $"artwork and bands keep to their own ticks, apart from the field's (artwork {artworkAt}, bands {bandAt})");

            // Sweep: terrain and lifetime, and the heat field bounds.
            View(320, 240); Main.screenPosition = new Vector2(30000f, 800f);
            Main.player[0] = (Player)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Player));
            Main.player[0].active = true;
            HeatManager.GetField("heatFieldOwnerNeeded", All).SetValue(null, new bool[Main.maxPlayers]);
            HeatManager.GetField("heatFieldBoundsByOwner", All).SetValue(null, new Rectangle[Main.maxPlayers]);
            HeatManager.GetField("heatFieldDamageByOwner", All).SetValue(null, new int[Main.maxPlayers]);
            HeatManager.GetField("tileEmberCountsByOwner", All).SetValue(null, new int[Main.maxPlayers]);
            bool Needed() => ((bool[])HeatManager.GetField("heatFieldOwnerNeeded", All).GetValue(null))[0];
            Rectangle Bounds() => ((Rectangle[])HeatManager.GetField("heatFieldBoundsByOwner", All).GetValue(null))[0];
            Begin(true, 70, 72, 40, 42, 6000, (x, y) => 40, 0, 50);
            Assert(Needed() && Bounds().Contains(70 * 16 + 8, 40 * 16 + 8) && Bounds().Contains(71 * 16 + 8, 41 * 16 + 8),
                "a new application reaches the heat field bounds at once");
            Step(6001);
            { Tile mined = Main.tile[70, 40]; mined.HasTile = false; }
            for (int tick = 6002; tick <= 6016; tick++) Step(tick);
            Assert(!Heat.Contains((70, 40)) && Heat.Contains((71, 40)), "a tile whose terrain is gone leaves within one sweep");
            Assert(!Bounds().Contains(70 * 16 + 8, 40 * 16 + 8 - HeatCollisionOverhangForTest), "and the bounds shrink to what is left");
            for (int tick = 6017; tick <= 6056; tick++) Step(tick);
            Assert(Heat.Count == 0, "expired tiles leave within one sweep");
            Assert(!Needed(), "and with nothing left the bounds are gone");
            { Tile mined = Main.tile[70, 40]; mined.HasTile = true; mined.TileType = TileID.Stone; }

            // Embers per tile: forty tiles with air below, forty without. The
            // caves and terrain make rows at y = 36 (below a cave row) unsuitable,
            // so these rows are built on their own.
            for (int x = 200; x < 240; x++)
            {
                for (int y = 40; y < 44; y++) Main.tile[x, y].ClearEverything();
                for (int y = 60; y < 64; y++) { Tile solid = Main.tile[x, y]; solid.HasTile = true; solid.TileType = TileID.Stone; }
                Tile hanging = Main.tile[x, 40]; hanging.HasTile = true; hanging.TileType = TileID.Stone;
            }
            int Embers(bool debug)
            {
                Debug(debug); Heat.Clear(); HeatVisuals.Clear(); clearField.Invoke(null, null); Tick(7000);
                for (int x = 200; x < 240; x++)
                {
                    TileHeatManager.ApplyHeatToTile(x, 40, 0f, 100f, 100000, 0, 50);
                    TileHeatManager.ApplyHeatToTile(x, 61, 0f, 100f, 100000, 0, 50);
                }
                FieldInfo last = HeatManager.GetField("lastFallingEmberSpawnTick", All);
                embers = 0;
                for (int tick = 7001; tick <= 10000; tick++) { Tick(tick); last.SetValue(null, -1000000); updateTiles.Invoke(instance, null); }
                return embers;
            }
            int originalEmbers = Embers(false), fastEmbers = Embers(true);
            Console.WriteLine($"Heat DEBUG vs original, falling embers over 3000 ticks: {originalEmbers} and {fastEmbers}");
            Assert(originalEmbers > 300 && Math.Abs(fastEmbers - originalEmbers) <= originalEmbers * 0.2, "falling embers spawn at the original's rate");

            // Cost at the tile count of the 2026-11-04 recording: the view moving
            // over about 59,000 heated tiles at full screen size.
            View(1920, 1080);
            int heated = 0;
            var typeSum = new double[5]; var typeCount = new int[5]; var typeWorst = new double[5];
            (double average, double high, double worst) Cost(bool debug)
            {
                Main.screenPosition = new Vector2(1400f, 900f);
                Begin(debug, 10, 390, 30, 200, 20000, (x, y) => 3000);
                heated = Heat.Count;
                for (int tick = 20001; tick <= 20030; tick++) Step(tick);
                var costs = new double[240];
                for (int i = 0; i < costs.Length; i++)
                {
                    Main.screenPosition.X += 6f;
                    long started = Stopwatch.GetTimestamp();
                    Step(20031 + i);
                    costs[i] = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                    if (!debug) continue;
                    int at = 20031 + i, type = (int)HeatManager.GetField("heatVisualTick", All).GetValue(null) == at ? 0
                        : (int)HeatManager.GetField("heatArtworkTick", All).GetValue(null) == at ? 1
                        : (int)HeatManager.GetField("heatBandTick", All).GetValue(null) == at ? 2
                        : (int)HeatManager.GetField("lastHeatSweepTick", All).GetValue(null) == at ? 3 : 4;
                    typeSum[type] += costs[i]; typeCount[type]++; typeWorst[type] = Math.Max(typeWorst[type], costs[i]);
                }
                if (debug)
                    for (int type = 0; type < 5; type++)
                        Console.WriteLine($"  {new[] { "field swap", "artwork swap", "bands", "sweep", "other" }[type]}: {typeCount[type]} ticks, average {typeSum[type] / Math.Max(1, typeCount[type]):F2} ms, worst {typeWorst[type]:F2}");
                double sum = 0; foreach (double cost in costs) sum += cost;
                Array.Sort(costs);
                return (sum / costs.Length, costs[(int)(costs.Length * 0.95)], costs[^1]);
            }
            var before = Cost(false); var after = Cost(true);
            Console.WriteLine($"Heat update with {heated} tiles, moving at 1920x1080: original average {before.average:F2} ms, 95% {before.high:F2}, worst {before.worst:F2}; DEBUG average {after.average:F2} ms, 95% {after.high:F2}, worst {after.worst:F2}");
            Assert(after.average < before.average && after.worst < before.worst, $"the DEBUG passes cost less than the originals with {heated} heated tiles");

            // Past the cell limit the field keeps the tiles around the player, not
            // the top rows of the view (the user, 2026-11-07: as the view widened,
            // "the red heated cloudy part moves to further tiles").
            var shown = Floats("heatVisualCurrent");
            int centerX = (int)(Main.screenPosition.X + 960f) / 16, centerY = (int)(Main.screenPosition.Y + 540f) / 16;
            bool nearCenter = false, topCorner = false;
            for (int dx = -2; dx <= 2; dx++)
            for (int dy = -2; dy <= 2; dy++) nearCenter |= shown.GetValueOrDefault((centerX + dx, centerY + dy)) > 0f;
            for (int dx = 0; dx < 4; dx++)
            for (int dy = 0; dy < 4; dy++) topCorner |= shown.ContainsKey(((int)Main.screenPosition.X / 16 + dx, (int)Main.screenPosition.Y / 16 + dy));
            Assert(shown.Count >= 4000 && nearCenter && !topCorner,
                $"with the cell limit reached, the glow keeps the player's surroundings and leaves the view's far corner ({shown.Count} cells)");

            // The second round (2026-11-19): the glow kept in a grid with no cell limit.
            Dictionary<(int, int), float> Cells()
            {
                var result = new Dictionary<(int, int), float>();
                foreach (object cell in (IEnumerable)HeatManager.GetProperty("HeatMaterialCells", All).GetValue(null))
                    result[(Field<int>(cell, "X"), Field<int>(cell, "Y"))] = Field<float>(Field<object>(cell, "Current"), "Center");
                return result;
            }
            // Where the old limit is not reached, the grid gives the same glow.
            View(480, 320); Main.screenPosition = new Vector2(1200f, 800f);
            var small = new Dictionary<(int, int), float>[2];
            for (int side = 0; side < 2; side++)
            {
                Button(side == 1);
                Begin(true, 80, 110, 50, 75, 40000, (x, y) => 400);
                for (int tick = 40001; tick <= 40129; tick++) Step(tick);
                small[side] = Cells();
            }
            Button(false);
            double worstCell = 0; int glowingCells = 0;
            foreach (var pair in small[0])
            {
                if (pair.Value > 0f) glowingCells++;
                worstCell = Math.Max(worstCell, Math.Abs(pair.Value - small[1].GetValueOrDefault(pair.Key)));
            }
            foreach (var pair in small[1])
                if (!small[0].ContainsKey(pair.Key)) worstCell = Math.Max(worstCell, pair.Value);
            Console.WriteLine($"Heat glow grid vs dictionary, small field: {glowingCells} glowing cells, worst difference {worstCell:F6}");
            Assert(glowingCells > 300 && worstCell < 1e-5, "under the old cell limit, the glow grid gives the same glow as before");

            // A full screen of heated cave: every heated solid tile in view glows.
            View(1920, 1080);
            int Unlit(bool button)
            {
                Button(button);
                Main.screenPosition = new Vector2(1400f, 900f);
                Begin(true, 10, 390, 30, 200, 50000, (x, y) => 3000);
                for (int tick = 50001; tick <= 50040; tick++) Step(tick);
                var cells = Cells();
                int unlit = 0;
                for (int x = 1400 / 16 + 1; x < (1400 + 1920) / 16; x++)
                for (int y = 900 / 16 + 1; y < (900 + 1080) / 16; y++)
                    if (Heat.Contains((x, y)) && cells.GetValueOrDefault((x, y)) <= 0f) unlit++;
                return unlit;
            }
            int unlitBefore = Unlit(false), unlitAfter = Unlit(true);
            Console.WriteLine($"Heated tiles in a full 1920x1080 view with no glow: {unlitBefore} before, {unlitAfter} with the second round");
            Assert(unlitBefore > 1000 && unlitAfter == 0, "with the second round every heated tile in a full screen view glows");
            Button(true);
            var widest = Cost(true);
            Button(false);
            Console.WriteLine($"Heat full screen glow with {heated} tiles, moving at 1920x1080: second round average {widest.average:F2} ms, 95% {widest.high:F2}, worst {widest.worst:F2} (4,096 cell limit: average {after.average:F2}, worst {after.worst:F2})");
            Assert(widest.worst < before.worst, "the full screen glow still costs less than the original passes");

            // DEBUG (2026-11-21): the walk's publish waits for an update whose draw does not
            // redraw Terraria's tiles or walls (TerrariaRedrawRhythm), then keeps that place.
            // One draw per tick here, solid tiles on draws 0, 4, 8... and walls on 1, 5, 9...
            Type rhythm = HeatManager.Assembly.GetType("SariaMod.TileGlow.TerrariaRedrawRhythm", true);
            void Rhythm(ulong frame, ulong solid, ulong wall) => rhythm.GetMethod("SetForTest", All).Invoke(null, new object[] { frame, solid, wall });
            FieldInfo publishedTick = HeatManager.GetField("heatVisualTick", All);
            List<int> Publishes(bool button)
            {
                Button(true); Fast(button);
                Main.screenPosition = new Vector2(1400f, 900f);
                Begin(true, 10, 390, 30, 200, 60000, (x, y) => 3000);
                var ticks = new List<int>();
                int seen = int.MinValue;
                for (int tick = 60001; tick <= 60090; tick++)
                {
                    ulong drawn = (ulong)(tick - 60001);
                    ulong solid = drawn - drawn % 4, wall = drawn % 4 >= 1 ? solid + 1 : drawn >= 3 ? solid - 3 : ulong.MaxValue;
                    Rhythm(drawn, solid, wall);
                    Step(tick);
                    int now = (int)publishedTick.GetValue(null);
                    if (now != seen) { ticks.Add(now); seen = now; }
                }
                Rhythm(0, ulong.MaxValue, ulong.MaxValue);
                return ticks;
            }
            bool Busy(int tick) => (tick - 60000) % 4 <= 1;
            List<int> waited = Publishes(true), plain = Publishes(false);
            Console.WriteLine($"Heat publishes with the redraw rhythm, DEBUG: {string.Join(" ", waited)}; button off: {string.Join(" ", plain)}");
            bool spaced = true, quiet = true;
            for (int i = 2; i < waited.Count; i++) { spaced &= waited[i] - waited[i - 1] == 8; quiet &= !Busy(waited[i]); }
            Assert(waited.Count >= 9 && !Busy(waited[1]) && quiet && spaced && waited[1] - waited[0] <= 10,
                "DEBUG: the heat publish waits at most two ticks for a draw with no tile or wall redraw, then keeps an 8 tick rhythm there");
            bool plainSpaced = true;
            for (int i = 2; i < plain.Count; i++) plainSpaced &= plain[i] - plain[i - 1] == 8;
            Assert(plain.Count >= 10 && plainSpaced && plain[1] - plain[0] == 8, "with the button off the heat publish keeps its plain 8 tick rhythm");
            Fast(false);

            // The buried tiles the graphics card draws in Terraria's place are checked on a real device (HeatGpuGlowGpuTests.cs).
            CheckFrostCost(side => { Debug(side >= 1); Button(side == 2); Fast(side == 2); }, View);
            CheckInteractionCost(side => { Debug(true); Button(side >= 1); Fast(side == 2); });
        }
        finally
        {
            Fast(savedFast);
            Button(savedButton);
            Debug(saved);
            HeatManager.GetMethod("ClearOptimizedTileHeatWorldState", All).Invoke(null, null);
            Heat.Clear(); HeatVisuals.Clear(); clearField.Invoke(null, null);
            Main.screenPosition = savedCamera; Main.screenWidth = savedWidth; Main.screenHeight = savedHeight;
            Main.tile = savedTiles; Main.maxTilesX = savedX; Main.maxTilesY = savedY;
            Main.GameViewMatrix = savedView; Main.rand = savedRand; Main.player[0] = savedPlayer;
        }
    }

    private const int HeatCollisionOverhangForTest = 20;

    // Fire over frosted ground (the same 400x300 cave map): the pass that marks
    // frost artwork where heat has been, all at once every 12 ticks before, a
    // twelfth per tick in the second round, and with the DEBUG button (2026-11-21)
    // the records split into their twelfths once a cycle and the terrain heat
    // kept in arrays for the twelve ticks of a cycle.
    // DEBUG (2026-12-22): a sweep over many heated tiles is shared between processor
    // cores. It must leave what one core leaves: the same tiles, the same tiles to pick
    // embers from, and the same heat field for every player.
    private static void CheckSharedSweep()
    {
        // DEBUG needs every earlier round of the rework on, and these fixtures start with them off.
        Type rework = HeatManager.Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true), button = HeatManager.Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        var switches = new[] { (rework, "Enabled", "Toggle"), (rework, "SecondEnabled", "ToggleSecond"), (rework, "ThirdEnabled", "ToggleThird"), (button, "Enabled", "Toggle") };
        bool IsOn(int i) => (bool)switches[i].Item1.GetProperty(switches[i].Item2, All).GetValue(null);
        void Switch(int i, bool on) { if (IsOn(i) != on) switches[i].Item1.GetMethod(switches[i].Item3, All).Invoke(null, null); }
        bool[] savedSwitches = Enumerable.Range(0, switches.Length).Select(IsOn).ToArray();
        void Debug(bool on) { for (int i = 0; i < switches.Length - 1; i++) Switch(i, true); Switch(switches.Length - 1, on); }
        using var emberFixture = new MonoMod.RuntimeDetour.Hook(HeatManager.GetMethod("SpawnFallingTileEmber", All),
            (Func<int, int, TileHeatData, bool>)((x, y, data) => false));
        FieldInfo Static(string name) => HeatManager.GetField(name, All);
        var fields = new[] { "heatFieldOwnerNeeded", "heatFieldBoundsByOwner", "heatFieldDamageByOwner" }.Select(Static).ToArray();
        object[] savedFields = fields.Select(field => field.GetValue(null)).ToArray();
        MethodInfo sweep = HeatManager.GetMethod("SweepHeatedTiles", All);
        var savedTiles = Main.tile; Player[] savedPlayers = Main.player;
        int savedX = Main.maxTilesX, savedY = Main.maxTilesY, savedMode = Main.netMode; bool savedServer = Main.dedServ;
        const int width = 400, height = 300, start = 90000, owners = 5;
        string Swept(bool shared)
        {
            Debug(shared); Heat.Clear(); Tick(start);
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                Tile tile = Main.tile[x, y];
                tile.HasTile = true; tile.TileType = TileID.Stone;
                // The last player is not in the game; every eleventh tile runs out before the sweep.
                TileHeatManager.ApplyHeatToTile(x, y, (x + y) % 9 * 10f, 100f, (x * 7 + y) % 11 == 0 ? 20 : 5000, x / 80, 40 + x / 80 * 10);
                if ((x * 3 + y * 5) % 17 == 0) tile.HasTile = false;
            }
            int before = Heat.Count;
            Tick(start + 30);
            sweep.Invoke(null, new object[] { start + 30 });
            var needed = (bool[])fields[0].GetValue(null); var bounds = (Rectangle[])fields[1].GetValue(null); var damage = (int[])fields[2].GetValue(null);
            var keys = ((ValueTuple<int, int>[])Static("heatSweepKeys").GetValue(null)).Take((int)Static("heatSweepKeyCount").GetValue(null)).OrderBy(key => key);
            var kept = Heat.Keys.Cast<ValueTuple<int, int>>().OrderBy(key => key);
            return before + " tiles; kept " + string.Join(" ", kept) + "; embers " + string.Join(" ", keys) + "; fields "
                + string.Join(" ", Enumerable.Range(0, needed.Length).Select(i => $"{needed[i]} {bounds[i]} {damage[i]}"));
        }
        try
        {
            Main.maxTilesX = width; Main.maxTilesY = height;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)width, (ushort)height }, null);
            Main.player = Enumerable.Range(0, Main.maxPlayers + 1).Select(i => new Player { whoAmI = i, active = i < owners - 1 }).ToArray();
            fields[0].SetValue(null, new bool[Main.maxPlayers]); fields[1].SetValue(null, new Rectangle[Main.maxPlayers]); fields[2].SetValue(null, new int[Main.maxPlayers]);
            Role(NetmodeID.Server);
            string one = Swept(false), all = Swept(true);
            Assert(Environment.ProcessorCount < 4 || (int)Static("heatSweepShareCount").GetValue(null) > 1, "DEBUG: a sweep of 120,000 tiles is shared");
            Assert(one.StartsWith("120000 tiles") && Heat.Count > 90000 && Heat.Count < 110000, "the sweep removes expired and mined tiles from a large field");
            Assert(one == all, "DEBUG: a sweep shared between processor cores leaves the same heated tiles, ember tiles and heat fields");
            // A dedicated server has no display field to update, and that must not restart the sweep.
            MethodInfo updateTiles = HeatManager.GetMethod("UpdateHeatedTiles", All), updateField = HeatManager.GetMethod("UpdateHeatVisualField", All);
            var instance = new TileHeatManager();
            var sweeps = new HashSet<int>();
            for (int tick = start + 100; tick < start + 160; tick++)
            {
                Tick(tick);
                updateTiles.Invoke(instance, null); updateField.Invoke(null, null);
                sweeps.Add((int)Static("lastHeatSweepTick").GetValue(null));
            }
            Assert(sweeps.Count == 4, $"DEBUG: a dedicated server sweeps its heated tiles every 15 ticks, not every tick ({sweeps.Count} sweeps in 60)");
        }
        finally
        {
            Heat.Clear();
            for (int i = 0; i < switches.Length; i++) Switch(i, savedSwitches[i]);
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, savedFields[i]);
            Main.tile = savedTiles; Main.player = savedPlayers; Main.maxTilesX = savedX; Main.maxTilesY = savedY;
            Main.netMode = savedMode; Main.dedServ = savedServer;
        }
    }

    private static void CheckInteractionCost(Action<int> side)
    {
        MethodInfo update = HeatManager.GetMethod("UpdateAuthoritativeArtwork", All);
        IDictionary history = (IDictionary)FrostManager.GetField("artworkFrostHistory", All).GetValue(null);
        (double worst, double average, Dictionary<(int, int, bool), float> marks) Pass(int on)
        {
            side(on);
            TileGlowManager.ClearAllGlows(); Heat.Clear();
            HeatManager.GetMethod("ClearAuthoritativeArtwork", All).Invoke(null, null);
            Tick(60000);
            for (int x = 100; x < 300; x++)
            for (int y = 30; y < 130; y++)
                TileGlowManager.ApplyGlowToTile(x, y, Math.Abs(x - 200) * 2f, 1200f, 100000);
            Tick(60010);
            for (int x = 150; x < 250; x++)
            for (int y = 30; y < 130; y++)
                if (Main.tile[x, y].HasTile) TileHeatManager.ApplyHeatToTile(x, y, 10f, 100f, 100000);
            double sum = 0, worst = 0;
            for (int tick = 60011; tick < 60011 + 600; tick++)
            {
                Tick(tick);
                long started = Stopwatch.GetTimestamp();
                update.Invoke(null, new object[] { false });
                double ms = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                sum += ms; worst = Math.Max(worst, ms);
            }
            var marks = new Dictionary<(int, int, bool), float>();
            foreach (DictionaryEntry entry in history)
                marks[((int, int, bool))entry.Key] = Field<float>(entry.Value, "Suppression");
            return (worst, sum / 600, marks);
        }
        try
        {
            var before = Pass(0); var after = Pass(1); var fast = Pass(2);
            int marked = 0, differ = 0, fastDiffer = 0;
            foreach (var pair in before.marks)
            {
                if (pair.Value > 0f) marked++;
                if (Math.Abs(pair.Value - after.marks.GetValueOrDefault(pair.Key, -1f)) > 0.15f) differ++;
                if (Math.Abs(pair.Value - fast.marks.GetValueOrDefault(pair.Key, -1f)) > 0.15f) fastDiffer++;
            }
            Console.WriteLine($"Interaction pass, fire over {before.marks.Count} frost records ({marked} marked by heat): worst tick before {before.worst:F2} ms "
                + $"(average {before.average:F2}), second round {after.worst:F2} (average {after.average:F2}), DEBUG {fast.worst:F2} (average {fast.average:F2}); "
                + $"records that end differently: {differ}, with DEBUG {fastDiffer}");
            Assert(marked > 1000 && differ <= marked / 50 && after.worst < before.worst,
                "heat marks the same frost records a twelfth at a time, with a lower worst tick");
            Assert(fastDiffer <= marked / 50 && fast.average < after.average * 0.6,
                "DEBUG: the same frost records are marked, at well under the second round's cost per tick");
        }
        finally { side(0); TileGlowManager.ClearAllGlows(); Heat.Clear(); }
    }

    // Frost over the same ground the heat cost used (400x300, stone below row 30
    // with caves, walls in the caves): the display rebuild every 6 ticks and the
    // history pass every 12, the two ice spikes of the 2026-11-07 recording.
    // side: 0 the original one tick rebuild, 1 the picture built over six ticks
    // (the rework), 2 that with the DEBUG button (2026-11-21): the records read once
    // a cycle and the tiles kept where they are stored.
    private static void CheckFrostCost(Action<int> side, Action<int, int> view)
    {
        MethodInfo rebuild = FrostManager.GetMethod("UpdateGlowingTiles", All);
        MethodInfo staged = FrostManager.GetMethod("UpdateGlowingTilesStaged", All);
        MethodInfo history = FrostManager.GetMethod("UpdateAuthoritativeArtworkFrost", All);
        FieldInfo stepField = FrostManager.GetField("frostStep", All);
        var manager = new TileGlowManager();
        view(1920, 1080);
        for (int x = 0; x < 400; x++)
        for (int y = 30; y < 300; y++)
            if (!Main.tile[x, y].HasTile) { Tile cave = Main.tile[x, y]; cave.WallType = WallID.Stone; }
        int frosted = 0, walls = 0;
        void Freeze(int on)
        {
            side(on);
            TileGlowManager.ClearAllGlows(); Heat.Clear();
            Main.screenPosition = new Vector2(1400f, 900f);
            Tick(30000);
            for (int x = 10; x < 390; x++)
            for (int y = 30; y < 200; y++)
                TileGlowManager.ApplyGlowToTile(x, y, Math.Abs(x - 200) * 2f, 1200f, 100000);
            frosted = Frost.Count; walls = Walls.Count;
        }
        // The original rebuilds every 6 ticks; the staged sides do a step every tick.
        void Update(int on, int tick)
        {
            Tick(tick);
            if (on >= 1) staged.Invoke(manager, new object[] { tick });
            else if ((tick - 30000) % 6 == 0) rebuild.Invoke(manager, null);
        }
        (double worstTick, double averageTick, double historyWorst, double[] steps) Cost(int on)
        {
            Freeze(on);
            double sum = 0, worst = 0, historyWorst = 0;
            var steps = new double[6]; var stepCounts = new int[6];
            for (int tick = 30000; tick < 30180; tick++)
            {
                Main.screenPosition.X += 4f;
                int step = Math.Clamp((int)stepField.GetValue(null), 0, 5);
                long started = Stopwatch.GetTimestamp();
                Update(on, tick);
                double ms = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                if (tick > 30011) { sum += ms; worst = Math.Max(worst, ms); steps[step] += ms; stepCounts[step]++; }
                if (tick % 12 != 0) continue;
                started = Stopwatch.GetTimestamp();
                history.Invoke(null, null);
                historyWorst = Math.Max(historyWorst, (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency);
            }
            for (int i = 0; i < 6; i++) steps[i] /= Math.Max(1, stepCounts[i]);
            return (worst, sum / 168, historyWorst, steps);
        }
        // The picture each side shows after the same cycles, camera at rest.
        // The staged steps publish the cycles begun at ticks 30000 (built at once), 30001
        // and 30007, so the original is rebuilt at those same ticks.
        Dictionary<(int, int), float[]> Picture(int on)
        {
            Freeze(on);
            if (on >= 1) for (int tick = 30000; tick <= 30012; tick++) { Tick(tick); staged.Invoke(manager, new object[] { tick }); }
            else foreach (int tick in new[] { 30000, 30001, 30007 }) { Tick(tick); rebuild.Invoke(manager, null); }
            var result = new Dictionary<(int, int), float[]>();
            foreach (var tile in (System.Collections.IEnumerable)FrostManager.GetProperty("VisibleTiles", All).GetValue(null))
            {
                Vector4 current = Field<Vector4>(tile, "Current");
                object material = Field<object>(tile, "CurrentMaterial");
                object previousMaterial = Field<object>(tile, "PreviousMaterial");
                Vector4 edges = Field<Vector4>(material, "Edges"), corners = Field<Vector4>(material, "Corners");
                result[(Field<int>(tile, "X"), Field<int>(tile, "Y"))] = new[] { current.W, Field<float>(material, "Center"),
                    edges.X, edges.Y, edges.Z, edges.W, corners.X, corners.Y, corners.Z, corners.W,
                    Field<float>(previousMaterial, "Center"), Field<float>(tile, "CurrentCrest"), Field<int>(tile, "MaterialShape") };
            }
            return result;
        }
        // fields: how many of each tile's values to compare (the original and the
        // staged picture agree on the first two, strength and material center).
        (int missing, double worst) Compare(Dictionary<(int, int), float[]> a, Dictionary<(int, int), float[]> b, int fields)
        {
            int missing = 0; double worstDifference = 0;
            foreach (var pair in a)
            {
                if (!b.TryGetValue(pair.Key, out float[] values)) { missing++; continue; }
                for (int i = 0; i < Math.Min(fields, values.Length); i++) worstDifference = Math.Max(worstDifference, Math.Abs(values[i] - pair.Value[i]));
            }
            return (missing, worstDifference);
        }
        string Steps(double[] steps) => string.Join(", ", steps.Select((ms, i) => $"{i} {ms:F2}"));
        try
        {
            var before = Cost(0); var after = Cost(1); var fast = Cost(2);
            Console.WriteLine($"Frost with {frosted} tiles and {walls} walls at 1920x1080, camera moving: worst tick original {before.worstTick:F2} ms "
                + $"(average {before.averageTick:F2}), staged {after.worstTick:F2} (average {after.averageTick:F2}), DEBUG {fast.worstTick:F2} "
                + $"(average {fast.averageTick:F2}); history pass worst original {before.historyWorst:F2} ms, staged {after.historyWorst:F2}");
            Console.WriteLine($"  staged steps: {Steps(after.steps)}; DEBUG steps: {Steps(fast.steps)}");
            Assert(frosted > 20000 && after.historyWorst < before.historyWorst && after.worstTick < before.worstTick,
                "the staged frost passes have a lower worst tick than the originals");
            Assert(fast.averageTick < after.averageTick * 0.85 && fast.worstTick < after.worstTick,
                "DEBUG: the frost picture costs less every tick than the staged one");
            Main.screenPosition = new Vector2(1400f, 900f);
            var original = Picture(0);
            var built = Picture(1);
            var quick = Picture(2);
            var (missing, worstDifference) = Compare(original, built, 2);
            var (quickMissing, quickWorst) = Compare(built, quick, int.MaxValue);
            Console.WriteLine($"Frost picture after three cycles: original {original.Count} tiles, staged {built.Count}, missing {missing}, worst difference {worstDifference:F5}; "
                + $"DEBUG {quick.Count}, against staged on every value: missing {quickMissing}, worst difference {quickWorst:F5}");
            Assert(original.Count > 3000 && missing == 0 && worstDifference < 1e-4,
                "the frost picture built over six ticks is the one the original builds in one");
            Assert(quick.Count == built.Count && quickMissing == 0 && quickWorst == 0,
                "DEBUG: the frost picture is the same one, every material corner included");

            // DEBUG (2026-11-21): the three heaviest steps wait for an update whose draw
            // redraws neither tiles nor walls. One draw per tick here, solid tiles on draws
            // 0, 4, 8... and walls on 1, 5, 9...
            Type rhythm = FrostManager.Assembly.GetType("SariaMod.TileGlow.TerrariaRedrawRhythm", true);
            void Rhythm(ulong frame, ulong solid, ulong wall) => rhythm.GetMethod("SetForTest", All).Invoke(null, new object[] { frame, solid, wall });
            FieldInfo shownField = FrostManager.GetField("lastVisualTick", All), spanField = FrostManager.GetField("frostBlendSpan", All);
            Freeze(2);
            var shown = new List<int>();
            int heavyOnBusy = 0, seenShown = int.MinValue;
            try
            {
                for (int tick = 30000; tick < 30072; tick++)
                {
                    ulong drawn = (ulong)(tick - 30000);
                    ulong solid = drawn - drawn % 4, wall = drawn % 4 >= 1 ? solid + 1 : drawn >= 3 ? solid - 3 : ulong.MaxValue;
                    Rhythm(drawn, solid, wall);
                    int stepBefore = (int)stepField.GetValue(null);
                    Tick(tick); staged.Invoke(manager, new object[] { tick });
                    int stepAfter = (int)stepField.GetValue(null);
                    bool ran = stepAfter != stepBefore || stepBefore < 0;
                    if (ran && stepBefore >= 3 && (drawn + 1) % 4 <= 1) heavyOnBusy++;
                    int now = (int)shownField.GetValue(null);
                    if (now != seenShown) { shown.Add(now); seenShown = now; }
                }
            }
            finally { Rhythm(0, ulong.MaxValue, ulong.MaxValue); }
            int span = (int)spanField.GetValue(null);
            Console.WriteLine($"Frost pictures with the redraw rhythm: {string.Join(" ", shown)}; blend span {span}; heavy steps on a redraw draw: {heavyOnBusy}");
            bool eight = shown.Count >= 6;
            for (int i = 3; i < shown.Count; i++) eight &= shown[i] - shown[i - 1] == 8;
            Assert(heavyOnBusy == 0 && eight && span == 8,
                "DEBUG: the fringe, material and swap steps never run on a tile or wall redraw draw, a picture takes 8 ticks and the blend spans 8");
        }
        finally
        {
            side(0);
            TileGlowManager.ClearAllGlows();
            for (int x = 0; x < 400; x++)
            for (int y = 30; y < 300; y++) { Tile tile = Main.tile[x, y]; tile.WallType = 0; }
        }
    }

    private static float[] SampleState()
    {
        int tick = (int)Main.GameUpdateCount;
        var result = new List<float> { Heat.Count, Frost.Count, Walls.Count, HeatStrength() };
        if (Heat.Contains((100, 100))) result.AddRange(new[] { Hot.Intensity, tick - Hot.StartTick, Hot.DistanceFromCenter, Hot.Owner, Hot.Damage });
        foreach (TileGlowData data in Frost.Count == 0 ? Array.Empty<TileGlowData>() : new[] { Cold, Wall })
            result.AddRange(new[] { data.Intensity, Chill(data, tick), tick - data.StartTick, data.DistanceFromCenter,
                Field<bool>(data, "PressureFading") ? tick - Field<int>(data, "PressureFadeStartTick") : -1f });
        return result.ToArray();
    }
}

// Shared by the thermal, producer and snapshot fixtures. Restore mutable cache
// contents as well as scalar clocks; readonly collections retain their identity.
// Writable collections are isolated so nested heat-renderer sets are never shared.
internal sealed class TileThermalFixtureState : IDisposable
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private readonly List<Action> restore = new();

    internal TileThermalFixtureState()
    {
        // These fixtures test the original heat passes. CheckFastUpdatePasses
        // turns DEBUG on where it compares the two.
        Type debugMode = typeof(TileGlowManager).Assembly.GetType("SariaMod.Diagnostics.ThermalRework", true);
        if ((bool)debugMode.GetProperty("Enabled", All).GetValue(null))
        {
            MethodInfo toggle = debugMode.GetMethod("Toggle", All);
            toggle.Invoke(null, null);
            restore.Add(() => toggle.Invoke(null, null));
        }
        try
        {
            Preserve(typeof(TileHeatManager));
            Preserve(typeof(TileGlowManager));
            Preserve(typeof(TileGlowManager).Assembly.GetType("SariaMod.TileGlow.ThermalArtworkClock", true));
            Preserve(typeof(TileGlowManager).Assembly.GetType("SariaMod.TileGlow.ThermalArtworkSync", true));
            Preserve(typeof(TileGlowManager).Assembly.GetType("SariaMod.VisualDustLimiter", true));
            Preserve(typeof(TileGlowManager).Assembly.GetType("SariaMod.Performance.PerformanceProfiler", true));
        }
        catch { Dispose(); throw; }
    }

    private void Preserve(Type type)
    {
        foreach (FieldInfo field in type.GetFields(All | BindingFlags.DeclaredOnly))
        {
            if (field.IsLiteral) continue;
            object original = field.GetValue(null);
            if (original is Array array)
            {
                Array copy = (Array)array.Clone();
                restore.Add(() => { Array.Copy(copy, array, array.Length); if (!field.IsInitOnly) field.SetValue(null, original); });
            }
            else if (original is IDictionary dictionary)
            {
                if (!field.IsInitOnly)
                {
                    restore.Add(() => field.SetValue(null, original));
                    field.SetValue(null, Activator.CreateInstance(field.FieldType));
                }
                else
                {
                    var entries = new List<DictionaryEntry>();
                    foreach (DictionaryEntry entry in dictionary) entries.Add(entry);
                    restore.Add(() => { dictionary.Clear(); foreach (DictionaryEntry entry in entries) dictionary.Add(entry.Key, entry.Value); });
                    dictionary.Clear();
                }
            }
            else if (original is IList list)
            {
                if (!field.IsInitOnly)
                {
                    restore.Add(() => field.SetValue(null, original));
                    field.SetValue(null, Activator.CreateInstance(field.FieldType));
                }
                else
                {
                    object[] values = new object[list.Count]; list.CopyTo(values, 0);
                    restore.Add(() => { list.Clear(); foreach (object value in values) list.Add(value); });
                    list.Clear();
                }
            }
            else if (original != null && field.FieldType.IsGenericType
                && (field.FieldType.GetGenericTypeDefinition() == typeof(HashSet<>)
                    || field.FieldType.GetGenericTypeDefinition() == typeof(Queue<>)))
            {
                // Presentation sync tracks dirty keys in readonly sets/queues, not
                // IList/IDictionary. Keep both their identity and contents.
                var values = new List<object>();
                foreach (object value in (IEnumerable)original) values.Add(value);
                MethodInfo clear = field.FieldType.GetMethod("Clear");
                MethodInfo add = field.FieldType.GetMethod(field.FieldType.GetGenericTypeDefinition() == typeof(Queue<>)
                    ? "Enqueue" : "Add");
                restore.Add(() => {
                    clear.Invoke(original, null);
                    foreach (object value in values) add.Invoke(original, new[] { value });
                    if (!field.IsInitOnly) field.SetValue(null, original);
                });
                clear.Invoke(original, null);
            }
            else if (!field.IsInitOnly) restore.Add(() => field.SetValue(null, original));
        }
    }

    public void Dispose()
    {
        for (int i = restore.Count - 1; i >= 0; i--) restore[i]();
        restore.Clear();
    }
}
