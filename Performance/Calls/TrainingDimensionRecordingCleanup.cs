using System;
using System.IO;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    public sealed class TrainingDimensionRecordingCleanup : ModSystem
    {
        public override void PostSetupContent() => RemoveAbandoned();

        internal static int RemoveAbandoned()
        {
            int removed = 0;
            string root = Path.Combine(PerformanceRecordingPaths.GetLogDirectory(Main.SavePath), "TrainingDimension");
            try
            {
                if (!Directory.Exists(root) || HasLinkedAncestor(root)) return 0;
                foreach (string owner in Directory.EnumerateDirectories(root))
                {
                    if (!Guid.TryParseExact(Path.GetFileName(owner), "N", out _) || HasLinkedAncestor(owner)) continue;
                    string pending = Path.Combine(owner, "PendingObservations");
                    if (!Directory.Exists(pending) || HasLinkedAncestor(pending)) continue;
                    foreach (string path in Directory.EnumerateFiles(pending, "*.jsonl"))
                    {
                        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                        try
                        {
                            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None,
                                1, FileOptions.DeleteOnClose)) { }
                            removed++;
                        }
                        catch (IOException) { } // Another game instance can still be recording this section.
                        catch (UnauthorizedAccessException error) { TrainingDimensionDiagnostics.RecordFailure(error); }
                    }
                    try { Directory.Delete(pending); }
                    catch (IOException) { }
                }
            }
            catch (Exception error) { TrainingDimensionDiagnostics.RecordFailure(error); }
            return removed;
        }

        private static bool HasLinkedAncestor(string path)
        {
            for (var directory = new DirectoryInfo(path); directory != null; directory = directory.Parent)
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return true;
            return false;
        }
    }
}
