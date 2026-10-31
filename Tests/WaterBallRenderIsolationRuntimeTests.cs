using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics.Light;
using Terraria.ID;

internal static partial class WaterSummonDrawRuntimeTests
{
    private static void CheckVirtualWaterRenderIsolation()
    {
        foreach (Projectile p in Main.projectile) if (p != null) p.active = false;
        Projectile ball = Attach(typeof(WaterBall), 63, 300, 906);
        ball.Center = new Vector2(1608, 1608); ball.scale = 6;
        var reads = new WaterBallLiquidReads();
        var scanner = new TileLightScanner();
        MethodInfo sunlight = typeof(TileLightScanner).GetMethod("ApplySurfaceLight", All);
        Vector3 Sun(int x, int y)
        {
            object[] args = { Main.tile[x, y], x, y, Vector3.Zero };
            sunlight.Invoke(scanner, args);
            return (Vector3)args[3];
        }
        Color oldColor = Main.tileColor;
        Vector2 oldScreen = Main.screenPosition;
        int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight, oldMaxY = Main.maxTilesY, oldRange = Main.offScreenRange;
        bool oldDirect = Main.drawToScreen, oldWallLight = Main.wallLight[0];
        var oldBlack = TextureAssets.BlackTile;
        float oldAlpha = Main.liquidAlpha[0];
        MethodInfo brightness = typeof(Lighting).GetMethod("Brightness", All);
        // Feed the real scanner's daylight into the real black-tile pass. This
        // isolates light propagation, not the liquid reads or draw decision.
        Func<int, int, float> sample = (x, y) => { Vector3 light = Sun(x, y); return (light.X + light.Y + light.Z) / 3f; };
        MethodInfo timing = typeof(TimeLogger).GetMethod("DrawTime", All);
        Action<int, double> ignoreTiming = (_, _) => { };
        MethodInfo overdraw = typeof(Main).GetMethod("GetScreenOverdrawOffset", All);
        Func<Point> screenOffset = () => Point.Zero;
        MethodInfo partial = typeof(TileDrawing).GetMethod("DrawPartialLiquid", All);
        int partials = 0;
        Action<TileDrawing, Tile, Vector2, Rectangle, int, Color> captureLiquid = (_, _, _, _, _, _) => partials++;
        MethodInfo colorMethod = typeof(Lighting).GetMethod("GetColor", All, null, new[] { typeof(int), typeof(int) }, null);
        Func<int, int, Color> white = (_, _) => Color.White;
        HookEndpointManager.Add(brightness, sample);
        HookEndpointManager.Add(timing, ignoreTiming);
        HookEndpointManager.Add(overdraw, screenOffset);
        HookEndpointManager.Add(partial, captureLiquid);
        HookEndpointManager.Add(colorMethod, white);
        try
        {
            Main.tileColor = Color.White; Main.wallLight[0] = true;
            Main.screenPosition = new Vector2(1520, 1520);
            Main.screenWidth = Main.screenHeight = 160; Main.maxTilesY = 600;
            Main.offScreenRange = 0; Main.drawToScreen = true; Main.liquidAlpha[0] = 1;
            TextureAssets.BlackTile = Asset(Texture(124, 1, 16, 16));
            for (int x = 88; x <= 114; x++)
            for (int y = 88; y <= 114; y++) Main.tile[x, y].ClearEverything();
            Vector3 before = Sun(100, 100);
            typeof(WaterBallLiquidReads).GetMethod("InstallAssembly", All).Invoke(null, new object[] { typeof(Main).Assembly });
            Vector3 after = Sun(100, 100);
            commands.Clear();
            typeof(Main).GetMethod("DrawBlack", All).Invoke(Main.instance, new object[] { true });
            int black = commands.Count;
            var renderer = new TileDrawing(null);
            Tile stone = Main.tile[100, 100]; stone.HasTile = true; stone.TileType = TileID.Stone;
            stone.Slope = SlopeType.SlopeDownRight;
            var data = new TileDrawInfo { tileCache = stone, typeCache = TileID.Stone };
            MethodInfo behind = typeof(TileDrawing).GetMethod("DrawTile_LiquidBehindTile", All);
            object[] drawArgs = { true, 0, Vector2.Zero, Vector2.Zero, 100, 100, data };
            behind.Invoke(renderer, drawArgs);
            Console.WriteLine($"Native water rendering diagnostic: sunBefore={before}, sunWithField={after}, blackSubmissions={black}, phantomLiquidSubmissions={partials}.");
            Check(before == Vector3.One && after == before && black == 0,
                "shared gameplay water does not remove daylight or make the native black-tile pass cover open air");
            Check(partials == 0, "native slope artwork does not draw phantom tile liquid inside a field");
            stone.ClearEverything(); stone.LiquidAmount = 255; stone.LiquidType = LiquidID.Water;
            Check(Sun(100, 100) == Vector3.Zero && scanner.GetMaskMode(100, 100) == LightMaskMode.Water,
                "real tile water still blocks direct daylight and uses native water attenuation");
            stone.ClearEverything();
            Check(scanner.GetMaskMode(100, 100) == LightMaskMode.None,
                "field artwork does not add a second tile-grid attenuation mask");
            stone.HasTile = true; stone.TileType = TileID.Stone; stone.Slope = SlopeType.SlopeDownRight;
            Main.tile[99, 100].LiquidAmount = 255;
            behind.Invoke(renderer, drawArgs);
            Check(partials > 0, "native neighboring liquid still draws behind sloped terrain");
        }
        finally
        {
            reads.Unload(); ball.active = false;
            HookEndpointManager.Remove(brightness, sample); HookEndpointManager.Remove(timing, ignoreTiming);
            HookEndpointManager.Remove(overdraw, screenOffset);
            HookEndpointManager.Remove(partial, captureLiquid); HookEndpointManager.Remove(colorMethod, white);
            for (int x = 88; x <= 114; x++)
            for (int y = 88; y <= 114; y++) Main.tile[x, y].ClearEverything();
            Main.tileColor = oldColor; Main.wallLight[0] = oldWallLight; Main.screenPosition = oldScreen;
            Main.screenWidth = oldWidth; Main.screenHeight = oldHeight; Main.maxTilesY = oldMaxY;
            Main.offScreenRange = oldRange; Main.drawToScreen = oldDirect; Main.liquidAlpha[0] = oldAlpha;
            TextureAssets.BlackTile = oldBlack;
        }
    }
}
