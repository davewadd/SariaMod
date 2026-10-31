using System.IO;
using System.Runtime.CompilerServices;

namespace SariaMod.Performance
{
    internal static class PerformanceRecordingPaths
    {
        private static string sourceRoot;

        internal static void LocateSourceCheckout()
        {
            // The compiler supplies the location of this file. Do not search
            // unrelated folders or create a second ModSources checkout.
            string directory = Path.GetDirectoryName(CompiledSourceFile());
            sourceRoot = Directory.GetParent(directory)?.Parent?.FullName;
        }

        internal static void ClearSourceCheckout() => sourceRoot = null;

        private static string CompiledSourceFile([CallerFilePath] string path = "") => path;

        internal static string GetLogDirectory(string saveRoot) => ResolveDirectory(saveRoot, sourceRoot);

        internal static string ResolveDirectory(string saveRoot, string checkoutRoot)
        {
            if (!string.IsNullOrWhiteSpace(checkoutRoot)
                && File.Exists(Path.Combine(checkoutRoot, "SariaMod.csproj"))
                && Directory.Exists(Path.Combine(checkoutRoot, "Performance")))
                return Path.GetFullPath(Path.Combine(checkoutRoot, "Performance", "Temporary", "Logs"));

            // Distributed installs may not have the original source checkout.
            // Keep their recordings in a Performance folder in the save area.
            return Path.GetFullPath(Path.Combine(saveRoot, "SariaMod", "Performance", "Temporary", "Logs"));
        }
    }
}
