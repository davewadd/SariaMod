using System;
using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        internal const int MaximumActiveWalls = 6144;
        internal const int MaximumVisibleWalls = 1024;
        private static readonly Dictionary<(int x, int y), WallGlowState> wallGlows = new(MaximumActiveWalls);
        private static readonly Dictionary<(int x, int y), WallDrawSample> visibleWallGlows = new(MaximumVisibleWalls);
        private static readonly List<(int x, int y)> wallsToRemove = new(MaximumActiveWalls);
        private static int lastWallVisualTick = int.MinValue;
        private static int lastWallAdmissionCleanupTick = int.MinValue;

        private struct WallGlowState
        {
            public ushort WallType;
            public TileGlowData Glow;
            public float DrawCrest;
        }

        private struct WallDrawSample
        {
            public ushort WallType;
            public float PreviousStrength, CurrentStrength;
            public float PreviousCrest, CurrentCrest;
        }

        internal static int WallActiveCount => wallGlows.Count;
        internal static int WallVisibleCount => visibleWallGlows.Count;
        internal static bool HasRetainedWallVisuals => visibleWallGlows.Count != 0;

        internal static bool EligibleWall(int x, int y, out ushort wallType)
        {
            wallType = 0;
            if (!InWorld(x, y)) return false;
            Tile tile = Main.tile[x, y];
            wallType = tile.WallType;
            return wallType > 0 && (tile.LiquidAmount == 0 || tile.LiquidType == LiquidID.Water)
                && (!tile.HasTile || tile.IsActuated || !Main.tileSolid[tile.TileType]
                    || TileID.Sets.DrawsWalls[tile.TileType] || Main.tileSolidTop[tile.TileType] || tile.IsHalfBlock || (int)tile.Slope != 0);
        }

        internal static void ApplyWallGlowInRadius(Vector2 worldCenter, float radius, int duration)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostApply);
            if (duration <= 0 || !float.IsFinite(radius) || radius <= 0f
                || !float.IsFinite(worldCenter.X) || !float.IsFinite(worldCenter.Y)) return;
            radius = Math.Min(radius, MaximumApplicationRadius);
            ThermalSectionSync.MarkAffected(ThermalSectionSync.WorldBounds(worldCenter, worldCenter, radius));
            int minX = (int)MathHelper.Clamp((worldCenter.X - radius) / 16f, 0f, Main.maxTilesX - 1);
            int minY = (int)MathHelper.Clamp((worldCenter.Y - radius) / 16f, 0f, Main.maxTilesY - 1);
            int maxX = (int)MathHelper.Clamp((worldCenter.X + radius) / 16f + 1f, 0f, Main.maxTilesX - 1);
            int maxY = (int)MathHelper.Clamp((worldCenter.Y + radius) / 16f + 1f, 0f, Main.maxTilesY - 1);
            float radiusSquared = radius * radius;
            int tick = (int)Main.GameUpdateCount;
            for (int x = minX; x <= maxX; x++)
            for (int y = minY; y <= maxY; y++)
            {
                if (!EligibleWall(x, y, out ushort wallType)) continue;
                float distanceSquared = Vector2.DistanceSquared(worldCenter, new Vector2(x * 16f + 8f, y * 16f + 8f));
                if (distanceSquared <= radiusSquared)
                    RefreshWallGlow(x, y, wallType, tick, duration, MathF.Sqrt(distanceSquared), radius);
            }
        }

        internal static void ApplyWallGlowToTile(int x, int y, float distanceFromCenter, float maxRadius, int duration)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostApply);
            ThermalSectionSync.MarkAffected(new Rectangle(x, y, 1, 1));
            if (duration > 0 && float.IsFinite(distanceFromCenter) && float.IsFinite(maxRadius)
                && EligibleWall(x, y, out ushort wallType))
                RefreshWallGlow(x, y, wallType, (int)Main.GameUpdateCount, duration,
                    Math.Max(0f, distanceFromCenter), Math.Clamp(maxRadius, 0f, MaximumApplicationRadius));
        }

        private static void RefreshWallGlow(int x, int y, ushort wallType, int tick, int duration, float distance, float radius)
        {
            var key = (x, y);
            bool exists = wallGlows.TryGetValue(key, out WallGlowState existing);
            var refreshed = new TileGlowData(tick, duration, distance, radius);
            TileHeatManager.CoolByFrost(x, y, refreshed.GetChillStrength(tick));
            if (!exists && wallGlows.Count >= MaximumActiveWalls && lastWallAdmissionCleanupTick != tick)
            {
                lastWallAdmissionCleanupTick = tick;
                wallsToRemove.Clear();
                foreach (var entry in wallGlows)
                    if (entry.Value.Glow.IsExpired(tick) || (IsFrostSectionLoaded(entry.Key.x, entry.Key.y)
                        && (!EligibleWall(entry.Key.x, entry.Key.y, out ushort actualType)
                            || actualType != entry.Value.WallType))) wallsToRemove.Add(entry.Key);
                foreach (var removed in wallsToRemove)
                {
                    wallGlows.Remove(removed);
                    visibleWallGlows.Remove(removed);
                }
            }
            if (!exists && wallGlows.Count >= MaximumActiveWalls) return;
            float crest = 0f;
            if (exists && existing.WallType == wallType && !existing.Glow.IsExpired(tick))
            {
                refreshed.PreserveStrongerChillFrom(existing.Glow, tick);
                refreshed.RampUpStartTick = existing.Glow.RampUpStartTick;
                refreshed.RampUpDuration = existing.Glow.RampUpDuration;
                refreshed.ContinueVisualFrom(existing.Glow, tick, 0);
                refreshed.DrawState = existing.Glow.DrawState;
                refreshed.DrawTick = existing.Glow.DrawTick;
                crest = existing.DrawCrest;
            }
            else
            {
                // A replacement or expired wall starts a fresh display history,
                // including when an attack arrives between cache samples.
                visibleWallGlows.Remove(key);
            }
            RememberArtworkFrost(x, y, true, ref refreshed);
            wallGlows[key] = new WallGlowState { WallType = wallType, Glow = refreshed, DrawCrest = crest };
        }

        internal static void UpdateWallGlows()
        {
            if (Main.dedServ || Main.gameMenu) return;
            int tick = (int)Main.GameUpdateCount;
            long elapsed = (long)tick - lastWallVisualTick;
            if (lastWallVisualTick != int.MinValue && elapsed >= 0 && elapsed < VisualUpdateInterval) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostWallCache);
            int previousSampleTick = lastWallVisualTick;
            lastWallVisualTick = tick;
            visibleWallGlows.Clear();
            wallsToRemove.Clear();
            GetViewBounds(128, out int minX, out int minY, out int maxX, out int maxY);
            foreach (var entry in wallGlows)
            {
                var key = entry.Key;
                WallGlowState state = entry.Value;
                TileGlowData data = state.Glow;
                // Validate all active entries before viewport/cap filtering.
                if (data.IsExpired(tick))
                {
                    wallsToRemove.Add(key);
                    continue;
                }
                if (!IsFrostSectionLoaded(key.x, key.y)) continue;
                if (!EligibleWall(key.x, key.y, out ushort wallType) || wallType != state.WallType)
                { wallsToRemove.Add(key); continue; }
                if (key.x < minX || key.y < minY || key.x > maxX || key.y > maxY
                    || visibleWallGlows.Count >= MaximumVisibleWalls) continue;
                Vector4 current = data.AdvanceVisual(tick, 0);
                bool consecutive = previousSampleTick != int.MinValue && data.DrawTick == previousSampleTick
                    && elapsed > 0 && elapsed <= VisualUpdateInterval * 2;
                float crest = FrostWave.Crest(key.x, key.y, tick);
                visibleWallGlows.Add(key, new WallDrawSample
                {
                    WallType = wallType,
                    PreviousStrength = consecutive ? data.DrawState.W : 0f,
                    CurrentStrength = current.W,
                    PreviousCrest = consecutive ? state.DrawCrest : crest,
                    CurrentCrest = crest
                });
                // Only admitted display samples can seed the next interpolation.
                data.DrawState = current;
                data.DrawTick = tick;
                state.Glow = data;
                state.DrawCrest = crest;
                wallGlows[key] = state;
            }
            foreach (var key in wallsToRemove) wallGlows.Remove(key);
            ApplyWallCapacityPressure(tick);
            if (PerformanceProfiler.Enabled)
            {
                PerformanceProfiler.SetCounter(PerformanceCounter.FrostActiveWalls, wallGlows.Count);
                PerformanceProfiler.SetCounter(PerformanceCounter.FrostVisibleWalls, visibleWallGlows.Count);
            }
        }

        internal static bool TryGetWallFrost(int x, int y, out float opacity)
        {
            opacity = 0f;
            if (Main.dedServ || Main.gameMenu || !visibleWallGlows.TryGetValue((x, y), out WallDrawSample sample)
                || !EligibleWall(x, y, out ushort wallType) || wallType != sample.WallType
                || !wallGlows.TryGetValue((x, y), out WallGlowState state) || state.WallType != wallType
                || state.Glow.IsExpired((int)Main.GameUpdateCount)) return false;
            float blend = MathHelper.Clamp(((int)Main.GameUpdateCount - lastWallVisualTick) / (float)VisualUpdateInterval, 0f, 1f);
            float strength = MathHelper.Lerp(sample.PreviousStrength, sample.CurrentStrength, blend);
            float crest = MathHelper.Lerp(sample.PreviousCrest, sample.CurrentCrest, blend);
            opacity = IceFrostMaterial.Opacity(strength, crest) * 0.65f;
            return opacity > 1f / 255f;
        }

        internal static void ClearWallGlows()
        {
            wallGlows.Clear();
            visibleWallGlows.Clear();
            wallsToRemove.Clear();
            lastWallVisualTick = lastWallAdmissionCleanupTick = int.MinValue;
            lastWallPressureTick = int.MinValue;
            pressureWallFades = 0;
            PerformanceProfiler.SetCounter(PerformanceCounter.FrostActiveWalls, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.FrostVisibleWalls, 0);
        }
    }
}
