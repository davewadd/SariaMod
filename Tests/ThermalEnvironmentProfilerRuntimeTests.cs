using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using SariaMod.TileGlow;

// No profiler Initialize, recording, GPU, world mutation, or background writer.
// Save and restore profiler/UI state so this can run with the existing harness.
internal static class ThermalEnvironmentProfilerRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Profiler = typeof(PerformanceProfiler);
    private static readonly Assembly ModAssembly = Profiler.Assembly;
    private static int checks;
    private static T Field<T>(string name) => (T)Profiler.GetField(name, All).GetValue(null);
    private static void Set(string name, object value) => Profiler.GetField(name, All).SetValue(null, value);
    private static object Call(string name, params object[] args) => Profiler.GetMethod(name, All).Invoke(null, args);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: thermal profiler: " + message);
        checks++;
    }

    public static void Run()
    {
        checks = 0;
        using var state = new StaticState(Profiler,
            ModAssembly.GetType("SariaMod.Performance.UI.PerformanceProfilerUiAdapter"));
        CheckRegistry();
        CheckScopes();
        CheckTileEffectRollups();
        CheckMoltenCacheCadence();
        CheckHeatRefreshInterval();
        CheckExportsAndUi();
        CheckCompiledInstrumentation();
        Console.WriteLine($"Completed {checks} thermal environment profiler registry, scope, export, UI and instrumentation checks (no GPU or recording).");
    }

    private static void CheckRegistry()
    {
        Check((int)PerformanceCategory.TileHeatScreenUpdate == 52
            && (int)PerformanceCategory.HeatVisualCache == 53,
            "new timing categories append after all prior telemetry indexes");
        Check((int)PerformanceCounter.HookshotLastCollisionResolver == 58
            && (int)PerformanceCounter.HeatVisualCells == 59,
            "new counters append after all prior telemetry indexes");
        string[] categoryNames = Field<string[]>("CategoryNames");
        string[] counterNames = Field<string[]>("CounterNames");
        Array domains = Field<Array>("CategoryDomains");
        Check(categoryNames.Length == (int)PerformanceCategory.Count
            && categoryNames.Distinct().Count() == categoryNames.Length,
            $"every category has a unique display name (names={categoryNames.Length}, categories={(int)PerformanceCategory.Count})");
        Check(counterNames.Length == (int)PerformanceCounter.Count
            && counterNames.Distinct().Count() == counterNames.Length,
            $"every counter has a unique display name (names={counterNames.Length}, counters={(int)PerformanceCounter.Count})");
        Check(domains.Length == categoryNames.Length && domains.Cast<object>().All(x => x.ToString() != "Unassigned"),
            "all old and new categories have exactly one update/render domain");
        var expectedUpdates = new HashSet<PerformanceCategory>
        {
            PerformanceCategory.HeatVisualCache, PerformanceCategory.HeatArtworkBuild,
            PerformanceCategory.HeatArtworkPersistence, PerformanceCategory.HeatHazardBandBuild,
            PerformanceCategory.FrostApply, PerformanceCategory.FrostUpdate,
            PerformanceCategory.FrostVisualCache, PerformanceCategory.FrostWallCache,
            PerformanceCategory.FrostMaterialCache, PerformanceCategory.FrostMistCache,
            PerformanceCategory.FrostLighting, PerformanceCategory.FrostParticles,
            PerformanceCategory.FrostBreath, PerformanceCategory.FrostScreenUpdate
        };
        for (int i = (int)PerformanceCategory.HeatVisualCache; i <= (int)PerformanceCategory.ThermalSpriteFlush; i++)
            Check(domains.GetValue(i).ToString() == (expectedUpdates.Contains((PerformanceCategory)i) ? "Update" : "Render"),
                "correct timing domain for " + (PerformanceCategory)i);
        var rates = new HashSet<PerformanceCounter>
        {
            PerformanceCounter.HeatBandDraws, PerformanceCounter.HeatTerrainDraws,
            PerformanceCounter.FrostGeometryChecks, PerformanceCounter.FrostMaterialDraws,
            PerformanceCounter.FrostMistDraws, PerformanceCounter.FrostNativeTints,
            PerformanceCounter.FrostParticleSpawns, PerformanceCounter.ThermalHeatCoats,
            PerformanceCounter.ThermalFrostCoats, PerformanceCounter.ThermalWallCoats,
            PerformanceCounter.ThermalCoatingFlushes, PerformanceCounter.ThermalCoatingCapSkips,
            PerformanceCounter.ThermalHeatCoatingRollovers, PerformanceCounter.ThermalFrostCoatingRollovers,
            PerformanceCounter.ThermalTileLookups,
            PerformanceCounter.TerrainTiles9Slice, PerformanceCounter.TerrainTiles4Slice,
            PerformanceCounter.PsychicObjectCoats, PerformanceCounter.PsychicWallCoats,
            PerformanceCounter.SariaPathSearches, PerformanceCounter.SariaPathFailures,
            PerformanceCounter.SariaPathExpandedNodes, PerformanceCounter.SariaPathNodeLimits,
            PerformanceCounter.SariaPathCacheHits,
            PerformanceCounter.LocatorDraws,
            PerformanceCounter.LocatorTrailVertices,
            PerformanceCounter.LocatorTrailPrimitives,
            PerformanceCounter.LocatorTrailFlushes,
            PerformanceCounter.LocatorTrianglesDrawn,
            PerformanceCounter.LocatorShimmersSpawned,
            PerformanceCounter.LocatorShimmersRejected,
            PerformanceCounter.LocatorOriginalDustSpawned,
            PerformanceCounter.LocatorOriginalDustRejected,
            PerformanceCounter.PsychicPelletsCreated,
            PerformanceCounter.PsychicPelletsReleased,
            PerformanceCounter.PsychicRegroups,
            PerformanceCounter.PsychicPelletsRecovered,
            PerformanceCounter.FieldPelletSpawnAttempts,
            PerformanceCounter.FieldPelletSentinelSpawns,
            PerformanceCounter.HookshotDashHits,
            PerformanceCounter.HookshotDashKills,
            PerformanceCounter.SwarmStrikes,
            PerformanceCounter.SwarmStrikesHeld
        };
        for (int i = (int)PerformanceCounter.LocatorShapePointsUpdated; i <= (int)PerformanceCounter.LocatorPelletTrianglesSuppressed; i++)
            rates.Add((PerformanceCounter)i);
        for (int i = (int)PerformanceCounter.HeatVisualCells; i < (int)PerformanceCounter.Count; i++)
            Check((bool)Call("IsEventCounter", (PerformanceCounter)i) == rates.Contains((PerformanceCounter)i),
                "rate/gauge classification for " + (PerformanceCounter)i
                    + ", expected rate=" + rates.Contains((PerformanceCounter)i)
                    + ", actual rate=" + Call("IsEventCounter", (PerformanceCounter)i));
    }

    private static void ClearTimingArrays()
    {
        foreach (string name in new[] { "CurrentUpdateCategoryTicks", "CurrentUpdateCategoryCalls",
            "CurrentRenderCategoryTicks", "CurrentRenderCategoryCalls", "CurrentCategoryDepth" })
        {
            Array array = Field<Array>(name);
            Array.Clear(array, 0, array.Length);
        }
    }

    private static void CheckScopes()
    {
        Set("_initialized", true);
        Set("_measurementEpochStartTimestamp", 0L);
        PerformanceProfiler.Enabled = true;
        ClearTimingArrays();
        Array domains = Field<Array>("CategoryDomains");
        int[] updateCalls = Field<int[]>("CurrentUpdateCategoryCalls");
        int[] renderCalls = Field<int[]>("CurrentRenderCategoryCalls");
        for (int i = (int)PerformanceCategory.HeatVisualCache; i < (int)PerformanceCategory.Count; i++)
        {
            using (PerformanceProfiler.Measure((PerformanceCategory)i)) { }
            bool update = domains.GetValue(i).ToString() == "Update";
            Check(updateCalls[i] == (update ? 1 : 0) && renderCalls[i] == (update ? 0 : 1),
                "scope records exactly once in its domain: " + (PerformanceCategory)i);
        }
        ClearTimingArrays();
        using (PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteFlush))
        using (PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteFlush)) { }
        Check(renderCalls[(int)PerformanceCategory.ThermalSpriteFlush] == 1
            && Field<int[]>("CurrentCategoryDepth")[(int)PerformanceCategory.ThermalSpriteFlush] == 0,
            "same-category nested shared flush is counted once");
        using (PerformanceProfiler.Measure(PerformanceCategory.FrostUpdate))
        using (PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache)) { }
        Check(updateCalls[(int)PerformanceCategory.FrostUpdate] == 1
            && updateCalls[(int)PerformanceCategory.FrostVisualCache] == 1,
            "explicitly inclusive parent preserves its distinct child breakdown");
        try
        {
            using var scope = PerformanceProfiler.Measure(PerformanceCategory.FrostApply);
            throw new InvalidOperationException("fixture");
        }
        catch (InvalidOperationException error) when (error.Message == "fixture") { }
        Check(updateCalls[(int)PerformanceCategory.FrostApply] == 1
            && Field<int[]>("CurrentCategoryDepth")[(int)PerformanceCategory.FrostApply] == 0,
            "exception unwinding closes the scope");
        PerformanceProfiler.Enabled = false;
        ClearTimingArrays();
        DisabledMeasurements(); // Warm the exact no-op path before allocation accounting.
        long before = GC.GetAllocatedBytesForCurrentThread();
        DisabledMeasurements();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(updateCalls.All(x => x == 0) && renderCalls.All(x => x == 0)
            && Field<int[]>("CurrentCategoryDepth").All(x => x == 0), "disabled scopes never touch accumulators or nesting depth");
        Check(allocated == 0, "disabled measurement loop allocates no managed memory");
        Set("_initialized", false);
        PerformanceProfiler.Enabled = true;
        Check(PerformanceProfiler.BeginTiming(PerformanceCategory.FrostApply) == 0L,
            "uninitialized headless callers do not start timing");
        Set("_initialized", true);
    }

    // The cached fire glow image (HeatMoltenTerrain.Cache.cs) refreshes on the
    // two frames between solid tile rebuilds, or at once when it cannot be reused.
    private static void CheckMoltenCacheCadence()
    {
        var due = typeof(TileHeatManager).GetMethod("MoltenCacheRefreshDue", All);
        bool Due(bool stale, ulong frame, ulong rebuild) => (bool)due.Invoke(null, new object[] { stale, frame, rebuild });
        Check(!Due(false, 100, 100) && Due(false, 101, 100) && !Due(false, 102, 100) && Due(false, 103, 100) && !Due(false, 104, 104),
            "the fire glow image refreshes on frame offsets 1 and 3 after a solid tile rebuild, never on the rebuild frame");
        Check(Due(true, 100, 100) && Due(true, 102, 100), "a stale fire glow image is redrawn at once");
    }

    // With DEBUG the heat display field refreshes every 8 ticks and the frame
    // blend spans those 8 ticks; without it both stay at 4.
    private static void CheckHeatRefreshInterval()
    {
        Type mode = ModAssembly.GetType("SariaMod.Diagnostics.PsychicPelletFastMode", true);
        bool saved = (bool)mode.GetProperty("Enabled", All).GetValue(null);
        var interval = typeof(TileHeatManager).GetProperty("HeatVisualRefreshInterval", All);
        var blend = typeof(TileHeatManager).GetProperty("HeatVisualBlend", All);
        var visualTick = typeof(TileHeatManager).GetField("heatVisualTick", All);
        object savedTick = visualTick.GetValue(null);
        var gameTick = typeof(Terraria.Main).GetField("_gameUpdateCount", All);
        object savedGameTick = gameTick.GetValue(null);
        try
        {
            visualTick.SetValue(null, 100); gameTick.SetValue(null, 104u);
            if (saved != true) mode.GetMethod("Toggle", All).Invoke(null, null);
            Check((int)interval.GetValue(null) == 8 && Math.Abs((float)blend.GetValue(null) - 0.5f) < 0.0001f,
                "DEBUG rebuilds the heat display field every 8 ticks and blends across them");
            mode.GetMethod("Toggle", All).Invoke(null, null);
            Check((int)interval.GetValue(null) == 4 && (float)blend.GetValue(null) == 1f,
                "without DEBUG the heat display field keeps its 4 tick refresh and blend");
        }
        finally
        {
            if ((bool)mode.GetProperty("Enabled", All).GetValue(null) != saved) mode.GetMethod("Toggle", All).Invoke(null, null);
            visualTick.SetValue(null, savedTick); gameTick.SetValue(null, savedGameTick);
        }
    }

    // The per effect totals (Performance/Calls/TileEffectRollups.cs) are sums
    // of top-level categories in their own domain, filled at commit time.
    private static void CheckTileEffectRollups()
    {
        Type rollups = ModAssembly.GetType("SariaMod.Performance.TileEffectRollups", true);
        Array domains = Field<Array>("CategoryDomains");
        var totals = new[]
        {
            PerformanceCategory.FireTileUpdate, PerformanceCategory.FireTileDraw, PerformanceCategory.IceTileUpdate,
            PerformanceCategory.IceTileDraw, PerformanceCategory.PsychicTileUpdateTotal, PerformanceCategory.PsychicTileDrawTotal,
        };
        var seen = new HashSet<PerformanceCategory>();
        foreach (PerformanceCategory total in totals)
        {
            var parts = (PerformanceCategory[])rollups.GetMethod("PartsOf", All).Invoke(null, new object[] { total });
            string domain = domains.GetValue((int)total).ToString();
            Check(parts.Length > 0 && parts.All(p => domains.GetValue((int)p).ToString() == domain) && parts.All(seen.Add),
                "tile effect total sums top-level categories of its own domain, each in one total only: " + total);
        }
        long[] ticks = new long[(int)PerformanceCategory.Count];
        int[] calls = new int[(int)PerformanceCategory.Count];
        ticks[(int)PerformanceCategory.TileHeatUpdate] = 5; calls[(int)PerformanceCategory.TileHeatUpdate] = 2;
        ticks[(int)PerformanceCategory.FrostUpdate] = 3; calls[(int)PerformanceCategory.FrostUpdate] = 1;
        ticks[(int)PerformanceCategory.FrostScreenUpdate] = 4; calls[(int)PerformanceCategory.FrostScreenUpdate] = 1;
        rollups.GetMethod("FillUpdate", All).Invoke(null, new object[] { ticks, calls });
        Check(ticks[(int)PerformanceCategory.FireTileUpdate] == 5 && calls[(int)PerformanceCategory.FireTileUpdate] == 1
            && ticks[(int)PerformanceCategory.IceTileUpdate] == 7 && calls[(int)PerformanceCategory.IceTileUpdate] == 1
            && ticks[(int)PerformanceCategory.PsychicTileUpdateTotal] == 0 && calls[(int)PerformanceCategory.PsychicTileUpdateTotal] == 0,
            "update totals add their parts and count one call per update in which a part ran");
        Array.Clear(ticks, 0, ticks.Length); Array.Clear(calls, 0, calls.Length);
        ticks[(int)PerformanceCategory.HeatTerrainDraw] = 6; calls[(int)PerformanceCategory.HeatTerrainDraw] = 1;
        ticks[(int)PerformanceCategory.HeatHazardBandDraw] = 2; calls[(int)PerformanceCategory.HeatHazardBandDraw] = 1;
        ticks[(int)PerformanceCategory.PsychicTileDraw] = 9; calls[(int)PerformanceCategory.PsychicTileDraw] = 3;
        rollups.GetMethod("FillRender", All).Invoke(null, new object[] { ticks, calls });
        Check(ticks[(int)PerformanceCategory.FireTileDraw] == 8 && ticks[(int)PerformanceCategory.IceTileDraw] == 0
            && ticks[(int)PerformanceCategory.PsychicTileDrawTotal] == 9 && calls[(int)PerformanceCategory.PsychicTileDrawTotal] == 1,
            "draw totals add their parts and count one call per frame in which a part ran");
    }

    private static void DisabledMeasurements()
    {
        for (int i = 0; i < 1024; i++)
            using (PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteCoating)) { }
    }

    private static void CheckExportsAndUi()
    {
        Set("_updateHistoryCount", 0); Set("_renderHistoryCount", 0); Set("_frameHistoryCount", 0);
        bool[] gauges = Field<bool[]>("CounterIsGauge");
        long[] rates = Field<long[]>("CounterRates");
        for (int i = (int)PerformanceCounter.HeatVisualCells; i < (int)PerformanceCounter.Count; i++)
        {
            bool isRate = (bool)Call("IsEventCounter", (PerformanceCounter)i);
            gauges[i] = !isRate;
            if (isRate) rates[i] = i;
            else PerformanceProfiler.SetCounter((PerformanceCounter)i, i);
        }
        var snapshot = (PerformanceSnapshot)Call("BuildSnapshot", Stopwatch.GetTimestamp());
        Check(snapshot.Categories.Count == (int)PerformanceCategory.Count
            && snapshot.Counters.Count == (int)PerformanceCounter.Count, "snapshots include every thermal measurement and counter");
        Type writer = ModAssembly.GetType("SariaMod.Performance.PerformanceTelemetryWriter");
        string[] header = ((string)writer.GetMethod("BuildHeader", All).Invoke(null, null)).Split(',');
        string[] sample = ((string)writer.GetMethod("BuildSampleLine", All).Invoke(null, new object[] { snapshot })).Split(',');
        Check(header.Length == sample.Length, "CSV header and sample retain matching column counts");
        for (int i = (int)PerformanceCounter.HeatVisualCells; i < (int)PerformanceCounter.Count; i++)
        {
            string name = "counter_" + (PerformanceCounter)i;
            int column = Array.IndexOf(header, name);
            Check(column >= 0 && sample[column] == i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "counter reaches export with correct value: " + (PerformanceCounter)i);
        }
        for (int i = (int)PerformanceCategory.HeatVisualCache; i < (int)PerformanceCategory.Count; i++)
            Check(header.Contains("timing_" + (PerformanceCategory)i + "_current_ms")
                && header.Contains("timing_" + (PerformanceCategory)i + "_max_ms"),
                "timing reaches CSV export: " + (PerformanceCategory)i);
        Type adapter = ModAssembly.GetType("SariaMod.Performance.UI.PerformanceProfilerUiAdapter");
        var order = (PerformanceCounter[])adapter.GetField("DisplayCounterOrder", All).GetValue(null);
        Check(order.Distinct().Count() == order.Length, "dashboard counter order contains no duplicate entries");
        Set("_latestSnapshot", snapshot);
        adapter.GetField("_lastSnapshotTimestamp", All).SetValue(null, 0L);
        adapter.GetMethod("Refresh", All).Invoke(null, new object[] { new GameTime() });
        object ui = adapter.GetProperty("Snapshot", All).GetValue(null);
        var uiCounters = ((IEnumerable)ui.GetType().GetProperty("Counters").GetValue(ui)).Cast<object>().ToArray();
        var uiTimings = ((IEnumerable)ui.GetType().GetProperty("SubsystemTimings").GetValue(ui)).Cast<object>().ToArray();
        var timingNames = uiTimings.Select(x => (string)x.GetType().GetProperty("Name").GetValue(x)).ToHashSet();
        for (int i = (int)PerformanceCategory.HeatVisualCache; i < (int)PerformanceCategory.Count; i++)
            Check(timingNames.Contains(snapshot.Categories[i].DisplayName), "timing reaches PERF adapter: " + (PerformanceCategory)i);
        // Counters that are recorded and exported to CSV (checked above) but have no row in the standard
        // dashboard list: camera replay data and entity tick for recordings, the Psychic tile counters
        // (shown only in the Psychic view), and later additions that were only wired to the recording.
        // Any other counter must be on the dashboard, so a new counter is not silently left off it.
        var exportOnly = new[]
        {
            PerformanceCounter.PsychicFieldZoomPermille, PerformanceCounter.PsychicFieldClockMilliseconds,
            PerformanceCounter.PsychicFieldCameraX, PerformanceCounter.PsychicFieldCameraY,
            PerformanceCounter.EntitySampleTick,
            PerformanceCounter.PsychicTileCandidates, PerformanceCounter.PsychicTileSamples, PerformanceCounter.PsychicTileQuads,
            PerformanceCounter.WaterSummonCores, PerformanceCounter.WaterSummonFields, PerformanceCounter.RovaCenters,
            PerformanceCounter.HookshotDashHits, PerformanceCounter.HookshotDashKills,
            PerformanceCounter.GpuGameUsage, PerformanceCounter.GpuTotalUsage, PerformanceCounter.GpuGameMemoryMegabytes,
            PerformanceCounter.SwarmPellets, PerformanceCounter.SwarmStrikes, PerformanceCounter.SwarmStrikesHeld,
        };
        for (int i = (int)PerformanceCounter.HeatVisualCells; i < (int)PerformanceCounter.Count; i++)
        {
            if (exportOnly.Contains((PerformanceCounter)i)) continue;
            string name = (string)adapter.GetMethod("GetCounterName", All).Invoke(null, new object[] { (PerformanceCounter)i });
            bool rate = snapshot.Counters[i].IsRate;
            Check(order.Contains((PerformanceCounter)i) && uiCounters.Any(x =>
                (string)x.GetType().GetProperty("Name").GetValue(x) == name + (rate ? "/s" : "")
                && (long)x.GetType().GetProperty("Value").GetValue(x) == i),
                "counter and rate suffix reach PERF adapter: " + (PerformanceCounter)i);
        }
    }

    private static void CheckCompiledInstrumentation()
    {
        // Direct call references verify actual executable wiring, not source comments.
        var entries = new (Type type, string method)[]
        {
            (typeof(TileHeatManager), "UpdateHeatVisualField"), (typeof(TileHeatManager), "BuildHeatArtworkField"),
            (typeof(TileHeatManager), "ExpireHeatArtworkHistory"), (typeof(TileHeatManager), "RestoreHeatArtworkHistory"),
            (typeof(IceObjectSpriteRenderer), "At"), (typeof(IceObjectSpriteRenderer), "WallAt"),
            (typeof(IceObjectSpriteRenderer), "Push"), (typeof(IceObjectSpriteRenderer), "WallTile"),
            (typeof(IceObjectSpriteRenderer), "Flush"), (typeof(IceObjectSpriteRenderer), "DrawPendingWalls"),
            (typeof(TileGlowManager), "ApplyGlowInRadius"), (typeof(TileGlowManager), "ApplyGlowToTile"),
            (typeof(TileGlowManager), "ApplyWallGlowInRadius"), (typeof(TileGlowManager), "PreUpdatePlayers"),
            (typeof(TileGlowManager), "UpdateGlowingTiles"), (typeof(TileGlowManager), "UpdateWallGlows"),
            (typeof(TileGlowManager), "CacheMaterialFrames"), (typeof(TileGlowManager), "CacheFogSources"),
            (typeof(TileGlowManager), "HasNearbyFrost"), (typeof(IceTileLighting), "DrawEffects"),
            (typeof(IceTileSpriteRenderer), "DrawFrostMaterial"), (typeof(IceTileSpriteRenderer), "DrawMist"),
            (typeof(IceTileSpriteRenderer), "PostUpdateEverything"), (typeof(IceTileSpriteRenderer), "DrawVignette"),
            (typeof(HeatEnvironmentRenderer), "PostDrawTiles"), (typeof(TileHeatManager), "DrawMoltenTerrainPass"),
            (typeof(TileHeatManager), "FinishHeatHazardFogSample"), (typeof(HeatHazardFogRenderer), "DrawHaze"),
            (typeof(HeatScreenVisuals), "DrawVignette")
        };
        MethodInfo inspect = typeof(IceFrostProducerRuntimeTests).GetMethod("References", All);
        foreach (var entry in entries)
        {
            MethodInfo method = entry.type.GetMethod(entry.method, All);
            object[] args = { method, 1024 * 1024 };
            var calls = (List<MethodBase>)inspect.Invoke(null, args);
            bool hasMeasure = calls.Any(x => x.DeclaringType == Profiler && x.Name == "Measure");
            bool hasScopeFinally = HasMeasuredScopeFinally(method, out string disposalDiagnostic);
            Check(hasMeasure && hasScopeFinally,
                "compiled scope and disposal present in " + entry.type.Name + "." + entry.method
                + $" (Measure={hasMeasure}, measuredScopeFinally={hasScopeFinally}; {disposalDiagnostic})");
        }
    }

    private static bool HasMeasuredScopeFinally(MethodInfo method, out string diagnostic)
    {
        MethodBody body = method.GetMethodBody();
        var instructions = ReadScopeInstructions(method);
        var measuredLocals = new List<(int local, int storeIndex)>();
        for (int i = 0; i < instructions.Count; i++)
        {
            var instruction = instructions[i];
            if (instruction.code != OpCodes.Call && instruction.code != OpCodes.Callvirt) continue;
            MethodBase target = method.Module.ResolveMethod(instruction.operand);
            if (target.DeclaringType != Profiler || target.Name != "Measure"
                || target is not MethodInfo factory || factory.ReturnType != typeof(PerformanceScope)) continue;
            int next = i + 1;
            while (next < instructions.Count && instructions[next].code == OpCodes.Nop) next++;
            if (next >= instructions.Count) continue;
            var store = instructions[next];
            int local = store.code == OpCodes.Stloc_0 ? 0 : store.code == OpCodes.Stloc_1 ? 1
                : store.code == OpCodes.Stloc_2 ? 2 : store.code == OpCodes.Stloc_3 ? 3
                : store.code == OpCodes.Stloc || store.code == OpCodes.Stloc_S ? store.operand : -1;
            if (local >= 0 && local < body.LocalVariables.Count
                && body.LocalVariables[local].LocalType == typeof(PerformanceScope))
                measuredLocals.Add((local, next));
        }

        int typedDisposals = 0, matchedFinallyDisposals = 0;
        for (int i = 2; i < instructions.Count; i++)
        {
            var call = instructions[i];
            var constraint = instructions[i - 1];
            var address = instructions[i - 2];
            if (call.code != OpCodes.Callvirt || constraint.code != OpCodes.Constrained
                || method.Module.ResolveType(constraint.operand) != typeof(PerformanceScope)
                || (address.code != OpCodes.Ldloca && address.code != OpCodes.Ldloca_S)) continue;
            MethodBase target = method.Module.ResolveMethod(call.operand);
            if (target.DeclaringType != typeof(IDisposable) || target.Name != nameof(IDisposable.Dispose)
                || target.GetParameters().Length != 0) continue;
            typedDisposals++;
            foreach (var measured in measuredLocals)
            {
                if (measured.local != address.operand) continue;
                foreach (ExceptionHandlingClause handler in body.ExceptionHandlingClauses)
                {
                    if (handler.Flags != ExceptionHandlingClauseOptions.Finally
                        || address.offset < handler.HandlerOffset
                        || call.offset >= handler.HandlerOffset + handler.HandlerLength
                        || instructions[measured.storeIndex].offset >= handler.TryOffset) continue;
                    // The measured value must initialize THIS using/finally, not
                    // an unrelated scope or an enumerator elsewhere in the method.
                    bool adjacentTry = true;
                    for (int j = measured.storeIndex + 1; j < instructions.Count
                        && instructions[j].offset < handler.TryOffset; j++)
                        adjacentTry &= instructions[j].code == OpCodes.Nop;
                    if (adjacentTry) matchedFinallyDisposals++;
                }
            }
        }
        diagnostic = $"measuredLocals={measuredLocals.Count}, typedScopeDisposals={typedDisposals}, "
            + $"matchingFinallyDisposals={matchedFinallyDisposals}";
        return matchedFinallyDisposals > 0;
    }

    private static List<(int offset, OpCode code, int operand)> ReadScopeInstructions(MethodInfo method)
    {
        // Retain constrained type operands, which the method-reference-only
        // reader intentionally skips. Resolve no production code or static state.
        var opcodes = (Dictionary<short, OpCode>)typeof(IceFrostProducerRuntimeTests)
            .GetField("Opcodes", All).GetValue(null);
        byte[] il = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
        var instructions = new List<(int offset, OpCode code, int operand)>();
        for (int offset = 0; offset < il.Length;)
        {
            int start = offset;
            short value = il[offset++];
            if (value == 0xfe)
            {
                if (offset >= il.Length) throw new InvalidOperationException("Truncated thermal profiler IL opcode.");
                value = unchecked((short)(0xfe00 | il[offset++]));
            }
            OpCode code = opcodes[value];
            int size = code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => -1,
                _ => 4
            };
            if (size == -1)
            {
                if (offset + 4 > il.Length) throw new InvalidOperationException("Truncated thermal profiler IL switch.");
                int cases = BitConverter.ToInt32(il, offset);
                if (cases < 0 || cases > (il.Length - offset - 4) / 4)
                    throw new InvalidOperationException("Invalid thermal profiler IL switch.");
                size = 4 + cases * 4;
            }
            if (offset + size > il.Length) throw new InvalidOperationException("Truncated thermal profiler IL operand.");
            int operand = size == 1 ? il[offset] : size == 2 ? BitConverter.ToUInt16(il, offset)
                : size >= 4 ? BitConverter.ToInt32(il, offset) : 0;
            instructions.Add((start, code, operand));
            offset += size;
        }
        return instructions;
    }

    private sealed class StaticState : IDisposable
    {
        private readonly List<(FieldInfo field, object value)> saved = new();
        internal StaticState(params Type[] types)
        {
            foreach (Type type in types)
            foreach (FieldInfo field in type.GetFields(All))
            {
                if (!field.IsStatic || field.IsLiteral) continue;
                object value = field.GetValue(null);
                if (value is Array array) saved.Add((field, CloneArray(array)));
                else if (!field.IsInitOnly) saved.Add((field, value));
            }
        }
        private static Array CloneArray(Array source)
        {
            Array clone = (Array)source.Clone();
            for (int i = 0; i < source.Length; i++)
                if (source.GetValue(i) is Array nested) clone.SetValue(CloneArray(nested), i);
            return clone;
        }
        private static void RestoreArray(Array saved, Array target)
        {
            for (int i = 0; i < saved.Length; i++)
                if (saved.GetValue(i) is Array nested && target.GetValue(i) is Array destination)
                    RestoreArray(nested, destination);
                else target.SetValue(saved.GetValue(i), i);
        }
        public void Dispose()
        {
            foreach (var entry in saved)
                if (entry.value is Array array) RestoreArray(array, (Array)entry.field.GetValue(null));
                else entry.field.SetValue(null, entry.value);
        }
    }
}
