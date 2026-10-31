using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Synthetic engine fixture, without a world file, GPU, live game or sockets.
// --baseline measures the previously built DLL before the optimization.
internal static class ThermalMaintenanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Type Frost => typeof(TileGlowManager);
    private static int checks;

    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault(arg => !arg.StartsWith("--"))
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(args.Contains("--baseline")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    private static object Call(Type type, string method, params object[] args) => type.GetMethod(method, All).Invoke(null, args);
    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static T Field<T>(object record, string field) => (T)record.GetType().GetField(field, All).GetValue(record);
    private static void Tick(int tick) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)tick);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: thermal maintenance: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool baseline)
    {
        Console.WriteLine("Compiled mod: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        ResetWorld();
        if (!baseline)
        {
            TileThermalInteractionRuntimeTests.Run();
            HeatArtworkPersistenceRuntimeTests.Run();
            ThermalArtworkClockRuntimeTests.Run();
            TerrainArtworkIdentityRuntimeTests.Run();
            ThermalArtworkAuthorityRuntimeTests.Run();
            ThermalArtworkSyncRuntimeTests.Run();
            CheckMaintenance();
        }
        Benchmark(baseline);
        Console.WriteLine($"Completed {checks} focused frost-maintenance regression checks.");
    }

    private static void ResetWorld()
    {
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        GameMain.sectionManager = null;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        GameMain.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 800, 600));
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = true; GameMain.gameMenu = false;
        Call(Heat, "ClearAllHeat"); TileGlowManager.ClearAllGlows();
        GameMain.netMode = NetmodeID.Server;
        GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = true;
        Tick(900);
    }

    private static void Place(int x, int y, ushort type, bool wall = false)
    {
        Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = type;
        tile.WallType = wall ? WallID.Stone : (ushort)0;
    }

    private static void CheckMaintenance()
    {
        ResetWorld();
        var maintain = (Action)Frost.GetMethod("UpdateAuthoritativeArtworkFrost", All).CreateDelegate(typeof(Action));
        Place(100, 100, TileID.Platforms, true); Place(101, 100, TileID.Plants);
        TileGlowManager.ApplyGlowToTile(100, 100, 0, 64, 3000);
        object tileBefore = Map(Frost, "glowingTiles")[(100, 100)];
        object wallBefore = Map(Frost, "wallGlows")[(100, 100)];
        Tick(1000); maintain();
        Check(Map(Frost, "artworkFrostHistory").Contains((100, 100, false))
            && Map(Frost, "artworkFrostHistory").Contains((100, 100, true))
            && Map(Frost, "artworkFrostHistory").Contains((101, 100, false)),
            "ice-only maintenance still records foreground, wall and off-camera fringe identities");
        Check(tileBefore.Equals(Map(Frost, "glowingTiles")[(100, 100)])
            && wallBefore.Equals(Map(Frost, "wallGlows")[(100, 100)]),
            "ice-only shortcut preserves frost timing, mechanics and visual state exactly");
        object snapshot = Call(Frost, "CaptureArtworkFrost", (object)null);
        object[] savedRecords = ((IEnumerable)snapshot).Cast<object>().ToArray();

        Tick(1010);
        TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, owner: 0, damage: 50);
        Check(TileHeatManager.IsTileHeated(100, 100)
            && ((TileGlowData)Map(Frost, "glowingTiles")[(100, 100)]).Intensity == 0f,
            "fresh heat immediately heats the tile and removes chill after an ice-only pass");
        Tick(1050); maintain();
        float burned = Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, false)], "Suppression");
        Check(burned > 0f && Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, true)], "Suppression") > 0f,
            "terrain heat reactivates foreground and wall appearance interaction");
        Check(savedRecords.SequenceEqual(((IEnumerable)snapshot).Cast<object>()),
            "reusing maintenance storage cannot mutate an earlier network snapshot");

        Tick(1060); TileGlowManager.ApplyGlowToTile(100, 100, 0, 64, 3000); maintain();
        Check(!TileHeatManager.IsTileHeated(100, 100)
            && ((TileGlowData)Map(Frost, "glowingTiles")[(100, 100)]).Intensity == 1f,
            "fresh frost can remove the heat again and restore full chill");
        Check((float)Call(Heat, "AuthoritativeArtworkAt", 100, 100, 900) == 0f,
            "returning to ice-only maintenance clears the old heat lookup");

        Tick(1100); Call(Heat, "RememberHeatArtwork", 50, 50, 1f, 1100);
        maintain();
        burned = Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, false)], "Suppression");
        Check(Map(Heat, "heatedTiles").Count == 0 && burned > 0f,
            "beam artwork alone reactivates suppression even without damaging heat tiles");
        Place(103, 100, TileID.Plants); TileGlowManager.ApplyGlowToTile(103, 100, 0, 64, 3000);
        Tick(1112); maintain();
        object laterSnapshot = Call(Frost, "CaptureArtworkFrost", (object)null);
        Check(((IList)laterSnapshot).Count > savedRecords.Length
            && savedRecords.SequenceEqual(((IEnumerable)snapshot).Cast<object>()),
            "subsequent frost additions use current records while older snapshots remain independent");
        Tick(2301); Call(Heat, "ExpireHeatArtworkHistory", 2301); maintain();
        Check(Map(Heat, "heatArtworkHistory").Count == 0
            && Field<float>(Map(Frost, "artworkFrostHistory")[(100, 100, false)], "Suppression") == burned,
            "heat expiration preserves the already burned frost mask on the shortcut");
        Tick(10000); maintain();
        Check(((IList)Call(Frost, "CaptureArtworkFrost", (object)null)).Count == 0,
            "frost history still expires during ice-only maintenance");

        TileGlowManager.ClearAllGlows();
        Check(((IList)Frost.GetField("artworkFrostSuppressionRecords", All).GetValue(null)).Count == 0,
            "world cleanup releases the reusable records");
    }

    private static void Benchmark(bool baseline)
    {
        ResetWorld();
        for (int y = 20; y < 70; y++)
        for (int x = 20; x < 120; x++)
        {
            Place(x, y, TileID.Plants, (x + y) % 2 == 0);
            TileGlowManager.ApplyGlowToTile(x, y, 0, 64, 3000);
        }
        Tick(1000);
        var maintain = (Action)Frost.GetMethod("UpdateAuthoritativeArtworkFrost", All).CreateDelegate(typeof(Action));
        Console.WriteLine($"Synthetic workload: {Map(Frost, "glowingTiles").Count} frozen tiles, {Map(Frost, "wallGlows").Count} frozen walls.");
        Measure("ice only", maintain, baseline);
        Tick(1010); Call(Heat, "RememberHeatArtwork", 0, 0, 1f, 1010);
        Measure("retained heat present", maintain, baseline);
    }

    private static void Measure(string label, Action maintain, bool baseline)
    {
        for (int i = 0; i < 10; i++) maintain();
        const int passes = 80;
        var durations = new double[passes];
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < passes; i++)
        {
            long start = Stopwatch.GetTimestamp();
            maintain();
            durations[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Array.Sort(durations);
        Console.WriteLine($"{(baseline ? "BEFORE" : "AFTER")} {label}: median={durations[passes / 2]:F3} ms, "
            + $"p95={durations[(int)(passes * .95)]:F3} ms, allocations={allocated / passes} bytes/pass.");
        if (!baseline) Check(allocated / passes < 256, label + " avoids allocating a fresh field-sized record list on each pass");
    }
}
