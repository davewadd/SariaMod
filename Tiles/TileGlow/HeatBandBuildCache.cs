using System;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatBandBuildSlots = 131072;
        private static int[] heatBandBuildSlots = Array.Empty<int>();
        private static (int x, int y)[] heatBandBuildKeys = Array.Empty<(int x, int y)>();
        private static HeatBandNode[] heatBandBuildNodes = Array.Empty<HeatBandNode>();
        private static int heatBandBuildLeft, heatBandBuildTop, heatBandBuildWidth, heatBandBuildCount;
        private static bool heatBandBuildActive;

        private static bool TryBeginHeatBandBuildCache()
        {
            heatBandBuildActive = false;
            heatBandBuildCount = 0;
            if (heatBandCurrent.Count != 0 || heatHazardFogSources.Count == 0) return false;
            long left = long.MaxValue, top = long.MaxValue, right = long.MinValue, bottom = long.MinValue;
            foreach (var source in heatHazardFogSources)
            {
                if (source.X < 0 || source.Y < 0 || source.X >= Main.maxTilesX || source.Y >= Main.maxTilesY)
                    return false;
                long originX = (long)source.X * (16 / HeatBandSpacing);
                long originY = (long)source.Y * (16 / HeatBandSpacing);
                // Segment stencils occupy local nodes [-2,4] on either axis.
                // Every admitted node also keeps its complete one-node support.
                left = Math.Min(left, originX - 3); right = Math.Max(right, originX + 5);
                top = Math.Min(top, originY - 3); bottom = Math.Max(bottom, originY + 5);
            }
            if (left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue)
                return false;
            long width = right - left + 1, height = bottom - top + 1;
            if (width > MaximumHeatBandBuildSlots || height > MaximumHeatBandBuildSlots
                || width * height > MaximumHeatBandBuildSlots) return false;
            int length = (int)(width * height);
            if (heatBandBuildSlots.Length < length)
            {
                int capacity = Math.Max(128, heatBandBuildSlots.Length);
                while (capacity < length) capacity *= 2;
                heatBandBuildSlots = new int[capacity];
            }
            else Array.Clear(heatBandBuildSlots, 0, length);
            if (heatBandBuildKeys.Length == 0)
            {
                heatBandBuildKeys = new (int x, int y)[MaximumHeatBandNodes];
                heatBandBuildNodes = new HeatBandNode[MaximumHeatBandNodes];
            }
            heatBandBuildLeft = (int)left; heatBandBuildTop = (int)top; heatBandBuildWidth = (int)width;
            heatBandBuildActive = true;
            return true;
        }

        private static int HeatBandBuildSlot(int x, int y)
            => (y - heatBandBuildTop) * heatBandBuildWidth + (x - heatBandBuildLeft);

        private static void AddHeatBandBuildSupport(int x, int y)
        {
            int slot = HeatBandBuildSlot(x, y);
            if (heatBandBuildSlots[slot] != 0) return;
            int index = heatBandBuildCount++;
            heatBandBuildSlots[slot] = index + 1;
            heatBandBuildKeys[index] = (x, y);
            heatBandBuildNodes[index] = default;
        }

        private static void AddHeatBandBuildNode(int x, int y, float strength, int sourceX, int sourceY)
        {
            int slot = HeatBandBuildSlot(x, y), stored = heatBandBuildSlots[slot];
            if (stored != 0 && heatBandBuildNodes[stored - 1].Strength > 0f)
            {
                ref HeatBandNode old = ref heatBandBuildNodes[stored - 1];
                if (old.Strength < strength) old = new HeatBandNode { SourceX = sourceX, SourceY = sourceY, Strength = strength };
                return;
            }
            if (stored == 0 && heatBandBuildCount >= MaximumHeatBandNodes) return;
            if (heatBandBuildCount > MaximumHeatBandNodes - 9)
            {
                int needed = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (heatBandBuildSlots[HeatBandBuildSlot(x + dx, y + dy)] == 0
                        && heatBandBuildCount + ++needed > MaximumHeatBandNodes) return;
                if (heatBandBuildCount + needed > MaximumHeatBandNodes) return;
            }
            // Preserve the exact first-admission order, including zero support.
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++) AddHeatBandBuildSupport(x + dx, y + dy);
            heatBandBuildNodes[heatBandBuildSlots[slot] - 1] = new HeatBandNode {
                SourceX = sourceX, SourceY = sourceY, Strength = strength
            };
        }

        private static void CommitHeatBandBuildCache()
        {
            if (!heatBandBuildActive) return;
            heatBandBuildActive = false;
            // Commit in the same order Dictionary.TryAdd originally admitted
            // each node, so field enumeration and later quad order stay intact.
            heatBandCurrent.EnsureCapacity(heatBandBuildCount);
            for (int i = 0; i < heatBandBuildCount; i++)
                heatBandCurrent.Add(heatBandBuildKeys[i], heatBandBuildNodes[i]);
            heatBandBuildCount = 0;
        }

        private static void ClearHeatBandBuildCache()
        {
            heatBandBuildActive = false;
            heatBandBuildCount = 0;
        }
    }
}
