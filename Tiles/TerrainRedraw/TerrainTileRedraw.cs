using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.TileGlow;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Tiles.TerrainRedraw
{
    // DEBUG (2026-12-22): every fourth frame Terraria redraws all solid tiles in view,
    // which took 9 to 20 ms, most of a frame's time, with or without any effect. The
    // plain blocks among them (whole ground, stone, ore and brick tiles) are drawn here
    // in one go with exactly the light Terraria gives each of their pieces
    // (LitTerrainImage.cs), and Terraria's own loop draws everything else as before:
    // slopes, half blocks, glowing or animated tiles, tiles touching a liquid, furniture.
    public sealed class TerrainTileRedraw : ModSystem
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        // How far a tile that draws past its own cell is assumed to reach, in tiles.
        private const int Overhang = 2;

        private enum Cell : byte
        {
            // Nothing to draw, or Terraria draws it and stays within its cell.
            Native,
            // Terraria draws it and may reach into the cells next to it.
            NativeReaching,
            Plain,
            // The fire's image draws it (HeatMoltenTerrain.Native.cs).
            Skipped
        }

        private delegate void EmitParticlesCall(TileDrawing self, int row, int column, Tile tile, ushort type, short frameX, short frameY, Color light);

        private static bool[] plainTypes = Array.Empty<bool>(), solidLayerTypes = Array.Empty<bool>(), particleTypes = Array.Empty<bool>();
        private static bool otherModsDraw;
        private static EmitParticlesCall emitParticles;
        private static LitTerrainImage image;
        private static Cell[] cells = Array.Empty<Cell>();
        private static Rectangle area;
        private static readonly Dictionary<int, int> groupOfTexture = new();
        private static readonly List<Group> groups = new();
        private static ushort[] cellGroups = Array.Empty<ushort>();

        private struct Group
        {
            internal Texture2D Texture;
            internal float TexelX, TexelY;
            internal int Type, Count, Next;
            // Main.shine, which only multiplies for the types drawn here: 1 for most.
            internal Vector128<float> Shine;
        }

        public override void Load()
        {
            if (Main.dedServ) return;
            TerrainLight.Load();
            emitParticles = typeof(TileDrawing).GetMethod("DrawTiles_EmitParticles", Hidden).CreateDelegate<EmitParticlesCall>();
            IL.Terraria.GameContent.Drawing.TileDrawing.Draw += TakePlainTiles;
        }

        public override void Unload()
        {
            if (Main.dedServ) return;
            IL.Terraria.GameContent.Drawing.TileDrawing.Draw -= TakePlainTiles;
            TerrainLight.Unload();
            TerrainRedraw.Reset();
            emitParticles = null;
            area = Rectangle.Empty;
            groups.Clear(); groupOfTexture.Clear();
            LitTerrainImage owned = image;
            image = null;
            if (owned != null) Main.QueueMainThreadAction(owned.Dispose);
        }

        public override void PostSetupContent()
        {
            if (Main.dedServ) return;
            // Another mod that looks at or draws on every tile must keep being asked in Terraria's order.
            otherModsDraw = TileHooks("HookPreDraw").Any() || TileHooks("HookPostDraw").Any() || TileHooks("HookSetSpriteEffects").Any()
                || TileHooks("HookDrawEffects").Any(hook => hook.Target is not IceTileLighting);
        }

        private static IEnumerable<Delegate> TileHooks(string name)
            => ((Array)typeof(TileLoader).GetField(name, Hidden).GetValue(null)).Cast<Delegate>();

        public override void OnWorldLoad()
        {
            if (Main.dedServ) return;
            plainTypes = new bool[TileLoader.TileCount];
            solidLayerTypes = new bool[TileLoader.TileCount];
            particleTypes = new bool[TileLoader.TileCount];
            for (int type = 0; type < plainTypes.Length; type++)
            {
                plainTypes[type] = IsPlain(type);
                solidLayerTypes[type] = TileID.Sets.DrawTileInSolidLayer[type] ?? Main.tileSolid[type];
                particleTypes[type] = Main.tileShine[type] > 0 || type is TileID.CorruptGrass or TileID.Ebonstone or TileID.Demonite
                    or TileID.Meteorite or TileID.Hellstone or TileID.HellstoneBrick or TileID.Ebonsand or TileID.LeafBlock or TileID.LivingMahoganyLeaves;
            }
        }

        // A block Terraria draws the plain way: its 16 by 16 frame, tinted by the light.
        // The names left out are the solid blocks its drawing code treats specially.
        private static bool IsPlain(int type)
        {
            if (!Main.tileSolid[type] || Main.tileSolidTop[type] || Main.tileFrameImportant[type] || Main.tileGlowMask[type] != -1
                || TileID.Sets.NotReallySolid[type] || TileID.Sets.Platforms[type] || TileID.Sets.HasOutlines[type]
                || TileID.Sets.DrawTileInSolidLayer[type] == false) return false;
            if (type >= TileID.Count) return IsPlain(TileLoader.GetTile(type));
            return type is not (TileID.RainbowBrick or TileID.Cog or TileID.Waterfall or TileID.Lavafall or TileID.Honeyfall
                or TileID.Confetti or TileID.ConfettiBlack or TileID.Bubble or TileID.EchoBlock or TileID.SandFallBlock or TileID.SnowFallBlock
                or TileID.GoldStarryGlassBlock or TileID.BlueStarryGlassBlock or TileID.ConveyorBeltLeft or TileID.ConveyorBeltRight
                or TileID.TeamBlockRed or TileID.TeamBlockGreen or TileID.TeamBlockBlue or TileID.TeamBlockYellow or TileID.TeamBlockPink
                or TileID.TeamBlockWhite or TileID.Grate
                or (>= TileID.AmethystGemspark and <= TileID.AmberGemspark));
        }

        private static bool IsPlain(ModTile tile) => tile.AnimationFrameHeight == 0
            && !new[] { "PreDraw", "PostDraw", "DrawEffects", "SetSpriteEffects", "SetDrawPositions", "AnimateIndividualTile" }
                .Any(name => tile.GetType().GetMethod(name).DeclaringType != typeof(ModTile));

        // Terraria's loop over the tiles in view gets a call before it starts and a
        // check at its top that skips the tiles already drawn.
        private static void TakePlainTiles(ILContext context)
        {
            var cursor = new ILCursor(context);
            var bounds = new int[4];
            if (!cursor.TryGotoNext(MoveType.Before, instruction => instruction.MatchCall<TileDrawing>("GetScreenDrawArea")))
                throw new InvalidOperationException("The native tile draw area was not found.");
            Instruction argument = cursor.Next.Previous;
            for (int i = 3; i >= 0; i--, argument = argument.Previous)
                if (!argument.MatchLdloca(out bounds[i])) throw new InvalidOperationException("The native tile draw bounds were not found.");
            int column = -1, row = -1;
            if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchCallvirt(out var method) && method.Name == "get_Value"
                    && method.DeclaringType.Name.StartsWith("ThreadLocal"), instruction => instruction.MatchStloc(out _)))
                throw new InvalidOperationException("The start of the native tile loop was not found.");
            cursor.Emit(OpCodes.Ldarg_0); cursor.Emit(OpCodes.Ldarg_1); cursor.Emit(OpCodes.Ldarg_3);
            foreach (int bound in bounds) cursor.Emit(OpCodes.Ldloc, bound);
            cursor.Emit(OpCodes.Call, typeof(TerrainTileRedraw).GetMethod(nameof(BeginTileLoop)));
            if (!cursor.TryGotoNext(MoveType.AfterLabel, instruction => instruction.MatchLdsflda<Main>(nameof(Main.tile)),
                    instruction => instruction.MatchLdloc(out column), instruction => instruction.MatchLdloc(out row)))
                throw new InvalidOperationException("The native tile loop was not found.");
            ILCursor end = cursor.Clone();
            if (!end.TryGotoNext(instruction => instruction.MatchCall(typeof(TileLoader), nameof(TileLoader.PostDraw)))
                || !end.TryGotoNext(MoveType.AfterLabel, instruction => instruction.MatchLdloc(row), instruction => instruction.MatchLdcI4(1), instruction => instruction.MatchAdd()))
                throw new InvalidOperationException("The end of the native tile loop was not found.");
            ILLabel next = end.MarkLabel();
            cursor.Emit(OpCodes.Ldloc, column); cursor.Emit(OpCodes.Ldloc, row);
            cursor.Emit(OpCodes.Call, typeof(TerrainTileRedraw).GetMethod(nameof(IsDrawn)));
            cursor.Emit(OpCodes.Brtrue, next);
        }

        // Public because the patched native method calls it directly.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsDrawn(int x, int y)
        {
            uint column = unchecked((uint)(x - area.X)), row = unchecked((uint)(y - area.Y));
            return column < (uint)area.Width && row < (uint)area.Height && cells[(int)row * area.Width + (int)column] >= Cell.Plain;
        }

        // Called by the patched native method before its loop, with that loop's bounds.
        public static void BeginTileLoop(TileDrawing drawing, bool solidLayer, bool intoRenderTargets, int firstX, int lastX, int firstY, int lastY)
        {
            area = Rectangle.Empty;
            if (!solidLayer || !intoRenderTargets || otherModsDraw || !TerrainRedraw.Active) return;
            var view = new Rectangle(firstX - 2, firstY, lastX - firstX + 4, lastY - firstY + 4);
            try { DrawPlainTiles(drawing, view); }
            catch (Exception exception) { TerrainRedraw.HandBack("tile", exception); return; }
            area = view;
        }

        private static void DrawPlainTiles(TileDrawing drawing, Rectangle view)
        {
            int plain = FindPlainTiles(view);
            if (plain == 0) return;
            image ??= new LitTerrainImage();
            image.Begin(view.Width, view.Height, plain);
            GroupByTexture(drawing, view);
            AddTiles(drawing, view);
            image.DrawArtThenLight(view.X * 16 - (int)Main.Camera.UnscaledPosition.X + Main.offScreenRange,
                view.Y * 16 - (int)Main.Camera.UnscaledPosition.Y + Main.offScreenRange);
        }

        // Sorts the tiles in view into plain ones and the rest. Returns how many are plain.
        private static int FindPlainTiles(Rectangle view)
        {
            int length = view.Width * view.Height;
            if (cells.Length < length) { cells = new Cell[length]; cellGroups = new ushort[length]; }
            TileTypeData[] types = Main.tile.GetData<TileTypeData>();
            TileWallWireStateData[] states = Main.tile.GetData<TileWallWireStateData>();
            LiquidData[] liquids = Main.tile.GetData<LiquidData>();
            int height = Main.tile.Height;
            Player player = Main.LocalPlayer;
            bool marksTiles = player.findTreasure || player.dangerSense;
            bool effects = TileGlowManager.HasRetainedTileVisuals || TileHeatManager.HasHeatCoats || TileHeatManager.HasMoltenSkip;
            int plain = 0;
            for (int x = view.Left; x < view.Right; x++)
            {
                int index = x * height + view.Top, cell = x - view.Left;
                for (int y = view.Top; y < view.Bottom; y++, index++, cell += view.Width)
                {
                    ref TileWallWireStateData state = ref states[index];
                    int type = types[index].Type;
                    if (!state.HasTile) { cells[cell] = Cell.Native; continue; }
                    if (!plainTypes[type]) { cells[cell] = solidLayerTypes[type] ? Cell.NativeReaching : Cell.Native; continue; }
                    cells[cell] = Cell.Native;
                    // A slope, half block or actuated tile, a half block beside it, or a liquid behind it.
                    if (state.IsActuated || state.IsHalfBlock || state.Slope != SlopeType.Solid
                        || states[index - height].IsHalfBlock || states[index + height].IsHalfBlock
                        || state.TileColor == PaintID.IlluminantPaint || Main.tileFrame[type] != 0) continue;
                    if (!TileID.Sets.BlocksWaterDrawingBehindSelf[type] && (liquids[index - 1].Amount | liquids[index + 1].Amount
                        | liquids[index - height].Amount | liquids[index + height].Amount) != 0) continue;
                    if (marksTiles && (player.findTreasure && Main.IsTileSpelunkable(x, y) || player.dangerSense && TileDrawing.IsTileDangerous(x, y, player))) continue;
                    if (effects)
                    {
                        if (TileHeatManager.SkipsNativeTile(x, y)) { cells[cell] = Cell.Skipped; continue; }
                        if (TileGlowManager.TryGetObjectFrost(x, y, out _) || TileHeatManager.TryGetObjectHeat(x, y, out _)) continue;
                    }
                    cells[cell] = Cell.Plain;
                    plain++;
                }
            }
            return plain - KeepOrderAroundReachingTiles(view);
        }

        // Terraria draws column by column, so a tile hides whatever an earlier one drew
        // into its cell. The plain tiles are drawn before all others here, so those
        // right after a tile that may reach out of its cell stay with Terraria.
        private static int KeepOrderAroundReachingTiles(Rectangle view)
        {
            int kept = 0;
            for (int row = 0; row < view.Height; row++)
            for (int column = 0; column < view.Width; column++)
            {
                if (cells[row * view.Width + column] != Cell.NativeReaching) continue;
                for (int x = column; x <= Math.Min(view.Width - 1, column + Overhang); x++)
                for (int y = Math.Max(0, x == column ? row + 1 : row - Overhang); y <= Math.Min(view.Height - 1, row + Overhang); y++)
                {
                    ref Cell cell = ref cells[y * view.Width + x];
                    if (cell != Cell.Plain) continue;
                    cell = Cell.Native;
                    kept++;
                }
            }
            return kept;
        }

        private static void GroupByTexture(TileDrawing drawing, Rectangle view)
        {
            groups.Clear(); groupOfTexture.Clear();
            int lastKey = -1, lastGroup = -1;
            for (int row = 0, cell = 0; row < view.Height; row++)
            for (int column = 0; column < view.Width; column++, cell++)
            {
                if (cells[cell] != Cell.Plain) continue;
                Tile tile = Main.tile[view.X + column, view.Y + row];
                int key = tile.TileType << 5 | tile.TileColor;
                if (key != lastKey)
                {
                    lastKey = key;
                    if (!groupOfTexture.TryGetValue(key, out lastGroup)) groupOfTexture[key] = lastGroup = AddGroup(drawing, tile, view.X + column, view.Y + row);
                }
                cellGroups[cell] = (ushort)lastGroup;
                CollectionsMarshal.AsSpan(groups)[lastGroup].Count++;
            }
            foreach (ref Group group in CollectionsMarshal.AsSpan(groups)) group.Next = image.AddRun(group.Texture, group.Count);
        }

        private static int AddGroup(TileDrawing drawing, Tile tile, int x, int y)
        {
            Main.instance.LoadTiles(tile.TileType);
            Texture2D texture = drawing.GetTileDrawTexture(tile, x, y);
            Vector3 shine = Vector3.One;
            if (Main.tileShine2[tile.TileType]) Main.shine(ref shine, tile.TileType);
            groups.Add(new Group { Texture = texture, Type = tile.TileType, TexelX = 1f / texture.Width, TexelY = 1f / texture.Height, Shine = TerrainLightMath.Create(shine) });
            return groups.Count - 1;
        }

        private static void AddTiles(TileDrawing drawing, Rectangle view)
        {
            ref Vector128<float> raw = ref TerrainLight.Copy(view);
            int stride = TerrainLight.Stride;
            Vector128<float> brightness = Vector128.Create(TerrainLight.Brightness), toBytes = Vector128.Create(TerrainLight.Brightness * 255f);
            IceTileLighting.GetPieceLimits(drawing, out Color high, out Color medium);
            bool particles = !Main.gamePaused && Main.instance.IsActive, tints = IceTileLighting.HasTints;
            Span<Group> group = CollectionsMarshal.AsSpan(groups);
            for (int row = 0, cell = 0; row < view.Height; row++)
            for (int column = 0; column < view.Width; column++, cell++)
            {
                if (cells[cell] != Cell.Plain) continue;
                int x = view.X + column, y = view.Y + row;
                Tile tile = Main.tile[x, y];
                ref Group art = ref group[cellGroups[cell]];
                image.SetTile(art.Next++, column, row, tile.TileFrameX, tile.TileFrameY, art.TexelX, art.TexelY);

                ref Vector128<float> center = ref Unsafe.Add(ref raw, row * stride + column);
                Color light = TerrainLightMath.ToColor(TerrainLightMath.Bytes(center, toBytes));
                if (particles && particleTypes[tile.TileType])
                    emitParticles(drawing, y, x, tile, tile.TileType, tile.TileFrameX, tile.TileFrameY, light);
                int pieces = tints ? IceTileLighting.TintAndCountPieces(x, y, ref light, high, medium) : IceTileLighting.CountPieces(light, high, medium);
                // Terraria leaves a tile in full darkness out.
                if (light.R == 0 && light.G == 0 && light.B == 0) LightWhole(column, row, 0);
                else if (pieces == 9) LightNine(column, row, ref center, stride, light, brightness, art.Shine);
                else if (pieces == 4) LightFour(column, row, ref center, stride, light, brightness, art.Shine);
                else LightWhole(column, row, (Main.tileShine2[art.Type] ? Main.shine(light, art.Type) : light).PackedValue);
            }
        }

        private static void LightWhole(int column, int row, uint color)
        {
            Vector128<uint> four = Vector128.Create(color);
            image.SetLight(column, row, four, four, four, four);
        }

        // One piece's tint in DrawSingleTile_SlicedBlock: halfway between the tile's own
        // light, already rounded to bytes, and a neighbor's, then the shine of its type.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> Piece(Vector128<float> neighbor, Vector128<float> own, Vector128<float> brightness, Vector128<float> shine)
        {
            Vector128<float> tint = Sse.Multiply(Sse.Add(Sse.Multiply(neighbor, brightness), own), Vector128.Create(.5f));
            return Sse2.ConvertToVector128Int32WithTruncation(Sse.Multiply(Sse.Multiply(tint, shine), Vector128.Create(255f)));
        }

        private static void LightNine(int column, int row, ref Vector128<float> center, int stride,
            Color light, Vector128<float> brightness, Vector128<float> shine)
        {
            Vector128<float> own = TerrainLightMath.ToLight(light);
            Vector128<uint> middle = Line(ref center);
            image.SetLight(column, row, Line(ref Unsafe.Add(ref center, -stride)), middle, middle, Line(ref Unsafe.Add(ref center, stride)));

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            Vector128<uint> Line(ref Vector128<float> neighbors)
            {
                Vector128<int> wide = Piece(neighbors, own, brightness, shine);
                return TerrainLightMath.Pack(Piece(Unsafe.Add(ref neighbors, -1), own, brightness, shine), wide, wide,
                    Piece(Unsafe.Add(ref neighbors, 1), own, brightness, shine));
            }
        }

        // Each quarter leans to the darker of the two neighbors at its corner.
        private static void LightFour(int column, int row, ref Vector128<float> center, int stride,
            Color light, Vector128<float> brightness, Vector128<float> shine)
        {
            Vector128<float> own = TerrainLightMath.ToLight(light);
            TerrainLightMath.DarkerNeighbors(ref center, stride, out var upLeft, out var upRight, out var downLeft, out var downRight);
            Vector128<int> a = Piece(upLeft, own, brightness, shine), b = Piece(upRight, own, brightness, shine);
            Vector128<int> c = Piece(downLeft, own, brightness, shine), d = Piece(downRight, own, brightness, shine);
            Vector128<uint> upper = TerrainLightMath.Pack(a, a, b, b), lower = TerrainLightMath.Pack(c, c, d, d);
            image.SetLight(column, row, upper, upper, lower, lower);
        }
    }
}
