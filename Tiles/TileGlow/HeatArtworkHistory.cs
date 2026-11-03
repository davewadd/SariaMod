using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        internal const int MaximumHeatArtworkHistory = 8192;
        private struct ArtworkExposure
        {
            internal int Tick;
            internal float Strength;
            internal int NewestTick;
            internal float NewestStrength;

            // Keep the strongest and newest contributions paired with their own
            // dates. Discarding a third weaker sample is a bounded approximation;
            // assigning old strength a new attack date would be incorrect.
            internal void Add(float value, int tick, int now, bool decay)
            {
                if (Strength <= 0f || value >= Strength * (decay ? ArtworkHistoryFade(now - Tick) : 1f))
                { Strength = value; Tick = tick; }
                if (NewestStrength <= 0f || tick > NewestTick)
                { NewestStrength = value; NewestTick = tick; }
                else if (tick == NewestTick) NewestStrength = Math.Max(NewestStrength, value);
            }

            internal float After(int frostTick) => Math.Max(
                frostTick == int.MinValue || Tick > frostTick ? Strength : 0f,
                frostTick == int.MinValue || NewestTick > frostTick ? NewestStrength : 0f);
        }
        private static readonly Dictionary<(int x, int y), ArtworkExposure> heatArtworkHistory = new();
        private static readonly List<(int x, int y)> expiredHeatArtwork = new();
        private static int heatArtworkHistoryCapSkips;

        internal static float ArtworkHistoryFade(int age)
        {
            float tail = MathHelper.Clamp((age - DefaultHeatDuration * 0.75f) / (DefaultHeatDuration * 0.25f), 0f, 1f);
            return 1f - tail * tail * (3f - 2f * tail);
        }

        private static void RememberHeatArtwork(int x, int y, float value, int tick)
        {
            if (value <= 1f / 255f) return;
            var key = (x, y);
            if (!heatArtworkHistory.TryGetValue(key, out ArtworkExposure old) && heatArtworkHistory.Count >= MaximumHeatArtworkHistory)
            { heatArtworkHistoryCapSkips++; return; }
            old.Add(value, tick, tick, true);
            heatArtworkHistory[key] = old;
            ThermalArtworkSync.MarkHeatDirty(x, y);
        }

        private static void ExpireHeatArtworkHistory(int tick)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            expiredHeatArtwork.Clear();
            foreach (var entry in heatArtworkHistory)
                if (tick - Math.Max(entry.Value.Tick, entry.Value.NewestTick) >= DefaultHeatDuration) expiredHeatArtwork.Add(entry.Key);
            foreach (var key in expiredHeatArtwork) heatArtworkHistory.Remove(key);
        }

        private static void RestoreHeatArtworkHistory(int left, int top, int right, int bottom)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            int tick = ThermalArtworkClock.Now;
            foreach (var entry in heatArtworkHistory)
            {
                if (entry.Key.x < left || entry.Key.x > right || entry.Key.y < top || entry.Key.y > bottom) continue;
                AddHeatArtworkPair(entry.Key.x, entry.Key.y,
                    entry.Value.Strength * ArtworkHistoryFade(tick - entry.Value.Tick), entry.Value.Tick,
                    entry.Value.NewestStrength * ArtworkHistoryFade(tick - entry.Value.NewestTick), entry.Value.NewestTick);
            }
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatArtworkPersistentCells, heatArtworkHistory.Count);
        }

        // The tick of the authority's last expiry (ThermalArtworkAuthority), so
        // the display rebuild can skip a second pass in the same tick with DEBUG.
        private static int lastAuthorityArtworkExpireTick = int.MinValue;

        private static void ClearHeatArtworkHistory()
        {
            heatArtworkHistory.Clear(); expiredHeatArtwork.Clear(); heatArtworkHistoryCapSkips = 0;
            lastAuthorityArtworkExpireTick = int.MinValue;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatArtworkPersistentCells, 0);
        }

        internal static List<HeatArtworkSnapshotEntry> CaptureArtworkHistory(Rectangle? area = null)
        {
            ExpireHeatArtworkHistory(ThermalArtworkClock.Now);
            var result = new List<HeatArtworkSnapshotEntry>(heatArtworkHistory.Count);
            foreach (var entry in heatArtworkHistory)
            {
                // Include interpolation support on either side of a section.
                if (area.HasValue && !new Rectangle(area.Value.X - 32, area.Value.Y - 32,
                    area.Value.Width + 64, area.Value.Height + 64).Contains(entry.Key.x * 2, entry.Key.y * 2)) continue;
                if (TryGetArtworkHistory(entry.Key.x, entry.Key.y, out var record)) result.Add(record);
            }
            return result;
        }

        internal static bool TryGetArtworkHistory(int x, int y, out HeatArtworkSnapshotEntry entry)
        {
            entry = default;
            if (!heatArtworkHistory.TryGetValue((x, y), out ArtworkExposure state)
                || ThermalArtworkClock.Now - Math.Max(state.Tick, state.NewestTick) >= DefaultHeatDuration) return false;
            entry = new HeatArtworkSnapshotEntry(x, y, state.Tick, state.Strength, state.NewestTick, state.NewestStrength);
            return true;
        }

        internal static void ImportArtworkHistory(IEnumerable<HeatArtworkSnapshotEntry> entries)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            ExpireHeatArtworkHistory(ThermalArtworkClock.Now);
            foreach (var entry in entries)
            {
                var key = (entry.X, entry.Y);
                if (!heatArtworkHistory.ContainsKey(key) && heatArtworkHistory.Count >= MaximumHeatArtworkHistory) continue;
                heatArtworkHistory[key] = new ArtworkExposure { Tick = entry.Tick, Strength = entry.Strength,
                    NewestTick = entry.NewestTick, NewestStrength = entry.NewestStrength };
            }
            // Rebuild on the next draw-cache update, without touching mechanics.
            heatVisualTick = int.MinValue;
        }
    }
}
