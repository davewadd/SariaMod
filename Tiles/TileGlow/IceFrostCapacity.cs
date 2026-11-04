using System;
using System.Collections.Generic;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        // Start retiring below the former 4096/2048 hard limits. The new hard
        // limits add 4096 slots per layer: two dense 400px Ice Burst footprints.
        // Rendering, fog, lighting and particle budgets remain independent.
        internal const int TargetActiveTiles = 3584;
        internal const int TargetActiveWalls = 1792;
        private const int PressureCheckInterval = 30;
        private const int FreshFrostGraceTicks = 120;
        private static int lastTilePressureTick = int.MinValue;
        private static int lastWallPressureTick = int.MinValue;
        private static int pressureTileFades;
        private static int pressureWallFades;

        private struct PressureCandidate
        {
            public (int x, int y) Key;
            public long Age;
        }

        // Shared scratch storage, no per-entry allocations or sorting in draw
        // hooks. Each layer checks at most twice a second, only above its target.
        private static readonly List<PressureCandidate> pressureCandidates = new(FormerMaximumActiveTiles);
        private static readonly Comparison<PressureCandidate> oldestFirst = (left, right) =>
        {
            int comparison = right.Age.CompareTo(left.Age);
            if (comparison != 0) return comparison;
            comparison = left.Key.x.CompareTo(right.Key.x);
            return comparison != 0 ? comparison : left.Key.y.CompareTo(right.Key.y);
        };

        private static bool BeginCapacityCheck(int count, int target, int tick, ref int lastTick)
        {
            if (count <= target) return false;
            if (lastTick != int.MinValue && (long)tick - lastTick >= 0
                && (long)tick - lastTick < PressureCheckInterval) return false;
            lastTick = tick;
            pressureCandidates.Clear();
            return true;
        }

        private static void ConsiderForPressure((int x, int y) key, TileGlowData data, int tick, ref int retiring)
        {
            long age = (long)tick - data.StartTick;
            // Count planned departures first so later checks do not successively
            // fade the whole field while the first group is still easing out.
            if (data.PressureFading || data.Duration - age <= TileGlowData.PressureFadeTicks + TileGlowData.PressureFadeTailTicks)
            {
                retiring++;
                return;
            }
            if (age >= FreshFrostGraceTicks)
                pressureCandidates.Add(new PressureCandidate { Key = key, Age = age });
        }

        private static int SelectOldest(int excess, int retiring)
        {
            int count = Math.Min(pressureCandidates.Count, excess - retiring);
            if (count > 0) pressureCandidates.Sort(oldestFirst);
            return Math.Max(0, count);
        }

        private static void ApplyTileCapacityPressure(int tick)
        {
            if (!BeginCapacityCheck(glowingTiles.Count, TargetActiveTiles, tick, ref lastTilePressureTick)) return;
            int retiring = 0;
            foreach (var entry in glowingTiles)
                ConsiderForPressure(entry.Key, entry.Value, tick, ref retiring);
            int count = SelectOldest(glowingTiles.Count - TargetActiveTiles, retiring);
            for (int i = 0; i < count; i++)
            {
                var key = pressureCandidates[i].Key;
                TileGlowData data = glowingTiles[key];
                data.BeginPressureFade(tick);
                glowingTiles[key] = data;
            }
            pressureTileFades += count;
        }

        private static void ApplyWallCapacityPressure(int tick)
        {
            if (!BeginCapacityCheck(wallGlows.Count, TargetActiveWalls, tick, ref lastWallPressureTick)) return;
            int retiring = 0;
            foreach (var entry in wallGlows)
                ConsiderForPressure(entry.Key, entry.Value.Glow, tick, ref retiring);
            int count = SelectOldest(wallGlows.Count - TargetActiveWalls, retiring);
            for (int i = 0; i < count; i++)
            {
                var key = pressureCandidates[i].Key;
                WallGlowState state = wallGlows[key];
                state.Glow.BeginPressureFade(tick);
                wallGlows[key] = state;
            }
            pressureWallFades += count;
        }

        private static void ClearCapacityPressure()
        {
            pressureCandidates.Clear();
            lastTilePressureTick = lastWallPressureTick = int.MinValue;
            pressureTileFades = pressureWallFades = 0;
        }
    }
}
