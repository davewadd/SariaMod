# SariaMod performance tools

This folder owns the reusable profiler, live telemetry, hitch capture, dashboard, and chat controls. Small `PerformanceProfiler.Measure(...)` probes remain next to the gameplay code they measure, but the profiler implementation belongs here.

## In-game use

- Click the `PERF` button in the upper-right corner to open the dashboard.
- The right-edge `DEBUG ON` button identifies the retained StatLower GPU renderer.
- Left-clicking the DEBUG button has no action. Right-click it to open or close the packet inspector.
- Drag the dashboard by its header.
- `Reset` clears the rolling history.
- `Capture` records a focused sample, with a hard maximum of 600 seconds.
- `Start recording` and `Stop recording` control continuous one-second telemetry.
- `/sariaperf` exposes the same controls from chat. Use `/sariaperf status` for a short summary.

The profiler initializes its background writer when the mod loads, but recording is off until explicitly requested. Each performance file has its own byte cap, and known diagnostic files are retained only within the aggregate count, size, age, and recent-file protection limits in `PerformanceTelemetryWriter.cs`.

## StatLower GPU renderer and debug button

StatLower always uses the GPU pattern renderer and the cached Saria silhouette. The right-edge `DEBUG ON` button remains a developer control: left-click has no action because the old CPU comparison renderer has been removed; right-click opens or closes the existing packet inspector. No StatLower-specific telemetry is recorded by the profiler.

Cached molten contours are now part of the permanent base renderer. Adjacent coverage is resolved once per tile side, and the integer wave base for each molten edge coordinate and direction is memoized for the current draw. The original reveal calculation, run segmentation, draw arguments, submission order, and counters remain unchanged.

Queued diagnostic writing is also part of the permanent base. `SariaDebug` file lines are timestamped on the caller, queued in per-process FIFO order, and written with the shared-file append logic on a background thread. Normal unload drains the queue, while a hard process crash can still lose its unwritten tail. Chat output remains synchronous.

The base implementation also permanently uses cached Flame collision geometry, the optimized heated-tile renderer, and the mass-death visual budget. The retired alternatives have been removed. The first four hostile non-boss deaths in an update remain unrestricted. Bosses, boss parts, and friendly NPCs are always unrestricted. Later eligible deaths limit only vanilla dust and gore creation. Damage, death timing, loot code, callbacks, special NPC behavior, multiplayer logic, and SariaMod's own charred effects are not skipped or delayed.

If another StatLower renderer is added in the future, document its ownership and controls here. Do not add a packet index merely to synchronize this developer control. A multiplayer server-side comparison should use a separately reviewed server command or configuration.

## Reading the dashboard

- `Frame` is wall-clock time between completed `Main.OnPostDraw` callbacks. It includes updates, drawing, presentation or VSync waits, native work, operating-system scheduling, and other delays. It is not a CPU-only or GPU-only timer.
- `Update` wraps the complete `Terraria.Main.DoUpdate` call. The profiler begins immediately before Terraria updates and commits in `finally` immediately after every update-domain producer has returned.
- Whole-engine rows such as `All NPCs` and `All projectiles` identify the broad area of a slowdown.
- Focused rows such as `Texture readback`, `Projectile reflection scans`, and `Tile heat update` identify instrumented SariaMod work.
- Focused rows are contained inside broad phase rows, so do not add every row together as if they were separate costs.
- `Unattributed update` is full update time outside the measured engine phases.
- A high frame interval with a normal update can indicate rendering, GPU, operating-system, or other non-update work.
- Allocation and GC readings help identify periodic managed-memory stalls.

Every timing category has an explicit update or render owner. Update buckets commit only when `DoUpdate` returns. Render buckets commit and clear on every `Main.OnPostDraw` callback, including menu and paused frames, so draw work cannot accumulate until a later world update. `Performance UI` is intentionally render-owned even though part of its preparation runs from `UpdateUI`; it is developer-interface work rather than gameplay update work.

The first post-draw callback establishes the wall-frame clock and still clears and commits render buckets. An invalid wall interval is discarded without leaking its render work into the next frame. `Main.OnPostDraw` is the last boundary available to this mod, but another subscriber registered after the profiler could run outside that frame record. GPU execution and the final presentation can also finish after the callback.

Timers around `SpriteBatch.End` measure CPU submission time and any driver wait that occurs before the call returns. They do not directly measure GPU execution. Use a graphics trace such as PresentMon or Windows Performance Recorder when a wall-frame hitch remains after update work, render preparation, submissions, and `End` calls are accounted for.

## Output files

Files are written under the active tModLoader save folder in `SariaModLogs`:

- `performance-samples-<time>-<role>-<process>.csv` stores the opt-in session samples and is capped at 8 MiB.
- `performance-spikes-<time>-<role>-<process>.jsonl` stores automatic hitch captures with 120 frames of history and 60 following frames, and is capped at 16 MiB. Each frame owns an immutable category vector, the number and total time of updates completed since the previous frame, the latest linked update sequence, its age, and a freshness flag. Separate `maximumFrame` and `maximumUpdate` records identify the exact sequence, timestamp, and category vector for each peak. `categoryOrder` names the entries in each frame's compact `categoryMs` array.
- `hookshot-right-click-<time>-<role>-<process>.csv` stores the opt-in Hookshot diagnostic segments and is capped at 8 MiB.

The old `performance-live-*.csv` pattern is retained only for cleanup of historical files. New sessions use the session sample path for the live dashboard. Known diagnostic files are pruned to a maximum of 27 files and 128 MiB, with files newer than 15 minutes protected and files older than 7 days eligible for cleanup.

The role is `SP`, `MC`, or `SV`, so simultaneous clients and servers do not overwrite their session files.

## Adding a probe

Add a fixed enum entry in `PerformanceTypes.cs`, assign it exactly once in `CreateCategoryDomains`, then place a scope around the expensive operation:

```csharp
using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.ExampleWork);
```

Keep string formatting, dictionaries, LINQ, and file access out of measured hot paths. In large loops, accumulate counts locally and call `IncrementCounter` once after the loop. The profiler suppresses nested scopes of the same category so helper methods do not double-count their caller.

Frame hitch vectors aggregate every update completed since the preceding rendered frame. This keeps catch-up updates from disappearing behind only the last update. Update history and the hitch's `maximumUpdate` record still retain individual update duration and categories. A paused/menu frame with no completed update records `updateMs` as zero and leaves its update-domain category entries at zero instead of repeating stale work.

## Recommended live test

Run the normal tModLoader client without the Visual Studio debugger. Reproduce the stutter naturally while another process tails the current `performance-live-<role>-<process>.csv` shown in the dashboard. Use a Visual Studio CPU trace only if the dashboard shows that most of the delay remains outside the named SariaMod scopes.

Use `Reset` and `Capture` to repeat the same stress test with matching enemy count, zoom, attack duration, and camera position. The dashboard's `Frame` row is a wall-clock timing, not a direct GPU utilization reading.
