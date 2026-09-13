using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using SariaMod.Performance;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        // A screen normally intersects only a few dozen of these chunks. Keeping
        // the visual-state keys indexed here avoids walking an entire connected
        // heat field when most of it is outside the camera.
        private const int OptimizedHeatChunkSize = 16;
        private const int OptimizedShapeAtlasFrameCount = 32;

        private static Dictionary<long, HashSet<long>> optimizedHeatChunks;
        private static Dictionary<int, OptimizedShapeData> optimizedShapeDataByKey;
        private static Dictionary<int, int> optimizedAnimationFrameOffsets;
        private static Dictionary<int, Texture2D> optimizedTileTextures;
        private static List<OptimizedVisibleHeatEntry> optimizedVisibleHeatEntries;
        private static List<OptimizedHeatSpillTarget> optimizedHeatSpillTargets;
        private static Dictionary<long, int> optimizedHeatSpillTargetIndices;
        private static Dictionary<long, OptimizedCoverageSample> optimizedCoverageSamples;
        private static Texture2D optimizedShapeAtlas;
        private static Color[] optimizedShapeAtlasPixels;
        private static int optimizedShapeDataVersion;
        private static int optimizedShapeAtlasVersion = -1;
        private static int optimizedIndexedVisualStateCount;
        private static float optimizedViewLeft;
        private static float optimizedViewRight;
        private static float optimizedViewTop;
        private static float optimizedViewBottom;
        private static byte[] optimizedTopBoundaryWaveBases;
        private static byte[] optimizedBottomBoundaryWaveBases;
        private static byte[] optimizedLeftBoundaryWaveBases;
        private static byte[] optimizedRightBoundaryWaveBases;
        private static int optimizedBoundaryWaveMinX;
        private static int optimizedBoundaryWaveMinY;
        private static int optimizedBoundaryWaveWidth;
        private static int optimizedBoundaryWaveHeight;

        private static readonly OptimizedShapeData EmptyOptimizedShape = new OptimizedShapeData();

        private struct OptimizedGeometryRun
        {
            public byte X;
            public byte Y;
            public byte Width;
            public byte Height;

            public OptimizedGeometryRun(int x, int y, int width, int height)
            {
                X = (byte)x;
                Y = (byte)y;
                Width = (byte)width;
                Height = (byte)height;
            }
        }

        private sealed class OptimizedShapeData
        {
            public readonly sbyte[] RowLeft = new sbyte[16];
            public readonly sbyte[] RowRight = new sbyte[16];
            public readonly sbyte[] ColumnTop = new sbyte[16];
            public readonly sbyte[] ColumnBottom = new sbyte[16];
            public OptimizedGeometryRun[] TextureRuns = Array.Empty<OptimizedGeometryRun>();
            public ushort LeftCoverage;
            public ushort RightCoverage;
            public ushort TopCoverage;
            public ushort BottomCoverage;
            public Rectangle Bounds;
            public int AtlasFrame;
            public bool IsFullSolid;
            public bool CanUseHighlightAtlas;

            public OptimizedShapeData()
            {
                Array.Fill(RowLeft, (sbyte)-1);
                Array.Fill(RowRight, (sbyte)-1);
                Array.Fill(ColumnTop, (sbyte)-1);
                Array.Fill(ColumnBottom, (sbyte)-1);
            }

            public bool ContainsPixel(int localX, int localY)
            {
                if ((uint)localX >= 16u || (uint)localY >= 16u)
                    return false;

                int left = RowLeft[localY];
                return left >= 0 && localX >= left && localX <= RowRight[localY];
            }
        }

        private struct OptimizedVisibleHeatEntry
        {
            public int X;
            public int Y;
            public Tile Tile;
            public Vector2 ScreenPosition;
            public VisualHeatState State;
            public int BuriedDepth;
            public OptimizedShapeData Shape;
            public bool IsDoor;
            public bool IsMolten;
            public float HotAmount;
            public float MoltenOpacity;
            public float DistanceFalloff;
            public float TextureAlpha;
            public float MeltOpacity;
            public float VisualCoverage;
            public float ContourOpacity;
            public Color BaseTint;
            public Color BodyColor;
            public Color TextureTint;
            public Color FillTint;
            public Texture2D TileTexture;
            public int FrameX;
            public int FrameY;
            public bool HasTileTexture;
        }

        private struct OptimizedCoverageSample
        {
            public OptimizedShapeData Shape;
            public float Coverage;
            public bool IsMolten;

            public OptimizedCoverageSample(
                OptimizedShapeData shape,
                float coverage,
                bool isMolten)
            {
                Shape = shape;
                Coverage = coverage;
                IsMolten = isMolten;
            }
        }

        private struct OptimizedHeatSpillTarget
        {
            public int X;
            public int Y;
            public Tile Tile;
            public Vector2 ScreenPosition;
            public OptimizedShapeData Shape;
            public byte DirectionMask;
            public AdjacentHeatSpillEntry FromLeft;
            public AdjacentHeatSpillEntry FromRight;
            public AdjacentHeatSpillEntry FromTop;
            public AdjacentHeatSpillEntry FromBottom;

            public AdjacentHeatSpillEntry GetDirection(int directionIndex)
            {
                switch (directionIndex)
                {
                    case 0:
                        return FromLeft;
                    case 1:
                        return FromRight;
                    case 2:
                        return FromTop;
                    default:
                        return FromBottom;
                }
            }

            public void SetDirection(int directionIndex, AdjacentHeatSpillEntry entry)
            {
                switch (directionIndex)
                {
                    case 0:
                        FromLeft = entry;
                        break;
                    case 1:
                        FromRight = entry;
                        break;
                    case 2:
                        FromTop = entry;
                        break;
                    default:
                        FromBottom = entry;
                        break;
                }

                DirectionMask |= (byte)(1 << directionIndex);
            }
        }

        private static void InitializeOptimizedTileHeatRenderer()
        {
            optimizedHeatChunks ??= new Dictionary<long, HashSet<long>>();
            optimizedShapeDataByKey ??= new Dictionary<int, OptimizedShapeData>();
            optimizedAnimationFrameOffsets ??= new Dictionary<int, int>();
            optimizedTileTextures ??= new Dictionary<int, Texture2D>();
            optimizedVisibleHeatEntries ??= new List<OptimizedVisibleHeatEntry>();
            optimizedHeatSpillTargets ??= new List<OptimizedHeatSpillTarget>();
            optimizedHeatSpillTargetIndices ??= new Dictionary<long, int>();
            optimizedCoverageSamples ??= new Dictionary<long, OptimizedCoverageSample>();
            EnsureListCapacity(
                optimizedVisibleHeatEntries,
                InitialVisibleHeatCapacity);
            EnsureListCapacity(
                optimizedHeatSpillTargets,
                InitialHeatSpillCapacity);
            optimizedHeatSpillTargetIndices.EnsureCapacity(
                InitialHeatSpillCapacity);
            optimizedCoverageSamples.EnsureCapacity(
                InitialVisibleHeatCapacity);
            RebuildOptimizedHeatChunks();
        }

        private static void UnloadOptimizedTileHeatRenderer()
        {
            optimizedShapeAtlas?.Dispose();
            optimizedShapeAtlas = null;
            optimizedShapeAtlasPixels = null;
            optimizedShapeAtlasVersion = -1;
            optimizedShapeDataVersion = 0;

            optimizedHeatChunks?.Clear();
            optimizedHeatChunks = null;
            optimizedShapeDataByKey?.Clear();
            optimizedShapeDataByKey = null;
            optimizedAnimationFrameOffsets?.Clear();
            optimizedAnimationFrameOffsets = null;
            optimizedTileTextures?.Clear();
            optimizedTileTextures = null;
            optimizedVisibleHeatEntries?.Clear();
            optimizedVisibleHeatEntries = null;
            optimizedHeatSpillTargets?.Clear();
            optimizedHeatSpillTargets = null;
            optimizedHeatSpillTargetIndices?.Clear();
            optimizedHeatSpillTargetIndices = null;
            optimizedCoverageSamples?.Clear();
            optimizedCoverageSamples = null;
            optimizedTopBoundaryWaveBases = null;
            optimizedBottomBoundaryWaveBases = null;
            optimizedLeftBoundaryWaveBases = null;
            optimizedRightBoundaryWaveBases = null;
            optimizedBoundaryWaveWidth = 0;
            optimizedBoundaryWaveHeight = 0;
            optimizedIndexedVisualStateCount = 0;
        }

        private static void ClearOptimizedTileHeatWorldState()
        {
            optimizedHeatChunks?.Clear();
            optimizedAnimationFrameOffsets?.Clear();
            optimizedTileTextures?.Clear();
            optimizedVisibleHeatEntries?.Clear();
            optimizedHeatSpillTargets?.Clear();
            optimizedHeatSpillTargetIndices?.Clear();
            optimizedCoverageSamples?.Clear();
            optimizedIndexedVisualStateCount = 0;
        }

        private static void TrackOptimizedVisualHeatTile(int tileX, int tileY)
        {
            if (optimizedHeatChunks == null)
                return;

            long chunkKey = PackOptimizedChunkKey(
                tileX / OptimizedHeatChunkSize,
                tileY / OptimizedHeatChunkSize);
            if (!optimizedHeatChunks.TryGetValue(chunkKey, out HashSet<long> tileKeys))
            {
                tileKeys = new HashSet<long>();
                optimizedHeatChunks.Add(chunkKey, tileKeys);
            }

            if (tileKeys.Add(PackOptimizedTileKey(tileX, tileY)))
                optimizedIndexedVisualStateCount++;
        }

        private static void UntrackOptimizedVisualHeatTile(int tileX, int tileY)
        {
            if (optimizedHeatChunks == null || optimizedIndexedVisualStateCount <= 0)
                return;

            long chunkKey = PackOptimizedChunkKey(
                tileX / OptimizedHeatChunkSize,
                tileY / OptimizedHeatChunkSize);
            if (!optimizedHeatChunks.TryGetValue(chunkKey, out HashSet<long> tileKeys)
                || !tileKeys.Remove(PackOptimizedTileKey(tileX, tileY)))
            {
                return;
            }

            optimizedIndexedVisualStateCount--;
            if (tileKeys.Count == 0)
                optimizedHeatChunks.Remove(chunkKey);
        }

        private static void RebuildOptimizedHeatChunks()
        {
            if (optimizedHeatChunks == null)
                return;

            PerformanceProfiler.IncrementCounter(
                PerformanceCounter.OptimizedHeatIndexRebuilds);
            optimizedHeatChunks.Clear();
            optimizedIndexedVisualStateCount = 0;
            if (visualHeatStates == null)
                return;

            foreach ((int x, int y) key in visualHeatStates.Keys)
                TrackOptimizedVisualHeatTile(key.x, key.y);
        }

        private void DrawOptimizedTileHeat()
        {
            int currentTick = (int)Main.GameUpdateCount;
            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatVisiblePlan))
                BuildOptimizedVisibleHeatEntries(currentTick);
            if (optimizedVisibleHeatEntries.Count == 0)
                return;

            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatSpillBuild))
                BuildOptimizedHeatSpillTargets();

            EnsureMoltenVisualAtlases();
            EnsureOptimizedShapeAtlas();

            // Alpha blending is deliberately left in submission order. These
            // silhouettes do not overlap, but matching the established order keeps
            // this path safe for unusual multi-cell door textures.
            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatAlphaSubmit))
            {
                Main.spriteBatch.Begin(
                    SpriteSortMode.Deferred,
                    BlendState.AlphaBlend,
                    SamplerState.PointClamp,
                    DepthStencilState.None,
                    RasterizerState.CullNone,
                    null,
                    Main.GameViewMatrix.ZoomMatrix
                );

                for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
                {
                    OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                    if (entry.IsDoor)
                        DrawOptimizedTileTexture(entry, entry.BaseTint);
                    else
                        DrawOptimizedShapeOverlay(entry, entry.BaseTint);
                }
            }

            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatAlphaEnd))
                Main.spriteBatch.End();

            // Every operation in this pass is additive, so texture sorting does
            // not alter the result. It lets SpriteBatch merge all shape, spill,
            // highlight, contour, and same-material terrain commands.
            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatAdditiveSubmit))
            {
                Main.spriteBatch.Begin(
                    SpriteSortMode.Texture,
                    BlendState.Additive,
                    SamplerState.PointClamp,
                    DepthStencilState.None,
                    RasterizerState.CullNone,
                    null,
                    Main.GameViewMatrix.ZoomMatrix
                );

                for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
                {
                    OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                    if (entry.IsMolten)
                        DrawOptimizedTileTexture(entry, entry.TextureTint);
                }

                for (int i = 0; i < optimizedHeatSpillTargets.Count; i++)
                    DrawOptimizedAdjacentHeatSpill(optimizedHeatSpillTargets[i]);

                for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
                {
                    OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                    if (entry.IsMolten && !entry.IsDoor)
                        DrawOptimizedShapeOverlay(entry, entry.FillTint);
                }
            }

            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatDynamicDetails))
            {
                PrepareOptimizedBoundaryWaveCache();

                for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
                {
                    OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                    if (!entry.IsMolten
                        || entry.IsDoor
                        || !entry.Shape.CanUseHighlightAtlas)
                        continue;

                    DrawMoltenMeltHighlightAtlas(
                        entry.Tile,
                        entry.X,
                        entry.Y,
                        entry.ScreenPosition,
                        entry.HotAmount,
                        entry.MeltOpacity,
                        currentTick);
                }

                for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
                {
                    OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                    if (!entry.IsMolten
                        || entry.IsDoor
                        || entry.Shape.CanUseHighlightAtlas)
                    {
                        continue;
                    }

                    DrawOptimizedMoltenMeltHighlights(entry, currentTick);
                }

                for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
                {
                    OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                    if (entry.IsMolten && !entry.IsDoor)
                        DrawCachedOptimizedWavyMoltenBoundary(
                            entry,
                            currentTick);
                }
            }

            using (PerformanceProfiler.Measure(PerformanceCategory.TileHeatAdditiveEnd))
                Main.spriteBatch.End();
        }

        private void BuildOptimizedVisibleHeatEntries(int currentTick)
        {
            int visibleCapacityBefore = optimizedVisibleHeatEntries.Capacity;
            int coverageCapacityBefore =
                optimizedCoverageSamples.EnsureCapacity(0);
            optimizedVisibleHeatEntries.Clear();
            optimizedCoverageSamples.Clear();
            UpdateOptimizedViewBounds();

            // The index is maintained at the only add/remove sites. The count
            // check makes the cache self-healing if another internal caller ever
            // starts mutating visualHeatStates directly.
            if (optimizedIndexedVisualStateCount != visualHeatStates.Count)
                RebuildOptimizedHeatChunks();

            GetOptimizedViewBounds(
                MaximumMoltenOverhangPixels + 2f,
                out float minScreenX,
                out float maxScreenX,
                out float minScreenY,
                out float maxScreenY);

            int minTileX = Math.Max(
                0,
                (int)Math.Floor((Main.screenPosition.X + minScreenX) / 16f));
            int maxTileX = Math.Min(
                Main.maxTilesX - 1,
                (int)Math.Floor((Main.screenPosition.X + maxScreenX) / 16f));
            int minTileY = Math.Max(
                0,
                (int)Math.Floor((Main.screenPosition.Y + minScreenY) / 16f));
            int maxTileY = Math.Min(
                Main.maxTilesY - 1,
                (int)Math.Floor((Main.screenPosition.Y + maxScreenY) / 16f));
            if (minTileX > maxTileX || minTileY > maxTileY)
                return;

            int minChunkX = minTileX / OptimizedHeatChunkSize;
            int maxChunkX = maxTileX / OptimizedHeatChunkSize;
            int minChunkY = minTileY / OptimizedHeatChunkSize;
            int maxChunkY = maxTileY / OptimizedHeatChunkSize;

            for (int chunkY = minChunkY; chunkY <= maxChunkY; chunkY++)
            {
                for (int chunkX = minChunkX; chunkX <= maxChunkX; chunkX++)
                {
                    if (!optimizedHeatChunks.TryGetValue(
                        PackOptimizedChunkKey(chunkX, chunkY),
                        out HashSet<long> tileKeys))
                    {
                        continue;
                    }

                    foreach (long tileKey in tileKeys)
                    {
                        UnpackOptimizedTileKey(tileKey, out int tileX, out int tileY);
                        if (tileX < minTileX
                            || tileX > maxTileX
                            || tileY < minTileY
                            || tileY > maxTileY
                            || !visualHeatStates.TryGetValue(
                                (tileX, tileY),
                                out VisualHeatState state)
                            || state.Intensity <= VisualHeatRemovalThreshold
                            || GetSpatialVisualFade(state.NormalizedDistance)
                                <= VisualHeatRemovalThreshold)
                        {
                            continue;
                        }

                        Vector2 screenPosition =
                            new Vector2(tileX * 16f, tileY * 16f) - Main.screenPosition;
                        if (!IsOptimizedHeatTileOnScreen(
                            screenPosition,
                            MaximumMoltenOverhangPixels + 2f))
                        {
                            continue;
                        }

                        Tile tile = Main.tile[tileX, tileY];
                        bool isDoor = IsDoorHeatSurfaceTile(tile);
                        if (!isDoor && !IsHeatSurfaceTile(tile))
                            continue;

                        int buriedDepth = state.Intensity > MoltenVisualThreshold
                            ? GetCachedBuriedDepth(tileX, tileY)
                            : 0;
                        OptimizedShapeData shape =
                            GetOptimizedShapeData(tile);
                        OptimizedVisibleHeatEntry entry = PrepareOptimizedVisibleHeatEntry(
                            tileX,
                            tileY,
                            tile,
                            screenPosition,
                            state,
                            buriedDepth,
                            shape,
                            isDoor,
                            currentTick);

                        optimizedVisibleHeatEntries.Add(entry);
                        if (entry.IsMolten)
                            visibleMoltenTilesThisDraw++;
                        optimizedCoverageSamples[tileKey] = new OptimizedCoverageSample(
                            shape,
                            entry.VisualCoverage,
                            entry.IsMolten);
                    }
                }
            }

            visibleHeatedTilesThisDraw = optimizedVisibleHeatEntries.Count;
            RecordHeatBufferGrowth(
                visibleCapacityBefore,
                optimizedVisibleHeatEntries.Capacity);
            RecordHeatBufferGrowth(
                coverageCapacityBefore,
                optimizedCoverageSamples.EnsureCapacity(0));
        }

        private OptimizedVisibleHeatEntry PrepareOptimizedVisibleHeatEntry(
            int tileX,
            int tileY,
            Tile tile,
            Vector2 screenPosition,
            VisualHeatState state,
            int buriedDepth,
            OptimizedShapeData shape,
            bool isDoor,
            int currentTick)
        {
            OptimizedVisibleHeatEntry entry = new OptimizedVisibleHeatEntry
            {
                X = tileX,
                Y = tileY,
                Tile = tile,
                ScreenPosition = screenPosition,
                State = state,
                BuriedDepth = buriedDepth,
                Shape = shape,
                IsDoor = isDoor,
                IsMolten = state.Intensity > MoltenVisualThreshold
            };

            if (entry.IsMolten)
            {
                entry.HotAmount = GetMoltenVisualStrength(state.Intensity);
                entry.MoltenOpacity =
                    GetMoltenVisualOpacity(state.Intensity) * state.Reveal;
                entry.DistanceFalloff = GetSpatialVisualFade(state.NormalizedDistance);

                float deepBuriedMultiplier =
                    buriedDepth >= 2 ? 0.30f : buriedDepth == 1 ? 0.68f : 1f;
                Color deepMoltenColor =
                    Color.Lerp(MoltenShadowRed, MoltenBodyRed, entry.HotAmount);
                float deepMoltenAlpha = (0.24f + entry.HotAmount * 0.42f)
                    * entry.MoltenOpacity
                    * entry.DistanceFalloff
                    * deepBuriedMultiplier;
                entry.BaseTint = deepMoltenColor * deepMoltenAlpha;

                float bodyBuriedMultiplier =
                    buriedDepth >= 2 ? 0.28f : buriedDepth == 1 ? 0.62f : 1f;
                entry.MeltOpacity =
                    entry.MoltenOpacity * entry.DistanceFalloff * bodyBuriedMultiplier;
                entry.VisualCoverage = entry.MeltOpacity;
                entry.BodyColor = GetMoltenBodyColor(state.Intensity);
                entry.TextureAlpha =
                    (0.30f + entry.HotAmount * 0.62f)
                    * GetMoltenVisualOpacity(state.Intensity)
                    * state.Reveal
                    * GetSpatialVisualFade(state.NormalizedDistance)
                    * bodyBuriedMultiplier;
                entry.TextureTint = entry.BodyColor * entry.TextureAlpha;

                float pulse = 0.90f + (float)Math.Sin(
                    currentTick * 0.055f
                    + tileX * 0.41f
                    + tileY * 0.23f) * 0.10f;
                entry.FillTint =
                    Color.Lerp(MoltenBodyRed, LavaRed, entry.HotAmount)
                    * (0.08f + entry.HotAmount * 0.32f)
                    * entry.MoltenOpacity
                    * entry.DistanceFalloff
                    * bodyBuriedMultiplier
                    * pulse;
                entry.ContourOpacity =
                    GetMoltenVisualOpacity(state.Intensity)
                    * state.Reveal
                    * GetSpatialContourFade(state.NormalizedDistance);
            }
            else
            {
                float coolingAmount = MathHelper.Clamp(
                    (MoltenVisualThreshold - state.Intensity) / MoltenVisualThreshold,
                    0f,
                    1f);
                float finalFade = MathHelper.Clamp(state.Intensity / 0.05f, 0f, 1f);
                float coolingAlpha = coolingAmount
                    * finalFade
                    * state.Reveal
                    * GetSpatialVisualFade(state.NormalizedDistance)
                    * 0.58f;
                entry.BaseTint = CoolingBlack * coolingAlpha;
            }

            if (entry.IsMolten || isDoor)
            {
                entry.HasTileTexture = TryPrepareOptimizedTileMaterial(
                    tile,
                    tileX,
                    tileY,
                    out entry.TileTexture,
                    out entry.FrameX,
                    out entry.FrameY);
            }

            return entry;
        }

        private bool TryPrepareOptimizedTileMaterial(
            Tile tile,
            int tileX,
            int tileY,
            out Texture2D texture,
            out int frameX,
            out int frameY)
        {
            int tileType = tile.TileType;
            texture = GetOptimizedTileTexture(tileType);
            frameX = tile.TileFrameX;
            frameY = tile.TileFrameY;
            if (texture == null)
                return false;

            if (Main.tileFrame[tileType] > 0)
            {
                if (!optimizedAnimationFrameOffsets.TryGetValue(
                    tileType,
                    out int animationFrameOffset))
                {
                    animationFrameOffset = GetAnimationFrameOffset(
                        tileType,
                        tileX,
                        tileY);
                    optimizedAnimationFrameOffsets[tileType] = animationFrameOffset;
                }

                frameY += Main.tileFrame[tileType] * animationFrameOffset;
            }

            if (frameX < 0)
                frameX = 0;
            if (frameY < 0)
                frameY = 0;
            return frameX + 16 <= texture.Width && frameY + 16 <= texture.Height;
        }

        private static Texture2D GetOptimizedTileTexture(int tileType)
        {
            if (optimizedTileTextures.TryGetValue(tileType, out Texture2D texture)
                && texture != null
                && !texture.IsDisposed)
            {
                return texture;
            }

            texture = TextureAssets.Tile[tileType].Value;
            if (texture != null)
                optimizedTileTextures[tileType] = texture;
            return texture;
        }

        private static void DrawOptimizedTileTexture(
            OptimizedVisibleHeatEntry entry,
            Color color)
        {
            if (!entry.HasTileTexture || color == Color.Transparent)
                return;

            int screenX = (int)entry.ScreenPosition.X;
            int screenY = (int)entry.ScreenPosition.Y;
            OptimizedGeometryRun[] runs = entry.Shape.TextureRuns;
            if (runs.Length > 0)
                RecordHeatTerrainMaterial(entry.Tile.TileType);
            for (int i = 0; i < runs.Length; i++)
            {
                OptimizedGeometryRun run = runs[i];
                RecordHeatSpriteSubmission();
                Main.spriteBatch.Draw(
                    entry.TileTexture,
                    new Rectangle(
                        screenX + run.X,
                        screenY + run.Y,
                        run.Width,
                        run.Height),
                    new Rectangle(
                        entry.FrameX + run.X,
                        entry.FrameY + run.Y,
                        run.Width,
                        run.Height),
                    color);
            }
        }

        private static void DrawOptimizedShapeOverlay(
            OptimizedVisibleHeatEntry entry,
            Color color)
        {
            if (optimizedShapeAtlas == null
                || optimizedShapeAtlas.IsDisposed
                || color == Color.Transparent)
            {
                return;
            }

            RecordHeatSpriteSubmission();
            Main.spriteBatch.Draw(
                optimizedShapeAtlas,
                new Rectangle(
                    (int)entry.ScreenPosition.X,
                    (int)entry.ScreenPosition.Y,
                    16,
                    16),
                new Rectangle(entry.Shape.AtlasFrame * 16, 0, 16, 16),
                color);
        }

        private static OptimizedShapeData GetOptimizedShapeData(Tile tile)
        {
            if (!tile.HasTile || tile.IsActuated)
                return EmptyOptimizedShape;

            int shapeKey = GetOptimizedShapeKey(tile);
            if (!optimizedShapeDataByKey.TryGetValue(
                shapeKey,
                out OptimizedShapeData shape))
            {
                shape = BuildOptimizedShapeData(tile, shapeKey);
                optimizedShapeDataByKey.Add(shapeKey, shape);
                optimizedShapeDataVersion++;
            }

            return shape;
        }

        private static int GetOptimizedShapeKey(Tile tile)
        {
            int shapeKey = (int)tile.Slope & 7;
            if (IsPlatformTile(tile))
                shapeKey |= 8;
            if (tile.IsHalfBlock)
                shapeKey |= 16;
            return shapeKey;
        }

        private static OptimizedShapeData BuildOptimizedShapeData(
            Tile tile,
            int shapeKey)
        {
            OptimizedShapeData shape = new OptimizedShapeData
            {
                AtlasFrame = shapeKey,
                IsFullSolid = IsFullSolidTileGeometry(tile),
                CanUseHighlightAtlas = IsFullSolidTileGeometry(tile)
                    || (IsPlatformTile(tile) && tile.Slope == SlopeType.Solid)
            };

            List<OptimizedGeometryRun> runs = new List<OptimizedGeometryRun>(16);
            int runStartY = -1;
            int runLeft = -1;
            int runRight = -1;
            for (int localY = 0; localY <= 16; localY++)
            {
                int left = 0;
                int right = -1;
                bool hasRow = localY < 16
                    && TryGetGeometryRowRange(
                        tile,
                        localY,
                        out left,
                        out right);
                if (hasRow)
                {
                    shape.RowLeft[localY] = (sbyte)left;
                    shape.RowRight[localY] = (sbyte)right;
                }

                bool continuesRun = hasRow
                    && runStartY >= 0
                    && left == runLeft
                    && right == runRight;
                if (continuesRun)
                    continue;

                if (runStartY >= 0)
                {
                    runs.Add(new OptimizedGeometryRun(
                        runLeft,
                        runStartY,
                        runRight - runLeft + 1,
                        localY - runStartY));
                }

                if (hasRow)
                {
                    runStartY = localY;
                    runLeft = left;
                    runRight = right;
                }
                else
                {
                    runStartY = -1;
                    runLeft = -1;
                    runRight = -1;
                }
            }

            shape.TextureRuns = runs.ToArray();
            for (int localX = 0; localX < 16; localX++)
            {
                if (TryGetGeometryColumnRange(
                    tile,
                    localX,
                    out int top,
                    out int bottom))
                {
                    shape.ColumnTop[localX] = (sbyte)top;
                    shape.ColumnBottom[localX] = (sbyte)bottom;
                }
            }

            if (TryGetTileGeometryBounds(tile, out Rectangle bounds))
                shape.Bounds = bounds;

            for (int localY = 0; localY < 16; localY++)
            {
                int left = shape.RowLeft[localY];
                if (left < 0)
                    continue;

                int right = shape.RowRight[localY];
                if (left == 0)
                    shape.LeftCoverage |= (ushort)(1 << localY);
                if (right == 15)
                    shape.RightCoverage |= (ushort)(1 << localY);
                if (localY == 0)
                {
                    for (int localX = left; localX <= right; localX++)
                        shape.TopCoverage |= (ushort)(1 << localX);
                }
                else if (localY == 15)
                {
                    for (int localX = left; localX <= right; localX++)
                        shape.BottomCoverage |= (ushort)(1 << localX);
                }
            }

            return shape;
        }

        private static void PrewarmOptimizedTileHeatGraphics()
        {
            if (Main.dedServ
                || optimizedShapeDataByKey == null)
            {
                return;
            }

            for (int platformIndex = 0; platformIndex < 2; platformIndex++)
            {
                bool isPlatform = platformIndex != 0;
                for (int halfBlockIndex = 0; halfBlockIndex < 2; halfBlockIndex++)
                {
                    bool isHalfBlock = halfBlockIndex != 0;
                    // BlockType makes half blocks and slopes mutually exclusive.
                    // Platform half blocks remain valid and are produced by
                    // Terraria's normal platform hammer cycle.
                    int maximumSlopeIndex = isHalfBlock ? 0 : 4;
                    for (int slopeIndex = 0;
                        slopeIndex <= maximumSlopeIndex;
                        slopeIndex++)
                    {
                        int shapeKey = slopeIndex
                            | (isPlatform ? 8 : 0)
                            | (isHalfBlock ? 16 : 0);
                        Tile tile = new Tile
                        {
                            HasTile = true,
                            TileType = (ushort)(isPlatform
                                ? TileID.Platforms
                                : TileID.Stone),
                            Slope = (SlopeType)slopeIndex,
                            IsHalfBlock = isHalfBlock
                        };

                        OptimizedShapeData candidate =
                            BuildOptimizedShapeData(tile, shapeKey);
                        OptimizedShapeData independent =
                            BuildOptimizedShapeData(tile, shapeKey);
                        bool isValid =
                            GetOptimizedShapeKey(tile) == shapeKey
                            && ValidateOptimizedShapeAgainstTile(
                                tile,
                                shapeKey,
                                candidate)
                            && ValidateOptimizedShapeAgainstTile(
                                tile,
                                shapeKey,
                                independent)
                            && AreOptimizedShapesEquivalent(
                                candidate,
                                independent);

                        if (isValid
                            && optimizedShapeDataByKey.TryGetValue(
                                shapeKey,
                                out OptimizedShapeData existing))
                        {
                            isValid = AreOptimizedShapesEquivalent(
                                existing,
                                independent);
                        }

                        if (!isValid)
                        {
                            if (optimizedShapeDataByKey.Remove(shapeKey))
                                optimizedShapeDataVersion++;
                            PerformanceProfiler.IncrementCounter(
                                PerformanceCounter.HeatAtlasValidationFailures);
                            continue;
                        }

                        if (!optimizedShapeDataByKey.ContainsKey(shapeKey))
                        {
                            optimizedShapeDataByKey.Add(shapeKey, candidate);
                            optimizedShapeDataVersion++;
                        }
                    }
                }
            }

            EnsureMoltenVisualAtlases();
            EnsureOptimizedShapeAtlas();
            if (!ValidateOptimizedShapeAtlasPixels())
            {
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.HeatAtlasValidationFailures);
                optimizedShapeAtlas?.Dispose();
                optimizedShapeAtlas = null;
                optimizedShapeAtlasPixels = null;
                optimizedShapeAtlasVersion = -1;
            }
        }

        private static bool ValidateOptimizedShapeAgainstTile(
            Tile tile,
            int shapeKey,
            OptimizedShapeData shape)
        {
            if (shape == null
                || shape.AtlasFrame != shapeKey
                || shape.IsFullSolid != IsFullSolidTileGeometry(tile)
                || shape.CanUseHighlightAtlas
                    != (IsFullSolidTileGeometry(tile)
                        || (IsPlatformTile(tile)
                            && tile.Slope == SlopeType.Solid)))
            {
                return false;
            }

            Span<byte> runPixels = stackalloc byte[16 * 16];
            runPixels.Clear();
            for (int runIndex = 0;
                runIndex < shape.TextureRuns.Length;
                runIndex++)
            {
                OptimizedGeometryRun run = shape.TextureRuns[runIndex];
                if (run.Width == 0
                    || run.Height == 0
                    || run.X + run.Width > 16
                    || run.Y + run.Height > 16)
                {
                    return false;
                }

                for (int localY = run.Y;
                    localY < run.Y + run.Height;
                    localY++)
                {
                    for (int localX = run.X;
                        localX < run.X + run.Width;
                        localX++)
                    {
                        int pixelIndex = localY * 16 + localX;
                        if (runPixels[pixelIndex] != 0)
                            return false;
                        runPixels[pixelIndex] = 1;
                    }
                }
            }

            ushort leftCoverage = 0;
            ushort rightCoverage = 0;
            ushort topCoverage = 0;
            ushort bottomCoverage = 0;
            for (int localY = 0; localY < 16; localY++)
            {
                bool hasRow = TryGetGeometryRowRange(
                    tile,
                    localY,
                    out int expectedLeft,
                    out int expectedRight);
                int actualLeft = shape.RowLeft[localY];
                int actualRight = shape.RowRight[localY];
                if (actualLeft != (hasRow ? expectedLeft : -1)
                    || actualRight != (hasRow ? expectedRight : -1))
                {
                    return false;
                }

                for (int localX = 0; localX < 16; localX++)
                {
                    bool expectedPixel =
                        hasRow
                        && localX >= expectedLeft
                        && localX <= expectedRight;
                    if (shape.ContainsPixel(localX, localY) != expectedPixel
                        || (runPixels[localY * 16 + localX] != 0)
                            != expectedPixel)
                    {
                        return false;
                    }
                }

                if (!hasRow)
                    continue;

                if (expectedLeft == 0)
                    leftCoverage |= (ushort)(1 << localY);
                if (expectedRight == 15)
                    rightCoverage |= (ushort)(1 << localY);
                if (localY == 0)
                {
                    for (int localX = expectedLeft;
                        localX <= expectedRight;
                        localX++)
                    {
                        topCoverage |= (ushort)(1 << localX);
                    }
                }
                else if (localY == 15)
                {
                    for (int localX = expectedLeft;
                        localX <= expectedRight;
                        localX++)
                    {
                        bottomCoverage |= (ushort)(1 << localX);
                    }
                }
            }

            if (shape.LeftCoverage != leftCoverage
                || shape.RightCoverage != rightCoverage
                || shape.TopCoverage != topCoverage
                || shape.BottomCoverage != bottomCoverage)
            {
                return false;
            }

            for (int localX = 0; localX < 16; localX++)
            {
                bool hasColumn = TryGetGeometryColumnRange(
                    tile,
                    localX,
                    out int expectedTop,
                    out int expectedBottom);
                if (shape.ColumnTop[localX] != (hasColumn ? expectedTop : -1)
                    || shape.ColumnBottom[localX]
                        != (hasColumn ? expectedBottom : -1))
                {
                    return false;
                }
            }

            Rectangle expectedBounds = Rectangle.Empty;
            TryGetTileGeometryBounds(tile, out expectedBounds);
            return shape.Bounds == expectedBounds;
        }

        private static bool AreOptimizedShapesEquivalent(
            OptimizedShapeData first,
            OptimizedShapeData second)
        {
            if (first == null
                || second == null
                || first.LeftCoverage != second.LeftCoverage
                || first.RightCoverage != second.RightCoverage
                || first.TopCoverage != second.TopCoverage
                || first.BottomCoverage != second.BottomCoverage
                || first.Bounds != second.Bounds
                || first.AtlasFrame != second.AtlasFrame
                || first.IsFullSolid != second.IsFullSolid
                || first.CanUseHighlightAtlas != second.CanUseHighlightAtlas
                || first.TextureRuns.Length != second.TextureRuns.Length)
            {
                return false;
            }

            for (int index = 0; index < 16; index++)
            {
                if (first.RowLeft[index] != second.RowLeft[index]
                    || first.RowRight[index] != second.RowRight[index]
                    || first.ColumnTop[index] != second.ColumnTop[index]
                    || first.ColumnBottom[index] != second.ColumnBottom[index])
                {
                    return false;
                }
            }

            for (int index = 0; index < first.TextureRuns.Length; index++)
            {
                OptimizedGeometryRun firstRun = first.TextureRuns[index];
                OptimizedGeometryRun secondRun = second.TextureRuns[index];
                if (firstRun.X != secondRun.X
                    || firstRun.Y != secondRun.Y
                    || firstRun.Width != secondRun.Width
                    || firstRun.Height != secondRun.Height)
                {
                    return false;
                }
            }

            for (int localY = 0; localY < 16; localY++)
            {
                for (int localX = 0; localX < 16; localX++)
                {
                    if (first.ContainsPixel(localX, localY)
                        != second.ContainsPixel(localX, localY))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool ValidateOptimizedShapeAtlasPixels()
        {
            int atlasWidth = OptimizedShapeAtlasFrameCount * 16;
            if (optimizedShapeAtlas == null
                || optimizedShapeAtlas.IsDisposed
                || optimizedShapeAtlasPixels == null
                || optimizedShapeAtlasPixels.Length != atlasWidth * 16)
            {
                return false;
            }

            foreach (OptimizedShapeData shape in optimizedShapeDataByKey.Values)
            {
                int frameLeft = shape.AtlasFrame * 16;
                if (frameLeft < 0 || frameLeft + 16 > atlasWidth)
                    return false;

                for (int localY = 0; localY < 16; localY++)
                {
                    int rowOffset = localY * atlasWidth + frameLeft;
                    for (int localX = 0; localX < 16; localX++)
                    {
                        Color expected = shape.ContainsPixel(localX, localY)
                            ? Color.White
                            : Color.Transparent;
                        if (optimizedShapeAtlasPixels[rowOffset + localX]
                            != expected)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static void EnsureOptimizedShapeAtlas()
        {
            int atlasWidth = OptimizedShapeAtlasFrameCount * 16;
            if (optimizedShapeAtlas == null || optimizedShapeAtlas.IsDisposed)
            {
                optimizedShapeAtlas = new Texture2D(
                    Main.instance.GraphicsDevice,
                    atlasWidth,
                    16);
                optimizedShapeAtlasVersion = -1;
            }

            if (optimizedShapeAtlasVersion == optimizedShapeDataVersion)
                return;

            int pixelCount = atlasWidth * 16;
            if (optimizedShapeAtlasPixels == null
                || optimizedShapeAtlasPixels.Length != pixelCount)
            {
                optimizedShapeAtlasPixels = new Color[pixelCount];
            }
            else
            {
                Array.Clear(
                    optimizedShapeAtlasPixels,
                    0,
                    optimizedShapeAtlasPixels.Length);
            }

            foreach (OptimizedShapeData shape in optimizedShapeDataByKey.Values)
            {
                int frameLeft = shape.AtlasFrame * 16;
                for (int localY = 0; localY < 16; localY++)
                {
                    int left = shape.RowLeft[localY];
                    if (left < 0)
                        continue;

                    int right = shape.RowRight[localY];
                    int rowOffset = localY * atlasWidth + frameLeft;
                    for (int localX = left; localX <= right; localX++)
                        optimizedShapeAtlasPixels[rowOffset + localX] = Color.White;
                }
            }

            optimizedShapeAtlas.SetData(optimizedShapeAtlasPixels);
            PerformanceProfiler.IncrementCounter(
                PerformanceCounter.HeatAtlasBuilds);
            optimizedShapeAtlasVersion = optimizedShapeDataVersion;
        }

        private static void BuildOptimizedHeatSpillTargets()
        {
            int targetCapacityBefore = optimizedHeatSpillTargets.Capacity;
            int targetIndexCapacityBefore =
                optimizedHeatSpillTargetIndices.EnsureCapacity(0);
            optimizedHeatSpillTargets.Clear();
            optimizedHeatSpillTargetIndices.Clear();

            for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
            {
                OptimizedVisibleHeatEntry source = optimizedVisibleHeatEntries[i];
                if (!source.IsMolten || source.IsDoor)
                    continue;

                float desiredDisplayedRed =
                    source.TextureAlpha
                    * source.TextureAlpha
                    * (source.BodyColor.R / 255f)
                    * AdjacentHeatSpillStrength;
                if (desiredDisplayedRed <= 0.001f)
                    continue;

                AddOptimizedHeatSpill(
                    source.X - 1,
                    source.Y,
                    SpillFromRight,
                    source.Shape.LeftCoverage,
                    source.BodyColor,
                    desiredDisplayedRed);
                AddOptimizedHeatSpill(
                    source.X + 1,
                    source.Y,
                    SpillFromLeft,
                    source.Shape.RightCoverage,
                    source.BodyColor,
                    desiredDisplayedRed);
                AddOptimizedHeatSpill(
                    source.X,
                    source.Y - 1,
                    SpillFromBottom,
                    source.Shape.TopCoverage,
                    source.BodyColor,
                    desiredDisplayedRed);
                AddOptimizedHeatSpill(
                    source.X,
                    source.Y + 1,
                    SpillFromTop,
                    source.Shape.BottomCoverage,
                    source.BodyColor,
                    desiredDisplayedRed);
            }

            heatSpillTargetsThisDraw = optimizedHeatSpillTargets.Count;
            RecordHeatBufferGrowth(
                targetCapacityBefore,
                optimizedHeatSpillTargets.Capacity);
            RecordHeatBufferGrowth(
                targetIndexCapacityBefore,
                optimizedHeatSpillTargetIndices.EnsureCapacity(0));
        }

        private static void AddOptimizedHeatSpill(
            int tileX,
            int tileY,
            byte direction,
            ushort sourceEdgeCoverage,
            Color tint,
            float desiredDisplayedRed)
        {
            if (sourceEdgeCoverage == 0
                || tileX < 0
                || tileX >= Main.maxTilesX
                || tileY < 0
                || tileY >= Main.maxTilesY)
            {
                return;
            }

            Tile tile = Main.tile[tileX, tileY];
            if (!IsHeatSurfaceTile(tile))
                return;

            Vector2 screenPosition =
                new Vector2(tileX * 16f, tileY * 16f) - Main.screenPosition;
            if (!IsOptimizedHeatTileOnScreen(screenPosition, 2f))
                return;

            int buriedDepth = GetCachedBuriedDepth(tileX, tileY);
            float buriedMultiplier =
                buriedDepth >= 2 ? 0.28f : buriedDepth == 1 ? 0.62f : 1f;
            desiredDisplayedRed *= buriedMultiplier;

            float nativeDisplayedRed =
                visualHeatStates.TryGetValue(
                    (tileX, tileY),
                    out VisualHeatState targetState)
                    ? GetMoltenBodyVisualRed(targetState, buriedDepth)
                    : 0f;
            if (nativeDisplayedRed >= desiredDisplayedRed - 0.001f)
                return;

            float nativeRatio = MathHelper.Clamp(
                nativeDisplayedRed / desiredDisplayedRed,
                0f,
                1f);
            int nativeRatioLevel =
                (int)Math.Ceiling(nativeRatio * AdjacentHeatSpillNativeRatioLevels);
            if (nativeRatioLevel >= AdjacentHeatSpillNativeRatioLevels)
                return;

            float tintRed = Math.Max(0.001f, tint.R / 255f);
            float opacity = (float)Math.Sqrt(desiredDisplayedRed / tintRed);
            if (opacity <= 0.001f)
                return;

            AdjacentHeatSpillEntry candidate = new AdjacentHeatSpillEntry(
                tileX,
                tileY,
                tile,
                screenPosition,
                direction,
                (byte)nativeRatioLevel,
                sourceEdgeCoverage,
                tint,
                opacity,
                desiredDisplayedRed,
                nativeDisplayedRed);
            long tileKey = PackOptimizedTileKey(tileX, tileY);
            int directionIndex = GetAdjacentHeatSpillDirectionIndex(direction);

            if (!optimizedHeatSpillTargetIndices.TryGetValue(
                tileKey,
                out int targetIndex))
            {
                OptimizedHeatSpillTarget target = new OptimizedHeatSpillTarget
                {
                    X = tileX,
                    Y = tileY,
                    Tile = tile,
                    ScreenPosition = screenPosition,
                    // Spill-only neighbors use the same immutable shared shape
                    // data as visible heated tiles.
                    Shape = GetOptimizedShapeData(tile)
                };
                target.SetDirection(directionIndex, candidate);
                optimizedHeatSpillTargetIndices[tileKey] =
                    optimizedHeatSpillTargets.Count;
                optimizedHeatSpillTargets.Add(target);
                return;
            }

            OptimizedHeatSpillTarget existingTarget =
                optimizedHeatSpillTargets[targetIndex];
            if ((existingTarget.DirectionMask & direction) == 0
                || desiredDisplayedRed
                    > existingTarget.GetDirection(directionIndex).DesiredDisplayedRed)
            {
                existingTarget.SetDirection(directionIndex, candidate);
                optimizedHeatSpillTargets[targetIndex] = existingTarget;
            }
        }

        private static void DrawOptimizedAdjacentHeatSpill(
            OptimizedHeatSpillTarget target)
        {
            if (adjacentHeatSpillAtlas == null
                || target.DirectionMask == 0
                || !target.Tile.HasTile
                || target.Tile.IsActuated)
            {
                return;
            }

            int firstDirectionIndex = -1;
            int directionCount = 0;
            for (int directionIndex = 0;
                directionIndex < AdjacentHeatSpillDirectionCount;
                directionIndex++)
            {
                if ((target.DirectionMask & (1 << directionIndex)) == 0)
                    continue;

                if (firstDirectionIndex < 0)
                    firstDirectionIndex = directionIndex;
                directionCount++;
            }

            AdjacentHeatSpillEntry first = target.GetDirection(firstDirectionIndex);
            int screenX = (int)target.ScreenPosition.X;
            int screenY = (int)target.ScreenPosition.Y;
            if (directionCount == 1
                && first.SourceEdgeCoverage == ushort.MaxValue
                && target.Shape.IsFullSolid)
            {
                DrawAdjacentHeatSpillRectangle(
                    screenX,
                    screenY,
                    firstDirectionIndex * AdjacentHeatSpillFrameSize,
                    first.NativeRatioLevel * AdjacentHeatSpillFrameSize,
                    0,
                    0,
                    AdjacentHeatSpillFrameSize,
                    AdjacentHeatSpillFrameSize,
                    first.Tint * first.Opacity);
                return;
            }

            Span<byte> winningDirections =
                stackalloc byte[AdjacentHeatSpillFrameSize * AdjacentHeatSpillFrameSize];
            winningDirections.Clear();
            for (int localY = 0; localY < AdjacentHeatSpillFrameSize; localY++)
            {
                for (int localX = 0; localX < AdjacentHeatSpillFrameSize; localX++)
                {
                    if (!target.Shape.ContainsPixel(localX, localY))
                        continue;

                    float strongestContribution = 0.001f;
                    byte winningDirection = 0;
                    for (int directionIndex = 0;
                        directionIndex < AdjacentHeatSpillDirectionCount;
                        directionIndex++)
                    {
                        byte direction = (byte)(1 << directionIndex);
                        if ((target.DirectionMask & direction) == 0)
                            continue;

                        AdjacentHeatSpillEntry candidate =
                            target.GetDirection(directionIndex);
                        bool sourceCoversPixel =
                            direction == SpillFromLeft || direction == SpillFromRight
                                ? (candidate.SourceEdgeCoverage & (1 << localY)) != 0
                                : (candidate.SourceEdgeCoverage & (1 << localX)) != 0;
                        if (!sourceCoversPixel)
                            continue;

                        float fade = GetAdjacentHeatSpillDirectionFade(
                            direction,
                            localX,
                            localY);
                        float contribution =
                            candidate.DesiredDisplayedRed * fade
                            - candidate.NativeDisplayedRed;
                        if (contribution > strongestContribution)
                        {
                            strongestContribution = contribution;
                            winningDirection = direction;
                        }
                    }

                    winningDirections[localY * 16 + localX] = winningDirection;
                }
            }

            for (int localY = 0; localY < 16; localY++)
            {
                int localX = 0;
                while (localX < 16)
                {
                    byte direction = winningDirections[localY * 16 + localX];
                    if (direction == 0)
                    {
                        localX++;
                        continue;
                    }

                    int width = 1;
                    while (localX + width < 16
                        && winningDirections[localY * 16 + localX + width]
                            == direction)
                    {
                        width++;
                    }

                    int height = 1;
                    bool canExtend = true;
                    while (localY + height < 16 && canExtend)
                    {
                        for (int scanX = localX; scanX < localX + width; scanX++)
                        {
                            if (winningDirections[
                                (localY + height) * 16 + scanX] != direction)
                            {
                                canExtend = false;
                                break;
                            }
                        }

                        if (canExtend)
                            height++;
                    }

                    int directionIndex =
                        GetAdjacentHeatSpillDirectionIndex(direction);
                    AdjacentHeatSpillEntry winner =
                        target.GetDirection(directionIndex);
                    DrawAdjacentHeatSpillRectangle(
                        screenX,
                        screenY,
                        directionIndex * AdjacentHeatSpillFrameSize,
                        winner.NativeRatioLevel * AdjacentHeatSpillFrameSize,
                        localX,
                        localY,
                        width,
                        height,
                        winner.Tint * winner.Opacity);

                    for (int clearY = localY;
                        clearY < localY + height;
                        clearY++)
                    {
                        for (int clearX = localX;
                            clearX < localX + width;
                            clearX++)
                        {
                            winningDirections[clearY * 16 + clearX] = 0;
                        }
                    }

                    localX += width;
                }
            }
        }

        private static void DrawOptimizedMoltenMeltHighlights(
            OptimizedVisibleHeatEntry entry,
            int currentTick)
        {
            float meltAmount =
                MathHelper.Clamp((entry.HotAmount - 0.52f) / 0.48f, 0f, 1f);
            meltAmount = meltAmount * meltAmount * (3f - 2f * meltAmount);
            if (meltAmount <= 0.001f)
                return;

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            int screenX = (int)entry.ScreenPosition.X;
            int screenY = (int)entry.ScreenPosition.Y;
            float highlightAlpha =
                (0.10f + meltAmount * 0.24f) * entry.MeltOpacity;
            int meltCenterY =
                IsPlatformTile(entry.Tile) && entry.Tile.Slope == SlopeType.Solid
                    ? 3
                    : 8;

            int runStart = -1;
            int runY = 0;
            for (int localX = 0; localX <= 16; localX++)
            {
                bool validPixel = false;
                int localY = 0;
                if (localX < 16)
                {
                    int worldX = entry.X * 16 + localX;
                    float broadFlow = (float)Math.Sin(
                        worldX * 0.22f
                        + currentTick * 0.018f
                        + entry.Y * 0.61f);
                    float fineFlow = (float)Math.Sin(
                        worldX * 0.49f
                        - currentTick * 0.011f
                        + entry.Y * 0.27f);
                    localY = meltCenterY
                        + (int)Math.Round(broadFlow * 1.4f + fineFlow * 0.6f);
                    validPixel = entry.Shape.ContainsPixel(localX, localY);
                }

                if (validPixel && runStart >= 0 && localY == runY)
                    continue;

                if (runStart >= 0)
                {
                    RecordHeatSpriteSubmission();
                    Main.spriteBatch.Draw(
                        pixel,
                        new Rectangle(
                            screenX + runStart,
                            screenY + runY,
                            localX - runStart,
                            1),
                        MoltenHighlightRed * highlightAlpha);
                }

                runStart = validPixel ? localX : -1;
                runY = localY;
            }

            if (meltAmount > 0.72f)
            {
                int dripX =
                    (entry.X * 7 + entry.Y * 3 + currentTick / 12) & 15;
                int worldX = entry.X * 16 + dripX;
                float broadFlow = (float)Math.Sin(
                    worldX * 0.22f
                    + currentTick * 0.018f
                    + entry.Y * 0.61f);
                float fineFlow = (float)Math.Sin(
                    worldX * 0.49f
                    - currentTick * 0.011f
                    + entry.Y * 0.27f);
                int dripY = meltCenterY
                    + (int)Math.Round(broadFlow * 1.4f + fineFlow * 0.6f)
                    + 1;
                if (entry.Shape.ContainsPixel(dripX, dripY))
                {
                    RecordHeatSpriteSubmission();
                    Main.spriteBatch.Draw(
                        pixel,
                        new Rectangle(
                            screenX + dripX,
                            screenY + dripY,
                            1,
                            2),
                        LavaRed * highlightAlpha * 0.62f);
                }
            }
        }

        private static void PrepareOptimizedBoundaryWaveCache()
        {
            if (optimizedVisibleHeatEntries.Count == 0)
            {
                optimizedBoundaryWaveWidth = 0;
                optimizedBoundaryWaveHeight = 0;
                return;
            }

            int minWorldX = int.MaxValue;
            int minWorldY = int.MaxValue;
            int maxWorldX = int.MinValue;
            int maxWorldY = int.MinValue;
            for (int i = 0; i < optimizedVisibleHeatEntries.Count; i++)
            {
                OptimizedVisibleHeatEntry entry = optimizedVisibleHeatEntries[i];
                int worldX = entry.X * 16;
                int worldY = entry.Y * 16;
                minWorldX = Math.Min(minWorldX, worldX);
                minWorldY = Math.Min(minWorldY, worldY);
                maxWorldX = Math.Max(maxWorldX, worldX + 15);
                maxWorldY = Math.Max(maxWorldY, worldY + 15);
            }

            optimizedBoundaryWaveMinX = minWorldX;
            optimizedBoundaryWaveMinY = minWorldY;
            optimizedBoundaryWaveWidth = maxWorldX - minWorldX + 1;
            optimizedBoundaryWaveHeight = maxWorldY - minWorldY + 1;
            EnsureOptimizedBoundaryWaveCapacity(
                ref optimizedTopBoundaryWaveBases,
                optimizedBoundaryWaveWidth);
            EnsureOptimizedBoundaryWaveCapacity(
                ref optimizedBottomBoundaryWaveBases,
                optimizedBoundaryWaveWidth);
            EnsureOptimizedBoundaryWaveCapacity(
                ref optimizedLeftBoundaryWaveBases,
                optimizedBoundaryWaveHeight);
            EnsureOptimizedBoundaryWaveCapacity(
                ref optimizedRightBoundaryWaveBases,
                optimizedBoundaryWaveHeight);
            Array.Clear(
                optimizedTopBoundaryWaveBases,
                0,
                optimizedBoundaryWaveWidth);
            Array.Clear(
                optimizedBottomBoundaryWaveBases,
                0,
                optimizedBoundaryWaveWidth);
            Array.Clear(
                optimizedLeftBoundaryWaveBases,
                0,
                optimizedBoundaryWaveHeight);
            Array.Clear(
                optimizedRightBoundaryWaveBases,
                0,
                optimizedBoundaryWaveHeight);
        }

        private static void EnsureOptimizedBoundaryWaveCapacity(
            ref byte[] buffer,
            int requiredLength)
        {
            if (buffer != null && buffer.Length >= requiredLength)
                return;

            int currentLength = buffer?.Length ?? 0;
            int expandedLength = Math.Max(
                requiredLength,
                Math.Max(256, currentLength * 2));
            buffer = new byte[expandedLength];
        }

        private static int GetCachedOptimizedMoltenBoundaryOverhang(
            int worldX,
            int worldY,
            int normalX,
            int normalY,
            float reveal,
            int currentTick)
        {
            byte[] waveBases;
            int cacheIndex;
            if (normalX == 0)
            {
                cacheIndex = worldX - optimizedBoundaryWaveMinX;
                if ((uint)cacheIndex >= (uint)optimizedBoundaryWaveWidth)
                {
                    return GetMoltenBoundaryOverhang(
                        worldX,
                        worldY,
                        normalX,
                        normalY,
                        reveal,
                        currentTick);
                }

                waveBases = normalY < 0
                    ? optimizedTopBoundaryWaveBases
                    : optimizedBottomBoundaryWaveBases;
            }
            else
            {
                cacheIndex = worldY - optimizedBoundaryWaveMinY;
                if ((uint)cacheIndex >= (uint)optimizedBoundaryWaveHeight)
                {
                    return GetMoltenBoundaryOverhang(
                        worldX,
                        worldY,
                        normalX,
                        normalY,
                        reveal,
                        currentTick);
                }

                waveBases = normalX < 0
                    ? optimizedLeftBoundaryWaveBases
                    : optimizedRightBoundaryWaveBases;
            }

            int overhang = waveBases[cacheIndex];
            if (overhang == 0)
            {
                float alongEdge = normalX == 0 ? worldX : worldY;
                float directionPhase = normalX * 1.73f + normalY * 2.41f;
                float broadWave = (float)Math.Sin(
                    alongEdge * 0.22f
                    + currentTick * 0.025f
                    + directionPhase);
                float fineWave = (float)Math.Sin(
                    alongEdge * 0.47f
                    - currentTick * 0.014f
                    + directionPhase * 1.7f);
                float combinedWave = broadWave * 0.72f + fineWave * 0.28f;
                float waveAmount = MathHelper.Clamp(
                    combinedWave * 0.5f + 0.5f,
                    0f,
                    1f);
                overhang = MinimumMoltenOverhangPixels
                    + (int)Math.Round(
                        (MaximumMoltenOverhangPixels
                            - MinimumMoltenOverhangPixels)
                        * waveAmount);
                waveBases[cacheIndex] = (byte)overhang;
            }

            float revealSweep = reveal * reveal * (3f - 2f * reveal);
            return Math.Max(1, (int)Math.Ceiling(overhang * revealSweep));
        }

        private static void DrawCachedOptimizedWavyMoltenBoundary(
            OptimizedVisibleHeatEntry entry,
            int currentTick)
        {
            if (entry.ContourOpacity <= 0.001f)
                return;

            int worldLeft = entry.X * 16;
            int worldTop = entry.Y * 16;
            OptimizedCoverageSample topSample = default;
            OptimizedCoverageSample bottomSample = default;
            OptimizedCoverageSample leftSample = default;
            OptimizedCoverageSample rightSample = default;
            bool hasTopSample = entry.Shape.TopCoverage != 0
                && TryGetOptimizedCoverageSample(
                    entry.X,
                    entry.Y - 1,
                    out topSample);
            bool hasBottomSample = entry.Shape.BottomCoverage != 0
                && TryGetOptimizedCoverageSample(
                    entry.X,
                    entry.Y + 1,
                    out bottomSample);
            bool hasLeftSample = entry.Shape.LeftCoverage != 0
                && TryGetOptimizedCoverageSample(
                    entry.X - 1,
                    entry.Y,
                    out leftSample);
            bool hasRightSample = entry.Shape.RightCoverage != 0
                && TryGetOptimizedCoverageSample(
                    entry.X + 1,
                    entry.Y,
                    out rightSample);

            if (!entry.Shape.IsFullSolid
                || !IsCachedOptimizedMoltenFullSolidTile(
                    hasTopSample,
                    topSample,
                    entry.VisualCoverage))
            {
                DrawCachedOptimizedHorizontalBoundaryRuns(
                    entry,
                    worldLeft,
                    worldTop,
                    -1,
                    currentTick,
                    hasTopSample,
                    topSample);
            }

            if (!entry.Shape.IsFullSolid
                || !IsCachedOptimizedMoltenFullSolidTile(
                    hasBottomSample,
                    bottomSample,
                    entry.VisualCoverage))
            {
                DrawCachedOptimizedHorizontalBoundaryRuns(
                    entry,
                    worldLeft,
                    worldTop,
                    1,
                    currentTick,
                    hasBottomSample,
                    bottomSample);
            }

            if (!entry.Shape.IsFullSolid
                || !IsCachedOptimizedMoltenFullSolidTile(
                    hasLeftSample,
                    leftSample,
                    entry.VisualCoverage))
            {
                DrawCachedOptimizedVerticalBoundaryRuns(
                    entry,
                    worldLeft,
                    worldTop,
                    -1,
                    currentTick,
                    hasLeftSample,
                    leftSample);
            }

            if (!entry.Shape.IsFullSolid
                || !IsCachedOptimizedMoltenFullSolidTile(
                    hasRightSample,
                    rightSample,
                    entry.VisualCoverage))
            {
                DrawCachedOptimizedVerticalBoundaryRuns(
                    entry,
                    worldLeft,
                    worldTop,
                    1,
                    currentTick,
                    hasRightSample,
                    rightSample);
            }
        }

        private static bool IsCachedOptimizedMoltenFullSolidTile(
            bool hasSample,
            OptimizedCoverageSample sample,
            float requiredCoverage)
        {
            return hasSample
                && sample.IsMolten
                && sample.Shape.IsFullSolid
                && HasComparableMoltenCoverage(
                    sample.Coverage,
                    requiredCoverage);
        }

        private static float GetCachedOptimizedNeighborCoverage(
            bool hasSample,
            OptimizedCoverageSample sample,
            int localX,
            int localY)
        {
            return hasSample
                && sample.Shape.ContainsPixel(localX, localY)
                    ? sample.Coverage
                    : 0f;
        }

        private static void DrawCachedOptimizedHorizontalBoundaryRuns(
            OptimizedVisibleHeatEntry entry,
            int worldLeft,
            int worldTop,
            int normalY,
            int currentTick,
            bool hasAdjacentSample,
            OptimizedCoverageSample adjacentSample)
        {
            int runStart = -1;
            int runWorldY = 0;
            int runOverhang = 0;
            float runTransition = 0f;

            for (int localX = 0; localX <= 16; localX++)
            {
                bool exposed = false;
                int worldY = 0;
                int overhang = 0;
                float transition = 0f;
                if (localX < 16)
                {
                    int localY = normalY < 0
                        ? entry.Shape.ColumnTop[localX]
                        : entry.Shape.ColumnBottom[localX];
                    if (localY >= 0)
                    {
                        int worldX = worldLeft + localX;
                        worldY = worldTop + localY;
                        bool crossesTileEdge = normalY < 0
                            ? localY == 0
                            : localY == 15;
                        float neighborCoverage = crossesTileEdge
                            ? GetCachedOptimizedNeighborCoverage(
                                hasAdjacentSample,
                                adjacentSample,
                                localX,
                                normalY < 0 ? 15 : 0)
                            : 0f;
                        transition = GetMoltenBoundaryTransition(
                            entry.VisualCoverage,
                            neighborCoverage);
                        exposed = transition > 0f;
                        if (exposed)
                        {
                            overhang =
                                GetCachedOptimizedMoltenBoundaryOverhang(
                                    worldX,
                                    worldY,
                                    0,
                                    normalY,
                                    entry.State.Reveal,
                                    currentTick);
                        }
                    }
                }

                bool continuesRun = exposed
                    && runStart >= 0
                    && worldY == runWorldY
                    && overhang == runOverhang
                    && Math.Abs(transition - runTransition) <= 0.0001f;
                if (continuesRun)
                    continue;

                if (runStart >= 0)
                {
                    DrawMoltenBoundaryRun(
                        worldLeft + runStart,
                        runWorldY,
                        1,
                        0,
                        0,
                        normalY,
                        localX - runStart,
                        runOverhang,
                        entry.HotAmount,
                        entry.ContourOpacity * runTransition,
                        currentTick);
                }

                if (exposed)
                {
                    runStart = localX;
                    runWorldY = worldY;
                    runOverhang = overhang;
                    runTransition = transition;
                }
                else
                {
                    runStart = -1;
                }
            }
        }

        private static void DrawCachedOptimizedVerticalBoundaryRuns(
            OptimizedVisibleHeatEntry entry,
            int worldLeft,
            int worldTop,
            int normalX,
            int currentTick,
            bool hasAdjacentSample,
            OptimizedCoverageSample adjacentSample)
        {
            int runStart = -1;
            int runWorldX = 0;
            int runOverhang = 0;
            float runTransition = 0f;

            for (int localY = 0; localY <= 16; localY++)
            {
                bool exposed = false;
                int worldX = 0;
                int overhang = 0;
                float transition = 0f;
                if (localY < 16)
                {
                    int localX = normalX < 0
                        ? entry.Shape.RowLeft[localY]
                        : entry.Shape.RowRight[localY];
                    if (localX >= 0)
                    {
                        worldX = worldLeft + localX;
                        int worldY = worldTop + localY;
                        bool crossesTileEdge = normalX < 0
                            ? localX == 0
                            : localX == 15;
                        float neighborCoverage = crossesTileEdge
                            ? GetCachedOptimizedNeighborCoverage(
                                hasAdjacentSample,
                                adjacentSample,
                                normalX < 0 ? 15 : 0,
                                localY)
                            : 0f;
                        transition = GetMoltenBoundaryTransition(
                            entry.VisualCoverage,
                            neighborCoverage);
                        exposed = transition > 0f;
                        if (exposed)
                        {
                            overhang =
                                GetCachedOptimizedMoltenBoundaryOverhang(
                                    worldX,
                                    worldY,
                                    normalX,
                                    0,
                                    entry.State.Reveal,
                                    currentTick);
                        }
                    }
                }

                bool continuesRun = exposed
                    && runStart >= 0
                    && worldX == runWorldX
                    && overhang == runOverhang
                    && Math.Abs(transition - runTransition) <= 0.0001f;
                if (continuesRun)
                    continue;

                if (runStart >= 0)
                {
                    DrawMoltenBoundaryRun(
                        runWorldX,
                        worldTop + runStart,
                        0,
                        1,
                        normalX,
                        0,
                        localY - runStart,
                        runOverhang,
                        entry.HotAmount,
                        entry.ContourOpacity * runTransition,
                        currentTick);
                }

                if (exposed)
                {
                    runStart = localY;
                    runWorldX = worldX;
                    runOverhang = overhang;
                    runTransition = transition;
                }
                else
                {
                    runStart = -1;
                }
            }
        }

        private static bool TryGetOptimizedCoverageSample(
            int tileX,
            int tileY,
            out OptimizedCoverageSample sample)
        {
            if (tileX < 0
                || tileX >= Main.maxTilesX
                || tileY < 0
                || tileY >= Main.maxTilesY
                || visualHeatStates == null)
            {
                sample = default;
                return false;
            }

            long tileKey = PackOptimizedTileKey(tileX, tileY);
            if (optimizedCoverageSamples.TryGetValue(tileKey, out sample))
                return true;

            if (!visualHeatStates.TryGetValue(
                (tileX, tileY),
                out VisualHeatState state))
            {
                return false;
            }

            Tile tile = Main.tile[tileX, tileY];
            OptimizedShapeData shape =
                GetOptimizedShapeData(tile);
            bool isMolten = state.Intensity > MoltenVisualThreshold;
            float coverage = isMolten
                ? GetMoltenVisualCoverage(tileX, tileY, state)
                : 0f;
            sample = new OptimizedCoverageSample(shape, coverage, isMolten);
            optimizedCoverageSamples[tileKey] = sample;
            return true;
        }

        private static bool IsOptimizedHeatTileOnScreen(
            Vector2 screenPosition,
            float margin)
        {
            GetOptimizedViewBounds(
                margin,
                out float minX,
                out float maxX,
                out float minY,
                out float maxY);
            return screenPosition.X >= minX
                && screenPosition.X <= maxX
                && screenPosition.Y >= minY
                && screenPosition.Y <= maxY;
        }

        private static void GetOptimizedViewBounds(
            float margin,
            out float minX,
            out float maxX,
            out float minY,
            out float maxY)
        {
            minX = optimizedViewLeft - 16f - margin;
            maxX = optimizedViewRight + margin;
            minY = optimizedViewTop - 16f - margin;
            maxY = optimizedViewBottom + margin;
        }

        private static void UpdateOptimizedViewBounds()
        {
            Vector2 zoom = Main.GameViewMatrix.Zoom;
            float zoomX = Math.Max(0.001f, Math.Abs(zoom.X));
            float zoomY = Math.Max(0.001f, Math.Abs(zoom.Y));
            Vector2 translation = Main.GameViewMatrix.Translation;
            optimizedViewLeft = translation.X;
            optimizedViewRight = translation.X + Main.screenWidth / zoomX;
            optimizedViewTop = translation.Y;
            optimizedViewBottom = translation.Y + Main.screenHeight / zoomY;
        }

        private static long PackOptimizedTileKey(int tileX, int tileY)
        {
            return ((long)tileX << 32) | (uint)tileY;
        }

        private static void UnpackOptimizedTileKey(
            long packedKey,
            out int tileX,
            out int tileY)
        {
            tileX = (int)(packedKey >> 32);
            tileY = (int)packedKey;
        }

        private static long PackOptimizedChunkKey(int chunkX, int chunkY)
        {
            return ((long)chunkX << 32) | (uint)chunkY;
        }
    }
}
