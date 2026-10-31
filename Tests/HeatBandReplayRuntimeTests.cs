using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

// Compare the reused admission plan against a fresh production build on the
// same assembly, source order and world. Existing band tests separately retain
// the independent legacy admission oracle; these cases exercise cache lifetime.
internal static class HeatBandReplayRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager);
    private static readonly Type SourceType = Heat.GetNestedType("HeatHazardFogSource", All);
    private static Action<bool> setup;
    private static Action rebuild, finish, clearReplay;
    private static Func<bool> replay;
    private static Func<string> fieldFingerprint;
    private static Func<bool, string> drawFingerprint;
    private static Action<int, float> writeStrength;
    private static int checks;
    private static IDictionary Map(string name) => (IDictionary)Heat.GetField(name, All).GetValue(null);
    private static IList Sources => (IList)Heat.GetField("heatHazardFogSources", All).GetValue(null);
    private static T State<T>(string name) => (T)Heat.GetField(name, All).GetValue(null);
    private static T Read<T>(object value, string field) => (T)value.GetType().GetField(field, All).GetValue(value);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: heat band replay: " + message);
        checks++;
    }

    internal static void Run()
    {
        Type fixture = typeof(HeatVisualRebuildPerformanceRuntimeTests);
        setup = fixture.GetMethod("SetUp", All).CreateDelegate<Action<bool>>();
        fieldFingerprint = fixture.GetMethod("Fingerprint", All).CreateDelegate<Func<string>>();
        clearReplay = Heat.GetMethod("ClearHeatBandReplayCache", All).CreateDelegate<Action>();
        replay = Heat.GetMethod("TryReplayHeatBandBuild", All).CreateDelegate<Func<bool>>();
        FieldInfo current = Heat.GetField("heatBandCurrent", All);
        finish = Expression.Lambda<Action>(Expression.Block(
            Expression.Call(Expression.Field(null, current), current.FieldType.GetMethod("Clear")),
            Expression.Call(Heat.GetMethod("FinishHeatHazardFogSample", All)))).Compile();
        rebuild = Expression.Lambda<Action>(Expression.Block(
            Expression.Assign(Expression.Field(null, Heat.GetField("heatVisualTick", All)), Expression.Constant(int.MinValue)),
            Expression.Call(Heat.GetMethod("UpdateHeatVisualField", All)))).Compile();
        typeof(HeatBandDrawCycleRuntimeTests).GetMethod("Initialize", All).Invoke(null, new object[] { false });
        drawFingerprint = typeof(HeatBandDrawCycleRuntimeTests).GetMethod("Fingerprint", All).CreateDelegate<Func<bool, string>>();
        FieldInfo sourceList = Heat.GetField("heatHazardFogSources", All);
        var sourceIndex = Expression.Parameter(typeof(int), "index");
        var sourceStrength = Expression.Parameter(typeof(float), "strength");
        var sourceValue = Expression.Variable(SourceType, "source");
        var sourceItem = Expression.Property(Expression.Field(null, sourceList), "Item", sourceIndex);
        writeStrength = Expression.Lambda<Action<int, float>>(Expression.Block(new[] { sourceValue },
            Expression.Assign(sourceValue, sourceItem),
            Expression.Assign(Expression.Field(sourceValue, "Strength"), sourceStrength),
            Expression.Assign(sourceItem, sourceValue), Expression.Empty()), sourceIndex, sourceStrength).Compile();
        Console.WriteLine("Compiled heat band replay fixture: " + Heat.Assembly.ManifestModule.ModuleVersionId);
        foreach (bool platforms in new[] { true, false }) CheckFixture(platforms);
        CheckExceptionsAndReset();
        foreach (bool platforms in new[] { true, false }) Benchmark(platforms);
        BenchmarkChangingStrengths(false);
        BenchmarkChangingStrengths(true);
        Console.WriteLine($"Completed {checks} exact band-replay, invalidation, draw and allocation checks.");
    }

    private static void Tick(int value)
    {
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        clock.SetValue(null, Convert.ChangeType(value, clock.FieldType));
    }

    private static void Start(bool platforms)
    {
        setup(platforms);
        for (int i = 0; i < 3; i++) rebuild();
        Check(State<bool>("heatBandReplayValid"), "ordinary fixture captures a bounded replay plan");
        Check(Map("heatBandCurrent").Count >= 8180, "fixture exercises admission near the node cap");
    }

    private static string CurrentNodes()
    {
        var text = new StringBuilder();
        foreach (DictionaryEntry entry in Map("heatBandCurrent"))
            text.Append(entry.Key).Append(':').Append(Read<int>(entry.Value, "SourceX")).Append(',')
                .Append(Read<int>(entry.Value, "SourceY")).Append(',')
                .Append(BitConverter.SingleToInt32Bits(Read<float>(entry.Value, "Strength"))).Append(';');
        return text.ToString();
    }

    private static void Compare(bool? expectedReplay, string label, bool compareDraw = true)
    {
        Map("heatBandCurrent").Clear();
        bool used = replay();
        if (expectedReplay.HasValue) Check(used == expectedReplay.Value, label + " selects the expected replay path");
        string replayNodes = used ? CurrentNodes() : null;
        finish();
        Check(State<bool>("heatBandReplayUsed") == used, label + " Finish agrees with the direct cache validity check");
        if (used) Check(CurrentNodes() == replayNodes, label + " direct replay materializes the same ordered nodes as Finish");
        string actual = fieldFingerprint();
        string draws = compareDraw ? drawFingerprint(false) : null;
        Tick(1000);
        clearReplay();
        finish();
        Check(!State<bool>("heatBandReplayUsed"), label + " reference forces a fresh admission build");
        Check(actual == fieldFingerprint(), label + " preserves all ordered fields, support zeros, strengths and owners");
        if (compareDraw) Check(draws == drawFingerprint(false), label + " preserves every prepared draw command");
        Tick(1000);
    }

    private static void ChangeStrength(int index, float strength)
    {
        object source = Sources[index];
        SourceType.GetField("Strength", All).SetValue(source, strength);
        Sources[index] = source;
    }

    private static void CheckFixture(bool platforms)
    {
        Start(platforms);
        Compare(true, "unchanged " + (platforms ? "platform" : "mixed") + " field");
        for (int i = 0; i < Sources.Count; i++) ChangeStrength(i, MathF.BitIncrement(Read<float>(Sources[i], "Strength")));
        Compare(true, "source strengths move one float within the admitted threshold bands");
        var originalSources = Sources.Cast<object>().ToArray();
        for (int i = 0; i < Sources.Count; i++) ChangeStrength(i, i % 2 == 0 ? 0.58f : 0.79f);
        Compare(null, "new source strengths can change strict maximum winners");
        for (int i = 0; i < Sources.Count; i++) ChangeStrength(i, 0.000001f);
        Compare(false, "crossing all contribution cutoffs invalidates the old admission plan");
        for (int i = 0; i < originalSources.Length; i++) Sources[i] = originalSources[i];
        Compare(false, "restoring visible contributions after an empty threshold band");
        for (int i = 0; i < Sources.Count / 2; i++)
        {
            object value = Sources[i]; Sources[i] = Sources[Sources.Count - 1 - i]; Sources[Sources.Count - 1 - i] = value;
        }
        Compare(false, "reversed source order cannot reuse old cap admission or tie ownership");
        object removed = Sources[Sources.Count - 1]; Sources.RemoveAt(Sources.Count - 1);
        Compare(false, "source removal invalidates the plan");
        Sources.Add(removed);
        Compare(false, "source addition invalidates the plan");
        int x = Read<int>(Sources[0], "X"), y = Read<int>(Sources[0], "Y");
        Tile tile = GameMain.tile[x, y];
        ushort oldType = tile.TileType; var oldSlope = tile.Slope; bool oldHalf = tile.IsHalfBlock;
        tile.TileType = TileID.Stone; tile.Slope = oldSlope == SlopeType.SlopeDownLeft ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
        tile.IsHalfBlock = false;
        Compare(false, "live slope geometry invalidates the source shape plan");
        tile.TileType = oldType; tile.Slope = oldSlope; tile.IsHalfBlock = oldHalf;
        Compare(false, "restored source geometry selects its original instructions");
        tile.IsActuated = true;
        Compare(false, "actuation is observed before replay");
        tile.IsActuated = false;
        Compare(false, "deactuation is observed before replay");
        // Adjacent platform sources share neighbors. Mixed sources are spaced,
        // so add one real hot neighbor before testing cooling in both layouts.
        int neighborX = x + 1, neighborY = y;
        Tile neighbor = GameMain.tile[neighborX, neighborY];
        neighbor.HasTile = true; neighbor.IsActuated = false; neighbor.TileType = TileID.Stone;
        neighbor.Slope = SlopeType.Solid; neighbor.IsHalfBlock = false;
        Map("heatedTiles")[(neighborX, neighborY)] = new TileHeatData(950, 1200, 0f, 64f) { Intensity = 0.9f };
        Compare(null, "new hot neighboring geometry is freshly classified");
        object neighborHeat = Map("heatedTiles")[(neighborX, neighborY)];
        Map("heatedTiles").Remove((neighborX, neighborY));
        Compare(false, "same-tick neighbor cooling invalidates old seam suppression");
        Map("heatedTiles")[(neighborX, neighborY)] = neighborHeat;
        Compare(false, "same-tick neighbor reheating restores seam suppression");
        GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.sectionManager = new WorldSections(2, 2);
        Compare(false, "unloaded multiplayer sections cannot reuse loaded neighbor profiles");
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.sectionManager = null;
        Compare(false, "section visibility restoration is freshly classified");
        clearReplay();
        Map("heatBandCurrent").Clear();
        Check(!replay(), "explicit replay invalidation cannot retain a plan");
        finish();
        Check(!replay(), "a nonempty current field is never replaced by replay");
    }

    private static void CheckExceptionsAndReset()
    {
        Start(false);
        foreach (float strength in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f })
        {
            ChangeStrength(0, strength);
            Compare(false, "exceptional strength " + strength + " keeps the legacy construction path");
        }
        ChangeStrength(0, 0.7f); Compare(false, "finite strength resumes after a legacy fallback");
        Compare(true, "finite replay becomes available after rebuilding");
        var sources = Sources.Cast<object>().ToArray();
        Sources.Clear(); Compare(false, "empty source lists cannot reuse old contributions");
        foreach (object source in sources) Sources.Add(source);
        Compare(false, "sources returning after empty input build a fresh plan");
        Heat.GetMethod("ClearHeatBandStampCache", All).Invoke(null, null);
        Heat.GetField("heatBandStampProgramCount", All).SetValue(null,
            Heat.GetField("MaximumHeatBandStampPrograms", All).GetRawConstantValue());
        clearReplay();
        Compare(false, "a full compiled-program budget keeps uncached stamp fallback correct");
        Check(!State<bool>("heatBandReplayValid"), "uncached profile fallback cannot certify a partial replay capture");
        Heat.GetMethod("ClearHeatBandStampCache", All).Invoke(null, null);
        Compare(false, "available profile budget allows a fresh complete capture");
        Compare(true, "replay resumes after the profile-budget fallback");
        Sources.Clear();
        foreach ((int x, int y) in new[] { (8, 8), (230, 230) })
        {
            object source = Activator.CreateInstance(SourceType);
            SourceType.GetField("X", All).SetValue(source, x);
            SourceType.GetField("Y", All).SetValue(source, y);
            SourceType.GetField("Strength", All).SetValue(source, 0.8f);
            Sources.Add(source);
            Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.IsActuated = false;
            tile.TileType = TileID.Stone; tile.IsHalfBlock = false; tile.Slope = SlopeType.Solid;
            Map("heatedTiles")[(x, y)] = new TileHeatData(950, 1200, 0f, 64f) { Intensity = 0.9f };
        }
        Compare(false, "widely scattered sources retain the sparse dictionary build");
        Check(!State<bool>("heatBandReplayValid"), "a non-dense build cannot leave a partial replay capture valid");
        Heat.GetMethod("ClearHeatHazardFog", All).Invoke(null, null);
        Check(!State<bool>("heatBandReplayValid") && !replay(), "world fog cleanup invalidates the plan and source records");
        Check(State<int>("heatBandReplaySourceCount") == 0 && State<int>("heatBandReplayNodeCount") == 0
            && State<int>("heatBandReplayContributionCount") == 0, "world clear drops all replay counts");
    }

    private static void Benchmark(bool platforms)
    {
        Start(platforms);
        string expected = fieldFingerprint();
        var cached = new List<double>(128); var rebuilt = new List<double>(128);
        long cachedBytes = 0, rebuiltBytes = 0;
        for (int round = 0; round < 4; round++)
        for (int order = 0; order < 2; order++)
        {
            bool useReplay = ((round + order) & 1) == 0;
            for (int i = 0; i < 12; i++) { if (!useReplay) clearReplay(); finish(); }
            for (int i = 0; i < 32; i++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                if (!useReplay) clearReplay();
                finish();
                long stop = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                (useReplay ? cached : rebuilt).Add((stop - start) * 1000d / Stopwatch.Frequency);
                if (useReplay) cachedBytes += allocated; else rebuiltBytes += allocated;
            }
            Check(State<bool>("heatBandReplayUsed") == useReplay, "benchmark selects " + (useReplay ? "replay" : "fresh construction"));
            Check(fieldFingerprint() == expected, "alternating benchmark paths preserve the identical full-field fingerprint");
        }
        Check(cachedBytes == 0 && rebuiltBytes == 0, "both warmed construction paths allocate zero bytes");
        Print(platforms, true, cached, cachedBytes); Print(platforms, false, rebuilt, rebuiltBytes);
    }

    private static void Print(bool platforms, bool useReplay, List<double> values, long bytes)
    {
        values.Sort();
        Console.WriteLine($"Band admission {(platforms ? "platforms" : "mixed")}, mode={(useReplay ? "replay" : "fresh")}: "
            + $"median={values[values.Count / 2]:F3} ms, p95={values[(int)(values.Count * 0.95)]:F3} ms, warmBytes={bytes / values.Count}, "
            + $"sources={Sources.Count}, nodes={Map("heatBandCurrent").Count}, contributions={State<int>("heatBandReplayContributionCount")}.");
    }

    private static void BenchmarkChangingStrengths(bool crossCutoffs)
    {
        Start(false);
        float[] original = Sources.Cast<object>().Select(source => Read<float>(source, "Strength")).ToArray();
        float[] nearby = original.Select(MathF.BitIncrement).ToArray();
        var cached = new List<double>(96); var rebuilt = new List<double>(96);
        long cachedBytes = 0, rebuiltBytes = 0;
        int cacheHits = 0, cacheMisses = 0;
        for (int round = 0; round < 4; round++)
        for (int order = 0; order < 2; order++)
        {
            bool useReplay = ((round + order) & 1) == 0;
            for (int pass = -8; pass < 24; pass++)
            {
                for (int i = 0; i < original.Length; i++)
                    writeStrength(i, (pass & 1) == 0 ? original[i] : nearby[i]);
                if (crossCutoffs) writeStrength(0, (pass & 1) == 0 ? 0.000001f : 0.9f);
                long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                if (!useReplay) clearReplay();
                finish();
                long stop = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                if (pass < 0) continue;
                (useReplay ? cached : rebuilt).Add((stop - start) * 1000d / Stopwatch.Frequency);
                if (useReplay)
                {
                    cachedBytes += allocated;
                    if (State<bool>("heatBandReplayUsed")) cacheHits++; else cacheMisses++;
                }
                else rebuiltBytes += allocated;
            }
            string actual = fieldFingerprint();
            clearReplay(); finish();
            Check(actual == fieldFingerprint(), "changing strengths preserve exact output against a forced fresh build");
        }
        Check(cachedBytes == 0 && rebuiltBytes == 0, "changing-strength replay and capture remain allocation free after warmup");
        if (!crossCutoffs) Check(cacheHits > 0, "varying strengths exercise the fast path, not just stationary input");
        else Check(cacheMisses > 0, "cutoff transitions exercise full fallback and recapture");
        foreach (bool enabled in new[] { true, false })
        {
            List<double> times = enabled ? cached : rebuilt; times.Sort();
            Console.WriteLine($"Band changing strengths, cutoffs={crossCutoffs}, mode={(enabled ? "replay" : "fresh")}: "
                + $"median={times[times.Count / 2]:F3} ms, p95={times[(int)(times.Count * 0.95)]:F3} ms, "
                + $"warmBytes={(enabled ? cachedBytes : rebuiltBytes) / times.Count}, cachedHits={cacheHits}, cachedMisses={cacheMisses}.");
        }
    }
}
