using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.SubWorlds;

internal static partial class TrainingDimensionRuntimeTests
{
    private static readonly string TestWorkspace = Path.GetFullPath(".");
    private static readonly string TestBuildRoot = Path.Combine(TestWorkspace, "Performance", "Temporary", "Builds", "TrainingChecks");
    private static readonly string TestLogRoot = Path.Combine(TestWorkspace, "Performance", "Temporary", "Logs", "TrainingChecks");
    private static MethodInfo logDirectoryMethod;
    private static readonly Func<string, string> testLogDirectory = _ => TestLogRoot;
    private static FileStream testLock;

    private static void PrepareTestFiles()
    {
        Directory.CreateDirectory(TestBuildRoot);
        testLock = new FileStream(Path.Combine(TestBuildRoot, "run.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        Directory.CreateDirectory(TestLogRoot);
        // Keep synthetic recordings isolated, without nesting a second mod save tree.
        logDirectoryMethod = typeof(TrainingDimension).Assembly.GetType("SariaMod.Performance.PerformanceRecordingPaths", true)
            .GetMethod("GetLogDirectory", All);
        HookEndpointManager.Add(logDirectoryMethod, testLogDirectory);
    }

    private static void ReleaseTestFiles()
    {
        if (testLock == null) return;
        try
        {
            Type recorder = typeof(TrainingDimension).Assembly.GetType("SariaMod.Performance.TrainingDimensionRecorder", true);
            recorder.GetMethod("End", All).Invoke(null, new object[] { "fixture-cleanup" });
            ((Task)recorder.GetProperty("Completion", All).GetValue(null)).GetAwaiter().GetResult();
            if (logDirectoryMethod != null) HookEndpointManager.Remove(logDirectoryMethod, testLogDirectory);
            testLock.Dispose();
            testLock = null;
            DeleteTestDirectory(TestLogRoot);
            DeleteTestDirectory(TestBuildRoot);
        }
        catch (Exception error) { Console.Error.WriteLine("Test fixture cleanup failed: " + error); }
    }

    private static void DeleteTestDirectory(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string temporary = Path.Combine(TestWorkspace, "Performance", "Temporary") + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(temporary, StringComparison.OrdinalIgnoreCase)
            || (fullPath != TestBuildRoot && fullPath != TestLogRoot))
            throw new IOException("Refusing cleanup outside the isolated TrainingChecks directories.");
        if (!Directory.Exists(fullPath)) return;
        for (var ancestor = new DirectoryInfo(fullPath); ancestor != null && ancestor.FullName != TestWorkspace; ancestor = ancestor.Parent)
            if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing linked test directory: " + ancestor.FullName);
        var directories = new Stack<string>();
        directories.Push(fullPath);
        while (directories.Count > 0)
            foreach (string entry in Directory.EnumerateFileSystemEntries(directories.Pop()))
            {
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Refusing linked test fixture contents.");
                if ((attributes & FileAttributes.Directory) != 0) directories.Push(entry);
            }
        Directory.Delete(fullPath, true);
    }
}
