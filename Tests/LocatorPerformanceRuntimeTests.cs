using System;
using System.Linq;
using System.Text.Json;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PerformanceProfilerRuntimeTests
{
    private static void CheckLocatorRecording(Action begin, Action complete, Action frame)
    {
        Type diagnostics = typeof(LocatorVisualDiagnostics);
        var measure = Bind<Func<PerformanceCategory, PerformanceScope>>(diagnostics, "Measure");
        var draw = Bind<Func<PerformanceScope>>(diagnostics, "BeginDraw");
        var trail = Bind<Action<int, int>>(diagnostics, "RecordTrail");
        var shimmer = Bind<Action<bool>>(diagnostics, "RecordShimmer");
        var originalDust = Bind<Action<Dust>>(diagnostics, "RecordOriginalDust");
        var track = Bind<Action<Dust>>(diagnostics, "TrackShimmer");
        var isShimmer = Bind<Func<Dust, bool>>(diagnostics, "IsLocatorShimmer");
        var measureDust = Bind<Func<Dust, PerformanceScope>>(diagnostics, "MeasureShimmer");
        Projectile Make(ModProjectile mod)
        {
            var projectile = new Projectile { active = true, owner = 0 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
            return projectile;
        }
        var projectiles = GameMain.projectile;
        var dusts = GameMain.dust;
        var players = GameMain.player;
        try
        {
            GameMain.player = new Player[256];
            var player = new Player { active = true, whoAmI = 0 };
            var fairy = new SariaMod.FairyPlayer { StoredPower = 50 };
            typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
            typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy });
            typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
                .MakeGenericType(typeof(SariaMod.FairyPlayer)).GetProperty("Instance", All).SetValue(null, fairy);
            GameMain.player[0] = player;
            Reset();
            string[] timingNames = Get<string[]>(Profiler, "CategoryNames");
            Check(timingNames.Length == (int)PerformanceCategory.Count
                && Get<string[]>(Profiler, "CounterNames").Length == (int)PerformanceCounter.Count
                && timingNames[(int)PerformanceCategory.LocatorTrailBuild] == "Locator tail geometry"
                && timingNames[(int)PerformanceCategory.DrawProjectiles] == "Projectile drawing (inclusive)",
                "profiler labels align with every enum slot, including pellet geometry and projectile drawing");
            var dust = new Dust { active = true, dustIndex = 2, customData = new object() };
            track(dust);
            Check(isShimmer(dust), "locator shimmer tracking recognizes the spawned particle");
            dust.customData = new object();
            Check(!isShimmer(dust), "recycled dust slots are excluded from locator attribution");
            track(dust);
            dust.active = false;
            Check(!isShimmer(dust), "inactive locator dust does not inflate active counts");
            dust.active = true;
            GameMain.projectile = new[] { Make(new Locator()), Make(new Locator2()), Make(new LocatorLoop()),
                Make(new LocatorLoop()), new Projectile { active = true }, null,
                Make(new Psychic()), Make(new PsychicPelletGroup()), Make(new LocatorPellet()), Make(new Saria()),
                Make(new Saria()) };
            GameMain.projectile[3].active = false;
            new LocatorPelletVisualBudget().OnWorldLoad();
            GameMain.dust = new[] { dust, new Dust { active = true, dustIndex = 3, customData = new object() }, null };
            var ringDust = new Dust { active = true, dustIndex = 4, customData = new object() };
            Bind<Action<Dust>>(diagnostics, "TrackRingShimmer")(ringDust);
            GameMain.dust[2] = ringDust;
            frame(); begin();
            foreach (var category in Enum.GetValues<PerformanceCategory>().Where(c => c >= PerformanceCategory.LocatorVisualUpdate && c < PerformanceCategory.LocatorVisualDraw))
                using (measure(category)) Busy(0.1);
            using (measure(PerformanceCategory.LocatorRingUpdate)) Busy(0.1);
            using (measure(PerformanceCategory.PsychicBodyUpdate)) Busy(0.1);
            using (measure(PerformanceCategory.PsychicGroupUpdate)) Busy(0.1);
            using (measure(PerformanceCategory.PsychicPelletUpdate)) Busy(0.1);
            using (measureDust(dust)) Busy(0.1);
            complete();
            foreach (var category in Enum.GetValues<PerformanceCategory>().Where(c => c >= PerformanceCategory.LocatorVisualDraw && c < PerformanceCategory.LocatorRingUpdate))
                using (measure(category)) Busy(0.1);
            frame();
            foreach (var category in Enum.GetValues<PerformanceCategory>().Where(c => c >= PerformanceCategory.LocatorVisualUpdate && c <= PerformanceCategory.PsychicPelletUpdate))
            {
                bool render = category >= PerformanceCategory.LocatorVisualDraw && category < PerformanceCategory.LocatorRingUpdate;
                long[][] ticks = Get<long[][]>(Profiler, render ? "RenderCategoryTickHistory" : "UpdateCategoryTickHistory");
                Check(ticks[(int)category].Any(x => x > 0), category + " commits to the correct frame/update history with recording off");
            }
            frame(); begin();
            foreach (var category in Enum.GetValues<PerformanceCategory>().Where(c => c >= PerformanceCategory.LocatorPelletSeparation && c < PerformanceCategory.Count))
                using (measure(category)) Busy(0.02);
            var recordFieldSpawn = Bind<Action<int>>(typeof(LocatorPellet).Assembly.GetType("SariaMod.Diagnostics.LocatorPelletCombatDiagnostics", true), "RecordSpawn");
            complete(); frame();
            foreach (var category in Enum.GetValues<PerformanceCategory>().Where(c => c >= PerformanceCategory.LocatorPelletSeparation && c < PerformanceCategory.Count))
            {
                bool updateCategory = category is PerformanceCategory.LocatorPelletSeparation
                    or PerformanceCategory.LocatorPelletTargeting or PerformanceCategory.LocatorPelletFieldSearch
                    or PerformanceCategory.LocatorShapeSpawn or PerformanceCategory.LocatorShapeUpdate
                    or PerformanceCategory.LocatorOrbitUpdate or PerformanceCategory.PsychicGuidedDustUpdate
                    or PerformanceCategory.PsychicHitVisualUpdate or PerformanceCategory.LocatorPelletStartupSound
                    or PerformanceCategory.LocatorPelletDamage or PerformanceCategory.FieldPelletSpawn
                    or PerformanceCategory.PsychicReserveUpdate;
                Check(Get<long[][]>(Profiler, updateCategory ? "UpdateCategoryTickHistory" : "RenderCategoryTickHistory")[(int)category].Any(x => x > 0),
                    category + " records in its simulation/drawing domain with recording off");
            }
            var reason = Enum.Parse(Profiler.Assembly.GetType("SariaMod.Performance.PerformanceSlowdownReason"), "LongFrame");
            Call(Profiler, "StartHitchCapture", reason);
            object capture = Get<object>(Profiler, "_activeHitch");
            GameMain.projectile[0].active = false;
            dust.active = false;
            using var spike = JsonDocument.Parse((string)Call(Profiler, "BuildHitchJson", capture));
            var state = spike.RootElement.GetProperty("locatorAtTrigger");
            Check(spike.RootElement.GetProperty("loadedModuleId").GetString() == Profiler.Assembly.ManifestModule.ModuleVersionId.ToString(),
                "automatic captures identify the exact loaded code module");
            var compatibility = spike.RootElement.GetProperty("alphaCompatibility");
            Check(!compatibility.GetProperty("enabled").GetBoolean()
                && compatibility.GetProperty("status").GetString() == "Not loaded"
                && compatibility.TryGetProperty("targetModuleId", out _)
                && compatibility.TryGetProperty("fingerprint", out _),
                "automatic captures identify whether the optional alpha optimization is active and its exact target");
            var soundPlayback = spike.RootElement.GetProperty("pelletSoundPlayback");
            Check(!soundPlayback.GetProperty("enabled").GetBoolean()
                && soundPlayback.GetProperty("status").GetString() == "Not loaded"
                && soundPlayback.TryGetProperty("fingerprint", out _),
                "automatic captures identify the guarded startup sound traversal and its IL fingerprint");
            var vanillaAI = spike.RootElement.GetProperty("pelletVanillaAI");
            Check(!vanillaAI.GetProperty("enabled").GetBoolean()
                && vanillaAI.GetProperty("verifiedConditions").GetInt32() == 0
                && vanillaAI.TryGetProperty("targetModule", out _),
                "automatic captures identify the verified native zero-style AI optimization");
            var collision = spike.RootElement.GetProperty("pelletCollision");
            Check(collision.GetArrayLength() == 4 && collision.EnumerateArray().All(s =>
                !s.GetProperty("enabled").GetBoolean() && s.GetProperty("status").GetString() == "NotLoaded"),
                "automatic captures identify every guarded native collision optimization");
            var defaults = spike.RootElement.GetProperty("pelletDefaults");
            Check(!defaults.GetProperty("enabled").GetBoolean()
                && defaults.GetProperty("status").GetString() == "NotLoaded"
                && defaults.GetProperty("verifiedConditions").GetInt32() == 0,
                "automatic captures identify the native spawn initialization optimization");
            Check(state.GetProperty("Manual").GetInt32() == 1 && state.GetProperty("Saria").GetInt32() == 1
                && state.GetProperty("Loop").GetInt32() == 1 && state.GetProperty("LooseShimmers").GetInt32() == 1
                && state.GetProperty("RingShimmers").GetInt32() == 1,
                "automatic spikes freeze exact counts for all locator variants and only their live shimmers");
            Check(state.GetProperty("PsychicBodies").GetInt32() == 1 && state.GetProperty("PelletGroups").GetInt32() == 1
                && state.GetProperty("Pellets").GetInt32() == 1 && state.GetProperty("StoredPellets").GetInt32() == 50,
                "automatic spikes retain Psychic bodies, groups, pellets and count each owner's reserve once");
            Check(state.GetProperty("VisiblePellets").GetInt32() == 1,
                "automatic spikes freeze the visible pellet count used by the emission budget");
            var categories = spike.RootElement.GetProperty("maximumFrame").GetProperty("categories");
            Check(categories.GetProperty("LocatorTrailFlush").GetDouble() > 0
                && categories.GetProperty("LocatorRingDraw").GetDouble() > 0,
                "automatic spike exports retain locator render costs");
            string header = (string)Call(Writer, "BuildHeader");
            var snapshot = (PerformanceSnapshot)Call(Profiler, "BuildSnapshot", System.Diagnostics.Stopwatch.GetTimestamp());
            string sample = (string)Call(Writer, "BuildSampleLine", snapshot);
            Check(header.Contains("timing_LocatorTrailFlush_current_ms") && header.Contains("counter_LocatorLoopActive")
                && header.Contains("counter_LocatorRingShimmersActive") && header.Contains("timing_LocatorRingUpdate_current_ms")
                && header.Contains("timing_PsychicBodyUpdate_current_ms") && header.Contains("counter_PsychicStoredPellets")
                && header.Split(',').Length == sample.Split(',').Length,
                "normal CSV recordings include aligned locator timing and count columns");
            Check(header.Contains("timing_LocatorTrailVertices_current_ms") && header.Contains("counter_LocatorShapePointsActive")
                && header.Contains("counter_LocatorShapeSpritesSubmitted") && header.Contains("timing_LocatorOrbitSubmit_current_ms"),
                "pellet geometry, whole-shape points, sprite workload and orbit submissions reach CSV recordings");
            Check(header.Contains("counter_LocatorVisiblePellets") && header.Contains("counter_LocatorPelletLightningSuppressed")
                && header.Contains("counter_LocatorPelletTrianglesSuppressed") && header.Contains("timing_LocatorPelletStartupSound_current_ms"),
                "visible density, each shape budget and startup sound reach normal CSV recordings");
            Check(header.Contains("timing_PsychicReserveUpdate_current_ms") && header.Contains("timing_PsychicReserveDraw_current_ms")
                && header.Contains("timing_PsychicFieldDraw_current_ms")
                && header.Contains("counter_PsychicReserveActive") && header.Contains("counter_PsychicReserveBatches"),
                "barrier reserve simulation, rendering and visible workload reach normal CSV recordings");
            Type adapter = Profiler.Assembly.GetType("SariaMod.Performance.UI.PerformanceProfilerUiAdapter");
            var focusCategory = Bind<Func<PerformanceCategory, bool>>(adapter, "IsPsychicCategory");
            Check(focusCategory(PerformanceCategory.LocatorShapeUpdate) && focusCategory(PerformanceCategory.LocatorTrailVertices)
                && focusCategory(PerformanceCategory.DrawParticles) && !focusCategory(PerformanceCategory.SariaPathfinding),
                "Psychic view retains pellet work and shared particle context while filtering unrelated subsystems");
            Check(focusCategory(PerformanceCategory.PsychicReserveUpdate) && focusCategory(PerformanceCategory.PsychicReserveDraw)
                && focusCategory(PerformanceCategory.PsychicFieldDraw),
                "Psychic performance view includes both barrier reserve timing categories");

            Reset();
            using (draw()) { trail(10, 2); shimmer(true); shimmer(false); }
            originalDust(new Dust { active = true, type = 267 });
            originalDust(new Dust { active = false, type = 267 });
            var suppressed = Bind<Action<bool>>(diagnostics, "RecordPelletShapeSuppressed");
            suppressed(true); suppressed(false);
            recordFieldSpawn(0); recordFieldSpawn(GameMain.maxProjectiles);
            long[] totals = Get<long[]>(Profiler, "CounterIntervalTotals");
            Check(totals[(int)PerformanceCounter.LocatorDraws] == 1
                && totals[(int)PerformanceCounter.LocatorTrailVertices] == 180
                && totals[(int)PerformanceCounter.LocatorTrailPrimitives] == 288
                && totals[(int)PerformanceCounter.LocatorShimmersSpawned] == 1
                && totals[(int)PerformanceCounter.LocatorShimmersRejected] == 1
                && totals[(int)PerformanceCounter.LocatorOriginalDustSpawned] == 1
                && totals[(int)PerformanceCounter.LocatorOriginalDustRejected] == 1,
                "locator counters distinguish mesh workload and successful/rejected particle emissions");
            Check(totals[(int)PerformanceCounter.LocatorPelletLightningSuppressed] == 1
                && totals[(int)PerformanceCounter.LocatorPelletTrianglesSuppressed] == 1,
                "density suppression is measured separately for lightning and triangles");
            Check(totals[(int)PerformanceCounter.FieldPelletSpawnAttempts] == 2
                && totals[(int)PerformanceCounter.FieldPelletSentinelSpawns] == 1,
                "field spawning reports real slot attempts and saturated native sentinel attempts separately");
            foreach (var counter in Enum.GetValues<PerformanceCounter>().Where(c => c >= PerformanceCounter.LocatorManualActive && c < PerformanceCounter.Count))
                Check((bool)Call(Profiler, "IsEventCounter", counter) == (counter >= PerformanceCounter.LocatorDraws
                    && counter < PerformanceCounter.PsychicBodiesActive && counter != PerformanceCounter.LocatorRingShimmersActive
                    || counter >= PerformanceCounter.LocatorShapePointsUpdated && counter < PerformanceCounter.PsychicReserveActive
                        && counter != PerformanceCounter.LocatorVisiblePellets),
                    counter + " exports with the correct count/rate semantics");
            dust.active = true;
            for (int i = 0; i < 100; i++) { using var scope = draw(); using var particle = measureDust(dust); trail(100, 1); shimmer(true); }
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) { using var scope = draw(); using var particle = measureDust(dust); trail(100, 1); shimmer(true); }
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "10,000 warmed locator probes allocate zero managed bytes");
            Reset(); PerformanceProfiler.Enabled = false;
            using (draw()) { trail(100, 1); shimmer(true); }
            Check(Get<long[]>(Profiler, "CounterIntervalTotals").All(x => x == 0)
                && Get<long[]>(Profiler, "CurrentRenderCategoryTicks").All(x => x == 0),
                "disabled locator diagnostics leave timing and counters untouched");
            new LocatorVisualDiagnostics().OnWorldUnload();
            Check(!isShimmer(dust), "world unload clears locator particle ownership");
        }
        finally { GameMain.projectile = projectiles; GameMain.dust = dusts; GameMain.player = players; Reset(); }
    }
}
