using System;
using System.Runtime.InteropServices;
using System.Threading;
using Terraria;

namespace SariaMod.Performance
{
    // Graphics card use while a recording runs (Windows only). These are the
    // numbers Task Manager shows, read from the Windows "GPU Engine" and
    // "GPU Process Memory" performance counters:
    //  - how busy the graphics card's 3D engine is with this game (%),
    //  - how busy it is with every app together, on the same graphics card (%),
    //  - this game's dedicated video memory (MB).
    // A background timer reads them once a second, so the game thread does no
    // work for it, and only while recording (the counters cost a little CPU to
    // read). The values are -1 when not recording, before the first reading
    // (a busy share needs two readings), or when Windows has no GPU counters.
    // They land in the recorder like every other counter: the samples .csv
    // columns and each spike's "counters" list.
    internal static class PerformanceGpuDiagnostics
    {
        private const int IntervalMilliseconds = 1000;
        private const uint FormatDouble = 0x00000200, FormatNoCap100 = 0x00008000;
        private const int MoreData = unchecked((int)0x800007D2);
        private const string EnginePath = @"\GPU Engine(*)\Utilization Percentage";
        private const string MemoryPath = @"\GPU Process Memory(*)\Dedicated Usage";

        private static readonly object sync = new();
        private static readonly char[] name = new char[256];
        private static readonly char[] ownLuid = new char[64];
        private static Timer timer;
        private static IntPtr query, engineCounter, memoryCounter, buffer;
        private static uint bufferBytes;
        private static int ownLuidLength;
        private static bool open, primed, unsupported, stopped;
        private static string processPrefix;

        internal static void Load()
        {
            stopped = false;
            Publish(-1, -1, -1);
            if (Main.dedServ || !RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) { unsupported = true; return; }
            processPrefix = "pid_" + Environment.ProcessId + "_";
            timer = new Timer(Sample, null, IntervalMilliseconds, IntervalMilliseconds);
        }

        internal static void Unload()
        {
            lock (sync)
            {
                stopped = true;
                timer?.Dispose(); timer = null;
                Close();
                if (buffer != IntPtr.Zero) { Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; bufferBytes = 0; }
            }
        }

        private static void Sample(object state)
        {
            // A slow reading never overlaps the next one.
            if (!Monitor.TryEnter(sync)) return;
            try
            {
                if (stopped || unsupported) return;
                if (!PerformanceTelemetryWriter.IsRecording)
                {
                    if (open) { Close(); Publish(-1, -1, -1); }
                    return;
                }
                if (!open && !Open()) { unsupported = true; Publish(-1, -1, -1); return; }
                if (PdhCollectQueryData(query) != 0) return;
                if (!primed) { primed = true; return; }
                ReadEngines(out long game, out long total);
                Publish(game, total, ReadMemory());
            }
            catch (DllNotFoundException) { unsupported = true; }
            catch (EntryPointNotFoundException) { unsupported = true; }
            finally { Monitor.Exit(sync); }
        }

