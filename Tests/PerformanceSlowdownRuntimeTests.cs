using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using SariaMod.Performance;
using Main = Terraria.Main;

internal static class PerformanceSlowdownRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Type Profiler = typeof(PerformanceProfiler);
    private static readonly Type Policy = Profiler.Assembly.GetType("SariaMod.Performance.PerformanceSlowdownCapture");
    private static readonly Type Writer = Profiler.Assembly.GetType("SariaMod.Performance.PerformanceTelemetryWriter");
    private static int checks;
    private static object Call(Type type, string method, params object[] args) => type.GetMethod(method, All).Invoke(null, args);
    private static void Set(Type type, string field, object value) => type.GetField(field, All).SetValue(null, value);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }
    private static string Evaluate(long time, double frame, double update = 0, int updates = 1,
        bool menu = false, bool paused = false, bool headless = false)
        => Call(Policy, "Evaluate", time, frame, update, updates, menu, paused, headless).ToString();

    internal static void Run()
    {
        CheckRecordingPaths();
        long start = Stopwatch.GetTimestamp();
        long ready = start + Stopwatch.Frequency * 15;
        Call(Policy, "BeginWorld");
        Check(Evaluate(start, 900) == "None" && Evaluate(ready - 1, 900) == "None",
            "startup stalls are ignored for 15 seconds from the first world frame");
        Check(Evaluate(ready, 45).Contains("LongFrame"), "first post-startup missed frame triggers automatically");
        Call(Policy, "BeginWorld"); Evaluate(start, 16.667);
        string result = "";
        for (int i = 0; i < 60; i++) result = Evaluate(ready + i, 18);
        Check(result.Contains("LowFrameRate") && !result.Contains("LongFrame"),
            "sustained 55 FPS is captured even without any individual long frame");
        Call(Policy, "BeginWorld"); Evaluate(start, 16.667);
        for (int i = 0; i < 60; i++) result = Evaluate(ready + i, 1000d / 60d, updates: i % 10 == 0 ? 0 : 1);
        Check(result.Contains("LowUpdateRate") && !result.Contains("LowFrameRate"),
            "low simulation rate is captured even when rendering remains at 60 FPS");
        Check(Evaluate(ready, 16, 18).Contains("SlowUpdate"), "an over-budget update triggers independently of drawing");
        Check(Evaluate(ready, 900, menu: true) == "None", "menu and world-exit delays do not start automatic events");
        Call(Policy, "EndWorld");
        Check(Evaluate(ready, 900) == "None", "worker-thread world exit disables new automatic captures");
        Call(Policy, "BeginWorld"); Evaluate(start, 16);
        for (int i = 0; i < 120; i++)
        {
            double jitter = i % 2 == 0 ? 15 : 18.333333;
            result = Evaluate(ready + i, jitter);
            if (result != "None") throw new Exception("Normal 60 FPS jitter triggered: " + result);
        }
        Check(result == "None", "ordinary 60 FPS timing jitter does not generate recordings");
        for (int i = 0; i < 60; i++) result = Evaluate(ready, 16, updates: 0, paused: true);
        Check(result == "None" && Evaluate(ready, 16) == "None", "pause and resume do not invent a low update rate");
        Check(Evaluate(ready, 70000).Contains("LongFrame"), "very long stalls remain recordable");
        Check(Evaluate(ready, 16, 18, headless: true).Contains("SlowUpdate"), "server update stalls are also captured");

        Main.gameMenu = false; Main.gamePaused = false; Main.dedServ = false;
        Call(Profiler, "Initialize");
        try
        {
            new PerformanceProfilerSystem().OnWorldLoad();
            Action frame = (Action)Profiler.GetMethod("RecordFrame", All).CreateDelegate(typeof(Action));
            frame();
            Set(Profiler, "_lastFrameTimestamp", Stopwatch.GetTimestamp() - Stopwatch.Frequency / 10);
            frame();
            Check(!PerformanceProfiler.IsCaptureEnabled
                && Profiler.GetField("_activeHitch", All).GetValue(null) == null,
                "a real profiler startup frame starts no capture while the recording button is off");
            Set(Policy, "readyTimestamp", 1L);
            Set(Profiler, "_lastFrameTimestamp", Stopwatch.GetTimestamp() - Stopwatch.Frequency / 10);
            frame();
            Check(Profiler.GetField("_activeHitch", All).GetValue(null) != null,
                "post-startup wall-frame stall starts a real automatic capture with recording off");
            // Quit before the post-frame window completes. Shutdown must preserve this event.
        }
        finally { Call(Profiler, "Shutdown"); Call(Policy, "EndWorld"); }
        string spikePath = PerformanceProfiler.SpikeRecordingPath;
        using (var json = JsonDocument.Parse(File.ReadAllLines(spikePath).Single()))
        {
            var root = json.RootElement;
            Check(root.GetProperty("automatic").GetBoolean()
                && root.GetProperty("trigger").GetString().Contains("LongFrame")
                && root.GetProperty("maximumFrameMs").GetDouble() >= 90
                && root.GetProperty("frames").GetArrayLength() >= 1,
                "shutdown flushes a partial automatic event with trigger, peak and frame history");
        }
        Check(!File.Exists(PerformanceProfiler.SessionRecordingPath),
            "automatic spikes do not enable continuous CSV recording or per-entity tracing");

        // Enough immutable records to fill one file, without generating a long test session.
        Call(Writer, "Initialize");
        int gameThread = Environment.CurrentManagedThreadId;
        int formatted = 0;
        bool usedGameThread = false;
        string padding = new string('x', 240000);
        try
        {
            for (int i = 0; i < 72; i++)
            {
                int index = i;
                Func<string> build = () =>
                {
                    usedGameThread |= Environment.CurrentManagedThreadId == gameThread;
                    Interlocked.Increment(ref formatted);
                    return "{\"index\":" + index + ",\"padding\":\"" + padding + "\"}";
                };
                if (!(bool)Call(Writer, "EnqueueSpike", build))
                    throw new Exception("Automatic writer rejected event " + i);
            }
        }
        finally { Call(Writer, "Stop"); }
        string lastPart = PerformanceProfiler.SpikeRecordingPath;
        Check(!usedGameThread && formatted == 72, "spike JSON formatting runs on the background writer and shutdown drains its queue");
        Check(lastPart.Contains("-part1.jsonl") && File.ReadLines(lastPart).Last().Contains("\"index\":71"),
            "full spike files roll over and retain later events instead of silently stopping");
        Check((string)Writer.GetProperty("LastError").GetValue(null) == string.Empty, "automatic writer finished without errors");
        string[] recordedFiles = Directory.GetFiles(Main.SavePath, "*", SearchOption.AllDirectories);
        Check(recordedFiles.Length > 0 && recordedFiles.All(path => Path.GetFullPath(path).Length < 240),
            "profiler fixture files, including rollover parts, remain below the Windows path limit with headroom");
        Console.WriteLine("Automatic spike fixture: " + spikePath);
        Console.WriteLine($"Completed {checks} automatic slowdown capture checks.");
    }

    private static void CheckRecordingPaths()
    {
        Type paths = Profiler.Assembly.GetType("SariaMod.Performance.PerformanceRecordingPaths");
        string fixture = Path.Combine(Main.SavePath, "PathFixture");
        string checkout = Path.Combine(fixture, "SariaMod");
        Directory.CreateDirectory(Path.Combine(checkout, "Performance"));
        File.WriteAllText(Path.Combine(checkout, "SariaMod.csproj"), "<Project />");
        string save = Path.Combine(fixture, "Saves");
        string expected = Path.GetFullPath(Path.Combine(checkout, "Performance", "Temporary", "Logs"));
        Check((string)Call(paths, "ResolveDirectory", save, checkout) == expected,
            "a verified source checkout routes all performance recordings under Performance/Temporary/Logs");
        string fallback = Path.GetFullPath(Path.Combine(save, "SariaMod", "Performance", "Temporary", "Logs"));
        Check((string)Call(paths, "ResolveDirectory", save, Path.Combine(fixture, "missing")) == fallback,
            "source-free installs use a Performance folder without creating another mod checkout");
        Call(paths, "LocateSourceCheckout");
        try
        {
            Check((string)Call(paths, "GetLogDirectory", save)
                == Path.GetFullPath(Path.Combine("Performance", "Temporary", "Logs")),
                "the compiler's source path locates this actual checkout despite tModLoader's different save directory");
        }
        finally { Call(paths, "ClearSourceCheckout"); }
    }
}
