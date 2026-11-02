using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Terraria;

namespace SariaMod.Performance
{
    internal readonly record struct PerformanceSlowWork(string Kind, string Content, int Type,
        int Slot, int Identity, int Owner, double Milliseconds, bool Failed);

    internal readonly record struct PerformanceFrameContext(
        bool CompleteInterval, bool PresentationHook, bool DrawHook, double EngineUpdateMs,
        double DrawMs, double PresentationMs, double OutsideMeasuredMs, double? MainThreadCpuMs,
        long MainThreadAllocatedBytes, int Gc0, int Gc1, int Gc2,
        bool FocusedAtStart, bool FocusedAtEnd, bool FocusChanged, bool Paused, bool Menu,
        int DrawCalls, int UpdateLoopCalls, PerformanceSlowWork SlowestEntityUpdate,
        PerformanceSlowWork SlowestEntityDraw, PerformanceProjectileFrame Projectiles);

    // Fixed-size, game-thread state. No retained collection grows with session
    // length. Collection counts cover the process; allocation/CPU cover this thread.
    internal static class PerformanceFrameDiagnostics
    {
        private static long engineUpdateTicks, drawTicks, presentationTicks;
        private static int drawCalls, updateCalls, baselineThread, gc0, gc1, gc2;
        private static long allocated, cpu;
        private static bool baseline, focusedStart, focusedEnd, focusChanged;
        private static PerformanceSlowWork slowUpdate, slowDraw;
        private static bool cpuSupported = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        internal static bool PresentationHook, DrawHook;

        internal static void Reset()
        {
            baseline = false;
            ClearWork();
            PerformanceProjectileCosts.Reset();
        }

        private static void ClearWork()
        {
            engineUpdateTicks = drawTicks = presentationTicks = 0;
            drawCalls = updateCalls = 0;
            focusChanged = false;
            slowUpdate = slowDraw = default;
        }

        internal static void NoteFocus(bool focused)
        {
            if (baseline && focusedEnd != focused) focusChanged = true;
            focusedEnd = focused;
        }

        internal static void AddEngineUpdate(long start)
        {
            if (!PerformanceProfiler.IsMeasurementCurrent(start)) return;
            engineUpdateTicks += Stopwatch.GetTimestamp() - start;
            updateCalls++;
        }

        internal static void AddDraw(long start)
        {
            if (!PerformanceProfiler.IsMeasurementCurrent(start)) return;
            drawTicks += Stopwatch.GetTimestamp() - start;
            drawCalls++;
        }

        internal static void AddPresentation(long start)
        {
            if (PerformanceProfiler.IsMeasurementCurrent(start))
                presentationTicks += Stopwatch.GetTimestamp() - start;
        }

        internal static void ObserveEntity(bool drawing, bool projectile, int type, int slot,
            int identity, int owner, long start, bool failed)
        {
            if (!PerformanceProfiler.IsMeasurementCurrent(start)) return;
            long elapsed = Stopwatch.GetTimestamp() - start;
            if (projectile) PerformanceProjectileCosts.Observe(drawing, type, elapsed);
            double milliseconds = elapsed * (1000d / Stopwatch.Frequency);
            ref PerformanceSlowWork current = ref (drawing ? ref slowDraw : ref slowUpdate);
            if (milliseconds < PerformanceEntityDiagnostics.SlowEntityMilliseconds || milliseconds <= current.Milliseconds) return;
            current = new PerformanceSlowWork(projectile ? "projectile" : "npc",
                PerformanceEntityDiagnostics.GetContentName(projectile, type), type, slot, identity, owner,
                milliseconds, failed);
        }

        internal static PerformanceFrameContext Take(double frameMilliseconds, double updateMilliseconds, bool headless)
        {
            int thread = Environment.CurrentManagedThreadId;
            long currentAllocated = GC.GetAllocatedBytesForCurrentThread();
            int currentGc0 = GC.CollectionCount(0), currentGc1 = GC.CollectionCount(1), currentGc2 = GC.CollectionCount(2);
            long currentCpu = ReadCpuTime();
            bool complete = baseline && baselineThread == thread;
            double scale = 1000d / Stopwatch.Frequency;
            double engine = engineUpdateTicks * scale, draw = drawTicks * scale, present = presentationTicks * scale;
            double coveredUpdate = Math.Max(engine, updateMilliseconds);
            var result = new PerformanceFrameContext(complete, !headless && PresentationHook, !headless && DrawHook,
                engine, draw, present, Math.Max(0, frameMilliseconds - coveredUpdate - draw - present),
                complete && currentCpu >= cpu && cpu >= 0 ? (currentCpu - cpu) / 10000d : null,
                complete ? Math.Max(0, currentAllocated - allocated) : 0,
                complete ? currentGc0 - gc0 : 0, complete ? currentGc1 - gc1 : 0, complete ? currentGc2 - gc2 : 0,
                focusedStart, focusedEnd, focusChanged, Main.gamePaused, Main.gameMenu,
                drawCalls, updateCalls, slowUpdate, slowDraw, PerformanceProjectileCosts.TakeFrame());
            baseline = true; baselineThread = thread;
            allocated = currentAllocated; cpu = currentCpu;
            gc0 = currentGc0; gc1 = currentGc1; gc2 = currentGc2;
            focusedStart = focusedEnd;
            ClearWork();
            return result;
        }

        private static long ReadCpuTime()
        {
            if (!cpuSupported) return -1;
            try
            {
                // -2 is the Windows pseudo-handle for the calling thread.
                if (GetThreadTimes(new IntPtr(-2), out _, out _, out long kernel, out long user)) return kernel + user;
            }
            catch (DllNotFoundException) { cpuSupported = false; }
            catch (EntryPointNotFoundException) { cpuSupported = false; }
            return -1;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit,
            out long kernel, out long user);
    }
}
