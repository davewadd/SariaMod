using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Dusts;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.TileGlow
{
    // Cosmetic state only. No terrain mutation, damage, entities or saved fields.
    public partial class TileGlowManager : ModSystem
    {
        public const int DefaultGlowDuration = 1500;
        // The caps until 2026-11-04 (the user: "remove the cap for ice. we will
        // make it perform well enough to not need one"). Kept as a note and as
        // the collections' starting capacity; nothing refuses frost past them.
        internal const int FormerMaximumActiveTiles = 8192;
        internal const int FormerMaximumVisibleTiles = 2048;
        internal const int VisualUpdateInterval = 6;
        internal const int GeometryUpdateInterval = 30;
        internal const int MaximumEdgeLights = 64;
        internal const int ShimmerInterval = 8;
        internal const int FrostAccentInterval = 3;
        internal const float MaximumApplicationRadius = 1024f;
        private static readonly Dictionary<(int x, int y), TileGlowData> glowingTiles = new();
        private static readonly List<(int x, int y)> tilesToRemove = new(FormerMaximumActiveTiles);
        private static List<FrostDrawTile> visibleTiles = new(FormerMaximumVisibleTiles);
        private static Dictionary<(int x, int y), int> visibleTileIndices = new(FormerMaximumVisibleTiles);
        private static List<int> edgeLights = new(MaximumEdgeLights);
        private static List<int> shimmerTiles = new(FormerMaximumVisibleTiles);
        private static int lastVisualTick = int.MinValue;
        private static int nextShimmerTick;
        private static int nextFrostAccentTick;
        private static int nextDiagnosticTick;
        private static int geometryChecks;
        private static int shimmerSpawns;
        private static int frostAccentSpawns;
        private static int lastGeometryChecks;
        private static int lastMaxGeometryAge;
        internal static int NativeTintCount;
        internal static int FrostMaterialDrawCount;
        private static readonly Color DeepBlue = new(10, 30, 100);
        private static readonly Color MediumBlue = new(20, 60, 160);
        private static readonly Color LightBlue = new(80, 160, 255);
        private static readonly Color BrightWhite = new(255, 255, 255);

        internal struct FrostDrawTile
        {
            public int X, Y, Depth;
            public Vector4 Previous, Current;
            public float PreviousCrest, CurrentCrest;
            public bool TerrainSurface;
            public bool Fringe;
            public Vector2 FogOffset;
            public int MaterialShape;
            public Rectangle MaterialSource;
            public IceFrostMaterial.Grid PreviousMaterial, CurrentMaterial;
        }

        internal static IReadOnlyList<FrostDrawTile> VisibleTiles => visibleTiles;
        // Changes whenever a new frost picture is published or the frost is cleared,
        // the only times VisibleTiles changes (IceTileSpriteRenderer.Gpu.cs rebuilds then).
        internal static int VisualVersion { get; private set; }
        internal static bool HasRetainedTileVisuals => visibleTileIndices.Count != 0;
        internal static float VisualFrameBlend => lastVisualTick == int.MinValue ? 0f
            : MathHelper.Clamp(((int)Main.GameUpdateCount - lastVisualTick) / (float)frostBlendSpan, 0f, 1f);
        internal static float NearbyFrost { get; private set; }

        // Native tile drawing only reads cached display samples. No geometry scans,
        // state advancement, texture copies or draw-command interception here.
        // The visible tiles are also indexed by a dense grid over their bounds,
        // so the per tile lookups inside Terraria's tile redraw (DrawEffects and
        // the sprite coating) read an array instead of the dictionary. The grid
        // is built from the dictionary after every visible list rebuild, so a
        // coordinate outside the grid is in neither. Too large a span (the
        // limit below) keeps the dictionary.
        private const int MaximumVisibleGridCells = 65536;
        private const int OffViewSlices = 5;
        private static int[] visibleGrid = Array.Empty<int>();
        private static int visibleGridLeft, visibleGridTop, visibleGridWidth, visibleGridHeight;

        internal static void RebuildVisibleGrid()
        {
            visibleGridWidth = visibleGridHeight = 0;
            if (visibleTileIndices.Count == 0) return;
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (var key in visibleTileIndices.Keys)
            {
                left = Math.Min(left, key.x); top = Math.Min(top, key.y);
                right = Math.Max(right, key.x); bottom = Math.Max(bottom, key.y);
            }
            long width = (long)right - left + 1, height = (long)bottom - top + 1;
            if (width * height > MaximumVisibleGridCells) return;
            int length = (int)(width * height);
            if (visibleGrid.Length < length) visibleGrid = new int[Math.Max(length, visibleGrid.Length * 2)];
            else Array.Clear(visibleGrid, 0, length);
            visibleGridLeft = left; visibleGridTop = top; visibleGridWidth = (int)width; visibleGridHeight = (int)height;
            foreach (var entry in visibleTileIndices)
                visibleGrid[(entry.Key.y - top) * visibleGridWidth + entry.Key.x - left] = entry.Value + 1;
        }

        private static bool TryVisibleIndex(int x, int y, out int index)
        {
            if (visibleGridWidth != 0)
            {
                int gx = x - visibleGridLeft, gy = y - visibleGridTop;
                index = (uint)gx < (uint)visibleGridWidth && (uint)gy < (uint)visibleGridHeight
                    ? visibleGrid[gy * visibleGridWidth + gx] - 1 : -1;
                return index >= 0;
            }
            return visibleTileIndices.TryGetValue((x, y), out index);
        }

        internal static bool TryGetDrawSample(int x, int y, out Vector4 visual, out float crest)
        {
            visual = Vector4.Zero;
            crest = 0f;
            if (Main.dedServ || Main.gameMenu || !TryVisibleIndex(x, y, out int index))
                return false;
            FrostDrawTile tile = visibleTiles[index];
            float blend = VisualFrameBlend;
            visual = Vector4.Lerp(tile.Previous, tile.Current, blend);
            crest = MathHelper.Lerp(tile.PreviousCrest, tile.CurrentCrest, blend);
            return visual.W > 1f / 255f;
        }
        public static TileGlowManager Instance { get; private set; }

        internal static bool TryGetObjectFrost(int x, int y, out float opacity)
        {
            opacity = 0f;
            if (!TryVisibleIndex(x, y, out int index) || visibleTiles[index].MaterialShape >= 0
                || !TryGetDrawSample(x, y, out Vector4 visual, out float crest)) return false;
            opacity = IceFrostMaterial.Opacity(visual.W, crest);
            return opacity > 1f / 255f;
        }

        public override void Load() { Instance = this; ClearAllGlows(); }
        public override void Unload() { ClearAllGlows(); Instance = null; }
        public override void OnWorldLoad() => ClearAllGlows();
        public override void OnWorldUnload() => ClearAllGlows();

        public override void PreUpdatePlayers()
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostUpdate);
            if (Main.netMode == Terraria.ID.NetmodeID.Server)
            {
                UpdateServerFrostState();
                if (PerformanceProfiler.Enabled)
                {
                    PerformanceProfiler.SetCounter(PerformanceCounter.FrostActiveTiles, glowingTiles.Count);
                    PerformanceProfiler.SetCounter(PerformanceCounter.FrostActiveWalls, WallActiveCount);
                }
                return;
            }
            if (Main.dedServ || Main.gameMenu)
                return;
            int tick = (int)Main.GameUpdateCount;
            if (Diagnostics.ThermalRework.Enabled) UpdateGlowingTilesStaged(tick);
            else if (lastVisualTick == int.MinValue || tick - lastVisualTick >= VisualUpdateInterval)
                UpdateGlowingTiles();

            // Terraria's light map is transient, so resubmit these few cached edge
            // sources each tick, not the entire field and not a pulsing six-tick burst.
            using (PerformanceProfiler.Measure(PerformanceCategory.FrostLighting))
            {
                float blend = VisualFrameBlend;
                foreach (int index in edgeLights)
                {
                    FrostDrawTile tile = visibleTiles[index];
                    Vector4 value = Vector4.Lerp(tile.Previous, tile.Current, blend);
                    Lighting.AddLight(new Vector2(tile.X * 16f + 8f, tile.Y * 16f + 8f),
                        new Vector3(value.X, value.Y, value.Z) * 0.065f);
                }
            }
            using (PerformanceProfiler.Measure(PerformanceCategory.FrostParticles))
            {
                int before = shimmerSpawns + frostAccentSpawns + tileSnowSpawns;
                SpawnAmbientShimmer(tick);
                SpawnFrostAccent(tick);
                SpawnTileSnowfall(tick);
                if (PerformanceProfiler.Enabled)
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostParticleSpawns,
                        shimmerSpawns + frostAccentSpawns + tileSnowSpawns - before);
            }
        }

        private static bool InWorld(int x, int y) =>
            x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY;

        internal static bool EligibleTile(int x, int y)
        {
            if (!InWorld(x, y)) return false;
            Tile tile = Main.tile[x, y];
            return tile.HasTile && !tile.IsActuated
                && (tile.LiquidAmount == 0 || tile.LiquidType == Terraria.ID.LiquidID.Water);
        }

        internal static bool BlocksFrost(int x, int y)
        {
            if (!InWorld(x, y)) return true; // World edges are not imaginary cave openings.
            Tile tile = Main.tile[x, y];
            return tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType]
                && !Main.tileSolidTop[tile.TileType] && !tile.IsHalfBlock && (int)tile.Slope == 0;
        }

        internal static bool IsTerrainSurface(int x, int y, int depth)
        {
            if (depth != 0 || !EligibleTile(x, y)) return false;
            Tile tile = Main.tile[x, y];
            // Thin native objects still receive native lighting, never a full-cell
            // haze footprint. Sloped and half-height terrain still qualify.
            return Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
                && !Main.tileFrameImportant[tile.TileType]
                && !Terraria.ID.TileID.Sets.NotReallySolid[tile.TileType];
        }

        // Eight-connected surface distance. Exposed tile = 0, then 1 and 2;
        // 3 is excluded. Nonsolid objects, slopes and half blocks expose a surface.
        internal static int GetBuriedDepth(int x, int y)
        {
            if (!BlocksFrost(x, y)) return 0;
            for (int radius = 1; radius <= 3; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                    if (!BlocksFrost(x + dx, y - radius) || !BlocksFrost(x + dx, y + radius))
                        return radius - 1;
                for (int dy = -radius + 1; dy < radius; dy++)
                    if (!BlocksFrost(x - radius, y + dy) || !BlocksFrost(x + radius, y + dy))
                        return radius - 1;
            }
            return 3;
        }

        internal static bool TryGetActiveGlowTile(int x, int y, out int buriedDepth)
        {
            buriedDepth = 3;
            if (!EligibleTile(x, y) || !glowingTiles.TryGetValue((x, y), out TileGlowData data)
                || data.IsExpired((int)Main.GameUpdateCount))
                return false;
            buriedDepth = GetBuriedDepth(x, y);
            return buriedDepth < 3;
        }

        // Kept for non-renderer consumers. Drawing reads the cached visible list.
        internal static bool TryGetVisualColor(int x, int y, out Vector4 visual)
        {
            visual = Vector4.Zero;
            if (Main.dedServ || !TryGetActiveGlowTile(x, y, out int depth))
                return false;
            TileGlowData data = glowingTiles[(x, y)];
            visual = data.AdvanceVisual((int)Main.GameUpdateCount, depth);
            glowingTiles[(x, y)] = data;
            return visual.W > 1f / 255f;
        }

        public static void ApplyGlowInRadius(Vector2 worldCenter, float radius, int duration = DefaultGlowDuration)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostApply);
            if (duration <= 0 || !float.IsFinite(radius) || radius <= 0f
                || !float.IsFinite(worldCenter.X) || !float.IsFinite(worldCenter.Y))
                return;
            TileHeatManager.FlushHeatBeforeFrost();
            // Retain offscreen state for camera travel, but bound a cosmetic
            // application so oversized/network-supplied radii cannot scan a world.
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
                if (!EligibleTile(x, y)) continue;
                float distanceSquared = Vector2.DistanceSquared(worldCenter, new Vector2(x * 16f + 8f, y * 16f + 8f));
                if (distanceSquared <= radiusSquared)
                    RefreshTileGlow(x, y, tick, duration, (float)Math.Sqrt(distanceSquared), radius);
            }
            ApplyWallGlowInRadius(worldCenter, radius, duration);
        }

        public static void ApplyGlowToTile(int x, int y, float distanceFromCenter, float maxRadius,
            int duration = DefaultGlowDuration)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostApply);
            ThermalSectionSync.MarkAffected(new Rectangle(x, y, 1, 1));
            TileHeatManager.FlushHeatBeforeFrost();
            if (duration > 0 && float.IsFinite(distanceFromCenter)
                && float.IsFinite(maxRadius) && EligibleTile(x, y))
                RefreshTileGlow(x, y, (int)Main.GameUpdateCount, duration, distanceFromCenter, maxRadius);
            ApplyWallGlowToTile(x, y, distanceFromCenter, maxRadius, duration);
        }

        private static void RefreshTileGlow(int x, int y, int tick, int duration, float distance, float radius)
        {
            var key = (x, y);
            bool exists = glowingTiles.TryGetValue(key, out TileGlowData existing);
            int depth = exists && tick < existing.NextDepthTick ? existing.CachedDepth : GetBuriedDepth(x, y);
            if (depth >= 3) return;
            var refreshed = new TileGlowData(tick, duration, Math.Max(0f, distance), Math.Max(0f, radius))
                { CachedDepth = depth, NextDepthTick = tick + GeometryUpdateInterval };
            // Cooling affects gameplay even if the cosmetic frost cache is full.
            // Use this attack's strength, not the older profile kept for recharge.
            TileHeatManager.CoolByFrost(x, y, refreshed.GetChillStrength(tick));
            if (!exists) SeedFromFringe(x, y, tick, ref refreshed);
            if (exists && !existing.IsExpired(tick))
            {
                refreshed.PreserveStrongerChillFrom(existing, tick);
                refreshed.RampUpStartTick = existing.RampUpStartTick;
                refreshed.RampUpDuration = existing.RampUpDuration;
                refreshed.ContinueVisualFrom(existing, tick, depth);
                refreshed.DrawState = existing.DrawState;
                refreshed.DrawTick = existing.DrawTick;
                refreshed.MaterialDrawState = existing.MaterialDrawState;
                refreshed.MaterialDrawTick = existing.MaterialDrawTick;
                // Repeated attacks must not postpone geometry revalidation forever.
                refreshed.NextDepthTick = existing.NextDepthTick > tick
                    ? existing.NextDepthTick : tick + GeometryUpdateInterval;
            }
            RememberArtworkFrost(x, y, false, ref refreshed);
            glowingTiles[key] = refreshed;
            // DEBUG: the fringe is remembered here instead of by a 12 tick pass over
            // every frosted tile (UpdateAuthoritativeArtworkFrost).
            if (Diagnostics.ThermalRework.Enabled && Main.netMode != Terraria.ID.NetmodeID.MultiplayerClient)
                RememberFrostFringe(x, y, refreshed);
        }

        internal static void GetViewBounds(int margin, out int minX, out int minY, out int maxX, out int maxY)
        {
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 half = new Vector2(Math.Max(1, Main.screenWidth), Math.Max(1, Main.screenHeight)) * 0.5f;
            Vector2 center = Main.screenPosition + half;
            Vector2 extent = new Vector2(half.X / Math.Max(0.1f, Math.Abs(zoom.X)),
                half.Y / Math.Max(0.1f, Math.Abs(zoom.Y))) + new Vector2(margin);
            minX = Math.Max(0, (int)Math.Floor((center.X - extent.X) / 16f));
            minY = Math.Max(0, (int)Math.Floor((center.Y - extent.Y) / 16f));
            maxX = Math.Min(Main.maxTilesX - 1, (int)Math.Ceiling((center.X + extent.X) / 16f));
            maxY = Math.Min(Main.maxTilesY - 1, (int)Math.Ceiling((center.Y + extent.Y) / 16f));
        }

        private void UpdateGlowingTiles()
        {
            ExpireArtworkFrost(ThermalArtworkClock.Now);
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            int tick = (int)Main.GameUpdateCount;
            int previousSampleTick = lastVisualTick;
            SaveFringeHistory(previousSampleTick, tick);
            lastVisualTick = tick;
            tilesToRemove.Clear();
            visibleTiles.Clear();
            visibleTileIndices.Clear();
            edgeLights.Clear();
            shimmerTiles.Clear();
            NearbyFrost = 0f;
            lastGeometryChecks = 0;
            ClearBreathSources();
            lastMaxGeometryAge = 0;
            GetViewBounds(128, out int minX, out int minY, out int maxX, out int maxY);
            // DEBUG builds the picture over six ticks instead (IceFrostStaging.cs);
            // this one tick rebuild runs only with DEBUG off in game.
            bool fast = Diagnostics.ThermalRework.Enabled;
            CollectFrost(tick, new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1), 0, 1, -1);
            foreach (var key in tilesToRemove) glowingTiles.Remove(key);
            ApplyTileCapacityPressure(tick);
            CacheFringe(tick, previousSampleTick);
            // DEBUG: the dense index is ready before the material frames, which
            // read it for their nine neighbors instead of the dictionary.
            if (fast) RebuildVisibleGrid();
            CacheMaterialFrames(previousSampleTick, tick);
            UpdateWallGlows();
            CacheFogSources(previousSampleTick);
            if (!fast) RebuildVisibleGrid();
            FinishFrostRebuild(tick);
        }

        // Moves the frost in view to tick and lists it for drawing: every tile in
        // view whose row falls in rowGroup of rowGroups. Out of view, only its
        // lifetime and terrain are checked: all of it with offViewSlice -1, else
        // the fifth that matches offViewSlice, and none in a later row group.
        private static void CollectFrost(int tick, Rectangle view, int rowGroup, int rowGroups, int offViewSlice)
        {
            int minX = view.Left, minY = view.Top, maxX = view.Right - 1, maxY = view.Bottom - 1;
            Player player = Main.LocalPlayer;
            foreach (var entry in glowingTiles)
            {
                var key = entry.Key;
                bool inView = key.x >= minX && key.y >= minY && key.x <= maxX && key.y <= maxY;
                if (inView ? key.y % rowGroups != rowGroup
                    : offViewSlice >= 0 && (rowGroup != 0 || (key.x * 7 + key.y) % OffViewSlices != offViewSlice)) continue;
                TileGlowData data = entry.Value;
                if (data.IsExpired(tick))
                {
                    tilesToRemove.Add(key);
                    continue;
                }
                // A late-join snapshot can precede distant vanilla tile sections.
                if (!IsFrostSectionLoaded(key.x, key.y)) continue;
                if (!EligibleTile(key.x, key.y)) { tilesToRemove.Add(key); continue; }
                if (!inView)
                    continue;
                if (tick >= data.NextDepthTick)
                {
                    data.CachedDepth = GetBuriedDepth(key.x, key.y);
                    data.NextDepthTick = tick + GeometryUpdateInterval;
                    lastGeometryChecks++;
                }
                lastMaxGeometryAge = Math.Max(lastMaxGeometryAge,
                    GeometryUpdateInterval - (data.NextDepthTick - tick));
                Vector4 current = data.AdvanceVisual(tick, data.CachedDepth);
                // Recharge can advance the simulation between samples. Continue
                // from the last displayed target, not that newer simulation state.
                Vector4 previous = tick - data.DrawTick <= VisualUpdateInterval * 2
                    ? data.DrawState : Vector4.Zero;
                data.DrawState = current;
                data.DrawTick = tick;
                glowingTiles[key] = data;
                // If terrain was filled in, ease out the former surface, then retire it.
                if (data.CachedDepth >= 3 && current.W < 1f / 255f && previous.W < 1f / 255f)
                {
                    tilesToRemove.Add(key);
                    continue;
                }
                CacheBreathSource(key.x, key.y, current.W);
                if (player != null && player.active && !player.dead)
                {
                    float proximity = MathHelper.Clamp(1f - Vector2.Distance(player.Center,
                        new Vector2(key.x * 16f + 8f, key.y * 16f + 8f)) / FrostProximityRadius, 0f, 1f);
                    NearbyFrost = Math.Max(NearbyFrost, current.W * proximity);
                }
                int index = visibleTiles.Count;
                Tile terrain = Main.tile[key.x, key.y];
                int materialShape = IsTerrainSurface(key.x, key.y, 0)
                    ? terrain.IsHalfBlock ? 5 : (int)terrain.Slope : -1;
                visibleTileIndices.Add(key, index);
                visibleTiles.Add(new FrostDrawTile { X = key.x, Y = key.y, Depth = data.CachedDepth,
                    Previous = previous, Current = current,
                    PreviousCrest = FrostWave.Crest(key.x, key.y, tick - VisualUpdateInterval),
                    CurrentCrest = FrostWave.Crest(key.x, key.y, tick),
                    TerrainSurface = IsTerrainSurface(key.x, key.y, data.CachedDepth),
                    MaterialShape = materialShape, FogOffset = GetFogOffset(key.x, key.y) });
                if (data.CachedDepth == 0)
                {
                    shimmerTiles.Add(index);
                    // Stable spatial thinning keeps light locations steady, without a
                    // light source on every cell or selection that rotates and flickers.
                    if (visibleTiles[index].TerrainSurface && (key.x + key.y * 3) % 4 == 0
                        && edgeLights.Count < MaximumEdgeLights)
                        edgeLights.Add(index);
                }
            }
        }

        private static void FinishFrostRebuild(int tick)
        {
            VisualVersion++;
            geometryChecks += lastGeometryChecks;
            if (PerformanceProfiler.Enabled)
            {
                PerformanceProfiler.SetCounter(PerformanceCounter.FrostActiveTiles, glowingTiles.Count);
                PerformanceProfiler.SetCounter(PerformanceCounter.FrostVisibleTiles, visibleTiles.Count);
                PerformanceProfiler.SetCounter(PerformanceCounter.FrostEdgeLights, edgeLights.Count);
                PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostGeometryChecks, lastGeometryChecks);
            }
            if (tick >= nextDiagnosticTick)
            {
                nextDiagnosticTick = tick + 300;
                if (glowingTiles.Count > 0 || WallActiveCount > 0)
                    SariaDebug.LogSilent("IceTileFog", $"active={glowingTiles.Count}, visible={visibleTiles.Count}, "
                        + $"depthChecks={geometryChecks}, "
                        + $"maxDepthAge={lastMaxGeometryAge}, edgeLights={edgeLights.Count}, shimmers={shimmerSpawns}, "
                        + $"nativeTints={NativeTintCount}, materialDraws={FrostMaterialDrawCount}, oldDust={frostAccentSpawns}, snow2={oldSnowSpawns}, cold4={oldColdSpawns}, "
                        + $"snowfall={tileSnowSpawns}, snowNoAir={snowNoAir}, snowRejected={snowRejected}, "
                        + $"fringe={fringeCount}, walls={WallActiveCount}/{WallVisibleCount}, fogDraws={FogDrawCount}, "
                        + $"pressureFades={pressureTileFades}/{pressureWallFades}, "
                        + $"targets={TargetActiveTiles}/{TargetActiveWalls}.");
                pressureTileFades = pressureWallFades = 0;
                FogDrawCount = 0;
                geometryChecks = shimmerSpawns = frostAccentSpawns = 0;
                oldSnowSpawns = oldColdSpawns = tileSnowSpawns = snowNoAir = snowRejected = 0;
                NativeTintCount = 0;
                FrostMaterialDrawCount = 0;
            }
        }

        private static float MaterialOpacityAt(int x, int y)
        {
            int index;
            if (Diagnostics.ThermalRework.Enabled) { if (!TryVisibleIndex(x, y, out index)) return 0f; }
            else if (!visibleTileIndices.TryGetValue((x, y), out index)) return 0f;
            FrostDrawTile tile = visibleTiles[index];
            return tile.MaterialShape < 0 ? 0f : IceFrostMaterial.Opacity(tile.Current.W, tile.CurrentCrest);
        }

        private static void CacheMaterialFrames(int previousSampleTick, int tick)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostMaterialCache);
            // Shared edge/corner opacity targets are identical on both sides.
            // Preserve the previous DISPLAYED grid across membership and recharge,
            // rather than recomputing it from a newer neighbor simulation state.
            for (int i = 0; i < visibleTiles.Count; i++)
            {
                FrostDrawTile tile = visibleTiles[i];
                var key = (tile.X, tile.Y);
                glowingTiles.TryGetValue(key, out TileGlowData data);
                if (tile.MaterialShape < 0)
                {
                    // Replacing a block with excluded artwork displays no material.
                    // A subsequent restoration must not resurrect its older grid.
                    data.MaterialDrawState = default;
                    data.MaterialDrawTick = tick;
                    tile.PreviousMaterial = default;
                    tile.CurrentMaterial = default;
                    visibleTiles[i] = tile;
                    if (!tile.Fringe) glowingTiles[key] = data;
                    continue;
                }
                float center = MaterialOpacityAt(tile.X, tile.Y);
                float left = Math.Min(center, MaterialOpacityAt(tile.X - 1, tile.Y));
                float right = Math.Min(center, MaterialOpacityAt(tile.X + 1, tile.Y));
                float top = Math.Min(center, MaterialOpacityAt(tile.X, tile.Y - 1));
                float bottom = Math.Min(center, MaterialOpacityAt(tile.X, tile.Y + 1));
                tile.PreviousMaterial = data.MaterialDrawTick == previousSampleTick
                    && tick - data.MaterialDrawTick <= VisualUpdateInterval * 2
                    ? data.MaterialDrawState : default;
                if (fringeHistory.TryGetValue(key, out FrostDrawTile history))
                    tile.PreviousMaterial = history.CurrentMaterial;
                tile.CurrentMaterial = new IceFrostMaterial.Grid
                {
                    Center = center,
                    Edges = new Vector4(left, right, top, bottom),
                    Corners = new Vector4(
                        Math.Min(Math.Min(left, top), MaterialOpacityAt(tile.X - 1, tile.Y - 1)),
                        Math.Min(Math.Min(right, top), MaterialOpacityAt(tile.X + 1, tile.Y - 1)),
                        Math.Min(Math.Min(left, bottom), MaterialOpacityAt(tile.X - 1, tile.Y + 1)),
                        Math.Min(Math.Min(right, bottom), MaterialOpacityAt(tile.X + 1, tile.Y + 1)))
                };
                tile.MaterialSource = IceFrostMaterial.Source(tile.X, tile.Y, tile.MaterialShape);
                data.MaterialDrawState = tile.CurrentMaterial;
                data.MaterialDrawTick = tick;
                if (!tile.Fringe) glowingTiles[key] = data;
                visibleTiles[i] = tile;
            }
        }

        private static void SpawnAmbientShimmer(int tick)
        {
            if (ParticlesPaused || tick < nextShimmerTick || shimmerTiles.Count == 0) return;
            nextShimmerTick = tick + ShimmerInterval;
            // One global roll, then at most four exposed terrain/object candidates.
            if (!Main.rand.NextBool(2)) return;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                FrostDrawTile tile = visibleTiles[shimmerTiles[Main.rand.Next(shimmerTiles.Count)]];
                if (tile.Current.W < 0.3f || !EligibleTile(tile.X, tile.Y)) continue;
                if (!VisualDustLimiter.TryReserveColdDustSlot()) return;
                Dust shimmer = Dust.NewDustPerfect(new Vector2(tile.X * 16f + Main.rand.Next(16),
                    tile.Y * 16f + Main.rand.Next(16)), ModContent.DustType<IceShimmerDust>(),
                    Vector2.Zero, 0, default, Main.rand.NextFloat(0.65f, 1f));
                if (shimmer.active && shimmer.type == ModContent.DustType<IceShimmerDust>())
                {
                    shimmer.noGravity = true;
                    shimmerSpawns++;
                }
                return;
            }
        }

        // Retained unchanged for frozen gore and existing public consumers.
        public static Color GetGlowColor(float progress, float normalizedDistance)
        {
            // Phase timings - center tiles stay white much longer
            float whitePhaseEnd = MathHelper.Lerp(0.5f, 0.1f, normalizedDistance);
            float bluePhaseEnd = MathHelper.Lerp(0.75f, 0.45f, normalizedDistance);
            
            // Peak color by distance - center is pure white, edges start more blue
            float distSquared = normalizedDistance * normalizedDistance;
            Color peakColor = Color.Lerp(BrightWhite, LightBlue, distSquared);
            
            Color result;
            
            if (progress < whitePhaseEnd)
            {
                // White/bright phase
                float rampUpEnd = whitePhaseEnd * 0.15f;
                if (progress < rampUpEnd)
                {
                    // Very quick ramp from blue to peak
                    float t = progress / rampUpEnd;
                    t = t * t; // Ease in
                    result = Color.Lerp(MediumBlue, peakColor, t);
                }
                else
                {
                    // Hold at peak color
                    result = peakColor;
                }
            }
            else if (progress < bluePhaseEnd)
            {
                // Transition from peak to deep dark blue
                float t = (progress - whitePhaseEnd) / (bluePhaseEnd - whitePhaseEnd);
                t = t * t; // Ease out - slower start, faster end
                result = Color.Lerp(peakColor, DeepBlue, t);
            }
            else
            {
                // Fade from deep blue to transparent
                float t = (progress - bluePhaseEnd) / (1f - bluePhaseEnd);
                t = (float)Math.Sqrt(t); // Ease in - gradual fade
                result = Color.Lerp(DeepBlue, Color.Transparent, t);
            }
            
            return result;
        }

        public static int GetGlowingTileCount() => glowingTiles.Count;

        public static void ClearAllGlows()
        {
            VisualVersion++;
            ResetFrostStaging();
            ClearArtworkFrost();
            glowingTiles.Clear();
            tilesToRemove.Clear();
            visibleTiles.Clear();
            visibleTileIndices.Clear();
            visibleGridWidth = visibleGridHeight = 0;
            edgeLights.Clear();
            shimmerTiles.Clear();
            NearbyFrost = 0f;
            lastVisualTick = int.MinValue;
            frostBlendSpan = VisualUpdateInterval;
            lastServerFrostTick = int.MinValue;
            nextShimmerTick = nextFrostAccentTick = nextDiagnosticTick = 0;
            ClearTileParticles();
            ClearFringe();
            ClearFogSources();
            ClearWallGlows();
            ClearCapacityPressure();
            ClearBreathSources();
            geometryChecks = shimmerSpawns = frostAccentSpawns = 0;
            lastGeometryChecks = lastMaxGeometryAge = 0;
            NativeTintCount = 0;
            FrostMaterialDrawCount = 0;
            PerformanceProfiler.SetCounter(PerformanceCounter.FrostActiveTiles, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.FrostVisibleTiles, 0);
            PerformanceProfiler.SetCounter(PerformanceCounter.FrostEdgeLights, 0);
        }
    }
}
