using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatMaterialSampleSlots = 65536;
        private static readonly HeatMaterialSampleView previousHeatMaterialSamples = new();
        private static readonly HeatMaterialSampleView currentHeatMaterialSamples = new();

        // Whenever used, these views are rebuilt for that preparation. Separate
        // bounds keep a camera teleport from joining distant old and new fields.
        private sealed class HeatMaterialSampleView
        {
            private float[] values = Array.Empty<float>();
            private int left, top, width, height;
            internal Dictionary<(int x, int y), float> Field;
            internal bool IsDense;

            internal void Prepare(Dictionary<(int x, int y), float> field)
            {
                Field = field;
                width = height = 0;
                IsDense = true;
                if (field.Count == 0) return;

                int minX = int.MaxValue, minY = int.MaxValue;
                int maxX = int.MinValue, maxY = int.MinValue;
                foreach (var entry in field)
                {
                    minX = Math.Min(minX, entry.Key.x); minY = Math.Min(minY, entry.Key.y);
                    maxX = Math.Max(maxX, entry.Key.x); maxY = Math.Max(maxY, entry.Key.y);
                }
                long spanX = (long)maxX - minX + 1, spanY = (long)maxY - minY + 1;
                if (spanX > MaximumHeatMaterialSampleSlots || spanY > MaximumHeatMaterialSampleSlots
                    || spanX * spanY > MaximumHeatMaterialSampleSlots)
                {
                    IsDense = false;
                    return;
                }

                left = minX; top = minY;
                width = (int)spanX; height = (int)spanY;
                int length = width * height;
                if (values.Length < length)
                {
                    int capacity = Math.Max(16, values.Length);
                    while (capacity < length) capacity *= 2;
                    values = new float[capacity];
                }
                else Array.Clear(values, 0, length);
                foreach (var entry in field)
                    values[(entry.Key.y - top) * width + entry.Key.x - left] = entry.Value;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal float Sample(int x, int y)
            {
                uint dx = unchecked((uint)x - (uint)left), dy = unchecked((uint)y - (uint)top);
                return dx < (uint)width && dy < (uint)height ? values[(int)dy * width + (int)dx] : 0f;
            }

            internal void Reset()
            {
                Field = null;
                width = height = 0;
                IsDense = false;
            }
        }

        private static IceFrostMaterial.Grid HeatMaterialGridFromSamples(HeatMaterialSampleView samples, int x, int y)
        {
            if (!samples.IsDense) return HeatMaterialGrid(samples.Field, x, y);
            float c = samples.Sample(x, y), l = samples.Sample(x - 1, y), r = samples.Sample(x + 1, y);
            float t = samples.Sample(x, y - 1), b = samples.Sample(x, y + 1);
            // Keep the original addition order and multipliers, including the
            // separate previous/current grids used by the renderer's blend.
            return new IceFrostMaterial.Grid {
                Center = c * 0.80f,
                Edges = new Vector4(c + l, c + r, c + t, c + b) * 0.40f,
                Corners = new Vector4(c + l + t + samples.Sample(x - 1, y - 1),
                    c + r + t + samples.Sample(x + 1, y - 1),
                    c + l + b + samples.Sample(x - 1, y + 1),
                    c + r + b + samples.Sample(x + 1, y + 1)) * 0.20f
            };
        }
    }
}
