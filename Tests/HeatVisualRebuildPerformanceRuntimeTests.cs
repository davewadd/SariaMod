using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Exercise the real four-tick preparation entry point with a fixed camera and
// world. The output fingerprint covers fields, ownership, exposure dates and
// material grids in insertion order, independently of benchmark timing.
internal static class HeatVisualRebuildPerformanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager);
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static object Call(string name, params object[] args) => Heat.GetMethod(name, All).Invoke(null, args);

    internal static void Run(bool baseline)
    {
        var prepare = Expression.Lambda<Action>(Expression.Block(
            Expression.Assign(Expression.Field(null, Heat.GetField("heatVisualTick", All)), Expression.Constant(int.MinValue)),
            Expression.Call(Heat.GetMethod("UpdateHeatVisualField", All)))).Compile();
        foreach (bool platforms in new[] { true, false })
        {
            SetUp(platforms);
            for (int i = 0; i < 12; i++) prepare();
            string fingerprint = Fingerprint();
            var elapsed = new double[45];
            long allocated = 0;
            for (int i = 0; i < elapsed.Length; i++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                prepare();
                elapsed[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            }
            if (Fingerprint() != fingerprint) throw new InvalidOperationException("Repeated full visual rebuild changed output.");
            if (allocated != 0) throw new InvalidOperationException("Full visual rebuild allocated after warmup: " + allocated);
            Array.Sort(elapsed);
            Console.WriteLine($"{(baseline ? "BEFORE" : "AFTER")} full visual rebuild, {(platforms ? "1056 platforms" : "1056 mixed shapes")}, history=8192: median={elapsed[22]:F3} ms, mean={elapsed.Average():F3} ms, p95={elapsed[42]:F3} ms, allocations={allocated / elapsed.Length} bytes/pass.");
            Console.WriteLine($"OUTPUT full {(platforms ? "platforms" : "mixed")}: visual={Map("heatVisualCurrent").Count}, artwork={Map("heatArtworkCurrent").Count}, bands={Map("heatBandCurrent").Count}, material={((ICollection)Heat.GetField("heatMaterialCells", All).GetValue(null)).Count}, sha256={fingerprint}");
        }
    }

    private static void SetUp(bool platforms)
    {
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        GameMain.sectionManager = null;
        GameMain.screenPosition = new Vector2(40 * 16, 30 * 16);
        GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        GameMain.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 1920, 1080));
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = true; GameMain.gameMenu = false;
        Call("ClearAllHeat"); TileGlowManager.ClearAllGlows();
        Call("InitializeOptimizedTileHeatRenderer");
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.dedServ = false;
        GameMain.tileSolid[TileID.Stone] = true;
        GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
        GameMain.tileSolid[TileID.Platforms] = GameMain.tileSolidTop[TileID.Platforms] = true;
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, 1000u);
        Heat.GetField("nextHeatVisualDiagnostic", All).SetValue(null, int.MaxValue);
        Type visual = Heat.GetNestedType("VisualHeatState", All);
        for (int i = 0; i < 1056; i++)
        {
            int x = 48 + (platforms ? i % 88 : i % 44 * 2);
            int y = 40 + (platforms ? i / 88 * 3 : i / 44 * 2);
            Tile tile = GameMain.tile[x, y];
            tile.HasTile = true; tile.TileType = platforms || i % 5 == 0 ? TileID.Platforms : TileID.Stone;
            if (!platforms && i % 5 != 0)
            { tile.Slope = (SlopeType)(i % 6 < 5 ? i % 6 : 0); tile.IsHalfBlock = i % 6 == 5; }
            Map("heatedTiles")[(x, y)] = new TileHeatData(950, 1200, 0f, 64f) { Intensity = 0.7f + i % 11 * 0.025f };
            Map("visualHeatStates")[(x, y)] = Activator.CreateInstance(visual, All, null,
                new object[] { 0.7f + i % 11 * 0.025f, (i % 7) / 20f, 1f }, null);
        }
        // Unheated solid scenery near the platforms exercises artwork transfer
        // and material-grid construction without creating additional heat sources.
        for (int y = 82; y < 86; y++)
        for (int x = 44; x < 140; x++)
        {
            Tile tile = GameMain.tile[x, y];
            if (tile.HasTile) continue;
            tile.HasTile = true; tile.TileType = TileID.Stone;
        }
        Type exposure = Heat.GetNestedType("ArtworkExposure", All);
        for (int i = 0; i < 8192; i++)
        {
            object value = Activator.CreateInstance(exposure);
            exposure.GetField("Tick", All).SetValue(value, 700);
            exposure.GetField("Strength", All).SetValue(value, 0.1f + (i % 13) * 0.02f);
            exposure.GetField("NewestTick", All).SetValue(value, 980);
            exposure.GetField("NewestStrength", All).SetValue(value, 0.08f + (i % 7) * 0.01f);
            Map("heatArtworkHistory")[(i % 128, i / 128)] = value;
        }
    }

    private static string Fingerprint()
    {
        var output = new StringBuilder();
        foreach (string name in new[] { "heatVisualCurrent", "heatVisualPrevious", "heatArtworkCurrent", "heatArtworkPrevious",
            "heatArtworkTicks", "previousHeatArtworkTicks", "heatBandCurrent", "heatBandPrevious" })
        {
            output.Append(name).Append(':');
            foreach (DictionaryEntry entry in Map(name)) { Append(output, entry.Key); Append(output, entry.Value); }
        }
        foreach (string name in new[] { "heatMaterialCells", "heatBandCells", "heatHazardFogSources" })
        {
            output.Append(name).Append(':');
            foreach (object entry in (IEnumerable)Heat.GetField(name, All).GetValue(null)) Append(output, entry);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(output.ToString())));
    }

    private static void Append(StringBuilder output, object value)
    {
        if (value is float number) { output.Append(BitConverter.SingleToInt32Bits(number)).Append(','); return; }
        if (value is int integer) { output.Append(integer).Append(','); return; }
        if (value is bool flag) { output.Append(flag ? 1 : 0).Append(','); return; }
        if (value == null) { output.Append("null,"); return; }
        foreach (FieldInfo field in value.GetType().GetFields(All).Where(f => !f.IsStatic).OrderBy(f => f.Name, StringComparer.Ordinal))
            Append(output, field.GetValue(value));
    }
}
