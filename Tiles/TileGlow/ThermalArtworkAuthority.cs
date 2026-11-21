using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        private static int nextArtworkAuthorityTick, nextArtworkSuppressionTick;
        internal const int MaximumArtworkSuppressionNodes = 1024;
        private static int artworkSuppressionCursor, artworkTerrainProbes;
        private static readonly Dictionary<(int x, int y), ArtworkExposure> authoritativeArtwork = new();
        private static readonly Dictionary<(int x, int y), ArtworkExposure> authoritativeArtworkSeeds = new();
        private static readonly HashSet<(int x, int y)> artworkFrostSupport = new();
        private static readonly HashSet<(int x, int y)> artworkFrostGroups = new();
        private static readonly HashSet<(int x, int y)> artworkTerrainSupport = new();

        // Beam coatings can outlive the beam and exist without damaging tiles.
        // Both sources must be empty before the frost interaction is a no-op.
        internal static bool HasArtworkHeatSources => heatArtworkHistory.Count > 0
            || (heatedTiles != null && heatedTiles.Count > 0);

        // No camera, graphics, dust or tile-drawing state is involved here. This
        // also runs on a dedicated server while every player is somewhere else.
        internal static void UpdateAuthoritativeArtwork(bool synchronize = true)
        {
            if (Main.gameMenu) return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (synchronize && Main.GameUpdateCount % 12 == 0) ThermalArtworkSync.FlushDeltas();
                return;
            }
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            int tick = ThermalArtworkClock.Now;
            if (tick >= nextArtworkAuthorityTick)
            {
                nextArtworkAuthorityTick = tick + HeatVisualRefreshTicks;
                ExpireHeatArtworkHistory(tick);
                lastAuthorityArtworkExpireTick = tick;
                heatArtworkBeamSamples = heatArtworkBeams = 0;
                for (int index = 0; index < Main.maxProjectiles; index++)
                {
                    if (heatArtworkBeams >= 32 || heatArtworkBeamSamples >= MaximumBeamArtworkSamples) break;
                    Projectile projectile = Main.projectile[index];
                    if (projectile == null || !projectile.active || projectile.ModProjectile is not RovaBeam beam || !beam.ServerAccepted) continue;
                    Vector2 start = projectile.Center, end = beam.GetBeamEndpointPosition();
                    float alpha = beam.GetBeamEndpointAlpha();
                    if (!float.IsFinite(start.X) || !float.IsFinite(start.Y) || !float.IsFinite(end.X) || !float.IsFinite(end.Y)
                        || !float.IsFinite(alpha) || alpha <= 0f || Vector2.DistanceSquared(start, end) < 1f) continue;
                    heatArtworkBeams++;
                    RecordBeamArtworkSegment(start, end, Math.Clamp(alpha, 0f, 1f), 0, 0,
                        (Main.maxTilesX - 1) / 2, (Main.maxTilesY - 1) / 2);
                }
            }
            // DEBUG (2026-11-19): where heat and frost meet, a twelfth of the frost
            // records is checked every tick instead of all of them every twelfth
            // tick, which was a 25 to 30 ms tick with fire and ice both on.
            if (Diagnostics.ThermalRework.Second)
            {
                TileGlowManager.UpdateAuthoritativeArtworkFrostSlice(tick);
                if (tick < nextArtworkSuppressionTick) return;
                nextArtworkSuppressionTick = tick + ArtworkSuppressionSlices;
                if (synchronize) ThermalArtworkSync.FlushDeltas();
                return;
            }
            if (tick < nextArtworkSuppressionTick) return;
            nextArtworkSuppressionTick = tick + 12;
            TileGlowManager.UpdateAuthoritativeArtworkFrost();
            if (synchronize) ThermalArtworkSync.FlushDeltas();
        }

        private static void RecordBeamArtworkSegment(Vector2 start, Vector2 end, float alpha, int left, int top, int right, int bottom)
        {
            bool previous = recordingAuthoritativeArtwork;
            recordingAuthoritativeArtwork = true;
            try { AddBeamArtworkSegment(start, end, alpha, left, top, right, bottom); }
            finally { recordingAuthoritativeArtwork = previous; }
        }

        internal static void ClearArtworkSuppressionCache() => ClearArtworkSuppressionCache(false);

        private static void ClearArtworkSuppressionCache(bool keepSeeds)
        {
            authoritativeArtwork.Clear(); artworkFrostSupport.Clear();
            artworkFrostGroups.Clear(); artworkTerrainSupport.Clear();
            if (!keepSeeds) { authoritativeArtworkSeeds.Clear(); artworkSeedCycle = int.MinValue; denseSeedStamp++; }
            denseArtworkReady = false;
            artworkTerrainProbes = 0;
        }

        internal const int ArtworkSuppressionSlices = 12;
        private static readonly int[] artworkSliceCursors = new int[ArtworkSuppressionSlices];

        // DEBUG (the user, 2026-11-21: "the ice effect needs to be really optimized
        // because right now it does not mix well with the other effects at all").
        // With fire and ice both on, this check cost about 2 ms every tick in the
        // 2026-11-20 recording: each twelfth of the frost records worked out the
        // heated terrain around it again, about 2,000 coarse cells a tick, though
        // the twelfths sit side by side and share most of those cells. The cells
        // are now kept for the twelve ticks of a cycle, as the one pass every
        // twelfth tick always had them, and the heat history is looked up by the
        // cells the frost needs instead of read through whole.
        private const int MaximumCycleArtworkSeeds = 32768;
        private static int artworkSeedCycle = int.MinValue;

        // Within the coarse area the cycle's frost covers (TileGlowManager sets it
        // when it splits the frost records into their twelfths), the heat at each
        // frost corner and the heated terrain are kept in arrays instead of
        // dictionaries. A twelfth reaching past that area, from frost that landed
        // during the cycle, takes the dictionary path for that tick.
        private const int MaximumDenseArtworkCells = 131072, DenseArtworkMargin = 6;
        private static Rectangle denseArtworkArea;
        private static ArtworkExposure[] denseArtwork = Array.Empty<ArtworkExposure>(), denseArtworkSeeds = Array.Empty<ArtworkExposure>();
        private static int[] denseSupportStamp = Array.Empty<int>(), denseGroupStamp = Array.Empty<int>(),
            denseTerrainStamp = Array.Empty<int>(), denseSeedStamps = Array.Empty<int>();
        private static readonly List<int> denseSupport = new(), denseGroups = new(), denseTerrain = new();
        private static int denseStamp, denseSeedStamp = 1;
        private static bool denseArtworkReady;

        // Coarse cells, inclusive; empty bounds turn the arrays off.
        internal static void SetArtworkCycleArea(int left, int top, int right, int bottom)
        {
            denseArtworkReady = false;
            denseSeedStamp++;
            long width = (long)right - left + 1 + DenseArtworkMargin * 2, height = (long)bottom - top + 1 + DenseArtworkMargin * 2;
            if (right < left || bottom < top || width * height > MaximumDenseArtworkCells) { denseArtworkArea = Rectangle.Empty; return; }
            denseArtworkArea = new Rectangle(left - DenseArtworkMargin, top - DenseArtworkMargin, (int)width, (int)height);
            int cells = (int)(width * height);
            if (denseArtwork.Length >= cells) return;
            int size = Math.Max(cells, Math.Min(MaximumDenseArtworkCells, denseArtwork.Length * 2));
            denseArtwork = new ArtworkExposure[size]; denseArtworkSeeds = new ArtworkExposure[size];
            denseSupportStamp = new int[size]; denseGroupStamp = new int[size]; denseTerrainStamp = new int[size]; denseSeedStamps = new int[size];
            denseStamp = 0; denseSeedStamp = 1;
        }

        private static ArtworkExposure DenseArtworkNode(int x, int y)
        {
            Rectangle area = denseArtworkArea;
            int column = x - area.Left, row = y - area.Top;
            if ((uint)column >= (uint)area.Width || (uint)row >= (uint)area.Height) return default;
            int index = row * area.Width + column;
            return denseSupportStamp[index] == denseStamp ? denseArtwork[index] : default;
        }

        // LayerArtworkAt over the arrays, the same arithmetic in the same order.
        private static float DenseArtworkAt(int tileX, int tileY, int frostTick)
        {
            float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
            return MathHelper.Lerp(MathHelper.Lerp(DenseArtworkNode(x, y).After(frostTick),
                DenseArtworkNode(x + 1, y).After(frostTick), px - x),
                MathHelper.Lerp(DenseArtworkNode(x, y + 1).After(frostTick),
                DenseArtworkNode(x + 1, y + 1).After(frostTick), px - x), py - y);
        }

        // BeginArtworkSuppression over the arrays. False, with nothing kept, when a
        // record's corners or terrain reach fall outside the area.
        private static bool TryBeginDenseArtworkSuppression(List<FrostArtworkSnapshotEntry> cold, int allowance, ref int cursor, int now)
        {
            Rectangle area = denseArtworkArea;
            if (area.Width == 0 || cold.Count == 0) return false;
            int width = area.Width;
            foreach (var entry in cold)
            {
                int column = (entry.X - 1 >> 1) - area.Left, row = (entry.Y - 1 >> 1) - area.Top;
                if (column < 5 || row < 5 || column + 6 > width || row + 6 > area.Height) return false;
            }
            if (++denseStamp == int.MaxValue) { Array.Clear(denseSupportStamp); Array.Clear(denseGroupStamp); Array.Clear(denseTerrainStamp); denseStamp = 1; }
            int stamp = denseStamp;
            denseSupport.Clear(); denseGroups.Clear(); denseTerrain.Clear();
            foreach (var entry in cold)
            {
                int group = ((entry.Y - 1 >> 1) - area.Top) * width + (entry.X - 1 >> 1) - area.Left;
                if (denseGroupStamp[group] != stamp) { denseGroupStamp[group] = stamp; denseGroups.Add(group); }
                AddDenseSupport(group, stamp); AddDenseSupport(group + 1, stamp);
                AddDenseSupport(group + width, stamp); AddDenseSupport(group + width + 1, stamp);
            }
            foreach (int index in denseSupport)
            {
                if (!heatArtworkHistory.TryGetValue((area.Left + index % width, area.Top + index / width), out ArtworkExposure paired)) continue;
                paired.Strength *= ArtworkHistoryFade(now - paired.Tick);
                paired.NewestStrength *= ArtworkHistoryFade(now - paired.NewestTick);
                denseArtwork[index] = paired;
            }
            denseArtworkReady = true;
            if (heatedTiles == null || heatedTiles.Count == 0) return true;
            int count = denseGroups.Count;
            cursor %= count;
            for (int i = 0; i < count; i++)
            {
                int offset = (i - cursor + count) % count;
                if (offset >= allowance) continue;
                int group = denseGroups[i];
                AddDenseTerrain(group, stamp); AddDenseTerrain(group + 1, stamp);
                AddDenseTerrain(group + width, stamp); AddDenseTerrain(group + width + 1, stamp);
            }
            foreach (int index in denseTerrain)
            {
                ArtworkExposure paired = denseArtwork[index];
                foreach (var sample in heatArtworkTerrainKernel)
                {
                    int seedIndex = index + sample.y * width + sample.x;
                    ref ArtworkExposure seed = ref denseArtworkSeeds[seedIndex];
                    if (denseSeedStamps[seedIndex] != denseSeedStamp)
                    {
                        seed = TerrainArtworkSeed(area.Left + seedIndex % width, area.Top + seedIndex / width, now);
                        denseSeedStamps[seedIndex] = denseSeedStamp;
                    }
                    paired.Add(seed.Strength * sample.falloff, seed.Tick, now, false);
                    paired.Add(seed.NewestStrength * sample.falloff, seed.NewestTick, now, false);
                }
                denseArtwork[index] = paired;
            }
            cursor = (cursor + Math.Min(count, allowance)) % count;
            return true;
        }

        private static void AddDenseSupport(int index, int stamp)
        {
            if (denseSupportStamp[index] == stamp) return;
            denseSupportStamp[index] = stamp;
            denseArtwork[index] = default;
            denseSupport.Add(index);
        }

        private static void AddDenseTerrain(int index, int stamp)
        {
            if (denseTerrainStamp[index] == stamp) return;
            denseTerrainStamp[index] = stamp;
            denseTerrain.Add(index);
        }

        // slice: -1 for every record at once, or which twelfth these records are,
        // which then gets a twelfth of the terrain allowance and its own turn order.
        internal static void BeginArtworkSuppression(IEnumerable<FrostArtworkSnapshotEntry> cold, int slice = -1)
        {
            int allowance = slice < 0 ? MaximumArtworkSuppressionNodes / 4
                : Math.Max(1, MaximumArtworkSuppressionNodes / 4 / ArtworkSuppressionSlices);
            ref int cursor = ref artworkSuppressionCursor;
            if (slice >= 0) cursor = ref artworkSliceCursors[slice];
            int now = ThermalArtworkClock.Now;
            bool cycleSeeds = slice >= 0 && Diagnostics.ThermalRework.Debug;
            int cycle = now >= 0 ? now / ArtworkSuppressionSlices : (now - ArtworkSuppressionSlices + 1) / ArtworkSuppressionSlices;
            ClearArtworkSuppressionCache(cycleSeeds && cycle == artworkSeedCycle);
            if (cycleSeeds) artworkSeedCycle = cycle;
            if (cycleSeeds && cold is List<FrostArtworkSnapshotEntry> records
                && TryBeginDenseArtworkSuppression(records, allowance, ref cursor, now)) return;
            foreach (var entry in cold)
            {
                int x = (int)MathF.Floor((entry.X + 0.5f) * 0.5f - 0.5f);
                int y = (int)MathF.Floor((entry.Y + 0.5f) * 0.5f - 0.5f);
                artworkFrostGroups.Add((x, y));
                artworkFrostSupport.Add((x, y)); artworkFrostSupport.Add((x + 1, y));
                artworkFrostSupport.Add((x, y + 1)); artworkFrostSupport.Add((x + 1, y + 1));
            }
            if (artworkFrostSupport.Count == 0) return;
            if (cycleSeeds && artworkFrostSupport.Count < heatArtworkHistory.Count)
            {
                foreach (var key in artworkFrostSupport)
                {
                    if (!heatArtworkHistory.TryGetValue(key, out ArtworkExposure paired)) continue;
                    paired.Strength *= ArtworkHistoryFade(now - paired.Tick);
                    paired.NewestStrength *= ArtworkHistoryFade(now - paired.NewestTick);
                    authoritativeArtwork[key] = paired;
                }
            }
            else foreach (var entry in heatArtworkHistory)
            {
                if (!artworkFrostSupport.Contains(entry.Key)) continue;
                ArtworkExposure paired = entry.Value;
                paired.Strength *= ArtworkHistoryFade(now - paired.Tick);
                paired.NewestStrength *= ArtworkHistoryFade(now - paired.NewestTick);
                authoritativeArtwork[entry.Key] = paired;
            }
            if (heatedTiles == null || heatedTiles.Count == 0) return;
            int seedLimit = cycleSeeds ? MaximumCycleArtworkSeeds : MaximumHeatArtworkHistory;
            int index = 0, count = artworkFrostGroups.Count;
            cursor %= count;
            // Cold support, not the uncapped gameplay heat map, bounds this
            // work. Rotate through large fields; already applied suppression
            // persists while later slices are processed.
            foreach (var group in artworkFrostGroups)
            {
                int offset = (index++ - cursor + count) % count;
                if (offset >= allowance) continue;
                // A target must see all four bilinear neighbors in one slice.
                artworkTerrainSupport.Add(group); artworkTerrainSupport.Add((group.x + 1, group.y));
                artworkTerrainSupport.Add((group.x, group.y + 1)); artworkTerrainSupport.Add((group.x + 1, group.y + 1));
            }
            foreach (var key in artworkTerrainSupport)
            {
                ArtworkExposure paired = authoritativeArtwork.GetValueOrDefault(key);
                foreach (var sample in heatArtworkTerrainKernel)
                {
                    var seedKey = (key.x + sample.x, key.y + sample.y);
                    if (!authoritativeArtworkSeeds.TryGetValue(seedKey, out ArtworkExposure seed))
                    {
                        seed = TerrainArtworkSeed(seedKey.Item1, seedKey.Item2, now);
                        if (authoritativeArtworkSeeds.Count < seedLimit) authoritativeArtworkSeeds[seedKey] = seed;
                    }
                    paired.Add(seed.Strength * sample.falloff, seed.Tick, now, false);
                    paired.Add(seed.NewestStrength * sample.falloff, seed.NewestTick, now, false);
                }
                authoritativeArtwork[key] = paired;
            }
            cursor = (cursor + Math.Min(count, allowance)) % count;
        }

        private static ArtworkExposure TerrainArtworkSeed(int coarseX, int coarseY, int now)
        {
            ArtworkExposure result = default;
            int localTick = (int)Main.GameUpdateCount;
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int x = coarseX * 2 + dx, y = coarseY * 2 + dy;
                artworkTerrainProbes++;
                if (!heatedTiles.TryGetValue((x, y), out TileHeatData data) || !InHeatVisualWorld(x, y)) continue;
                Tile tile = Main.tile[x, y];
                if (!IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile)) continue;
                float strength = GetMoltenVisualOpacity(GetHeatIntensity(data, localTick));
                if (strength <= 1f / 255f) continue;
                int depth = GetCachedBuriedDepth(x, y);
                strength *= GetSpatialVisualFade(data.NormalizedDistance) * (depth >= 2 ? 0.28f : depth == 1 ? 0.62f : 1f);
                strength *= 1f - MathF.Pow(1f - MathHelper.Lerp(0.12f, 0.07f, data.NormalizedDistance),
                    Math.Max(0, localTick - data.StartTick));
                strength *= 0.94f + MathF.Sin(now * 0.035f + x * 0.17f + y * 0.11f) * 0.06f;
                result.Add(strength, data.ArtworkStamp, now, false);
            }
            return result;
        }

        internal static float AuthoritativeArtworkAt(int x, int y, int frostTick)
            => denseArtworkReady ? DenseArtworkAt(x, y, frostTick) : LayerArtworkAt(authoritativeArtwork, x, y, frostTick);

        private static void ClearAuthoritativeArtwork()
        {
            nextArtworkAuthorityTick = nextArtworkSuppressionTick = 0;
            artworkSuppressionCursor = 0;
            Array.Clear(artworkSliceCursors, 0, artworkSliceCursors.Length);
            ClearArtworkSuppressionCache();
            recordingAuthoritativeArtwork = false;
        }
    }
}
