using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using SariaMod.Performance;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        private const int MaximumArtworkFrostHistory = 16384;
        private struct ArtworkFrostState
        {
            internal int Tick, Expiry;
            internal float Suppression;
        }
        private static readonly Dictionary<(int x, int y, bool wall), ArtworkFrostState> artworkFrostHistory = new();
        private static readonly List<(int x, int y, bool wall)> expiredArtworkFrost = new();
        private static readonly List<FrostArtworkSnapshotEntry> artworkFrostSuppressionRecords = new();
        private static int nextArtworkFrostCleanup;

        // DEBUG (2026-11-21): the records are split into their twelfths once a cycle,
        // with the coarse area they cover for the heat side's arrays, instead of
        // every record being read every tick to find one twelfth. A record that
        // lands during the cycle joins its twelfth as it lands.
        private static readonly List<(int x, int y, bool wall)>[] artworkSliceKeys = NewArtworkSliceKeys();
        private static int artworkSliceCycle = int.MinValue;

        private static List<(int x, int y, bool wall)>[] NewArtworkSliceKeys()
        {
            var lists = new List<(int x, int y, bool wall)>[TileHeatManager.ArtworkSuppressionSlices];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<(int x, int y, bool wall)>();
            return lists;
        }

        // The twelfth of the coarse cell the record's artwork is read from, as below.
        private static int ArtworkSliceOf(int x, int y)
            => (int)((uint)((x - 1 >> 1) * 7 + (y - 1 >> 1) * 13) % (uint)TileHeatManager.ArtworkSuppressionSlices);

        private static void SplitArtworkFrost(int cycle)
        {
            artworkSliceCycle = cycle;
            foreach (var list in artworkSliceKeys) list.Clear();
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (var entry in artworkFrostHistory)
            {
                var key = entry.Key;
                artworkSliceKeys[ArtworkSliceOf(key.x, key.y)].Add(key);
                int groupX = key.x - 1 >> 1, groupY = key.y - 1 >> 1;
                if (groupX < left) left = groupX;
                if (groupX > right) right = groupX;
                if (groupY < top) top = groupY;
                if (groupY > bottom) bottom = groupY;
            }
            TileHeatManager.SetArtworkCycleArea(left, top, right, bottom);
        }

        // True applications change ownership; same-application section snapshots
        // preserve the burn record. This metadata never enters thermal mechanics.
        private static void RememberArtworkFrost(int x, int y, bool wall, ref TileGlowData data, bool restoring = false)
        {
            var key = (x, y, wall);
            bool exists = artworkFrostHistory.TryGetValue(key, out ArtworkFrostState state);
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                // Logical fields can arrive before artwork. Do not let those
                // temporary identities consume the canonical snapshot's cap.
                if (exists && state.Tick >= data.ArtworkStamp)
                    data.VisualHeatSuppression = Math.Max(data.VisualHeatSuppression, state.Suppression);
                return;
            }
            if (exists && state.Tick >= data.ArtworkStamp)
            {
                data.VisualHeatSuppression = Math.Max(data.VisualHeatSuppression, state.Suppression);
                if (restoring)
                {
                    // Snapshot ages are rebased on receipt. They are not a new
                    // attack, so keep the known visual date and burned finish.
                    state.Expiry = Math.Max(state.Expiry, data.ArtworkStamp + data.Duration + TileGlowData.PressureFadeTailTicks);
                    artworkFrostHistory[key] = state;
                }
                return;
            }
            if (!exists && artworkFrostHistory.Count >= MaximumArtworkFrostHistory) return;
            artworkFrostHistory[key] = new ArtworkFrostState {
                Tick = data.ArtworkStamp,
                Expiry = data.ArtworkStamp + Math.Max(data.Duration + TileGlowData.PressureFadeTailTicks,
                    TileHeatManager.DefaultHeatDuration),
                Suppression = data.VisualHeatSuppression
            };
            if (!exists && artworkSliceCycle != int.MinValue && Diagnostics.ThermalRework.Debug)
                artworkSliceKeys[ArtworkSliceOf(x, y)].Add(key);
            ThermalArtworkSync.MarkFrostDirty(x, y, wall);
        }

        // The four neighbors a frosted tile's fringe reaches, each with its own mask.
        private static void RememberFrostFringe(int sourceX, int sourceY, TileGlowData source)
        {
            for (int side = 0; side < 4; side++)
            {
                int x = sourceX + (side == 0 ? -1 : side == 1 ? 1 : 0);
                int y = sourceY + (side == 2 ? -1 : side == 3 ? 1 : 0);
                if (!EligibleTile(x, y) || glowingTiles.ContainsKey((x, y))) continue;
                TileGlowData copy = source;
                copy.VisualHeatSuppression = 0f;
                RememberArtworkFrost(x, y, false, ref copy);
            }
        }

        private static void ExpireArtworkFrost(int tick)
        {
            if (tick < nextArtworkFrostCleanup) return;
            nextArtworkFrostCleanup = tick + 30;
            expiredArtworkFrost.Clear();
            foreach (var entry in artworkFrostHistory)
                if (tick > entry.Value.Expiry) expiredArtworkFrost.Add(entry.Key);
            foreach (var key in expiredArtworkFrost) artworkFrostHistory.Remove(key);
        }

        private static void ClearArtworkFrost()
        {
            artworkFrostHistory.Clear(); expiredArtworkFrost.Clear(); nextArtworkFrostCleanup = 0;
            artworkFrostSuppressionRecords.Clear();
            foreach (var list in artworkSliceKeys) list.Clear();
            artworkSliceCycle = int.MinValue;
        }

        internal static int GetArtworkFrostTick(int x, int y, bool wall)
        {
            int remembered = artworkFrostHistory.TryGetValue((x, y, wall), out ArtworkFrostState prior)
                && ThermalArtworkClock.Now <= prior.Expiry ? prior.Tick : int.MinValue;
            // Read where they are kept: the records are 150 to 180 bytes to copy.
            if (wall)
            {
                ref WallGlowState state = ref CollectionsMarshal.GetValueRefOrNullRef(wallGlows, (x, y));
                if (Unsafe.IsNullRef(ref state)) return remembered;
                return state.Glow.IsExpired((int)Main.GameUpdateCount) ? remembered : Math.Max(remembered, state.Glow.ArtworkStamp);
            }
            ref TileGlowData data = ref CollectionsMarshal.GetValueRefOrNullRef(glowingTiles, (x, y));
            if (Unsafe.IsNullRef(ref data)) return remembered;
            return data.IsExpired((int)Main.GameUpdateCount) ? remembered : Math.Max(remembered, data.ArtworkStamp);
        }

        internal static void ApplyArtworkHeat(int x, int y, float foregroundCoverage, float wallCoverage)
        {
            var key = (x, y);
            float foreground = MathHelper.Clamp(foregroundCoverage * 1.6f, 0f, 1f);
            float background = MathHelper.Clamp(wallCoverage * 1.6f, 0f, 1f);
            if (foreground > 0f && glowingTiles.TryGetValue(key, out TileGlowData data))
            {
                if (!artworkFrostHistory.ContainsKey((x, y, false))) RememberArtworkFrost(x, y, false, ref data);
                data.VisualHeatSuppression = Math.Max(data.VisualHeatSuppression, foreground);
                glowingTiles[key] = data;
            }
            if (background > 0f && wallGlows.TryGetValue(key, out WallGlowState wall))
            {
                if (!artworkFrostHistory.ContainsKey((x, y, true))) RememberArtworkFrost(x, y, true, ref wall.Glow);
                wall.Glow.VisualHeatSuppression = Math.Max(wall.Glow.VisualHeatSuppression, background);
                wallGlows[key] = wall;
            }
            RememberArtworkSuppression(x, y, false, foreground);
            RememberArtworkSuppression(x, y, true, background);
        }

        private static void RememberArtworkSuppression(int x, int y, bool wall, float value)
        {
            var key = (x, y, wall);
            if (!artworkFrostHistory.TryGetValue(key, out ArtworkFrostState state)) return;
            if (value <= state.Suppression) return;
            state.Suppression = Math.Max(state.Suppression, value);
            artworkFrostHistory[key] = state;
            ThermalArtworkSync.MarkFrostDirty(x, y, wall);
        }

        private static float FrostFringeVisibilityFromSource(int x, int y, int sourceX, int sourceY, TileGlowData source)
        {
            int visualTick = GetArtworkFrostTick(sourceX, sourceY, false);
            if (visualTick != int.MinValue)
            {
                source.ArtworkStamp = visualTick;
            }
            return FrostFringeVisibility(x, y, source);
        }

        private static float FrostFringeVisibility(int x, int y, TileGlowData source)
        {
            // Fringe owns its own mask, never mutating the neighboring source.
            source.VisualHeatSuppression = 0f;
            if (Main.netMode != NetmodeID.MultiplayerClient) RememberArtworkFrost(x, y, false, ref source);
            else if (artworkFrostHistory.TryGetValue((x, y, false), out ArtworkFrostState state)
                && state.Tick >= source.ArtworkStamp) source.VisualHeatSuppression = state.Suppression;
            return 1f - source.VisualHeatSuppression;
        }

        internal static List<FrostArtworkSnapshotEntry> CaptureArtworkFrost(Rectangle? area = null)
        {
            ExpireArtworkFrost(ThermalArtworkClock.Now);
            var result = new List<FrostArtworkSnapshotEntry>(artworkFrostHistory.Count);
            CopyArtworkFrostRecords(result, area);
            return result;
        }

        private static void CopyArtworkFrostRecords(List<FrostArtworkSnapshotEntry> result, Rectangle? area = null)
        {
            result.Clear();
            result.EnsureCapacity(artworkFrostHistory.Count);
            foreach (var entry in artworkFrostHistory)
                if ((!area.HasValue || area.Value.Contains(entry.Key.x, entry.Key.y))
                    && TryGetArtworkFrost(entry.Key.x, entry.Key.y, entry.Key.wall, out var record)) result.Add(record);
        }

        internal static bool TryGetArtworkFrost(int x, int y, bool wall, out FrostArtworkSnapshotEntry entry)
        {
            entry = default;
            if (!artworkFrostHistory.TryGetValue((x, y, wall), out ArtworkFrostState state)
                || ThermalArtworkClock.Now > state.Expiry) return false;
            entry = new FrostArtworkSnapshotEntry(x, y, wall, state.Tick, state.Expiry, state.Suppression);
            return true;
        }

        internal static void ImportArtworkFrost(IEnumerable<FrostArtworkSnapshotEntry> entries)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            ExpireArtworkFrost(ThermalArtworkClock.Now);
            foreach (var entry in entries)
            {
                var key = (entry.X, entry.Y, entry.Wall);
                // A live frost application can arrive while a snapshot is in
                // flight, before its corresponding artwork delta is received.
                if (artworkFrostHistory.TryGetValue(key, out ArtworkFrostState newer) && newer.Tick > entry.Tick) continue;
                TileGlowData logical = default;
                bool hasLogical = entry.Wall
                    ? wallGlows.TryGetValue((entry.X, entry.Y), out WallGlowState logicalWall)
                    : glowingTiles.TryGetValue((entry.X, entry.Y), out logical);
                if (entry.Wall && hasLogical) logical = wallGlows[(entry.X, entry.Y)].Glow;
                if (hasLogical && logical.ArtworkStamp > entry.Tick) continue;
                if (!artworkFrostHistory.ContainsKey(key) && artworkFrostHistory.Count >= MaximumArtworkFrostHistory) continue;
                artworkFrostHistory[key] = new ArtworkFrostState {
                    Tick = entry.Tick, Expiry = entry.Expiry, Suppression = entry.Suppression };
                RestoreArtworkSuppression(entry);
            }
        }

        private static void RestoreArtworkSuppression(FrostArtworkSnapshotEntry entry)
        {
            var key = (entry.X, entry.Y);
            if (entry.Wall)
            {
                if (!wallGlows.TryGetValue(key, out WallGlowState state) || state.Glow.ArtworkStamp != entry.Tick) return;
                state.Glow.VisualHeatSuppression = entry.Suppression;
                wallGlows[key] = state;
            }
            else if (glowingTiles.TryGetValue(key, out TileGlowData data) && data.ArtworkStamp == entry.Tick)
            {
                data.VisualHeatSuppression = entry.Suppression;
                glowingTiles[key] = data;
            }
        }

        // DEBUG: one twelfth of UpdateAuthoritativeArtworkFrost's heat and frost
        // check. Records are grouped by the coarse cell their artwork is read from,
        // so the four nodes a record blends between are always in its slice. A
        // record heat has already fully marked needs nothing more and is left out.
        internal static void UpdateAuthoritativeArtworkFrostSlice(int tick)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            int now = ThermalArtworkClock.Now;
            ExpireArtworkFrost(now);
            artworkFrostSuppressionRecords.Clear();
            if (!TileHeatManager.HasArtworkHeatSources)
            {
                TileHeatManager.ClearArtworkSuppressionCache();
                return;
            }
            int slices = TileHeatManager.ArtworkSuppressionSlices;
            int slice = (int)((uint)tick % (uint)slices);
            if (Diagnostics.ThermalRework.Debug)
            {
                int cycle = tick >= 0 ? tick / slices : (tick - slices + 1) / slices;
                if (cycle != artworkSliceCycle) SplitArtworkFrost(cycle);
                foreach (var key in artworkSliceKeys[slice])
                {
                    if (!artworkFrostHistory.TryGetValue(key, out ArtworkFrostState state)
                        || state.Suppression >= 1f || now > state.Expiry) continue;
                    artworkFrostSuppressionRecords.Add(new FrostArtworkSnapshotEntry(key.x, key.y, key.wall,
                        state.Tick, state.Expiry, state.Suppression));
                }
            }
            else foreach (var entry in artworkFrostHistory)
            {
                ArtworkFrostState state = entry.Value;
                if (state.Suppression >= 1f || now > state.Expiry) continue;
                // floor((n + 0.5) / 2 - 0.5), the coarse cell BeginArtworkSuppression reads from.
                int groupX = entry.Key.x - 1 >> 1, groupY = entry.Key.y - 1 >> 1;
                if ((int)((uint)(groupX * 7 + groupY * 13) % (uint)slices) != slice) continue;
                artworkFrostSuppressionRecords.Add(new FrostArtworkSnapshotEntry(entry.Key.x, entry.Key.y, entry.Key.wall,
                    state.Tick, state.Expiry, state.Suppression));
            }
            if (artworkFrostSuppressionRecords.Count == 0)
            {
                TileHeatManager.ClearArtworkSuppressionCache();
                return;
            }
            TileHeatManager.BeginArtworkSuppression(artworkFrostSuppressionRecords, slice);
            // DEBUG (2026-11-21): no heat here changes nothing, so it is not applied.
            bool skipCold = Diagnostics.ThermalRework.Debug;
            foreach (var entry in artworkFrostSuppressionRecords)
            {
                float value = TileHeatManager.AuthoritativeArtworkAt(entry.X, entry.Y, entry.Tick);
                if (skipCold && value <= 0f) continue;
                ApplyArtworkHeat(entry.X, entry.Y, entry.Wall ? 0f : value, entry.Wall ? value : 0f);
            }
        }

        internal static void UpdateAuthoritativeArtworkFrost()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            ExpireArtworkFrost(ThermalArtworkClock.Now);
            // DEBUG (the user, 2026-11-07): tiles and walls are remembered when frost
            // reaches them (RefreshTileGlow, RefreshWallGlow), and so is their fringe
            // (RememberFrostFringe), so this no longer walks every frosted tile and its
            // four neighbors every 12 ticks, a 12 to 15 ms tick at 15,000 frosted tiles.
            if (!Diagnostics.ThermalRework.Enabled)
            {
                foreach (var entry in glowingTiles)
                {
                    TileGlowData data = entry.Value;
                    RememberArtworkFrost(entry.Key.x, entry.Key.y, false, ref data);
                }
                foreach (var entry in wallGlows)
                {
                    TileGlowData data = entry.Value.Glow;
                    RememberArtworkFrost(entry.Key.x, entry.Key.y, true, ref data);
                }
                // Register the same one-tile fringe even when no camera sees it.
                // It keeps its own mask, separate from both source and background.
                foreach (var source in glowingTiles)
                    RememberFrostFringe(source.Key.x, source.Key.y, source.Value);
            }
            // Keep frost ownership, expiry and off-camera fringe registration
            // above even with no heat. Only the interaction work can be skipped.
            artworkFrostSuppressionRecords.Clear();
            if (!TileHeatManager.HasArtworkHeatSources)
            {
                TileHeatManager.ClearArtworkSuppressionCache();
                return;
            }

            // This private scratch list never backs a network/join snapshot.
            CopyArtworkFrostRecords(artworkFrostSuppressionRecords);
            TileHeatManager.BeginArtworkSuppression(artworkFrostSuppressionRecords);
            foreach (var entry in artworkFrostSuppressionRecords)
            {
                if (entry.Suppression >= 1f) continue;
                float value = TileHeatManager.AuthoritativeArtworkAt(entry.X, entry.Y, entry.Tick);
                ApplyArtworkHeat(entry.X, entry.Y, entry.Wall ? 0f : value, entry.Wall ? value : 0f);
            }
        }
    }
}
