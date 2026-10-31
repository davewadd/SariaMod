using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private struct HeatArtworkSample
        {
            internal uint Generation;
            internal int X, Y, FrostTick;
            internal float Previous, Current;
        }

        private struct DenseHeatArtworkSample
        {
            internal uint Generation;
            internal int FrostTick;
            internal float Previous, Current;
        }

        private const int MaximumHeatArtworkExposureSlots = 65536;
        private const int MaximumHeatArtworkSampleSlots = 131072;
        private static readonly HeatArtworkExposureView previousHeatArtworkSampleView = new();
        private static readonly HeatArtworkExposureView currentHeatArtworkSampleView = new();
        private static DenseHeatArtworkSample[] denseHeatArtworkSamples = Array.Empty<DenseHeatArtworkSample>();
        private static int denseHeatArtworkSampleLeft, denseHeatArtworkSampleTop;
        private static int denseHeatArtworkSampleWidth, denseHeatArtworkSampleHeight;
        private static bool heatArtworkSampleViewsReady;

        private sealed class HeatArtworkExposureView
        {
            private ArtworkExposure[] values = Array.Empty<ArtworkExposure>();
            internal int Left, Top, Width, Height;
            internal bool IsDense;
            private Dictionary<(int x, int y), ArtworkExposure> field;

            internal void Prepare(Dictionary<(int x, int y), ArtworkExposure> source)
            {
                field = source;
                Width = Height = 0;
                IsDense = true;
                if (source.Count == 0) return;

                int right = int.MinValue, bottom = int.MinValue;
                Left = Top = int.MaxValue;
                foreach (var entry in source)
                {
                    Left = Math.Min(Left, entry.Key.x); Top = Math.Min(Top, entry.Key.y);
                    right = Math.Max(right, entry.Key.x); bottom = Math.Max(bottom, entry.Key.y);
                }
                long width = (long)right - Left + 1, height = (long)bottom - Top + 1;
                if (width > MaximumHeatArtworkExposureSlots || height > MaximumHeatArtworkExposureSlots
                    || width * height > MaximumHeatArtworkExposureSlots)
                {
                    IsDense = false;
                    return;
                }
                Width = (int)width; Height = (int)height;
                int length = Width * Height;
                if (values.Length < length)
                {
                    int capacity = Math.Max(16, values.Length);
                    while (capacity < length) capacity *= 2;
                    values = new ArtworkExposure[capacity];
                }
                else Array.Clear(values, 0, length);
                foreach (var entry in source)
                    values[(entry.Key.y - Top) * Width + entry.Key.x - Left] = entry.Value;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal ArtworkExposure At(int x, int y)
            {
                if (!IsDense) return field.GetValueOrDefault((x, y));
                uint column = unchecked((uint)x - (uint)Left), row = unchecked((uint)y - (uint)Top);
                return column < (uint)Width && row < (uint)Height
                    ? values[(int)row * Width + (int)column] : default;
            }
        }

        // Keep a small fallback for scattered fields and coordinates outside
        // the bounded dense view. Coverage is never limited by cache capacity.
        private static readonly HeatArtworkSample[] heatArtworkSamples = new HeatArtworkSample[512];
        private static uint heatArtworkSampleGeneration = 1;
        private static bool heatArtworkSamplesPopulated;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InvalidateHeatArtworkSamples()
        {
            // Exposure views can also be used by terrain transfer before a
            // native sprite sample has populated the interpolation cache.
            heatArtworkSampleViewsReady = false;
            // A field build can add thousands of contributions before drawing.
            // Advance once after a sample was used, not once per contribution.
            if (!heatArtworkSamplesPopulated) return;
            heatArtworkSamplesPopulated = false;
            if (unchecked(++heatArtworkSampleGeneration) == 0)
            {
                Array.Clear(heatArtworkSamples, 0, heatArtworkSamples.Length);
                Array.Clear(denseHeatArtworkSamples, 0, denseHeatArtworkSamples.Length);
                heatArtworkSampleGeneration = 1;
            }
        }

        private static void SampleHeatArtworkPair(int x, int y, int frostTick, out float previous, out float current)
        {
            if (heatArtworkBuildActive)
            {
                // Scratch contributions are not dictionary entries until
                // commit. A query during construction reads the same fields
                // as before, without retaining an incomplete dense snapshot.
                previous = LayerArtworkAt(previousHeatArtworkTicks, x, y, frostTick);
                current = LayerArtworkAt(heatArtworkTicks, x, y, frostTick);
                return;
            }
            PrepareHeatArtworkSampleViews();
            uint column = unchecked((uint)x - (uint)denseHeatArtworkSampleLeft);
            uint row = unchecked((uint)y - (uint)denseHeatArtworkSampleTop);
            if (column < (uint)denseHeatArtworkSampleWidth && row < (uint)denseHeatArtworkSampleHeight)
            {
                ref DenseHeatArtworkSample dense = ref denseHeatArtworkSamples[(int)row * denseHeatArtworkSampleWidth + (int)column];
                if (dense.Generation != heatArtworkSampleGeneration || dense.FrostTick != frostTick)
                {
                    SampleHeatArtworkViews(x, y, frostTick, out dense.Previous, out dense.Current);
                    dense.FrostTick = frostTick;
                    dense.Generation = heatArtworkSampleGeneration;
                    heatArtworkSamplesPopulated = true;
                }
                previous = dense.Previous;
                current = dense.Current;
                return;
            }
            int index = unchecked((x * 397 ^ y) & (heatArtworkSamples.Length - 1));
            ref HeatArtworkSample sample = ref heatArtworkSamples[index];
            if (sample.Generation != heatArtworkSampleGeneration || sample.X != x || sample.Y != y
                || sample.FrostTick != frostTick)
            {
                SampleHeatArtworkViews(x, y, frostTick, out sample.Previous, out sample.Current);
                sample.X = x; sample.Y = y; sample.FrostTick = frostTick;
                sample.Generation = heatArtworkSampleGeneration;
                heatArtworkSamplesPopulated = true;
            }
            previous = sample.Previous;
            current = sample.Current;
        }

        private static void PrepareHeatArtworkSampleViews()
        {
            if (heatArtworkSampleViewsReady) return;
            previousHeatArtworkSampleView.Prepare(previousHeatArtworkTicks);
            currentHeatArtworkSampleView.Prepare(heatArtworkTicks);
            denseHeatArtworkSampleWidth = denseHeatArtworkSampleHeight = 0;
            heatArtworkSampleViewsReady = true;
            if (!previousHeatArtworkSampleView.IsDense || !currentHeatArtworkSampleView.IsDense) return;

            long left = long.MaxValue, top = long.MaxValue, right = long.MinValue, bottom = long.MinValue;
            IncludeHeatArtworkSampleBounds(previousHeatArtworkSampleView, ref left, ref top, ref right, ref bottom);
            IncludeHeatArtworkSampleBounds(currentHeatArtworkSampleView, ref left, ref top, ref right, ref bottom);
            if (left == long.MaxValue) return;
            // One coarse node affects four tile centers along each axis.
            left = left * 2 - 1; top = top * 2 - 1;
            right = right * 2 + 2; bottom = bottom * 2 + 2;
            long width = right - left + 1, height = bottom - top + 1;
            if (left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue
                || width > MaximumHeatArtworkSampleSlots || height > MaximumHeatArtworkSampleSlots
                || width * height > MaximumHeatArtworkSampleSlots) return;

            int length = (int)(width * height);
            if (denseHeatArtworkSamples.Length < length)
            {
                int capacity = Math.Max(16, denseHeatArtworkSamples.Length);
                while (capacity < length) capacity *= 2;
                denseHeatArtworkSamples = new DenseHeatArtworkSample[capacity];
            }
            denseHeatArtworkSampleLeft = (int)left; denseHeatArtworkSampleTop = (int)top;
            denseHeatArtworkSampleWidth = (int)width; denseHeatArtworkSampleHeight = (int)height;
        }

        private static void IncludeHeatArtworkSampleBounds(HeatArtworkExposureView view,
            ref long left, ref long top, ref long right, ref long bottom)
        {
            if (view.Width == 0 || view.Height == 0) return;
            left = Math.Min(left, view.Left); top = Math.Min(top, view.Top);
            right = Math.Max(right, (long)view.Left + view.Width - 1);
            bottom = Math.Max(bottom, (long)view.Top + view.Height - 1);
        }

        private static void SampleHeatArtworkViews(int tileX, int tileY, int frostTick, out float previous, out float current)
        {
            float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
            previous = LayerHeatArtworkViewAt(previousHeatArtworkSampleView, x, y, px - x, py - y, frostTick);
            current = LayerHeatArtworkViewAt(currentHeatArtworkSampleView, x, y, px - x, py - y, frostTick);
        }

        private static float LayerHeatArtworkViewAt(HeatArtworkExposureView view, int x, int y, float fx, float fy, int frostTick)
            => MathHelper.Lerp(MathHelper.Lerp(view.At(x, y).After(frostTick), view.At(x + 1, y).After(frostTick), fx),
                MathHelper.Lerp(view.At(x, y + 1).After(frostTick), view.At(x + 1, y + 1).After(frostTick), fx), fy);

        private static float SampleCurrentLayerHeatArtwork(int tileX, int tileY, int frostTick)
        {
            if (heatArtworkBuildActive) return LayerArtworkAt(heatArtworkTicks, tileX, tileY, frostTick);
            PrepareHeatArtworkSampleViews();
            float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
            return LayerHeatArtworkViewAt(currentHeatArtworkSampleView, x, y, px - x, py - y, frostTick);
        }
    }
}
