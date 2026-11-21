using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
                frostStepWaits = 0;
            }
            lastFrostStepTick = tick;
            // DEBUG (the user, 2026-11-21: "identify where these extra hikes are coming
            // from"): the fringe, the material frames and the swap with the walls and the
            // mist, the three heaviest steps, wait up to two ticks for an update whose
            // draw redraws neither Terraria's tiles nor its walls (TerrariaRedrawRhythm).
            // The row steps never wait. In steady play a picture then takes 8 ticks, and
            // the blend spans what the last one took (VisualFrameBlend).
            if (Diagnostics.ThermalRework.Debug && frostStep >= FrostRowGroups && frostStepWaits < MaximumFrostStepWaits
                && TerrariaRedrawRhythm.NextDrawIsBusy)
            {
                frostStepWaits++;
                return;
            }
            frostStepWaits = 0;
            RunFrostStep(tick);
        }

        private const int MaximumFrostStepWaits = 2;
        private static int frostStepWaits;
        // Ticks the blend between the last two pictures spans: 6, or with DEBUG what the
        // last picture took, up to every heavy step waiting twice.
        private static int frostBlendSpan = VisualUpdateInterval;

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
                    if (Diagnostics.ThermalRework.Debug)
                    {
                        if (step == 0) SplitFrostRows(cycle, stagedView, cycle / VisualUpdateInterval % OffViewSlices);
                        CollectFrostRows(cycle, frostRows[step]);
                    }
                    else CollectFrost(cycle, stagedView, step, FrostRowGroups, cycle / VisualUpdateInterval % OffViewSlices);
                    foreach (var key in tilesToRemove) glowingTiles.Remove(key);
                    if (step == FrostRowGroups - 1) ApplyTileCapacityPressure(cycle);
                }
                else if (step == 3) CacheFringe(cycle, lastFrostCycleTick);
                else if (step == 4)
                {
                    RebuildVisibleGrid();
                    if (Diagnostics.ThermalRework.Debug) CacheMaterialFramesInPlace(lastFrostMaterialTick, cycle);
                    else CacheMaterialFrames(lastFrostMaterialTick, cycle);
                    lastFrostMaterialTick = cycle;
                }
                else if (publish)
                {
                    int previousShown = lastVisualTick;
                    frostBlendSpan = Diagnostics.ThermalRework.Debug && previousShown != int.MinValue
                        ? Math.Clamp(tick - previousShown, VisualUpdateInterval, VisualUpdateInterval + 3 * MaximumFrostStepWaits)
                        : VisualUpdateInterval;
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

        // DEBUG (the user, 2026-11-21: "the ice effect needs to be really optimized").
        // The 2026-11-20 recording had this picture costing about 2.3 ms every tick
        // with 10,000 to 17,000 frosted tiles. Each of the three row steps read every
        // frost record to find its third, each tile in view was copied out of the
        // records and written back (about 150 bytes each way), and the material step
        // copied nine 160 byte tile records per tile to read one number from each.
        // Now the records are read once a cycle and the tiles in view are split into
        // their row groups, each is moved to the cycle's tick where it is kept, and
        // the material step reads each tile's opacity from a list made first. Frost
        // that lands during a cycle shows from the next picture, as it always did
        // when the picture was built in one tick.
        private static readonly List<(int x, int y)>[] frostRows = { new(), new(), new() };
        private static float[] frostMaterialOpacity = Array.Empty<float>();

        // The off view fifth is checked here as row group 0 checked it.
        private static void SplitFrostRows(int tick, Rectangle view, int offViewSlice)
        {
            foreach (var rows in frostRows) rows.Clear();
            int minX = view.Left, minY = view.Top, maxX = view.Right - 1, maxY = view.Bottom - 1;
            // Keys only: reading the entries would copy every 150 byte record.
            foreach (var key in glowingTiles.Keys)
            {
                if (key.x >= minX && key.y >= minY && key.x <= maxX && key.y <= maxY)
                {
                    frostRows[key.y % FrostRowGroups].Add(key);
                    continue;
                }
                if (offViewSlice >= 0 && (key.x * 7 + key.y) % OffViewSlices != offViewSlice) continue;
                if (CollectionsMarshal.GetValueRefOrNullRef(glowingTiles, key).IsExpired(tick)) { tilesToRemove.Add(key); continue; }
                if (!IsFrostSectionLoaded(key.x, key.y)) continue;
                if (!EligibleTile(key.x, key.y)) tilesToRemove.Add(key);
            }
        }

        // CollectFrost's work for tiles in view, on one row group's list.
        private static void CollectFrostRows(int tick, List<(int x, int y)> keys)
        {
            Player player = Main.LocalPlayer;
            bool near = player != null && player.active && !player.dead;
            foreach (var key in keys)
            {
                ref TileGlowData data = ref CollectionsMarshal.GetValueRefOrNullRef(glowingTiles, key);
                if (Unsafe.IsNullRef(ref data)) continue;
                if (data.IsExpired(tick)) { tilesToRemove.Add(key); continue; }
                if (!IsFrostSectionLoaded(key.x, key.y)) continue;
                if (!EligibleTile(key.x, key.y)) { tilesToRemove.Add(key); continue; }
                if (tick >= data.NextDepthTick)
                {
                    data.CachedDepth = GetBuriedDepth(key.x, key.y);
                    data.NextDepthTick = tick + GeometryUpdateInterval;
                    lastGeometryChecks++;
                }
                lastMaxGeometryAge = Math.Max(lastMaxGeometryAge, GeometryUpdateInterval - (data.NextDepthTick - tick));
                Vector4 current = data.AdvanceVisual(tick, data.CachedDepth);
                Vector4 previous = tick - data.DrawTick <= VisualUpdateInterval * 2 ? data.DrawState : Vector4.Zero;
                data.DrawState = current;
                data.DrawTick = tick;
                if (data.CachedDepth >= 3 && current.W < 1f / 255f && previous.W < 1f / 255f)
                {
                    tilesToRemove.Add(key);
                    continue;
                }
                CacheBreathSource(key.x, key.y, current.W);
                if (near)
                {
                    float proximity = MathHelper.Clamp(1f - Vector2.Distance(player.Center,
                        new Vector2(key.x * 16f + 8f, key.y * 16f + 8f)) / FrostProximityRadius, 0f, 1f);
                    NearbyFrost = Math.Max(NearbyFrost, current.W * proximity);
                }
                int index = visibleTiles.Count;
                Tile terrain = Main.tile[key.x, key.y];
                bool surface = IsTerrainSurface(key.x, key.y, 0);
                int materialShape = surface ? terrain.IsHalfBlock ? 5 : (int)terrain.Slope : -1;
                bool terrainSurface = surface && data.CachedDepth == 0;
                visibleTileIndices.Add(key, index);
                visibleTiles.Add(new FrostDrawTile { X = key.x, Y = key.y, Depth = data.CachedDepth,
                    Previous = previous, Current = current,
                    PreviousCrest = FrostWave.Crest(key.x, key.y, tick - VisualUpdateInterval),
                    CurrentCrest = FrostWave.Crest(key.x, key.y, tick),
                    TerrainSurface = terrainSurface,
                    MaterialShape = materialShape, FogOffset = GetFogOffset(key.x, key.y) });
                if (data.CachedDepth == 0)
                {
                    shimmerTiles.Add(index);
                    if (terrainSurface && (key.x + key.y * 3) % 4 == 0 && edgeLights.Count < MaximumEdgeLights)
                        edgeLights.Add(index);
                }
            }
        }

        // CacheMaterialFrames with the tiles and records changed where they are kept,
        // and each neighbor's opacity read from one list instead of its whole tile.
        private static void CacheMaterialFramesInPlace(int previousSampleTick, int tick)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostMaterialCache);
            Span<FrostDrawTile> tiles = CollectionsMarshal.AsSpan(visibleTiles);
            if (frostMaterialOpacity.Length < tiles.Length)
                frostMaterialOpacity = new float[Math.Max(tiles.Length, frostMaterialOpacity.Length * 2)];
            float[] opacity = frostMaterialOpacity;
            for (int i = 0; i < tiles.Length; i++)
                opacity[i] = tiles[i].MaterialShape < 0 ? 0f : IceFrostMaterial.Opacity(tiles[i].Current.W, tiles[i].CurrentCrest);
            for (int i = 0; i < tiles.Length; i++)
            {
                ref FrostDrawTile tile = ref tiles[i];
                var key = (tile.X, tile.Y);
                // A fringe tile's record (none, as a rule) is read but never written.
                TileGlowData fringeData = default;
                if (tile.Fringe) glowingTiles.TryGetValue(key, out fringeData);
                ref TileGlowData data = ref tile.Fringe ? ref fringeData
                    : ref CollectionsMarshal.GetValueRefOrAddDefault(glowingTiles, key, out _);
                if (tile.MaterialShape < 0)
                {
                    data.MaterialDrawState = default;
                    data.MaterialDrawTick = tick;
                    tile.PreviousMaterial = default;
                    tile.CurrentMaterial = default;
                    continue;
                }
                float center = OpacityAt(opacity, tile.X, tile.Y);
                float left = Math.Min(center, OpacityAt(opacity, tile.X - 1, tile.Y));
                float right = Math.Min(center, OpacityAt(opacity, tile.X + 1, tile.Y));
                float top = Math.Min(center, OpacityAt(opacity, tile.X, tile.Y - 1));
                float bottom = Math.Min(center, OpacityAt(opacity, tile.X, tile.Y + 1));
                tile.PreviousMaterial = data.MaterialDrawTick == previousSampleTick
                    && tick - data.MaterialDrawTick <= VisualUpdateInterval * 2
                    ? data.MaterialDrawState : default;
                ref FrostDrawTile history = ref CollectionsMarshal.GetValueRefOrNullRef(fringeHistory, key);
                if (!Unsafe.IsNullRef(ref history)) tile.PreviousMaterial = history.CurrentMaterial;
                tile.CurrentMaterial = new IceFrostMaterial.Grid
                {
                    Center = center,
                    Edges = new Vector4(left, right, top, bottom),
                    Corners = new Vector4(
                        Math.Min(Math.Min(left, top), OpacityAt(opacity, tile.X - 1, tile.Y - 1)),
                        Math.Min(Math.Min(right, top), OpacityAt(opacity, tile.X + 1, tile.Y - 1)),
                        Math.Min(Math.Min(left, bottom), OpacityAt(opacity, tile.X - 1, tile.Y + 1)),
                        Math.Min(Math.Min(right, bottom), OpacityAt(opacity, tile.X + 1, tile.Y + 1)))
                };
                tile.MaterialSource = IceFrostMaterial.Source(tile.X, tile.Y, tile.MaterialShape);
                data.MaterialDrawState = tile.CurrentMaterial;
                data.MaterialDrawTick = tick;
            }
        }

        private static float OpacityAt(float[] opacity, int x, int y) => TryVisibleIndex(x, y, out int index) ? opacity[index] : 0f;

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
