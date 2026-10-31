using System;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatBandReplayContributions = MaximumHeatHazardFogSources * 49;
        private static HeatBandReplaySource[] heatBandReplaySources = Array.Empty<HeatBandReplaySource>();
        private static HeatBandReplayContribution[] heatBandReplayContributions = Array.Empty<HeatBandReplayContribution>();
        private static (int x, int y)[] heatBandReplayKeys = Array.Empty<(int x, int y)>();
        private static HeatBandNode[] heatBandReplayNodes = Array.Empty<HeatBandNode>();
        private static int heatBandReplaySourceCount, heatBandReplayNodeCount, heatBandReplayContributionCount;
        private static bool heatBandReplayValid, heatBandReplayUsed;
        private static bool heatBandReplayCaptureActive, heatBandReplayCaptureSourceReady;
        private static int heatBandReplayCaptureSourceIndex;

        private struct HeatBandReplaySource
        {
            internal int X, Y, FirstContribution, ContributionCount;
            internal OptimizedShapeData Shape, Above, Below, Left, Right;
            internal float MinimumIncludedWeight, MaximumExcludedWeight;
            internal bool HasIncluded, HasExcluded;

            internal bool Accepts(float strength)
                => float.IsFinite(strength) && strength > 0f
                    && (!HasIncluded || MinimumIncludedWeight * strength > 1f / 255f)
                    && (!HasExcluded || MaximumExcludedWeight * strength <= 1f / 255f);
        }

        private readonly struct HeatBandReplayContribution
        {
            internal readonly int NodeIndex;
            internal readonly float Weight;

            internal HeatBandReplayContribution(int nodeIndex, float weight)
            { NodeIndex = nodeIndex; Weight = weight; }
        }

        private static void EnsureHeatBandReplayBuffer<T>(ref T[] buffer, int count, int maximum)
        {
            if (buffer.Length >= count) return;
            int capacity = Math.Min(maximum, Math.Max(count, Math.Max(64, buffer.Length * 2)));
            Array.Resize(ref buffer, capacity);
        }

        private static void BeginHeatBandReplayCapture(bool startedEmpty)
        {
            heatBandReplayValid = heatBandReplayCaptureActive = heatBandReplayCaptureSourceReady = false;
            heatBandReplayCaptureSourceIndex = 0;
            heatBandReplaySourceCount = heatBandReplayNodeCount = heatBandReplayContributionCount = 0;
            int sourceCount = heatHazardFogSources.Count;
            // The dense builder has already checked coordinates and the bounded
            // footprint. Its stable insertion indices also index the replay.
            if (!startedEmpty || !heatBandBuildActive || sourceCount == 0 || sourceCount > MaximumHeatHazardFogSources) return;
            EnsureHeatBandReplayBuffer(ref heatBandReplaySources, sourceCount, MaximumHeatHazardFogSources);
            EnsureHeatBandReplayBuffer(ref heatBandReplayKeys, MaximumHeatBandNodes, MaximumHeatBandNodes);
            EnsureHeatBandReplayBuffer(ref heatBandReplayNodes, MaximumHeatBandNodes, MaximumHeatBandNodes);
            EnsureHeatBandReplayBuffer(ref heatBandReplayContributions, sourceCount * 49, MaximumHeatBandReplayContributions);
            heatBandReplaySourceCount = sourceCount;
            heatBandReplayCaptureActive = true;
        }

        private static void BeginHeatBandReplaySource(HeatHazardFogSource source, OptimizedShapeData shape,
            OptimizedShapeData above, OptimizedShapeData below, OptimizedShapeData left, OptimizedShapeData right)
        {
            if (!heatBandReplayCaptureActive) return;
            if (heatBandReplayCaptureSourceReady || heatBandReplayCaptureSourceIndex >= heatBandReplaySourceCount
                || !float.IsFinite(source.Strength) || source.Strength <= 0f)
            { heatBandReplayCaptureActive = false; return; }
            HeatHazardFogSource expected = heatHazardFogSources[heatBandReplayCaptureSourceIndex];
            if (source.X != expected.X || source.Y != expected.Y)
            { heatBandReplayCaptureActive = false; return; }
            heatBandReplaySources[heatBandReplayCaptureSourceIndex] = new HeatBandReplaySource {
                X = source.X, Y = source.Y, Shape = shape, Above = above, Below = below, Left = left, Right = right,
                FirstContribution = heatBandReplayContributionCount
            };
            heatBandReplayCaptureSourceReady = true;
        }

        private static void RecordHeatBandReplayProgram(HeatBandStampProgram program, HeatHazardFogSource source)
        {
            if (!heatBandReplayCaptureActive) return;
            if (!heatBandBuildActive || !heatBandReplayCaptureSourceReady)
            { heatBandReplayCaptureActive = false; return; }
            ref HeatBandReplaySource saved = ref heatBandReplaySources[heatBandReplayCaptureSourceIndex];
            if (source.X != saved.X || source.Y != saved.Y)
            { heatBandReplayCaptureActive = false; return; }
            saved.MinimumIncludedWeight = program.MinimumIncludedWeight;
            saved.MaximumExcludedWeight = program.MaximumExcludedWeight;
            saved.HasIncluded = program.HasIncluded;
            saved.HasExcluded = program.HasExcluded;
            int originX = source.X * (16 / HeatBandSpacing), originY = source.Y * (16 / HeatBandSpacing);
            for (int j = 0; j < program.Count; j++)
            {
                HeatBandStencilNode node = program.Nodes[j];
                int stored = heatBandBuildSlots[HeatBandBuildSlot(originX + node.X, originY + node.Y)];
                if (stored == 0 || !(heatBandBuildNodes[stored - 1].Strength > 0f)) continue;
                if (heatBandReplayContributionCount >= MaximumHeatBandReplayContributions)
                { heatBandReplayCaptureActive = false; return; }
                heatBandReplayContributions[heatBandReplayContributionCount++] = new HeatBandReplayContribution(stored - 1, node.Weight);
            }
            saved.ContributionCount = heatBandReplayContributionCount - saved.FirstContribution;
            heatBandReplayCaptureSourceIndex++;
            heatBandReplayCaptureSourceReady = false;
        }

        private static HeatBandReplaySource ReadHeatBandReplaySource(HeatHazardFogSource source)
            => new HeatBandReplaySource {
                X = source.X, Y = source.Y,
                Shape = GetOptimizedShapeData(Main.tile[source.X, source.Y]),
                Above = HeatBandNeighborShape(source.X, source.Y - 1),
                Below = HeatBandNeighborShape(source.X, source.Y + 1),
                Left = HeatBandNeighborShape(source.X - 1, source.Y),
                Right = HeatBandNeighborShape(source.X + 1, source.Y)
            };

        private static bool TryReplayHeatBandBuild()
        {
            heatBandReplayUsed = false;
            if (!heatBandReplayValid || heatBandCurrent.Count != 0
                || heatHazardFogSources.Count != heatBandReplaySourceCount) return false;
            for (int i = 0; i < heatBandReplaySourceCount; i++)
            {
                HeatHazardFogSource current = heatHazardFogSources[i];
                HeatBandReplaySource saved = heatBandReplaySources[i];
                if (current.X != saved.X || current.Y != saved.Y || !saved.Accepts(current.Strength)
                    || current.X < 0 || current.Y < 0 || current.X >= Main.maxTilesX || current.Y >= Main.maxTilesY)
                    return false;
                HeatBandReplaySource live = ReadHeatBandReplaySource(current);
                if (live.Shape != saved.Shape || live.Above != saved.Above || live.Below != saved.Below
                    || live.Left != saved.Left || live.Right != saved.Right) return false;
            }

            Array.Clear(heatBandReplayNodes, 0, heatBandReplayNodeCount);
            for (int i = 0; i < heatBandReplaySourceCount; i++)
            {
                HeatHazardFogSource source = heatHazardFogSources[i];
                HeatBandReplaySource saved = heatBandReplaySources[i];
                int end = saved.FirstContribution + saved.ContributionCount;
                for (int j = saved.FirstContribution; j < end; j++)
                {
                    HeatBandReplayContribution contribution = heatBandReplayContributions[j];
                    float strength = contribution.Weight * source.Strength;
                    ref HeatBandNode old = ref heatBandReplayNodes[contribution.NodeIndex];
                    if (old.Strength < strength)
                        old = new HeatBandNode { SourceX = source.X, SourceY = source.Y, Strength = strength };
                }
            }
            heatBandCurrent.EnsureCapacity(heatBandReplayNodeCount);
            for (int i = 0; i < heatBandReplayNodeCount; i++)
                heatBandCurrent.Add(heatBandReplayKeys[i], heatBandReplayNodes[i]);
            heatBandReplayUsed = true;
            return true;
        }

        private static void CaptureHeatBandReplayCache(bool startedEmpty)
        {
            heatBandReplayValid = false;
            try
            {
                if (!startedEmpty || !heatBandReplayCaptureActive || heatBandReplayCaptureSourceReady
                    || !heatBandBuildActive || heatBandReplayCaptureSourceIndex != heatBandReplaySourceCount
                    || heatHazardFogSources.Count != heatBandReplaySourceCount
                    || heatBandBuildCount == 0 || heatBandBuildCount > MaximumHeatBandNodes) return;
                Array.Copy(heatBandBuildKeys, heatBandReplayKeys, heatBandBuildCount);
                heatBandReplayNodeCount = heatBandBuildCount;
                heatBandReplayValid = true;
            }
            finally
            {
                heatBandReplayCaptureActive = heatBandReplayCaptureSourceReady = false;
            }
            // Identical threshold decisions preserve first admission, support
            // rings and the bounded field's key order. A center rejected at the
            // cap can never fit later because count + missing ring slots cannot
            // decrease. Therefore filtering positive centers immediately after
            // each source is equivalent to filtering the final completed field.
        }

        private static void ClearHeatBandReplayCache()
        {
            heatBandReplayValid = heatBandReplayUsed = false;
            heatBandReplayCaptureActive = heatBandReplayCaptureSourceReady = false;
            heatBandReplayCaptureSourceIndex = 0;
            heatBandReplaySourceCount = heatBandReplayNodeCount = heatBandReplayContributionCount = 0;
            Array.Clear(heatBandReplaySources, 0, heatBandReplaySources.Length);
        }
    }
}
