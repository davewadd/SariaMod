using System;
using System.Collections.Generic;

namespace SariaMod.Performance
{
    /// <summary>
    /// Fixed timing buckets keep the hot measurement path free of string lookups
    /// and per-call allocations.
    /// </summary>
    public enum PerformanceCategory
    {
        FullUpdate,
        PlayersPhase,
        NpcsPhase,
        ProjectilesPhase,
        GorePhase,
        ItemsPhase,
        DustPhase,
        WorldPhase,
        SpawnSystem,
        SpawnRefresh,
        NpcCheckActive,
        NpcAggroScan,
        GlobalProjectileAI,
        ProjectileReflectionScan,
        BurningUpdate,
        BurningFlameDraw,
        FireMaskLookup,
        FireMaskBuild,
        TextureReadback,
        RovaBeamAI,
        RovaBeamDraw,
        RovaBeamTileScan,
        RovaBeamHits,
        FlameAI,
        FlameDraw,
        FlameHits,
        FlameTileCollision,
        TileHeatApply,
        TileHeatUpdate,
        TileHeatDraw,
        TileHeatCollision,
        CharredUpdate,
        BurnedGoreUpdate,
        BurnedGoreDraw,
        BurnedGoreTracking,
        VanillaDeathEffects,
        Unattributed,
        PerformanceUI,
        PerformanceLogger,
        PlayerBurningFlameDraw,
        TileHeatVisiblePlan,
        TileHeatSpillBuild,
        TileHeatDynamicDetails,
        TileHeatAlphaSubmit,
        TileHeatAlphaEnd,
        TileHeatAdditiveSubmit,
        TileHeatAdditiveEnd,
        TileHeatOverheatUpdate,
        TileHeatHeatedTilesUpdate,
        TileHeatVisualStatesUpdate,
        TileHeatFieldUpdate,
        TileHeatEffectsUpdate,
        TileHeatScreenUpdate,
        // Append only: telemetry indexes from older captures must remain stable.
        HeatVisualCache,
        HeatArtworkBuild,
        HeatArtworkPersistence,
        HeatHazardBandBuild,
        HeatTerrainDraw,
        HeatTerrainFoundation,
        HeatTerrainRelief,
        HeatTerrainFlush,
        HeatHazardBandDraw,
        HeatHazardBandFlush,
        HeatVignetteDraw,
        FrostApply,
        FrostUpdate,
        FrostVisualCache,
        FrostWallCache,
        FrostMaterialCache,
        FrostMistCache,
        FrostLighting,
        FrostParticles,
        FrostBreath,
        FrostMaterialDraw,
        FrostMaterialFlush,
        FrostNativeLighting,
        FrostMistDraw,
        FrostScreenUpdate,
        FrostVignetteDraw,
        ThermalSpriteCoating,
        ThermalSpriteFlush,
        NpcAI,
        NpcVanillaAI,
        ProjectileAI,
        ProjectileVanillaAI,
        NpcHitEffect,
        NpcDeathCheck,
        ProjectileKill,
        SariaNpcAI,
        SariaNpcHitEffect,
        SariaNpcKill,
        SariaAI,
        SariaSound,
        SariaFollowTrail,
        SariaFollowRoute,
        SariaPathfinding,
        SariaFollowSteering,
        SariaFollowRecovery,
        SariaFollowSurfaces,
        SariaFollowRemote,
        SariaFollowValidation,
        LocatorVisualUpdate,
        LocatorOriginalEffects,
        LocatorShimmerEmission,
        LocatorShimmerUpdate,
        LocatorVisualDraw,
        LocatorTriangleDraw,
        LocatorRingDraw,
        LocatorCoreDraw,
        LocatorTrailDraw,
        LocatorTrailBuild,
        LocatorTrailFlush,
        LocatorTrailSubmit,
        LocatorTrailRestore,
        LocatorTrailLighting,
        LocatorRingUpdate,
        PsychicBodyUpdate,
        PsychicGroupUpdate,
        PsychicPelletUpdate,
        FullDraw,
        FramePresentation,
        DrawTerrain,
        DrawBackground,
        DrawLiquids,
        DrawNpcs,
        DrawProjectiles,
        DrawPlayers,
        DrawParticles,
        DrawInterface,
        DrawMap,
        DrawLighting,
        DrawRenderTargets,
        DrawCamera,
        DrawAssetTransfer,
        LocatorPelletSeparation,
        LocatorPelletTargeting,
        LocatorPelletFieldSearch,
        LocatorShapeSpawn,
        LocatorShapeUpdate,
        LocatorShapeDraw,
        LocatorShapeVisibility,
        LocatorFlightGeometry,
        LocatorHeadDraw,
        LocatorOrbitUpdate,
        LocatorOrbitDraw,
        LocatorOrbitSubmit,
        PsychicGuidedDustUpdate,
        PsychicSpriteSubmit,
        LocatorTrailSampling,
        LocatorTrailVertices,
        PsychicHitVisualUpdate,
        PsychicHitVisualDraw,
        LocatorPelletStartupSound,
        LocatorPelletDamage,
        FieldPelletSpawn,
        PsychicReserveUpdate,
        PsychicReserveDraw,
        PsychicFieldDraw,
        PsychicTileUpdate,
        PsychicTileDraw,
        PsychicFieldEnemyMarks,
        PsychicFieldEnemyDraw,
        PsychicFieldCrossings,
        TerrainTileDraw,
        TerrainWallDraw,
        TerrainTileRebuild,
        TerrainBackTileRebuild,
        TerrainWallRebuild,
        PsychicTilePrepare,
        PsychicTileFoundation,
        PsychicTileRelief,
        PsychicTileFlush,
        // Native damage pass of the Hookshot/Longshot dash hitbox (Calls/HookshotDashDiagnostics.cs).
        HookshotDashDamage,
        // Inside the pellet swarm update and a Psychic's update (2026-10-31): about
        // 16 ms of a 23 ms swarm tick and 3.3 s Psychic bursts had no named timing.
        SwarmMoveHit,
        SwarmHistory,
        SwarmKeepOnScreen,
        SwarmShapes,
        PsychicLift,
        PsychicBurstDamage,
        PsychicPelletBatch,
        SariaBiomeEffects,
        SariaZtargets,
        SariaTargeting,
        SariaCombat,
        SariaThreatScan,
        SariaPsychicBodyVisuals,
        // Per effect totals, derived each update and frame from the top-level
        // categories listed in Performance/Calls/TileEffectRollups.cs.
        FireTileUpdate,
        FireTileDraw,
        IceTileUpdate,
        IceTileDraw,
        PsychicTileUpdateTotal,
        PsychicTileDrawTotal,
        PsychicSpriteCoating,
        Count
    }

