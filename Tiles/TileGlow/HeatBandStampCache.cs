using System;
using System.Collections.Generic;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private const int MaximumHeatBandStampPrograms = 1024;
        private const int MaximumHeatBandStampProgramsPerProfile = 8;
        private static readonly Dictionary<HeatBandStencilNode[], HeatBandStampProfile> heatBandStampPrograms = new();
        private static int heatBandStampProgramCount;

        private sealed class HeatBandStampProfile
        {
            internal readonly List<HeatBandStampProgram> Programs = new(MaximumHeatBandStampProgramsPerProfile);
            internal int NextReplacement;
        }

        private sealed class HeatBandStampProgram
        {
            internal readonly HeatBandStencilNode[] Nodes = new HeatBandStencilNode[49];
            internal int Count;
            internal float MinimumIncludedWeight, MaximumExcludedWeight;
            internal bool HasIncluded, HasExcluded;

            internal bool Accepts(float strength)
                => (!HasIncluded || MinimumIncludedWeight * strength > 1f / 255f)
                    && (!HasExcluded || MaximumExcludedWeight * strength <= 1f / 255f);
        }

        private static bool TryStampHeatBandProfile(HeatBandStencilNode[] profile, HeatHazardFogSource source)
        {
            if (!float.IsFinite(source.Strength) || source.Strength <= 0f) return false;
            heatBandStampPrograms.TryGetValue(profile, out HeatBandStampProfile cached);
            if (cached != null)
            {
                foreach (HeatBandStampProgram existing in cached.Programs)
                {
                    if (!existing.Accepts(source.Strength)) continue;
                    StampHeatBandProgram(existing, source);
                    return true;
                }
            }
            // Recompile an existing fixed-size slot when a profile traverses
            // more threshold bands than fit in its cache. Strong steady heat
            // must not permanently fall back after an earlier reveal ramp.
            bool reuseSlot = cached != null && (cached.Programs.Count >= MaximumHeatBandStampProgramsPerProfile
                || heatBandStampProgramCount >= MaximumHeatBandStampPrograms);
            if (!reuseSlot && heatBandStampProgramCount >= MaximumHeatBandStampPrograms) return false;
            HeatBandStampProgram program = reuseSlot
                ? cached.Programs[cached.NextReplacement] : new HeatBandStampProgram();
            if (!BuildHeatBandStampProgram(profile, source.Strength, program)) return false;
            if (reuseSlot)
                cached.NextReplacement = (cached.NextReplacement + 1) % cached.Programs.Count;
            else
            {
                if (cached == null)
                {
                    cached = new HeatBandStampProfile();
                    heatBandStampPrograms.Add(profile, cached);
                }
                cached.Programs.Add(program);
                heatBandStampProgramCount++;
            }
            StampHeatBandProgram(program, source);
            return true;
        }

        private static bool BuildHeatBandStampProgram(HeatBandStencilNode[] profile, float strength, HeatBandStampProgram program)
        {
            Span<int> firstIndices = stackalloc int[49];
            firstIndices.Fill(-1);
            Span<HeatBandStencilNode> ordered = stackalloc HeatBandStencilNode[49];
            int count = 0;
            float minimumIncluded = float.PositiveInfinity, maximumExcluded = 0f;
            bool hasIncluded = false, hasExcluded = false;
            foreach (HeatBandStencilNode node in profile)
            {
                // Profiles generated from the immutable segment stencils have
                // positive finite weights within this seven-by-seven grid.
                if (!float.IsFinite(node.Weight) || node.Weight <= 0f
                    || node.X < -2 || node.X > 4 || node.Y < -2 || node.Y > 4) return false;
                if (node.Weight * strength <= 1f / 255f)
                {
                    hasExcluded = true;
                    maximumExcluded = Math.Max(maximumExcluded, node.Weight);
                    continue;
                }
                hasIncluded = true;
                minimumIncluded = Math.Min(minimumIncluded, node.Weight);
                int localIndex = (node.Y + 2) * 7 + node.X + 2;
                int index = firstIndices[localIndex];
                if (index < 0)
                {
                    firstIndices[localIndex] = count;
                    ordered[count++] = node;
                }
                else if (node.Weight > ordered[index].Weight)
                    ordered[index] = node;
            }
            // Admission order is the first qualifying encounter, which can
            // change as strength crosses a cutoff. Within that order, a source
            // needs only its largest weight at each center. Earlier accepted
            // weights cannot change another center's support or winning owner.
            // A cap-rejected ring cannot become admissible later: adding cells
            // never reduces count + missing slots for that ring.
            ordered[..count].CopyTo(program.Nodes);
            program.Count = count;
            program.MinimumIncludedWeight = minimumIncluded;
            program.MaximumExcludedWeight = maximumExcluded;
            program.HasIncluded = hasIncluded;
            program.HasExcluded = hasExcluded;
            return true;
        }

        private static void StampHeatBandProgram(HeatBandStampProgram program, HeatHazardFogSource source)
        {
            int originX = source.X * (16 / HeatBandSpacing), originY = source.Y * (16 / HeatBandSpacing);
            for (int i = 0; i < program.Count; i++)
            {
                HeatBandStencilNode node = program.Nodes[i];
                AddHeatBandNode(originX + node.X, originY + node.Y,
                    node.Weight * source.Strength, source.X, source.Y);
            }
            RecordHeatBandReplayProgram(program, source);
        }

        private static void ClearHeatBandStampCache()
        {
            heatBandStampPrograms.Clear();
            heatBandStampProgramCount = 0;
        }
    }
}
