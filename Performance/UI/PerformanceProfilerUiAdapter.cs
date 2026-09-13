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

        private static readonly PerformanceCounter[] DisplayCounterOrder =
        {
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
                timingRows.Add(new PerformanceUiTimingRow(
                    category.DisplayName,
                    new PerformanceUiTimingStats(
                        category.Timing.CurrentMilliseconds,
                        category.Timing.AverageMilliseconds,
                        category.Timing.P95Milliseconds,
                        category.Timing.MaximumMilliseconds)));
            }

            timingRows.Sort(CompareTimingRows);

            List<PerformanceUiCounter> counters = new List<PerformanceUiCounter>(DisplayCounterOrder.Length);
            for (int orderIndex = 0; orderIndex < DisplayCounterOrder.Length; orderIndex++)
            {
                PerformanceCounter desiredCounter = DisplayCounterOrder[orderIndex];
                for (int counterIndex = 0; counterIndex < coreSnapshot.Counters.Count; counterIndex++)
                {
                    var counter = coreSnapshot.Counters[counterIndex];
                    if (counter.Counter != desiredCounter)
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
