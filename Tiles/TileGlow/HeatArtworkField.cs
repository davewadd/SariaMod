using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        // Broad environmental artwork tint uses a32px grid, separate from the
        // tightly clipped terrain coating and completely separate from damage.
        internal const float HeatArtworkRadius = 144f;
        internal const int HeatArtworkCellSize = 32;
        internal const int MaximumHeatArtworkCells = 4096;
        internal const int MaximumBeamArtworkSamples = 8192;
        private static Dictionary<(int x, int y), float> heatArtworkCurrent = new();
        private static Dictionary<(int x, int y), float> heatArtworkPrevious = new();
        private static readonly Dictionary<(int x, int y), float> heatArtworkSeeds = new();
        private static readonly Dictionary<(int x, int y), ArtworkExposure> heatArtworkSeedTicks = new();
        private static Dictionary<(int x, int y), ArtworkExposure> heatArtworkTicks = new();
        private static Dictionary<(int x, int y), ArtworkExposure> previousHeatArtworkTicks = new();
        private static int heatArtworkBeamSamples, heatArtworkBeams, nextHeatVisualDiagnostic;
        private static bool recordingAuthoritativeArtwork;
        private static readonly (int x, int y, float falloff)[] heatArtworkTerrainKernel = CreateHeatArtworkTerrainKernel();

        private static (int x, int y, float falloff)[] CreateHeatArtworkTerrainKernel()
        {
            var kernel = new (int x, int y, float falloff)[81];
            int index = 0;
            for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
                kernel[index++] = (dx, dy, ArtworkFalloff(MathF.Sqrt(dx * dx + dy * dy) * HeatArtworkCellSize));
            return kernel;
        }

        private static void BeginHeatArtworkSample()
        {
            ClearHeatArtworkBuildCache();
            InvalidateHeatArtworkSamples();
            (heatArtworkPrevious, heatArtworkCurrent) = (heatArtworkCurrent, heatArtworkPrevious);
            (previousHeatArtworkTicks, heatArtworkTicks) = (heatArtworkTicks, previousHeatArtworkTicks);
            heatArtworkCurrent.Clear(); heatArtworkSeeds.Clear();
            heatArtworkTicks.Clear(); heatArtworkSeedTicks.Clear();
            heatArtworkBeamSamples = heatArtworkBeams = 0;
        }

        private static void AddHeatArtworkSeed(int x, int y, float value)
        {
            var key = (x / 2, y / 2);
            ref float strength = ref CollectionsMarshal.GetValueRefOrNullRef(heatArtworkSeeds, key);
            if (Unsafe.IsNullRef(ref strength))
            {
                if (heatArtworkSeeds.Count >= MaximumHeatArtworkCells) return;
                heatArtworkSeeds.Add(key, value);
            }
            else strength = Math.Max(strength, value);
            int stamp = heatedTiles.TryGetValue((x, y), out TileHeatData data) ? data.ArtworkStamp : int.MinValue;
            ref ArtworkExposure paired = ref CollectionsMarshal.GetValueRefOrAddDefault(heatArtworkSeedTicks, key, out _);
            paired.Add(value, stamp, 0, false);
        }

        internal static float ArtworkFalloff(float distance)
        {
            float t = MathHelper.Clamp(distance / HeatArtworkRadius, 0f, 1f);
            return 1f - t * t * (3f - 2f * t);
        }

        private static void AddHeatArtworkValue(int x, int y, float value, int applicationTick)
            => AddHeatArtworkPair(x, y, value, applicationTick, 0f, 0);

        private static void AddHeatArtworkPair(int x, int y, float value, int applicationTick,
            float newestValue, int newestTick)
        {
            bool first = !(value <= 1f / 255f), newest = !(newestValue <= 1f / 255f);
            if (!first && !newest) return;
            if (heatArtworkBuildActive && TryAddHeatArtworkBuildPair(x, y, value, applicationTick,
                newestValue, newestTick, first, newest)) return;
            var key = (x, y);
            ref float strength = ref CollectionsMarshal.GetValueRefOrNullRef(heatArtworkCurrent, key);
            bool exists = !Unsafe.IsNullRef(ref strength);
            if (!exists)
            {
                if (heatArtworkCurrent.Count >= MaximumHeatArtworkCells) return;
                float initial = first ? value : newestValue;
                if (first && newest) initial = Math.Max(initial, newestValue);
                heatArtworkCurrent.Add(key, initial);
            }
            else
            {
                if (first) strength = Math.Max(strength, value);
                if (newest) strength = Math.Max(strength, newestValue);
            }
            InvalidateHeatArtworkSamples();
            // Both contributions address the same cell consecutively. Preserve
            // their comparisons and exposure dates in that order, but locate
            // each dictionary entry only once. No reference crosses a later
            // insertion into its own dictionary.
            ref ArtworkExposure paired = ref CollectionsMarshal.GetValueRefOrAddDefault(heatArtworkTicks, key, out _);
            if (first) paired.Add(value, applicationTick, 0, false);
            if (newest) paired.Add(newestValue, newestTick, 0, false);
        }

        private static void BuildHeatArtworkField(int minX, int minY, int maxX, int maxY)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkBuild);
            int left = minX / 2, top = minY / 2, right = maxX / 2, bottom = maxY / 2;
            // When the authority pass already expired the history this tick,
            // nothing added since carries an older date, so once is enough.
            if (lastAuthorityArtworkExpireTick != ThermalArtworkClock.Now)
                ExpireHeatArtworkHistory(ThermalArtworkClock.Now);
            TryBeginHeatArtworkBuildCache(left, top, right, bottom);
            try
            {
                AddLiveBeamArtwork(left, top, right, bottom);
                RestoreHeatArtworkHistory(left, top, right, bottom);
                // Aggregate terrain before splatting. One9x9kernel per32px bin is
                // cheaper than a large per-tile kernel and naturally widens walls.
                foreach (var seed in heatArtworkSeeds)
                {
                    ArtworkExposure paired = heatArtworkSeedTicks[seed.Key];
                    foreach (var sample in heatArtworkTerrainKernel)
                    {
                        int x = seed.Key.x + sample.x, y = seed.Key.y + sample.y;
                        if (x < left || x > right || y < top || y > bottom) continue;
                        AddHeatArtworkPair(x, y, paired.Strength * sample.falloff, paired.Tick,
                            paired.NewestStrength * sample.falloff, paired.NewestTick);
                    }
                }
            }
            finally { CommitHeatArtworkBuildCache(); }
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatArtworkCells, heatArtworkCurrent.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatBeamSamples, heatArtworkBeamSamples);
        }

        private static void AddLiveBeamArtwork(int left, int top, int right, int bottom)
        {
            // The gameplay beam index is server-only. Discover visuals locally,
            // once per cache refresh, with no ember update or network changes.
            // Admit beams first so dense old terrain cannot consume their space.
            for (int index = 0; index < Main.maxProjectiles; index++)
            {
                if (heatArtworkBeams >= 32 || heatArtworkBeamSamples >= MaximumBeamArtworkSamples) break;
                Projectile projectile = Main.projectile[index];
                if (projectile == null || !projectile.active || projectile.ModProjectile is not RovaBeam beam) continue;
                Vector2 start = projectile.Center, end = beam.GetBeamEndpointPosition();
                float alpha = beam.GetBeamEndpointAlpha();
                if (!float.IsFinite(start.X) || !float.IsFinite(start.Y) || !float.IsFinite(end.X) || !float.IsFinite(end.Y)
                    || !float.IsFinite(alpha) || alpha <= 0f || Vector2.DistanceSquared(start, end) < 1f) continue;
                heatArtworkBeams++;
                AddBeamArtworkSegment(start, end, Math.Clamp(alpha, 0f, 1f), left, top, right, bottom);
            }
        }

        private static void AddBeamArtworkSegment(Vector2 start, Vector2 end, float alpha, int left, int top, int right, int bottom)
        {
            int y0 = Math.Max(top, (int)Math.Floor((Math.Min(start.Y, end.Y) - HeatArtworkRadius) / HeatArtworkCellSize));
            int y1 = Math.Min(bottom, (int)Math.Ceiling((Math.Max(start.Y, end.Y) + HeatArtworkRadius) / HeatArtworkCellSize));
            Vector2 segment = end - start;
            for (int y = y0; y <= y1 && heatArtworkBeamSamples < MaximumBeamArtworkSamples; y++)
            {
                float rowY = (y + 0.5f) * HeatArtworkCellSize;
                float t0 = 0f, t1 = 1f;
                if (Math.Abs(segment.Y) > 0.001f)
                {
                    float a = (rowY - HeatArtworkRadius - start.Y) / segment.Y;
                    float b = (rowY + HeatArtworkRadius - start.Y) / segment.Y;
                    t0 = Math.Max(0f, Math.Min(a, b)); t1 = Math.Min(1f, Math.Max(a, b));
                    if (t0 > t1) continue;
                }
                else if (Math.Abs(rowY - start.Y) > HeatArtworkRadius) continue;
                // Only a short segment interval can affect this row. Avoid the
                // huge empty corners of a diagonal beam's bounding rectangle.
                float aX = start.X + segment.X * t0, bX = start.X + segment.X * t1;
                int x0 = Math.Max(left, (int)Math.Floor((Math.Min(aX, bX) - HeatArtworkRadius) / HeatArtworkCellSize));
                int x1 = Math.Min(right, (int)Math.Ceiling((Math.Max(aX, bX) + HeatArtworkRadius) / HeatArtworkCellSize));
                for (int x = x0; x <= x1 && heatArtworkBeamSamples < MaximumBeamArtworkSamples; x++)
                {
                    heatArtworkBeamSamples++;
                    Vector2 position = new Vector2((x + 0.5f) * HeatArtworkCellSize, rowY);
                    float distance = GetDistanceFromPointToSegment(position, start, end);
                    float value = ArtworkFalloff(distance) * alpha;
                    int tick = ThermalArtworkClock.Now;
                    // The camera cache can preview a live beam, but only the
                    // global authority pass records its lasting exposure.
                    if (recordingAuthoritativeArtwork) RememberHeatArtwork(x, y, value, tick);
                    else AddHeatArtworkValue(x, y, value, tick);
                }
            }
        }

        private static float ArtworkAt(Dictionary<(int x, int y), float> field, int x, int y)
            => field.TryGetValue((x, y), out float value) ? value : 0f;

        private static float InterpolateArtwork(Dictionary<(int x, int y), float> field, int tileX, int tileY)
        {
            float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
            float fx = px - x, fy = py - y;
            return MathHelper.Lerp(MathHelper.Lerp(ArtworkAt(field, x, y), ArtworkAt(field, x + 1, y), fx),
                MathHelper.Lerp(ArtworkAt(field, x, y + 1), ArtworkAt(field, x + 1, y + 1), fx), fy);
        }

        internal static float SampleHeatArtwork(int x, int y) => MathHelper.Lerp(
            InterpolateArtwork(heatArtworkPrevious, x, y), InterpolateArtwork(heatArtworkCurrent, x, y), HeatArtworkBlend);

        private static float LayerArtworkAt(Dictionary<(int x, int y), ArtworkExposure> field, int tileX, int tileY, int frostTick)
        {
            float px = (tileX + 0.5f) * 0.5f - 0.5f, py = (tileY + 0.5f) * 0.5f - 0.5f;
            int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
            return MathHelper.Lerp(MathHelper.Lerp(field.GetValueOrDefault((x, y)).After(frostTick),
                field.GetValueOrDefault((x + 1, y)).After(frostTick), px - x),
                MathHelper.Lerp(field.GetValueOrDefault((x, y + 1)).After(frostTick),
                field.GetValueOrDefault((x + 1, y + 1)).After(frostTick), px - x), py - y);
        }

        private static float SampleLayerHeatArtwork(int x, int y, bool wall)
        {
            int frostTick = TileGlowManager.GetArtworkFrostTick(x, y, wall);
            SampleHeatArtworkPair(x, y, frostTick, out float previous, out float current);
            return MathHelper.Lerp(previous, current, HeatArtworkBlend);
        }

        private static float SampleSharedWallArtwork(int x, int y)
        {
            SampleHeatArtworkViews(x, y, TileGlowManager.GetArtworkFrostTick(x, y, true), out float previous, out float current);
            return MathHelper.Lerp(previous, current, HeatArtworkBlend);
        }

        private static void TransferHeatArtwork(int minX, int minY, int maxX, int maxY)
        {
            // Four tile centers per coarse node. Decorative coverage never seeds
            // itself, creates hazards, or changes mechanical hot/cold strengths.
            foreach (var node in heatArtworkCurrent)
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int x = node.Key.x * 2 + dx, y = node.Key.y * 2 + dy;
                if (x < minX || x > maxX || y < minY || y > maxY || !CanDrawHeatAt(x, y)) continue;
                // Persistent frost suppression is server-owned. Rendering a
                // camera region must not change the world presentation history.
                Tile tile = Main.tile[x, y];
                if (!IsHeatMaterialTile(tile)) continue;
                float value = SampleCurrentLayerHeatArtwork(x, y, TileGlowManager.GetArtworkFrostTick(x, y, false));
                if (value <= 1f / 255f) continue;
                // Preserve the strong original core and give its neighbors a
                // subordinate finish through the same shared-vertex material.
                AddHeatVisualSample(x, y, value * 0.55f);
            }
        }

        private static void ClearHeatArtworkField()
        {
            ClearHeatArtworkBuildCache();
            InvalidateHeatArtworkSamples();
            heatArtworkCurrent.Clear(); heatArtworkPrevious.Clear(); heatArtworkSeeds.Clear();
            heatArtworkTicks.Clear(); previousHeatArtworkTicks.Clear(); heatArtworkSeedTicks.Clear();
            heatArtworkBeamSamples = heatArtworkBeams = nextHeatVisualDiagnostic = 0;
        }

        private static void LogHeatVisualSample(int tick)
        {
            if (tick < nextHeatVisualDiagnostic) return;
            nextHeatVisualDiagnostic = tick + 300;
            if (heatVisualCurrent.Count + heatArtworkCurrent.Count + heatHazardFogSources.Count == 0) return;
            SariaDebug.LogSilent("HeatVisuals", $"terrain={heatMaterialCells.Count}, artworkSeeds={heatArtworkSeeds.Count}, artwork={heatArtworkCurrent.Count}, retained={heatArtworkHistory.Count}, historyCapSkips={heatArtworkHistoryCapSkips}, beams={heatArtworkBeams}, beamSamples={heatArtworkBeamSamples}, hazardSources={heatHazardFogSources.Count}, surfaceNodes={heatBandCurrent.Count}, surfaceCells={heatBandCells.Count}, radialClouds=off, legacyContours=off.");
        }
    }
}