    public enum PerformanceCounter
    {
        ActiveNpcs,
        NpcSlots,
        HostileNpcs,
        BurningNpcs,
        CharredNpcs,
        ActiveProjectiles,
        RovaBeams,
        FlameProjectiles,
        ActiveDust,
        ActiveGore,
        LethalVanillaHitEffects,
        DeathDustGranted,
        DeathDustSuppressed,
        DeathGoreGranted,
        DeathGoreSuppressed,
        HeatedTiles,
        MaskCacheEntries,
        MaskCacheBytes,
        MaskHits,
        MaskMisses,
        MaskBuilds,
        MaskEvictions,
        MaskPixelsRead,
        ProjectileSlotsScanned,
        NpcAnchorSlotsScanned,
        SariaForm,
        SariaChannelAttack,
        ReajActive,
        CorruptMindActive,
        LinkCableActive,
        HeatedTileAdditions,
        HeatedTileReheats,
        HeatedTileExpirations,
        VisualHeatRemovals,
        OptimizedHeatIndexRebuilds,
        VisibleHeatedTiles,
        VisibleMoltenTiles,
        HeatSpillTargets,
        HeatContourRuns,
        HeatSpriteSubmissions,
        HeatTerrainMaterials,
        HeatBufferGrowths,
        HeatAtlasBuilds,
        HeatAtlasValidationFailures,
        HeatDistortionActive,
        HeatDistortionPermille,
        NpcBodyAnchorResolutions,
        NpcBodyAnchorCandidatesScanned,
        HookshotCollisionAttempts,
        HookshotCollisionPixelSnaps,
        HookshotCollisionContactFallbacks,
        HookshotPlatformLatches,
        HookshotCollisionAttachments,
        HookshotRetracts,
        HookshotTrailRecoveryAttempts,
        HookshotTrailRecoverySuccesses,
        HookshotTrailRecoveryFailures,
        HookshotTrailRecoverySamples,
        HookshotLastCollisionResolver,
        HeatVisualCells,
        HeatArtworkCells,
        HeatArtworkPersistentCells,
        HeatBeamSamples,
        HeatBandSources,
        HeatBandNodes,
        HeatBandDraws,
        HeatTerrainDraws,
        FrostActiveTiles,
        FrostActiveWalls,
        FrostVisibleTiles,
        FrostVisibleWalls,
        FrostGeometryChecks,
        FrostMistSources,
        FrostMaterialDraws,
        FrostMistDraws,
        FrostNativeTints,
        FrostEdgeLights,
        FrostParticleSpawns,
        ThermalHeatCoats,
        ThermalFrostCoats,
        ThermalWallCoats,
        ThermalCoatingFlushes,
        ThermalCoatingCapSkips,
        ThermalHeatCoatingRollovers,
        ThermalFrostCoatingRollovers,
        ThermalTileLookups,
        TerrainTiles9Slice,
        TerrainTiles4Slice,
        PsychicObjectCoats,
        PsychicWallCoats,
        SariaFollowing,
        SariaFollowTrailDots,
        SariaFollowPathNodes,
        SariaFollowTeleporting,
        SariaPathSearches,
        SariaPathFailures,
        SariaPathExpandedNodes,
        SariaPathNodeLimits,
        SariaPathCacheHits,
        LocatorManualActive,
        LocatorSariaActive,
        LocatorLoopActive,
        LocatorShimmersActive,
        LocatorDraws,
        LocatorTrailVertices,
        LocatorTrailPrimitives,
        LocatorTrailFlushes,
        LocatorTrianglesDrawn,
        LocatorShimmersSpawned,
        LocatorShimmersRejected,
        LocatorOriginalDustSpawned,
        LocatorOriginalDustRejected,
        LocatorRingShimmersActive,
        PsychicPelletsCreated,
        PsychicPelletsReleased,
        PsychicRegroups,
        PsychicPelletsRecovered,
        PsychicBodiesActive,
        PsychicGroupsActive,
        PsychicPelletsActive,
        PsychicStoredPellets,
        LocatorShapeDustActive,
        LocatorShapePointsActive,
        LocatorLightningActive,
        LocatorTriangleShapesActive,
        PsychicFlightPelletsActive,
        PsychicOrbitPelletsActive,
        PsychicHitVisualsActive,
        LocatorShapePointsUpdated,
        LocatorShapeSpritesSubmitted,
        LocatorShapeLights,
        LocatorHeadDraws,
        LocatorFlightBatches,
        LocatorOrbitBatches,
        LocatorTrailAlphaCalls,
        LocatorPelletSeparationSearches,
        LocatorPelletTargetSearches,
        LocatorPelletFieldSearches,
        LocatorPelletLightningSuppressed,
        LocatorPelletTrianglesSuppressed,
        LocatorVisiblePellets,
        FieldPelletSpawnAttempts,
        FieldPelletSentinelSpawns,
        PsychicReserveActive,
        PsychicReserveVisible,
        PsychicReserveHeads,
        PsychicReserveSamples,
        PsychicReserveBatches,
        PsychicReserveHiddenSegments,
        PsychicFieldsActive,
        PsychicFieldsMoving,
        PsychicFieldsOpening,
        PsychicFieldsClosing,
        PsychicFieldZoomPermille,
        PsychicFieldClockMilliseconds,
        PsychicFieldCameraX,
        PsychicFieldCameraY,
        ActiveSarias,
        OtherProjectiles,
        EntitySampleTick,
        PsychicTileCandidates,
        PsychicTileSamples,
        PsychicTileQuads,
        PsychicImpactCarriers,
        PsychicImpactAnimations,
        PsychicSmallProjectiles,
        WaterSummonCores,
        WaterSummonFields,
        RovaCenters,
        // DEBUG left-click switch (Performance/Calls/PsychicPelletFastMode.cs): 1 ON, 0 OFF.
        PsychicDebugMode,
        // Hookshot/Longshot dash hitbox hits and kills per second (Calls/HookshotDashDiagnostics.cs).
        HookshotDashHits,
        HookshotDashKills,
        // Graphics card use while recording (Performance/Calls/PerformanceGpuDiagnostics.cs), -1 when unknown.
        GpuGameUsage,
        GpuTotalUsage,
        GpuGameMemoryMegabytes,
        // Psychic pellets kept in the swarm instead of the projectile pool
        // (Items/Strange/PsychicPelletSwarm.cs; single player, DEBUG on). A gauge.
        SwarmPellets,
        // Swarm hit attempts (each one runs Projectile.Damage) and contacts held to a later
        // tick by the strike budget, per second (Performance/Calls/PsychicPelletSwarmDiagnostics.cs).
        SwarmStrikes,
        SwarmStrikesHeld,
        // The camera on every frame (the user, 2026-11-07: "add the camera zoom size to
        // the performance at all times"): zoom in thousandths (1000 is 100%) and how
        // many tiles the view shows across and down at that zoom.
        CameraZoomPermille,
        CameraViewTilesWide,
        CameraViewTilesHigh,
        // Buried heated tiles the fire image draws in place of Terraria's tile
        // redraw (Tiles/TileGlow/HeatMoltenTerrain.Native.cs, DEBUG on). A gauge.
        HeatTilesDrawnInImage,
        Count
    }

