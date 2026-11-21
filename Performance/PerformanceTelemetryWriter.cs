using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    /// <summary>
    /// Owns the performance files and performs all recurring writes on a
    /// background thread. The game thread only formats and queues one sample
    /// per second. Spike and entity records are formatted on the writer thread.
    /// </summary>
    internal static class PerformanceTelemetryWriter
    {
        private enum RecordKind
        {
            Sample,
            Spike,
            Hookshot,
            Entity,
            Allocation,
            Projectiles
        }

        private readonly struct PendingRecord
        {
            public PendingRecord(RecordKind kind, string text)
            {
                Kind = kind;
                Text = text;
                BuildSpike = null;
                HookshotRecord = default(HookshotCaptureRecord);
                EntityRecord = default;
            }

            public PendingRecord(HookshotCaptureRecord hookshotRecord)
            {
                Kind = RecordKind.Hookshot;
                Text = string.Empty;
                BuildSpike = null;
                HookshotRecord = hookshotRecord;
                EntityRecord = default;
            }

            public PendingRecord(SlowEntityRecord entityRecord)
            {
                Kind = RecordKind.Entity;
                Text = string.Empty;
                BuildSpike = null;
                HookshotRecord = default;
                EntityRecord = entityRecord;
            }

            public PendingRecord(Func<string> buildSpike)
            {
                Kind = RecordKind.Spike;
                Text = string.Empty;
                BuildSpike = buildSpike;
                HookshotRecord = default;
                EntityRecord = default;
            }

            public RecordKind Kind { get; }
            public Func<string> BuildSpike { get; }
            public string Text { get; }
            public HookshotCaptureRecord HookshotRecord { get; }
            public SlowEntityRecord EntityRecord { get; }
        }

        private const int MaximumPendingRecords = 1024;
        private const long MaximumSampleFileBytes = 8L * 1024L * 1024L;
        private const long MaximumSpikeFileBytes = 16L * 1024L * 1024L;
        private const long MaximumHookshotFileBytes = 8L * 1024L * 1024L;
        private const long MaximumEntityFileBytes = 8L * 1024L * 1024L;
        private const long MaximumAllocationFileBytes = 8L * 1024L * 1024L;
        private const long MaximumProjectileFileBytes = 8L * 1024L * 1024L;
        // A spike record holds about 180 frames and is near 260 KB in a busy
        // fight; a 256 KB limit dropped every spike after the first few minutes
        // of the 2026-11-02 stress test.
        private const int MaximumDiagnosticRecordBytes = 1024 * 1024;
        private const int MaximumRetainedDiagnosticFiles = 27;
        private const long MaximumKnownDiagnosticBytes = 128L * 1024L * 1024L;
        // The session being written keeps its files up to this size; older sessions go
        // first. A 34 minute session on 2026-11-21 wrote 18 spike parts and lost its
        // first 20 minutes to the 128 MB limit while it was still recording.
        private const long MaximumActiveSessionBytes = 512L * 1024L * 1024L;
        private static string _sessionStem = string.Empty;
        private static readonly TimeSpan MaximumDiagnosticAge = TimeSpan.FromDays(7);
        private static readonly TimeSpan RecentFileProtection = TimeSpan.FromMinutes(15);
        private static readonly string[] KnownDiagnosticSearchPatterns =
        {
            "performance-live-*.csv",
            "performance-samples-*.csv",
            "performance-spikes-*.jsonl",
            "performance-entities-*.jsonl",
            "hookshot-right-click-*.csv",
            "performance-allocations-*.csv",
            "performance-projectiles-*.csv",
            "saria-follow-trace-*.tsv"
        };
        private static readonly ConcurrentQueue<PendingRecord> PendingRecords = new ConcurrentQueue<PendingRecord>();
        private static readonly AutoResetEvent WorkAvailable = new AutoResetEvent(false);
        private static readonly object LifecycleLock = new object();

        private static Thread _writerThread;
        private static int _pendingRecordCount;
        private static volatile bool _stopping;
        private static volatile bool _recording;
        private static string _header = string.Empty;
        private static string _sessionMetadata = string.Empty;

        public static string LiveLogPath { get; private set; } = string.Empty;
        public static string SessionLogPath { get; private set; } = string.Empty;
        public static string SpikeLogPath { get; private set; } = string.Empty;
        public static string HookshotLogPath { get; private set; } = string.Empty;
        public static string EntityLogPath { get; private set; } = string.Empty;
        public static string AllocationLogPath { get; private set; } = string.Empty;
        public static string ProjectileLogPath { get; private set; } = string.Empty;
        public static string LastError { get; private set; } = string.Empty;
        public static bool IsRecording => _recording;

        public static void Initialize()
        {
            lock (LifecycleLock)
            {
                if (!StopLocked())
                    return;
                try
                {
                    LastError = string.Empty;

                    string saveRoot = !string.IsNullOrWhiteSpace(Main.SavePath)
                        ? Main.SavePath
                        : AppContext.BaseDirectory;
                    string directory = GetLogDirectory(saveRoot);
                    string role = GetRoleTag();
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                    string process = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
                    string stem = stamp + "-" + role + "-" + process;
                    _sessionStem = stem;

                    Directory.CreateDirectory(directory);
                    PruneKnownDiagnostics(directory);
                    SessionLogPath = Path.Combine(directory, "performance-samples-" + stem + ".csv");
                    LiveLogPath = SessionLogPath;
                    SpikeLogPath = Path.Combine(directory, "performance-spikes-" + stem + ".jsonl");
                    HookshotLogPath = Path.Combine(directory, "hookshot-right-click-" + stem + ".csv");
                    EntityLogPath = Path.Combine(directory, "performance-entities-" + stem + ".jsonl");
                    AllocationLogPath = Path.Combine(directory, "performance-allocations-" + stem + ".csv");
                    ProjectileLogPath = Path.Combine(directory, "performance-projectiles-" + stem + ".csv");

                    _header = BuildHeader();
                    _sessionMetadata = "# SariaMod performance telemetry, started "
                        + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)
                        + ", role " + role
                        + ", process " + process
                        + ", mod " + (global::SariaMod.SariaMod.Instance?.Version?.ToString() ?? "unknown")
                        + ", tModLoader " + (typeof(Mod).Assembly.GetName().Version?.ToString() ?? "unknown")
                        + ", resolution " + Main.screenWidth.ToString(CultureInfo.InvariantCulture)
                        + "x" + Main.screenHeight.ToString(CultureInfo.InvariantCulture)
                        + Environment.NewLine;

                    _stopping = false;
                    _recording = false;
                    while (PendingRecords.TryDequeue(out _))
                    {
                    }
                    Interlocked.Exchange(ref _pendingRecordCount, 0);

                    _writerThread = new Thread(WriterLoop)
                    {
                        IsBackground = true,
                        Name = "SariaMod Performance Telemetry"
                    };
                    _writerThread.Start();
                }
                catch (Exception exception)
                {
                    LastError = exception.GetType().Name + ": " + exception.Message;
                    _recording = false;
                    _writerThread = null;
                }
            }
        }

        public static void SetRecording(bool recording)
        {
            if (recording && (_writerThread == null || !_writerThread.IsAlive))
            {
                _recording = false;
                if (string.IsNullOrEmpty(LastError))
                    LastError = "Telemetry writer is not running.";
                return;
            }

            _recording = recording;
            if (recording)
                WorkAvailable.Set();
        }

        public static void EnqueueSample(PerformanceSnapshot snapshot)
        {
            if (!_recording || snapshot == null)
                return;

            if (Volatile.Read(ref _pendingRecordCount) >= MaximumPendingRecords)
                return;

            if (TryEnqueue(new PendingRecord(RecordKind.Sample, BuildSampleLine(snapshot))))
                WorkAvailable.Set();
        }

        public static bool EnqueueSpike(Func<string> buildSpike)
        {
            if (buildSpike == null || _stopping || _writerThread == null || !_writerThread.IsAlive)
                return false;

            if (!TryEnqueue(new PendingRecord(buildSpike)))
                return false;

            WorkAvailable.Set();
            return true;
        }

        public static bool EnqueueHookshotRecord(HookshotCaptureRecord record)
        {
            if (!_recording
                || _writerThread == null
                || !_writerThread.IsAlive)
            {
                return false;
            }

            if (!TryEnqueue(new PendingRecord(record)))
                return false;

            WorkAvailable.Set();
            return true;
        }

        // One line per telemetry second, built by PerformanceProfiler.BuildAllocationLine.
        public static void EnqueueAllocations(string line)
        {
            if (!_recording || string.IsNullOrEmpty(line))
                return;
            if (TryEnqueue(new PendingRecord(RecordKind.Allocation, line)))
                WorkAvailable.Set();
        }

        // One line per telemetry second, built by PerformanceProjectileCosts.TakeSecondLine.
        public static void EnqueueProjectiles(string line)
        {
            if (!_recording || string.IsNullOrEmpty(line))
                return;
            if (TryEnqueue(new PendingRecord(RecordKind.Projectiles, line)))
                WorkAvailable.Set();
        }

        internal static bool EnqueueEntity(SlowEntityRecord record)
        {
            if (!_recording || !TryEnqueue(new PendingRecord(record)))
                return false;
            WorkAvailable.Set();
            return true;
        }

        public static void Stop()
        {
            lock (LifecycleLock)
                StopLocked();
        }

        private static bool StopLocked()
        {
            Thread thread = _writerThread;
            if (thread == null)
                return true;

            _recording = false;
            _stopping = true;
            WorkAvailable.Set();
            if (thread.IsAlive && !thread.Join(2000))
            {
                LastError = "Telemetry writer did not stop within two seconds.";
                return false;
            }

            _writerThread = null;
            _stopping = false;
            return true;
        }

        private static void WriterLoop()
        {
            StreamWriter sessionWriter = null;
            StreamWriter spikeWriter = null;
            StreamWriter hookshotWriter = null;
            StreamWriter entityWriter = null;
            StreamWriter allocationWriter = null;
            StreamWriter projectileWriter = null;
            long allocationBytesWritten = 0L;
            long projectileBytesWritten = 0L;
            long sessionBytesWritten = 0L;
            long spikeBytesWritten = 0L;
            long hookshotBytesWritten = 0L;
            long entityBytesWritten = 0L;
            string spikeBasePath = SpikeLogPath;
            int spikePart = 0;
            try
            {
                while (!_stopping || !PendingRecords.IsEmpty)
                {
                    bool wroteAnything = false;
                    while (PendingRecords.TryDequeue(out PendingRecord record))
                    {
                        Interlocked.Decrement(ref _pendingRecordCount);
                        if (record.Kind == RecordKind.Sample)
                        {
                            if (sessionWriter == null)
                            {
                                sessionWriter = OpenWriter(SessionLogPath, false);
                                sessionWriter.Write(_sessionMetadata);
                                sessionWriter.WriteLine(_header);
                                sessionWriter.Flush();
                                sessionBytesWritten = sessionWriter.BaseStream.Position;
                            }

                            wroteAnything |= TryWriteLine(
                                sessionWriter,
                                record.Text,
                                ref sessionBytesWritten,
                                MaximumSampleFileBytes);
                        }
                        else if (record.Kind == RecordKind.Spike)
                        {
                            string line = record.BuildSpike();
                            int bytes = Encoding.UTF8.GetByteCount(line) + Encoding.UTF8.GetByteCount(Environment.NewLine);
                            if (bytes > MaximumDiagnosticRecordBytes)
                            {
                                LastError = "A performance spike record exceeded the record size limit.";
                                continue;
                            }
                            if (spikeWriter != null && spikeBytesWritten + bytes > MaximumSpikeFileBytes)
                            {
                                spikeWriter.Dispose();
                                spikeWriter = null;
                                spikeBytesWritten = 0L;
                                SpikeLogPath = Path.Combine(Path.GetDirectoryName(spikeBasePath),
                                    Path.GetFileNameWithoutExtension(spikeBasePath) + "-part" + (++spikePart) + ".jsonl");
                                PruneKnownDiagnostics(Path.GetDirectoryName(spikeBasePath));
                            }
                            if (spikeWriter == null)
                                spikeWriter = OpenWriter(SpikeLogPath, false);

                            wroteAnything |= TryWriteLine(
                                spikeWriter,
                                line,
                                ref spikeBytesWritten,
                                MaximumSpikeFileBytes);
                        }
                        else if (record.Kind == RecordKind.Allocation)
                        {
                            if (allocationWriter == null)
                            {
                                allocationWriter = OpenWriter(AllocationLogPath, false);
                                allocationWriter.Write(_sessionMetadata);
                                allocationWriter.WriteLine("utc,thread_allocated_bytes,top_categories (Name:bytes, nested categories overlap)");
                                allocationWriter.Flush();
                                allocationBytesWritten = allocationWriter.BaseStream.Position;
                            }
                            wroteAnything |= TryWriteLine(
                                allocationWriter,
                                record.Text,
                                ref allocationBytesWritten,
                                MaximumAllocationFileBytes);
                        }
                        else if (record.Kind == RecordKind.Projectiles)
                        {
                            if (projectileWriter == null)
                            {
                                projectileWriter = OpenWriter(ProjectileLogPath, false);
                                projectileWriter.Write(_sessionMetadata);
                                projectileWriter.WriteLine(PerformanceProjectileCosts.SecondLineHeader);
                                projectileWriter.Flush();
                                projectileBytesWritten = projectileWriter.BaseStream.Position;
                            }
                            wroteAnything |= TryWriteLine(
                                projectileWriter,
                                record.Text,
                                ref projectileBytesWritten,
                                MaximumProjectileFileBytes);
                        }
                        else if (record.Kind == RecordKind.Entity)
                        {
                            if (entityWriter == null)
                                entityWriter = OpenWriter(EntityLogPath, false);
                            if (entityBytesWritten < MaximumEntityFileBytes)
                            {
                                wroteAnything |= TryWriteLine(
                                    entityWriter,
                                    BuildEntityLine(record.EntityRecord),
                                    ref entityBytesWritten,
                                    MaximumEntityFileBytes);
                            }
                        }
                        else
                        {
                            if (hookshotWriter == null)
                            {
                                hookshotWriter = OpenWriter(HookshotLogPath, false);
                                hookshotWriter.Write(_sessionMetadata);
                                hookshotWriter.WriteLine(BuildHookshotHeader());
                                hookshotWriter.Flush();
                                hookshotBytesWritten = hookshotWriter.BaseStream.Position;
                            }

                            wroteAnything |= TryWriteLine(
                                hookshotWriter,
                                BuildHookshotLine(record.HookshotRecord),
                                ref hookshotBytesWritten,
                                MaximumHookshotFileBytes);
                        }
                    }

                    if (wroteAnything)
                    {
                        sessionWriter?.Flush();
                        spikeWriter?.Flush();
                        hookshotWriter?.Flush();
                        entityWriter?.Flush();
                        allocationWriter?.Flush();
                        projectileWriter?.Flush();
                    }

                    if (!_stopping)
                        WorkAvailable.WaitOne(1000);
                }
            }
            catch (Exception exception)
            {
                LastError = exception.GetType().Name + ": " + exception.Message;
                _recording = false;
            }
            finally
            {
                sessionWriter?.Dispose();
                spikeWriter?.Dispose();
                hookshotWriter?.Dispose();
                entityWriter?.Dispose();
                allocationWriter?.Dispose();
                projectileWriter?.Dispose();
            }
        }

        private static string BuildEntityLine(SlowEntityRecord record)
        {
            double millisecondsPerTick = 1000d / Stopwatch.Frequency;
            var timings = new Dictionary<string, double>();
            for (int i = 0; i < record.CategoryTicks.Length; i++)
            {
                double milliseconds = Math.Round(record.CategoryTicks[i] * millisecondsPerTick, 3);
                if (milliseconds > 0d)
                    timings.Add(((PerformanceCategory)i).ToString(), milliseconds);
            }
            return JsonSerializer.Serialize(new
            {
                utc = record.Utc,
                updateSequence = record.UpdateSequence,
                gameTick = record.GameTick,
                kind = record.Kind,
                type = record.Type,
                endType = record.EndType,
                content = record.Content,
                slot = record.Slot,
                identity = record.Identity,
                owner = record.Owner,
                elapsedMs = Math.Round(record.ElapsedTicks * millisecondsPerTick, 3),
                allocatedBytes = record.AllocatedBytes,
                gc0 = record.Gc0,
                gc1 = record.Gc1,
                gc2 = record.Gc2,
                failed = record.Failed,
                timingsMs = timings,
                followStart = record.FollowStart,
                followEnd = record.FollowEnd
            });
        }

        private static bool TryWriteLine(
            StreamWriter writer,
            string line,
            ref long bytesWritten,
            long maximumBytes)
        {
            string safeLine = line ?? string.Empty;
            long lineBytes = Encoding.UTF8.GetByteCount(safeLine)
                + Encoding.UTF8.GetByteCount(Environment.NewLine);
            if (lineBytes > maximumBytes - bytesWritten)
                return false;

            writer.WriteLine(safeLine);
            bytesWritten += lineBytes;
            return true;
        }

        private static bool TryEnqueue(PendingRecord record)
        {
            int count = Interlocked.Increment(ref _pendingRecordCount);
            if (count > MaximumPendingRecords)
            {
                Interlocked.Decrement(ref _pendingRecordCount);
                return false;
            }

            PendingRecords.Enqueue(record);
            return true;
        }

        private static string GetLogDirectory(string saveRoot)
        {
            return PerformanceRecordingPaths.GetLogDirectory(saveRoot);
        }

        private static void PruneKnownDiagnostics(string directory)
        {
            Mutex retentionMutex = null;
            bool ownsMutex = false;
            try
            {
                retentionMutex = new Mutex(false, "SariaMod.PerformanceTelemetry.Retention");
                try
                {
                    ownsMutex = retentionMutex.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    ownsMutex = true;
                }

                if (!ownsMutex)
                    return;

                DateTime utcNow = DateTime.UtcNow;
                DateTime maximumAgeCutoff = utcNow - MaximumDiagnosticAge;
                DateTime recentFileCutoff = utcNow - RecentFileProtection;
                List<FileInfo> retainedFiles = new List<FileInfo>();
                HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int patternIndex = 0; patternIndex < KnownDiagnosticSearchPatterns.Length; patternIndex++)
                {
                    string pattern = KnownDiagnosticSearchPatterns[patternIndex];
                    foreach (string path in Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly))
                    {
                        if (!seenPaths.Add(path))
                            continue;

                        FileInfo file = new FileInfo(path);
                        if (file.LastWriteTimeUtc < recentFileCutoff
                            && file.LastWriteTimeUtc < maximumAgeCutoff
                            && TryDeleteDiagnosticFile(file))
                        {
                            continue;
                        }

                        retainedFiles.Add(file);
                    }
                }

                retainedFiles.Sort((left, right) => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));
                long retainedBytes = 0L;
                for (int fileIndex = 0; fileIndex < retainedFiles.Count; fileIndex++)
                    retainedBytes += retainedFiles[fileIndex].Length;

                int retainedFileCount = retainedFiles.Count;
                string session = _sessionStem;
                long sessionBytes = 0L;
                if (!string.IsNullOrEmpty(session))
                    for (int fileIndex = 0; fileIndex < retainedFiles.Count; fileIndex++)
                        if (retainedFiles[fileIndex].Name.Contains(session, StringComparison.OrdinalIgnoreCase))
                            sessionBytes += retainedFiles[fileIndex].Length;
                bool keepSession = sessionBytes > 0L && sessionBytes <= MaximumActiveSessionBytes;
                for (int fileIndex = retainedFiles.Count - 1; fileIndex >= 0; fileIndex--)
                {
                    FileInfo file = retainedFiles[fileIndex];
                    bool recentlyModified = file.LastWriteTimeUtc >= recentFileCutoff;
                    bool withinCountLimit = retainedFileCount <= MaximumRetainedDiagnosticFiles;
                    bool withinByteLimit = retainedBytes <= MaximumKnownDiagnosticBytes;
                    if (withinCountLimit && withinByteLimit)
                        break;
                    if (recentlyModified || keepSession && file.Name.Contains(session, StringComparison.OrdinalIgnoreCase))
                        continue;

                    long fileLength = file.Length;
                    if (TryDeleteDiagnosticFile(file))
                    {
                        retainedBytes -= fileLength;
                        retainedFileCount--;
                    }
                }
            }
            catch (Exception exception)
            {
                if (string.IsNullOrEmpty(LastError))
                    LastError = "Diagnostic retention cleanup failed: " + exception.Message;
            }
            finally
            {
                if (ownsMutex)
                    retentionMutex?.ReleaseMutex();
                retentionMutex?.Dispose();
            }
        }

        private static bool TryDeleteDiagnosticFile(FileInfo file)
        {
            try
            {
                file.Delete();
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static StreamWriter OpenWriter(string path, bool append)
        {
            FileMode mode = append ? FileMode.Append : FileMode.Create;
            FileStream stream = new FileStream(path, mode, FileAccess.Write, FileShare.ReadWrite);
            return new StreamWriter(stream, new UTF8Encoding(false));
        }

        private static string BuildHeader()
        {
            StringBuilder builder = new StringBuilder(4096);
            builder.Append("utc,role,fps,ups,frame_current_ms,frame_average_ms,frame_p95_ms,frame_max_ms");
            builder.Append(",update_current_ms,update_average_ms,update_p95_ms,update_max_ms");
            builder.Append(",allocated_bytes_per_second,managed_memory_bytes,gc0,gc1,gc2,hitch_count,last_hitch_ms,profiler_overhead_ms");

            for (int index = 0; index < (int)PerformanceCounter.Count; index++)
            {
                builder.Append(",counter_");
                builder.Append(((PerformanceCounter)index).ToString());
            }

            for (int index = 0; index < (int)PerformanceCategory.Count; index++)
            {
                string name = ((PerformanceCategory)index).ToString();
                builder.Append(",timing_");
                builder.Append(name);
                builder.Append("_current_ms,timing_");
                builder.Append(name);
                builder.Append("_average_ms,timing_");
                builder.Append(name);
                builder.Append("_p95_ms,timing_");
                builder.Append(name);
                builder.Append("_max_ms");
            }

            return builder.ToString();
        }

        private static string BuildHookshotHeader()
        {
            return "utc,event,session,projectile,tick,right_click,mouse_x,mouse_y,tile_collide,actual_x,actual_y,visual_x,visual_y,velocity_x,velocity_y,actual_step,visual_step,actual_moved,visual_moved,laser_clamp,attached,retracting,tile_collision_count,last_tile_collision_tick";
        }

        private static string BuildHookshotLine(HookshotCaptureRecord record)
        {
            HookshotMotionDiagnostic diagnostic = record.Diagnostic;
            StringBuilder builder = new StringBuilder(512);
            builder.Append(record.UtcTime.ToString("O", CultureInfo.InvariantCulture));
            builder.Append(',').Append(record.EventName);
            builder.Append(',').Append(record.SessionId.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(diagnostic.ProjectileIdentity.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(diagnostic.UpdateTick.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(record.RightClickHeld ? "true" : "false");
            builder.Append(',').Append(record.MouseX.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(record.MouseY.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(diagnostic.TileCollideEnabled ? "true" : "false");
            AppendNumber(builder, diagnostic.ActualCenter.X);
            AppendNumber(builder, diagnostic.ActualCenter.Y);
            AppendNumber(builder, diagnostic.VisualCenter.X);
            AppendNumber(builder, diagnostic.VisualCenter.Y);
            AppendNumber(builder, diagnostic.Velocity.X);
            AppendNumber(builder, diagnostic.Velocity.Y);
            AppendNumber(builder, diagnostic.ActualStepDistance);
            AppendNumber(builder, diagnostic.VisualStepDistance);
            builder.Append(',').Append(diagnostic.ActualMoved ? "true" : "false");
            builder.Append(',').Append(diagnostic.VisualMoved ? "true" : "false");
            builder.Append(',').Append(diagnostic.VisualClampedToLaserEndpoint ? "true" : "false");
            builder.Append(',').Append(diagnostic.IsAttached ? "true" : "false");
            builder.Append(',').Append(diagnostic.IsRetracting ? "true" : "false");
            builder.Append(',').Append(diagnostic.TileCollisionCount.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(diagnostic.LastTileCollisionTick.ToString(CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static string BuildSampleLine(PerformanceSnapshot snapshot)
        {
            StringBuilder builder = new StringBuilder(4096);
            builder.Append(snapshot.UtcTime.ToString("O", CultureInfo.InvariantCulture));
            builder.Append(',').Append(GetRoleTag());
            AppendNumber(builder, snapshot.FramesPerSecond);
            AppendNumber(builder, snapshot.UpdatesPerSecond);
            AppendTiming(builder, snapshot.FrameTiming);
            AppendTiming(builder, snapshot.UpdateTiming);
            builder.Append(',').Append(snapshot.AllocatedBytesPerSecond.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(snapshot.ManagedMemoryBytes.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(snapshot.GenerationZeroCollections.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(snapshot.GenerationOneCollections.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(snapshot.GenerationTwoCollections.ToString(CultureInfo.InvariantCulture));
            builder.Append(',').Append(snapshot.HitchCount.ToString(CultureInfo.InvariantCulture));
            AppendNumber(builder, snapshot.LastHitchMilliseconds);
            AppendNumber(builder, snapshot.ProfilerOverheadMilliseconds);

            long[] counterValues = new long[(int)PerformanceCounter.Count];
            for (int index = 0; index < snapshot.Counters.Count; index++)
                counterValues[(int)snapshot.Counters[index].Counter] = snapshot.Counters[index].Value;
            for (int index = 0; index < counterValues.Length; index++)
                builder.Append(',').Append(counterValues[index].ToString(CultureInfo.InvariantCulture));

            PerformanceTimingSnapshot[] timingValues = new PerformanceTimingSnapshot[(int)PerformanceCategory.Count];
            for (int index = 0; index < snapshot.Categories.Count; index++)
                timingValues[(int)snapshot.Categories[index].Category] = snapshot.Categories[index].Timing;
            for (int index = 0; index < timingValues.Length; index++)
                AppendTiming(builder, timingValues[index]);

            return builder.ToString();
        }

        private static void AppendTiming(StringBuilder builder, PerformanceTimingSnapshot timing)
        {
            AppendNumber(builder, timing.CurrentMilliseconds);
            AppendNumber(builder, timing.AverageMilliseconds);
            AppendNumber(builder, timing.P95Milliseconds);
            AppendNumber(builder, timing.MaximumMilliseconds);
        }

        private static void AppendNumber(StringBuilder builder, double value)
        {
            builder.Append(',').Append(value.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static string GetRoleTag()
        {
            if (Main.netMode == NetmodeID.Server)
                return "SV";
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return "MC";
            return "SP";
        }
    }
}
