using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-04): the display field, walked from the view instead
    // of from every heated tile, and spread evenly over the ticks so no tick pays
    // for all of it. The originals spent 20 ms in one tick every 8 ticks at 58,000
    // heated tiles, on top of 8 ms every tick for the visual states.
    //  - Each tick one row in eight of the area around the view moves its visual
    //    states, collects its lights and surface tiles, and notes its glow
    //    strength in a grid. Tiles off screen cost nothing and catch up when the
    //    view reaches them.
    //  - When all eight groups are done (every 8 ticks, as before) the grid becomes
    //    the display field in one step, so the picture never shows a half walked
    //    state. The cell limit bounds the spreading, so this step stays small.
    //  - The artwork tint and the hazard bands rebuild every 16 ticks instead of
    //    8, blending over those 16. The artwork stamps a sixth of its seeds per
    //    tick into its build arrays and swaps in when done; neither of them
    //    runs on a tick that publishes the field.
    //  - The burial depth is kept in the state and rechecked every 30 ticks or so,
    //    the way frost keeps it, instead of being worked out once per tile.
    // A first build or a camera jump does everything at once, as the originals did.
    public partial class TileHeatManager
    {
        private const int HeatWalkGroups = HeatVisualRefreshInterval;
        private const int HeatSlowRefreshTicks = 16;
        private const int HeatArtworkStampTicks = 6;
        // A rebuild takes about 8 ticks to reach the screen, so a new one starts
        // 8 ticks after the last swapped in, keeping the 16 tick rhythm.
        private const int HeatArtworkRestartTicks = HeatSlowRefreshTicks - HeatWalkGroups;
        // Past the screen by more than the camera crosses between two rebuilds.
        private const float HeatLightMargin = 256f;
        // How little of the built margin may be left before the walk stops
        // spreading out and rebuilds at once.
        private const float HeatUrgentMargin = 64f;
        private const int HeatDepthRecheckTicks = 30;

        private struct HeatLightEntry
        {
            internal Vector2 Position;
            internal Vector3 Color;
        }

        private struct HeatSurfaceEntry
        {
            internal int X, Y;
            internal float Intensity, NormalizedDistance;
            internal Color HeatColor;
        }

        private struct HeatArtworkTransfer
        {
            internal int X, Y;
            internal float Value;
        }

        private struct HeatWalkCell
        {
            internal float Strength, Hazard;
            internal int Stamp;
        }

        private struct HeatSeedEntry
        {
            internal int X, Y;
            internal float Strength;
            internal ArtworkExposure Exposure;
        }

        private static readonly List<HeatLightEntry>[] heatLightGroups = CreateHeatWalkGroups<HeatLightEntry>();
        private static readonly List<HeatSurfaceEntry>[] heatSurfaceGroups = CreateHeatWalkGroups<HeatSurfaceEntry>();
        private static HeatWalkCell[] heatWalkCells = Array.Empty<HeatWalkCell>();
        // The last published walk, kept for HeatGlowAt while the next one fills.
        private static HeatWalkCell[] heatShownCells = Array.Empty<HeatWalkCell>();
        private static Rectangle heatShownArea;
        private static Rectangle heatWalkArea, heatWalkRisingArea;
        // The view's center tile when the walk began. The display field, the
        // artwork seeds and the hazard sources fill outward from it.
        private static Point heatWalkCenter;
        private static readonly Action<int, int> publishHeatCell = PublishHeatCell, copyHeatSeed = CopyHeatArtworkSeedAt;
        private static int heatWalkGroup = -1, heatWalkStart, heatWalkPublishTick, heatWalkLastTick = int.MinValue;

        private static readonly List<HeatHazardFogSource> pendingHeatHazardSources = new(MaximumHeatHazardFogSources);
        private static readonly List<HeatArtworkTransfer> heatArtworkTransfers = new();
        private static float[] heatSeedStrengths = Array.Empty<float>();
        private static ArtworkExposure[] heatSeedExposures = Array.Empty<ArtworkExposure>();
        private static int heatSeedLeft, heatSeedTop, heatSeedWidth, heatSeedHeight;
        private static readonly HeatSeedEntry[] heatStampSeeds = new HeatSeedEntry[MaximumHeatArtworkCells];
        private static int heatStampCount, heatStampNext = -1;

        private static byte[] heatRouteMask = Array.Empty<byte>(), heatRouteBack = Array.Empty<byte>();
        private static int heatRouteLeft, heatRouteTop, heatRouteWidth, heatRouteHeight;
        // Whether the walk marked any tile in each mask.
        private static bool heatRouteUsed, heatRouteBackUsed;
        private static int heatArtworkTick = int.MinValue, heatBandTick = int.MinValue;

        private static List<T>[] CreateHeatWalkGroups<T>()
        {
            var groups = new List<T>[HeatWalkGroups];
            for (int i = 0; i < groups.Length; i++) groups[i] = new List<T>();
            return groups;
        }

        internal static float HeatArtworkBlend => SlowHeatBlend(heatArtworkTick);
        internal static float HeatBandBlend => SlowHeatBlend(heatBandTick);

        private static float SlowHeatBlend(int builtTick) => !Diagnostics.ThermalRework.Enabled || builtTick == int.MinValue
            ? HeatVisualBlend
            : MathHelper.Clamp(((int)Main.GameUpdateCount - builtTick) / (float)HeatSlowRefreshTicks, 0f, 1f);

        // How strongly the tile's own heat shows (0 to 1) in the last published walk,
        // 0 with DEBUG off. Psychic tiles step aside for it (PsychicFieldTileVisuals).
        internal static float HeatGlowAt(int x, int y)
        {
            Rectangle area = heatShownArea;
            if (area.Width == 0 || !Diagnostics.ThermalRework.Enabled) return 0f;
            uint column = unchecked((uint)(x - area.Left)), row = unchecked((uint)(y - area.Top));
            if (column >= (uint)area.Width || row >= (uint)area.Height) return 0f;
            return heatShownCells[(int)row * area.Width + (int)column].Strength;
        }

        internal static bool HasHeatRoute => heatRouteUsed && heatRouteWidth != 0 && Diagnostics.ThermalRework.Enabled;

        // True for a heated tile the last walk saw. Buried tiles draw as one lit
        // piece, surface tiles as four. Terraria would draw both as nine once the
        // heat lights brighten them, the largest cost of its tile redraw.
        internal static bool TryGetHeatRoute(int x, int y, out bool buried)
        {
            buried = false;
            if (!HasHeatRoute) return false;
            uint column = unchecked((uint)(x - heatRouteLeft)), row = unchecked((uint)(y - heatRouteTop));
            if (column >= (uint)heatRouteWidth || row >= (uint)heatRouteHeight) return false;
            byte route = heatRouteMask[(int)row * heatRouteWidth + (int)column];
            buried = route >= 2;
            return route != 0;
        }

        private static void UpdateHeatVisualFieldFast()
        {
            int tick = (int)Main.GameUpdateCount;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatVisualCache);
            UpdateOptimizedViewBounds();
            // The states change here without the original's chunk index, which
            // rebuilds itself on this mismatch if DEBUG is turned off.
            optimizedIndexedVisualStateCount = -1;
            bool first = heatVisualTick == int.MinValue || tick < heatVisualTick
                || heatArtworkTick == int.MinValue || heatBandTick == int.MinValue;
            bool jump = !first && !HeatVisualBuiltCovers(0f);
            if (first || jump || !HeatVisualBuiltCovers(HeatUrgentMargin))
            {
                if (first || jump) heatStampNext = -1;
                BeginHeatWalk(tick, tick, jump);
                for (int group = 0; group < HeatWalkGroups; group++) WalkHeatRows(group, tick);
                PublishHeatWalk(tick, first || jump);
                heatWalkGroup = -1; heatWalkLastTick = tick; heatPublishWaits = 0;
                return;
            }
            // Picked up again after DEBUG was off: what was half done is old.
            if (tick - heatWalkLastTick != 1) { heatWalkGroup = -1; heatStampNext = -1; heatPublishWaits = 0; }
            if (heatWalkGroup < 0) BeginHeatWalk(tick, tick + HeatWalkGroups - 1, false);
            heatWalkLastTick = tick;
            if (heatWalkGroup < HeatWalkGroups) WalkHeatRows(heatWalkGroup++, tick);
            // DEBUG (2026-11-21): the publish, the artwork restart and the bands each wait
            // up to two ticks for a draw that does not redraw Terraria's tiles or walls
            // (TerrariaRedrawRhythm). The walk's 8 tick rhythm then keeps that place.
            bool quiet = !Diagnostics.ThermalRework.Third || !TerrariaRedrawRhythm.NextDrawIsBusy;
            if (heatWalkGroup == HeatWalkGroups)
            {
                if (!quiet && heatPublishWaits < MaximumHeatPublishWaits) { heatPublishWaits++; return; }
                heatPublishWaits = 0;
                PublishHeatWalk(tick, false);
                heatWalkGroup = -1;
                return;
            }
            if (heatStampNext >= 0) StampHeatArtworkSeeds(tick);
            else if (tick - heatArtworkTick >= HeatArtworkRestartTicks) { if (quiet || tick - heatArtworkTick >= HeatArtworkRestartTicks + MaximumHeatPublishWaits) BeginHeatArtworkStamp(); }
            else if (tick - heatBandTick >= HeatSlowRefreshTicks) { if (quiet || tick - heatBandTick >= HeatSlowRefreshTicks + MaximumHeatPublishWaits) RefreshHeatBandsFast(tick); }
        }

        private const int MaximumHeatPublishWaits = 2;
        private static int heatPublishWaits;

        private static void BeginHeatWalk(int tick, int publishTick, bool jump)
        {
            HeatVisualTileBounds(HeatVisualMarginDebug, out int minX, out int minY, out int maxX, out int maxY);
            heatWalkArea = new Rectangle(minX, minY, Math.Max(0, maxX - minX + 1), Math.Max(0, maxY - minY + 1));
            HeatVisualTileBounds(0f, out int screenMinX, out int screenMinY, out int screenMaxX, out int screenMaxY);
            heatWalkCenter = new Point((screenMinX + screenMaxX) / 2, (screenMinY + screenMaxY) / 2);
            heatWalkRisingArea = jump ? Rectangle.Empty
                : new Rectangle(screenMinX, screenMinY, screenMaxX - screenMinX + 1, screenMaxY - screenMinY + 1);
            heatWalkStart = tick; heatWalkPublishTick = publishTick; heatWalkGroup = 0;
            int cells = heatWalkArea.Width * heatWalkArea.Height;
            if (heatWalkCells.Length < cells) heatWalkCells = new HeatWalkCell[cells];
            else Array.Clear(heatWalkCells, 0, cells);
            if (heatRouteBack.Length < cells) heatRouteBack = new byte[cells];
            else Array.Clear(heatRouteBack, 0, cells);
            heatRouteBackUsed = false;
            heatWalkDense = Diagnostics.ThermalRework.Second;
            if (heatWalkDense) BeginHeatGlow(cells);
        }

        private static void WalkHeatRows(int group, int tick)
        {
            heatLightGroups[group].Clear(); heatSurfaceGroups[group].Clear();
            if (heatedTiles == null || heatedTiles.Count == 0) return;
            Rectangle area = heatWalkArea;
            // By world row, so a row keeps its group as the view moves and its
            // lights are always replaced by its own group.
            for (int y = area.Top + (group - area.Top & HeatWalkGroups - 1); y < area.Bottom; y += HeatWalkGroups)
            for (int x = area.Left; x < area.Right; x++)
                WalkHeatCell(x, y, group, tick);
        }

        private static void WalkHeatCell(int x, int y, int group, int tick)
        {
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile || (!IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile))) return;
            var key = (x, y);
            if (!heatedTiles.TryGetValue(key, out TileHeatData data) || !IsHeatSectionLoaded(x, y)) return;
            ref VisualHeatState state = ref CollectionsMarshal.GetValueRefOrAddDefault(visualHeatStates, key, out bool had);
            float target = GetHeatIntensity(data, tick);
            // Inside the rising area a new state is new heat in plain view and
            // rises from nothing. Anywhere else it is a tile the view has only now
            // reached, so it starts where the heat already is, as if followed all along.
            if (!had && !heatWalkRisingArea.Contains(x, y))
            {
                state = new VisualHeatState(target, data.NormalizedDistance, target > MoltenVisualThreshold ? 1f : 0f);
                state.Tick = tick;
            }
            else AdvanceHeatVisualState(ref state, data, target, had, tick);
            if (!had || tick >= state.NextDepthTick)
            {
                state.Depth = (byte)GetBuriedDepth(x, y);
                // Spread over tiles, so a large field does not recheck in one tick.
                state.NextDepthTick = tick + HeatDepthRecheckTicks + (x * 7 + y * 13 & 15);
            }
            int depth = state.Depth;
            int index = (y - heatWalkArea.Top) * heatWalkArea.Width + x - heatWalkArea.Left;
            // 1 at the surface, then one more per tile of burial, up to 4.
            heatRouteBack[index] = (byte)(Math.Min(depth, 3) + 1);
            heatRouteBackUsed = true;
            CollectHeatLight(x, y, data, target, depth, group, tick);
            ref HeatWalkCell cell = ref heatWalkCells[index];
            cell.Stamp = data.ArtworkStamp;
            cell.Strength = HeatVisualStrength(state, depth, x, y);
            if (depth == 0 && target >= HeatDamageIntensityThreshold)
            {
                float fade = Math.Clamp((target - HeatDamageIntensityThreshold) / 0.12f, 0f, 1f);
                cell.Hazard = target * fade * fade * (3f - 2f * fade) * Math.Clamp(state.Reveal, 0f, 1f);
            }
            if (heatWalkDense) StampHeatGlow(x, y, cell.Strength);
        }

        // As far as the original per tick lerp would have moved it in that many
        // ticks, toward where the heat is now.
        private static void AdvanceHeatVisualState(ref VisualHeatState state, in TileHeatData data, float target, bool had, int tick)
        {
            float distance = data.NormalizedDistance;
            int elapsed = tick - (had ? state.Tick : data.StartTick);
            if (!had) state = new VisualHeatState(0f, distance, 0f);
            state.Tick = tick;
            if (elapsed <= 0) return;
            float rate = target > state.Intensity
                ? had && target >= HeatDamageIntensityThreshold ? VisualHeatReheatRiseRate : VisualHeatRiseRate
                : VisualHeatFallRate;
            state.Intensity = target + (state.Intensity - target) * Remaining(rate, elapsed);
            state.NormalizedDistance = distance < state.NormalizedDistance
                ? distance : distance + (state.NormalizedDistance - distance) * Remaining(VisualHeatFallRate, elapsed);
            float revealTarget = target > MoltenVisualThreshold ? 1f : 0f;
            float revealRate = revealTarget > state.Reveal ? MathHelper.Lerp(0.12f, 0.07f, distance) : 0.045f;
            state.Reveal = revealTarget + (state.Reveal - revealTarget) * Remaining(revealRate, elapsed);
        }

        private static float Remaining(float rate, int ticks) => ticks == 8 ? Pow8(1f - rate) : MathF.Pow(1f - rate, ticks);

        private static float Pow8(float value)
        {
            float squared = value * value, fourth = squared * squared;
            return fourth * fourth;
        }

        private static void CollectHeatLight(int x, int y, in TileHeatData data, float intensity, int depth, int group, int tick)
        {
            if (!IsHeatTileOnScreen(new Vector2(x * 16f, y * 16f) - Main.screenPosition, HeatLightMargin)) return;
            float molten = GetMoltenVisualStrength(intensity);
            Color emitted = Color.Lerp(MoltenBodyRed, LavaRed, molten);
            float multiplier = depth >= 2 ? 0.3f : depth == 1 ? 0.8f : MathHelper.Lerp(0.8f, 1.65f, molten);
            heatLightGroups[group].Add(new HeatLightEntry
            {
                Position = new Vector2(x * 16f + 8f, y * 16f + 8f),
                Color = emitted.ToVector3() * intensity * multiplier
            });
            if (depth != 0 || intensity <= 0.3f || !HasAirAbove(x, y)) return;
            float distance = data.NormalizedDistance;
            heatSurfaceGroups[group].Add(new HeatSurfaceEntry
            {
                X = x, Y = y, Intensity = intensity, NormalizedDistance = distance,
                HeatColor = GetHeatColor(data.GetProgress(tick), distance)
            });
        }

        // All at the tick the field will carry, so a publish has one shimmer phase.
        private static float HeatVisualStrength(in VisualHeatState state, int depth, int x, int y)
        {
            float strength = GetMoltenVisualOpacity(state.Intensity) * state.Reveal
                * GetSpatialVisualFade(state.NormalizedDistance) * (depth >= 2 ? 0.28f : depth == 1 ? 0.62f : 1f);
            return strength * (0.94f + MathF.Sin(heatWalkPublishTick * 0.035f + x * 0.17f + y * 0.11f) * 0.06f);
        }

        private static void PublishHeatWalk(int tick, bool allLayers)
        {
            FadeUnvisitedHeatStates(tick);
            if (heatWalkDense) { PublishHeatWalkDense(tick, allLayers); return; }
            // The glow grid no longer matches what is published.
            heatGlowTick = int.MinValue;
            (heatVisualPrevious, heatVisualCurrent) = (heatVisualCurrent, heatVisualPrevious);
            heatVisualCurrent.Clear(); heatMaterialCells.Clear();
            heatVisualTick = tick;
            heatVisualCamera = new Point((int)Main.screenPosition.X / 16, (int)Main.screenPosition.Y / 16);
            Rectangle area = heatVisualBuilt = heatWalkArea;
            (heatRouteMask, heatRouteBack) = (heatRouteBack, heatRouteMask);
            heatRouteUsed = heatRouteBackUsed;
            heatRouteLeft = area.Left; heatRouteTop = area.Top; heatRouteWidth = area.Width; heatRouteHeight = area.Height;
            PrepareHeatSeeds(area);
            pendingHeatHazardSources.Clear();
            BeginHeatVisualBuild(area.Left, area.Top, area.Right - 1, area.Bottom - 1);
            try
            {
                // Outward from the player, so when a limit is reached it is the
                // furthest cells that go without, whatever the zoom. Filling
                // from the top row down, the band moved to tiles away from the
                // player as the view widened (the user, 2026-11-07).
                ForEachRing(area, heatWalkCenter, publishHeatCell);
                if (allLayers)
                {
                    BeginHeatArtworkStamp();
                    while (heatStampNext >= 0) StampHeatArtworkSeeds(tick);
                }
                foreach (HeatArtworkTransfer transfer in heatArtworkTransfers)
                    if (area.Contains(transfer.X, transfer.Y))
                        AddHeatVisualSample(transfer.X, transfer.Y, transfer.Value);
            }
            finally { FinishHeatVisualBuild(); }
            if (allLayers) RefreshHeatBandsFast(tick);
            CacheHeatMaterialCells();
            (heatShownCells, heatWalkCells) = (heatWalkCells, heatShownCells);
            heatShownArea = area;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatVisualCells, heatVisualCurrent.Count);
            LogHeatVisualSample(tick);
        }

        // DEBUG: the same publish with the glow in a grid (HeatVisualDense.cs).
        private static void PublishHeatWalkDense(int tick, bool allLayers)
        {
            int previousPublishTick = heatVisualTick;
            heatVisualCurrent.Clear(); heatVisualPrevious.Clear();
            heatVisualTick = tick;
            heatVisualCamera = new Point((int)Main.screenPosition.X / 16, (int)Main.screenPosition.Y / 16);
            Rectangle area = heatVisualBuilt = heatWalkArea;
            (heatRouteMask, heatRouteBack) = (heatRouteBack, heatRouteMask);
            heatRouteUsed = heatRouteBackUsed;
            heatRouteLeft = area.Left; heatRouteTop = area.Top; heatRouteWidth = area.Width; heatRouteHeight = area.Height;
            PrepareHeatSeeds(area);
            pendingHeatHazardSources.Clear();
            // The hazard sources and artwork seeds still have limits, so they
            // still fill outward from the player.
            if (heatedTiles?.Count > 0 || visualHeatStates.Count != 0) ForEachRing(area, heatWalkCenter, publishHeatCell);
            if (allLayers)
            {
                BeginHeatArtworkStamp();
                while (heatStampNext >= 0) StampHeatArtworkSeeds(tick);
            }
            foreach (HeatArtworkTransfer transfer in heatArtworkTransfers)
                RaiseHeatGlow(transfer.X, transfer.Y, transfer.Value);
            if (allLayers) RefreshHeatBandsFast(tick);
            PublishHeatGlow(tick, previousPublishTick);
            (heatShownCells, heatWalkCells) = (heatWalkCells, heatShownCells);
            heatShownArea = area;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatVisualCells, heatGlowCells);
            LogHeatVisualSample(tick);
        }

        // Every cell of the area once, in square rings out from the center.
        private static void ForEachRing(Rectangle area, Point center, Action<int, int> visit)
        {
            if (area.Width <= 0 || area.Height <= 0) return;
            int cx = Math.Clamp(center.X, area.Left, area.Right - 1), cy = Math.Clamp(center.Y, area.Top, area.Bottom - 1);
            int reach = Math.Max(Math.Max(cx - area.Left, area.Right - 1 - cx), Math.Max(cy - area.Top, area.Bottom - 1 - cy));
            for (int r = 0; r <= reach; r++)
            {
                int top = cy - r, bottom = cy + r;
                int left = Math.Max(cx - r, area.Left), right = Math.Min(cx + r, area.Right - 1);
                bool hasTop = top >= area.Top, hasBottom = r > 0 && bottom < area.Bottom;
                for (int x = left; x <= right; x++)
                {
                    if (hasTop) visit(x, top);
                    if (hasBottom) visit(x, bottom);
                }
                int first = Math.Max(top + 1, area.Top), last = Math.Min(bottom - 1, area.Bottom - 1);
                bool hasLeft = cx - r >= area.Left, hasRight = r > 0 && cx + r < area.Right;
                for (int y = first; y <= last; y++)
                {
                    if (hasLeft) visit(cx - r, y);
                    if (hasRight) visit(cx + r, y);
                }
            }
        }

        private static void PrepareHeatSeeds(Rectangle area)
        {
            heatSeedLeft = area.Left / 2; heatSeedTop = area.Top / 2;
            heatSeedWidth = area.Width == 0 ? 0 : (area.Right - 1) / 2 - heatSeedLeft + 1;
            heatSeedHeight = area.Height == 0 ? 0 : (area.Bottom - 1) / 2 - heatSeedTop + 1;
            int seeds = heatSeedWidth * heatSeedHeight;
            if (heatSeedStrengths.Length < seeds)
            {
                heatSeedStrengths = new float[seeds];
                heatSeedExposures = new ArtworkExposure[seeds];
            }
            else
            {
                Array.Clear(heatSeedStrengths, 0, seeds);
                Array.Clear(heatSeedExposures, 0, seeds);
            }
        }

        private static void PublishHeatCell(int x, int y)
        {
            Rectangle area = heatWalkArea;
            HeatWalkCell cell = heatWalkCells[(y - area.Top) * area.Width + x - area.Left];
            if (cell.Hazard > 1f / 255f && pendingHeatHazardSources.Count < MaximumHeatHazardFogSources)
                pendingHeatHazardSources.Add(new HeatHazardFogSource { X = x, Y = y, Strength = cell.Hazard });
            float strength = cell.Strength;
            if (strength <= 1f / 255f) return;
            int seed = (y / 2 - heatSeedTop) * heatSeedWidth + x / 2 - heatSeedLeft;
            heatSeedStrengths[seed] = Math.Max(heatSeedStrengths[seed], strength);
            heatSeedExposures[seed].Add(strength, cell.Stamp, 0, false);
            // DEBUG: the glow was spread as each tile was walked.
            if (heatWalkDense) return;
            // Once the cell limit is reached a later tile could only brighten a
            // cell it overlaps along that edge, so the spreading stops here.
            if (heatVisualBuildActive && heatVisualBuildCount >= MaximumHeatVisualCells) return;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int nx = x + dx, ny = y + dy;
                float value = strength * heatFringeWeights[(dy + 2) * 5 + dx + 2];
                if (nx < area.Left || nx >= area.Right || ny < area.Top || ny >= area.Bottom || value <= 1f / 255f) continue;
                AddHeatVisualSample(nx, ny, value);
            }
        }

        // What the walk did not reach: tiles no longer heated keep their fading
        // glow until it is gone. Anything outside the walked area leaves; its state
        // is cheap to make again if the tile comes back into view.
        private static void FadeUnvisitedHeatStates(int tick)
        {
            visualStatesToRemove.Clear();
            Rectangle area = heatWalkArea;
            foreach (var kvp in visualHeatStates)
            {
                if (kvp.Value.Tick >= heatWalkStart) continue;
                int x = kvp.Key.x, y = kvp.Key.y;
                if (!area.Contains(x, y)) { visualStatesToRemove.Add(kvp.Key); continue; }
                ref VisualHeatState state = ref CollectionsMarshal.GetValueRefOrNullRef(visualHeatStates, kvp.Key);
                if (heatedTiles != null && heatedTiles.ContainsKey(kvp.Key) && !IsHeatSectionLoaded(x, y)) { state.Tick = tick; continue; }
                int elapsed = Math.Max(0, tick - state.Tick);
                state.Tick = tick;
                state.Intensity *= Remaining(VisualHeatFallRate, elapsed);
                state.Reveal *= Remaining(0.045f, elapsed);
                if (state.Intensity <= VisualHeatRemovalThreshold) { visualStatesToRemove.Add(kvp.Key); continue; }
                if (!CanDrawHeatAt(x, y)) continue;
                Tile tile = Main.tile[x, y];
                if (!IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile)) continue;
                ref HeatWalkCell cell = ref heatWalkCells[(y - area.Top) * area.Width + x - area.Left];
                cell.Strength = HeatVisualStrength(state, state.Depth, x, y);
                cell.Stamp = int.MinValue;
                if (heatWalkDense) StampHeatGlow(x, y, cell.Strength);
            }
            for (int i = 0; i < visualStatesToRemove.Count; i++)
                if (visualHeatStates.Remove(visualStatesToRemove[i]))
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.VisualHeatRemovals);
        }

        // BuildHeatArtworkField's work, with the stamping spread over ticks into
        // the build arrays while the last field stays on screen. The arrays are
        // marked active only while a call here fills them, because a draw that
        // finds them active stops using its sample cache.
        private static void BeginHeatArtworkStamp()
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkBuild);
            Rectangle built = heatVisualBuilt;
            int left = built.Left / 2, top = built.Top / 2, right = (built.Right - 1) / 2, bottom = (built.Bottom - 1) / 2;
            heatArtworkBeamSamples = heatArtworkBeams = 0;
            if (lastAuthorityArtworkExpireTick != ThermalArtworkClock.Now)
                ExpireHeatArtworkHistory(ThermalArtworkClock.Now);
            BeginHeatArtworkBuildArrays(left, top, right, bottom);
            AddLiveBeamArtwork(left, top, right, bottom);
            RestoreHeatArtworkHistory(left, top, right, bottom);
            heatArtworkBuildActive = false;
            // Outward from the player, as the walk does, for the same reason.
            heatStampCount = 0;
            ForEachRing(new Rectangle(heatSeedLeft, heatSeedTop, heatSeedWidth, heatSeedHeight),
                new Point(heatWalkCenter.X / 2, heatWalkCenter.Y / 2), copyHeatSeed);
            heatStampNext = 0;
        }

        private static void CopyHeatArtworkSeedAt(int x, int y) => CopyHeatArtworkSeed(x - heatSeedLeft, y - heatSeedTop);

        private static void CopyHeatArtworkSeed(int column, int row)
        {
            int seed = row * heatSeedWidth + column;
            float strength = heatSeedStrengths[seed];
            if (strength <= 0f || heatStampCount >= MaximumHeatArtworkCells) return;
            heatStampSeeds[heatStampCount++] = new HeatSeedEntry
            {
                X = column + heatSeedLeft, Y = row + heatSeedTop,
                Strength = strength, Exposure = heatSeedExposures[seed]
            };
        }

        private static void StampHeatArtworkSeeds(int tick)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkBuild);
            int end = Math.Min(heatStampCount, heatStampNext + (heatStampCount + HeatArtworkStampTicks - 1) / HeatArtworkStampTicks);
            int left = heatArtworkBuildLeft, top = heatArtworkBuildTop;
            int right = left + heatArtworkBuildWidth - 1, bottom = top + heatArtworkBuildHeight - 1;
            for (; heatStampNext < end; heatStampNext++)
            {
                ref HeatSeedEntry seed = ref heatStampSeeds[heatStampNext];
                foreach (var sample in heatArtworkTerrainKernel)
                {
                    int x = seed.X + sample.x, y = seed.Y + sample.y;
                    if (x < left || x > right || y < top || y > bottom) continue;
                    float value = seed.Exposure.Strength * sample.falloff, newest = seed.Exposure.NewestStrength * sample.falloff;
                    bool hasValue = !(value <= 1f / 255f), hasNewest = !(newest <= 1f / 255f);
                    if (hasValue || hasNewest)
                        StoreHeatArtworkBuildPair(x, y, value, seed.Exposure.Tick, newest, seed.Exposure.NewestTick, hasValue, hasNewest);
                }
            }
            if (heatStampNext < heatStampCount) return;
            heatStampNext = -1;
            // Finished: this is the moment BeginHeatArtworkSample stands for.
            InvalidateHeatArtworkSamples();
            (heatArtworkPrevious, heatArtworkCurrent) = (heatArtworkCurrent, heatArtworkPrevious);
            (previousHeatArtworkTicks, heatArtworkTicks) = (heatArtworkTicks, previousHeatArtworkTicks);
            heatArtworkCurrent.Clear(); heatArtworkTicks.Clear();
            heatArtworkTick = tick;
            heatArtworkBuildActive = true;
            CommitHeatArtworkBuildCache();
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatArtworkCells, heatArtworkCurrent.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatBeamSamples, heatArtworkBeamSamples);
            // TransferHeatArtwork's work, kept for the publishes until the next one.
            Rectangle built = heatVisualBuilt;
            heatArtworkTransfers.Clear();
            foreach (var node in heatArtworkCurrent)
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int x = node.Key.x * 2 + dx, y = node.Key.y * 2 + dy;
                if (!built.Contains(x, y) || !CanDrawHeatAt(x, y)) continue;
                if (!IsHeatMaterialTile(Main.tile[x, y])) continue;
                float value = SampleCurrentLayerHeatArtwork(x, y, TileGlowManager.GetArtworkFrostTick(x, y, false));
                if (value > 1f / 255f) heatArtworkTransfers.Add(new HeatArtworkTransfer { X = x, Y = y, Value = value * 0.55f });
            }
        }

        private static void RefreshHeatBandsFast(int tick)
        {
            BeginHeatHazardFogSample();
            heatBandTick = tick;
            heatHazardFogSources.AddRange(pendingHeatHazardSources);
            FinishHeatHazardFogSample();
        }

        private static void ClearHeatVisualSweep()
        {
            for (int group = 0; group < HeatWalkGroups; group++)
            {
                heatLightGroups[group].Clear();
                heatSurfaceGroups[group].Clear();
            }
            heatRouteWidth = heatRouteHeight = heatSeedWidth = heatSeedHeight = heatSweepKeyCount = heatStampCount = 0;
            heatWalkArea = heatWalkRisingArea = heatShownArea = Rectangle.Empty;
            pendingHeatHazardSources.Clear(); heatArtworkTransfers.Clear();
            heatWalkGroup = heatStampNext = -1;
            ClearHeatGlow();
            ClearMoltenNative();
            heatArtworkTick = heatBandTick = lastHeatSweepTick = heatWalkLastTick = int.MinValue;
        }
    }
}