        private static bool Open()
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) return false;
            if (PdhAddEnglishCounterW(query, EnginePath, IntPtr.Zero, out engineCounter) != 0)
            {
                PdhCloseQuery(query); query = IntPtr.Zero;
                return false;
            }
            if (PdhAddEnglishCounterW(query, MemoryPath, IntPtr.Zero, out memoryCounter) != 0)
                memoryCounter = IntPtr.Zero; // usage still works without memory
            open = true; primed = false; ownLuidLength = 0;
            return true;
        }

        private static void Close()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = engineCounter = memoryCounter = IntPtr.Zero;
            open = primed = false;
        }

        private static void Publish(long game, long total, long memory)
        {
            PerformanceProfiler.SetCounter(PerformanceCounter.GpuGameUsage, game);
            PerformanceProfiler.SetCounter(PerformanceCounter.GpuTotalUsage, total);
            PerformanceProfiler.SetCounter(PerformanceCounter.GpuGameMemoryMegabytes, memory);
        }

        // Engine instances look like
        // "pid_1234_luid_0x00000000_0x0000C3F2_phys_0_eng_0_engtype_3D".
        // "This game" adds this process's 3D engines; "all apps" adds every
        // process's 3D engines on the graphics card (luid) this game uses.
        private static void ReadEngines(out long game, out long total)
        {
            game = total = -1;
            if (!ReadArray(engineCounter, FormatDouble | FormatNoCap100, out uint count)) return;
            int itemSize = IntPtr.Size == 8 ? 24 : 16, valueOffset = IntPtr.Size == 8 ? 16 : 8;
            double own = 0, all = 0;
            ownLuidLength = 0;
            // First pass: this game's 3D engines, and which graphics card they are on.
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buffer + i * itemSize;
                if (!ReadItem(item, valueOffset, out int length, out double value)) continue;
                ReadOnlySpan<char> instance = name.AsSpan(0, length);
                if (!instance.EndsWith("engtype_3D") || !instance.StartsWith(processPrefix)) continue;
                own += value;
                if (ownLuidLength == 0) ownLuidLength = CopyLuid(instance);
            }
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buffer + i * itemSize;
                if (!ReadItem(item, valueOffset, out int length, out double value)) continue;
                ReadOnlySpan<char> instance = name.AsSpan(0, length);
                if (!instance.EndsWith("engtype_3D")) continue;
                if (ownLuidLength > 0 && instance.IndexOf(ownLuid.AsSpan(0, ownLuidLength)) < 0) continue;
                all += value;
            }
            game = (long)Math.Round(Math.Min(100, own));
            total = (long)Math.Round(Math.Min(100, all));
        }

        private static long ReadMemory()
        {
            if (memoryCounter == IntPtr.Zero || !ReadArray(memoryCounter, FormatDouble, out uint count)) return -1;
            int itemSize = IntPtr.Size == 8 ? 24 : 16, valueOffset = IntPtr.Size == 8 ? 16 : 8;
            double bytes = 0;
            for (int i = 0; i < count; i++)
                if (ReadItem(buffer + i * itemSize, valueOffset, out int length, out double value)
                    && name.AsSpan(0, length).StartsWith(processPrefix)) bytes += value;
            return (long)Math.Round(bytes / (1024 * 1024));
        }

        // "luid_0x..._0x..." from an instance name, used to match the same card.
        private static int CopyLuid(ReadOnlySpan<char> instance)
        {
            int start = instance.IndexOf("luid_");
            if (start < 0) return 0;
            int end = instance.Slice(start).IndexOf("_phys");
            int length = end < 0 ? 0 : Math.Min(end, ownLuid.Length);
            instance.Slice(start, length).CopyTo(ownLuid);
            return length;
        }

        private static bool ReadArray(IntPtr counter, uint format, out uint count)
        {
            uint size = bufferBytes;
            int status = PdhGetFormattedCounterArrayW(counter, format, ref size, out count, buffer);
            if (status == MoreData)
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                bufferBytes = Math.Max(size, bufferBytes * 2);
                buffer = Marshal.AllocHGlobal((int)bufferBytes);
                size = bufferBytes;
                status = PdhGetFormattedCounterArrayW(counter, format, ref size, out count, buffer);
            }
            return status == 0;
        }

        // Reads one item's name into the shared char buffer (no allocation) and its value.
        private static bool ReadItem(IntPtr item, int valueOffset, out int length, out double value)
        {
            length = 0; value = 0;
            uint status = (uint)Marshal.ReadInt32(item, IntPtr.Size);
            if (status > 1) return false; // PDH_CSTATUS_VALID_DATA (0) or NEW_DATA (1)
            IntPtr text = Marshal.ReadIntPtr(item);
            if (text == IntPtr.Zero) return false;
            while (length < name.Length)
            {
                char c = (char)Marshal.ReadInt16(text, length * 2);
                if (c == '\0') break;
                name[length++] = c;
            }
            value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, valueOffset));
            return double.IsFinite(value);
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhOpenQueryW(string dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern int PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize,
            out uint itemCount, IntPtr itemBuffer);

        [DllImport("pdh.dll")]
        private static extern int PdhCloseQuery(IntPtr query);
    }
}
