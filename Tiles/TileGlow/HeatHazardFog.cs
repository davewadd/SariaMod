using System;
using SariaMod.Performance;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        internal const int MaximumHeatHazardFogSources = 2048;
        internal const int MaximumHeatBandNodes = 8192;
        internal const int HeatBandSpacing = 8;
        internal const float HeatBandOuterWidth = 16f;
        internal const float HeatBandInnerWidth = 8f;
        internal struct HeatHazardFogSource
        {
            public int X, Y;
            public float Strength;
        }
        internal struct HeatBandNode
        {
            public int SourceX, SourceY;
            public float Strength;
        }
        private readonly struct HeatBandStencilNode
        {
            internal readonly int X, Y;
            internal readonly float Weight;

            internal HeatBandStencilNode(int x, int y, float weight)
            { X = x; Y = y; Weight = weight; }
        }
        // Every surface segment lies on the same two-pixel tile grid. Keep its
        // original row-major contributions, including overlap and admission order.
        private static readonly HeatBandStencilNode[][] heatBandStencils = BuildHeatBandStencils();
        private const int MaximumHeatBandProfiles = 512;
        private static readonly Dictionary<(OptimizedShapeData shape, OptimizedShapeData above,
            OptimizedShapeData below, OptimizedShapeData left, OptimizedShapeData right), HeatBandStencilNode[]> heatBandProfiles = new();
        private static List<HeatHazardFogSource> heatHazardFogSources = new(MaximumHeatHazardFogSources);
        private static List<HeatHazardFogSource> previousHeatHazardFogSources = new(MaximumHeatHazardFogSources);
        private static Dictionary<(int x, int y), HeatBandNode> heatBandCurrent = new();
        private static Dictionary<(int x, int y), HeatBandNode> heatBandPrevious = new();
        private static readonly List<(int x, int y)> heatBandCells = new();
        internal static IReadOnlyList<(int x, int y)> HeatBandCells => heatBandCells;

        internal static bool IsHeatHazardSource(int x, int y)
        {
            if (!CanDrawHeatAt(x, y) || heatedTiles == null || !heatedTiles.TryGetValue((x, y), out TileHeatData heat)) return false;
            Tile tile = Main.tile[x, y];
            return (IsHeatSurfaceTile(tile) || IsDoorHeatSurfaceTile(tile))
                && GetHeatIntensity(heat, (int)Main.GameUpdateCount) >= HeatDamageIntensityThreshold;
        }

        private static void BeginHeatHazardFogSample()
        {
            (previousHeatHazardFogSources, heatHazardFogSources) = (heatHazardFogSources, previousHeatHazardFogSources);
            (heatBandPrevious, heatBandCurrent) = (heatBandCurrent, heatBandPrevious);
            heatHazardFogSources.Clear(); heatBandCurrent.Clear(); heatBandCells.Clear();
            ClearHeatBandBuildCache();
            ClearHeatBandNeighborCache();
            ClearHeatBandDrawCache();
        }

        private static void AddHeatHazardFogSource(int x, int y, float reveal)
        {
            if (heatHazardFogSources.Count >= MaximumHeatHazardFogSources || !IsHeatHazardSource(x, y)) return;
            float danger = GetCurrentHeatStrength(x, y);
            float fade = Math.Clamp((danger - HeatDamageIntensityThreshold) / 0.12f, 0f, 1f);
            float strength = danger * fade * fade * (3f - 2f * fade) * Math.Clamp(reveal, 0f, 1f);
            if (strength > 1f / 255f)
                heatHazardFogSources.Add(new HeatHazardFogSource { X = x, Y = y, Strength = strength });
        }

        private static OptimizedShapeData HeatBandNeighborShape(int x, int y) =>
            heatBandNeighborActive ? CachedHeatBandNeighborShape(x, y) : ReadHeatBandNeighborShape(x, y);

        private static void BuildHeatBandForTile(HeatHazardFogSource source)
        {
            OptimizedShapeData shape = GetOptimizedShapeData(Main.tile[source.X, source.Y]);
            // Every outside occupancy test touches one of these four tiles.
            // Recheck them for each source build, so no result survives cooling
            // or a tile/section change between refreshes.
            OptimizedShapeData above = HeatBandNeighborShape(source.X, source.Y - 1);
            OptimizedShapeData below = HeatBandNeighborShape(source.X, source.Y + 1);
            OptimizedShapeData left = HeatBandNeighborShape(source.X - 1, source.Y);
            OptimizedShapeData right = HeatBandNeighborShape(source.X + 1, source.Y);
            BeginHeatBandReplaySource(source, shape, above, below, left, right);
            if (float.IsFinite(source.Strength) && source.Strength > 0f)
            {
                // Shape data is immutable after construction. Fresh neighbor
                // queries select another profile immediately after cooling,
                // expiry, actuation, slope changes or section visibility changes.
                var key = (shape, above, below, left, right);
                if (!heatBandProfiles.TryGetValue(key, out HeatBandStencilNode[] profile)
                    && heatBandProfiles.Count < MaximumHeatBandProfiles)
                {
                    profile = BuildHeatBandProfile(shape, above, below, left, right);
                    heatBandProfiles.Add(key, profile);
                }
                if (profile != null)
                {
                    if (TryStampHeatBandProfile(profile, source)) return;
                    int originX = source.X * (16 / HeatBandSpacing), originY = source.Y * (16 / HeatBandSpacing);
                    foreach (HeatBandStencilNode node in profile)
                        AddHeatBandNode(originX + node.X, originY + node.Y,
                            node.Weight * source.Strength, source.X, source.Y);
                    return;
                }
            }
            // Unseen profiles beyond the fixed cache budget and invalid input
            // strengths keep the existing uncached contribution path.
            BuildHeatBandForTileUncached(source, shape, above, below, left, right);
        }

        private static HeatBandStencilNode[] BuildHeatBandProfile(OptimizedShapeData shape, OptimizedShapeData above,
            OptimizedShapeData below, OptimizedShapeData left, OptimizedShapeData right)
        {
            var profile = new List<HeatBandStencilNode>(64);
            Span<float> strongestWeights = stackalloc float[49];
            strongestWeights.Clear();
            for (int y = 0; y < 16; y += 2)
            for (int x = 0; x < 16; x += 2)
            {
                if (!shape.ContainsPixel(x + 1, y + 1)) continue;
                if (!(y == 0 ? above.ContainsPixel(x + 1, 15) : shape.ContainsPixel(x + 1, y - 1)))
                    AppendHeatBandProfileSegment(x, y, 0, strongestWeights, profile);
                if (!(y == 14 ? below.ContainsPixel(x + 1, 1) : shape.ContainsPixel(x + 1, y + 3)))
                    AppendHeatBandProfileSegment(x, y, 1, strongestWeights, profile);
                if (!(x == 0 ? left.ContainsPixel(15, y + 1) : shape.ContainsPixel(x - 1, y + 1)))
                    AppendHeatBandProfileSegment(x, y, 2, strongestWeights, profile);
                if (!(x == 14 ? right.ContainsPixel(1, y + 1) : shape.ContainsPixel(x + 3, y + 1)))
                    AppendHeatBandProfileSegment(x, y, 3, strongestWeights, profile);
            }
            return profile.ToArray();
        }

        private static void AppendHeatBandProfileSegment(int localX, int localY, int side,
            Span<float> strongestWeights, List<HeatBandStencilNode> profile)
        {
            int index = ((localY / 2) * 8 + localX / 2) * 4 + side;
            foreach (HeatBandStencilNode node in heatBandStencils[index])
            {
                int localIndex = (node.Y + 2) * 7 + node.X + 2;
                if (node.Weight <= strongestWeights[localIndex]) continue;
                strongestWeights[localIndex] = node.Weight;
                // Retain every increasing contribution in its original order.
                // Collapsing a node to its final maximum would change which
                // support rings enter the bounded field at low source strengths.
                profile.Add(node);
            }
        }

        private static void BuildHeatBandForTileUncached(HeatHazardFogSource source, OptimizedShapeData shape,
            OptimizedShapeData above, OptimizedShapeData below, OptimizedShapeData left, OptimizedShapeData right)
        {
            // All segment stencils fit this seven-by-seven local node grid.
            // Keep the original contribution order, but later equal/weaker
            // contributions from this same source cannot change a winning node.
            Span<float> strongestWeights = stackalloc float[49];
            strongestWeights.Clear();
            if (!float.IsFinite(source.Strength) || source.Strength <= 0f)
                strongestWeights = Span<float>.Empty;
            // Native occupancy includes slopes, half blocks and platforms.
            // Adjacent hot occupancy suppresses internal surface seams.
            for (int y = 0; y < 16; y += 2)
            for (int x = 0; x < 16; x += 2)
            {
                if (!shape.ContainsPixel(x + 1, y + 1)) continue;
                if (!(y == 0 ? above.ContainsPixel(x + 1, 15) : shape.ContainsPixel(x + 1, y - 1)))
                    StampHeatBandSegment(x, y, 0, source, strongestWeights);
                if (!(y == 14 ? below.ContainsPixel(x + 1, 1) : shape.ContainsPixel(x + 1, y + 3)))
                    StampHeatBandSegment(x, y, 1, source, strongestWeights);
                if (!(x == 0 ? left.ContainsPixel(15, y + 1) : shape.ContainsPixel(x - 1, y + 1)))
                    StampHeatBandSegment(x, y, 2, source, strongestWeights);
                if (!(x == 14 ? right.ContainsPixel(1, y + 1) : shape.ContainsPixel(x + 3, y + 1)))
                    StampHeatBandSegment(x, y, 3, source, strongestWeights);
            }
        }

        internal static float HeatBandFalloff(float distance, float signedDistance)
        {
            if (!float.IsFinite(distance) || !float.IsFinite(signedDistance)) return 0f;
            float width = signedDistance < 0f ? HeatBandInnerWidth : HeatBandOuterWidth;
            float t = Math.Clamp(distance / width, 0f, 1f);
            return 1f - t * t * (3f - 2f * t);
        }

        private static HeatBandStencilNode[][] BuildHeatBandStencils()
        {
            var stencils = new HeatBandStencilNode[8 * 8 * 4][];
            for (int y = 0; y < 16; y += 2)
            for (int x = 0; x < 16; x += 2)
            {
                int index = ((y / 2) * 8 + x / 2) * 4;
                stencils[index] = BuildHeatBandStencil(new Vector2(x, y), new Vector2(x + 2, y), -Vector2.UnitY);
                stencils[index + 1] = BuildHeatBandStencil(new Vector2(x, y + 2), new Vector2(x + 2, y + 2), Vector2.UnitY);
                stencils[index + 2] = BuildHeatBandStencil(new Vector2(x, y), new Vector2(x, y + 2), -Vector2.UnitX);
                stencils[index + 3] = BuildHeatBandStencil(new Vector2(x + 2, y), new Vector2(x + 2, y + 2), Vector2.UnitX);
            }
            return stencils;
        }

        private static HeatBandStencilNode[] BuildHeatBandStencil(Vector2 start, Vector2 end, Vector2 normal)
        {
            var nodes = new List<HeatBandStencilNode>();
            int left = (int)Math.Floor((Math.Min(start.X, end.X) - HeatBandOuterWidth) / HeatBandSpacing);
            int right = (int)Math.Ceiling((Math.Max(start.X, end.X) + HeatBandOuterWidth) / HeatBandSpacing);
            int top = (int)Math.Floor((Math.Min(start.Y, end.Y) - HeatBandOuterWidth) / HeatBandSpacing);
            int bottom = (int)Math.Ceiling((Math.Max(start.Y, end.Y) + HeatBandOuterWidth) / HeatBandSpacing);
            for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                Vector2 position = new(x * HeatBandSpacing, y * HeatBandSpacing);
                float distance = GetDistanceFromPointToSegment(position, start, end);
                float weight = HeatBandFalloff(distance, Vector2.Dot(position - start, normal));
                if (weight != 0f) nodes.Add(new HeatBandStencilNode(x, y, weight));
            }
            return nodes.ToArray();
        }

        private static void StampHeatBandSegment(int localX, int localY, int side, HeatHazardFogSource source,
            Span<float> strongestWeights)
        {
            int index = ((localY / 2) * 8 + localX / 2) * 4 + side;
            int originX = source.X * (16 / HeatBandSpacing), originY = source.Y * (16 / HeatBandSpacing);
            // Translation is exact: world tiles and these axis-aligned segments
            // use integer coordinates. Only the live source strength varies.
            foreach (HeatBandStencilNode node in heatBandStencils[index])
            {
                if (!strongestWeights.IsEmpty)
                {
                    int localIndex = (node.Y + 2) * 7 + node.X + 2;
                    if (node.Weight <= strongestWeights[localIndex]) continue;
                    strongestWeights[localIndex] = node.Weight;
                }
                AddHeatBandNode(originX + node.X, originY + node.Y,
                    node.Weight * source.Strength, source.X, source.Y);
            }
        }

        private static void AddHeatBandNode(int x, int y, float strength, int sourceX, int sourceY)
        {
            if (strength <= 1f / 255f) return;
            if (heatBandBuildActive)
            {
                AddHeatBandBuildNode(x, y, strength, sourceX, sourceY);
                return;
            }
            var key = (x, y);
            ref HeatBandNode old = ref CollectionsMarshal.GetValueRefOrNullRef(heatBandCurrent, key);
            if (!Unsafe.IsNullRef(ref old) && old.Strength > 0f)
            {
                if (old.Strength < strength) old = new HeatBandNode { SourceX = sourceX, SourceY = sourceY, Strength = strength };
                return;
            }
            // A missing center necessarily needs a slot. A full field cannot
            // admit it, even before inspecting the surrounding support nodes.
            if (Unsafe.IsNullRef(ref old) && heatBandCurrent.Count >= MaximumHeatBandNodes) return;
            // Admit the positive vertex and its complete zero-support ring.
            // With nine spare slots, every possible new ring already fits.
            // Do not retain or use the dictionary value reference across growth.
            if (heatBandCurrent.Count > MaximumHeatBandNodes - 9)
            {
                int needed = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (!heatBandCurrent.ContainsKey((x + dx, y + dy))
                        && heatBandCurrent.Count + ++needed > MaximumHeatBandNodes) return;
                if (heatBandCurrent.Count + needed > MaximumHeatBandNodes) return;
            }
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++) heatBandCurrent.TryAdd((x + dx, y + dy), default);
            heatBandCurrent[key] = new HeatBandNode { SourceX = sourceX, SourceY = sourceY, Strength = strength };
        }

        private static void FinishHeatHazardFogSample()
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatHazardBandBuild);
            heatBandCells.Clear();
            bool startedEmpty = heatBandCurrent.Count == 0;
            try
            {
                TryBeginHeatBandNeighborCache();
                if (!TryReplayHeatBandBuild())
                {
                    TryBeginHeatBandBuildCache();
                    BeginHeatBandReplayCapture(startedEmpty);
                    bool completed = false;
                    try
                    {
                        foreach (var source in heatHazardFogSources) BuildHeatBandForTile(source);
                        completed = true;
                    }
                    finally
                    {
                        try { CaptureHeatBandReplayCache(startedEmpty && completed); }
                        finally { CommitHeatBandBuildCache(); }
                    }
                }
            }
            finally { ClearHeatBandNeighborCache(); }
            foreach (var entry in heatBandCurrent) heatBandCells.Add(entry.Key);
            foreach (var entry in heatBandPrevious)
                if (!heatBandCurrent.ContainsKey(entry.Key)) heatBandCells.Add(entry.Key);
            BuildHeatBandDrawTopology();
            if (PerformanceProfiler.Enabled)
            {
                PerformanceProfiler.SetCounter(PerformanceCounter.HeatBandSources, heatHazardFogSources.Count);
                PerformanceProfiler.SetCounter(PerformanceCounter.HeatBandNodes, heatBandCurrent.Count);
            }
        }

        private static float LiveHeatBandNode(Dictionary<(int x, int y), HeatBandNode> field, int x, int y)
            => field.TryGetValue((x, y), out HeatBandNode node) && node.Strength > 0f && IsHeatHazardSource(node.SourceX, node.SourceY)
                ? node.Strength : 0f;

        internal static float SampleHeatBandNode(int x, int y) => MathHelper.Lerp(
            LiveHeatBandNode(heatBandPrevious, x, y), LiveHeatBandNode(heatBandCurrent, x, y), HeatVisualBlend);

        private static void ClearHeatHazardFog()
        {
            heatHazardFogSources.Clear(); previousHeatHazardFogSources.Clear();
            heatBandCurrent.Clear(); heatBandPrevious.Clear(); heatBandCells.Clear();
            ClearHeatBandBuildCache();
            ClearHeatBandNeighborCache();
            ClearHeatBandDrawCache();
            heatBandProfiles.Clear();
            ClearHeatBandStampCache();
            ClearHeatBandReplayCache();
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatBandSources, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatBandNodes, 0);
        }
    }
}
