using System;
using System.Collections;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

internal static class ThermalArtworkAuthorityRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager), Frost = typeof(TileGlowManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static object Call(Type type, string name, params object[] args) => type.GetMethod(name, All).Invoke(null, args);
    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: artwork authority: " + message);
        checks++;
    }

    public static void Run()
    {
        checks = 0;
        using var saved = new TileThermalFixtureState();
        var tiles = Main.tile; var projectiles = Main.projectile; var sections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY, mode = Main.netMode;
        bool server = Main.dedServ, menu = Main.gameMenu;
        Vector2 camera = Main.screenPosition; object clock = Clock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.projectile = new Projectile[Main.maxProjectiles + 1]; Main.sectionManager = null;
            // Clear via client path to avoid constructing any gameplay fields.
            Main.netMode = NetmodeID.MultiplayerClient;
            Call(Heat, "ClearAllHeat"); Call(Frost, "ClearAllGlows");
            Main.netMode = NetmodeID.Server; Main.dedServ = true; Main.gameMenu = false;
            Main.screenPosition = Vector2.Zero;
            Tile plant = Main.tile[100, 100]; plant.HasTile = true; plant.TileType = TileID.Plants; plant.WallType = WallID.Stone;
            Tile fringe = Main.tile[101, 100]; fringe.HasTile = true; fringe.TileType = TileID.Plants;
            Tick(900); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64, 3000);
            object original = Map(Frost, "glowingTiles")[(100, 100)];
            var beam = new RovaBeam();
            var projectile = new Projectile { active = true, width = 16, height = 16, whoAmI = 7 };
            projectile.Center = new Vector2(1400, 1608);
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(beam, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, beam);
            typeof(RovaBeam).GetField("BeamTravelLength", All).SetValue(beam, 1400f);
            typeof(RovaBeam).GetField("SurfaceContactReached", All).SetValue(beam, true);
            typeof(RovaBeam).GetField("SurfaceContactPosition", All).SetValue(beam, new Vector2(1800, 1608));
            Main.projectile[7] = projectile;
            Tick(984); Call(Heat, "UpdateAuthoritativeArtwork", false);
            Check(Map(Heat, "heatArtworkHistory").Count == 0
                && Field<float>(Map(Frost, "glowingTiles")[(100, 100)], "VisualHeatSuppression") == 0f,
                "unaccepted multiplayer beam cannot leave history or suppress frost");
            typeof(RovaBeam).GetField("IsServerAccepted", All).SetValue(beam, true);
            Tick(1000); Call(Heat, "UpdateAuthoritativeArtwork", false);
            Check(Map(Heat, "heatArtworkHistory").Count > 0 && Map(Heat, "heatArtworkHistory").Contains((50, 50)),
                "dedicated server records off-camera resolved beam without a graphics device or client draw cache");
            Check(Map(Heat, "heatArtworkCurrent").Count == 0 && Map(Heat, "heatVisualCurrent").Count == 0,
                "authority never builds camera rendering fields");
            Check(!Map(Heat, "heatArtworkHistory").Contains((65, 50)), "authority respects resolved beam contact rather than travel length");
            Check(Field<float>(Map(Frost, "glowingTiles")[(100, 100)], "VisualHeatSuppression") == 1f,
                "server permanently suppresses older cold artwork");
            Check(Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, true)], "Suppression") == 1f
                && Field<float>(Map(Frost, "artworkFrostHistory")[(101, 100, false)], "Suppression") == 1f,
                "background walls and one-tile fringe have independently synchronized masks");
            object changed = Map(Frost, "glowingTiles")[(100, 100)];
            changed.GetType().GetField("VisualHeatSuppression", All).SetValue(changed, 0f);
            Check(changed.Equals(original) && Map(Heat, "heatedTiles").Count == 0,
                "authority changes no gameplay fields, damage, heat cells or frost duration");
            object heat = Call(Heat, "CaptureArtworkHistory", (object)null);
            object cold = Call(Frost, "CaptureArtworkFrost", (object)null);
            projectile.active = false;
            Call(Heat, "UpdateHeatVisualField");
            Check(Map(Heat, "heatArtworkHistory").Count == ((IList)heat).Count,
                "dedicated-server draw guard cannot erase shared history");
            Tick(2201); Call(Heat, "UpdateAuthoritativeArtwork", false);
            Check(Map(Heat, "heatArtworkHistory").Count == 0
                && Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, false)], "Suppression") == 1f,
                "expired burn history does not uncover the old frost");
            object retainedCold = Call(Frost, "CaptureArtworkFrost", (object)null);

            Main.netMode = NetmodeID.MultiplayerClient; Main.dedServ = false;
            Call(Heat, "ClearAllHeat"); Call(Frost, "ClearAllGlows");
            Type visualClock = Heat.Assembly.GetType("SariaMod.TileGlow.ThermalArtworkClock", true);
            Tick(100); Call(visualClock, "Synchronize", 1000);
            Main.sectionManager = new WorldSections(2, 2); // No tile section loaded.
            for (int i = 0; i < 17000; i++)
            {
                object[] args = { i % 256, i / 256, false, new TileGlowData(100, 3000, 0, 64), true };
                Call(Frost, "RememberArtworkFrost", args);
            }
            Check(Map(Frost, "artworkFrostHistory").Count == 0,
                "client restoration placeholders cannot consume canonical history capacity");
            Call(Heat, "ImportArtworkHistory", heat); Call(Frost, "ImportArtworkFrost", cold);
            Check(Map(Heat, "heatArtworkHistory").Count == ((IList)heat).Count
                && Map(Frost, "artworkFrostHistory").Count == ((IList)cold).Count,
                "joining client retains complete global history even before terrain sections arrive");
            Check((int)Call(Frost, "GetArtworkFrostTick", 100, 100, false) == 900,
                "fresh client's different local clock preserves server hot/cold application identity");
            Tick(1301); Call(Heat, "ExpireHeatArtworkHistory", 2201);
            Call(Frost, "ImportArtworkFrost", retainedCold);
            Check(Map(Heat, "heatArtworkHistory").Count == 0
                && Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, false)], "Suppression") == 1f,
                "late join after heat expires still receives its persistent cold suppression");
            Call(Heat, "UpdateAuthoritativeArtwork", false);
            Check(Map(Heat, "heatArtworkHistory").Count == 0, "multiplayer client cannot run the world authority pass");
            CheckBoundedTerrain();
            Console.WriteLine($"Completed {checks} thermal artwork dedicated-server, late-join, layer and gameplay-isolation checks.");
        }
        finally
        {
            Main.tile = tiles; Main.projectile = projectiles; Main.sectionManager = sections;
            Main.maxTilesX = width; Main.maxTilesY = height; Main.netMode = mode;
            Main.dedServ = server; Main.gameMenu = menu; Main.screenPosition = camera; Clock.SetValue(null, clock);
        }
    }

    private static void CheckBoundedTerrain()
    {
        Main.sectionManager = null; Main.netMode = NetmodeID.Server;
        Call(Frost, "ClearAllGlows"); Map(Heat, "heatedTiles").Clear();
        Tick(3000); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64, 3000);
        for (int y = 150; y < 250; y++)
        for (int x = 0; x < 256; x++) Map(Heat, "heatedTiles")[(x, y)] = new TileHeatData(3010, 1200, 0, 64);
        Tick(3100); Call(Frost, "UpdateAuthoritativeArtworkFrost");
        int small = (int)Heat.GetField("artworkTerrainProbes", All).GetValue(null);
        Check(small < 2000, "25,600 distant gameplay heat records do not enlarge small cold-region work");
        Type recordType = Heat.Assembly.GetType("SariaMod.TileGlow.FrostArtworkSnapshotEntry", true);
        IList records = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(recordType));
        // 63x31 anchors give exactly2048 support nodes, so the old1024
        // node cursor repeats identical boundaries instead of drifting.
        for (int y = 10; y < 72; y += 2)
        for (int x = 10; x < 136; x += 2)
            records.Add(Activator.CreateInstance(recordType, All, null, new object[] { x, y, false, 3000, 6000, 0f }, null));
        Call(Heat, "BeginArtworkSuppression", records);
        var visited = new System.Collections.Generic.HashSet<object>();
        for (int step = 0; step < 16; step++)
        {
            Call(Heat, "BeginArtworkSuppression", records);
            int probes = (int)Heat.GetField("artworkTerrainProbes", All).GetValue(null);
            Check(probes <= 1024 * 81 * 4, "terrain probe budget is fixed for slice " + step);
            foreach (DictionaryEntry entry in Map(Heat, "authoritativeArtwork")) visited.Add(entry.Key);
        }
        int supportCount = (int)Heat.GetField("artworkFrostSupport", All).GetValue(null).GetType().GetProperty("Count")
            .GetValue(Heat.GetField("artworkFrostSupport", All).GetValue(null));
        Check(visited.Count == supportCount && supportCount > 1024,
            "rotating bounded work reaches every cold-support node beyond the first slice");
        CheckCompleteInterpolation(records, recordType);
    }

    private static void CheckCompleteInterpolation(IList records, Type recordType)
    {
        var indices = new System.Collections.Generic.Dictionary<(int x, int y), int>();
        foreach (object value in (IEnumerable)Heat.GetField("artworkFrostSupport", All).GetValue(null))
            indices[((int x, int y))value] = indices.Count;
        Check(indices.Count == 2048, "old node slicing has exactly two fixed repeating slices in this regression");
        object target = null; int targetX = 0, targetY = 0;
        foreach (object record in records)
        {
            int tx = Field<int>(record, "X"), ty = Field<int>(record, "Y");
            int x = (int)MathF.Floor((tx + 0.5f) * 0.5f - 0.5f), y = (int)MathF.Floor((ty + 0.5f) * 0.5f - 0.5f);
            int slice = indices[(x, y)] / 1024;
            if (indices[(x + 1, y)] / 1024 == slice && indices[(x, y + 1)] / 1024 == slice
                && indices[(x + 1, y + 1)] / 1024 == slice) continue;
            target = record; targetX = tx; targetY = ty; break;
        }
        Check(target != null, "numerical fixture crosses the old individual-node slice boundary");
        bool solid = Main.tileSolid[TileID.Stone], top = Main.tileSolidTop[TileID.Stone];
        try
        {
            Main.tileSolid[TileID.Stone] = true; Main.tileSolidTop[TileID.Stone] = false;
            Tile tile = Main.tile[targetX, targetY]; tile.HasTile = true; tile.TileType = TileID.Stone;
            Map(Heat, "heatedTiles")[(targetX, targetY)] = new TileHeatData(3010, 1200, 0, 64);
            IList single = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(recordType));
            single.Add(target);
            Call(Heat, "BeginArtworkSuppression", single);
            float reference = (float)Call(Heat, "AuthoritativeArtworkAt", targetX, targetY, 3000);
            float splitReference = 0f;
            for (int slice = 0; slice < 2; slice++)
            {
                IDictionary split = (IDictionary)Activator.CreateInstance(Map(Heat, "authoritativeArtwork").GetType());
                foreach (DictionaryEntry entry in Map(Heat, "authoritativeArtwork"))
                    if (indices[((int x, int y))entry.Key] / 1024 == slice) split.Add(entry.Key, entry.Value);
                splitReference = Math.Max(splitReference, (float)Call(Heat, "LayerArtworkAt", split, targetX, targetY, 3000));
            }
            Check(splitReference < reference - 0.0001f, "the old split-node approach provably misses full coverage in this fixture");
            float observed = 0f;
            Heat.GetField("artworkSuppressionCursor", All).SetValue(null, 0);
            for (int round = 0; round < 16; round++)
            {
                Call(Heat, "BeginArtworkSuppression", records);
                observed = Math.Max(observed, (float)Call(Heat, "AuthoritativeArtworkAt", targetX, targetY, 3000));
            }
            Console.WriteLine($"Artwork slice diagnostic: target={targetX},{targetY}, unsliced={reference:R}, oldSplit={splitReference:R}, rotating={observed:R}.");
            Check(reference > 0.5f && Math.Abs(observed - reference) < 0.000001f,
                "complete bilinear groups reach the exact unsliced suppression at an old slice boundary");
        }
        finally { Main.tileSolid[TileID.Stone] = solid; Main.tileSolidTop[TileID.Stone] = top; }
    }
}
