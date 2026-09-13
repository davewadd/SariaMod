using System;
using System.Collections.Generic;
using SariaMod.Performance;

namespace SariaMod.Performance.UI
{
    internal enum PerformanceUiHitchLevel
    {
        Normal,
        Slow,
        Hitch
    }

    internal readonly struct PerformanceUiTimingStats
    {
        public PerformanceUiTimingStats(double currentMilliseconds, double averageMilliseconds, double p95Milliseconds, double maximumMilliseconds)
        {
            CurrentMilliseconds = currentMilliseconds;
            AverageMilliseconds = averageMilliseconds;
            P95Milliseconds = p95Milliseconds;
            MaximumMilliseconds = maximumMilliseconds;
        }

        public double CurrentMilliseconds { get; }
        public double AverageMilliseconds { get; }
        public double P95Milliseconds { get; }
        public double MaximumMilliseconds { get; }
    }

    internal readonly struct PerformanceUiCounter
    {
        public PerformanceUiCounter(string name, long value)
        {
            Name = name ?? string.Empty;
            Value = value;
        }

        public string Name { get; }
        public long Value { get; }
    }

    internal readonly struct PerformanceUiTimingRow
    {
        public PerformanceUiTimingRow(string name, PerformanceUiTimingStats timing)
        {
            Name = name ?? string.Empty;
            Timing = timing;
        }

        public string Name { get; }
        public PerformanceUiTimingStats Timing { get; }
    }

    /// <summary>
    /// Small display-only view of the core profiler snapshot. Keeping this type
    /// independent prevents drawing code from depending on the profiler's
    /// storage and capture formats.
    /// </summary>
    internal sealed class PerformanceUiSnapshot
    {
        public static readonly PerformanceUiSnapshot Empty = new PerformanceUiSnapshot(
            false,
            new PerformanceUiTimingStats(),
            new PerformanceUiTimingStats(),
            0d,
            0d,
            0L,
            0L,
            0,
            0,
            0,
            0d,
            Array.Empty<PerformanceUiCounter>(),
            Array.Empty<PerformanceUiTimingRow>(),
            PerformanceUiHitchLevel.Normal,
            "Waiting for samples",
            HookshotCollisionDiagnostic.Empty,
            HookshotMotionDiagnostic.Empty,
            HookshotCaptureStatus.Empty,
            false,
            string.Empty,
            string.Empty,
            string.Empty);

        public PerformanceUiSnapshot(
            bool hasSamples,
            PerformanceUiTimingStats frameTiming,
            PerformanceUiTimingStats updateTiming,
            double framesPerSecond,
            double updatesPerSecond,
            long allocatedBytesPerSecond,
            long managedMemoryBytes,
            int generationZeroCollections,
            int generationOneCollections,
            int generationTwoCollections,
            double profilerOverheadMilliseconds,
            IReadOnlyList<PerformanceUiCounter> counters,
            IReadOnlyList<PerformanceUiTimingRow> subsystemTimings,
            PerformanceUiHitchLevel hitchLevel,
            string hitchStatus,
            HookshotCollisionDiagnostic hookshotCollision,
            HookshotMotionDiagnostic hookshotMotion,
            HookshotCaptureStatus hookshotCapture,
            bool isRecording,
            string recordingPath,
            string recordingError,
            string lastCapturePath)
        {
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
            ProfilerOverheadMilliseconds = profilerOverheadMilliseconds;
            Counters = counters ?? Array.Empty<PerformanceUiCounter>();
            SubsystemTimings = subsystemTimings ?? Array.Empty<PerformanceUiTimingRow>();
            HitchLevel = hitchLevel;
            HitchStatus = hitchStatus ?? string.Empty;
            HookshotCollision = hookshotCollision;
            HookshotMotion = hookshotMotion;
            HookshotCapture = hookshotCapture;
            IsRecording = isRecording;
            RecordingPath = recordingPath ?? string.Empty;
            RecordingError = recordingError ?? string.Empty;
            LastCapturePath = lastCapturePath ?? string.Empty;
        }

        public bool HasSamples { get; }
        public PerformanceUiTimingStats FrameTiming { get; }
        public PerformanceUiTimingStats UpdateTiming { get; }
        public double FramesPerSecond { get; }
        public double UpdatesPerSecond { get; }
        public long AllocatedBytesPerSecond { get; }
        public long ManagedMemoryBytes { get; }
        public int GenerationZeroCollections { get; }
        public int GenerationOneCollections { get; }
        public int GenerationTwoCollections { get; }
        public double ProfilerOverheadMilliseconds { get; }
        public IReadOnlyList<PerformanceUiCounter> Counters { get; }
        public IReadOnlyList<PerformanceUiTimingRow> SubsystemTimings { get; }
        public PerformanceUiHitchLevel HitchLevel { get; }
        public string HitchStatus { get; }
        public HookshotCollisionDiagnostic HookshotCollision { get; }
        public HookshotMotionDiagnostic HookshotMotion { get; }
        public HookshotCaptureStatus HookshotCapture { get; }
        public bool IsRecording { get; }
        public string RecordingPath { get; }
        public string RecordingError { get; }
        public string LastCapturePath { get; }
    }
}
