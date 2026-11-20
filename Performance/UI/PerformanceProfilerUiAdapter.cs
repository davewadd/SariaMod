using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Performance.UI
{
    /// <summary>
    /// The dashboard's only dependency on the core profiler API. Snapshot
    /// conversion and text-facing names are throttled so drawing the profiler
    /// does not create a new source of per-frame allocation noise.
    /// </summary>
    internal static class PerformanceProfilerUiAdapter
    {
        private const double SnapshotRefreshSeconds = 0.25d;
        private const int TimedCaptureSeconds = 10;

        private static long _lastSnapshotTimestamp;
        internal static bool PsychicFocus { get; private set; }

        internal static void SetPsychicFocus(bool enabled)
        {
            PsychicFocus = enabled;
            _lastSnapshotTimestamp = 0;
        }

        internal static bool IsPsychicCategory(PerformanceCategory category) =>
            (category >= PerformanceCategory.LocatorVisualUpdate && category <= PerformanceCategory.PsychicPelletUpdate)
            || category >= PerformanceCategory.LocatorPelletSeparation && category < PerformanceCategory.HookshotDashDamage
            || category is PerformanceCategory.DustPhase or PerformanceCategory.DrawParticles
                or PerformanceCategory.DrawLighting or PerformanceCategory.DrawProjectiles
                or PerformanceCategory.FramePresentation;

        private static readonly PerformanceCounter[] PsychicCounterOrder =
        {
            PerformanceCounter.PsychicDebugMode,
            PerformanceCounter.ActiveSarias,
            PerformanceCounter.HostileNpcs,
            PerformanceCounter.OtherProjectiles,
            PerformanceCounter.PsychicTileCandidates,
            PerformanceCounter.PsychicTileSamples,
            PerformanceCounter.PsychicTileQuads,
            PerformanceCounter.PsychicFieldsActive,
            PerformanceCounter.PsychicFieldsMoving,
            PerformanceCounter.PsychicFieldsOpening,
            PerformanceCounter.PsychicFieldsClosing,
            PerformanceCounter.PsychicReserveActive,
            PerformanceCounter.PsychicReserveVisible,
            PerformanceCounter.PsychicReserveHeads,
            PerformanceCounter.PsychicReserveSamples,
            PerformanceCounter.PsychicReserveBatches,
            PerformanceCounter.PsychicReserveHiddenSegments,
            PerformanceCounter.PsychicPelletsActive,
            PerformanceCounter.LocatorVisiblePellets,
            PerformanceCounter.LocatorPelletLightningSuppressed,
            PerformanceCounter.LocatorPelletTrianglesSuppressed,
            PerformanceCounter.PsychicFlightPelletsActive,
            PerformanceCounter.PsychicOrbitPelletsActive,
            PerformanceCounter.LocatorShapeDustActive,
            PerformanceCounter.LocatorShapePointsActive,
            PerformanceCounter.LocatorLightningActive,
            PerformanceCounter.LocatorTriangleShapesActive,
            PerformanceCounter.LocatorShimmersActive,
            PerformanceCounter.LocatorRingShimmersActive,
            PerformanceCounter.PsychicBodiesActive,
            PerformanceCounter.PsychicGroupsActive,
            PerformanceCounter.PsychicStoredPellets,
            PerformanceCounter.PsychicHitVisualsActive,
            PerformanceCounter.PsychicImpactAnimations,
            PerformanceCounter.PsychicImpactCarriers,
            PerformanceCounter.PsychicSmallProjectiles,
            PerformanceCounter.LocatorTrailVertices,
            PerformanceCounter.LocatorTrailPrimitives,
            PerformanceCounter.LocatorTrailAlphaCalls,
            PerformanceCounter.LocatorShapePointsUpdated,
            PerformanceCounter.LocatorShapeSpritesSubmitted,
            PerformanceCounter.LocatorShapeLights,
            PerformanceCounter.LocatorHeadDraws,
            PerformanceCounter.LocatorFlightBatches,
            PerformanceCounter.LocatorOrbitBatches,
            PerformanceCounter.LocatorPelletSeparationSearches,
            PerformanceCounter.LocatorPelletTargetSearches,
            PerformanceCounter.LocatorPelletFieldSearches,
            PerformanceCounter.FieldPelletSpawnAttempts,
            PerformanceCounter.FieldPelletSentinelSpawns
        };

        private static readonly PerformanceCounter[] DisplayCounterOrder =
        {
            PerformanceCounter.PsychicDebugMode,
            PerformanceCounter.CameraZoomPermille,
            PerformanceCounter.CameraViewTilesWide,
            PerformanceCounter.CameraViewTilesHigh,
            PerformanceCounter.HeatTilesDrawnInImage,
            PerformanceCounter.ActiveSarias,
            PerformanceCounter.OtherProjectiles,
            PerformanceCounter.PsychicFieldsActive,
            PerformanceCounter.PsychicFieldsMoving,
            PerformanceCounter.PsychicFieldsOpening,
            PerformanceCounter.PsychicFieldsClosing,
            PerformanceCounter.PsychicReserveActive,
            PerformanceCounter.PsychicReserveVisible,
            PerformanceCounter.PsychicReserveHeads,
            PerformanceCounter.PsychicReserveSamples,
            PerformanceCounter.PsychicReserveBatches,
            PerformanceCounter.PsychicReserveHiddenSegments,
            PerformanceCounter.LocatorManualActive,
            PerformanceCounter.LocatorVisiblePellets,
            PerformanceCounter.LocatorPelletLightningSuppressed,
            PerformanceCounter.LocatorPelletTrianglesSuppressed,
            PerformanceCounter.LocatorSariaActive,
            PerformanceCounter.LocatorLoopActive,
            PerformanceCounter.LocatorShimmersActive,
            PerformanceCounter.LocatorRingShimmersActive,
            PerformanceCounter.PsychicPelletsCreated,
            PerformanceCounter.PsychicPelletsReleased,
            PerformanceCounter.PsychicRegroups,
            PerformanceCounter.PsychicPelletsRecovered,
            PerformanceCounter.PsychicBodiesActive,
            PerformanceCounter.PsychicGroupsActive,
            PerformanceCounter.PsychicPelletsActive,
            PerformanceCounter.PsychicStoredPellets,
            PerformanceCounter.LocatorDraws,
            PerformanceCounter.LocatorShapeDustActive,
            PerformanceCounter.LocatorShapePointsActive,
            PerformanceCounter.LocatorLightningActive,
            PerformanceCounter.LocatorTriangleShapesActive,
            PerformanceCounter.PsychicFlightPelletsActive,
            PerformanceCounter.PsychicOrbitPelletsActive,
            PerformanceCounter.PsychicHitVisualsActive,
            PerformanceCounter.PsychicImpactAnimations,
            PerformanceCounter.PsychicImpactCarriers,
            PerformanceCounter.PsychicSmallProjectiles,
            PerformanceCounter.LocatorShapePointsUpdated,
            PerformanceCounter.LocatorShapeSpritesSubmitted,
            PerformanceCounter.LocatorShapeLights,
            PerformanceCounter.LocatorHeadDraws,
            PerformanceCounter.LocatorFlightBatches,
            PerformanceCounter.LocatorOrbitBatches,
            PerformanceCounter.LocatorTrailAlphaCalls,
            PerformanceCounter.LocatorPelletSeparationSearches,
            PerformanceCounter.LocatorPelletTargetSearches,
            PerformanceCounter.LocatorPelletFieldSearches,
            PerformanceCounter.FieldPelletSpawnAttempts,
            PerformanceCounter.FieldPelletSentinelSpawns,
            PerformanceCounter.LocatorTrailVertices,
            PerformanceCounter.LocatorTrailPrimitives,
            PerformanceCounter.LocatorTrailFlushes,
            PerformanceCounter.LocatorTrianglesDrawn,
            PerformanceCounter.LocatorShimmersSpawned,
            PerformanceCounter.LocatorShimmersRejected,
            PerformanceCounter.LocatorOriginalDustSpawned,
            PerformanceCounter.LocatorOriginalDustRejected,
            PerformanceCounter.HookshotCollisionAttempts,
            PerformanceCounter.HookshotCollisionPixelSnaps,
            PerformanceCounter.HookshotCollisionContactFallbacks,
            PerformanceCounter.HookshotPlatformLatches,
            PerformanceCounter.HookshotCollisionAttachments,
            PerformanceCounter.HookshotRetracts,
            PerformanceCounter.HookshotTrailRecoveryAttempts,
            PerformanceCounter.HookshotTrailRecoverySuccesses,
            PerformanceCounter.HookshotTrailRecoveryFailures,
            PerformanceCounter.HookshotTrailRecoverySamples,
            PerformanceCounter.HookshotLastCollisionResolver,
            PerformanceCounter.SariaForm,
            PerformanceCounter.SariaFollowing,
            PerformanceCounter.SariaFollowTrailDots,
            PerformanceCounter.SariaFollowPathNodes,
            PerformanceCounter.SariaFollowTeleporting,
            PerformanceCounter.SariaPathSearches,
            PerformanceCounter.SariaPathFailures,
            PerformanceCounter.SariaPathExpandedNodes,
            PerformanceCounter.SariaPathNodeLimits,
            PerformanceCounter.SariaPathCacheHits,
            PerformanceCounter.SariaChannelAttack,
            PerformanceCounter.ReajActive,
            PerformanceCounter.BurningNpcs,
            PerformanceCounter.HeatedTiles,
            PerformanceCounter.VisibleHeatedTiles,
            PerformanceCounter.VisibleMoltenTiles,
            PerformanceCounter.HeatSpillTargets,
            PerformanceCounter.HeatContourRuns,
            PerformanceCounter.HeatSpriteSubmissions,
            PerformanceCounter.HeatTerrainMaterials,
            PerformanceCounter.HeatDistortionActive,
            PerformanceCounter.HeatDistortionPermille,
            PerformanceCounter.HeatVisualCells,
            PerformanceCounter.HeatArtworkCells,
            PerformanceCounter.HeatArtworkPersistentCells,
            PerformanceCounter.HeatBeamSamples,
            PerformanceCounter.HeatBandSources,
            PerformanceCounter.HeatBandNodes,
            PerformanceCounter.HeatBandDraws,
            PerformanceCounter.HeatTerrainDraws,
            PerformanceCounter.FrostActiveTiles,
            PerformanceCounter.FrostActiveWalls,
            PerformanceCounter.FrostVisibleTiles,
            PerformanceCounter.FrostVisibleWalls,
            PerformanceCounter.FrostGeometryChecks,
            PerformanceCounter.FrostMistSources,
            PerformanceCounter.FrostMaterialDraws,
            PerformanceCounter.FrostMistDraws,
            PerformanceCounter.FrostNativeTints,
            PerformanceCounter.FrostEdgeLights,
            PerformanceCounter.FrostParticleSpawns,
            PerformanceCounter.ThermalHeatCoats,
            PerformanceCounter.ThermalFrostCoats,
            PerformanceCounter.ThermalWallCoats,
            PerformanceCounter.ThermalCoatingFlushes,
            PerformanceCounter.ThermalCoatingCapSkips,
            PerformanceCounter.ThermalHeatCoatingRollovers,
            PerformanceCounter.ThermalFrostCoatingRollovers,
            PerformanceCounter.ThermalTileLookups,
            PerformanceCounter.TerrainTiles9Slice,
            PerformanceCounter.TerrainTiles4Slice,
            PerformanceCounter.PsychicObjectCoats,
            PerformanceCounter.PsychicWallCoats,
            PerformanceCounter.NpcBodyAnchorResolutions,
            PerformanceCounter.NpcBodyAnchorCandidatesScanned,
            PerformanceCounter.CorruptMindActive,
            PerformanceCounter.LinkCableActive,
            PerformanceCounter.ActiveNpcs,
            PerformanceCounter.HostileNpcs,
            PerformanceCounter.CharredNpcs,
            PerformanceCounter.ActiveProjectiles,
            PerformanceCounter.RovaBeams,
            PerformanceCounter.FlameProjectiles,
            PerformanceCounter.ActiveDust,
            PerformanceCounter.ActiveGore,
            PerformanceCounter.LethalVanillaHitEffects,
            PerformanceCounter.DeathDustGranted,
            PerformanceCounter.DeathDustSuppressed,
            PerformanceCounter.DeathGoreGranted,
            PerformanceCounter.DeathGoreSuppressed,
            PerformanceCounter.HeatedTileAdditions,
            PerformanceCounter.HeatedTileReheats,
            PerformanceCounter.HeatedTileExpirations,
            PerformanceCounter.VisualHeatRemovals,
            PerformanceCounter.OptimizedHeatIndexRebuilds,
            PerformanceCounter.HeatBufferGrowths,
            PerformanceCounter.HeatAtlasBuilds,
            PerformanceCounter.HeatAtlasValidationFailures,
            PerformanceCounter.MaskCacheEntries,
            PerformanceCounter.MaskCacheBytes,
            PerformanceCounter.MaskHits,
            PerformanceCounter.MaskMisses,
            PerformanceCounter.MaskBuilds,
            PerformanceCounter.MaskEvictions,
            PerformanceCounter.MaskPixelsRead,
            PerformanceCounter.ProjectileSlotsScanned,
            PerformanceCounter.NpcAnchorSlotsScanned,
            PerformanceCounter.NpcSlots
        };

        public static PerformanceUiSnapshot Snapshot { get; private set; } = PerformanceUiSnapshot.Empty;

        public static PerformanceScope MeasureUi()
        {
            return PerformanceProfiler.Measure(PerformanceCategory.PerformanceUI);
        }

        public static void Refresh(GameTime gameTime)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double refreshSeconds = PerformanceProfilerUIPanel.IsPanelOpen
                ? SnapshotRefreshSeconds
                : 1d;
            if (_lastSnapshotTimestamp != 0L
                && ElapsedSeconds(_lastSnapshotTimestamp, now) < refreshSeconds)
            {
                return;
            }

            _lastSnapshotTimestamp = now;
            var coreSnapshot = PerformanceProfiler.GetSnapshot();

            List<PerformanceUiTimingRow> timingRows = new List<PerformanceUiTimingRow>(coreSnapshot.Categories.Count);
            for (int index = 0; index < coreSnapshot.Categories.Count; index++)
            {
                var category = coreSnapshot.Categories[index];
                if (PsychicFocus && !IsPsychicCategory(category.Category)) continue;
                timingRows.Add(new PerformanceUiTimingRow(
                    category.DisplayName,
                    new PerformanceUiTimingStats(
                        category.Timing.CurrentMilliseconds,
                        category.Timing.AverageMilliseconds,
                        category.Timing.P95Milliseconds,
                        category.Timing.MaximumMilliseconds)));
            }

            timingRows.Sort(CompareTimingRows);

            PerformanceCounter[] counterOrder = PsychicFocus ? PsychicCounterOrder : DisplayCounterOrder;
            List<PerformanceUiCounter> counters = new List<PerformanceUiCounter>(counterOrder.Length);
            for (int orderIndex = 0; orderIndex < counterOrder.Length; orderIndex++)
            {
                PerformanceCounter desiredCounter = counterOrder[orderIndex];
                for (int counterIndex = 0; counterIndex < coreSnapshot.Counters.Count; counterIndex++)
                {
                    var counter = coreSnapshot.Counters[counterIndex];
                    if (counter.Counter != desiredCounter)
                        continue;
                    if (!PsychicFocus && desiredCounter >= PerformanceCounter.LocatorManualActive && counter.Value == 0)
                        continue;

                    string name = GetCounterName(counter.Counter);
                    if (counter.IsRate)
                        name += "/s";
                    counters.Add(new PerformanceUiCounter(name, counter.Value));
                    break;
                }
            }

            PerformanceUiHitchLevel hitchLevel = GetHitchLevel(
                coreSnapshot.FrameTiming.CurrentMilliseconds,
                coreSnapshot.UpdateTiming.CurrentMilliseconds);
            string hitchStatus = BuildHitchStatus(
                coreSnapshot.HasSamples,
                coreSnapshot.FrameTiming.CurrentMilliseconds,
                coreSnapshot.UpdateTiming.CurrentMilliseconds,
                coreSnapshot.HitchCount,
                coreSnapshot.LastHitchMilliseconds,
                hitchLevel);

            string recordingPath = coreSnapshot.LiveLogPath.Length > 0
                ? coreSnapshot.LiveLogPath
                : coreSnapshot.SessionLogPath;

            Snapshot = new PerformanceUiSnapshot(
                coreSnapshot.HasSamples,
                new PerformanceUiTimingStats(
                    coreSnapshot.FrameTiming.CurrentMilliseconds,
                    coreSnapshot.FrameTiming.AverageMilliseconds,
                    coreSnapshot.FrameTiming.P95Milliseconds,
                    coreSnapshot.FrameTiming.MaximumMilliseconds),
                new PerformanceUiTimingStats(
                    coreSnapshot.UpdateTiming.CurrentMilliseconds,
                    coreSnapshot.UpdateTiming.AverageMilliseconds,
                    coreSnapshot.UpdateTiming.P95Milliseconds,
                    coreSnapshot.UpdateTiming.MaximumMilliseconds),
                coreSnapshot.FramesPerSecond,
                coreSnapshot.UpdatesPerSecond,
                coreSnapshot.AllocatedBytesPerSecond,
                coreSnapshot.ManagedMemoryBytes,
                coreSnapshot.GenerationZeroCollections,
                coreSnapshot.GenerationOneCollections,
                coreSnapshot.GenerationTwoCollections,
                coreSnapshot.ProfilerOverheadMilliseconds,
                counters,
                timingRows,
                hitchLevel,
                hitchStatus,
                HookshotCollisionDiagnostics.Latest,
                HookshotCollisionDiagnostics.LatestMotion,
                HookshotCollisionDiagnostics.CaptureStatus,
                coreSnapshot.IsRecording,
                recordingPath,
                coreSnapshot.TelemetryError,
                coreSnapshot.LastCapturePath);
        }

    public static void Reset()
    {
        PerformanceProfiler.Reset();
        HookshotCollisionDiagnostics.Reset();
        ForceRefresh();
        }

        public static void Capture()
        {
            Capture(TimedCaptureSeconds);
        }

        public static void Capture(int seconds)
        {
            PerformanceProfiler.CaptureForSeconds(seconds);
            ForceRefresh();
        }

        public static void ToggleRecording()
        {
            SetRecording(!PerformanceProfiler.IsCaptureEnabled);
        }

        public static void SetRecording(bool enabled)
        {
            PerformanceProfiler.SetCaptureEnabled(enabled);
            ForceRefresh();
        }

        public static bool IsRecording => PerformanceProfiler.IsCaptureEnabled;

        public static string RecordingPath => PerformanceProfiler.RecordingPath ?? string.Empty;

    public static void Unload()
    {
        Snapshot = PerformanceUiSnapshot.Empty;
        HookshotCollisionDiagnostics.Reset();
        _lastSnapshotTimestamp = 0L;
        }

        private static void ForceRefresh()
        {
            _lastSnapshotTimestamp = 0L;
        }

        private static double ElapsedSeconds(long start, long end)
        {
            return (end - start) / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        private static int CompareTimingRows(PerformanceUiTimingRow left, PerformanceUiTimingRow right)
        {
            int maximumComparison = right.Timing.MaximumMilliseconds.CompareTo(left.Timing.MaximumMilliseconds);
            if (maximumComparison != 0)
                return maximumComparison;
            int currentComparison = right.Timing.CurrentMilliseconds.CompareTo(left.Timing.CurrentMilliseconds);
            if (currentComparison != 0)
                return currentComparison;
            return right.Timing.AverageMilliseconds.CompareTo(left.Timing.AverageMilliseconds);
        }

        private static PerformanceUiHitchLevel GetHitchLevel(double frameMilliseconds, double updateMilliseconds)
        {
            double worstMilliseconds = Math.Max(frameMilliseconds, updateMilliseconds);
            if (worstMilliseconds >= 33.333d)
                return PerformanceUiHitchLevel.Hitch;
            if (worstMilliseconds >= 25d)
                return PerformanceUiHitchLevel.Slow;
            return PerformanceUiHitchLevel.Normal;
        }

        private static string BuildHitchStatus(bool hasSamples, double frameMilliseconds, double updateMilliseconds, long hitchCount, double lastHitchMilliseconds, PerformanceUiHitchLevel level)
        {
            if (!hasSamples)
                return "waiting for samples";

            string prefix;
            if (level == PerformanceUiHitchLevel.Hitch)
                prefix = "detected";
            else if (level == PerformanceUiHitchLevel.Slow)
                prefix = "slow frame";
            else
                prefix = "clear";

            string status = prefix
                + ", frame " + frameMilliseconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ms"
                + ", update " + updateMilliseconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ms"
                + ", hitches " + hitchCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (hitchCount > 0L)
                status += ", last " + lastHitchMilliseconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ms";
            return status;
        }

        private static string GetCounterName(PerformanceCounter counter)
        {
            return counter switch
            {
                PerformanceCounter.LocatorManualActive => "Manual locators",
                PerformanceCounter.LocatorSariaActive => "Saria locators",
                PerformanceCounter.LocatorLoopActive => "Loop locators",
                PerformanceCounter.LocatorShimmersActive => "Locator loose shimmers",
                PerformanceCounter.LocatorRingShimmersActive => "Locator ring shimmers",
                PerformanceCounter.PsychicPelletsCreated => "Psychic pellets created",
                PerformanceCounter.PsychicPelletsReleased => "Psychic pellets released",
                PerformanceCounter.PsychicRegroups => "Psychic regroup events",
                PerformanceCounter.PsychicPelletsRecovered => "Psychic pellets recovered",
                PerformanceCounter.PsychicBodiesActive => "Psychic bodies",
                PerformanceCounter.PsychicGroupsActive => "Psychic groups",
                PerformanceCounter.PsychicPelletsActive => "Locator pellets",
                PerformanceCounter.PsychicStoredPellets => "Stored psychic pellets",
                PerformanceCounter.LocatorShapeDustActive => "Shape dust slots",
                PerformanceCounter.LocatorShapePointsActive => "Shape points",
                PerformanceCounter.LocatorLightningActive => "Lightning bolts",
                PerformanceCounter.LocatorTriangleShapesActive => "Triangle shapes",
                PerformanceCounter.PsychicFlightPelletsActive => "Flight pellets",
                PerformanceCounter.PsychicOrbitPelletsActive => "Orbit pellets",
                PerformanceCounter.PsychicHitVisualsActive => "Impact carriers and small projectiles",
                PerformanceCounter.PsychicImpactCarriers => "Impact carriers",
                PerformanceCounter.PsychicImpactAnimations => "Active impact animations",
                PerformanceCounter.PsychicSmallProjectiles => "Damaging small projectiles",
                PerformanceCounter.LocatorShapePointsUpdated => "Point updates",
                PerformanceCounter.LocatorShapeSpritesSubmitted => "Shape sprites",
                PerformanceCounter.LocatorShapeLights => "Shape lights",
                PerformanceCounter.LocatorHeadDraws => "Pellet heads",
                PerformanceCounter.LocatorFlightBatches => "Flight batches",
                PerformanceCounter.LocatorOrbitBatches => "Orbit batches",
                PerformanceCounter.LocatorTrailAlphaCalls => "Tail alpha calls",
                PerformanceCounter.LocatorPelletSeparationSearches => "Separation scans",
                PerformanceCounter.LocatorPelletTargetSearches => "Target searches",
                PerformanceCounter.LocatorPelletFieldSearches => "Field searches",
                PerformanceCounter.LocatorVisiblePellets => "Visible pellets",
                PerformanceCounter.PsychicDebugMode => "DEBUG mode (1 ON, 0 OFF)",
                PerformanceCounter.CameraZoomPermille => "Camera zoom (1000 is 100%)",
                PerformanceCounter.CameraViewTilesWide => "Tiles in view across",
                PerformanceCounter.CameraViewTilesHigh => "Tiles in view down",
                PerformanceCounter.HeatTilesDrawnInImage => "Heated tiles drawn in the fire image",
                PerformanceCounter.FieldPelletSpawnAttempts => "Field pellet spawn attempts",
                PerformanceCounter.PsychicReserveActive => "Barrier reserve visuals",
                PerformanceCounter.PsychicReserveVisible => "Visible reserve trails",
                PerformanceCounter.PsychicReserveHeads => "Visible reserve heads",
                PerformanceCounter.PsychicReserveSamples => "Reserve trail samples",
                PerformanceCounter.PsychicReserveBatches => "Reserve geometry submissions",
                PerformanceCounter.PsychicReserveHiddenSegments => "Offscreen reserve segments skipped",
                PerformanceCounter.PsychicFieldsActive => "Active psychic barriers",
                PerformanceCounter.ActiveSarias => "Active Sarias",
                PerformanceCounter.OtherProjectiles => "Other projectiles (excludes fields/Sarias)",
                PerformanceCounter.PsychicTileCandidates => "Tile candidates this update",
                PerformanceCounter.PsychicTileSamples => "Pink tile surface samples",
                PerformanceCounter.PsychicTileQuads => "Pink tile quads",
                PerformanceCounter.PsychicFieldsMoving => "Moving psychic barriers",
                PerformanceCounter.PsychicFieldsOpening => "Opening psychic barriers",
                PerformanceCounter.PsychicFieldsClosing => "Closing psychic barriers",
                PerformanceCounter.FieldPelletSentinelSpawns => "Field pellet attempts without a slot",
                PerformanceCounter.LocatorPelletLightningSuppressed => "Budgeted lightning skips",
                PerformanceCounter.LocatorPelletTrianglesSuppressed => "Budgeted triangle skips",
                PerformanceCounter.LocatorDraws => "Locator draws",
                PerformanceCounter.LocatorTrailVertices => "Locator tail vertices",
                PerformanceCounter.LocatorTrailPrimitives => "Locator tail triangles",
                PerformanceCounter.LocatorTrailFlushes => "Locator tail batch flushes",
                PerformanceCounter.LocatorTrianglesDrawn => "Locator original triangles",
                PerformanceCounter.LocatorShimmersSpawned => "Locator shimmers spawned",
                PerformanceCounter.LocatorShimmersRejected => "Locator shimmers rejected",
                PerformanceCounter.LocatorOriginalDustSpawned => "Locator original dust spawned",
                PerformanceCounter.LocatorOriginalDustRejected => "Locator original dust rejected",
                PerformanceCounter.ActiveNpcs => "NPCs",
                PerformanceCounter.NpcSlots => "NPC slots",
                PerformanceCounter.HostileNpcs => "Hostile",
                PerformanceCounter.BurningNpcs => "Burning",
                PerformanceCounter.CharredNpcs => "Charred",
                PerformanceCounter.ActiveProjectiles => "Projectiles",
                PerformanceCounter.RovaBeams => "Rova beams",
                PerformanceCounter.FlameProjectiles => "Flames",
                PerformanceCounter.ActiveDust => "Dust",
                PerformanceCounter.ActiveGore => "Gore",
                PerformanceCounter.LethalVanillaHitEffects => "Lethal hit effects",
                PerformanceCounter.DeathDustGranted => "Death dust granted",
                PerformanceCounter.DeathDustSuppressed => "Death dust suppressed",
                PerformanceCounter.DeathGoreGranted => "Death gore granted",
                PerformanceCounter.DeathGoreSuppressed => "Death gore suppressed",
                PerformanceCounter.HeatedTiles => "Heated tiles",
                PerformanceCounter.VisibleHeatedTiles => "Visible heat tiles",
                PerformanceCounter.VisibleMoltenTiles => "Visible molten tiles",
                PerformanceCounter.HeatSpillTargets => "Heat spill targets",
                PerformanceCounter.HeatContourRuns => "Heat contour runs",
                PerformanceCounter.HeatSpriteSubmissions => "Heat sprites",
                PerformanceCounter.HeatTerrainMaterials => "Heat materials",
                PerformanceCounter.HeatDistortionActive => "Heat distortion",
                PerformanceCounter.HeatDistortionPermille => "Distortion x1000",
                PerformanceCounter.HeatVisualCells => "Heat visual cells",
                PerformanceCounter.HeatArtworkCells => "Heat artwork cells",
                PerformanceCounter.HeatArtworkPersistentCells => "Heat lingering artwork cells",
                PerformanceCounter.HeatBeamSamples => "Heat beam samples",
                PerformanceCounter.HeatBandSources => "Heat band sources",
                PerformanceCounter.HeatBandNodes => "Heat band nodes",
                PerformanceCounter.HeatBandDraws => "Heat band quads",
                PerformanceCounter.HeatTerrainDraws => "Heat terrain quads",
                PerformanceCounter.FrostActiveTiles => "Frost active tiles",
                PerformanceCounter.FrostActiveWalls => "Frost active walls",
                PerformanceCounter.FrostVisibleTiles => "Frost visible tiles",
                PerformanceCounter.FrostVisibleWalls => "Frost visible walls",
                PerformanceCounter.FrostGeometryChecks => "Frost geometry checks",
                PerformanceCounter.FrostMistSources => "Frost mist sources",
                PerformanceCounter.FrostMaterialDraws => "Frost terrain quads",
                PerformanceCounter.FrostMistDraws => "Frost mist sprites",
                PerformanceCounter.FrostNativeTints => "Frost native tile tints",
                PerformanceCounter.FrostEdgeLights => "Frost edge light sources",
                PerformanceCounter.FrostParticleSpawns => "Frost emitted particles",
                PerformanceCounter.ThermalHeatCoats => "Thermal heat coats",
                PerformanceCounter.ThermalFrostCoats => "Thermal frost coats",
                PerformanceCounter.ThermalWallCoats => "Thermal wall coats",
                PerformanceCounter.ThermalCoatingFlushes => "Thermal coated flushes",
                PerformanceCounter.ThermalCoatingCapSkips => "Thermal coating cap skips",
                PerformanceCounter.ThermalHeatCoatingRollovers => "Thermal heat coating rollovers",
                PerformanceCounter.ThermalFrostCoatingRollovers => "Thermal frost coating rollovers",
                PerformanceCounter.ThermalTileLookups => "Thermal tile lookups",
                PerformanceCounter.TerrainTiles9Slice => "Terrain tiles drawn in 9 pieces",
                PerformanceCounter.TerrainTiles4Slice => "Terrain tiles drawn in 4 pieces",
                PerformanceCounter.PsychicObjectCoats => "Psychic object coats",
                PerformanceCounter.PsychicWallCoats => "Psychic wall coats",
                PerformanceCounter.HeatedTileAdditions => "Heat additions",
                PerformanceCounter.HeatedTileReheats => "Heat reheats",
                PerformanceCounter.HeatedTileExpirations => "Heat expirations",
                PerformanceCounter.VisualHeatRemovals => "Heat visual removals",
                PerformanceCounter.OptimizedHeatIndexRebuilds => "Heat index rebuilds",
                PerformanceCounter.HeatBufferGrowths => "Heat buffer growths",
                PerformanceCounter.HeatAtlasBuilds => "Heat atlas builds",
                PerformanceCounter.HeatAtlasValidationFailures => "Atlas validation failures",
                PerformanceCounter.MaskCacheEntries => "Masks",
                PerformanceCounter.MaskCacheBytes => "Mask alpha bytes",
                PerformanceCounter.MaskHits => "Mask hits",
                PerformanceCounter.MaskMisses => "Mask misses",
                PerformanceCounter.MaskBuilds => "Mask builds",
                PerformanceCounter.MaskEvictions => "Mask evictions",
                PerformanceCounter.MaskPixelsRead => "Mask pixels",
                PerformanceCounter.NpcBodyAnchorResolutions => "Body anchor resolutions",
                PerformanceCounter.NpcBodyAnchorCandidatesScanned => "Body anchor candidates",
                PerformanceCounter.ProjectileSlotsScanned => "Projectile scans",
                PerformanceCounter.NpcAnchorSlotsScanned => "Anchor scans",
                PerformanceCounter.HookshotCollisionAttempts => "Hook attempts",
                PerformanceCounter.HookshotCollisionPixelSnaps => "Hook pixel snaps",
                PerformanceCounter.HookshotCollisionContactFallbacks => "Hook contact fallbacks",
                PerformanceCounter.HookshotPlatformLatches => "Hook platform latches",
                PerformanceCounter.HookshotCollisionAttachments => "Hook attachments",
                PerformanceCounter.HookshotRetracts => "Hook retracts",
                PerformanceCounter.HookshotTrailRecoveryAttempts => "Hook recovery attempts",
                PerformanceCounter.HookshotTrailRecoverySuccesses => "Hook recovery successes",
                PerformanceCounter.HookshotTrailRecoveryFailures => "Hook recovery failures",
                PerformanceCounter.HookshotTrailRecoverySamples => "Hook recovery samples",
                PerformanceCounter.HookshotLastCollisionResolver => "Hook last resolver",
                PerformanceCounter.SariaForm => "Form",
                PerformanceCounter.SariaChannelAttack => "Attack",
                PerformanceCounter.ReajActive => "Reaj",
                PerformanceCounter.CorruptMindActive => "Corrupt Mind",
                PerformanceCounter.LinkCableActive => "Link Cable",
                _ => counter.ToString()
            };
        }
    }
}
