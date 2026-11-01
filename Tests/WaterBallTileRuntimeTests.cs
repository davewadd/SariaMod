using System;
using System.Reflection;
using MonoMod.RuntimeDetour.HookGen;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using SariaMod.Tiles;
using Terraria;
using Terraria.DataStructures;
using Terraria.Graphics.Light;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private delegate void TileCountsFixture(ReadOnlySpan<int> counts);

    private static void CheckWaterCampfire(WaterSummonField field, int x, int y)
    {
        MethodInfo reset = typeof(SystemLoader).GetMethod("ResetNearbyTileEffects", All);
        MethodInfo counts = typeof(SystemLoader).GetMethod("TileCountsAvailable", All);
        MethodInfo nearby = typeof(TileLoader).GetMethod("NearbyEffects", All);
        Action resetHook = () => { };
        TileCountsFixture countsHook = _ => { };
        Action<int, int, int, bool> nearbyHook = (_, _, _, _) => { };
        HookEndpointManager.Add(reset, resetHook); HookEndpointManager.Add(counts, countsHook); HookEndpointManager.Add(nearby, nearbyHook);
        var scene = new SceneMetrics();
        void Scan() => scene.ScanAndExportToMain(new SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = new Vector2(x * 16, y * 16) });
        try
        {
            Scan(); Check(!scene.HasCampfire, "native nearby-effects scan removes warmth from a submerged ordinary campfire");
            Tile dry = GameMain.tile[x + 30, y]; dry.HasTile = true; dry.TileType = TileID.Campfire;
            Scan(); Check(scene.HasCampfire, "a separate dry campfire still supplies warmth beside an extinguished one");
            dry.ClearEverything();
            Tile wet = GameMain.tile[x, y]; wet.TileFrameX = 54;
            Scan(); Check(scene.HasCampfire, "native waterproof campfire keeps both its flame and warmth under water");
            wet.TileFrameX = 0;
            field.Projectile.active = false;
            Scan(); Check(scene.HasCampfire, "campfire warmth returns after water disappears without changing its saved state");
            field.Projectile.active = true;
        }
        finally
        {
            HookEndpointManager.Remove(nearby, nearbyHook); HookEndpointManager.Remove(counts, countsHook); HookEndpointManager.Remove(reset, resetHook);
        }
    }

    private static void CheckWaterTiles(WaterSummonField field)
    {
        TileObjectData.Initialize();
        TorchID.Initialize();
        var liquids = new WaterBallLiquidSystem();
        var lights = new WaterBallTileLighting();
        MethodInfo disabled = typeof(WaterBallTileLighting).GetMethod("IsExtinguished", All);
        MethodInfo drawFrame = typeof(WaterBallTileLighting).GetMethod("ExtinguishDrawFrame", All);
        // The water check wraps the scan's call to ApplyTileLight, so light is
        // read through the real per-tile scan.
        MethodInfo tileLight = typeof(TileLightScanner).GetMethod("GetTileLight", All);
        FieldInfo lightHooks = typeof(TileLoader).GetField("HookModifyLight", All);
        object oldHooks = lightHooks.GetValue(null);
        lightHooks.SetValue(null, Array.CreateInstance(lightHooks.FieldType.GetElementType(), 0));
        FieldInfo wallLightHooks = typeof(WallLoader).GetField("HookModifyLight", All);
        object oldWallHooks = wallLightHooks.GetValue(null);
        wallLightHooks.SetValue(null, Array.CreateInstance(wallLightHooks.FieldType.GetElementType(), 0));
        bool oldServer = GameMain.dedServ;
        uint oldTick = GameMain.GameUpdateCount;
        GameMain.dedServ = false;
        liquids.Load(); liquids.OnWorldLoad();
        lights.Load();
        int x = (int)field.Projectile.Center.X / 16 + 5, y = (int)field.Projectile.Center.Y / 16;
        Tile torch = GameMain.tile[x, y];
        TileDrawInfo DrawData(Tile tile) => new TileDrawInfo { tileCache = tile, typeCache = tile.TileType,
            tileFrameX = tile.TileFrameX, tileFrameY = tile.TileFrameY };
        bool Off(int tx, int ty) => (bool)disabled.Invoke(null, new object[] { tx, ty });
        Vector3 Light()
        {
            object[] args = { x, y, Vector3.Zero };
            tileLight.Invoke(new TileLightScanner(), args);
            return (Vector3)args[2];
        }
        // The same tile and scan without any torch emission.
        Vector3 Unlit()
        {
            GameMain.tileLighted[TileID.Torches] = false;
            try { return Light(); }
            finally { GameMain.tileLighted[TileID.Torches] = true; }
        }
        try
        {
            GameMain.tileLighted[TileID.Torches] = true;
            GameMain.tileLighted[TileID.Campfire] = true;
            GameMain.tileLighted[TileID.Candles] = true;
            GameMain.tileLighted[TileID.Candelabras] = true;
            torch.HasTile = true; torch.TileType = TileID.Torches; torch.TileFrameX = torch.TileFrameY = 0;
            Check(TileObjectData.CheckWaterDeath(torch) && Off(x, y), "native ordinary torch water-sensitivity switches off inside field");
            Check(Light() == Unlit(), "actual native tile scanner removes torch emission but preserves ambient and wall light");
            TileDrawInfo data = DrawData(torch); drawFrame.Invoke(null, new object[] { data, x, y });
            Check(data.tileFrameX == 66 && torch.TileFrameX == 0 && torch.HasTile && torch.LiquidAmount == 0,
                "torch uses native unlit sprite while saved tile, switch state and liquid amount remain unchanged");
            torch.TileFrameX = 88; data = DrawData(torch); drawFrame.Invoke(null, new object[] { data, x, y });
            Check(data.tileFrameX == 88 && torch.TileFrameX == 88, "already switched-off side torch remains off without changing orientation");
            torch.TileFrameX = 0;
            foreach (int style in new[] { 8, 11, 17 })
            {
                torch.TileFrameY = (short)(style * 22);
                Check(!TileObjectData.CheckWaterDeath(torch) && !Off(x, y), "native waterproof torch style " + style + " stays exempt");
            }
            torch.TileFrameY = 0;
            field.Projectile.active = false;
            Console.WriteLine($"Light release fixture: tile={x},{y}, coreCenter={GameMain.projectile[7].Center}, extinguished={Off(x, y)}, nativeLight={Light()}.");
            Check(!Off(x, y) && (Light() - Unlit()).LengthSquared() > .1f, "torch resumes native lighting immediately after field removal");
            field.Projectile.active = true;
            torch.TileType = TileID.Campfire;
            data = DrawData(torch); drawFrame.Invoke(null, new object[] { data, x, y });
            Check(data.tileFrameY == 36 && torch.TileFrameY == 0, "ordinary campfire renders its extinguished frame without editing its switch state");
            CheckWaterCampfire(field, x, y);
            torch.TileFrameX = 54;
            Check(!Off(x, y), "native underwater campfire style remains lit");
            torch.TileType = TileID.Candelabras; torch.TileFrameX = torch.TileFrameY = 0;
            Console.WriteLine($"Native candelabra water sensitivity={TileObjectData.CheckWaterDeath(torch)}.");
            data = DrawData(torch); drawFrame.Invoke(null, new object[] { data, x, y });
            Check(Off(x, y) == TileObjectData.CheckWaterDeath(torch), "other fixtures follow actual native water sensitivity rather than a blanket light ban");
            torch.ClearEverything();
            // Only the lower row touches the curved surface, but the complete
            // multi-tile flame must switch off consistently.
            float radius = field.Projectile.scale * 28;
            float dxToSurface = x * 16 - field.Projectile.Center.X;
            float curvedSurface = field.Projectile.Center.Y - MathF.Sqrt(radius * radius - dxToSurface * dxToSurface);
            int edgeY = (int)Math.Floor(curvedSurface / 16) - 1;
            for (int dx = 0; dx < 3; dx++)
            for (int dy = 0; dy < 2; dy++)
            {
                Tile part = GameMain.tile[x + dx, edgeY + dy]; part.HasTile = true; part.TileType = TileID.Campfire;
                part.TileFrameX = (short)(dx * 18); part.TileFrameY = (short)(dy * 18);
            }
            Console.WriteLine($"Campfire edge fixture: curveY={curvedSurface}, rows={edgeY},{edgeY+1}, off={Off(x, edgeY)}/{Off(x+2, edgeY+1)}.");
            Check(Off(x, edgeY) && Off(x + 2, edgeY + 1), "partial submersion disables every part of a multi-tile flame");
            for (int dx = 0; dx < 3; dx++) for (int dy = 0; dy < 2; dy++) GameMain.tile[x + dx, edgeY + dy].ClearEverything();

            GameMain.dedServ = true;
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)600);
            torch.ClearEverything(); torch.LiquidType = LiquidID.Lava; torch.LiquidAmount = 255;
            liquids.PostUpdateWorld();
            Check(!torch.HasTile && torch.LiquidType == LiquidID.Lava && torch.LiquidAmount == 255,
                "projectile water leaves native lava intact instead of creating obsidian");
            torch.ClearEverything(); torch.LiquidType = LiquidID.Honey; torch.LiquidAmount = 255;
            liquids.PostUpdateWorld();
            Check(torch.HasTile && torch.TileType == TileID.HoneyBlock && torch.LiquidAmount == 0,
                "projectile water retains its existing honey block reaction");
            torch.ClearEverything(); torch.HasTile = true; torch.TileType = TileID.Torches;
            torch.LiquidType = LiquidID.Lava; torch.LiquidAmount = 255;
            liquids.PostUpdateWorld();
            Check(torch.HasTile && torch.TileType == TileID.Torches && torch.LiquidAmount == 255,
                "field liquid reactions cannot replace or destroy placed fixtures");
            torch.ClearEverything(); torch.LiquidType = LiquidID.Water; torch.LiquidAmount = 120;
            liquids.PostUpdateWorld();
            Check(!torch.HasTile && torch.LiquidAmount == 120, "native water amount is preserved");
            torch.LiquidType = LiquidID.Honey;
            GameMain.netMode = NetmodeID.MultiplayerClient; liquids.PostUpdateWorld();
            Check(!torch.HasTile && torch.LiquidAmount == 120, "multiplayer observers do not perform world reactions");
            GameMain.netMode = NetmodeID.SinglePlayer;
            field.Projectile.active = false; liquids.PostUpdateWorld();
            Check(!torch.HasTile && torch.LiquidAmount == 120, "dismissed water cannot create reaction blocks");
            field.Projectile.active = true;
        }
        finally
        {
            GameMain.dedServ = false; lights.Unload(); GameMain.dedServ = oldServer;
            GameMain.netMode = NetmodeID.SinglePlayer;
            torch.ClearEverything();
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, oldTick);
            lightHooks.SetValue(null, oldHooks);
            wallLightHooks.SetValue(null, oldWallHooks);
            liquids.Unload();
        }
    }
}
