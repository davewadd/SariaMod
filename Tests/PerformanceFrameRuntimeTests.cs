using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class PerformanceProfilerRuntimeTests
{
    private static Type FrameHooks => Profiler.Assembly.GetType("SariaMod.Performance.PerformanceFrameHooks");
    private static Type FrameDiagnostics => Profiler.Assembly.GetType("SariaMod.Performance.PerformanceFrameDiagnostics");
    private static JsonElement FrameContext()
    {
        var samples = new PerformanceFrameSample[600];
        int count = PerformanceProfiler.CopyRecentFrames(samples);
        object context = typeof(PerformanceFrameSample).GetProperty("Diagnostics", All).GetValue(samples[count - 1]);
        return JsonSerializer.SerializeToElement(context, context.GetType(), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    private static JsonElement FrameCapture()
    {
        var reason = Enum.Parse(Profiler.Assembly.GetType("SariaMod.Performance.PerformanceSlowdownReason"), "LongFrame");
        Call(Profiler, "StartHitchCapture", reason);
        object capture = Get<object>(Profiler, "_activeHitch");
        using var json = JsonDocument.Parse((string)Call(Profiler, "BuildHitchJson", capture));
        return json.RootElement.Clone();
    }

    private static void CheckFrameAttribution(Action begin, Action complete, Action frame)
    {
        Reset();
        GameMain.gameMenu = false; GameMain.gamePaused = false;
        var game = (GameMain)FormatterServices.GetUninitializedObject(typeof(GameMain));
        typeof(Game).GetField("INTERNAL_isActive", All).SetValue(game, true);
        var draw = Bind<On.Terraria.Main.hook_Draw>(FrameHooks, "MeasureDraw");
        var engine = Bind<On.Terraria.Main.hook_Update>(FrameHooks, "MeasureEngineUpdate");
        var present = Bind<Action<Action<Game>, Game>>(FrameHooks, "MeasureEndDraw");
        Action<Game> noPresentation = _ => { };
        On.Terraria.Main.orig_Draw noDraw = (_, _) => { };
        var time = new GameTime();

        // Enforce the same hook ownership checks as actual mod loading.
        Call(typeof(Terraria.ModLoader.MonoModHooks), "Initialize");
        Check(!Get<System.Collections.IEnumerable>(typeof(Terraria.ModLoader.MonoModHooks), "NativeDetouringGranted")
            .Cast<Assembly>().Contains(Profiler.Assembly), "profiler hooks receive no native-access exemption in the loading test");
        // Install the actual detours, including the FNA EndDraw boundary. No graphics device is needed.
        Call(FrameHooks, "Load", new object[] { null });
        try
        {
            string coverage = (string)FrameHooks.GetProperty("CoverageNote", All).GetValue(null);
            Check(Get<bool>(FrameDiagnostics, "PresentationHook") && Get<bool>(FrameDiagnostics, "DrawHook") && coverage == "",
                "all installed-engine draw, asset-transfer and FNA presentation hooks attach successfully: " + coverage);
            typeof(Game).GetMethod("EndDraw", All).Invoke(game, null);
            typeof(Game).GetMethod("EndDraw", All).Invoke(game, null);
            Check(Get<int>(Profiler, "_frameHistoryCount") == 1,
                "actual FNA EndDraw detour closes one frame after its initial baseline");

            Reset(); present(noPresentation, game);
            engine((_, _) => { begin(); Busy(2); complete(); Busy(1); }, game, time);
            draw((_, _) => { using var scope = PerformanceProfiler.Measure(PerformanceCategory.DrawTerrain); Busy(3); }, game, time);
            Check(Get<int>(Profiler, "_frameHistoryCount") == 0, "drawing leaves the current frame open until presentation ends");
            present(_ => Busy(7), game);
            var context = FrameContext();
            Check(context.GetProperty("drawMs").GetDouble() >= 3 && context.GetProperty("presentationMs").GetDouble() >= 7
                && context.GetProperty("engineUpdateMs").GetDouble() >= 3 && context.GetProperty("completeInterval").GetBoolean(),
                "drawing, engine update and presentation timings land in the same completed frame");
            var capture = FrameCapture();
            var assessment = capture.GetProperty("assessment");
            Check(assessment.GetProperty("measuredPhase").GetString() == "Frame presentation"
                && assessment.GetProperty("nextCheck").GetString().Contains("not GPU execution")
                && assessment.GetProperty("completeCoverage").GetBoolean(),
                "presentation stalls point to presentation waits without claiming measured GPU execution");
            Check(capture.GetProperty("maximumFrame").GetProperty("categories").GetProperty("DrawTerrain").GetDouble() >= 3,
                "the peak frame retains its exact broad draw timings");
            Call(Profiler, "FinishHitchCapture");
            Check(PerformanceProfiler.LastSpikeSummary.StartsWith("Frame presentation:"), "completed captures publish a readable finding for the existing PERF panel");
            present(noPresentation, game);
            context = FrameContext();
            Check(context.GetProperty("drawMs").GetDouble() == 0 && context.GetProperty("engineUpdateMs").GetDouble() == 0,
                "the following frame never repeats previous draw or update work");

            Reset(); present(noPresentation, game);
            engine((_, _) => Busy(10), game, time);
            present(noPresentation, game);
            assessment = FrameCapture().GetProperty("assessment");
            Check(assessment.GetProperty("measuredPhase").GetString() == "Update loop outside gameplay"
                && Get<long>(Profiler, "_updateSequence") == 0, "frame-limiter polls are explained separately and never count as gameplay updates");

            Reset(); present(noPresentation, game);
            System.Threading.Thread.Sleep(30);
            present(noPresentation, game);
            Check(FrameCapture().GetProperty("assessment").GetProperty("measuredPhase").GetString() == "Outside measured frame work",
                "a pause outside instrumented calls remains explicitly unexplained");

            Reset(); present(noPresentation, game);
            var npc = new NPC { active = true, type = NPCID.BlueSlime };
            var updateNpc = Bind<On.Terraria.NPC.hook_UpdateNPC>(typeof(PerformanceEntityDiagnostics), "MeasureNpcUpdate");
            engine((_, _) => { begin(); updateNpc((entity, index) => Busy(5), npc, 7); complete(); }, game, time);
            present(noPresentation, game);
            context = FrameContext();
            Check(!PerformanceProfiler.IsCaptureEnabled && context.GetProperty("slowestEntityUpdate").GetProperty("content").GetString() == "Terraria/BlueSlime"
                && context.GetProperty("slowestEntityUpdate").GetProperty("slot").GetInt32() == 7,
                "ordinary automatic measurements identify a slow entity with continuous recording off");
            Check(FrameCapture().GetProperty("assessment").GetProperty("nextCheck").GetString().Contains("Terraria/BlueSlime"),
                "the suggested next check names the actual slow update entity");

            Reset(); present(noPresentation, game);
            var projectiles = GameMain.projectile;
            GameMain.projectile = new[] { new Projectile { active = true, type = ProjectileID.FireArrow, identity = 99, owner = 2 } };
            try
            {
                var drawProj = Bind<On.Terraria.Main.hook_DrawProj>(FrameHooks, "MeasureProjectileDraw");
                draw((_, _) => drawProj((_, index) => { Busy(6); GameMain.projectile[index].type = 0; }, game, 0), game, time);
                present(noPresentation, game);
                context = FrameContext();
                var slow = context.GetProperty("slowestEntityDraw");
                Check(slow.GetProperty("type").GetInt32() == ProjectileID.FireArrow && slow.GetProperty("identity").GetInt32() == 99
                    && slow.GetProperty("owner").GetInt32() == 2, "slow drawing preserves the original projectile identity across slot or type changes");
                Check(FrameCapture().GetProperty("assessment").GetProperty("measuredPhase").GetString() == "Drawing", "a slow draw is distinguished from a simulation stall");
                present(noPresentation, game);
                Check(FrameContext().GetProperty("slowestEntityDraw").GetProperty("milliseconds").GetDouble() == 0,
                    "slow entity references are cleared each frame instead of accumulating");
            }
            finally { GameMain.projectile = projectiles; }

            Reset(); present(noPresentation, game);
            var expected = new InvalidOperationException("synthetic presentation failure");
            int calls = 0;
            try { present(_ => { calls++; throw expected; }, game); }
            catch (InvalidOperationException error) when (ReferenceEquals(error, expected)) { }
            Check(calls == 1 && Get<int[]>(Profiler, "CurrentCategoryDepth").All(value => value == 0)
                && Get<int>(Profiler, "_frameHistoryCount") == 1, "presentation failures propagate unchanged, call once and unwind timing scopes");
            try { draw((_, _) => { calls++; throw expected; }, game, time); }
            catch (InvalidOperationException error) when (ReferenceEquals(error, expected)) { }
            Check(calls == 2 && Get<int>(FrameHooks, "drawDepth") == 0 && Get<int[]>(Profiler, "CurrentCategoryDepth").All(value => value == 0),
                "draw failures propagate unchanged and restore nesting state");

            Reset(); present(noPresentation, game);
            byte[] allocation = new byte[8192]; GC.KeepAlive(allocation); GC.Collect(0);
            typeof(Game).GetField("INTERNAL_isActive", All).SetValue(game, false);
            present(noPresentation, game);
            context = FrameContext();
            Check(context.GetProperty("mainThreadAllocatedBytes").GetInt64() >= 8192 && context.GetProperty("gc0").GetInt32() >= 1
                && context.GetProperty("focusChanged").GetBoolean(), "allocation, GC and focus changes are attached to their actual frame interval");
            Check(FrameCapture().GetProperty("assessment").GetProperty("evidence").GetString().Contains("GC is not established as the cause"),
                "a collection is reported as context rather than an invented GC pause duration");
            typeof(Game).GetField("INTERNAL_isActive", All).SetValue(game, true);

            Reset(); present(noPresentation, game);
            draw((_, _) => { Busy(2); PerformanceProfiler.Reset(); }, game, time);
            present(noPresentation, game); present(noPresentation, game);
            Check(FrameContext().GetProperty("drawMs").GetDouble() == 0 && Get<int>(FrameHooks, "drawDepth") == 0,
                "Reset during drawing discards timings from the previous measurement epoch");
            PerformanceProfiler.Enabled = false;
            int disabled = 0;
            draw((_, _) => disabled++, game, time); present(_ => disabled++, game);
            engine((_, _) => disabled++, game, time);
            Check(disabled == 3, "disabled diagnostics preserve draw, presentation and engine callbacks exactly once");
            PerformanceProfiler.Enabled = true;
            present(noPresentation, game);
            Check(Get<int>(Profiler, "_frameHistoryCount") == 0, "reenabling the profiler establishes a new clock instead of recording time spent disabled as a hitch");

            Reset(); present(noPresentation, game);
            engine((_, _) => { begin(); using (PerformanceProfiler.Measure(PerformanceCategory.SariaPathfinding)) Busy(5); complete(); }, game, time);
            present(noPresentation, game);
            present(_ => Busy(15), game);
            capture = FrameCapture();
            Check(capture.GetProperty("maximumFrame").GetProperty("updateMs").GetDouble() == 0
                && capture.GetProperty("assessment").GetProperty("peakUpdateMs").GetDouble() >= 5
                && capture.GetProperty("assessment").GetProperty("frameContributors").EnumerateArray().All(row => row.GetProperty("category").GetString() != "SariaPathfinding"),
                "a different frame's peak pathfinding update is never blamed for the presentation spike");

            Reset(); present(noPresentation, game);
            for (int i = 0; i < 1000; i++) { draw(noDraw, game, time); present(noPresentation, game); }
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long benchmarkStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < 10000; i++) { draw(noDraw, game, time); present(noPresentation, game); }
            double benchmarkMs = (Stopwatch.GetTimestamp() - benchmarkStart) * 1000d / Stopwatch.Frequency;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Check(bytes == 0, "10,000 warmed frame boundary samples allocate zero managed bytes");
            Check(Get<int>(Profiler, "_frameHistoryCount") == 600, "frame context history remains capped at 600 samples");
            Console.WriteLine($"Frame boundary benchmark: {benchmarkMs / 10:0.###} microseconds per frame, {bytes} allocated bytes.");

            // Exercise the largest ordinary capture window against the actual writer cap.
            // Use all category columns and nonzero frame context, not an empty synthetic row.
            Reset(); present(noPresentation, game);
            for (int i = 0; i < 120; i++)
            {
                begin();
                foreach (var category in Enum.GetValues<PerformanceCategory>().Where(c => c < PerformanceCategory.Count))
                    using (PerformanceProfiler.Measure(category)) { }
                complete();
                engine((_, _) => { }, game, time); draw(noDraw, game, time); present(noPresentation, game);
            }
            FrameCapture();
            object fullCapture = Get<object>(Profiler, "_activeHitch");
            for (int i = 0; i < 60; i++) { draw(noDraw, game, time); present(noPresentation, game); }
            string payload = (string)Call(Profiler, "BuildHitchJson", fullCapture);
            int payloadBytes = Encoding.UTF8.GetByteCount(payload + Environment.NewLine);
            int limit = (int)Writer.GetField("MaximumDiagnosticRecordBytes", All).GetRawConstantValue();
            Check(payloadBytes <= limit, $"full 180-frame capture fits the writer cap: {payloadBytes} / {limit} bytes");
            using (var fullJson = JsonDocument.Parse(payload))
                Check(fullJson.RootElement.GetProperty("frames").GetArrayLength() == 180, "the added context preserves all pre-spike and post-spike frames");

            Reset(); present(noPresentation, game);
            Set(FrameDiagnostics, "PresentationHook", false);
            draw(noDraw, game, time);
            Check(Get<int>(Profiler, "_frameHistoryCount") == 1 && !FrameCapture().GetProperty("assessment").GetProperty("completeCoverage").GetBoolean(),
                "missing presentation support falls back to Draw and clearly marks incomplete coverage");
            Set(FrameDiagnostics, "PresentationHook", true);
        }
        finally { Call(FrameHooks, "Unload"); Reset(); }
        Check(!Get<bool>(FrameDiagnostics, "PresentationHook") && Get<object>(FrameHooks, "endDrawMethod") == null,
            "unloading disposes presentation detours and clears coverage state");
        typeof(Game).GetMethod("EndDraw", All).Invoke(game, null);
        Check(Get<int>(Profiler, "_frameHistoryCount") == 0, "unloaded presentation endpoints no longer record frames");
        try
        {
            Call(FrameHooks, "Load", new object[] { null });
            typeof(Game).GetMethod("EndDraw", All).Invoke(game, null);
            typeof(Game).GetMethod("EndDraw", All).Invoke(game, null);
            Check(Get<bool>(FrameDiagnostics, "PresentationHook") && Get<int>(Profiler, "_frameHistoryCount") == 1,
                "reloading under tModLoader hook ownership attaches exactly one presentation endpoint");
        }
        finally { Call(FrameHooks, "Unload"); Reset(); }
    }
}
