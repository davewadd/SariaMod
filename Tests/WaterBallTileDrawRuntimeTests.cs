using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using SariaMod.Tiles;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;

internal static partial class WaterSummonDrawRuntimeTests
{
    private static void CheckSubmergedTileDraw()
    {
        var savedHooks = new List<(FieldInfo Field, object Value)>();
        foreach (FieldInfo field in typeof(TileLoader).GetFields(All))
            if (field.IsStatic && field.FieldType.IsArray && typeof(Delegate).IsAssignableFrom(field.FieldType.GetElementType()))
            {
                savedHooks.Add((field, field.GetValue(null)));
                field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), 0));
            }
        foreach (Projectile projectile in Main.projectile) if (projectile != null) projectile.active = false;
        Projectile ball = Attach(typeof(WaterBall), 61, 300, 905);
        ball.Center = new Vector2(1608, 1608); ball.scale = 5;
        var liquid = new WaterBallLiquidSystem(); liquid.OnWorldLoad();
        var system = new WaterBallTileLighting();
        var renderer = new TileDrawing(null);
        typeof(TileDrawing).GetField("_localPlayer", All).SetValue(renderer, new Player());
        typeof(TileDrawing).GetField("_isActiveAndNotPaused", All).SetValue(renderer, false);
        Texture2D texture = Texture(123, 1, 256, 512);
        MethodInfo textureMethod = typeof(TileDrawing).GetMethod("GetTileDrawTexture", All, null, new[] { typeof(Tile), typeof(int), typeof(int) }, null);
        Func<TileDrawing, Tile, int, int, Texture2D> getTexture = (_, _, _, _) => texture;
        MethodInfo lighting = typeof(Lighting).GetMethod("GetColor", All, null, new[] { typeof(int), typeof(int) }, null);
        Func<int, int, Color> color = (_, _) => Color.White;
        MethodInfo flames = typeof(TileDrawing).GetMethod("DrawSingleTile_Flames", All);
        int flameCalls = 0;
        Action<TileDrawing, Vector2, Vector2, int, int, TileDrawInfo> flame = (_, _, _, _, _, _) => flameCalls++;
        HookEndpointManager.Add(textureMethod, getTexture);
        HookEndpointManager.Add(lighting, color);
        HookEndpointManager.Add(flames, flame);
        system.Load();
        Tile tile = Main.tile[100, 100];
        tile.ClearEverything(); tile.HasTile = true; tile.TileType = TileID.Torches;
        Main.tileLighted[TileID.Torches] = true;
        Main.tileFrame[TileID.Torches] = 0;
        Main.tileGlowMask[TileID.Torches] = -1;
        MethodInfo draw = typeof(TileDrawing).GetMethod("DrawSingleTile", All);
        void Draw()
        {
            commands.Clear();
            var data = new TileDrawInfo();
            try { draw.Invoke(renderer, new object[] { data, false, 0, Vector2.Zero, Vector2.Zero, 100, 100 }); }
            catch (TargetInvocationException exception)
            {
                Console.WriteLine($"Native tile draw fixture: frame={data.tileFrameX},{data.tileFrameY}, type={data.typeCache}, texture={data.drawTexture != null}, light={data.tileLight}, size={data.tileWidth},{data.tileHeight}, final={data.finalColor}, submissions={commands.Count}.");
                foreach (var frame in new System.Diagnostics.StackTrace(exception.InnerException).GetFrames())
                    Console.WriteLine($"Draw failure: {frame.GetMethod()}, IL={frame.GetILOffset():X}.");
                throw;
            }
        }
        try
        {
            Draw();
            Check(commands.Any(command => command.Kind == 123 && Math.Abs(command.SourceX * texture.Width - 66) < .01f)
                && flameCalls == 0, "real native torch draw submits its unlit frame and suppresses the flame pass under water");
            Check(tile.TileFrameX == 0 && tile.HasTile && tile.LiquidAmount == 0,
                "native submerged rendering leaves every saved torch property intact");
            ball.active = false; Draw();
            Check(commands.Any(command => command.Kind == 123 && command.SourceX == 0) && flameCalls == 1,
                "the same native tile draw restores its lit frame and flame when water disappears");
            ball.active = true; tile.TileFrameY = 8 * 22; Draw();
            Check(commands.Any(command => command.Kind == 123 && command.SourceX == 0) && flameCalls == 2,
                "waterproof torch keeps its lit sprite and native flame pass while submerged");
        }
        finally
        {
            system.Unload();
            HookEndpointManager.Remove(flames, flame);
            HookEndpointManager.Remove(lighting, color);
            HookEndpointManager.Remove(textureMethod, getTexture);
            foreach (var saved in savedHooks) saved.Field.SetValue(null, saved.Value);
            tile.ClearEverything(); ball.active = false; liquid.OnWorldUnload();
        }
    }
}