    public readonly struct PerformanceTimingSnapshot
    {
        public PerformanceTimingSnapshot(
            double currentMilliseconds,
            double averageMilliseconds,
            double p95Milliseconds,
            double maximumMilliseconds,
            double callsPerSecond)
        {
            CurrentMilliseconds = currentMilliseconds;
            AverageMilliseconds = averageMilliseconds;
            P95Milliseconds = p95Milliseconds;
            MaximumMilliseconds = maximumMilliseconds;
            CallsPerSecond = callsPerSecond;
        }

        public double CurrentMilliseconds { get; }
        public double AverageMilliseconds { get; }
        public double P95Milliseconds { get; }
        public double MaximumMilliseconds { get; }
        public double CallsPerSecond { get; }
    }

    public readonly struct PerformanceCategorySnapshot
    {
        public PerformanceCategorySnapshot(
            PerformanceCategory category,
            string displayName,
            PerformanceTimingSnapshot timing)
        {
            Category = category;
            DisplayName = displayName ?? category.ToString();
            Timing = timing;
        }

        public PerformanceCategory Category { get; }
        public string DisplayName { get; }
        public PerformanceTimingSnapshot Timing { get; }
    }

    public readonly struct PerformanceCounterSnapshot
    {
        public PerformanceCounterSnapshot(PerformanceCounter counter, string displayName, long value, bool isRate)
        {
            Counter = counter;
            DisplayName = displayName ?? counter.ToString();
            Value = value;
            IsRate = isRate;
        }

        public PerformanceCounter Counter { get; }
        public string DisplayName { get; }
        public long Value { get; }
        public bool IsRate { get; }
    }

