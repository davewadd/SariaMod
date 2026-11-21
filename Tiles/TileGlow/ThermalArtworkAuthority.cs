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

        internal static void ClearArtworkSuppressionCache()
        {
            authoritativeArtwork.Clear(); authoritativeArtworkSeeds.Clear(); artworkFrostSupport.Clear();
            artworkFrostGroups.Clear(); artworkTerrainSupport.Clear();
            artworkTerrainProbes = 0;
        }

        internal const int ArtworkSuppressionSlices = 12;
        private static readonly int[] artworkSliceCursors = new int[ArtworkSuppressionSlices];

        // slice: -1 for every record at once, or which twelfth these records are,
        // which then gets a twelfth of the terrain allowance and its own turn order.
        internal static void BeginArtworkSuppression(IEnumerable<FrostArtworkSnapshotEntry> cold, int slice = -1)
        {
            int allowance = slice < 0 ? MaximumArtworkSuppressionNodes / 4
                : Math.Max(1, MaximumArtworkSuppressionNodes / 4 / ArtworkSuppressionSlices);
            ref int cursor = ref artworkSuppressionCursor;
            if (slice >= 0) cursor = ref artworkSliceCursors[slice];
            ClearArtworkSuppressionCache();
            foreach (var entry in cold)
            {
                int x = (int)MathF.Floor((entry.X + 0.5f) * 0.5f - 0.5f);
                int y = (int)MathF.Floor((entry.Y + 0.5f) * 0.5f - 0.5f);
                artworkFrostGroups.Add((x, y));
                artworkFrostSupport.Add((x, y)); artworkFrostSupport.Add((x + 1, y));
                artworkFrostSupport.Add((x, y + 1)); artworkFrostSupport.Add((x + 1, y + 1));
            }
            if (artworkFrostSupport.Count == 0) return;
            int now = ThermalArtworkClock.Now;
            foreach (var entry in heatArtworkHistory)
            {
                if (!artworkFrostSupport.Contains(entry.Key)) continue;
                ArtworkExposure paired = entry.Value;
                paired.Strength *= ArtworkHistoryFade(now - paired.Tick);
                paired.NewestStrength *= ArtworkHistoryFade(now - paired.NewestTick);
                authoritativeArtwork[entry.Key] = paired;
            }
            if (heatedTiles == null || heatedTiles.Count == 0) return;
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
                        if (authoritativeArtworkSeeds.Count < MaximumHeatArtworkHistory) authoritativeArtworkSeeds[seedKey] = seed;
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
            => LayerArtworkAt(authoritativeArtwork, x, y, frostTick);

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
