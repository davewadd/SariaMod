using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Terraria;

namespace SariaMod.SubWorlds
{
    internal static class TrainingDimensionStorage
    {
        private static string SourceFile([CallerFilePath] string path = "") => path;

        internal static string Root
        {
            get
            {
                string featureRoot = Directory.GetParent(Path.GetDirectoryName(SourceFile())).FullName;
                string sourceRoot = Directory.GetParent(featureRoot).FullName;
                return File.Exists(Path.Combine(sourceRoot, "SariaMod.csproj"))
                    ? featureRoot : Path.Combine(Main.SavePath, "SariaMod", "SubWorlds");
            }
        }

        internal static string CharacterDirectory(Guid owner)
        {
            if (owner == Guid.Empty)
                throw new ArgumentException("A TrainingDimension must belong to a character.", nameof(owner));
            return Path.Combine(Root, "Saves", owner.ToString("N"));
        }

        internal static string WorldPath(Guid owner) =>
            Path.Combine(CharacterDirectory(owner), "TrainingDimension", "TrainingDimension.wld");

        internal static string PracticePlayerPath(Guid owner) =>
            Path.Combine(CharacterDirectory(owner), "PracticeCharacter", "Practice.plr");

        internal static string MenuPositionPath(Guid owner) =>
            Path.Combine(CharacterDirectory(owner), "Settings", "TrainingMenuPosition.json");

        internal static void BackupBeforeExpansion(Guid owner)
        {
            string world = WorldPath(owner);
            if (!File.Exists(world)) return;
            string directory = Path.Combine(Path.GetDirectoryName(world), "Backups", "BeforeCastleExpansion");
            Directory.CreateDirectory(directory);
            foreach (string extension in new[] { ".wld", ".twld" })
            {
                string source = Path.ChangeExtension(world, extension);
                string destination = Path.Combine(directory, Path.GetFileName(source));
                if (File.Exists(source) && !File.Exists(destination)) File.Copy(source, destination, false);
            }
        }

        internal static void BackupBeforeCourseUpgrade(Guid owner, int previousVersion)
        {
            BackupCourseFiles(WorldPath(owner), previousVersion);
        }

        internal static string BackupCourseFiles(string world, int previousVersion)
        {
            if (!File.Exists(world)) return null;
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff");
            string directory = Path.Combine(Path.GetDirectoryName(world), "Backups",
                $"BeforeCourseV{TrainingDimensionCourse.Version}", $"FromV{previousVersion}-{stamp}");
            Directory.CreateDirectory(directory);
            foreach (string extension in new[] { ".wld", ".twld" })
            {
                string source = Path.ChangeExtension(world, extension);
                if (!File.Exists(source)) continue;
                string destination = Path.Combine(directory, Path.GetFileName(source));
                File.Copy(source, destination, false);
                using var original = File.OpenRead(source);
                using var copy = File.OpenRead(destination);
                using var sha = SHA256.Create();
                if (!CryptographicOperations.FixedTimeEquals(sha.ComputeHash(original), sha.ComputeHash(copy)))
                    throw new IOException("TrainingDimension backup verification failed. The course was not changed.");
            }
            return directory;
        }

        internal static bool SamePath(string first, string second) =>
            !string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(second)
            && string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

        internal static bool BelongsTo(Guid owner, string path) =>
            owner != Guid.Empty && SamePath(WorldPath(owner), path);
    }
}
