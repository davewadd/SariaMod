using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Terraria;
using SariaMod.Performance;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        // Display-only fringe. Never add these cells to heatedTiles: that map
        // owns damage, thermal opposition, and falling embers on the server.
        // The authority's artwork cadence (ThermalArtworkAuthority).
        internal const int HeatVisualRefreshTicks = 4;
        // The display field is rebuilt every 8 ticks and the frame blend spans
        // that interval, so the picture moves between the same values over
        // twice the time of the authority's cadence.
        internal const int HeatVisualRefreshInterval = 8;
        internal const int MaximumHeatVisualCells = 4096;
        internal const int MaximumHeatMaterialCells = MaximumHeatVisualCells * 2;
        private static Dictionary<(int x, int y), float> heatVisualCurrent = new();
        private static Dictionary<(int x, int y), float> heatVisualPrevious = new();
        private static readonly List<HeatMaterialCell> heatMaterialCells = new();
        private static readonly float[] heatFringeWeights = CreateHeatFringeWeights();
        private static int heatVisualTick = int.MinValue;
        private static Point heatVisualCamera;
        // DEBUG (2026-11-04): the field is built 320 px past the screen instead
        // of 160, and the camera forces a rebuild only when the screen plus its
        // 160 px leaves what was built, instead of after 4 tiles of travel. The
        // chunks under the screen are visited before the margin's, so when the
        // cell limit is reached it is the margin that goes without.
        private const float HeatVisualMargin = 160f, HeatVisualMarginDebug = 320f;
        private static Rectangle heatVisualBuilt;

        internal struct HeatMaterialCell
        {
            internal int X, Y, Shape;
            internal IceFrostMaterial.Grid Previous, Current;
        }

        internal static IReadOnlyList<HeatMaterialCell> HeatMaterialCells => heatMaterialCells;
        internal static bool HasRetainedArtwork => (heatArtworkCurrent.Count | heatArtworkPrevious.Count) != 0;
        internal static float HeatVisualBlend => heatVisualTick == int.MinValue ? 0f
            : MathHelper.Clamp(((int)Main.GameUpdateCount - heatVisualTick) / (float)HeatVisualRefreshInterval, 0f, 1f);

        internal static bool IsHeatMaterialTile(Tile tile) => tile.HasTile && !tile.IsActuated
            && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
            && !Main.tileFrameImportant[tile.TileType] && !IsPlatformTile(tile);

        internal static float HeatFringeWeight(int dx, int dy)
        {
            float edge = Math.Max(0f, 1f - (dx * dx + dy * dy) / 9f);
            return edge * edge * edge;
        }

        private static float[] CreateHeatFringeWeights()
        {
            var weights = new float[25];
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                weights[(dy + 2) * 5 + dx + 2] = HeatFringeWeight(dx, dy);
            return weights;
        }

        private static float HeatSample(Dictionary<(int x, int y), float> field, int x, int y)
            => field.TryGetValue((x, y), out float value) ? value : 0f;

        internal static float SampleHeatVisual(int x, int y) => MathHelper.Lerp(
            HeatSample(heatVisualPrevious, x, y), HeatSample(heatVisualCurrent, x, y), HeatVisualBlend);

        internal static bool TryGetObjectHeat(int x, int y, out float opacity)
        {
            opacity = 0f;
            if ((heatArtworkCurrent.Count | heatArtworkPrevious.Count) == 0 || !CanDrawHeatAt(x, y)) return false;
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile || tile.IsActuated || IsHeatMaterialTile(tile)) return false;
            opacity = SampleLayerHeatArtwork(x, y, false) * 0.76f;
            return opacity > 1f / 255f;
        }

        internal static bool TryGetWallHeat(int x, int y, out float opacity)
        {
            opacity = 0f;
            if ((heatArtworkCurrent.Count | heatArtworkPrevious.Count) == 0 || !CanDrawHeatAt(x, y) || Main.tile[x, y].WallType == 0) return false;
            // Background art remains subordinate to the hotter foreground.
            opacity = SampleLayerHeatArtwork(x, y, true) * 0.58f;
            return opacity > 1f / 255f;
        }

        private static bool CanDrawHeatAt(int x, int y) => !Main.dedServ && !Main.gameMenu
            && x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY
            && IsHeatSectionLoaded(x, y);

        private static IceFrostMaterial.Grid HeatMaterialGrid(Dictionary<(int x, int y), float> field, int x, int y)
        {
            float c = HeatSample(field, x, y), l = HeatSample(field, x - 1, y), r = HeatSample(field, x + 1, y);
            float t = HeatSample(field, x, y - 1), b = HeatSample(field, x, y + 1);
            // Both sides of a shared vertex read the same samples. Continuous
            // alpha, rather than four unrelated rectangles, removes grid seams.
            return new IceFrostMaterial.Grid {
                Center = c * 0.80f,
                Edges = new Vector4(c + l, c + r, c + t, c + b) * 0.40f,
                Corners = new Vector4(c + l + t + HeatSample(field, x - 1, y - 1),
                    c + r + t + HeatSample(field, x + 1, y - 1),
                    c + l + b + HeatSample(field, x - 1, y + 1),
                    c + r + b + HeatSample(field, x + 1, y + 1)) * 0.20f
            };
        }

        private static void AddHeatVisualSample(int x, int y, float value)
        {
            if (heatVisualBuildActive && TryAddHeatVisualBuildSample(x, y, value)) return;
            var key = (x, y);
            ref float old = ref CollectionsMarshal.GetValueRefOrNullRef(heatVisualCurrent, key);
            if (!Unsafe.IsNullRef(ref old) && old > 0f)
            { old = Math.Max(old, value); return; }
            if (value <= 0f) return;
            if (Unsafe.IsNullRef(ref old) && heatVisualCurrent.Count >= MaximumHeatVisualCells
                && InHeatVisualWorld(x, y)) return;
            // Admit pigment AND its entire zero-support ring together. Even at
            // saturation every positive cell has neighbors to finish its fade.
            if (heatVisualCurrent.Count > MaximumHeatVisualCells - 9)
            {
                int needed = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (InHeatVisualWorld(x + dx, y + dy) && !heatVisualCurrent.ContainsKey((x + dx, y + dy))
                        && heatVisualCurrent.Count + ++needed > MaximumHeatVisualCells) return;
                if (heatVisualCurrent.Count + needed > MaximumHeatVisualCells) return;
            }
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (InHeatVisualWorld(x + dx, y + dy)) heatVisualCurrent.TryAdd((x + dx, y + dy), 0f);
            heatVisualCurrent[key] = value;
        }

        private static bool InHeatVisualWorld(int x, int y) => x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY;

        internal static void UpdateHeatVisualField()
        {
            if (Main.dedServ || Main.gameMenu || visualHeatStates == null || optimizedHeatChunks == null)
            { ClearHeatVisualField(); return; }
            int tick = (int)Main.GameUpdateCount;
            Point camera = new((int)Main.screenPosition.X / 16, (int)Main.screenPosition.Y / 16);
            bool fast = Diagnostics.PsychicPelletFastMode.Enabled;
            if (heatVisualTick != int.MinValue && tick - heatVisualTick < HeatVisualRefreshInterval)
            {
                if (fast ? HeatVisualBuiltCovers(HeatVisualMargin)
                    : Math.Abs(camera.X - heatVisualCamera.X) < 4 && Math.Abs(camera.Y - heatVisualCamera.Y) < 4) return;
            }
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatVisualCache);
            (heatVisualPrevious, heatVisualCurrent) = (heatVisualCurrent, heatVisualPrevious);
            heatVisualCurrent.Clear(); heatMaterialCells.Clear();
            BeginHeatArtworkSample();
            BeginHeatHazardFogSample();
            heatVisualTick = tick; heatVisualCamera = camera;
            if (optimizedIndexedVisualStateCount != visualHeatStates.Count) RebuildOptimizedHeatChunks();
            UpdateOptimizedViewBounds();
            HeatVisualTileBounds(fast ? HeatVisualMarginDebug : HeatVisualMargin, out int minX, out int minY, out int maxX, out int maxY);
            heatVisualBuilt = new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
            BeginHeatVisualBuild(minX, minY, maxX, maxY);
            try
            {
                int firstChunkX = minX / OptimizedHeatChunkSize, lastChunkX = maxX / OptimizedHeatChunkSize;
                int firstChunkY = minY / OptimizedHeatChunkSize, lastChunkY = maxY / OptimizedHeatChunkSize;
                if (fast)
                {
                    HeatVisualTileBounds(HeatVisualMargin, out int innerMinX, out int innerMinY, out int innerMaxX, out int innerMaxY);
                    int innerFirstX = innerMinX / OptimizedHeatChunkSize, innerLastX = innerMaxX / OptimizedHeatChunkSize;
                    int innerFirstY = innerMinY / OptimizedHeatChunkSize, innerLastY = innerMaxY / OptimizedHeatChunkSize;
                    for (int cy = innerFirstY; cy <= innerLastY; cy++)
                    for (int cx = innerFirstX; cx <= innerLastX; cx++)
                        SampleHeatVisualChunk(cx, cy, minX, minY, maxX, maxY, tick);
                    for (int cy = firstChunkY; cy <= lastChunkY; cy++)
                    for (int cx = firstChunkX; cx <= lastChunkX; cx++)
                        if (cx < innerFirstX || cx > innerLastX || cy < innerFirstY || cy > innerLastY)
                            SampleHeatVisualChunk(cx, cy, minX, minY, maxX, maxY, tick);
                }
                else
                {
                    for (int cy = firstChunkY; cy <= lastChunkY; cy++)
                    for (int cx = firstChunkX; cx <= lastChunkX; cx++)
                        SampleHeatVisualChunk(cx, cy, minX, minY, maxX, maxY, tick);
                }
                BuildHeatArtworkField(minX, minY, maxX, maxY);
                TransferHeatArtwork(minX, minY, maxX, maxY);
            }
            finally
            {
                FinishHeatVisualBuild();
            }
            FinishHeatHazardFogSample();
            CacheHeatMaterialCells();
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatVisualCells, heatVisualCurrent.Count);
            LogHeatVisualSample(tick);
        }

        private static void HeatVisualTileBounds(float margin, out int minX, out int minY, out int maxX, out int maxY)
        {
            GetOptimizedViewBounds(margin, out float left, out float right, out float top, out float bottom);
            minX = Math.Max(0, (int)Math.Floor((Main.screenPosition.X + left) / 16f));
            maxX = Math.Min(Main.maxTilesX - 1, (int)Math.Ceiling((Main.screenPosition.X + right) / 16f));
            minY = Math.Max(0, (int)Math.Floor((Main.screenPosition.Y + top) / 16f));
            maxY = Math.Min(Main.maxTilesY - 1, (int)Math.Ceiling((Main.screenPosition.Y + bottom) / 16f));
        }

        private static bool HeatVisualBuiltCovers(float margin)
        {
            UpdateOptimizedViewBounds();
            HeatVisualTileBounds(margin, out int minX, out int minY, out int maxX, out int maxY);
            return heatVisualBuilt.Contains(new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1));
        }

        private static void SampleHeatVisualChunk(int cx, int cy, int minX, int minY, int maxX, int maxY, int tick)
        {
            if (!optimizedHeatChunks.TryGetValue(PackOptimizedChunkKey(cx, cy), out HashSet<long> keys)) return;
            foreach (long key in keys)
            {
                UnpackOptimizedTileKey(key, out int x, out int y);
                if (x < minX || x > maxX || y < minY || y > maxY || !CanDrawHeatAt(x, y)
                    || !visualHeatStates.TryGetValue((x, y), out VisualHeatState state)) continue;
                Tile tile = Main.tile[x, y];
                if (!IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile)) continue;
                int depth = GetCachedBuriedDepth(x, y);
                if (depth == 0) AddHeatHazardFogSource(x, y, state.Reveal);
                float strength = GetMoltenVisualOpacity(state.Intensity) * state.Reveal
                    * GetSpatialVisualFade(state.NormalizedDistance) * (depth >= 2 ? 0.28f : depth == 1 ? 0.62f : 1f);
                strength *= 0.94f + MathF.Sin(tick * 0.035f + x * 0.17f + y * 0.11f) * 0.06f;
                if (strength <= 1f / 255f) continue;
                AddHeatArtworkSeed(x, y, strength);
                // A compact circular kernel rounds beam-head corners and
                // fades through two neighboring cells. Only real heat seeds
                // the field; decorative cells never spread it further.
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    float value = strength * heatFringeWeights[(dy + 2) * 5 + dx + 2];
                    if (nx < minX || nx > maxX || ny < minY || ny > maxY || value <= 1f / 255f) continue;
                    AddHeatVisualSample(nx, ny, value);
                }
            }
        }

        private static void CacheHeatMaterialCells()
        {
            heatMaterialCells.Clear();
            foreach (var entry in heatVisualCurrent) AddHeatMaterialCell(entry.Key.x, entry.Key.y);
            foreach (var entry in heatVisualPrevious)
                if (!heatVisualCurrent.ContainsKey(entry.Key)) AddHeatMaterialCell(entry.Key.x, entry.Key.y);
            if (heatMaterialCells.Count == 0) return;

            // Most platform fields contain little ordinary solid terrain. Only
            // build lookup views when enough material grids can repay the scans.
            bool useSamples = heatMaterialCells.Count >= Math.Max(64,
                ((long)heatVisualPrevious.Count + heatVisualCurrent.Count) / 16);
            if (useSamples)
            {
                previousHeatMaterialSamples.Prepare(heatVisualPrevious);
                currentHeatMaterialSamples.Prepare(heatVisualCurrent);
            }
            Span<HeatMaterialCell> cells = CollectionsMarshal.AsSpan(heatMaterialCells);
            for (int i = 0; i < cells.Length; i++)
            {
                ref HeatMaterialCell cell = ref cells[i];
                cell.Previous = useSamples ? HeatMaterialGridFromSamples(previousHeatMaterialSamples, cell.X, cell.Y)
                    : HeatMaterialGrid(heatVisualPrevious, cell.X, cell.Y);
                cell.Current = useSamples ? HeatMaterialGridFromSamples(currentHeatMaterialSamples, cell.X, cell.Y)
                    : HeatMaterialGrid(heatVisualCurrent, cell.X, cell.Y);
            }
        }

        private static void AddHeatMaterialCell(int x, int y)
        {
            if (heatMaterialCells.Count >= MaximumHeatMaterialCells || !CanDrawHeatAt(x, y)) return;
            Tile tile = Main.tile[x, y];
            if (!IsHeatMaterialTile(tile)) return;
            heatMaterialCells.Add(new HeatMaterialCell { X = x, Y = y, Shape = tile.IsHalfBlock ? 5 : (int)tile.Slope });
        }

        private static void ClearHeatVisualField()
        {
            ClearHeatVisualBuild();
            heatVisualCurrent.Clear(); heatVisualPrevious.Clear(); heatMaterialCells.Clear();
            previousHeatMaterialSamples.Reset(); currentHeatMaterialSamples.Reset();
            ClearHeatArtworkField(); ClearHeatHazardFog();
            heatVisualTick = int.MinValue; heatVisualCamera = default; heatVisualBuilt = Rectangle.Empty;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatVisualCells, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatArtworkCells, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatBeamSamples, 0);
        }
    }
}
