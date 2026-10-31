using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// CPU-only fixture. Retains the original palette and nested byte-color lerps,
// independently of production helpers. Benchmarks omit graphics submission,
// texture lookup, game state validation and GPU work.
internal static class HeatTerrainPerformanceRuntimeLoader
{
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
        try { InitializePaths(); RunTests(args.Contains("--baseline")); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunTests(bool baseline) => HeatTerrainPerformanceRuntimeTests.Run(baseline);
}

internal static class HeatTerrainPerformanceRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static Type Heat => typeof(TileHeatManager);
    private delegate Color SampleColors(ReadOnlySpan<Color> colors, int x, int y);
    private static SampleColors sample;
    private static Func<float, Color> foundation, relief;
    private static Func<float, float, float, int, Color> emission, pigment;
    private static Rectangle[][] runs;
    private static int checks;
    private static long comparisons;
    private static ulong resultSink;
    private static class RenderSink
    {
        internal static Terraria.Graphics.VertexColors Vertices;
    }

    private static T Function<T>(string name) where T : Delegate => Heat.GetMethod(name, All).CreateDelegate<T>();
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL: molten terrain equivalence: " + message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    private static void Equal(Color actual, Color expected, string operation, int index)
    {
        comparisons++;
        if (actual.PackedValue != expected.PackedValue)
            throw new InvalidOperationException($"FAIL: {operation}, case {index}: actual={actual}, expected={expected}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(bool baseline)
    {
        Console.WriteLine("Compiled mod: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        sample = Function<SampleColors>("SampleMoltenTerrainColor");
        foundation = Function<Func<float, Color>>("MoltenTerrainFoundation");
        relief = Function<Func<float, Color>>("MoltenTerrainRelief");
        emission = Function<Func<float, float, float, int, Color>>("MoltenTerrainEmission");
        pigment = Function<Func<float, float, float, int, Color>>("MoltenTerrainPigment");
        runs = (Rectangle[][])Heat.GetField("moltenTerrainRuns", All).GetValue(null);
        ResetWorld();
        HeatMoltenTerrainRuntimeTests.Run();
        CheckInterpolation();
        CheckPalette();
        CheckBlendedVertexColors();
        Benchmark(baseline);
        Console.WriteLine($"Completed {checks} grouped molten-terrain checks with {comparisons:N0} exact RGBA comparisons.");
    }

    private static void ResetWorld()
    {
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        GameMain.sectionManager = null;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
        GameMain.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 800, 600));
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = true; GameMain.gameMenu = false;
        Heat.GetMethod("ClearAllHeat", All).Invoke(null, null); TileGlowManager.ClearAllGlows();
        GameMain.tileSolid[TileID.Stone] = true;
        GameMain.tileSolidTop[TileID.Stone] = GameMain.tileFrameImportant[TileID.Stone] = false;
        typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, 1000u);
    }

    private static void CheckInterpolation()
    {
        var random = new Random(90819);
        var colors = new Color[9];
        // All byte channels vary independently, including alpha and values that
        // are not premultiplied. This detects endpoint and intermediate rounding.
        for (int grid = 0; grid < 256; grid++)
        {
            for (int i = 0; i < colors.Length; i++) colors[i] = new Color(
                random.Next(256), random.Next(256), random.Next(256), random.Next(256));
            for (int y = 0; y <= 16; y++)
            for (int x = 0; x <= 16; x++)
                Equal(sample(colors, x, y), LegacySample(colors, x, y), "random interpolation", grid * 289 + y * 17 + x);
            foreach (Rectangle[] shape in runs)
            foreach (Rectangle run in shape)
            {
                Equal(sample(colors, run.Left, run.Top), LegacySample(colors, run.Left, run.Top), "run top-left", grid);
                Equal(sample(colors, run.Right, run.Top), LegacySample(colors, run.Right, run.Top), "run top-right", grid);
                Equal(sample(colors, run.Right, run.Bottom), LegacySample(colors, run.Right, run.Bottom), "run bottom-right", grid);
                Equal(sample(colors, run.Left, run.Bottom), LegacySample(colors, run.Left, run.Bottom), "run bottom-left", grid);
            }
        }
        Check(true, "all 289 local positions and every run vertex match legacy interpolation for 256 random color grids");

        for (int value = 0; value <= 255; value++)
        {
            for (int i = 0; i < colors.Length; i++) colors[i] = new Color(value, 255 - value, value / 2, (value * 3) & 255);
            for (int y = 0; y <= 16; y += 8)
            for (int x = 0; x <= 16; x += 8)
                Equal(sample(colors, x, y), LegacySample(colors, x, y), "exact grid anchor", value);
        }
        Check(true, "all byte values retain exact RGBA at the nine shared grid anchors");
    }

