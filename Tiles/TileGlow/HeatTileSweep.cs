using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-04): the heated tile passes with the same tiles,
    // values and removals as the originals in TileHeatManager.cs, minus the
    // work that cost the most with tens of thousands of heated tiles.
    //  - UpdateHeatedTiles read every heated tile's terrain every tick. Now a
    //    tile off screen keeps expiring on time, but the check that its terrain
    //    still exists runs on its sweep turn, once every HeatSweepTicks. The
    //    ember roll comes before the air check, so the tile below is read only
    //    for the few tiles whose roll passed (the same chance per tile per tick).
    //  - UpdateVisualHeatStates read, changed and wrote back every state and
    //    then looked every state up again to find the fading ones. Now the
    //    states are advanced in place and a tick stamp marks the live ones.
    // Off, the original passes run.
    public partial class TileHeatManager
    {
        private const int HeatSweepTicks = 15;

        private static void UpdateHeatedTilesFast()
        {
            int currentTick = (int)Main.GameUpdateCount;
            bool allowVisuals = !Main.dedServ;
            int sweep = currentTick % HeatSweepTicks;
            tilesToRemove.Clear();

            foreach (var kvp in heatedTiles)
            {
                var data = kvp.Value;
                if (data.IsExpired(currentTick))
                {
                    tilesToRemove.Add(kvp.Key);
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatedTileExpirations);
                    continue;
                }

                int x = kvp.Key.x;
                int y = kvp.Key.y;
                if (x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
                {
                    tilesToRemove.Add(kvp.Key);
                    continue;
                }

                Vector2 screenPos = new Vector2(x * 16f, y * 16f) - Main.screenPosition;
                bool onScreen = IsHeatTileOnScreen(screenPos, 192f);
                if (onScreen || (x + y) % HeatSweepTicks == sweep)
                {
                    // A join snapshot can arrive before distant vanilla terrain.
                    // Keep its lifetime ticking, but do not treat unloaded air as a removed tile.
                    if (!IsHeatSectionLoaded(x, y)) continue;
                    Tile tile = Main.tile[x, y];
                    if (!IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile))
                    {
                        tilesToRemove.Add(kvp.Key);
                        continue;
                    }
                }

                float intensity = GetHeatIntensity(data, currentTick);
                if (allowVisuals && onScreen)
                {
                    float progress = data.GetProgress(currentTick);
                    float normalizedDist = data.NormalizedDistance;
                    int buriedDepth = GetCachedBuriedDepth(x, y);
                    Color heatColor;
                    float lightMultiplier;

                    if (buriedDepth >= 2)
                    {
                        heatColor = DarkRed;
                        lightMultiplier = 0.3f;
                    }
                    else if (buriedDepth == 1)
                    {
                        Color normalColor = GetHeatColor(progress, normalizedDist);
                        heatColor = Color.Lerp(normalColor, DarkRed, 0.6f);
                        lightMultiplier = 0.8f;
                    }
                    else
                    {
                        heatColor = GetHeatColor(progress, normalizedDist);
                        lightMultiplier = 1f;
                    }

                    float moltenLightAmount = GetMoltenVisualStrength(intensity);
                    Color emittedLightColor = Color.Lerp(MoltenBodyRed, LavaRed, moltenLightAmount);
                    if (buriedDepth == 0)
                        lightMultiplier = MathHelper.Lerp(0.8f, 1.65f, moltenLightAmount);

                    Vector3 lightColor = emittedLightColor.ToVector3() * intensity * lightMultiplier;
                    Lighting.AddLight(new Vector2(x * 16f + 8f, y * 16f + 8f), lightColor);

                    if (buriedDepth == 0 && intensity > 0.3f)
                        SpawnHeatSurfaceParticles(x, y, intensity, normalizedDist, heatColor);
                }

                // The heated-surface ember source, capped independently from the
                // RovaCenter overheat release. The roll precedes the air check.
                if (Main.netMode != NetmodeID.MultiplayerClient
                    && intensity > 0.5f
                    && data.Owner >= 0
                    && data.Owner < Main.maxPlayers
                    && Main.player[data.Owner].active
                    && currentTick - lastFallingEmberSpawnTick >= FallingEmberSpawnIntervalTicks
                    && tileEmberCountsByOwner != null
                    && tileEmberCountsByOwner[data.Owner] < 12
                    && Main.rand.NextFloat() < 0.0045f * intensity
                    && HasAirBelow(x, y)
                    && SpawnFallingTileEmber(x, y, data))
                {
                    lastFallingEmberSpawnTick = currentTick;
                }
            }

            foreach (var key in tilesToRemove)
                heatedTiles.Remove(key);

            PerformanceProfiler.SetCounter(PerformanceCounter.HeatedTiles, heatedTiles.Count);
        }

        private static void UpdateVisualHeatStatesFast()
        {
            if (Main.dedServ || visualHeatStates == null || visualStatesToRemove == null)
                return;

            int currentTick = (int)Main.GameUpdateCount;
            visualStatesToRemove.Clear();

            if (heatedTiles != null)
            {
                foreach (var kvp in heatedTiles)
                {
                    if (!IsHeatSectionLoaded(kvp.Key.x, kvp.Key.y))
                    {
                        // Left as it is, and not fading, like the original.
                        ref VisualHeatState kept = ref CollectionsMarshal.GetValueRefOrNullRef(visualHeatStates, kvp.Key);
                        if (!Unsafe.IsNullRef(ref kept)) kept.Tick = currentTick;
                        continue;
                    }
                    float targetIntensity = GetHeatIntensity(kvp.Value, currentTick);
                    ref VisualHeatState state = ref CollectionsMarshal.GetValueRefOrAddDefault(visualHeatStates, kvp.Key, out bool hadVisualState);
                    if (!hadVisualState)
                    {
                        state = new VisualHeatState(0f, kvp.Value.NormalizedDistance, 0f);
                        TrackOptimizedVisualHeatTile(kvp.Key.x, kvp.Key.y);
                    }

                    float rate = targetIntensity > state.Intensity
                        ? hadVisualState && targetIntensity >= HeatDamageIntensityThreshold
                            ? VisualHeatReheatRiseRate
                            : VisualHeatRiseRate
                        : VisualHeatFallRate;
                    state.Intensity = MathHelper.Lerp(state.Intensity, targetIntensity, rate);
                    float targetDistance = kvp.Value.NormalizedDistance;
                    state.NormalizedDistance = targetDistance < state.NormalizedDistance
                        ? targetDistance
                        : MathHelper.Lerp(state.NormalizedDistance, targetDistance, VisualHeatFallRate);

                    float revealTarget = targetIntensity > MoltenVisualThreshold ? 1f : 0f;
                    float revealRate = revealTarget > state.Reveal
                        ? MathHelper.Lerp(0.12f, 0.07f, kvp.Value.NormalizedDistance)
                        : 0.045f;
                    state.Reveal = MathHelper.Lerp(state.Reveal, revealTarget, revealRate);
                    state.Tick = currentTick;
                }
            }

            // Changing a value through its reference leaves the enumeration valid.
            foreach (var kvp in visualHeatStates)
            {
                if (kvp.Value.Tick == currentTick) continue;
                ref VisualHeatState state = ref CollectionsMarshal.GetValueRefOrNullRef(visualHeatStates, kvp.Key);
                state.Intensity = MathHelper.Lerp(state.Intensity, 0f, VisualHeatFallRate);
                state.Reveal = MathHelper.Lerp(state.Reveal, 0f, 0.045f);
                if (state.Intensity <= VisualHeatRemovalThreshold)
                    visualStatesToRemove.Add(kvp.Key);
            }

            for (int i = 0; i < visualStatesToRemove.Count; i++)
            {
                (int x, int y) key = visualStatesToRemove[i];
                if (visualHeatStates.Remove(key))
                {
                    UntrackOptimizedVisualHeatTile(key.x, key.y);
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.VisualHeatRemovals);
                }
            }
        }
    }
}
