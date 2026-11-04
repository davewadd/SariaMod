using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

    // The DEBUG update passes (Tiles/TileGlow/HeatTileSweep.cs) against the
    // originals on the same heated tiles, all off screen: expiry, every visual
    // state's values and the fade-out match exactly; a tile whose terrain is
    // gone leaves on its sweep turn instead of at once.
    private static void CheckFastUpdatePasses()
    {
        Type mode = HeatManager.Assembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool saved = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        void Debug(bool on) { if ((bool)mode.GetProperty("Enabled", All).GetValue(null) != on) mode.GetMethod("Toggle", All).Invoke(null, null); }
        MethodInfo updateTiles = HeatManager.GetMethod("UpdateHeatedTiles", All);
        var instance = new TileHeatManager();
        Vector2 savedCamera = Main.screenPosition;
        int savedWidth = Main.screenWidth, savedHeight = Main.screenHeight;
        try
        {
            Reset(TileID.Stone, NetmodeID.SinglePlayer, 1000);
            Main.screenWidth = 480; Main.screenHeight = 320; Main.screenPosition = new Vector2(20000f);
            for (int x = 20; x < 80; x++)
            for (int y = 20; y < 60; y++) { Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
            void Fill()
            {
                Heat.Clear(); HeatVisuals.Clear(); Tick(1000);
                for (int x = 20; x < 80; x++)
                for (int y = 20; y < 60; y++)
                    TileHeatManager.ApplyHeatToTile(x, y, (x + y) % 7 * 10f, 100f, 20 + (x * 3 + y) % 60);
            }
            Dictionary<(int, int), float[]> States()
            {
                var result = new Dictionary<(int, int), float[]>();
                foreach (DictionaryEntry entry in HeatVisuals)
                    result[((int, int))entry.Key] = new[] { Field<float>(entry.Value, "Intensity"), Field<float>(entry.Value, "NormalizedDistance"), Field<float>(entry.Value, "Reveal") };
                return result;
            }
            void Run(int from, int ticks) { for (int t = 1; t <= ticks; t++) { Tick(from + t); updateTiles.Invoke(instance, null); AdvanceHeatVisuals(); } }
            Debug(false); Fill(); Run(1000, 40);
            var original = States(); int originalHeat = Heat.Count;
            Debug(true); Fill(); Run(1000, 40);
            var fast = States();
            bool same = original.Count == fast.Count && originalHeat == Heat.Count;
            foreach (var pair in original)
                same &= fast.TryGetValue(pair.Key, out float[] values)
                    && values[0] == pair.Value[0] && values[1] == pair.Value[1] && values[2] == pair.Value[2];
            Assert(same && Heat.Count > 0 && Heat.Count < 2400 && fast.Count > Heat.Count,
                $"the DEBUG passes expire the same tiles and give every visual state the original's exact values ({Heat.Count} heated, {fast.Count} states)");

            // (60, 59) lasts until tick 1079 and its sweep turn is tick 1049.
            Tile mined = Main.tile[60, 59]; mined.HasTile = false;
            Run(1040, 1);
            Assert(Heat.Contains((60, 59)), "off screen, a tile whose terrain is gone waits for its sweep turn");
            Run(1041, 15);
            Assert(!Heat.Contains((60, 59)), "and leaves within one sweep");

            // Cost with 30,000 heated tiles, all off screen.
            for (int x = 20; x < 220; x++)
            for (int y = 20; y < 170; y++) { Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
            double Time(bool debug)
            {
                Debug(debug); Heat.Clear(); HeatVisuals.Clear(); Tick(2000);
                for (int x = 20; x < 220; x++)
                for (int y = 20; y < 170; y++) TileHeatManager.ApplyHeatToTile(x, y, (x + y) % 7 * 10f, 100f, 3000);
                Run(2000, 5);
                long started = Stopwatch.GetTimestamp();
                Run(2005, 30);
                return (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency / 30;
            }
            double originalMs = Time(false), fastMs = Time(true);
            Console.WriteLine($"Heated tile update passes, 30000 tiles off screen: original={originalMs:F3}ms, DEBUG={fastMs:F3}ms per tick");
            Assert(fastMs < originalMs, $"the DEBUG passes cost less than the originals with 30000 heated tiles ({originalMs:F3} to {fastMs:F3} ms)");

            // DEBUG display field (HeatVisualField.cs): built 320 px past the
            // screen, so a camera move inside that keeps it; past it, a rebuild.
            Debug(true);
            var savedView = Main.GameViewMatrix;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            Main.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 480, 320));
            HeatManager.GetMethod("InitializeOptimizedTileHeatRenderer", All).Invoke(null, null);
            try
            {
                FieldInfo visualTick = HeatManager.GetField("heatVisualTick", All);
                MethodInfo updateField = HeatManager.GetMethod("UpdateHeatVisualField", All);
                Main.screenPosition = new Vector2(1200f); visualTick.SetValue(null, int.MinValue);
                Tick(2100); updateField.Invoke(null, null);
                Assert((int)visualTick.GetValue(null) == 2100, "the display field is built with the camera at rest");
                Main.screenPosition = new Vector2(1200f + 128f, 1200f); Tick(2102); updateField.Invoke(null, null);
                Assert((int)visualTick.GetValue(null) == 2100, "a camera move inside the built margin keeps the field");
                Main.screenPosition = new Vector2(1200f + 192f, 1200f); Tick(2103); updateField.Invoke(null, null);
                Assert((int)visualTick.GetValue(null) == 2103, "a move past the built margin rebuilds it at once");
            }
            finally
            {
                HeatManager.GetMethod("ClearOptimizedTileHeatWorldState", All).Invoke(null, null);
                Main.GameViewMatrix = savedView;
            }
        }
        finally
        {
            Debug(saved);
            Main.screenPosition = savedCamera; Main.screenWidth = savedWidth; Main.screenHeight = savedHeight;
            for (int x = 20; x < 220; x++)
            for (int y = 20; y < 170; y++) Main.tile[x, y].ClearEverything();
            Heat.Clear(); HeatVisuals.Clear();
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