    private static void CheckPalette()
    {
        var random = new Random(90820);
        float[] special = { float.NaN, float.NegativeInfinity, float.PositiveInfinity, -1f, -0f, 0f,
            float.Epsilon, 1f / 255f, MathF.BitDecrement(0.16f), 0.16f, MathF.BitIncrement(0.16f),
            0.416f, MathF.BitDecrement(0.8f), 0.8f, MathF.BitIncrement(0.8f), 1f, 2f };
        float[] coordinates = { 0f, 8f, 16f, 1600f, 1800f, 134384f, 38384f, -16f,
            float.NaN, float.NegativeInfinity, float.PositiveInfinity };
        int[] ticks = { 0, 1, 59, 700, 3600, 1234567, int.MaxValue, int.MinValue };
        int index = 0;
        foreach (float coverage in special)
        {
            Equal(foundation(coverage), LegacyFoundation(coverage), "foundation limits", index);
            Equal(relief(coverage), LegacyRelief(coverage), "relief limits", index++);
            foreach (float x in coordinates)
            foreach (float y in coordinates)
            foreach (int tick in ticks)
            {
                Equal(emission(coverage, x, y, tick), LegacyEmission(coverage, x, y, tick), "emission limits", index);
                Equal(pigment(coverage, x, y, tick), LegacyPigment(coverage, x, y, tick), "pigment limits", index++);
            }
        }
        Check(true, "palette thresholds, out-of-range coverage, nonfinite guards and extreme ticks retain exact RGBA");

        for (int i = 0; i < 10000; i++)
        {
            float coverage = (float)random.NextDouble();
            float x = random.Next(8400) * 16f + random.Next(17);
            float y = random.Next(2400) * 16f + random.Next(17);
            int tick = random.Next(10000000);
            Equal(foundation(coverage), LegacyFoundation(coverage), "random foundation", i);
            Equal(relief(coverage), LegacyRelief(coverage), "random relief", i);
            Equal(emission(coverage, x, y, tick), LegacyEmission(coverage, x, y, tick), "random emission", i);
            Equal(pigment(coverage, x, y, tick), LegacyPigment(coverage, x, y, tick), "random pigment", i);
        }
        Check(true, "10,000 randomized coverage, world-coordinate and tick cases retain all four palette outputs exactly");
    }

    private static void CheckBlendedVertexColors()
    {
        var random = new Random(90821);
        var previous = new float[9]; var current = new float[9];
        var actual = new Color[9]; var expected = new Color[9];
        for (int test = 0; test < 60; test++)
        {
            for (int i = 0; i < 9; i++) { previous[i] = (float)random.NextDouble(); current[i] = (float)random.NextDouble(); }
            foreach (float blend in new[] { 0f, 0.125f, 0.5f, 0.875f, 1f })
            foreach (bool nativeRelief in new[] { false, true })
            {
                for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                {
                    int index = y * 3 + x;
                    float coverage = MathHelper.Lerp(previous[index], current[index], blend);
                    actual[index] = nativeRelief ? relief(coverage) : pigment(coverage, 1600 + x * 8, 1800 + y * 8, test * 73);
                    expected[index] = nativeRelief ? LegacyRelief(coverage) : LegacyPigment(coverage, 1600 + x * 8, 1800 + y * 8, test * 73);
                }
                for (int shape = 0; shape < runs.Length; shape++)
                foreach (Rectangle run in runs[shape])
                {
                    Equal(sample(actual, run.Left, run.Top), LegacySample(expected, run.Left, run.Top), "blended top-left", test);
                    Equal(sample(actual, run.Right, run.Top), LegacySample(expected, run.Right, run.Top), "blended top-right", test);
                    Equal(sample(actual, run.Right, run.Bottom), LegacySample(expected, run.Right, run.Bottom), "blended bottom-right", test);
                    Equal(sample(actual, run.Left, run.Bottom), LegacySample(expected, run.Left, run.Bottom), "blended bottom-left", test);
                }
            }
        }
        Check(true, "both render passes preserve every shape vertex throughout previous/current heat blending");
    }

