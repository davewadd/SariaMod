using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-07): the frost picture is built over the six ticks
    // between refreshes instead of in one. At 15,000 frosted tiles the whole rebuild
    // took 21 to 24 ms on one tick in six (about 8 ms offline). Every value is taken
    // as of the cycle's first tick, so the result is the same picture the one tick
    // rebuild makes then, shown 5 ticks later:
    //  ticks 0 to 2: a third of the rows in view each (moving the frost and listing it);
    //  tick 3: the one tile fringe; tick 4: the dense index and the material frames;
    //  tick 5: the swap, then the walls and the mist, as before.
    // The picture on screen stays whole until the swap: each step trades the lists
    // being built in for its own work and trades them back out after.
    public partial class TileGlowManager
    {
        private const int FrostRowGroups = 3, FrostPublishStep = 5;
        // Past the view by what the camera crosses in the 11 ticks a picture is built and shown.
        private const int StagedFrostMargin = 192;
        private static List<FrostDrawTile> stagedTiles = new(FormerMaximumVisibleTiles);
        private static Dictionary<(int x, int y), int> stagedIndices = new(FormerMaximumVisibleTiles);
        private static List<int> stagedEdgeLights = new(MaximumEdgeLights), stagedShimmer = new(FormerMaximumVisibleTiles);
        private static List<BreathSource> stagedBreath = new();
        private static Dictionary<(int x, int y), int> stagedBreathBins = new();
        private static int[] stagedGrid = Array.Empty<int>();
        private static int stagedGridLeft, stagedGridTop, stagedGridWidth, stagedGridHeight;
        private static float stagedNearbyFrost;
        private static Rectangle stagedView;
        private static int frostStep = -1, frostCycleTick, lastFrostCycleTick = int.MinValue;
        private static int lastFrostStepTick = int.MinValue, lastFrostMaterialTick = int.MinValue;

        private static void SwapFrostStage()
        {
            (visibleTiles, stagedTiles) = (stagedTiles, visibleTiles);
            (visibleTileIndices, stagedIndices) = (stagedIndices, visibleTileIndices);
            (edgeLights, stagedEdgeLights) = (stagedEdgeLights, edgeLights);
            (shimmerTiles, stagedShimmer) = (stagedShimmer, shimmerTiles);
            (breathSources, stagedBreath) = (stagedBreath, breathSources);
            (breathBins, stagedBreathBins) = (stagedBreathBins, breathBins);
            (visibleGrid, stagedGrid) = (stagedGrid, visibleGrid);
            (visibleGridLeft, stagedGridLeft) = (stagedGridLeft, visibleGridLeft);
            (visibleGridTop, stagedGridTop) = (stagedGridTop, visibleGridTop);
            (visibleGridWidth, stagedGridWidth) = (stagedGridWidth, visibleGridWidth);
            (visibleGridHeight, stagedGridHeight) = (stagedGridHeight, visibleGridHeight);
            float nearby = NearbyFrost; NearbyFrost = stagedNearbyFrost; stagedNearbyFrost = nearby;
        }

        // Called every tick in DEBUG instead of UpdateGlowingTiles every sixth.
        private void UpdateGlowingTilesStaged(int tick)
        {
            // One step per tick, even if the hook runs twice in a tick.
            if (tick == lastFrostStepTick) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            // A first picture, or one picked up again after DEBUG was off, is built at once.
            if (lastVisualTick == int.MinValue || tick < lastFrostStepTick)
            {
                frostStep = 0;
                for (int step = 0; step <= FrostPublishStep; step++) RunFrostStep(tick);
                lastFrostStepTick = tick;
                return;
            }
            if (frostStep < 0 || tick - lastFrostStepTick != 1)
            {
                if (frostStep >= 0) ClearStagedFrost();
                frostStep = 0;
            }
            lastFrostStepTick = tick;
            RunFrostStep(tick);
        }

        private void RunFrostStep(int tick)
        {
            int step = frostStep++;
            if (step == 0)
            {
                // The fringe's history is the picture on screen.
                ExpireArtworkFrost(ThermalArtworkClock.Now);
                frostCycleTick = tick;
                SaveFringeHistory(lastFrostCycleTick, tick);
                GetViewBounds(StagedFrostMargin, out int minX, out int minY, out int maxX, out int maxY);
                stagedView = new Rectangle(minX, minY, Math.Max(0, maxX - minX + 1), Math.Max(0, maxY - minY + 1));
                ClearStagedFrost();
                lastGeometryChecks = 0; lastMaxGeometryAge = 0;
            }
            int cycle = frostCycleTick;
            SwapFrostStage();
            bool publish = step == FrostPublishStep;
            try
            {
                if (step < FrostRowGroups)
                {
                    tilesToRemove.Clear();
                    CollectFrost(cycle, stagedView, step, FrostRowGroups, cycle / VisualUpdateInterval % OffViewSlices);
                    foreach (var key in tilesToRemove) glowingTiles.Remove(key);
                    if (step == FrostRowGroups - 1) ApplyTileCapacityPressure(cycle);
                }
                else if (step == 3) CacheFringe(cycle, lastFrostCycleTick);
                else if (step == 4)
                {
                    RebuildVisibleGrid();
                    CacheMaterialFrames(lastFrostMaterialTick, cycle);
                    lastFrostMaterialTick = cycle;
                }
                else if (publish)
                {
                    int previousShown = lastVisualTick;
                    lastVisualTick = tick;
                    lastFrostCycleTick = cycle;
                    UpdateWallGlows();
                    CacheFogSources(previousShown);
                    FinishFrostRebuild(tick);
                    frostStep = -1;
                }
            }
            finally
            {
                // The built picture becomes the one on screen only at the swap.
                if (!publish) SwapFrostStage();
            }
        }

        private static void ClearStagedFrost()
        {
            stagedTiles.Clear(); stagedIndices.Clear(); stagedEdgeLights.Clear(); stagedShimmer.Clear();
            stagedBreath.Clear(); stagedBreathBins.Clear();
            stagedGridWidth = stagedGridHeight = 0;
            stagedNearbyFrost = 0f;
        }

        private static void ResetFrostStaging()
        {
            ClearStagedFrost();
            frostStep = -1;
            lastFrostCycleTick = lastFrostStepTick = lastFrostMaterialTick = int.MinValue;
        }
    }
}
