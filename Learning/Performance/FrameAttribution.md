# Automatic frame attribution, October 16, 2026

The 7:48:56 PM Central capture contained a 1120.336 ms wall frame with a linked 2.289 ms gameplay update, 0.121 ms Saria AI and no path search. Its old boundary was Main.OnPostDraw, before asset transfers and FNA presentation. That record establishes a large gap outside the gameplay update; it cannot retrospectively identify the missing work.

PerformanceFrameHooks now measures Main.Draw, Game.EndDraw, the outer Main.Update and broad draw sections. Frames close after EndDraw returns. Main.Draw includes OnPostDraw subscribers and subsequent asset transfers. A missing presentation detour falls back to Draw and marks incomplete coverage. No gameplay callbacks, arguments, return behavior, physics, paths or visual output are changed.

PerformanceFrameDiagnostics uses fixed game-thread accumulators. Each stored frame carries phase timings, allocation and GC deltas, focus/pause/menu state, optional Windows main-thread CPU time and at most one slow update entity and one slow drawing entity. The slow-entity threshold remains 4 ms. Existing history stays bounded to 600 frames, with up to 180 frames per capture. No entity dictionary or session-length cache is added.

PerformanceSpikeAnalysis reports the largest elapsed phase, three named contributors, evidence and a next check. Maximum frame and maximum update retain separate timestamps and vectors. GC occurrence is not called GC pause duration, presentation is not called measured GPU execution, and unmeasured gaps remain unexplained. The normal PERF panel shows the last finding and next check. Normal CSV categories and existing automatic/manual spike files carry the additional measurements.

Validation: offline restore, full staged dotnet build (0 errors, 116 existing warnings), and the profiler runtime harness. The final run passed 488 registry/export/instrumentation checks, 113 gameplay-boundary/entity/writer checks and 22 automatic-capture checks. Actual installed Terraria, FNA and asset-transfer detours attached and detached successfully without a graphics device. Synthetic tests covered draw/presentation/update/pacing gaps, frame association, exact peak separation, original entity identity, exceptions, focus/GC/allocation intervals, reset and disable/enable, fallback coverage and fixed history size.

The warmed frame-boundary benchmark measured approximately 1.5 to 2.5 microseconds per frame across runs, with zero managed allocations across 10,000 samples. This measures the new boundary probes, not the complete profiler or a rendered game. The full 180-frame fixture used approximately 159 KB against the writer's 256 KiB record limit. A new in-game capture is still needed to validate behavior under the user's real workload and determine the next actual spike's cause.

The first harness run exposed a stale locator test that assumed every enum entry after LocatorVisualUpdate belonged to that feature. Debug output showed the new FullDraw category being checked against an update history that the fixture never populated. The test range now ends at PsychicPelletUpdate, while the general registry test verifies the new categories independently. The new timing tests themselves passed on that run.

Build package: Performance/Temporary/Builds/FrameAttribution/Mods/SariaMod.tmod. Reload a build containing these changes before expecting schemaVersion 2 records. Disposable synthetic fixture recordings are removed after verification; the real lag captures remain relevant to this investigation.

## Live result and hook ownership correction

The 8:20:29.934 PM Central frame in performance-spikes-20261016-202005-343-SP-11464.jsonl (line 2) took 141.598 ms. Its gameplay update took 132.245 ms; the slowest entity was SariaMod/FlashBarrier at 131.0533 ms, about 93% of the wall frame. Saria AI took 0.058 ms and pathfinding took 0 ms. No collections were reported during the interval. This identifies the FlashBarrier projectile update as the expensive measured region; it does not isolate a specific internal sound, shimmer, collision or initialization call.

Live loading exposed a test coverage gap: raw MonoMod Hook instances were rejected by tModLoader's native-access guard. Presentation and asset-transfer detail were therefore unavailable, as explicitly reported in the schema 2 coverage note. The earlier standalone harness had not initialized MonoModHooks and missed this restriction.

The regression now initializes the real MonoModHooks guard and reproduced the same missing-coverage failure before the fix. The three custom hooks now use HookEndpointManager.Add/Remove, matching tModLoader's managed hook ownership. No native-access exemption is requested. The tests verify attachment with the guard active, actual EndDraw interception, removal and reload without duplicate frame records. A fresh Build + Reload is required to activate this correction in the running game.

The corrected staged build completed with 0 errors and 116 existing warnings. The guard-enabled harness passed 488 registry checks, 116 boundary/entity/writer checks and 22 automatic-capture checks (626 total). The new running-game coverage flag still needs confirmation after reloading this build.