    private static void Benchmark(bool baseline)
    {
        const int cells = 2500;
        var previous = new float[cells * 9]; var current = new float[cells * 9];
        var random = new Random(90822);
        for (int i = 0; i < previous.Length; i++) { previous[i] = (float)random.NextDouble(); current[i] = (float)random.NextDouble(); }
        Console.WriteLine("CPU preparation only: 2,500 cells, nine blended colors per pass, every run vertex, both foundation and relief. No GPU or draw submission.");
        foreach (bool mixed in new[] { false, true })
        {
            string label = mixed ? "mixed slopes and half blocks" : "full tiles";
            ulong legacy = Prepare(previous, current, mixed, LegacyPigment, LegacyRelief, LegacySample);
            ulong actual = Prepare(previous, current, mixed, pigment, relief, sample);
            Check(actual == legacy, label + " produces the same complete preparation checksum");
            Measure((baseline ? "BEFORE " : "AFTER ") + label, () => Prepare(previous, current, mixed, pigment, relief, sample));
        }
    }

    private static ulong Prepare(float[] previous, float[] current, bool mixed,
        Func<float, float, float, int, Color> getPigment, Func<float, Color> getRelief, SampleColors getSample)
    {
        Span<Color> colors = stackalloc Color[9];
        ulong checksum = 0;
        int cells = previous.Length / 9;
        for (int layer = 0; layer < 2; layer++)
        for (int cell = 0; cell < cells; cell++)
        {
            int worldX = (100 + cell % 50) * 16, worldY = (100 + cell / 50) * 16;
            for (int y = 0; y < 3; y++)
            for (int x = 0; x < 3; x++)
            {
                int node = y * 3 + x;
                float coverage = MathHelper.Lerp(previous[cell * 9 + node], current[cell * 9 + node], 0.625f);
                colors[node] = layer == 1 ? getRelief(coverage) : getPigment(coverage, worldX + x * 8, worldY + y * 8, 4381);
            }
            foreach (Rectangle run in runs[mixed ? cell % 6 : 0])
            {
                Color topLeft = getSample(colors, run.Left, run.Top), topRight = getSample(colors, run.Right, run.Top);
                Color bottomRight = getSample(colors, run.Right, run.Bottom), bottomLeft = getSample(colors, run.Left, run.Bottom);
                RenderSink.Vertices = new Terraria.Graphics.VertexColors(topLeft, topRight, bottomRight, bottomLeft);
                checksum += topLeft.PackedValue; checksum += topRight.PackedValue;
                checksum += bottomRight.PackedValue; checksum += bottomLeft.PackedValue;
            }
        }
        return checksum;
    }

