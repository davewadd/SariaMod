using System;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatArtworkBuildSlots = 65536;
        private static int[] heatArtworkBuildSlots = Array.Empty<int>();
        private static (int x, int y)[] heatArtworkBuildKeys = Array.Empty<(int x, int y)>();
        private static float[] heatArtworkBuildValues = Array.Empty<float>();
        private static ArtworkExposure[] heatArtworkBuildExposures = Array.Empty<ArtworkExposure>();
        private static int heatArtworkBuildLeft, heatArtworkBuildTop, heatArtworkBuildWidth, heatArtworkBuildHeight, heatArtworkBuildCount;
        private static bool heatArtworkBuildActive;

        private static bool TryBeginHeatArtworkBuildCache(int left, int top, int right, int bottom)
        {
            ClearHeatArtworkBuildCache();
            if (heatArtworkCurrent.Count != 0 || heatArtworkTicks.Count != 0 || right < left || bottom < top) return false;
            long width = (long)right - left + 1, height = (long)bottom - top + 1;
            if (width > MaximumHeatArtworkBuildSlots || height > MaximumHeatArtworkBuildSlots
                || width * height > MaximumHeatArtworkBuildSlots) return false;
            BeginHeatArtworkBuildArrays(left, top, (int)width, (int)height, true);
            return true;
        }

        // DEBUG (HeatVisualSweep.cs): the same arrays filled over several ticks
        // while the field on screen stays in place. The view is always far inside
        // the slot limit; a larger one simply builds what fits from the top left.
        private static void BeginHeatArtworkBuildArrays(int left, int top, int right, int bottom)
        {
            ClearHeatArtworkBuildCache();
            int width = Math.Max(0, right - left + 1);
            int height = width == 0 ? 0 : Math.Clamp(bottom - top + 1, 0, MaximumHeatArtworkBuildSlots / width);
            BeginHeatArtworkBuildArrays(left, top, width, height, true);
        }

        private static void BeginHeatArtworkBuildArrays(int left, int top, int width, int height, bool active)
        {
            int length = width * height;
            if (heatArtworkBuildSlots.Length < length)
            {
                int capacity = Math.Max(128, heatArtworkBuildSlots.Length);
                while (capacity < length) capacity *= 2;
                heatArtworkBuildSlots = new int[capacity];
            }
            else Array.Clear(heatArtworkBuildSlots, 0, length);
            if (heatArtworkBuildKeys.Length == 0)
            {
                heatArtworkBuildKeys = new (int x, int y)[MaximumHeatArtworkCells];
                heatArtworkBuildValues = new float[MaximumHeatArtworkCells];
                heatArtworkBuildExposures = new ArtworkExposure[MaximumHeatArtworkCells];
            }
            heatArtworkBuildLeft = left; heatArtworkBuildTop = top;
            heatArtworkBuildWidth = width; heatArtworkBuildHeight = height;
            heatArtworkBuildActive = active;
        }

        private static bool TryAddHeatArtworkBuildPair(int x, int y, float value, int applicationTick,
            float newestValue, int newestTick, bool first, bool newest)
        {
            int column = x - heatArtworkBuildLeft, row = y - heatArtworkBuildTop;
            if ((uint)column >= (uint)heatArtworkBuildWidth || (uint)row >= (uint)heatArtworkBuildHeight)
            {
                // Preserve the already admitted prefix before an unexpected
                // coordinate returns to the unchanged dictionary path.
                CommitHeatArtworkBuildCache();
                return false;
            }
            StoreHeatArtworkBuildPair(x, y, value, applicationTick, newestValue, newestTick, first, newest);
            InvalidateHeatArtworkSamples();
            return true;
        }

        private static void StoreHeatArtworkBuildPair(int x, int y, float value, int applicationTick,
            float newestValue, int newestTick, bool first, bool newest)
        {
            int slot = (y - heatArtworkBuildTop) * heatArtworkBuildWidth + x - heatArtworkBuildLeft;
            int stored = heatArtworkBuildSlots[slot], index;
            if (stored == 0)
            {
                if (heatArtworkBuildCount >= MaximumHeatArtworkCells) return;
                index = heatArtworkBuildCount++;
                heatArtworkBuildSlots[slot] = index + 1;
                heatArtworkBuildKeys[index] = (x, y);
                float initial = first ? value : newestValue;
                if (first && newest) initial = Math.Max(initial, newestValue);
                heatArtworkBuildValues[index] = initial;
                heatArtworkBuildExposures[index] = default;
            }
            else
            {
                index = stored - 1;
                ref float strength = ref heatArtworkBuildValues[index];
                if (first) strength = Math.Max(strength, value);
                if (newest) strength = Math.Max(strength, newestValue);
            }
            ref ArtworkExposure paired = ref heatArtworkBuildExposures[index];
            if (first) paired.Add(value, applicationTick, 0, false);
            if (newest) paired.Add(newestValue, newestTick, 0, false);
        }

        private static void CommitHeatArtworkBuildCache()
        {
            if (!heatArtworkBuildActive) return;
            heatArtworkBuildActive = false;
            try
            {
                heatArtworkCurrent.EnsureCapacity(heatArtworkBuildCount);
                heatArtworkTicks.EnsureCapacity(heatArtworkBuildCount);
                for (int i = 0; i < heatArtworkBuildCount; i++)
                {
                    heatArtworkCurrent.Add(heatArtworkBuildKeys[i], heatArtworkBuildValues[i]);
                    heatArtworkTicks.Add(heatArtworkBuildKeys[i], heatArtworkBuildExposures[i]);
                }
            }
            finally { heatArtworkBuildCount = 0; }
        }

        private static void ClearHeatArtworkBuildCache()
        {
            heatArtworkBuildActive = false;
            heatArtworkBuildCount = 0;
        }
    }
}
