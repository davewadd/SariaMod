using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.Graphics.Light;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using Terraria.Utilities;

namespace SariaMod.Tiles
{
    public sealed class WaterBallTileLighting : ModSystem
    {
        private delegate void DrawEffectsOriginal(int x, int y, int type, SpriteBatch batch, ref TileDrawInfo data);
        private delegate void DrawEffectsHook(DrawEffectsOriginal original, int x, int y, int type, SpriteBatch batch, ref TileDrawInfo data);
        private static readonly MethodInfo drawEffects = typeof(TileLoader).GetMethod(nameof(TileLoader.DrawEffects));
        private static readonly MethodInfo postDraw = typeof(TileLoader).GetMethod(nameof(TileLoader.PostDraw));
        private static readonly DrawEffectsHook effectsHook = DrawEffects;
        private static readonly Action<Action<int, int, int, SpriteBatch>, int, int, int, SpriteBatch> postHook = PostDraw;

        public override void Load()
        {
            if (Main.dedServ) return;
            On.Terraria.Graphics.Light.TileLightScanner.ApplyTileLight += TileLight;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile += DrawFrame;
            On.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile_Flames += Flames;
            On.Terraria.GameContent.Drawing.TileDrawing.DrawTiles_EmitParticles += Particles;
            HookEndpointManager.Add(drawEffects, effectsHook);
            HookEndpointManager.Add(postDraw, postHook);
        }

        public override void Unload()
        {
            if (Main.dedServ) return;
            On.Terraria.Graphics.Light.TileLightScanner.ApplyTileLight -= TileLight;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile -= DrawFrame;
            On.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile_Flames -= Flames;
            On.Terraria.GameContent.Drawing.TileDrawing.DrawTiles_EmitParticles -= Particles;
            HookEndpointManager.Remove(drawEffects, effectsHook);
            HookEndpointManager.Remove(postDraw, postHook);
        }

        internal static bool IsExtinguished(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile || !Main.tileLighted[tile.TileType] || !TileObjectData.CheckWaterDeath(tile)) return false;
            TileObjectData data = TileObjectData.GetTileData(tile);
            int width = data?.Width ?? 1, height = data?.Height ?? 1;
            int left = x, top = y;
            if (width > 1)
                left -= tile.TileFrameX % data.CoordinateFullWidth / (data.CoordinateWidth + data.CoordinatePadding);
            if (height > 1)
            {
                int frameY = tile.TileFrameY % data.CoordinateFullHeight;
                for (int row = 0; row < height - 1 && frameY >= data.CoordinateHeights[row] + data.CoordinatePadding; row++)
                { frameY -= data.CoordinateHeights[row] + data.CoordinatePadding; top--; }
            }
            return WaterBallLiquidSystem.Intersects(new Vector2(left * 16, top * 16), width * 16, height * 16);
        }

        private static void TileLight(On.Terraria.Graphics.Light.TileLightScanner.orig_ApplyTileLight original,
            TileLightScanner self, Tile tile, int x, int y, ref FastRandom random, ref Vector3 color)
        {
            // This skips only this tile's emitted light, retaining sunlight,
            // wall light and all other contributions already in the accumulator.
            if (!IsExtinguished(x, y)) original(self, tile, x, y, ref random, ref color);
        }

        private static void DrawFrame(ILContext context)
        {
            var cursor = new ILCursor(context);
            if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchStfld<TileDrawInfo>(nameof(TileDrawInfo.tileFrameY))))
                throw new InvalidOperationException("The native tile drawing frame initialization was not found.");
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldarg, 6);
            cursor.Emit(OpCodes.Ldarg, 7);
            cursor.EmitDelegate<Action<TileDrawInfo, int, int>>(ExtinguishDrawFrame);
        }

        internal static void ExtinguishDrawFrame(TileDrawInfo data, int x, int y)
        {
            if (!IsExtinguished(x, y)) return;
            // Use Terraria's wired-off frames without changing the saved tile.
            int type = data.typeCache;
            if (TileID.Sets.Torch[type])
            { if (data.tileFrameX < 66) data.tileFrameX += 66; }
            else if (type == TileID.Campfire)
            { if (data.tileFrameY < 36) data.tileFrameY += 36; }
            else if (type == TileID.Chandeliers)
            { if (data.tileFrameX % 108 < 54) data.tileFrameX += 54; }
            else if (type == TileID.Candelabras || type == TileID.DiscoBall || type == TileID.PlasmaLamp
                || type == TileID.ChineseLanterns || type == TileID.PlatinumCandelabra)
            { if (data.tileFrameX < 36) data.tileFrameX += 36; }
            else if (type == TileID.Candles || type == TileID.WaterCandle || type == TileID.PlatinumCandle
                || type == TileID.PeaceCandle || type == TileID.HangingLanterns || type == TileID.Lamps || type == TileID.Lampposts)
            { if (data.tileFrameX == 0) data.tileFrameX = 18; }
            global::SariaMod.Diagnostics.WaterBallLiquidDiagnostics.ObserveLight(x, y, type);
        }

        private static void Flames(On.Terraria.GameContent.Drawing.TileDrawing.orig_DrawSingleTile_Flames original,
            TileDrawing self, Vector2 screen, Vector2 offset, int x, int y, TileDrawInfo data)
        {
            if (!IsExtinguished(x, y)) original(self, screen, offset, x, y, data);
        }

        private static void Particles(On.Terraria.GameContent.Drawing.TileDrawing.orig_DrawTiles_EmitParticles original,
            TileDrawing self, int y, int x, Tile tile, ushort type, short frameX, short frameY, Color color)
        {
            if (!IsExtinguished(x, y)) original(self, y, x, tile, type, frameX, frameY, color);
        }

        private static void DrawEffects(DrawEffectsOriginal original, int x, int y, int type, SpriteBatch batch, ref TileDrawInfo data)
        {
            if (!IsExtinguished(x, y)) original(x, y, type, batch, ref data);
        }

        private static void PostDraw(Action<int, int, int, SpriteBatch> original, int x, int y, int type, SpriteBatch batch)
        {
            if (!IsExtinguished(x, y)) original(x, y, type, batch);
        }
    }
}