    private static void Measure(string label, Func<ulong> prepare)
    {
        for (int i = 0; i < 8; i++) resultSink = prepare();
        const int passes = 40;
        var elapsed = new double[passes];
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < passes; i++)
        {
            long start = Stopwatch.GetTimestamp(); resultSink = prepare();
            elapsed[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Array.Sort(elapsed);
        Console.WriteLine($"{label}: median={elapsed[passes / 2]:F3} ms, p95={elapsed[(int)(passes * .95)]:F3} ms, allocations={allocated / passes} bytes/pass, checksum={resultSink}.");
        Check(allocated == 0, label + " prepares colors without managed allocation after warmup");
    }

    // Frozen pre-optimization palette and interpolation. Do not call production
    // palette helpers here: these formulas are the independent output oracle.
    private static readonly Color Shadow = new(68, 3, 2), Body = new(168, 12, 4),
        Highlight = new(255, 34, 5), Lava = new(255, 46, 6);

    private static float LegacyCoverage(float coverage) =>
        float.IsFinite(coverage) ? MathHelper.Clamp(coverage, 0f, 1f) : 0f;

    private static float LegacyHot(float intensity)
    {
        float amount = MathHelper.Clamp((intensity - 0.20f) / (1f - 0.20f), 0f, 1f);
        return amount * amount * (3f - 2f * amount);
    }

    private static Color LegacyBody(float intensity)
    {
        float hotAmount = LegacyHot(intensity);
        Color bodyColor = Color.Lerp(Shadow, Body, hotAmount);
        return Color.Lerp(bodyColor, Highlight, hotAmount * hotAmount * 0.58f);
    }

    private static Color LegacyFoundation(float coverage)
    {
        coverage = LegacyCoverage(coverage);
        float hot = LegacyHot(MathHelper.Clamp(coverage / 0.80f, 0f, 1f));
        return Color.Lerp(Shadow, Body, hot) * ((0.24f + hot * 0.42f) * coverage);
    }

    private static Color LegacyRelief(float coverage)
    {
        coverage = LegacyCoverage(coverage);
        float intensity = MathHelper.Clamp(coverage / 0.80f, 0f, 1f);
        float hot = LegacyHot(intensity);
        Color tint = LegacyBody(intensity) * ((0.30f + hot * 0.62f) * coverage);
        tint.A = 0;
        return tint;
    }

    private static Color LegacyEmission(float coverage, float worldX, float worldY, int tick)
    {
        coverage = LegacyCoverage(coverage);
        if (coverage <= 0f || !float.IsFinite(worldX) || !float.IsFinite(worldY)) return Color.Transparent;
        float hot = LegacyHot(MathHelper.Clamp(coverage / 0.80f, 0f, 1f));
        float pulse = 0.94f + MathF.Sin(tick * 0.035f + worldX * 0.009f + worldY * 0.007f) * 0.06f;
        float flow = MathF.Sin(worldX * 0.055f + MathF.Sin(worldY * 0.043f + tick * 0.018f) * 1.7f + tick * 0.022f);
        float crest = MathHelper.Clamp((flow - 0.70f) / 0.30f, 0f, 1f);
        float melt = MathHelper.Clamp((hot - 0.52f) / 0.48f, 0f, 1f);
        melt = melt * melt * (3f - 2f * melt);
        Color fill = Color.Lerp(Body, Lava, hot) * ((0.08f + hot * 0.22f) * coverage * pulse);
        Color highlight = Highlight * (0.075f * melt * crest * crest * coverage);
        return new Color(Math.Min(255, fill.R + highlight.R), Math.Min(255, fill.G + highlight.G),
            Math.Min(255, fill.B + highlight.B), 0);
    }

    private static Color LegacyPigment(float coverage, float worldX, float worldY, int tick)
    {
        Color baseColor = LegacyFoundation(coverage);
        Color glow = LegacyEmission(coverage, worldX, worldY, tick);
        return new Color(Math.Min(255, baseColor.R + glow.R), Math.Min(255, baseColor.G + glow.G),
            Math.Min(255, baseColor.B + glow.B), (int)baseColor.A);
    }

    private static Color LegacySample(ReadOnlySpan<Color> colors, int x, int y)
    {
        int gx = Math.Min(x / 8, 1), gy = Math.Min(y / 8, 1);
        float fx = (x - gx * 8) / 8f, fy = (y - gy * 8) / 8f;
        return Color.Lerp(Color.Lerp(colors[gy * 3 + gx], colors[gy * 3 + gx + 1], fx),
            Color.Lerp(colors[(gy + 1) * 3 + gx], colors[(gy + 1) * 3 + gx + 1], fx), fy);
    }
}
