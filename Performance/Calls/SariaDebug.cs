using Microsoft.Xna.Framework;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    /// <summary>
    /// General-purpose debug logger for SariaMod.
    ///
    /// General log   -> debugsaria.txt         (all tags: Spawn, FrozenGore, etc.)
    /// Owner follow  -> debugsaria_owner.txt   (path-follow state when this client owns Saria)
    /// Client follow -> debugsaria_client.txt  (path-follow state on non-owner clients)
    ///
    /// All files are cleared on each mod Load(). Written to the active tModLoader save folder.
    /// </summary>
    public static class SariaDebug
    {
        private static string BaseDir
        {
            get
            {
                string root = !string.IsNullOrWhiteSpace(Main.SavePath)
                    ? Main.SavePath
                    : AppContext.BaseDirectory;
                return Path.Combine(root, "SariaModLogs");
            }
        }

        private static string LogPath       => Path.Combine(BaseDir, "debugsaria.txt");
        private static string OwnerLogPath  => Path.Combine(BaseDir, "debugsaria_owner.txt");
        private static string ClientLogPath => Path.Combine(BaseDir, "debugsaria_client.txt");
        private static string _traceSessionId = string.Empty;
        private static long _traceStartTimestamp;

        private static string OwnerTracePath => Path.Combine(
            BaseDir,
            $"saria-follow-trace-owner-{Environment.ProcessId}-{_traceSessionId}.tsv");

        private static string ClientTracePath => Path.Combine(
            BaseDir,
            $"saria-follow-trace-client-{Environment.ProcessId}-{_traceSessionId}.tsv");

        private static bool _initialized = false;
        private const int MaximumQueuedWrites = 1024;
        private const long MaximumLogFileBytes = 8L * 1024L * 1024L;
        private const int MaximumLogLineCharacters = 4096;
        private const bool FollowTraceEnabled = false;
        private static readonly ConcurrentDictionary<string, byte> CappedPaths = new ConcurrentDictionary<string, byte>();
        private static readonly object QueuedWriterLock = new object();
        private static BlockingCollection<QueuedLogWrite> queuedWrites;
        private static Thread queuedWriterThread;

        private sealed class QueuedLogWrite
        {
            public QueuedLogWrite(string path, string line)
            {
                Path = path;
                Line = line;
            }

            public string Path { get; }
            public string Line { get; }
        }

        /// <summary>Call once at mod Load() to clear all log files for the new session.</summary>
        public static void Initialize()
        {
            Shutdown();
            try
            {
                string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                _traceSessionId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
                _traceStartTimestamp = Stopwatch.GetTimestamp();
                CappedPaths.Clear();
                // On a multiplayer session two processes (listen server + client, or two
                // clients on one PC) share these exact paths. Only clear the files when we
                // can take an exclusive lock instantly — a second process skips the wipe
                // instead of truncating the first one's live log mid-session.
                Directory.CreateDirectory(BaseDir);
                TryInitFile(LogPath,       $"=== SariaMod general log -- {ts} ==={System.Environment.NewLine}");
                TryInitFile(OwnerLogPath,  $"=== SariaMod follow log [OWNER] -- {ts} ==={System.Environment.NewLine}");
                TryInitFile(ClientLogPath, $"=== SariaMod follow log [CLIENT] -- {ts} ==={System.Environment.NewLine}");
                _initialized = true;
                EnsureQueuedWriter();
            }
            catch { }
        }

        private static string CreateTraceHeader(string role, string localTimestamp)
        {
            return $"# Saria follow trace v1\n"
                + $"# role={role} processId={Environment.ProcessId} netTag={NetTag} "
                + $"myPlayer={Main.myPlayer} localStart={localTimestamp} "
                + $"utcStart={DateTime.UtcNow:O} session={_traceSessionId}\n"
                + "utc\tsteadyMs\tprocessId\tnetTag\tmyPlayer\tevent\tdata\n";
        }

        /// <summary>Drains queued diagnostic lines before the mod unloads.</summary>
        public static void Shutdown()
        {
            _initialized = false;
            StopQueuedWriter();
        }

        private static void TryInitFile(string path, string header)
        {
            try
            {
                using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                using StreamWriter w = new StreamWriter(fs, new UTF8Encoding(false));
                w.Write(header);
            }
            catch { /* another process holds it — keep appending to the existing session file */ }
        }

        /// <summary>
        /// Appends a line using a shared-write FileStream. File.AppendAllText opens the
        /// file EXCLUSIVELY — when the listen server and a client (two processes) log to
        /// this same path, whoever loses the race throws and its line is silently eaten by
        /// the catch. That made entire subsystems look dead in multiplayer when they were
        /// logging fine. FileShare.ReadWrite lets both processes interleave lines.
        /// </summary>
        private static void AppendShared(string path, string line)
        {
            try
            {
                string safeLine = LimitText(line);
                byte[] lineBytes = Encoding.UTF8.GetBytes(safeLine + Environment.NewLine);
                using FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                long remainingBytes = MaximumLogFileBytes - fs.Length;
                if (lineBytes.LongLength > remainingBytes)
                {
                    CappedPaths.TryAdd(path, 0);
                    return;
                }

                fs.Write(lineBytes, 0, lineBytes.Length);
                fs.Flush(true);
                if (fs.Length >= MaximumLogFileBytes)
                    CappedPaths.TryAdd(path, 0);
            }
            catch { }
        }

        private static string LimitText(string value)
        {
            string safeValue = value ?? string.Empty;
            if (safeValue.Length <= MaximumLogLineCharacters)
                return safeValue;

            const string suffix = " [truncated]";
            return safeValue.Substring(0, MaximumLogLineCharacters - suffix.Length) + suffix;
        }

        private static bool EnsureQueuedWriter()
        {
            lock (QueuedWriterLock)
            {
                if (!_initialized)
                    return false;

                if (queuedWrites == null
                    || queuedWrites.IsAddingCompleted
                    || queuedWriterThread == null
                    || !queuedWriterThread.IsAlive)
                {
                    BlockingCollection<QueuedLogWrite> queue =
                        new BlockingCollection<QueuedLogWrite>(
                        new ConcurrentQueue<QueuedLogWrite>(),
                        MaximumQueuedWrites);
                    Thread writerThread = new Thread(() => ProcessQueuedWrites(queue))
                    {
                        IsBackground = true,
                        Name = "SariaMod diagnostic log writer"
                    };
                    queuedWrites = queue;
                    queuedWriterThread = writerThread;
                    writerThread.Start();
                }

                return true;
            }
        }

        private static bool TryQueueShared(string path, string line)
        {
            if (!EnsureQueuedWriter())
                return false;

            BlockingCollection<QueuedLogWrite> queue;
            lock (QueuedWriterLock)
                queue = queuedWrites;
            if (queue == null)
                return false;

            try
            {
                // Never block the game thread on diagnostic I/O. If the bounded
                // queue is full, drop this diagnostic line instead of retaining
                // an unbounded backlog or falling back to synchronous disk I/O.
                return queue.TryAdd(new QueuedLogWrite(path, LimitText(line)));
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static void ProcessQueuedWrites(
            BlockingCollection<QueuedLogWrite> queue)
        {
            foreach (QueuedLogWrite write in queue.GetConsumingEnumerable())
                AppendShared(write.Path, write.Line);
        }

        private static void StopQueuedWriter()
        {
            BlockingCollection<QueuedLogWrite> queue;
            Thread writerThread;
            lock (QueuedWriterLock)
            {
                queue = queuedWrites;
                writerThread = queuedWriterThread;
                if (queue == null)
                    return;

                if (!queue.IsAddingCompleted)
                    queue.CompleteAdding();
            }

            if (writerThread != null && Thread.CurrentThread != writerThread)
                writerThread.Join();

            lock (QueuedWriterLock)
            {
                if (ReferenceEquals(queuedWrites, queue))
                {
                    queuedWrites = null;
                    queuedWriterThread = null;
                }
            }

            queue.Dispose();
        }

        private static void WriteShared(string path, string line)
        {
            if (CappedPaths.ContainsKey(path))
                return;

            // Diagnostic I/O must never fall back to the game thread when the
            // writer is stopping or unavailable. Dropping one line is preferable
            // to introducing a synchronous disk stall during gameplay.
            TryQueueShared(path, line);
        }

        /// <summary>
        /// Short role prefix so interleaved multi-process logs are attributable:
        /// SP = singleplayer, MC = multiplayer client, SV = server (incl. listen server).
        /// </summary>
        private static string NetTag =>
            Main.netMode == NetmodeID.Server ? "SV" :
            Main.netMode == NetmodeID.MultiplayerClient ? "MC" : "SP";

        /// <summary>Write a timestamped message to debugsaria.txt and optionally in-game chat.</summary>
        public static void Log(string tag, string message, Color chatColor = default)
        {
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] [{NetTag}] [{LimitText(tag)}] {LimitText(message)}";
            if (_initialized)
            {
                WriteShared(LogPath, line);
            }
            if (chatColor != default && chatColor != Color.Transparent && !Main.dedServ)
                Main.NewText($"[{tag}] {message}", chatColor);
        }

        /// <summary>Write to debugsaria.txt only -- no chat output.</summary>
        public static void LogSilent(string tag, string message) => Log(tag, message, Color.Transparent);

        /// <summary>
        /// Write a path-follow state line to the appropriate role file.
        /// isOwner=true  -> debugsaria_owner.txt
        /// isOwner=false -> debugsaria_client.txt
        /// </summary>
        public static void LogFollow(bool isOwner, string message)
        {
            if (!_initialized) return;
            string path = isOwner ? OwnerLogPath : ClientLogPath;
            WriteShared(path, $"[{DateTime.Now:HH:mm:ss.fff}] [{NetTag}] {LimitText(message)}");
        }

        /// <summary>
        /// Writes a high-frequency, process-unique follow trace. The existing owner
        /// and client text logs remain intact, while this TSV avoids one client
        /// truncating the other client's capture during mod load and provides a
        /// stable event stream for cross-client comparison.
        /// </summary>
        public static void LogFollowTrace(bool isOwner, string eventName, string message)
        {
            if (!FollowTraceEnabled || !_initialized) return;

            string normalized = (message ?? string.Empty)
                .Replace('\t', ' ')
                .Replace('\r', ' ')
                .Replace('\n', ' ');
            normalized = LimitText(normalized);
            string safeEventName = LimitText(eventName);
            long elapsedTicks = Stopwatch.GetTimestamp() - _traceStartTimestamp;
            long steadyMilliseconds = elapsedTicks <= 0
                ? 0
                : elapsedTicks * 1000L / Stopwatch.Frequency;
            string line = $"{DateTime.UtcNow:O}\t{steadyMilliseconds}\t"
                + $"{Environment.ProcessId}\t{NetTag}\t{Main.myPlayer}\t"
                + $"{safeEventName}\t{normalized}";
            WriteShared(isOwner ? OwnerTracePath : ClientTracePath, line);
        }
    }
}
