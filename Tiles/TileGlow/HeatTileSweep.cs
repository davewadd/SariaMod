using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using SariaMod.Tiles.TerrainRedraw;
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
            // DEBUG (2026-12-22): fire from eight players at once, up to 360,000 heated tiles,
            // took the server 19 to 22 ms on each sweep, more than its whole tick.
            if (ThermalRework.Debug && SharedLoop.Shares(heatedTiles.Count, SharedSweepFrom))
            {
                SweepHeatedTilesShared(tick, bounds);
                return;
            }
            int keys = 0, expired = 0;
            foreach (var kvp in heatedTiles)
            {
                switch (CheckHeatedTile(kvp.Key, kvp.Value, tick))
                {
                    case HeatedTileState.Expired: expired++; tilesToRemove.Add(kvp.Key); break;
                    case HeatedTileState.Gone: tilesToRemove.Add(kvp.Key); break;
                    case HeatedTileState.Heated:
                        heatSweepKeys[keys++] = kvp.Key;
                        if (bounds && WidensHeatField(kvp.Value, tick))
                            WidenHeatFieldBounds(kvp.Value.Owner, kvp.Key.x, kvp.Key.y, Main.tile[kvp.Key.x, kvp.Key.y], kvp.Value.Damage);
                        break;
                }
            }
            heatSweepKeyCount = keys;
            foreach (var key in tilesToRemove) heatedTiles.Remove(key);
            PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatedTileExpirations, expired);
        }

        private enum HeatedTileState { Heated, NotLoaded, Expired, Gone }

        private static HeatedTileState CheckHeatedTile((int x, int y) key, in TileHeatData data, int tick)
        {
            if (data.IsExpired(tick)) return HeatedTileState.Expired;
            if (key.x < 0 || key.x >= Main.maxTilesX || key.y < 0 || key.y >= Main.maxTilesY) return HeatedTileState.Gone;
            // A join snapshot can arrive before distant vanilla terrain.
            // Keep its lifetime ticking, but do not treat unloaded air as a removed tile.
            if (!IsHeatSectionLoaded(key.x, key.y)) return HeatedTileState.NotLoaded;
            Tile tile = Main.tile[key.x, key.y];
            return IsHeatSurfaceTile(tile) || IsDoorHeatSurfaceTile(tile) ? HeatedTileState.Heated : HeatedTileState.Gone;
        }

        private static bool WidensHeatField(in TileHeatData data, int tick)
            => data.Damage > 0 && data.Owner >= 0 && data.Owner < heatFieldOwnerNeeded.Length
                && Main.player[data.Owner].active && GetHeatIntensity(data, tick) >= HeatDamageIntensityThreshold;

        // From this many tiles a sweep is shared between the processor's cores.
        private const int SharedSweepFrom = 8192;

        // One part of a shared sweep: what it found, put together once all are done.
        private sealed class HeatSweepShare
        {
            internal int First, Kept, Expired;
            internal readonly List<(int x, int y)> Gone = new();
            internal bool[] Needed = Array.Empty<bool>();
            internal Rectangle[] Bounds = Array.Empty<Rectangle>();
            internal int[] Damage = Array.Empty<int>();

            internal void Begin(int first, int owners)
            {
                First = first; Kept = Expired = 0; Gone.Clear();
                if (Needed.Length != owners) { Needed = new bool[owners]; Bounds = new Rectangle[owners]; Damage = new int[owners]; }
                else { Array.Clear(Needed); Array.Clear(Bounds); Array.Clear(Damage); }
            }
        }

        private static HeatSweepShare[] heatSweepShares = Array.Empty<HeatSweepShare>();
        private static int heatSweepShareCount;

        private static void SweepHeatedTilesShared(int tick, bool bounds)
        {
            int count = heatedTiles.Count;
            heatedTiles.Keys.CopyTo(heatSweepKeys, 0);
            if (heatSweepShares.Length < SharedLoop.MostParts)
            {
                heatSweepShares = new HeatSweepShare[SharedLoop.MostParts];
                for (int i = 0; i < heatSweepShares.Length; i++) heatSweepShares[i] = new HeatSweepShare();
            }
            heatSweepShareCount = 0;
            SharedLoop.Run(count, SharedSweepFrom, (first, end) =>
                SweepShare(heatSweepShares[Interlocked.Increment(ref heatSweepShareCount) - 1], first, end, tick, bounds));
            Array.Sort(heatSweepShares, 0, heatSweepShareCount, Comparer<HeatSweepShare>.Create((a, b) => a.First.CompareTo(b.First)));
            int keys = 0;
            foreach (HeatSweepShare share in heatSweepShares.AsSpan(0, heatSweepShareCount))
            {
                Array.Copy(heatSweepKeys, share.First, heatSweepKeys, keys, share.Kept);
                keys += share.Kept;
                foreach (var key in share.Gone) heatedTiles.Remove(key);
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatedTileExpirations, share.Expired);
                for (int owner = 0; owner < share.Needed.Length; owner++)
                {
                    if (!share.Needed[owner]) continue;
                    heatFieldBoundsByOwner[owner] = heatFieldOwnerNeeded[owner]
                        ? Rectangle.Union(heatFieldBoundsByOwner[owner], share.Bounds[owner]) : share.Bounds[owner];
                    heatFieldDamageByOwner[owner] = Math.Max(heatFieldDamageByOwner[owner], share.Damage[owner]);
                    heatFieldOwnerNeeded[owner] = true;
                }
            }
            heatSweepKeyCount = keys;
        }

        private static void SweepShare(HeatSweepShare share, int first, int last, int tick, bool bounds)
        {
            share.Begin(first, bounds ? heatFieldOwnerNeeded.Length : 0);
            for (int i = first; i < last; i++)
            {
                (int x, int y) key = heatSweepKeys[i];
                ref TileHeatData data = ref CollectionsMarshal.GetValueRefOrNullRef(heatedTiles, key);
                HeatedTileState state = CheckHeatedTile(key, data, tick);
                if (state == HeatedTileState.Expired) share.Expired++;
                if (state is HeatedTileState.Expired or HeatedTileState.Gone) { share.Gone.Add(key); continue; }
                if (state == HeatedTileState.NotLoaded) continue;
                heatSweepKeys[first + share.Kept++] = key;
                if (bounds && WidensHeatField(data, tick))
                    WidenBounds(share.Needed, share.Bounds, share.Damage, data.Owner, key.x, key.y, Main.tile[key.x, key.y], data.Damage);
            }
        }

        private static void WidenHeatFieldBounds(int owner, int x, int y, Tile tile, int damage)
            => WidenBounds(heatFieldOwnerNeeded, heatFieldBoundsByOwner, heatFieldDamageByOwner, owner, x, y, tile, damage);

        private static void WidenBounds(bool[] needed, Rectangle[] boundsByOwner, int[] damageByOwner, int owner, int x, int y, Tile tile, int damage)
        {
            if (!TryGetTileGeometryBounds(tile, out Rectangle local)) return;
            Rectangle tileBounds = new Rectangle(
                x * 16 + local.Left - HeatCollisionOverhangPixels,
                y * 16 + local.Top - HeatCollisionOverhangPixels,
                local.Width + HeatCollisionOverhangPixels * 2,
                local.Height + HeatCollisionOverhangPixels * 2);
            boundsByOwner[owner] = needed[owner] ? Rectangle.Union(boundsByOwner[owner], tileBounds) : tileBounds;
            damageByOwner[owner] = Math.Max(damageByOwner[owner], Math.Max(1, damage / 5));
            needed[owner] = true;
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
