using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Runs the same compiled BuildHeatArtworkField entrypoint against either DLL.
// --baseline omits tests for the newly added pair helper; it never substitutes
// a benchmark-only construction algorithm for the production method.
internal static class HeatArtworkPerformanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private static Action<int, int, int, int> build;
    private const int Warmup = 96, Batches = 12, PassesPerBatch = 32;

    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault(arg => !arg.StartsWith("--"))
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { InitializePaths(); Run(args.Contains("--baseline")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool baseline)
    {
        Console.WriteLine("Compiled mod: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        build = Heat.GetMethod("BuildHeatArtworkField", All).CreateDelegate<Action<int, int, int, int>>();
        HeatVisualPreparationRuntimeTests.Run(baseline);
        HeatVisualBuildRuntimeTests.Run(baseline);
        if (!baseline) HeatArtworkBuildRuntimeTests.Run();
        if (!baseline) HeatArtworkPreparationRuntimeTests.Run();
        using var saved = new TileThermalFixtureState();
        Projectile[] projectiles = GameMain.projectile;
        int mode = GameMain.netMode;
        object tick = typeof(GameMain).GetField("_gameUpdateCount", All).GetValue(null);
        try
        {
            GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
            GameMain.netMode = NetmodeID.SinglePlayer;
            FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
            clock.SetValue(null, Convert.ChangeType(12000, clock.FieldType));
            foreach (int seedCount in new[] { 300, 500 })
            foreach (int historyCount in new[] { 0, 8192 })
                Benchmark(baseline, seedCount, historyCount);
        }
        finally
        {
            GameMain.projectile = projectiles; GameMain.netMode = mode;
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, tick);
        }
        HeatVisualRebuildPerformanceRuntimeTests.Run(baseline);
    }

    private static object Exposure(int tick, float strength, int newestTick, float newestStrength)
    {
        Type type = Heat.GetNestedType("ArtworkExposure", All);
        object result = Activator.CreateInstance(type);
        type.GetField("Tick", All).SetValue(result, tick);
        type.GetField("Strength", All).SetValue(result, strength);
        type.GetField("NewestTick", All).SetValue(result, newestTick);
        type.GetField("NewestStrength", All).SetValue(result, newestStrength);
        return result;
    }

    private static void Benchmark(bool baseline, int seedCount, int historyCount)
    {
        var seeds = (Dictionary<(int x, int y), float>)Map("heatArtworkSeeds");
        IDictionary seedTicks = Map("heatArtworkSeedTicks"), history = Map("heatArtworkHistory");
        IDictionary values = Map("heatArtworkCurrent"), ticks = Map("heatArtworkTicks");
        seeds.Clear(); seedTicks.Clear(); history.Clear(); values.Clear(); ticks.Clear();
        Heat.GetField("heatArtworkBeamSamples", All).SetValue(null, 0);
        Heat.GetField("heatArtworkBeams", All).SetValue(null, 0);
        int columns = seedCount == 300 ? 30 : 50;
        for (int i = 0; i < seedCount; i++)
        {
            var key = (960 + i % columns, 459 + i / columns * 2);
            float strength = 0.25f + (i % 31) * 0.023f;
            seeds.Add(key, strength);
            seedTicks.Add(key, Exposure(11000 + i % 11, strength, 11900 + i % 17, strength * 0.45f));
        }
        for (int i = 0; i < historyCount; i++)
            history.Add((900 + i % 128, 440 + i / 128),
                Exposure(10940 + i % 30, 0.5f + i % 20 * 0.02f, 11960 + i % 20, 0.2f + i % 13 * 0.025f));

        // A 2256x1424-pixel camera cache including its margin. History extends
        // beyond the view, matching a retained global field during movement.
        void BuildOnce()
        {
            values.Clear(); ticks.Clear();
            build(1900, 900, 2040, 988);
        }
        for (int i = 0; i < Warmup; i++) BuildOnce();
        var timings = new double[Batches * PassesPerBatch];
        var batchMeans = new double[Batches];
        long allocated = 0;
        double toMilliseconds = 1000.0 / Stopwatch.Frequency;
        for (int batch = 0; batch < Batches; batch++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            double total = 0;
            for (int pass = 0; pass < PassesPerBatch; pass++)
            {
                values.Clear(); ticks.Clear();
                long start = Stopwatch.GetTimestamp();
                build(1900, 900, 2040, 988);
                double elapsed = (Stopwatch.GetTimestamp() - start) * toMilliseconds;
                timings[batch * PassesPerBatch + pass] = elapsed;
                total += elapsed;
            }
            allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            batchMeans[batch] = total / PassesPerBatch;
        }
        Array.Sort(timings); Array.Sort(batchMeans);
        Console.WriteLine($"{(baseline ? "BEFORE" : "AFTER")} artwork seeds={seedCount}, retained={historyCount}, output={values.Count}: "
            + $"mean={timings.Average():F3} ms, median={timings[timings.Length / 2]:F3} ms, p95={timings[(int)(timings.Length * .95)]:F3} ms, "
            + $"batchMedian={batchMeans[Batches / 2]:F3} ms, batchP95={batchMeans[(int)(Batches * .95)]:F3} ms, "
            + $"allocated={allocated} bytes total/{allocated / (double)timings.Length:F2} bytes per build, batches={Batches}x{PassesPerBatch}.");
        if (values.Count == 0 || history.Count != historyCount || seeds.Count != seedCount)
            throw new InvalidOperationException("Artwork benchmark fixture lost its seeded workload.");
        if (allocated != 0) throw new InvalidOperationException("Warm artwork construction allocated managed memory.");
    }
}
