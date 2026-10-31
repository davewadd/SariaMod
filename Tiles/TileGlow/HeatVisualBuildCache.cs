using System;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatVisualBuildSlots = 65536;
        private static int[] heatVisualBuildSlots = Array.Empty<int>();
        private static readonly (int x, int y)[] heatVisualBuildCoordinates = new (int, int)[MaximumHeatVisualCells];
        private static readonly float[] heatVisualBuildValues = new float[MaximumHeatVisualCells];
        private static int heatVisualBuildLeft, heatVisualBuildTop, heatVisualBuildWidth;
        private static int heatVisualBuildMinX, heatVisualBuildMinY, heatVisualBuildMaxX, heatVisualBuildMaxY;
        private static int heatVisualBuildWorldWidth, heatVisualBuildWorldHeight, heatVisualBuildCount;
        private static bool heatVisualBuildActive;

        private static void BeginHeatVisualBuild(int minX, int minY, int maxX, int maxY)
        {
            FinishHeatVisualBuild();
            if (heatVisualCurrent.Count != 0 || Main.maxTilesX <= 0 || Main.maxTilesY <= 0) return;
            minX = Math.Max(0, minX); minY = Math.Max(0, minY);
            maxX = Math.Min(Main.maxTilesX - 1, maxX); maxY = Math.Min(Main.maxTilesY - 1, maxY);
            if (minX > maxX || minY > maxY) return;
            int left = Math.Max(0, minX - 1), top = Math.Max(0, minY - 1);
            long right = Math.Min((long)Main.maxTilesX - 1, (long)maxX + 1);
            long bottom = Math.Min((long)Main.maxTilesY - 1, (long)maxY + 1);
            long width = right - left + 1, height = bottom - top + 1;
            if (width > MaximumHeatVisualBuildSlots || height > MaximumHeatVisualBuildSlots
                || width * height > MaximumHeatVisualBuildSlots) return;

            int length = (int)(width * height);
            if (heatVisualBuildSlots.Length < length)
            {
                int capacity = Math.Max(16, heatVisualBuildSlots.Length);
                while (capacity < length) capacity *= 2;
                heatVisualBuildSlots = new int[capacity];
            }
            else Array.Clear(heatVisualBuildSlots, 0, length);
            heatVisualBuildLeft = left; heatVisualBuildTop = top; heatVisualBuildWidth = (int)width;
            heatVisualBuildMinX = minX; heatVisualBuildMinY = minY;
            heatVisualBuildMaxX = maxX; heatVisualBuildMaxY = maxY;
            heatVisualBuildWorldWidth = Main.maxTilesX; heatVisualBuildWorldHeight = Main.maxTilesY;
            heatVisualBuildCount = 0;
            heatVisualBuildActive = true;
        }

        // Only the synchronous construction phase uses these slots. Entries
        // retain the original row-major insertion order for the final map.
        private static bool TryAddHeatVisualBuildSample(int x, int y, float value)
        {
            if (x < heatVisualBuildMinX || x > heatVisualBuildMaxX || y < heatVisualBuildMinY || y > heatVisualBuildMaxY
                || Main.maxTilesX != heatVisualBuildWorldWidth || Main.maxTilesY != heatVisualBuildWorldHeight)
            {
                // Unusual callers keep the complete legacy coordinate behavior,
                // including out-of-world centers, after materializing the prefix.
                FinishHeatVisualBuild();
                return false;
            }
            int slot = (y - heatVisualBuildTop) * heatVisualBuildWidth + x - heatVisualBuildLeft;
            int entry = heatVisualBuildSlots[slot];
            if (entry != 0 && heatVisualBuildValues[entry - 1] > 0f)
            {
                heatVisualBuildValues[entry - 1] = Math.Max(heatVisualBuildValues[entry - 1], value);
                return true;
            }
            if (value <= 0f) return true;
            if (entry == 0 && heatVisualBuildCount >= MaximumHeatVisualCells) return true;
            int firstX = Math.Max(0, x - 1), lastX = Math.Min(heatVisualBuildWorldWidth - 1, x + 1);
            int firstY = Math.Max(0, y - 1), lastY = Math.Min(heatVisualBuildWorldHeight - 1, y + 1);
            if (heatVisualBuildCount > MaximumHeatVisualCells - 9)
            {
                int needed = 0;
                for (int ny = firstY; ny <= lastY; ny++)
                for (int nx = firstX; nx <= lastX; nx++)
                    if (heatVisualBuildSlots[(ny - heatVisualBuildTop) * heatVisualBuildWidth + nx - heatVisualBuildLeft] == 0
                        && heatVisualBuildCount + ++needed > MaximumHeatVisualCells) return true;
            }
            for (int ny = firstY; ny <= lastY; ny++)
            for (int nx = firstX; nx <= lastX; nx++)
            {
                int support = (ny - heatVisualBuildTop) * heatVisualBuildWidth + nx - heatVisualBuildLeft;
                if (heatVisualBuildSlots[support] != 0) continue;
                int index = heatVisualBuildCount++;
                heatVisualBuildSlots[support] = index + 1;
                heatVisualBuildCoordinates[index] = (nx, ny);
                heatVisualBuildValues[index] = 0f;
            }
            heatVisualBuildValues[heatVisualBuildSlots[slot] - 1] = value;
            return true;
        }

        private static void FinishHeatVisualBuild()
        {
            if (!heatVisualBuildActive) return;
            try
            {
                heatVisualCurrent.EnsureCapacity(heatVisualBuildCount);
                for (int i = 0; i < heatVisualBuildCount; i++)
                    heatVisualCurrent.Add(heatVisualBuildCoordinates[i], heatVisualBuildValues[i]);
            }
            finally
            {
                heatVisualBuildActive = false;
                heatVisualBuildCount = 0;
            }
        }

        private static void ClearHeatVisualBuild()
        {
            heatVisualBuildActive = false;
            heatVisualBuildCount = 0;
        }
    }
}
