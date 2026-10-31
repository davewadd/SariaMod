using System;
using System.Diagnostics;
using System.Threading;

namespace SariaMod.Performance
{
    [Flags]
    internal enum PerformanceSlowdownReason
    {
        None = 0,
        LongFrame = 1,
        SlowUpdate = 2,
        LowFrameRate = 4,
        LowUpdateRate = 8
    }

    // World notifications can arrive on the save worker. Only Evaluate mutates
    // the rolling window, on the profiler's main thread.
    internal static class PerformanceSlowdownCapture
    {
        internal const double StartupGraceSeconds = 15d;
        internal const double LongFrameMilliseconds = 20d;
        internal const double MinimumRate = 58d;
        private const int WindowLength = 60;
        private static readonly double[] frameTimes = new double[WindowLength];
        private static readonly int[] updateCounts = new int[WindowLength];
        private static int worldGeneration;
        private static volatile bool worldActive;
        private static int observedGeneration;
        private static long readyTimestamp;
        private static int head;
        private static int count;
        private static double totalMilliseconds;
        private static int totalUpdates;

        internal static void BeginWorld()
        {
            Interlocked.Increment(ref worldGeneration);
            worldActive = true;
        }

        internal static void EndWorld() => worldActive = false;

        internal static PerformanceSlowdownReason Evaluate(long now, double frameMilliseconds,
            double maximumUpdateMilliseconds, int updates, bool menu, bool paused, bool headless)
        {
            int generation = Volatile.Read(ref worldGeneration);
            if (generation != observedGeneration)
            {
                observedGeneration = generation;
                readyTimestamp = now + (long)(StartupGraceSeconds * Stopwatch.Frequency);
                ClearWindow();
            }
            if (!worldActive || menu || now < readyTimestamp)
            {
                ClearWindow();
                return PerformanceSlowdownReason.None;
            }

            var reason = PerformanceSlowdownReason.None;
            if (frameMilliseconds >= LongFrameMilliseconds)
                reason |= PerformanceSlowdownReason.LongFrame;
            if (maximumUpdateMilliseconds > 1000d / MinimumRate)
                reason |= PerformanceSlowdownReason.SlowUpdate;

            if (count == WindowLength)
            {
                totalMilliseconds -= frameTimes[head];
                totalUpdates -= updateCounts[head];
            }
            else count++;
            frameTimes[head] = frameMilliseconds;
            updateCounts[head] = updates;
            totalMilliseconds += frameMilliseconds;
            totalUpdates += updates;
            head = (head + 1) % WindowLength;
            if (count == WindowLength && totalMilliseconds > 0d)
            {
                if (count * 1000d / totalMilliseconds < MinimumRate)
                    reason |= PerformanceSlowdownReason.LowFrameRate;
                if (!paused && !headless && totalUpdates * 1000d / totalMilliseconds < MinimumRate)
                    reason |= PerformanceSlowdownReason.LowUpdateRate;
            }
            // A paused window must not produce a false low-UPS event on resume.
            if (paused) ClearWindow();
            return reason;
        }

        private static void ClearWindow()
        {
            head = count = totalUpdates = 0;
            totalMilliseconds = 0d;
        }
    }
}
