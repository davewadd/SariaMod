using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        internal readonly struct HeatBandDrawQuad
        {
            internal readonly int X, Y, TL, TR, BR, BL;

            internal HeatBandDrawQuad(int x, int y, int tl, int tr, int br, int bl)
            { X = x; Y = y; TL = tl; TR = tr; BR = br; BL = bl; }
        }

        private struct HeatBandDrawNode
        {
            internal float Previous, Current;
            internal int PreviousSource, CurrentSource;
        }

        // A union contains at most one previous and one current bounded field.
        // The maps resolve topology only when those fields are rebuilt. Drawing
        // reads arrays, including a fresh live-source result for every draw.
        private const int MaximumHeatBandDrawNodes = MaximumHeatBandNodes * 2;
        private const int MaximumHeatBandDrawIndexSlots = 131072;
        private static readonly Dictionary<(int x, int y), int> heatBandDrawSamples = new();
        private static readonly Dictionary<(int x, int y), int> heatBandDrawSources = new();
        private static readonly List<(int x, int y)> heatBandDrawSourceCoordinates = new();
        private static readonly List<HeatBandDrawQuad> heatBandDrawQuads = new();
        private static HeatBandDrawNode[] heatBandDrawNodes = Array.Empty<HeatBandDrawNode>();
        private static float[] heatBandDrawStrengths = Array.Empty<float>();
        private static Color[] heatBandDrawColors = Array.Empty<Color>();
        private static bool[] heatBandDrawSourceLive = Array.Empty<bool>();
        private static int[] heatBandDrawIndexSlots = Array.Empty<int>();
        private static int heatBandDrawIndexLeft, heatBandDrawIndexTop, heatBandDrawIndexWidth, heatBandDrawIndexHeight;
        private static bool heatBandDrawDenseIndex;
        private static int heatBandDrawNodeCount;

        internal static IReadOnlyList<HeatBandDrawQuad> HeatBandDrawQuads => heatBandDrawQuads;

        private static void EnsureHeatBandDrawBuffer<T>(ref T[] values, int count)
        {
            if (values.Length >= count) return;
            int capacity = Math.Min(MaximumHeatBandDrawNodes, Math.Max(count, Math.Max(64, values.Length * 2)));
            Array.Resize(ref values, capacity);
        }

        private static int AddHeatBandDrawSource(HeatBandNode node)
        {
            if (!(node.Strength > 0f)) return -1;
            var key = (node.SourceX, node.SourceY);
            if (!heatBandDrawSources.TryGetValue(key, out int index))
            {
                index = heatBandDrawSourceCoordinates.Count;
                heatBandDrawSources.Add(key, index);
                heatBandDrawSourceCoordinates.Add(key);
            }
            return index;
        }

        private static int HeatBandDrawIndex(int x, int y)
        {
            if (!heatBandDrawDenseIndex)
                return heatBandDrawSamples.TryGetValue((x, y), out int index) ? index : -1;
            uint dx = unchecked((uint)x - (uint)heatBandDrawIndexLeft);
            uint dy = unchecked((uint)y - (uint)heatBandDrawIndexTop);
            return dx < (uint)heatBandDrawIndexWidth && dy < (uint)heatBandDrawIndexHeight
                ? heatBandDrawIndexSlots[(int)dy * heatBandDrawIndexWidth + (int)dx] - 1 : -1;
        }

        private static bool TryBuildHeatBandDrawIndex(int count)
        {
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            for (int i = 0; i < count; i++)
            {
                var cell = heatBandCells[i];
                left = Math.Min(left, cell.x); top = Math.Min(top, cell.y);
                right = Math.Max(right, cell.x); bottom = Math.Max(bottom, cell.y);
            }
            // Keep extreme-coordinate neighbor overflow on the dictionary path.
            if (left == int.MinValue || top == int.MinValue || right == int.MaxValue || bottom == int.MaxValue)
                return false;
            long width = (long)right - left + 1, height = (long)bottom - top + 1;
            if (width > MaximumHeatBandDrawIndexSlots || height > MaximumHeatBandDrawIndexSlots
                || width * height > MaximumHeatBandDrawIndexSlots
                || width * height > Math.Max(256L, (long)count * 32)) return false;
            int length = (int)(width * height);
            if (heatBandDrawIndexSlots.Length < length)
            {
                int capacity = Math.Max(256, heatBandDrawIndexSlots.Length);
                while (capacity < length) capacity *= 2;
                heatBandDrawIndexSlots = new int[capacity];
            }
            else Array.Clear(heatBandDrawIndexSlots, 0, length);
            heatBandDrawIndexLeft = left; heatBandDrawIndexTop = top;
            heatBandDrawIndexWidth = (int)width; heatBandDrawIndexHeight = (int)height;
            for (int i = 0; i < count; i++)
            {
                var cell = heatBandCells[i];
                heatBandDrawIndexSlots[(cell.y - top) * heatBandDrawIndexWidth + (cell.x - left)] = i + 1;
            }
            heatBandDrawDenseIndex = true;
            return true;
        }

        private static void BuildHeatBandDrawTopology()
        {
            ClearHeatBandDrawCache();
            int count = heatBandCells.Count;
            if (count == 0) return;
            heatBandDrawQuads.EnsureCapacity(count);
            EnsureHeatBandDrawBuffer(ref heatBandDrawNodes, count);
            EnsureHeatBandDrawBuffer(ref heatBandDrawStrengths, count);
            EnsureHeatBandDrawBuffer(ref heatBandDrawColors, count);
            if (!TryBuildHeatBandDrawIndex(count))
            {
                heatBandDrawSamples.EnsureCapacity(count);
                for (int i = 0; i < count; i++) heatBandDrawSamples.Add(heatBandCells[i], i);
            }
            for (int i = 0; i < count; i++)
            {
                var cell = heatBandCells[i];
                HeatBandNode previous = heatBandPrevious.GetValueOrDefault(cell);
                HeatBandNode current = heatBandCurrent.GetValueOrDefault(cell);
                // Retain the old previous-then-current source discovery order.
                int previousSource = AddHeatBandDrawSource(previous);
                int currentSource = previousSource >= 0 && current.Strength > 0f
                    && previous.SourceX == current.SourceX && previous.SourceY == current.SourceY
                    ? previousSource : AddHeatBandDrawSource(current);
                heatBandDrawNodes[i] = new HeatBandDrawNode {
                    Previous = previous.Strength, Current = current.Strength,
                    PreviousSource = previousSource, CurrentSource = currentSource
                };
                heatBandDrawQuads.Add(new HeatBandDrawQuad(cell.x, cell.y, i,
                    HeatBandDrawIndex(cell.x + 1, cell.y), HeatBandDrawIndex(cell.x + 1, cell.y + 1),
                    HeatBandDrawIndex(cell.x, cell.y + 1)));
            }
            EnsureHeatBandDrawBuffer(ref heatBandDrawSourceLive, heatBandDrawSourceCoordinates.Count);
            heatBandDrawNodeCount = count;
        }

        internal static void PrepareHeatBandDrawSamples()
        {
            // No live result survives this draw, even if another draw occurs in
            // the same tick after cooling, expiry, actuation or a section change.
            float blend = HeatVisualBlend;
            for (int i = 0; i < heatBandDrawSourceCoordinates.Count; i++)
            {
                var source = heatBandDrawSourceCoordinates[i];
                heatBandDrawSourceLive[i] = IsHeatHazardSource(source.x, source.y);
            }
            for (int i = 0; i < heatBandDrawNodeCount; i++)
            {
                HeatBandDrawNode node = heatBandDrawNodes[i];
                float previous = node.PreviousSource >= 0 && heatBandDrawSourceLive[node.PreviousSource] ? node.Previous : 0f;
                float current = node.CurrentSource >= 0 && heatBandDrawSourceLive[node.CurrentSource] ? node.Current : 0f;
                heatBandDrawStrengths[i] = MathHelper.Lerp(previous, current, blend);
            }
        }

        internal static void PrepareHeatBandDrawColors(float pulse)
        {
            for (int i = 0; i < heatBandDrawNodeCount; i++)
                heatBandDrawColors[i] = HeatHazardFogRenderer.BandTintWithPulse(heatBandDrawStrengths[i], pulse);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float GetHeatBandDrawStrength(int index)
            => (uint)index < (uint)heatBandDrawNodeCount ? heatBandDrawStrengths[index] : 0f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Color GetHeatBandDrawColor(int index)
            => (uint)index < (uint)heatBandDrawNodeCount ? heatBandDrawColors[index] : Color.Transparent;

        // Retain coordinate sampling for existing callers and exact comparisons.
        // The live renderer uses the stored corner indices directly.
        internal static float SampleHeatBandDrawNode(int x, int y)
            => GetHeatBandDrawStrength(HeatBandDrawIndex(x, y));

        private static void ClearHeatBandDrawCache()
        {
            heatBandDrawSamples.Clear(); heatBandDrawSources.Clear();
            heatBandDrawSourceCoordinates.Clear(); heatBandDrawQuads.Clear();
            heatBandDrawDenseIndex = false;
            heatBandDrawIndexWidth = heatBandDrawIndexHeight = 0;
            heatBandDrawNodeCount = 0;
        }
    }
}