    public readonly struct PerformanceFrameSample
    {
        public PerformanceFrameSample(long sequence, DateTime utcTime, double frameMilliseconds, double updateMilliseconds)
            : this(
                sequence,
                utcTime,
                frameMilliseconds,
                updateMilliseconds,
                0L,
                DateTime.MinValue,
                0d,
                false,
                0)
        {
        }

        public PerformanceFrameSample(
            long sequence,
            DateTime utcTime,
            double frameMilliseconds,
            double updateMilliseconds,
            long updateSequence,
            DateTime updateUtcTime,
            double updateAgeMilliseconds,
            bool hasFreshUpdate,
            int linkedUpdateCount)
        {
            Sequence = sequence;
            UtcTime = utcTime;
            FrameMilliseconds = frameMilliseconds;
            UpdateMilliseconds = updateMilliseconds;
            UpdateSequence = updateSequence;
            UpdateUtcTime = updateUtcTime;
            UpdateAgeMilliseconds = updateAgeMilliseconds;
            HasFreshUpdate = hasFreshUpdate;
            LinkedUpdateCount = linkedUpdateCount;
        }

        public long Sequence { get; }
        public DateTime UtcTime { get; }
        public double FrameMilliseconds { get; }
        public double UpdateMilliseconds { get; }
        public long UpdateSequence { get; }
        public DateTime UpdateUtcTime { get; }
        public double UpdateAgeMilliseconds { get; }
        public bool HasFreshUpdate { get; }
        public int LinkedUpdateCount { get; }
        internal PerformanceFrameContext Diagnostics { get; init; }
        // DEBUG left-click switch state when this frame was recorded.
        public bool PsychicDebug { get; init; }
    }

