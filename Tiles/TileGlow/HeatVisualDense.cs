using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-19: "the heated red tile visible radius doesnt extend
    // to a fully maxed out screen"). The glow was held in a dictionary limited to
    // 4,096 cells, about a third of a full screen of heated cave. Here it is a
    // plain grid over everything the walk covers (the view plus 320 px), so every
    // heated tile in view glows. The grid costs less per cell than the dictionary
    // did: each walked tile spreads its glow into it as it is walked, and the swap
    // every 8 ticks only has to turn the grid into the cells the draw uses.
    public partial class TileHeatManager
    {
        private static float[] heatGlowBuild = Array.Empty<float>(), heatGlowCurrent = Array.Empty<float>(),
            heatGlowPrevious = Array.Empty<float>();
        private static Rectangle heatGlowCurrentArea, heatGlowPreviousArea;
        private static int heatGlowTick = int.MinValue;
        // Decided when a walk begins, so one walk never mixes the two ways.
        private static bool heatWalkDense;

        private static void BeginHeatGlow(int cells)
        {
            if (heatGlowBuild.Length < cells) heatGlowBuild = new float[cells];
            else Array.Clear(heatGlowBuild, 0, cells);
        }

        // The 5 by 5 fringe SampleHeatVisualTile spreads, kept as the strongest per cell.
        private static void StampHeatGlow(int x, int y, float strength)
        {
            if (strength <= 1f / 255f) return;
            Rectangle area = heatWalkArea;
            int width = area.Width;
            for (int dy = -2; dy <= 2; dy++)
            {
                int ny = y + dy;
                if (ny < area.Top || ny >= area.Bottom) continue;
                int row = (ny - area.Top) * width - area.Left;
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = x + dx;
                    if (nx < area.Left || nx >= area.Right) continue;
                    float value = strength * heatFringeWeights[(dy + 2) * 5 + dx + 2];
                    if (value <= 1f / 255f) continue;
                    ref float cell = ref heatGlowBuild[row + nx];
                    if (value > cell) cell = value;
                }
            }
        }

        private static void RaiseHeatGlow(int x, int y, float value)
        {
            Rectangle area = heatWalkArea;
            if (!area.Contains(x, y)) return;
            ref float cell = ref heatGlowBuild[(y - area.Top) * area.Width + x - area.Left];
            if (value > cell) cell = value;
        }

        // The built grid becomes the one shown; the one shown becomes the one faded from.
        private static void PublishHeatGlow(int tick, int previousPublishTick)
        {
            bool continues = heatGlowTick == previousPublishTick && heatGlowTick != int.MinValue;
            float[] spare = heatGlowPrevious;
            heatGlowPrevious = heatGlowCurrent; heatGlowPreviousArea = continues ? heatGlowCurrentArea : Rectangle.Empty;
            heatGlowCurrent = heatGlowBuild; heatGlowCurrentArea = heatWalkArea;
            heatGlowBuild = spare;
            heatGlowTick = tick;
            CacheHeatMaterialCellsDense();
        }

        private static IceFrostMaterial.Grid HeatGlowGrid(float[] field, Rectangle area, int x, int y, out bool any)
        {
            // Rows above, at and below; a cell outside the grid reads 0, as a
            // missing dictionary entry did.
            int width = area.Width, column = x - area.Left, row = y - area.Top;
            bool left = column > 0, right = column < width - 1;
            float c = 0f, l = 0f, r = 0f, t = 0f, b = 0f, tl = 0f, tr = 0f, bl = 0f, br = 0f;
            if ((uint)column < (uint)width && (uint)row < (uint)area.Height)
            {
                int index = row * width + column;
                c = field[index];
                if (left) l = field[index - 1];
                if (right) r = field[index + 1];
                if (row > 0)
                {
                    t = field[index - width];
                    if (left) tl = field[index - width - 1];
                    if (right) tr = field[index - width + 1];
                }
                if (row < area.Height - 1)
                {
                    b = field[index + width];
                    if (left) bl = field[index + width - 1];
                    if (right) br = field[index + width + 1];
                }
            }
            any = c + l + r + t + b + tl + tr + bl + br > 0f;
            // HeatMaterialGrid's sums, in its order.
            return new IceFrostMaterial.Grid
            {
                Center = c * 0.80f,
                Edges = new Vector4(c + l, c + r, c + t, c + b) * 0.40f,
                Corners = new Vector4(c + l + t + tl, c + r + t + tr, c + l + b + bl, c + r + b + br) * 0.20f
            };
        }

        // CacheHeatMaterialCells from the two grids: every solid tile of the shown
        // area that glows, or is next to glow, in either of them.
        private static void CacheHeatMaterialCellsDense()
        {
            heatMaterialCells.Clear();
            Rectangle area = heatGlowCurrentArea, before = heatGlowPreviousArea;
            int glowing = 0;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int row = (y - area.Top) * area.Width - area.Left;
                for (int x = area.Left; x < area.Right; x++)
                {
                    if (heatGlowCurrent[row + x] > 0f) glowing++;
                    Tile tile = Main.tile[x, y];
                    if (!IsHeatMaterialTile(tile)) continue;
                    IceFrostMaterial.Grid current = HeatGlowGrid(heatGlowCurrent, area, x, y, out bool shows);
                    IceFrostMaterial.Grid previous = default;
                    if (before.Width != 0 && before.Contains(x, y))
                    {
                        previous = HeatGlowGrid(heatGlowPrevious, before, x, y, out bool showed);
                        shows |= showed;
                    }
                    if (!shows || !CanDrawHeatAt(x, y)) continue;
                    heatMaterialCells.Add(new HeatMaterialCell { X = x, Y = y, Shape = tile.IsHalfBlock ? 5 : (int)tile.Slope,
                        Previous = previous, Current = current, Native = IsMoltenNativeTile(tile, x, y) });
                }
            }
            heatGlowCells = glowing;
        }

        private static int heatGlowCells;

        private static void ClearHeatGlow()
        {
            heatGlowCurrentArea = heatGlowPreviousArea = Rectangle.Empty;
            heatGlowTick = int.MinValue;
            heatGlowCells = 0;
        }
    }
}
