using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PerformanceProfilerRuntimeTests
{
    private static void CheckFollowRecording(Action begin, Action complete, Action frame)
    {
        var saria = new Saria { Follow = true, Transform = 2 };
        var projectile = new Projectile { active = true, whoAmI = 4, identity = 19, owner = 0,
            position = new Vector2(400, 500), velocity = new Vector2(2, 0) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, saria);
        var path = (List<Vector2>)typeof(Saria).GetField("_followPath", All).GetValue(saria);
        path.Add(new Vector2(420, 500));
        path.Add(new Vector2(440, 500));
        var originalProjectiles = GameMain.projectile;
        GameMain.projectile = new[] { projectile, new Projectile { active = false }, null };
        var diagnostics = Profiler.Assembly.GetType("SariaMod.Performance.SariaFollowPerformanceDiagnostics");
        var search = Bind<Func<PerformanceScope>>(diagnostics, "BeginPathSearch");
        var result = Bind<Func<List<Vector2>, int, bool, List<Vector2>>>(diagnostics, "PathResult");
        var reuse = Bind<Action>(diagnostics, "ReusedFailedPath");
        var projectileUpdate = Bind<On.Terraria.Projectile.hook_Update>(typeof(PerformanceEntityDiagnostics), "MeasureProjectileUpdate");
        try
        {
            Reset();
            frame();
            begin();
            using (PerformanceProfiler.Measure(PerformanceCategory.SariaAI))
            using (PerformanceProfiler.Measure(PerformanceCategory.SariaFollowTrail))
            using (PerformanceProfiler.Measure(PerformanceCategory.SariaFollowRoute))
            using (search())
            {
                Busy(1);
                Check(ReferenceEquals(result(path, 42, false), path), "path diagnostics retain the exact route object");
            }
            using (search()) Check(result(null, 32001, true) == null, "failed path diagnostics preserve null results");
            using (PerformanceProfiler.Measure(PerformanceCategory.SariaFollowValidation)) { reuse(); Busy(1); }
            complete();
            frame();
            long[] totals = Get<long[]>(Profiler, "CounterIntervalTotals");
            Check(totals[(int)PerformanceCounter.SariaPathSearches] == 2
                && totals[(int)PerformanceCounter.SariaPathFailures] == 1
                && totals[(int)PerformanceCounter.SariaPathExpandedNodes] == 32043
                && totals[(int)PerformanceCounter.SariaPathNodeLimits] == 1
                && totals[(int)PerformanceCounter.SariaPathCacheHits] == 1,
                "search, failure, visited-node and budget counters distinguish repeated failed searches");
            foreach (var counter in new[] { PerformanceCounter.SariaPathSearches, PerformanceCounter.SariaPathFailures,
                PerformanceCounter.SariaPathExpandedNodes, PerformanceCounter.SariaPathNodeLimits, PerformanceCounter.SariaPathCacheHits })
                Check((bool)Call(Profiler, "IsEventCounter", counter), counter + " is exported as a per-second rate");

            var reason = Enum.Parse(Profiler.Assembly.GetType("SariaMod.Performance.PerformanceSlowdownReason"), "LongFrame");
            Call(Profiler, "StartHitchCapture", reason);
            object capture = Get<object>(Profiler, "_activeHitch");
            projectile.position.X = 999;
            path.Clear();
            using var spike = JsonDocument.Parse((string)Call(Profiler, "BuildHitchJson", capture));
            var root = spike.RootElement;
            var entry = root.GetProperty("followAtTrigger").EnumerateArray().Single();
            Check(!PerformanceProfiler.IsCaptureEnabled && entry.GetProperty("Identity").GetInt32() == 19
                && entry.GetProperty("State").GetProperty("X").GetSingle() == 400
                && entry.GetProperty("State").GetProperty("PathNodes").GetInt32() == 2,
                "automatic captures freeze Saria identity and route state without enabling manual recording");
            var categories = root.GetProperty("maximumUpdate").GetProperty("categories");
            Check(categories.GetProperty("SariaPathfinding").GetDouble() >= 1
                && categories.GetProperty("SariaFollowTrail").GetDouble() >= 1
                && categories.GetProperty("SariaFollowValidation").GetDouble() >= 1
                && categories.GetProperty("SariaAI").GetDouble() >= 1,
                "automatic spike peak retains follow and path timings while recording is off");

            Reset(true);
            projectile.position.X = 400;
            begin();
            projectileUpdate((Projectile entity, int index) =>
            {
                using var scope = PerformanceProfiler.Measure(PerformanceCategory.SariaFollowSteering);
                entity.position.X = 440;
                path.Add(new Vector2(500, 500));
                Busy(5);
            }, projectile, 4);
            complete();
            object record = EntityRecords().Single();
            projectile.position.X = 900;
            path.Clear();
            using var slow = JsonDocument.Parse(SerializeEntity(record));
            var start = slow.RootElement.GetProperty("followStart");
            var end = slow.RootElement.GetProperty("followEnd");
            Check(start.GetProperty("X").GetSingle() == 400 && start.GetProperty("PathNodes").GetInt32() == 0
                && end.GetProperty("X").GetSingle() == 440 && end.GetProperty("PathNodes").GetInt32() == 1
                && end.GetProperty("Follow").GetBoolean(),
                "normal slow-entity recording preserves distinct before/after follow states for the background writer");

            Reset();
            for (int i = 0; i < 100; i++) { using var scope = search(); result(null, 1, false); }
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) { using var scope = search(); result(null, 1, false); }
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
                "10,000 warmed follow search measurements allocate zero managed bytes");
        }
        finally
        {
            GameMain.projectile = originalProjectiles;
            Reset();
        }
    }
}
