using System;
using Microsoft.Xna.Framework;
using SariaMod.Tiles.TerrainRedraw;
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
        // Whether each grid holds any glow. With none in either there is nothing to look for.
        private static bool heatGlowBuildLit, heatGlowCurrentLit, heatGlowPreviousLit;

        private static void BeginHeatGlow(int cells)
        {
            heatGlowBuildLit = false;
            if (heatGlowBuild.Length < cells) heatGlowBuild = new float[cells];
            else Array.Clear(heatGlowBuild, 0, cells);
        }

        // The 5 by 5 fringe SampleHeatVisualTile spreads, kept as the strongest per cell.
        private static void StampHeatGlow(int x, int y, float strength)
        {
            if (strength <= 1f / 255f) return;
            heatGlowBuildLit = true;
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
            heatGlowBuildLit = true;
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
            heatGlowPreviousLit = continues && heatGlowCurrentLit; heatGlowCurrentLit = heatGlowBuildLit;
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
            if (!heatGlowCurrentLit && !heatGlowPreviousLit) { heatGlowCells = 0; return; }
            if (Diagnostics.ThermalRework.Debug && SharedLoop.Shares(visualHeatStates.Count, SharedHeatCellsFrom)) { CacheHeatMaterialCellsShared(); return; }
            Rectangle area = heatGlowCurrentArea, before = heatGlowPreviousArea;
            int glowing = 0;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int row = (y - area.Top) * area.Width - area.Left;
                for (int x = area.Left; x < area.Right; x++)
                {
                    if (heatGlowCurrent[row + x] > 0f) glowing++;
                    if (TryGetHeatMaterialCell(area, before, x, y, out HeatMaterialCell cell)) heatMaterialCells.Add(cell);
                }
            }
            heatGlowCells = glowing;
        }

        private static bool TryGetHeatMaterialCell(Rectangle area, Rectangle before, int x, int y, out HeatMaterialCell cell)
        {
            cell = default;
            Tile tile = Main.tile[x, y];
            if (!IsHeatMaterialTile(tile)) return false;
            IceFrostMaterial.Grid current = HeatGlowGrid(heatGlowCurrent, area, x, y, out bool shows);
            IceFrostMaterial.Grid previous = default;
            if (before.Width != 0 && before.Contains(x, y))
            {
                previous = HeatGlowGrid(heatGlowPrevious, before, x, y, out bool showed);
                shows |= showed;
            }
            if (!shows || !CanDrawHeatAt(x, y)) return false;
            cell = new HeatMaterialCell { X = x, Y = y, Shape = tile.IsHalfBlock ? 5 : (int)tile.Slope,
                Previous = previous, Current = current, Native = IsMoltenNativeTile(tile, x, y) };
            return true;
        }

        // From this many heated tiles in view the cells are gathered by several cores. A
        // small fire is quick on one, and sharing allocates a little each time.
        private const int SharedHeatCellsFrom = 2048;

        // Each row's cells and how many it has and glow, put together in order at the end.
        private static HeatMaterialCell[] heatMaterialRows = Array.Empty<HeatMaterialCell>();
        private static int[] heatMaterialRowCells = Array.Empty<int>(), heatMaterialRowGlow = Array.Empty<int>();

        // DEBUG (2026-12-22): the same cells, their rows shared between processor cores.
        private static void CacheHeatMaterialCellsShared()
        {
            Rectangle area = heatGlowCurrentArea, before = heatGlowPreviousArea;
            if (heatMaterialRows.Length < area.Width * area.Height) heatMaterialRows = new HeatMaterialCell[area.Width * area.Height];
            if (heatMaterialRowCells.Length < area.Height) { heatMaterialRowCells = new int[area.Height]; heatMaterialRowGlow = new int[area.Height]; }
            SharedLoop.Run(area.Height, 1, (first, end) =>
            {
                for (int row = first; row < end; row++)
                {
                    int start = row * area.Width, cells = 0, glowing = 0;
                    for (int column = 0; column < area.Width; column++)
                    {
                        if (heatGlowCurrent[start + column] > 0f) glowing++;
                        if (TryGetHeatMaterialCell(area, before, area.Left + column, area.Top + row, out HeatMaterialCell cell)) heatMaterialRows[start + cells++] = cell;
                    }
                    heatMaterialRowCells[row] = cells; heatMaterialRowGlow[row] = glowing;
                }
            });
            heatGlowCells = 0;
            for (int row = 0; row < area.Height; row++)
            {
                heatMaterialCells.AddRange(new ArraySegment<HeatMaterialCell>(heatMaterialRows, row * area.Width, heatMaterialRowCells[row]));
                heatGlowCells += heatMaterialRowGlow[row];
            }
        }

        private static int heatGlowCells;

        private static void ClearHeatGlow()
        {
            heatGlowCurrentArea = heatGlowPreviousArea = Rectangle.Empty;
            heatGlowTick = int.MinValue;
            heatGlowBuildLit = heatGlowCurrentLit = heatGlowPreviousLit = false;
            heatGlowCells = 0;
        }
    }
}
