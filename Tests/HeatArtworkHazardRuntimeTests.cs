using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

internal static class HeatArtworkHazardRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileHeatManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static object Call(string name, params object[] args) => Manager.GetMethod(name, All).Invoke(null, args);
    private static IDictionary Map(string name) => (IDictionary)Manager.GetField(name, All).GetValue(null);
    private static IList List(string name) => (IList)Manager.GetField(name, All).GetValue(null);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static int Counter(string name) => (int)Manager.GetField(name, All).GetValue(null);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static float Artwork(int x, int y) => (float)Call("SampleHeatArtwork", x, y);
    private static bool Hazard(int x, int y) => (bool)Call("IsHeatHazardSource", x, y);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: heat artwork/hazard: {message}; tick={Main.GameUpdateCount}, "
            + $"heat={Map("heatedTiles").Count}, artwork={Map("heatArtworkCurrent").Count}, beams={Counter("heatArtworkBeams")}, "
            + $"beamSamples={Counter("heatArtworkBeamSamples")}, fog={List("heatHazardFogSources").Count}");
        checks++;
    }
    private static void TileAt(int x, int y, ushort type)
    {
        Tile tile = Main.tile[x, y]; tile.HasTile = true; tile.TileType = type;
    }
    private static bool Query(string name, int x, int y)
    {
        object[] args = { x, y, 0f };
        return (bool)Call(name, args) && (float)args[2] > 1f / 255f;
    }

    public static void Run()
    {
        checks = 0;
        using var state = new TileThermalFixtureState();
        var tiles = Main.tile; var sections = Main.sectionManager; var projectiles = Main.projectile;
        int width = Main.maxTilesX, height = Main.maxTilesY, sw = Main.screenWidth, sh = Main.screenHeight, mode = Main.netMode;
        bool server = Main.dedServ, menu = Main.gameMenu, map = Main.mapFullscreen;
        object tick = Clock.GetValue(null); Vector2 camera = Main.screenPosition;
        bool solid = Main.tileSolid[TileID.Stone], top = Main.tileSolidTop[TileID.Stone], important = Main.tileFrameImportant[TileID.Stone];
        bool plantImportant = Main.tileFrameImportant[TileID.Plants];
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.projectile = new Projectile[Main.maxProjectiles + 1];
            Main.sectionManager = null; Main.netMode = NetmodeID.MultiplayerClient;
            Main.dedServ = Main.gameMenu = Main.mapFullscreen = false;
            Main.screenWidth = 800; Main.screenHeight = 600; Main.screenPosition = new Vector2(1200f);
            Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = Main.tileFrameImportant[TileID.Stone] = false;
            Main.tileFrameImportant[TileID.Plants] = true;
            Call("InitializeOptimizedTileHeatRenderer"); Call("ClearAllHeat"); List("activeRovaBeamIndices").Clear();
            CheckWiderArtworkAndHazard();
            CheckClientBeam();
            CheckDenseHazards();
            CheckConnectedSurface();
            new TileHeatManager().PostDrawTiles();
            Check(Manager.GetMethod("DrawOptimizedTileHeat", All) == null,
                "old contour entrypoint is absent and PostDrawTiles completes without a graphics device");
            Main.dedServ = true; Call("UpdateHeatVisualField");
            Check(Map("heatArtworkCurrent").Count == 0 && Map("heatArtworkPrevious").Count == 0
                && List("heatHazardFogSources").Count == 0 && List("previousHeatHazardFogSources").Count == 0,
                "dedicated server clears both decorative fields and both hazard snapshots");
            Console.WriteLine($"Completed {checks} heat artwork/beam/hazard integration checks (real client state, no GPU or sockets).");
        }
        finally
        {
            Main.tile = tiles; Main.sectionManager = sections; Main.projectile = projectiles;
            Main.maxTilesX = width; Main.maxTilesY = height; Main.screenWidth = sw; Main.screenHeight = sh;
            Main.screenPosition = camera; Main.netMode = mode; Main.dedServ = server; Main.gameMenu = menu; Main.mapFullscreen = map;
            Clock.SetValue(null, tick); Main.tileSolid[TileID.Stone] = solid; Main.tileSolidTop[TileID.Stone] = top;
            Main.tileFrameImportant[TileID.Stone] = important; Main.tileFrameImportant[TileID.Plants] = plantImportant;
        }
    }

    private static void CheckWiderArtworkAndHazard()
    {
        Tick(1000); TileAt(100, 100, TileID.Stone); TileAt(105, 100, TileID.Plants);
        Tile wall = Main.tile[104, 100]; wall.WallType = WallID.Stone;
        TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, owner: 2, damage: 0);
        object heatBefore = Map("heatedTiles")[(100, 100)];
        for (int i = 0; i < 40; i++) Call("UpdateVisualHeatStates");
        Call("UpdateHeatVisualField"); Tick(1004);
        Check(Artwork(104, 100) > Artwork(105, 100) && Artwork(105, 100) > 0.05f
            && Artwork(112, 100) == 0f, "broader artwork smoothly reaches five tiles away without unbounded spread");
        Check(Query("TryGetObjectHeat", 105, 100) && Query("TryGetWallHeat", 104, 100)
            && (float)Call("SampleHeatVisual", 105, 100) == 0f, "walls and plants use wide coverage independently of the tight terrain coating");
        Check(Map("heatedTiles").Count == 1 && heatBefore.Equals(Map("heatedTiles")[(100, 100)])
            && !Hazard(105, 100) && !Hazard(104, 100), "wide artwork changes no source lifetime, damage or contact area");
        Check(Hazard(100, 100) && List("heatHazardFogSources").Count == 1,
            "actual hot tile with zero stored NPC damage still warns of player contact damage");
        var low = (TileHeatData)heatBefore; low.Intensity = 0.74f; Map("heatedTiles")[(100, 100)] = low;
        Check(!Hazard(100, 100), "below-threshold heat stops warning immediately without waiting for a cache refresh");
        Map("heatedTiles")[(100, 100)] = heatBefore;
        Main.sectionManager = new WorldSections(2, 2);
        Check(!Hazard(100, 100) && !Query("TryGetObjectHeat", 105, 100), "unloaded sections cannot show cached heat visuals");
        Main.sectionManager = null;
        Call("BeginHeatHazardFogSample");
        Check(List("previousHeatHazardFogSources").Count == 1, "fixture retains a previous hazard snapshot");
        Call("FinishHeatHazardFogSample");
        Check(List("heatBandCells").Count > 0, "previous surface vertices remain available to exercise their live cooling guard");
        Call("CoolByFrost", 100, 100, 1f);
        Check(!Hazard(100, 100) && Map("heatedTiles").Count == 0, "thermal cancellation invalidates warning even with a cached previous source");
        var renderer = new HeatHazardFogRenderer();
        Tick(1002); // Nonzero previous-field weight exercises its live hazard gate.
        Check((bool)typeof(HeatHazardFogRenderer).GetMethod("DrawHaze", All).Invoke(renderer, null),
            "cooled previous surface exits the real draw callback before using a graphics device");
        Call("ClearAllHeat");
    }

    private static void CheckClientBeam()
    {
        var beam = new RovaBeam();
        var projectile = new Projectile { active = true, width = 16, height = 16, whoAmI = 7 };
        projectile.Center = new Vector2(1400f, 1608f);
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(beam, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, beam);
        Main.projectile[7] = projectile;
        typeof(RovaBeam).GetField("BeamTravelLength", All).SetValue(beam, 1400f);
        typeof(RovaBeam).GetField("SurfaceContactReached", All).SetValue(beam, true);
        typeof(RovaBeam).GetField("SurfaceContactPosition", All).SetValue(beam, new Vector2(1800f, 1608f));
        TileAt(100, 100, TileID.Plants); Tile wall = Main.tile[101, 100]; wall.WallType = WallID.Stone;
        Tick(2000); Call("UpdateHeatVisualField"); Tick(2004);
        float full = Artwork(100, 100);
        Check(List("activeRovaBeamIndices").Count == 0 && Counter("heatArtworkBeams") == 1 && full > 0.9f,
            "multiplayer client discovers beam through production refresh with an empty server-only index");
        Check(Query("TryGetObjectHeat", 100, 100) && Query("TryGetWallHeat", 101, 100), "visible beam coats environmental artwork and background walls");
        Check(Artwork(118, 100) > 0f && Artwork(123, 100) == 0f,
            "soft beam head stops after resolved surface contact rather than theoretical travel length");
        Check(Map("heatedTiles").Count == 0 && List("heatHazardFogSources").Count == 0,
            "beam-only tint adds no heated tiles or hazard-fog sources");
        Check(Map("heatArtworkHistory").Count == 0, "client camera preview cannot author persistent history");
        // Simulate the authoritative exposure that the live delta supplies.
        Call("BeginHeatArtworkSample");
        Call("RecordBeamArtworkSegment", projectile.Center, new Vector2(1800f, 1608f), 1f, 0, 0, 127, 127);
        typeof(RovaBeam).GetField("BeamEnding", All).SetValue(beam, true);
        typeof(RovaBeam).GetField("BeamFadeTimer", All).SetValue(beam, 5);
        Tick(2010); Call("UpdateHeatVisualField"); Tick(2014);
        Check(Artwork(100, 100) >= full * 0.99f, "a fading beam does not erase its already-painted burn history");
        projectile.active = false; Tick(2020); Call("UpdateHeatVisualField"); Tick(2024);
        Check(Artwork(100, 100) >= full * 0.99f, "inactive beam leaves a persistent decorative burn after the cache crossfade");

        Call("BeginHeatArtworkSample");
        Call("AddBeamArtworkSegment", new Vector2(200f), new Vector2(7800f), 1f, 0, 0, 255, 255);
        int samples = Counter("heatArtworkBeamSamples");
        Check(samples < 8192 && Map("heatArtworkCurrent").Contains((243, 243)),
            "long diagonal capsule reaches its far endpoint without spending the budget on empty rectangle corners");
        Call("BeginHeatArtworkSample");
        Call("AddBeamArtworkSegment", new Vector2(200f, 7800f), new Vector2(7800f, 200f), 1f, 0, 0, 255, 255);
        Check(Counter("heatArtworkBeamSamples") < 8192 && Map("heatArtworkCurrent").Contains((243, 6))
            && Map("heatArtworkCurrent").Contains((6, 243)), "reversed vertical diagonal retains both capsule ends");

        projectile.active = true; typeof(RovaBeam).GetField("BeamEnding", All).SetValue(beam, false);
        projectile.Center = new Vector2(3200f, 3200f);
        typeof(RovaBeam).GetField("SurfaceContactPosition", All).SetValue(beam, new Vector2(3600f, 3200f));
        Call("BeginHeatArtworkSample");
        for (int y = 0; y < 128; y += 2)
        for (int x = 0; x < 128; x += 2) Call("AddHeatArtworkSeed", x, y, 1f);
        Call("BuildHeatArtworkField", 0, 0, 255, 255);
        Check(Map("heatArtworkCurrent").Count == 4096 && Map("heatArtworkCurrent").Contains((105, 100)),
            "beam is admitted even when unrelated terrain fills the artwork cap");
        Check(Map("heatedTiles").Count == 0, "saturated display fields still create no gameplay heat");
        Console.WriteLine($"Heat artwork diagnostic: clientCore={full:R}, longDiagonalSamples={samples}, saturatedCells={Map("heatArtworkCurrent").Count}.");
        projectile.active = false; Call("ClearAllHeat");
    }

    private static void CheckDenseHazards()
    {
        Tick(3000); Call("BeginHeatHazardFogSample");
        for (int y = 30; y < 70; y += 2)
        for (int x = 30; x < 70; x += 2)
        {
            TileAt(x, y, TileID.Stone);
            Map("heatedTiles")[(x, y)] = new TileHeatData(3000, 600, 0f, 64f);
            Call("AddHeatHazardFogSource", x, y, 1f);
        }
        Call("FinishHeatHazardFogSample");
        IList fog = List("heatHazardFogSources");
        Check(fog.Count == 400 && Map("heatBandCurrent").Count <= 8192, "dense surfaces retain every fixture source within a hard shared-vertex bound");
        float maximum = 0f; bool supported = true;
        foreach (DictionaryEntry entry in Map("heatBandCurrent"))
        {
            float strength = Field<float>(entry.Value, "Strength"); maximum = Math.Max(maximum, strength);
            if (strength <= 0f) continue;
            var key = ((int x, int y))entry.Key;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++) supported &= Map("heatBandCurrent").Contains((key.x + dx, key.y + dy));
        }
        Check(maximum <= 1f && supported, "overlap never adds brightness and cap admission preserves every positive vertex's feather ring");
        Check(List("heatBandCells").Count <= 16384, "old/current band union stays inside its fixed draw bound");
        Console.WriteLine($"Heat surface diagnostic: sources={fog.Count}, vertices={Map("heatBandCurrent").Count}, maximumCoverage={maximum:R}.");
    }

    private static float Band(int x, int y) => (float)Call("SampleHeatBandNode", x, y);

    private static void CheckConnectedSurface()
    {
        Call("ClearAllHeat"); Tick(4000);
        // A long, three-tile-thick solid ledge. Only its top is a source.
        for (int y = 100; y <= 102; y++)
        for (int x = 50; x <= 90; x++)
        {
            TileAt(x, y, TileID.Stone);
            Map("heatedTiles")[(x, y)] = new TileHeatData(4000, 600, 0, 64);
        }
        Call("BeginHeatHazardFogSample");
        for (int x = 50; x <= 90; x++) Call("AddHeatHazardFogSource", x, 100, 1f);
        Call("FinishHeatHazardFogSample");
        Manager.GetField("heatVisualTick", All).SetValue(null, 4000); Tick(4004);
        bool uniform = true, fade = true, noInternal = true;
        for (int x = 104; x <= 176; x++)
        {
            uniform &= Math.Abs(Band(x, 200) - 1f) < 0.000001f;
            fade &= Math.Abs(Band(x, 199) - 0.5f) < 0.000001f && Band(x, 198) == 0f;
            noInternal &= Band(x, 202) == 0f;
        }
        Check(uniform, "long flat ledge has no periodic32px bright centers or gaps");
        Check(fade, "every point along the ledge uses the same continuous outward fade");
        Check(noInternal, "neighboring hot occupancy suppresses internal tile boundaries");
        var before = new Dictionary<(int, int), float>();
        foreach (DictionaryEntry entry in Map("heatBandCurrent")) before[((int, int))entry.Key] = Field<float>(entry.Value, "Strength");
        Call("FinishHeatHazardFogSample");
        bool identical = before.Count == Map("heatBandCurrent").Count;
        foreach (DictionaryEntry entry in Map("heatBandCurrent")) identical &= before[((int, int))entry.Key] == Field<float>(entry.Value, "Strength");
        Check(identical, "repeated overlapping geometry cannot brighten any shared vertex");
        Check(Band(100, 200) == 1f && Band(99, 199) > 0f && Band(99, 199) <= 1f,
            "convex ledge corner joins without a dark gap or doubled additive peak");

        Call("ClearAllHeat"); Tick(5000);
        TileAt(100, 100, TileID.Stone); Tile slope = Main.tile[100, 100]; slope.Slope = SlopeType.SlopeDownRight;
        Map("heatedTiles")[(100, 100)] = new TileHeatData(5000, 600, 0, 64);
        Call("BeginHeatHazardFogSample"); Call("AddHeatHazardFogSource", 100, 100, 1f); Call("FinishHeatHazardFogSample");
        Manager.GetField("heatVisualTick", All).SetValue(null, 5000); Tick(5004);
        Console.WriteLine($"Heat slope diagnostic: slope={(int)slope.Slope}, samples={Band(200, 202):R},{Band(201, 201):R},{Band(202, 200):R}.");
        Check(Band(200, 202) > 0.7f && Band(201, 201) > 0.7f && Band(202, 200) > 0.7f,
            "right-sloped exposed geometry remains joined across its native diagonal nodes");
        Call("ClearHeatHazardFog"); slope.Slope = SlopeType.SlopeDownLeft;
        Call("BeginHeatHazardFogSample"); Call("AddHeatHazardFogSource", 100, 100, 1f); Call("FinishHeatHazardFogSample");
        Console.WriteLine($"Heat slope diagnostic: slope={(int)slope.Slope}, samples={Band(200, 200):R},{Band(201, 201):R},{Band(202, 202):R}.");
        Check(Band(200, 200) > 0.7f && Band(201, 201) > 0.7f && Band(202, 202) > 0.7f,
            "left-sloped exposed geometry remains joined across its native diagonal nodes");
        Call("CoolByFrost", 100, 100, 1f);
        Check(Band(201, 201) == 0f, "cooling invalidates a previously bright cached surface node immediately");
        Console.WriteLine("Heat continuity diagnostic: flat ledge coverage1, outer half-fade0.5, no32px peaks, duplicates unchanged.");
    }
}
