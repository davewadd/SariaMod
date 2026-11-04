using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-04: "it needs to run smooth even with the number
    // of tiles i had"). With 58,000 heated tiles the originals in TileHeatManager.cs
    // spent 13 ms a tick visiting every heated tile three times. Here nothing
    // visits every tile each tick:
    //  - a sweep every 15 ticks removes expired tiles and tiles whose terrain is
    //    gone, and refreshes the heat field bounds, which a new application also
    //    widens at once. Every reader of a heated tile already treats an expired
    //    one as cold, so a late removal changes nothing they see;
    //  - the lights and surface tiles are collected as the display field is
    //    walked (HeatVisualSweep.cs) and replayed from those lists;
    //  - ember and particle rolls pick random tiles at the rate the per tile
    //    rolls added up to, so large fields no longer pay for a roll per tile.
    public partial class TileHeatManager
    {
        private const int HeatSweepTicks = 15;
        private static (int x, int y)[] heatSweepKeys = Array.Empty<(int x, int y)>();
        private static int heatSweepKeyCount;
        private static int lastHeatSweepTick = int.MinValue;

        private static void UpdateHeatedTilesFast()
        {
            if (heatedTiles == null)
            {
                PerformanceProfiler.SetCounter(PerformanceCounter.HeatedTiles, 0);
                return;
            }
            int tick = (int)Main.GameUpdateCount;
            if (lastHeatSweepTick == int.MinValue || tick < lastHeatSweepTick || tick - lastHeatSweepTick >= HeatSweepTicks)
                SweepHeatedTiles(tick);
            if (!Main.dedServ)
            {
                ReplayHeatLights(tick);
                SampleHeatSurfaceParticles();
            }
            RollFallingTileEmbers(tick);
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatedTiles, heatedTiles.Count);
        }

        private static void SweepHeatedTiles(int tick)
        {
            lastHeatSweepTick = tick;
            tilesToRemove.Clear();
            bool bounds = Main.netMode != NetmodeID.MultiplayerClient && heatFieldOwnerNeeded != null
                && heatFieldBoundsByOwner != null && heatFieldDamageByOwner != null;
            if (bounds)
            {
                Array.Clear(heatFieldOwnerNeeded, 0, heatFieldOwnerNeeded.Length);
                Array.Clear(heatFieldBoundsByOwner, 0, heatFieldBoundsByOwner.Length);
                Array.Clear(heatFieldDamageByOwner, 0, heatFieldDamageByOwner.Length);
            }
            if (heatSweepKeys.Length < heatedTiles.Count)
                heatSweepKeys = new (int x, int y)[Math.Max(1024, heatedTiles.Count * 2)];
            int keys = 0;
            foreach (var kvp in heatedTiles)
            {
                TileHeatData data = kvp.Value;
                if (data.IsExpired(tick))
                {
                    tilesToRemove.Add(kvp.Key);
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatedTileExpirations);
                    continue;
                }
                int x = kvp.Key.x, y = kvp.Key.y;
                if (x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
                {
                    tilesToRemove.Add(kvp.Key);
                    continue;
                }
                // A join snapshot can arrive before distant vanilla terrain.
                // Keep its lifetime ticking, but do not treat unloaded air as a removed tile.
                if (!IsHeatSectionLoaded(x, y)) continue;
                Tile tile = Main.tile[x, y];
                if (!IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile))
                {
                    tilesToRemove.Add(kvp.Key);
                    continue;
                }
                heatSweepKeys[keys++] = kvp.Key;
                if (bounds && data.Damage > 0 && data.Owner >= 0 && data.Owner < heatFieldOwnerNeeded.Length
                    && Main.player[data.Owner].active && GetHeatIntensity(data, tick) >= HeatDamageIntensityThreshold)
                    WidenHeatFieldBounds(data.Owner, x, y, tile, data.Damage);
            }
            heatSweepKeyCount = keys;
            foreach (var key in tilesToRemove) heatedTiles.Remove(key);
        }

        private static void WidenHeatFieldBounds(int owner, int x, int y, Tile tile, int damage)
        {
            if (!TryGetTileGeometryBounds(tile, out Rectangle local)) return;
            Rectangle tileBounds = new Rectangle(
                x * 16 + local.Left - HeatCollisionOverhangPixels,
                y * 16 + local.Top - HeatCollisionOverhangPixels,
                local.Width + HeatCollisionOverhangPixels * 2,
                local.Height + HeatCollisionOverhangPixels * 2);
            heatFieldBoundsByOwner[owner] = heatFieldOwnerNeeded[owner]
                ? Rectangle.Union(heatFieldBoundsByOwner[owner], tileBounds) : tileBounds;
            heatFieldDamageByOwner[owner] = Math.Max(heatFieldDamageByOwner[owner], Math.Max(1, damage / 5));
            heatFieldOwnerNeeded[owner] = true;
        }

        // A new application reaches the heat field at once, as it did when the
        // bounds were rebuilt every tick. The next sweep shrinks them again.
        private static void NoteHeatFieldApplication(int x, int y, in TileHeatData incoming, int tick)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || heatFieldOwnerNeeded == null
                || incoming.Damage <= 0 || incoming.Owner < 0 || incoming.Owner >= heatFieldOwnerNeeded.Length
                || x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY
                || !Main.player[incoming.Owner].active
                || GetHeatIntensity(incoming, tick) < HeatDamageIntensityThreshold) return;
            WidenHeatFieldBounds(incoming.Owner, x, y, Main.tile[x, y], incoming.Damage);
        }

        // The lighting engine merges these lights by maximum once per four frames,
        // so every second tick reaches it as often as every tick did. The older
        // Retro and Trippy modes read them each frame.
        private static void ReplayHeatLights(int tick)
        {
            if (Lighting.NotRetro && (tick & 1) != 0) return;
            foreach (List<HeatLightEntry> group in heatLightGroups)
                foreach (HeatLightEntry light in CollectionsMarshal.AsSpan(group))
                    Lighting.AddLight(light.Position, light.Color);
        }

        // One sixteenth of the surface tiles a tick, sixteen times as likely, so
        // the same smolder at the same per tick limit.
        private static void SampleHeatSurfaceParticles()
        {
            int count = 0;
            foreach (List<HeatSurfaceEntry> group in heatSurfaceGroups) count += group.Count;
            if (count == 0) return;
            int samples = Math.Max(1, count / 16);
            float chanceScale = count / (float)samples;
            for (int i = 0; i < samples && heatParticlesSpawnedThisTick < MaxHeatParticlesPerTick; i++)
            {
                int pick = Main.rand.Next(count), from = 0;
                while (pick >= heatSurfaceGroups[from].Count) pick -= heatSurfaceGroups[from++].Count;
                HeatSurfaceEntry entry = heatSurfaceGroups[from][pick];
                if (!IsHeatTileOnScreen(new Vector2(entry.X * 16f, entry.Y * 16f) - Main.screenPosition, 192f)) continue;
                SpawnHeatSurfaceParticles(entry.X, entry.Y, entry.Intensity, entry.NormalizedDistance, entry.HeatColor, chanceScale);
            }
        }

        // Each tile rolled 0.45% times its intensity per tick. The same number of
        // successes per tick over the whole field, found by picking tiles at random.
        private static void RollFallingTileEmbers(int tick)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || heatSweepKeyCount == 0 || tileEmberCountsByOwner == null
                || tick - lastFallingEmberSpawnTick < FallingEmberSpawnIntervalTicks) return;
            float expected = heatSweepKeyCount * 0.0045f;
            int trials = (int)expected;
            if (Main.rand.NextFloat() < expected - trials) trials++;
            for (int i = 0; i < trials; i++)
            {
                (int x, int y) key = heatSweepKeys[Main.rand.Next(heatSweepKeyCount)];
                if (!heatedTiles.TryGetValue(key, out TileHeatData data)) continue;
                float intensity = GetHeatIntensity(data, tick);
                if (intensity <= 0.5f || data.Owner < 0 || data.Owner >= Main.maxPlayers || !Main.player[data.Owner].active
                    || tileEmberCountsByOwner[data.Owner] >= 12 || Main.rand.NextFloat() >= intensity
                    || !HasAirBelow(key.x, key.y) || !SpawnFallingTileEmber(key.x, key.y, data)) continue;
                lastFallingEmberSpawnTick = tick;
                return;
            }
        }
    }
}