    public sealed class PerformanceSnapshot
    {
        internal PerformanceSnapshot(
            long sequence,
            DateTime utcTime,
            bool hasSamples,
            PerformanceTimingSnapshot frameTiming,
            PerformanceTimingSnapshot updateTiming,
            double framesPerSecond,
            double updatesPerSecond,
            long allocatedBytesPerSecond,
            long managedMemoryBytes,
            int generationZeroCollections,
            int generationOneCollections,
            int generationTwoCollections,
            IReadOnlyList<PerformanceCounterSnapshot> counters,
            IReadOnlyList<PerformanceCategorySnapshot> categories,
            bool isRecording,
            string liveLogPath,
            string sessionLogPath,
            string spikeLogPath,
            string telemetryError,
            string lastCapturePath,
            long hitchCount,
            double lastHitchMilliseconds,
            double profilerOverheadMilliseconds)
        {
            Sequence = sequence;
            UtcTime = utcTime;
            HasSamples = hasSamples;
            FrameTiming = frameTiming;
            UpdateTiming = updateTiming;
            FramesPerSecond = framesPerSecond;
            UpdatesPerSecond = updatesPerSecond;
            AllocatedBytesPerSecond = allocatedBytesPerSecond;
            ManagedMemoryBytes = managedMemoryBytes;
            GenerationZeroCollections = generationZeroCollections;
            GenerationOneCollections = generationOneCollections;
            GenerationTwoCollections = generationTwoCollections;
            Counters = counters ?? Array.Empty<PerformanceCounterSnapshot>();
            Categories = categories ?? Array.Empty<PerformanceCategorySnapshot>();
            IsRecording = isRecording;
            LiveLogPath = liveLogPath ?? string.Empty;
            SessionLogPath = sessionLogPath ?? string.Empty;
            SpikeLogPath = spikeLogPath ?? string.Empty;
            TelemetryError = telemetryError ?? string.Empty;
            LastCapturePath = lastCapturePath ?? string.Empty;
            HitchCount = hitchCount;
            LastHitchMilliseconds = lastHitchMilliseconds;
            ProfilerOverheadMilliseconds = profilerOverheadMilliseconds;
        }

        public static PerformanceSnapshot Empty { get; } = new PerformanceSnapshot(
            0,
            DateTime.MinValue,
            false,
            default,
            default,
            0d,
            0d,
            0L,
            0L,
            0,
            0,
            0,
            Array.Empty<PerformanceCounterSnapshot>(),
            Array.Empty<PerformanceCategorySnapshot>(),
            false,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            0L,
            0d,
            0d);

        public long Sequence { get; }
        public DateTime UtcTime { get; }
        public bool HasSamples { get; }
        public PerformanceTimingSnapshot FrameTiming { get; }
        public PerformanceTimingSnapshot UpdateTiming { get; }
        public double FramesPerSecond { get; }
        public double UpdatesPerSecond { get; }
        public long AllocatedBytesPerSecond { get; }
        public long ManagedMemoryBytes { get; }
        public int GenerationZeroCollections { get; }
        public int GenerationOneCollections { get; }
        public int GenerationTwoCollections { get; }
        public IReadOnlyList<PerformanceCounterSnapshot> Counters { get; }
        public IReadOnlyList<PerformanceCategorySnapshot> Categories { get; }
        public bool IsRecording { get; }
        public string LiveLogPath { get; }
        public string SessionLogPath { get; }
        public string SpikeLogPath { get; }
        public string TelemetryError { get; }
        public string LastCapturePath { get; }
        public long HitchCount { get; }
        public double LastHitchMilliseconds { get; }
        public double ProfilerOverheadMilliseconds { get; }
    }
}
