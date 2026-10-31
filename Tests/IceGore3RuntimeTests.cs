using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Gores;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

// Run after building SariaMod. Uses the installed engine and compiled mod, with
// an in-memory tile grid and unloaded texture assets; no game or save is opened.
internal static class IceGore3RuntimeTests
{
    private static IceGore3 ice;
    private static int passed;

    public static int Main(string[] args)
    {
        string install = args.Length > 0 ? args[0]
            : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        passed++;
        Console.WriteLine("PASS: " + name);
    }

    private static void Register(ModGore modGore, int type)
    {
        typeof(ModGore).GetProperty("Type").SetValue(modGore, type);
        ContentInstance.Register(modGore);
    }

    private static Gore Spawn(float yVelocity = -10f)
    {
        var gore = new Gore { active = true, type = ice.Type, position = new Vector2(1600f, 1600f),
            velocity = new Vector2(2f, yVelocity), scale = 2f, timeLeft = 600, sticky = true };
        typeof(Gore).GetProperty("ModGore").SetValue(gore, ice);
        GameMain.gore[0] = gore;
        typeof(FrozenGoreSystem).GetMethod("RecordGoreCreation", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { gore, null });
        return gore;
    }

    private static void Reset()
    {
        FrozenGoreSystem.ClearAllTrackedGores();
        GameMain.gore = new Gore[GameMain.maxGore + 1];
        AdvanceClock();
    }

    private static void Tick(Gore gore)
    {
        AdvanceClock();
        gore.Update();
    }

