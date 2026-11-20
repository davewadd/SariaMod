using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Performance;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-19: the tile effects "need to be progressed further
    // with optimizations"). With a cave heated, the heat lights make Terraria draw
    // every tile in view on each of its tile redraws: about 10,000 tiles and 19 ms
    // on every fourth frame in the 2026-11-19 recording, against about 1,200 tiles
    // in the same cave unheated. The fire image already draws each of those tiles'
    // own texture for the glow, so a plain, deeply buried heated tile is now drawn
    // there instead: its texture times its light, exactly what Terraria draws for
    // a one piece tile, and Terraria is told to skip it.
    //
    // The two must never disagree, or a tile is drawn by neither. So:
    //  - only tiles this file knows Terraria draws in the plain way are taken:
    //    whole, unpainted natural ground with nothing shiny, glowing or animated,
    //    buried at least two tiles deep (no liquid or open edge beside them);
    //  - what Terraria's tile image skipped at its last redraw is remembered, and
    //    every later fire draw draws at least those tiles until the next redraw;
    //  - Terraria only skips tiles a fire draw prepared within the last two frames.
    public partial class TileHeatManager
    {
        private static bool[] moltenNativeTypes;
        // The tiles the last prepared fire draw draws itself, and the ones
        // Terraria's tile image left out at its last redraw.
        private static byte[] moltenNativeMask = Array.Empty<byte>(), moltenSkipMask = Array.Empty<byte>();
        private static Rectangle moltenNativeArea, moltenSkipArea;
        private static ulong moltenNativeFrame;
        // Tiles taken for the next redraw to skip, and tiles only drawn because
        // the last redraw skipped them (marked 2: never handed on to the next).
        private static int moltenNativeCount, moltenLeftoverCount;
        private static bool MoltenNativesPrepared => moltenNativeCount + moltenLeftoverCount > 0;
        private static bool moltenSolidRebuild;

        internal static bool HasMoltenSkip => moltenSkipArea.Width != 0;

        private static bool IsMoltenNativeType(int type)
        {
            bool[] types = moltenNativeTypes ??= BuildMoltenNativeTypes();
            return (uint)type < (uint)types.Length && types[type];
        }

        private static bool[] BuildMoltenNativeTypes()
        {
            var types = new bool[TileID.Count];
            foreach (int type in new int[] { TileID.Dirt, TileID.Stone, TileID.Grass, TileID.CorruptGrass, TileID.Ebonstone,
                TileID.ClayBlock, TileID.Sand, TileID.Ash, TileID.Mud, TileID.JungleGrass, TileID.HallowedGrass, TileID.Ebonsand,
                TileID.Pearlsand, TileID.Pearlstone, TileID.Silt, TileID.SnowBlock, TileID.IceBlock, TileID.CorruptIce,
                TileID.HallowedIce, TileID.CrimsonGrass, TileID.FleshIce, TileID.Crimstone, TileID.Slush, TileID.Crimsand,
                TileID.Marble, TileID.Granite, TileID.Sandstone, TileID.HardenedSand, TileID.CorruptHardenedSand,
                TileID.CrimsonHardenedSand, TileID.CorruptSandstone, TileID.CrimsonSandstone, TileID.HallowHardenedSand,
                TileID.HallowSandstone, TileID.GreenMoss, TileID.BrownMoss, TileID.RedMoss, TileID.BlueMoss, TileID.PurpleMoss })
            {
                // Named natural ground, and still nothing Terraria treats specially.
                types[type] = Main.tileSolid[type] && !Main.tileSolidTop[type] && !Main.tileFrameImportant[type]
                    && Main.tileBlockLight[type] && !Main.tileShine2[type] && Main.tileShine[type] == 0
                    && !Main.tileSpelunker[type] && Main.tileOreFinderPriority[type] == 0 && !Main.tileLighted[type]
                    && Main.tileGlowMask[type] <= 0 && !TileID.Sets.NotReallySolid[type];
            }
            return types;
        }

        // Whether this material cell is one the fire draw can stand in for.
        private static bool IsMoltenNativeTile(Tile tile, int x, int y)
            => !tile.IsHalfBlock && (int)tile.Slope == 0 && tile.TileColor == 0 && IsMoltenNativeType(tile.TileType)
                && HeatRouteDepth(x, y) >= 2;

        // Burial depth of a heated tile the last walk saw, or -1.
        private static int HeatRouteDepth(int x, int y)
        {
            uint column = unchecked((uint)(x - heatRouteLeft)), row = unchecked((uint)(y - heatRouteTop));
            if (column >= (uint)heatRouteWidth || row >= (uint)heatRouteHeight) return -1;
            return heatRouteMask[(int)row * heatRouteWidth + (int)column] - 1;
        }

        // Asked by the tile redraw hook for every tile (IceObjectSpriteRenderer.Pre).
        internal static bool SkipsNativeTile(int x, int y) => moltenSolidRebuild && InMoltenSkip(x, y);

        private static bool InMoltenSkip(int x, int y)
        {
            Rectangle area = moltenSkipArea;
            uint column = unchecked((uint)(x - area.Left)), row = unchecked((uint)(y - area.Top));
            return column < (uint)area.Width && row < (uint)area.Height && moltenSkipMask[(int)row * area.Width + (int)column] != 0;
        }

        // Terraria is about to redraw its solid tile image.
        private static void BeginMoltenSolidRebuild()
        {
            moltenSolidRebuild = false;
            if (!Diagnostics.ThermalRework.Debug || Main.drawToScreen || moltenNativeCount == 0
                || moltenDrawFrame - moltenNativeFrame > 2 || moltenNativeArea.Width == 0)
            {
                moltenSkipArea = Rectangle.Empty;
                return;
            }
            int cells = moltenNativeArea.Width * moltenNativeArea.Height;
            if (moltenSkipMask.Length < cells) moltenSkipMask = new byte[cells];
            for (int i = 0; i < cells; i++) moltenSkipMask[i] = (byte)(moltenNativeMask[i] == 1 ? 1 : 0);
            moltenSkipArea = moltenNativeArea;
            moltenSolidRebuild = true;
        }

        private static void EndMoltenSolidRebuild() => moltenSolidRebuild = false;

        private static void BeginMoltenNativeMask(int left, int top, int right, int bottom)
        {
            int width = Math.Max(0, right - left + 1), height = Math.Max(0, bottom - top + 1), cells = width * height;
            if (moltenNativeMask.Length < cells) moltenNativeMask = new byte[cells];
            else Array.Clear(moltenNativeMask, 0, cells);
            moltenNativeArea = new Rectangle(left, top, width, height);
            moltenNativeFrame = moltenDrawFrame;
            moltenNativeCount = moltenLeftoverCount = 0;
        }

        private static bool MarkMoltenNative(int x, int y)
        {
            Rectangle area = moltenNativeArea;
            uint column = unchecked((uint)(x - area.Left)), row = unchecked((uint)(y - area.Top));
            if (column >= (uint)area.Width || row >= (uint)area.Height) return false;
            moltenNativeMask[(int)row * area.Width + (int)column] = 1;
            moltenNativeCount++;
            return true;
        }

        // What Terraria tints a one piece tile with: its light, and under psychic
        // the tint IceTileLighting gives a heated tile.
        private static Color MoltenNativeLight(int x, int y, float pinkTurn)
        {
            Color light = Lighting.GetColor(x, y);
            if (pinkTurn > 0f)
            {
                Vector3 original = light.ToVector3();
                light = new Color(Vector3.Lerp(original, Vector3.Max(original, new Vector3(.9f, .35f, .78f)), pinkTurn * .35f));
            }
            light.A = 255;
            return light;
        }

        // Tiles Terraria's tile image skipped that this prepare did not otherwise
        // take: heat that has just gone, for the few frames until the next redraw.
        private static void PrepareSkippedMoltenTiles()
        {
            Rectangle skipped = moltenSkipArea, area = moltenNativeArea;
            int left = Math.Max(skipped.Left, area.Left), right = Math.Min(skipped.Right, area.Right);
            int top = Math.Max(skipped.Top, area.Top), bottom = Math.Min(skipped.Bottom, area.Bottom);
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                if (moltenSkipMask[(y - skipped.Top) * skipped.Width + x - skipped.Left] == 0
                    || moltenNativeMask[(y - area.Top) * area.Width + x - area.Left] != 0) continue;
                Tile tile = Main.tile[x, y];
                if (!IsHeatMaterialTile(tile) || tile.IsHalfBlock || (int)tile.Slope != 0
                    || !TryGetMoltenTerrainTexture(tile, x, y, out Texture2D texture, out Rectangle frame)) continue;
                preparedMoltenCells.Add(new PreparedMoltenCell { X = x, Y = y, PsychicOpacity = 1f, Texture = texture, Frame = frame,
                    Native = true, Light = MoltenNativeLight(x, y, 0f) });
                moltenNativeMask[(y - area.Top) * area.Width + x - area.Left] = 2;
                moltenLeftoverCount++;
            }
        }

        // The prepared buried tiles themselves, before the glow goes over them.
        private static void DrawMoltenNativePass(TileBatch batch, Vector2 origin)
        {
            foreach (ref readonly PreparedMoltenCell cell in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(preparedMoltenCells))
            {
                if (!cell.Native) continue;
                TileMaterialBatch.Draw(batch, cell.Texture, new Vector4(cell.X * 16 - origin.X, cell.Y * 16 - origin.Y, 16, 16),
                    cell.Frame, new VertexColors(cell.Light, cell.Light, cell.Light, cell.Light));
            }
        }

        private static void ClearMoltenNative()
        {
            moltenNativeArea = moltenSkipArea = Rectangle.Empty;
            moltenNativeCount = moltenLeftoverCount = 0;
            moltenSolidRebuild = false;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatTilesDrawnInImage, 0);
        }
    }
}
