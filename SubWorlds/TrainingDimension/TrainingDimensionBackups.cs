using System;
using System.IO;
using System.Reflection;
using Ionic.Zip;
using MonoMod.RuntimeDetour.HookGen;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimensionBackups : ModSystem
    {
        private delegate void Archive(Action<ZipFile, bool, string> save, bool cloud, string directory, string name, string path);
        private delegate void ArchiveHook(Archive original, Action<ZipFile, bool, string> save, bool cloud, string directory, string name, string path);
        private MethodInfo archive;

        public override void Load()
        {
            archive = typeof(Main).Assembly.GetType("Terraria.ModLoader.BackupIO")?
                .GetMethod("RunArchiving", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException("Terraria.ModLoader.BackupIO", "RunArchiving");
            HookEndpointManager.Add(archive, (ArchiveHook)Redirect);
        }

        public override void Unload()
        {
            if (archive != null) HookEndpointManager.Remove(archive, (ArchiveHook)Redirect);
            archive = null;
        }

        internal static string BackupDirectory(string path, string normalDirectory)
        {
            if (string.IsNullOrEmpty(path)) return normalDirectory;
            string root = Path.GetFullPath(Path.Combine(TrainingDimensionStorage.Root, "Saves")) + Path.DirectorySeparatorChar;
            string file = Path.GetFullPath(path);
            return file.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Path.GetDirectoryName(file), "Backups") : normalDirectory;
        }

        private static void Redirect(Archive original, Action<ZipFile, bool, string> save, bool cloud, string directory, string name, string path) =>
            original(save, cloud, cloud ? directory : BackupDirectory(path, directory), name, path);
    }
}