    private static void AdvanceClock()
    {
        typeof(GameMain).GetField("_gameUpdateCount", BindingFlags.NonPublic | BindingFlags.Static)
            .SetValue(null, (uint)(GameMain.GameUpdateCount + 1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        Console.WriteLine("Initializing installed engine in memory.");
        GameMain.netMode = 0;
        GameMain.dedServ = false;
        Lighting.Mode = Terraria.Graphics.Light.LightMode.Color;
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            null, new object[] { (ushort)256, (ushort)256 }, null);
        for (int x = 0; x < 256; x++)
        for (int y = 0; y < 256; y++)
        {
            Tile tile = GameMain.tile[x, y];
            if (y >= 104) { tile.HasTile = true; tile.TileType = 1; }
        }
        GameMain.tileSolid[1] = true;
        if (Environment.GetEnvironmentVariable("SARIA_TILE_MATERIAL_ONLY") == "1")
        {
            IceTileNativeLightingRuntimeTests.Run();
            IceFrostMaterialRuntimeTests.Run();
            IceFrostDrawRuntimeTests.Run();
            IceFrostCoatingIntegrationTests.Run();
            IceObjectGuardRuntimeTests.Run();
            IceObjectSpriteRuntimeTests.Run();
            TileThermalInteractionRuntimeTests.Run();
            HeatMoltenTerrainRuntimeTests.Run();
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_ATTACHMENT_SYNC_BASELINE") == "1")
        {
            SariaAttachmentSyncRuntimeTests.RunBaseline();
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_WATERBALL_LINK_BASELINE") == "1")
        {
            WaterBallVisualLinkRuntimeTests.RunBaseline();
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_EDGE_RECHARGE_BASELINE") == "1")
        {
            IceEdgeRechargeRuntimeTests.RunBaseline();
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_WALL_FLAG_BASELINE") == "1")
        {
            Tile tile = GameMain.tile[100, 100]; tile.HasTile = true; tile.TileType = 1; tile.WallType = 1;
            bool saved = Terraria.ID.TileID.Sets.DrawsWalls[1];
            try
            {
                Terraria.ID.TileID.Sets.DrawsWalls[1] = true;
                SariaMod.TileGlow.TileGlowManager.ApplyGlowToTile(100, 100, 0f, 64f);
                int count = (int)typeof(SariaMod.TileGlow.TileGlowManager).GetProperty("WallActiveCount", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                Console.WriteLine($"Diagnostic: compiled15 solid DrawsWalls admission={count}, expected=1.");
            }
            finally { Terraria.ID.TileID.Sets.DrawsWalls[1] = saved; SariaMod.TileGlow.TileGlowManager.ClearAllGlows(); }
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_OBJECT_GUARD_BASELINE") == "1")
        {
            IceObjectGuardRuntimeTests.Run(true);
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_FROST_REENTRY") == "1")
        {
            IceFrostTransitionRuntimeTests.Run();
            return;
        }
        if (Environment.GetEnvironmentVariable("SARIA_FROST_BASELINE") == "1")
        {
            IceFrostTransitionRuntimeTests.RunBaseline();
            return;
        }
        ice = new IceGore3();
        Register(ice, 1); // Plain vanilla physics, arrays already contain this index.
        Register(new IceGore1(), 2);
        Register(new IceGore2(), 3);
        Register(new ChilledHitGore(), 4);
        TextureAssets.Gore[1] = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            null, new object[] { "ice-runtime-test" }, null);
        Reset();

        Gore old = Spawn();
        old.alpha = 255;
        Tick(old);
        Assert(!old.active && old.timeLeft > 1, "old setup alpha deactivates in real Gore.Update despite remaining lifetime");

        Reset();
        Gore piece = Spawn();
        Assert(piece.GetAlpha(Color.White) == Color.Transparent && piece.alpha == 0,
            "fresh piece is invisible before first update without touching engine alpha");
        Tick(piece);
        Assert(piece.active && piece.position.Y < 1600f && piece.alpha == 0,
            "hidden piece survives first real engine update and moves upward");
        int ticks = 1;
        while (piece.active && piece.velocity.Y <= 0f && ticks++ < 150)
        {
            AssertHidden(piece);
            Tick(piece);
        }
        Assert(piece.active && piece.velocity.Y > 0f, "vanilla gravity reaches actual descent");
        Tick(piece);
        byte firstAlpha = piece.GetAlpha(Color.White).A;
        Assert(firstAlpha > 0 && firstAlpha < 255 && piece.alpha == 0,
            "first descending update begins partial fade while engine alpha stays zero");
        for (int i = 0; i < 19; i++) Tick(piece);
        Assert(piece.active && piece.GetAlpha(Color.White).A == 255, "fade reaches full opacity after 20 updates");
        piece.alpha = 255;
        Assert(piece.GetAlpha(Color.White) == Color.Transparent, "temporary draw-hook suppression remains respected");
        piece.alpha = 0;
        bool landed = false;
        for (int i = 0; i < 600 && piece.active; i++)
        {
            Tick(piece);
            if (piece.velocity.Y == 0f) { landed = true; break; }
        }
        Assert(landed && piece.position.Y < 104 * 16, "real tile collision stops descent above the floor");
        for (int i = 0; i < 800 && piece.active; i++) Tick(piece);
        Assert(!piece.active, "normal engine lifetime eventually retires the visible piece");

        Reset();
        piece = Spawn(0f);
        ice.Update(piece);
        Assert(piece.GetAlpha(Color.White) == Color.Transparent, "zero velocity alone does not start fade");
        piece.velocity.Y = -1f;
        for (int i = 0; i < 310; i++) { AdvanceClock(); ice.Update(piece); }
        Assert(piece.GetAlpha(Color.White) == Color.Transparent, "elapsed setup time does not force visibility");

        Reset();
        piece = Spawn();
        for (int i = 1; i < 448; i++) GameMain.gore[i] = new Gore { active = true };
        Tick(piece);
        Assert(piece.timeLeft <= 1, "448 active gores release setup protection");
        for (int i = 1; i < 448; i++) GameMain.gore[i].active = false;
        Tick(piece);
        Assert(piece.timeLeft <= 1, "falling counts do not restore revoked immunity");

        Reset();
        piece = Spawn();
        piece.timeLeft = 1;
        Tick(piece);
        Assert(piece.timeLeft <= 1, "pre-expired timer is never revived");
        Console.WriteLine($"Completed {passed} engine regression checks.");
        SnowfallDustRuntimeTests.Run();
        IceWaterBallEmissionRuntimeTests.Run();
        IceTileRechargeRuntimeTests.Run();
        IceEdgeRechargeRuntimeTests.Run();
        IceTileVisualTransitionRuntimeTests.Run();
        IceTileFogRuntimeTests.Run();
        IceTileNativeLightingRuntimeTests.Run();
        FrostWaveRuntimeTests.Run();
        Cold4LightRuntimeTests.Run();
        IceFrostMaterialRuntimeTests.Run();
        IceFrostDrawRuntimeTests.Run();
        IceFrostCoatingIntegrationTests.Run();
        IceFrostTransitionRuntimeTests.Run();
        IceObjectFrostMathRuntimeTests.Run();
        IceObjectGuardRuntimeTests.Run();
        IceObjectEffectAssetRuntimeTests.Run();
        IceObjectSpriteRuntimeTests.Run();
        IceFrostCoverageRuntimeTests.Run();
        IceFrostProducerRuntimeTests.Run();
        IceWallGlowRuntimeTests.Run();
        IceFrostCapacityRuntimeTests.Run();
        IceFrostBreathRuntimeTests.Run();
        IceWallSpriteRuntimeTests.Run();
        SariaAttachmentSyncRuntimeTests.Run();
        WaterBallVisualLinkRuntimeTests.Run();
        IceFrostSnapshotRuntimeTests.Run();
        IceGoreLightRuntimeTests.Run();
        DerpyRodNpcRuntimeTests.Run();
        TileHeatSnapshotRuntimeTests.Run();
        HookshotGrabRadiusRuntimeTests.Run();
        TileThermalInteractionRuntimeTests.Run();
        HeatEnvironmentRuntimeTests.Run();
        HeatHazardFogRuntimeTests.Run();
        HeatArtworkHazardRuntimeTests.Run();
        HeatMoltenTerrainRuntimeTests.Run();
        HeatScreenVisualRuntimeTests.Run();
        HeatObjectSpriteRuntimeTests.Run();
        HeatArtworkPersistenceRuntimeTests.Run();
        ThermalArtworkClockRuntimeTests.Run();
        TerrainArtworkIdentityRuntimeTests.Run();
        ThermalArtworkAuthorityRuntimeTests.Run();
        ThermalArtworkSyncRuntimeTests.Run();
        ThermalEnvironmentProfilerRuntimeTests.Run();
    }

    private static void AssertHidden(Gore gore)
    {
        if (gore.GetAlpha(Color.White) != Color.Transparent || gore.alpha != 0)
            throw new InvalidOperationException("Rising piece became visible or changed engine alpha.");
    }
}
