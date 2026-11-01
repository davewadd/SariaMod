using System;
using System.Collections.Generic;

namespace SariaMod.Items.Strange
{
    internal readonly struct PsychicFieldContribution
    {
        internal readonly ulong FieldId;
        internal readonly byte Team;
        internal readonly uint LastTouch;

        internal PsychicFieldContribution(ulong fieldId, byte team, uint lastTouch)
        { FieldId = fieldId; Team = team; LastTouch = lastTouch; }
    }

    internal sealed class PsychicFieldMarks
    {
        private PsychicFieldContribution[] contributions = Array.Empty<PsychicFieldContribution>();
        private readonly Dictionary<ulong, int> contributionIndices = new();
        private readonly int[] teamCounts = new int[PsychicFieldRules.TeamCount];
        private readonly uint[] teamTouches = new uint[PsychicFieldRules.TeamCount];
        internal int Count { get; private set; }
        internal PsychicFieldContribution this[int index]
            => (uint)index < (uint)Count ? contributions[index] : default;

        internal int Power(int team)
            => (uint)team < teamCounts.Length ? Math.Min(PsychicFieldRules.MaximumHitPower, teamCounts[team]) : 0;

        // Barriers marking this enemy that a player of playerTeam may use, up to
        // MaximumHitPower. A Psychic on such an enemy counts each as one more
        // enemy hit (Psychic.GetPelletCount).
        internal int UsableCount(int playerTeam)
        {
            int total = 0;
            for (int team = 0; team < teamCounts.Length; team++)
                if (teamCounts[team] != 0 && PsychicFieldRules.CanUseTeam(playerTeam, team)) total += teamCounts[team];
            return Math.Min(PsychicFieldRules.MaximumHitPower, total);
        }

        internal bool HasUsableMark(int playerTeam)
        {
            for (int team = 0; team < teamCounts.Length; team++)
                if (teamCounts[team] != 0 && PsychicFieldRules.CanUseTeam(playerTeam, team)) return true;
            return false;
        }

        internal bool Touch(ulong fieldId, int team, uint tick)
        {
            if (fieldId == 0 || (uint)team >= teamCounts.Length) return false;
            if (contributionIndices.TryGetValue(fieldId, out int existingIndex))
            {
                if (contributions[existingIndex].Team != team) RemoveAt(existingIndex);
                else
                {
                    contributions[existingIndex] = new PsychicFieldContribution(fieldId, (byte)team, tick);
                    teamTouches[team] = tick;
                    return true;
                }
            }

            if (teamCounts[team] == 0)
            {
                int markedTeams = 0, oldestTeam = -1;
                uint oldestAge = 0;
                for (int t = 0; t < teamCounts.Length; t++)
                {
                    if (teamCounts[t] == 0) continue;
                    markedTeams++;
                    uint age = unchecked(tick - teamTouches[t]);
                    if (oldestTeam < 0 || age > oldestAge)
                    { oldestTeam = t; oldestAge = age; }
                }
                if (markedTeams >= PsychicFieldRules.MaximumMarkedTeams) RemoveTeam(oldestTeam);
            }

            if (Count >= PsychicFieldRules.MaximumFieldContributors) return false;
            if (Count == contributions.Length)
                Array.Resize(ref contributions, Math.Min(PsychicFieldRules.MaximumFieldContributors,
                    Math.Max(8, contributions.Length * 2)));
            contributionIndices.Add(fieldId, Count);
            contributions[Count++] = new PsychicFieldContribution(fieldId, (byte)team, tick);
            teamCounts[team]++;
            teamTouches[team] = tick;
            return true;
        }

        internal bool Prune(uint tick, Func<ulong, byte, bool> isLiveField)
        {
            bool changed = false;
            for (int i = Count - 1; i >= 0; i--)
            {
                PsychicFieldContribution entry = contributions[i];
                if (unchecked(tick - entry.LastTouch) < PsychicFieldRules.MarkLifetime
                    && isLiveField != null && isLiveField(entry.FieldId, entry.Team)) continue;
                RemoveAt(i);
                changed = true;
            }
            return changed;
        }

        internal void RemoveField(ulong fieldId)
        {
            for (int i = Count - 1; i >= 0; i--)
                if (contributions[i].FieldId == fieldId) RemoveAt(i);
        }

        private void RemoveTeam(int team)
        {
            for (int i = Count - 1; i >= 0; i--)
                if (contributions[i].Team == team) RemoveAt(i);
        }

        private void RemoveAt(int index)
        {
            contributionIndices.Remove(contributions[index].FieldId);
            teamCounts[contributions[index].Team]--;
            // Preserve first-contact order, so available barrier selection stays stable.
            Array.Copy(contributions, index + 1, contributions, index, Count - index - 1);
            contributions[--Count] = default;
            for (int i = index; i < Count; i++) contributionIndices[contributions[i].FieldId] = i;
        }

        internal void Clear()
        {
            Array.Clear(contributions, 0, Count);
            Array.Clear(teamCounts, 0, teamCounts.Length);
            Array.Clear(teamTouches, 0, teamTouches.Length);
            Count = 0;
            contributionIndices.Clear();
        }
    }
}
