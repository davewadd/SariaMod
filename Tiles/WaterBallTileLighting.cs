using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.Graphics.Light;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SariaMod.Tiles
{
    public sealed class WaterBallTileLighting : ModSystem
    {
        // Each of these runs for every tile Terraria draws or lights. Instead of
        // detouring them, their single native call sites are wrapped so ordinary
        // tiles pay one inexpensive check and the native call itself is unchanged.
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly MethodInfo applyTileLight = typeof(TileLightScanner).GetMethod("ApplyTileLight", Hidden);
        private static readonly MethodInfo flames = typeof(TileDrawing).GetMethod("DrawSingleTile_Flames", Hidden);
        private static readonly MethodInfo particles = typeof(TileDrawing).GetMethod("DrawTiles_EmitParticles", Hidden);
        private static readonly MethodInfo drawEffects = typeof(TileLoader).GetMethod(nameof(TileLoader.DrawEffects));
        private static readonly MethodInfo postDraw = typeof(TileLoader).GetMethod(nameof(TileLoader.PostDraw));
        private static readonly MethodInfo skipsTile = typeof(WaterBallTileLighting).GetMethod(nameof(SkipsTile));

        public override void Load()
        {
            if (Main.dedServ) return;
            IL.Terraria.Graphics.Light.TileLightScanner.GetTileLight += TileLight;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile += DrawFrame;
            IL.Terraria.GameContent.Drawing.TileDrawing.Draw += PostDraw;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawBasicTile += Flames;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawGrass += Particles;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawMultiTileGrassInWind += Particles;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawMultiTileVinesInWind += Particles;
        }

        public override void Unload()
        {
            if (Main.dedServ) return;
            IL.Terraria.Graphics.Light.TileLightScanner.GetTileLight -= TileLight;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawSingleTile -= DrawFrame;
            IL.Terraria.GameContent.Drawing.TileDrawing.Draw -= PostDraw;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawBasicTile -= Flames;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawGrass -= Particles;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawMultiTileGrassInWind -= Particles;
            IL.Terraria.GameContent.Drawing.TileDrawing.DrawMultiTileVinesInWind -= Particles;
        }

        // The check the patched native methods call; public so they can. Kept
        // small so the common cases, no Water Ball or an unlit tile type, can
        // inline. IsExtinguished repeats both tests, so the result is the same.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool SkipsTile(int x, int y) => WaterBallLiquidSystem.MayHaveWaterBodies
            && Main.tileLighted[Main.tile[x, y].TileType] && IsExtinguished(x, y);

        internal static bool IsExtinguished(int x, int y)
        {
            if (!WaterBallLiquidSystem.MayHaveWaterBodies) return false;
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

        // Skips only this tile's emitted light, retaining sunlight, wall
        // light and all other contributions already in the accumulator.
        private static void TileLight(ILContext context) => SkipWhenExtinguished(context, applyTileLight, 1, 2);

        private static void DrawFrame(ILContext context)
        {
            var cursor = new ILCursor(context);
            if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchStfld<TileDrawInfo>(nameof(TileDrawInfo.tileFrameY))))
                throw new InvalidOperationException("The native tile drawing frame initialization was not found.");
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldarg, 6);
            cursor.Emit(OpCodes.Ldarg, 7);
            cursor.EmitDelegate<Action<TileDrawInfo, int, int>>(ExtinguishDrawFrame);
            SkipWhenExtinguished(context, drawEffects, 0, 1);
            SkipWhenExtinguished(context, particles, 1, 0);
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

        private static void PostDraw(ILContext context) => SkipWhenExtinguished(context, postDraw, 0, 1);
        private static void Flames(ILContext context) => SkipWhenExtinguished(context, flames, 2, 3);
        // Terraria passes the row before the column here.
        private static void Particles(ILContext context) => SkipWhenExtinguished(context, particles, 1, 0);

        // Wraps the method's one call to target in "if (!SkipsTile(x, y))",
        // where x and y are the call's own arguments at those parameter indices.
        // The arguments pass through locals so the check can read them.
        private static void SkipWhenExtinguished(ILContext context, MethodInfo target, int xParameter, int yParameter)
        {
            var cursor = new ILCursor(context);
            if (!cursor.TryGotoNext(MoveType.AfterLabel, instruction => instruction.MatchCallOrCallvirt(target)))
                throw new InvalidOperationException($"The native call to {target.Name} in {context.Method.Name} was not found.");
            Type[] types = target.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
            if (!target.IsStatic) types = types.Prepend(target.DeclaringType).ToArray();
            int first = target.IsStatic ? 0 : 1;
            var arguments = new VariableDefinition[types.Length];
            for (int i = 0; i < types.Length; i++)
                context.Body.Variables.Add(arguments[i] = new VariableDefinition(context.Import(types[i])));
            for (int i = arguments.Length - 1; i >= 0; i--) cursor.Emit(OpCodes.Stloc, arguments[i]);
            ILLabel skip = cursor.DefineLabel();
            cursor.Emit(OpCodes.Ldloc, arguments[first + xParameter]);
            cursor.Emit(OpCodes.Ldloc, arguments[first + yParameter]);
            cursor.Emit(OpCodes.Call, skipsTile);
            cursor.Emit(OpCodes.Brtrue, skip);
            foreach (VariableDefinition argument in arguments) cursor.Emit(OpCodes.Ldloc, argument);
            cursor.Index++;
            cursor.MarkLabel(skip);
            if (cursor.TryGotoNext(instruction => instruction.MatchCallOrCallvirt(target)))
                throw new InvalidOperationException($"{context.Method.Name} has more than one native call to {target.Name}.");
        }
    }
}
