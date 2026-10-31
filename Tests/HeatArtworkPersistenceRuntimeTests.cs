using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

internal static class HeatArtworkPersistenceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager), Frost = typeof(TileGlowManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static object Call(Type type, string name, params object[] args)
    {
        // These fixtures exercise canonical mutation, not camera prediction.
        bool authority = name == "FrostFringeVisibility" || name == "FrostFringeVisibilityFromSource"
            || name == "UpdateAuthoritativeArtworkFrost";
        int mode = Main.netMode;
        if (authority) Main.netMode = NetmodeID.SinglePlayer;
        if (type == Heat && name == "AddBeamArtworkSegment") name = "RecordBeamArtworkSegment";
        try { return type.GetMethod(name, All).Invoke(null, args); }
        finally { Main.netMode = mode; }
    }
    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static float Layer(int x, int y, bool wall = false) => (float)Call(Heat, "SampleLayerHeatArtwork", x, y, wall);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException($"FAIL: artwork persistence: {message}; tick={Main.GameUpdateCount}, history={Map(Heat, "heatArtworkHistory").Count}");
        checks++;
    }
    private static void Sample(int tick)
    {
        Tick(tick); Call(Frost, "UpdateAuthoritativeArtworkFrost");
        Call(Heat, "UpdateHeatVisualField"); Tick(tick + 4);
    }
    private static float Suppression(int x, int y) => Field<float>(Map(Frost, "glowingTiles")[(x, y)], "VisualHeatSuppression");

    public static void Run()
    {
        checks = 0;
        using var saved = new TileThermalFixtureState();
        var tiles = Main.tile; var projectiles = Main.projectile; var sections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY, sw = Main.screenWidth, sh = Main.screenHeight, mode = Main.netMode;
        bool server = Main.dedServ, menu = Main.gameMenu;
        bool solid = Main.tileSolid[TileID.Stone], top = Main.tileSolidTop[TileID.Stone], important = Main.tileFrameImportant[TileID.Stone];
        bool plantImportant = Main.tileFrameImportant[TileID.Plants];
        Vector2 camera = Main.screenPosition; object clock = Clock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.projectile = new Projectile[Main.maxProjectiles + 1]; Main.sectionManager = null;
            Main.screenWidth = 800; Main.screenHeight = 600; Main.screenPosition = new Vector2(1200f);
            Main.dedServ = Main.gameMenu = false; Main.netMode = NetmodeID.MultiplayerClient;
            Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = Main.tileFrameImportant[TileID.Stone] = false;
            Main.tileFrameImportant[TileID.Plants] = true;
            Call(Heat, "InitializeOptimizedTileHeatRenderer"); Call(Heat, "ClearAllHeat"); Call(Frost, "ClearAllGlows");
            Tile plant = Main.tile[100, 100]; plant.HasTile = true; plant.TileType = TileID.Plants; plant.WallType = WallID.Stone;
            Tile stone = Main.tile[102, 100]; stone.HasTile = true; stone.TileType = TileID.Stone;
            Tick(900); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64, 3000);
            object originalFrost = Map(Frost, "glowingTiles")[(100, 100)];
            Tick(1000); Call(Heat, "BeginHeatArtworkSample");
            Call(Heat, "AddBeamArtworkSegment", new Vector2(1400, 1608), new Vector2(1800, 1608), 1f, 0, 0, 127, 127);
            Sample(1004);
            float initial = Layer(100, 100);
            Check(initial > 0.9f && Suppression(100, 100) == 1f, "departed beam retains its coating and replaces older foreground frost");
            object wall = Map(Frost, "wallGlows")[(100, 100)];
            Check(Field<float>(Field<TileGlowData>(wall, "Glow"), "VisualHeatSuppression") == 1f && Layer(100, 100, true) > 0.9f,
                "background walls independently retain heat and suppress old frost");
            object cold = Map(Frost, "glowingTiles")[(100, 100)];
            typeof(TileGlowData).GetField("VisualHeatSuppression", All).SetValue(cold, 0f);
            Check(cold.Equals(originalFrost), "all simulation, lifetime and cached-history fields remain unchanged by decorative suppression");
            Check(Map(Heat, "heatedTiles").Count == 0 && ((IList)Heat.GetField("heatHazardFogSources", All).GetValue(null)).Count == 0,
                "persistent coating creates neither damage tiles nor hazard-band sources");
            Check((float)Call(Heat, "SampleHeatVisual", 102, 100) > 0.2f && !TileHeatManager.IsTileHeated(102, 100),
                "beam-only artwork reaches ordinary terrain through the existing material without mechanical heat");

            object record = Map(Heat, "heatArtworkHistory")[(50, 50)];
            Main.screenPosition = Vector2.Zero; Sample(1300);
            Main.screenPosition = new Vector2(1200f); Sample(1600);
            Check(Layer(100, 100) > 0.9f && Field<int>(Map(Heat, "heatArtworkHistory")[(50, 50)], "Tick") == Field<int>(record, "Tick"),
                "camera departure, return and cache sampling do not recharge exposure age");
            Sample(2050); float fading = Layer(100, 100);
            Check(fading > 0.2f && fading < initial * 0.7f, "retained coating has a smooth final lifetime fade");
            Sample(2204);
            Check(Layer(100, 100) == 0f && Map(Heat, "heatArtworkHistory").Count == 0,
                "beam history expires on real exposure time, not last visible sample");
            TileGlowData burned = (TileGlowData)Map(Frost, "glowingTiles")[(100, 100)];
            Vector4 display = burned.AdvanceVisual(2250, 0);
            Check(display.W == 0f && !burned.IsExpired(2250) && burned.Intensity == 1f,
                "old frost does not resurface after burn expires even though its mechanical state is unmodified");
            Type snapshotType = Frost.Assembly.GetType("SariaMod.TileGlow.FrostSnapshotEntry");
            object snapshot = Activator.CreateInstance(snapshotType, All, null,
                new object[] { 100, 100, (ushort)0, (TileGlowData)originalFrost }, null);
            Map(Frost, "glowingTiles").Remove((100, 100));
            Call(Frost, "ImportFrostSnapshot", snapshot);
            Check(Suppression(100, 100) == 1f, "same-application section reconstruction retains suppression after beam history expired");
            CheckDelayedSectionRestoration(snapshotType, (TileGlowData)originalFrost);
            CheckRestoredFringeHandoff(snapshotType);

            Tick(2300); Call(Heat, "BeginHeatArtworkSample");
            Call(Heat, "AddBeamArtworkSegment", new Vector2(1400, 1608), new Vector2(1800, 1608), 1f, 0, 0, 127, 127);
            Sample(2304);
            Tick(2400);
            // Refresh foreground only to distinguish it from the wall behind it.
            Call(Frost, "RefreshTileGlow", 100, 100, 2400, 1500, 0f, 64f);
            Sample(2404);
            Check(Suppression(100, 100) == 0f && Layer(100, 100) == 0f && Layer(100, 100, true) > 0.9f,
                "new foreground frost wins without changing the older wall's burn");
            Tick(2500); Call(Heat, "BeginHeatArtworkSample");
            Call(Heat, "AddBeamArtworkSegment", new Vector2(1400, 1608), new Vector2(1800, 1608), 1f, 0, 0, 127, 127);
            Sample(2504);
            Check(Suppression(100, 100) == 1f && Layer(100, 100) > 0.9f, "a genuinely newer beam can replace the new frost again");
            Tick(2600); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
            Sample(2604);
            Check(Layer(100, 100) == 0f && Layer(100, 100, true) == 0f, "fresh ice wins on both independent layers");

            CheckOrderingEdges();

            Call(Heat, "ClearAllHeat");
            for (int i = 0; i < 9000; i++) Call(Heat, "RememberHeatArtwork", i % 128, i / 128, 0.8f, 3000);
            Check(Map(Heat, "heatArtworkHistory").Count == 8192, "retained history has a fixed hard cap");
            Call(Heat, "RememberHeatArtwork", 0, 0, 0.9f, 3010);
            Check(Field<int>(Map(Heat, "heatArtworkHistory")[(0, 0)], "Tick") == 3010, "existing history can recharge even at capacity");
            Call(Heat, "ExpireHeatArtworkHistory", 4200);
            Check(Map(Heat, "heatArtworkHistory").Count == 1, "expiration releases old capacity and preserves newer exposure");
            Main.dedServ = true; Call(Heat, "UpdateHeatVisualField");
            Check(Map(Heat, "heatArtworkHistory").Count == 1, "server draw-cache clear preserves authoritative decorative history");
            Call(Heat, "ClearAllHeat");
            Check(Map(Heat, "heatArtworkHistory").Count == 0, "world-clear path releases authoritative decorative history");
            Console.WriteLine($"Heat persistence diagnostic: initial={initial:R}, tail={fading:R}, oldFrostSuppression={Field<float>(burned, "VisualHeatSuppression"):R}.");
            Console.WriteLine($"Completed {checks} heat artwork persistence, layer ordering, camera age and gameplay-isolation checks.");
        }
        finally
        {
            Main.tile = tiles; Main.projectile = projectiles; Main.sectionManager = sections;
            Main.maxTilesX = width; Main.maxTilesY = height; Main.screenWidth = sw; Main.screenHeight = sh; Main.netMode = mode;
            Main.dedServ = server; Main.gameMenu = menu; Main.screenPosition = camera; Clock.SetValue(null, clock);
            Main.tileSolid[TileID.Stone] = solid; Main.tileSolidTop[TileID.Stone] = top; Main.tileFrameImportant[TileID.Stone] = important;
            Main.tileFrameImportant[TileID.Plants] = plantImportant;
        }
    }

    private static void CheckOrderingEdges()
    {
        Call(Heat, "ClearAllHeat"); Call(Frost, "ClearAllGlows");
        Tick(4000); Call(Heat, "BeginHeatArtworkSample");
        Call(Heat, "AddBeamArtworkSegment", new Vector2(1400, 1608), new Vector2(1800, 1608), 1f, 0, 0, 127, 127);
        Tick(4100); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        Tick(4300); Call(Heat, "BeginHeatArtworkSample");
        Call(Heat, "AddBeamArtworkSegment", new Vector2(1400, 1608), new Vector2(1800, 1608), 0.1f, 0, 0, 127, 127);
        Sample(4304);
        float weak = Layer(100, 100);
        Console.WriteLine($"Heat ordering diagnostic: weakReheat={weak:R}, suppression={Suppression(100, 100):R}.");
        Check(weak > 0.08f && weak < 0.11f && Suppression(100, 100) < 0.18f,
            "weaker new heat never borrows old strong heat's value across a newer frost application");
        Tick(4400); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64, 20);
        Sample(4500);
        Check(Layer(100, 100) == 0f && Layer(100, 100, true) == 0f,
            "short-lived newer frost does not uncover older retained heat after it expires");
        Map(Frost, "glowingTiles").Remove((100, 100)); Map(Frost, "wallGlows").Remove((100, 100));
        Sample(4510);
        Check(Layer(100, 100) == 0f && Layer(100, 100, true) == 0f,
            "removing expired frost entries also preserves the decorative cold cutoff");

        TileGlowData fringeSource = new TileGlowData(4350, 1500, 0, 64);
        float visible = (float)Call(Frost, "FrostFringeVisibility", 101, 100, fringeSource);
        Sample(4520);
        Check(visible == 1f && Layer(101, 100) == 0f && !Map(Frost, "glowingTiles").Contains((101, 100)),
            "fringe-only frost carries its own source date and supersedes older heat without an actual chill entry");
        Tick(4600); Call(Heat, "BeginHeatArtworkSample");
        Call(Heat, "AddBeamArtworkSegment", new Vector2(1400, 1608), new Vector2(1800, 1608), 1f, 0, 0, 127, 127);
        Sample(4604);
        Check((float)Call(Frost, "FrostFringeVisibility", 101, 100, fringeSource) == 0f
            && Field<float>(fringeSource, "VisualHeatSuppression") == 0f,
            "new heat replaces old fringe without suppressing its neighboring source");
        fringeSource = new TileGlowData(4700, 1500, 0, 64);
        Check((float)Call(Frost, "FrostFringeVisibility", 101, 100, fringeSource) == 1f,
            "genuinely new fringe frost resets its independent display suppression");
        foreach (bool olderFirst in new[] { true, false })
        {
            Call(Frost, "ClearAllGlows");
            TileGlowData older = new TileGlowData(4750, 1500, 0, 64);
            TileGlowData newer = new TileGlowData(4800, 1500, 0, 64);
            Call(Frost, "FrostFringeVisibility", 101, 100, olderFirst ? older : newer);
            Call(Frost, "FrostFringeVisibility", 101, 100, olderFirst ? newer : older);
            Call(Frost, "ApplyArtworkHeat", 101, 100, 1f, 0f);
            Check((float)Call(Frost, "FrostFringeVisibility", 101, 100, older) == 0f
                && (float)Call(Frost, "FrostFringeVisibility", 101, 100, newer) == 0f,
                "overlapping fringe contributors keep the burned mask in iteration order olderFirst=" + olderFirst);
        }
    }

    private static void CheckDelayedSectionRestoration(Type entryType, TileGlowData original)
    {
        foreach (int delay in new[] { 12, 3 })
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true);
            object tileEntry = Activator.CreateInstance(entryType, All, null, new object[] { 100, 100, (ushort)0, original }, null);
            object wallEntry = Activator.CreateInstance(entryType, All, null, new object[] { 100, 100, (ushort)WallID.Stone, original }, null);
            CallInstance(entryType, tileEntry, "Write", writer, 2250);
            CallInstance(entryType, wallEntry, "Write", writer, 2250);
            bytes.Position = 0;
            using var reader = new BinaryReader(bytes);
            Tick(2250 + delay);
            IList entries = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(entryType));
            entries.Add(Call(entryType, "Read", reader, 2250 + delay));
            entries.Add(Call(entryType, "Read", reader, 2250 + delay));
            Call(Frost, "ReplaceFrostSection", new Rectangle(100, 100, 1, 1), entries);
            TileGlowData restored = (TileGlowData)Map(Frost, "glowingTiles")[(100, 100)];
            Check(restored.StartTick == original.StartTick + delay && Suppression(100, 100) == 1f
                && Field<float>(Field<TileGlowData>(Map(Frost, "wallGlows")[(100, 100)], "Glow"), "VisualHeatSuppression") == 1f,
                "real wire/section replacement keeps both burned masks while preserving rebased mechanical time, delay=" + delay);
            Check((int)Call(Frost, "GetArtworkFrostTick", 100, 100, false) == original.StartTick,
                "section receipt does not date the old frost as a new attack, delay=" + delay);
        }
    }

    private static object CallInstance(Type type, object instance, string name, params object[] args)
        => type.GetMethod(name, All).Invoke(instance, args);

    private static void CheckRestoredFringeHandoff(Type entryType)
    {
        Tile sourceTile = Main.tile[104, 100]; sourceTile.HasTile = true; sourceTile.TileType = TileID.Plants;
        Tile fringeTile = Main.tile[105, 100]; fringeTile.HasTile = true; fringeTile.TileType = TileID.Plants;
        Call(Frost, "RefreshTileGlow", 104, 100, 900, 3000, 0f, 64f);
        TileGlowData source = (TileGlowData)Map(Frost, "glowingTiles")[(104, 100)];
        Call(Frost, "FrostFringeVisibilityFromSource", 105, 100, 104, 100, source);
        Call(Frost, "ApplyArtworkHeat", 105, 100, 1f, 0f);
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true);
        object entry = Activator.CreateInstance(entryType, All, null, new object[] { 104, 100, (ushort)0, source }, null);
        CallInstance(entryType, entry, "Write", writer, 2250);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        Tick(2262);
        IList entries = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(entryType));
        entries.Add(Call(entryType, "Read", reader, 2262));
        Call(Frost, "ReplaceFrostSection", new Rectangle(104, 100, 1, 1), entries);
        TileGlowData restored = (TileGlowData)Map(Frost, "glowingTiles")[(104, 100)];
        Check(restored.StartTick == 912 && Suppression(104, 100) == 0f,
            "combined fixture restores an unsuppressed source with a genuinely rebased mechanical date");
        Call(Frost, "ClearFringe");
        IList visible = (IList)Frost.GetField("visibleTiles", All).GetValue(null);
        IDictionary indices = Map(Frost, "visibleTileIndices"); visible.Clear(); indices.Clear();
        object draw = Activator.CreateInstance(Frost.GetNestedType("FrostDrawTile", All));
        foreach (var pair in new (string name, object value)[] {
            ("X", 104), ("Y", 100), ("Current", Vector4.One), ("MaterialShape", -1) })
            draw.GetType().GetField(pair.name, All).SetValue(draw, pair.value);
        visible.Add(draw); indices[(104, 100)] = 0;
        Call(Frost, "CacheFringe", 2262, 2250);
        Check(!indices.Contains((105, 100)) && Suppression(104, 100) == 0f
            && ((TileGlowData)Map(Frost, "glowingTiles")[(104, 100)]).StartTick == 912,
            "actual CacheFringe handoff preserves independently burned fringe after delayed restoration without changing its source");
        visible.Clear(); indices.Clear(); Call(Frost, "ClearFringe");
    }
}
