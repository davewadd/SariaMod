using System;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatBandNeighborSlots = 65536;
        private static OptimizedShapeData[] heatBandNeighborShapes = Array.Empty<OptimizedShapeData>();
        private static int heatBandNeighborLeft, heatBandNeighborTop, heatBandNeighborWidth, heatBandNeighborHeight;
        private static bool heatBandNeighborActive;

        private static bool TryBeginHeatBandNeighborCache()
        {
            ClearHeatBandNeighborCache();
            if (heatHazardFogSources.Count == 0) return false;
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (HeatHazardFogSource source in heatHazardFogSources)
            {
                if (source.X < 0 || source.Y < 0 || source.X >= Main.maxTilesX || source.Y >= Main.maxTilesY)
                    return false;
                left = Math.Min(left, source.X); top = Math.Min(top, source.Y);
                right = Math.Max(right, source.X); bottom = Math.Max(bottom, source.Y);
            }
            // Only four immediate neighbors are queried. Clip at world edges;
            // out-of-world coordinates still use the original live check.
            left = Math.Max(0, left - 1); top = Math.Max(0, top - 1);
            right = Math.Min(Main.maxTilesX - 1, right + 1);
            bottom = Math.Min(Main.maxTilesY - 1, bottom + 1);
            long width = (long)right - left + 1, height = (long)bottom - top + 1;
            if (width <= 0 || height <= 0 || width > MaximumHeatBandNeighborSlots || height > MaximumHeatBandNeighborSlots
                || width * height > MaximumHeatBandNeighborSlots) return false;
            if (width * height > Math.Max(256L, (long)heatHazardFogSources.Count * 16)) return false;
            int length = (int)(width * height);
            if (heatBandNeighborShapes.Length < length)
            {
                int capacity = Math.Max(16, heatBandNeighborShapes.Length);
                while (capacity < length) capacity *= 2;
                heatBandNeighborShapes = new OptimizedShapeData[capacity];
            }
            else Array.Clear(heatBandNeighborShapes, 0, length);
            heatBandNeighborLeft = left; heatBandNeighborTop = top;
            heatBandNeighborWidth = (int)width; heatBandNeighborHeight = (int)height;
            heatBandNeighborActive = true;
            return true;
        }

        private static OptimizedShapeData ReadHeatBandNeighborShape(int x, int y)
            => IsHeatHazardSource(x, y) ? GetOptimizedShapeData(Main.tile[x, y]) : EmptyOptimizedShape;

        private static OptimizedShapeData CachedHeatBandNeighborShape(int x, int y)
        {
            uint column = unchecked((uint)x - (uint)heatBandNeighborLeft);
            uint row = unchecked((uint)y - (uint)heatBandNeighborTop);
            if (column >= (uint)heatBandNeighborWidth || row >= (uint)heatBandNeighborHeight)
                return ReadHeatBandNeighborShape(x, y);
            ref OptimizedShapeData shape = ref heatBandNeighborShapes[(int)row * heatBandNeighborWidth + (int)column];
            // The empty shape is non-null too, so cold/empty neighbors receive
            // the same reuse as hot terrain for this synchronous build only.
            return shape ??= ReadHeatBandNeighborShape(x, y);
        }

        private static void ClearHeatBandNeighborCache()
        {
            heatBandNeighborActive = false;
            heatBandNeighborWidth = heatBandNeighborHeight = 0;
        }
    }
}
