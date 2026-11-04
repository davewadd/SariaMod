# SariaMod performance tools

This folder owns all project diagnostics, including the reusable profiler, live telemetry, hitch capture, dashboard, and chat controls. Diagnostic helpers, logging, and diagnostic notes in code belong in `Calls/`. Prefer self-contained diagnostic hooks; only minimal calls such as `PerformanceProfiler.Measure(...)` remain at the gameplay points being measured.

## Source, records, and optional tools

The C# files here run inside the mod. Several services are called by gameplay code, so deleting this folder would break the build. `MassDeathVisualBudgetSystem.cs` also provides an active effect-budget optimization. `Calls/IceGoreTrace.cs` and `Calls/IceWaterBallStuckDiagnostics.cs` have required callers; their removal also requires cleaning up those calls. `Calls/` also contains `SariaDebug.cs`, `HookshotCollisionDiagnostics.cs`, `HookshotRightClickCapture.cs`, and `PerformanceEntityDiagnostics.cs`. These moves preserve existing namespaces and behavior.

`Temporary/ToRemoveFrozenChilledPerformance.cs` is the self-contained, temporary chilled/frozen comparison instrument. It remains compiled and active only during an enabled performance capture. It can be removed and the mod rebuilt without removing the chilled or frozen effects; the regression harness that explicitly tests this instrument would then also need updating. Its output is `SariaModLogs/frozen-chilled-to-remove-<process>.csv` under the active tModLoader save folder.

`Temporary/Logs/` contains disposable diagnostic records. Retained text logs, including `client-crashlog.txt` and `fake-messagebox.txt`, are archived in `Learning/Performance/ArchivedLogs/`; retained text inspection reports are in `Learning/Performance/Research/`. All new disposable project files belong under `Temporary/`: recordings in `Logs/`, audit results in `Reports/`, staged builds/backups in `Builds/`, and screenshot captures in `LiveCapture/`. These four output subfolders are excluded from Git, C# compilation, and the mod package; the temporary C# instrument above is not excluded. The performance recorder writes directly into this checkout's `Performance/Temporary/Logs/` when its verified source directory exists. Other existing runtime log writers retain their save-folder paths. Place any diagnostic copies brought into this project in `Temporary/Logs/`.

Failure ledgers, troubleshooting lessons, and work logs belong in [`Learning/Performance/`](../Learning/Performance/), not alongside the runtime profiler. Historical logs may mention old file locations; the current layout is documented here. The current usage guide and live-capture runbook remain here.

[`Tests/`](../Tests/) holds separately run regression programs. Those files are excluded from the mod and do not consume gameplay time. [`Tools/Assets/`](../Tools/Assets/) holds manual asset build utilities, also excluded from the mod package. Its `BuildIceObjectFrost.ps1` compiles the existing frost shader; it is not a gameplay test. The Testing Staff, Derpy Rod, Feeling Rod, dialogue editor, and `TestItemRecipes.cs` are instead active in-game tools. Removing them requires a separate caller/recipe/UI review.

The temporary Link Cable toggle, input, movement, jump, camera, interaction, and ring trace calls have been removed. The spawn-hook startup chat notice and unused packet-to-chat helpers have also been removed. These changes do not disable the profiler, packet inspector, spawn-accounting panel, or the separate frozen/gore and terrain diagnostics.

## In-game use

- Click the `PERF` button in the upper-right corner to open the dashboard.
- The right-edge `DEBUG ON`/`DEBUG OFF` button is the developer A/B switch. Left-click flips `Calls/PsychicPelletFastMode.cs` (currently the heated tile rework; everything it covered before 2026-11-04 is permanent). Right-click opens or closes the packet inspector.
- Recordings show the switch state: the samples CSV has a `counter_PsychicDebugMode` column (1 ON, 0 OFF), every frame in a spike capture has `"debug":"ON"` or `"OFF"`, each capture also has `debugAtWrite`, and the dashboard lists `DEBUG mode (1 ON, 0 OFF)`.
- Drag the dashboard by its header.
- `Reset` clears the rolling history.
- `Capture` records a focused sample, with a hard maximum of 600 seconds.
- `Start recording` and `Stop recording` control continuous one-second telemetry.
- `/sariaperf` exposes the same controls from chat. Use `/sariaperf status` for a short summary.

Automatic slowdown capture is on by default after a 15-second grace period starting at the first world frame. No recording button is needed. It captures a wall frame of at least 20 ms, an update over 17.24 ms, or a rolling 60-frame average below 58 FPS or UPS. These measurements cover the engine and other mods as well as SariaMod. Normal timing jitter is tolerated; menus do not start automatic events, and pausing does not count as low UPS. Manual recording can still capture startup deliberately.

Continuous CSV samples and detailed entity traces remain opt-in. Automatic spike captures include frame/update history, exact peak timings, trigger reasons, and the most recent performance context (entity counters, allocation rate and GC counts, with its own timestamp). Each spike file rolls over at 16 MiB so later events keep recording. Known diagnostic files use the aggregate count, size, age, and recent-file protection limits in `PerformanceTelemetryWriter.cs`.

Follow diagnostics use these same recordings and controls. Saria's companion AI, trail selection, route planning, shared A* search, waypoint steering, recovery, water movement and remote simulation have separate timing rows even when manual recording is off. Automatic spike files include these rows in their frame history and exact peak records. `followAtTrigger` records each active Saria's identity, owner, mode flags, position, velocity, trail/marker, path index and length, repath timer, teleport windup and wall state at the trigger time. This is trigger context, not a reconstructed state for an earlier or later peak.

The regular one-second samples and spike context also include the number of following Sarias, trail dots, route nodes and pending path teleports, plus path searches, failures, visited nodes, node-limit exits and unchanged failed paths reused per second. `Saria follow route validation` measures route clearance and saved-failure checks separately from full A* searches. These totals cover all Sarias; the shared path-search totals also include other callers of SariaPathfinder. Nested timings are inclusive: a path search can appear inside route planning, trail selection and companion AI, so do not add them together.

Follow keeps a usable route until its destination or swimming preference changes, the route finishes, or a solid tile obstructs its remaining clearance. Wall sensor flags alone do not restart A*. Failed searches retain their inputs and exact observed tile/liquid state, so unchanged retries use the previous result. Building, breaking, actuation and liquid changes in that area invalidate it. Moving water bodies bypass this reuse, and oversized terrain snapshots are not retained. Dot selection, distance allowances, movement and teleport timing keep their existing rules. See [the follow optimization checks](../Learning/Performance/SariaFollowOptimization.md) for isolated measurements and the wall-building regression test.

For a follow report, use the existing `Start recording` button, reproduce the stutter, then `Stop recording`. `Capture 10s` also works. Slow Saria entity rows add immutable `followStart` and `followEnd` snapshots around the measured update, alongside its allocation and GC data. Automatic slowdown capture still works with recording off, after the normal startup grace period. Report the approximate time, Saria's form, follow mode and obstacle or movement involved so the saved interval can be located. Rebuild and reload the mod before the first run with these probes.

## Locator visuals

Use `/sariaperf psychic` or the dashboard's `Psychic` button for the pellet
view. `Next counts` pages through all live counts and workload rates;
`Next rows` pages through the timings. `/sariaperf all` returns to the full
dashboard. Changing the view does not restrict what the recorder saves.

Pellet probes include ordinary and psychic AI, separation/target/field
searches, tail curve sampling, tail vertices and alpha hooks, head strokes,
flight/orbit batch assembly, actual submissions, batch flush/restoration and
lighting. Grouped lightning/triangles report both engine dust slots and their
active point counts, plus point updates, lights and submitted sprites per
second. Guided triangles, orbit visuals, psychic sprite submissions and hit
effects have their own timings. Point counters are aggregated per shape;
there is no timestamp or log message for every point or vertex.

All emitters of the shared Locator lightning and triangle dusts use the
single-slot carrier, including smaller pellets and guided psychic intake/fling
triangles. Guidance keeps each triangle in that carrier through its release
fade. Orbit triangles already use zero dust slots in their own depth renderer.

Pellet lightning and trail triangles retain their original emission rate through
100 visible pellets. Above that, each emitter shares a smooth allowance of
100 divided by the visible pellet count. At 999 visible pellets this admits
about one in ten opportunities for each shape. Separate fractional credits
spread emissions across pellets without consuming gameplay random numbers.
The count updates once per game update using the camera, zoom and a small
edge margin. Offscreen pellets do not increase the visible density.

Admitted shapes keep their original points, colors, motion, lighting and fade.
Only newly created carriers denied by the budget are retired; existing effects
finish normally. The native initialization path still runs for denied attempts
to preserve its random draws and native spawn checks. Other shared shape
emitters, guided triangles, pellet heads/tails, sounds and gameplay retain their
existing behavior. Freed slots can admit more ordinary shimmers, so comparisons
must include those particles too.

The Psychic counters show visible pellets and separate budgeted lightning and
triangle skips. CSV exports retain these rates, and spike snapshots freeze
the visible pellet count. `Pellet startup sound` measures startup sound calls
without changing their behavior. Startup playback uses a cheaper traversal of
the existing sound slots, scoped to the pellet's original startup call. Every
sound request, native limit check, voice, variant, pitch and handle still uses
the native playback path. The traversal requires the verified tModLoader and
ReLogic modules and an exact input IL fingerprint. Unknown versions or earlier
IL changes retain native playback. Spike JSON includes `pelletSoundPlayback`
with its enabled state, status and fingerprint; a bounded mod-load log records
activation or fallback.

Separation rejects distant slots before reading their active/owner state, and
field searches reject non-field types before reading their active state. Both
keep live slot order and results. Field selection still follows targeting, so
targeting hooks can create, move or remove a field before it is selected.
Separation accumulates the same ordered component additions in a local velocity
and writes it back in `finally`, including partial results if a scan throws.

The global projectile warmth hook allocates its player predicate only after a
projectile passes the existing fire guards. Pellet shimmer visuals create their
ring handles only when rings are first updated. Subsequent toggles and clearing
retain the original handle lifecycle. These changes reduce recurring garbage
and pellet construction allocations without changing emission or buff rules.

`LocatorPelletVanillaAI` adds an early return for native `aiStyle == 0` after
verifying that the installed native path only compares that field and returns.
The bounded proof requires the supported tModLoader module and all 188 native
conditions, rejecting side effects, exception regions and unknown paths. Native
local initialization, other AI styles, method hooks and loader callbacks remain
in place. Unknown input retains the original implementation. Spike JSON includes
`pelletVanillaAI` with its enabled state, status, target module and verified
condition count; a bounded mod-load log records activation or fallback. This
proof checks the input to this manipulator, not changes installed after it.

The ordinary pellets created by psychic field hits run the same AI as the
Testing Staff's ordinary pellets. Their origin does not make the separation,
targeting or field-search rows Testing Staff measurements. The active/flight
pellet counters include both ordinary pellets and dedicated psychic attack
pellets; they do not identify the source of a shot.

`Pellet native damage checks` measures the native damage/collision path outside
pellet AI. `Field hit pellet spawning` measures the full eligible hit's spawn
loop, including native initialization and spawn callbacks. Field spawn attempts
count completed native calls; attempts without a slot count native returns at
or beyond the real projectile limit. Terraria can still initialize its extra
sentinel slot when every real slot is protected. That work is recorded and its
original replacement, random and callback behavior is preserved.

`LocatorPelletDefaults` shortens native spawn initialization after the original
reset steps. A bounded proof verifies 865 vanilla type comparisons with no
side effects on the mod-projectile path. A live type guard jumps to the
original shared continuation; array clearing, constructors, global defaults,
spawn callbacks, slot selection and full-pool sentinel attempts still run.
Unknown versions or altered paths retain native execution. Spike JSON includes
`pelletDefaults` with activation state and the verified comparison count.
This reduces spawn CPU cost, including crowded field-hit bursts. It does not
remove the native damage-check work on frames with no new pellets.

`LocatorPelletCollision` shortens empty global NPC/player/collision hook loops
and the native collision method's pure vanilla type comparisons for eligible
mod types. Registered loader, global, ModNPC, ModPlayer and ModProjectile
callbacks retain their original ordering and forced results. The collision
path retains the live whip-array check, original rectangle intersection, and
a fresh type check after callbacks. Unknown versions or unproved input paths
use native code. Spike JSON includes `pelletCollision` activation for all four
targets, with one bounded status record at mod load.

The empty-loop changes require the pinned native generic iterator behavior.
Opaque detours of `HookList.Enumerate`, `GetEnumerator` or `MoveNext` are outside
that compatibility guarantee, as with the existing sound-slot traversal. Input
proofs do not validate changes installed by later IL manipulators. Native local
initialization remains in place. Dedicated psychic launches now use the same
sound traversal and startup timing as ordinary launches. Their redundant inner
AI timing scope was removed; the profiler already deduplicated its elapsed time.

Automatic spike records include `loadedModuleId`, the loaded assembly's module
identifier, and freeze the shape/point/flight/orbit counts at the trigger.
Those counts describe the trigger, while a peak frame can occur elsewhere in
the capture window. The tail's vertex bucket includes all original alpha
hooks. Submit/flush timings measure CPU time and driver waits, not GPU time.

With the verified AlchemistNPC Lite build, `LocatorAlphaCompatibility` moves
its hostile/friendly check ahead of its 255-player alpha scan. Original alpha
callbacks, base fallback and hostile highlights still run. The optimization
requires the known module ID and an exact input IL fingerprint; an unknown
version or earlier IL modification leaves that hook unchanged. This guard
checks the code presented to this manipulator, not changes installed after it.
Spike JSON includes `alphaCompatibility` with its enabled state, target module
and fingerprint. A bounded mod-load log records activation or a skipped hook.

For a reproduction, reload the mod, open the Psychic view, then use
`/sariaperf capture 10` while firing up to 999 pellets together from the Testing
Staff, the current performance target. Retain 63 and 100 as comparisons. Record an
idle comparison as well when practical. Existing automatic recordings remain
available even when continuous recording is off.

The Testing Staff accepts and saves counts from 1 to 999. It uses the existing
free projectile slots, so Saria and other active projectiles reduce the number
that can actually spawn within Terraria's shared 1,000-slot pool. It never
removes other projectiles to make room.

The Psychic base attack uses this same recorder. `PsychicBodyUpdate`,
`PsychicGroupUpdate`, and `PsychicPelletUpdate` measure its windup/burst,
formation/volley, and traveling/returning pellets. Its hexagons and native barrier
shimmer use the existing ring scopes; pellet tails use the existing tail scopes.
Counts include active bodies, groups, pellets, the numeric reserve (up to 50 per
Saria), created/released/recovered pellets and right-hold regroups. These values
also appear in automatic slowdown snapshots and normal CSV recordings.

The manual locator, Saria locator and Testing Staff circle preview use the same
PERF recorder. Locator rows measure visual updates, original triangle/lightning
emission, loose shimmer emission, ring pattern updates, native shimmer particle
updates, core, and tail. Tail rows separate geometry building, the existing
sprite-batch flush, GPU submission, batch restoration and lighting. All probes
also feed automatic slowdown captures, even with manual recording off.

Counters include active locators by variant, separate locator-owned loose and
ring shimmers, draws, submitted tail vertices/triangles, batch flushes and granted
or rejected particle emissions. Automatic spikes include exact `locatorAtTrigger`
counts. These are trigger counts, not reconstructed counts at a different peak.
Slot reuse and other psychic emitters are excluded from locator shimmer updates.
Grouped lightning/triangle update still runs within the engine's shared All
dust phase, with its own nested timing. Ring shimmer lifetime updates also have the locator-specific timing;
their native drawing remains in All dust. The retired triangle/ring sprite-draw
categories remain for recording compatibility and no longer receive samples.

Use the existing Capture button or `/sariaperf capture 10` while reproducing the
lag. Compare a baseline, one locator, and the affected Testing Staff count.
Recordings use `Performance/Temporary/Logs/` and the existing size/age limits.
Remove only investigation records after they are no longer needed; the helpers
in `Performance/Calls/` are required runtime instrumentation. No new log stream
or per-projectile text logging is created. Visual settings and draw order are
unchanged. Timings are inclusive and must not be added together. The batch flush
can include other sprites already queued before the locator. Submission/flush
timers measure CPU work and driver waits, not elapsed GPU execution.

## StatLower GPU renderer and debug button

StatLower always uses the GPU pattern renderer and the cached Saria silhouette. The right-edge DEBUG button remains a developer control: left-click flips the current A/B switch (`Calls/PsychicPelletFastMode.cs`), and its state is written into recordings as described under In-game use; right-click opens or closes the existing packet inspector. No StatLower-specific telemetry is recorded by the profiler.

Cached molten contours are now part of the permanent base renderer. Adjacent coverage is resolved once per tile side, and the integer wave base for each molten edge coordinate and direction is memoized for the current draw. The original reveal calculation, run segmentation, draw arguments, submission order, and counters remain unchanged.

Queued diagnostic writing is also part of the permanent base. `SariaDebug` file lines are timestamped on the caller, queued in per-process FIFO order, and written with the shared-file append logic on a background thread. Normal unload drains the queue, while a hard process crash can still lose its unwritten tail. Chat output remains synchronous.

The base implementation also permanently uses cached Flame collision geometry, the optimized heated-tile renderer, and the mass-death visual budget. The retired alternatives have been removed. The first four hostile non-boss deaths in an update remain unrestricted. Bosses, boss parts, and friendly NPCs are always unrestricted. Later eligible deaths limit only vanilla dust and gore creation. Damage, death timing, loot code, callbacks, special NPC behavior, multiplayer logic, and SariaMod's own charred effects are not skipped or delayed.

If another StatLower renderer is added in the future, document its ownership and controls here. Do not add a packet index merely to synchronize this developer control. A multiplayer server-side comparison should use a separately reviewed server command or configuration.

## Reading the dashboard

- `Frame` is wall-clock time between completed FNA `Game.EndDraw` calls, after presentation returns. It includes updates, drawing, presentation or VSync waits, native work, operating-system scheduling, and other delays. It is not a CPU-only or GPU-only timer.
- `Last spike` and `Next` describe the largest measured part of the last completed capture and the next useful check. They use the normal automatic captures and existing PERF controls.
- `Update` wraps a `Terraria.Main.DoUpdate` call that reaches `PreUpdateEntities`. The profiler begins immediately before Terraria updates and commits in `finally` after the update returns. Frame-limiter polls, menu handling and paused calls do not advance update history or UPS. In Smooth mode, the engine can poll hundreds of thousands of times per second; those polls take a short discard path without processing histories or publishing snapshots.
- Whole-engine rows such as `All NPCs` and `All projectiles` identify the broad area of a slowdown.
- Focused rows such as `Texture readback`, `Projectile reflection scans`, and `Tile heat update` identify instrumented SariaMod work.
- Focused rows are contained inside broad phase rows, so do not add every row together as if they were separate costs.
- `Unattributed update` is full update time outside the measured engine phases.
- A high frame interval with a normal update can indicate rendering, GPU, operating-system, or other non-update work.
- Allocation and GC readings help identify periodic managed-memory stalls.

Every timing category has an explicit update or render owner. Update buckets commit only when a gameplay `DoUpdate` returns. A discarded call clears any update buckets it touched, while preserving render buckets. Render buckets commit and clear when presentation returns, including menu and paused frames, so draw work cannot accumulate until a later world update. `Performance UI` is intentionally render-owned even though part of its preparation runs from `UpdateUI`; it is developer-interface work rather than gameplay update work.

The first presentation establishes the wall-frame clock and still clears and commits render buckets. Reset or changing `PerformanceProfiler.Enabled` establishes a new clock so disabled time cannot appear as a hitch. Full drawing includes `Main.OnPostDraw` subscribers and the asset transfers after them. If the FNA presentation hook cannot attach, frame closure falls back to the end of `Main.Draw`; the log and assessment explicitly mark incomplete coverage. GPU work can continue after these calls return.

Schema version 2 spike records contain an `assessment` with the measured phase, supporting evidence, suggested next check, and three largest named timings. The exact maximum frame and maximum update remain separate, with their own timestamps and contributors. A slow pathfinding update on a different frame is not assigned to a presentation stall. Named timings overlap and must not be summed.

Each `frameContext` stores full drawing, presentation, the outer engine update, and the remaining unmeasured wall time. Drawing is further split into terrain, backgrounds, liquids, NPCs, projectiles, players, particles, UI, map, lighting, camera, render targets and asset transfers. A phase is elapsed time, not proof of CPU or GPU ownership. Unmeasured gaps remain explicitly unexplained. Compact frame context omits default values (zero, false, null and empty slow-entity structs); readers should use those defaults for missing properties.

Frame context also contains the slowest NPC/projectile update and draw crossing 4 ms, with content name and original slot/identity, even when continuous recording is off. Allocation deltas cover the main thread; GC counts cover the process. Windows additionally supplies coarse main-thread CPU time through `GetThreadTimes`, with an omitted value on unsupported platforms. Focus changes, pause and menu state provide context for waits. Collection counts do not measure GC pause duration, and a slow entity's elapsed time can include other mods or scheduling. The assessment preserves those limitations.

These probes keep fixed accumulators and use the existing 600-frame circular history and 180-frame capture limit. Ordinary frame/entity probes allocate no managed memory after warm-up. Strings are resolved only for a qualifying slow entity; capture assessment is built once per completed capture. JSON formatting and disk writes remain on the background writer. No new button, log stream, stack sampler, or growing entity cache is added. Ordinary CSV recordings include the new named draw categories; exact frame context and assessments are in the existing spike JSONL files. Old captures cannot gain measurements retroactively.

Timers around `SpriteBatch.End` measure CPU submission time and any driver wait that occurs before the call returns. They do not directly measure GPU execution. Use a graphics trace such as PresentMon or Windows Performance Recorder when a wall-frame hitch remains after update work, render preparation, submissions, and `End` calls are accounted for.

Graphics card use (2026-10-31, `Calls/PerformanceGpuDiagnostics.cs`): while recording on Windows, three counters give the numbers Task Manager shows, read once a second on a background timer from the Windows `GPU Engine` and `GPU Process Memory` performance counters. `GPU 3D use, this game (%)` is how busy the graphics card's 3D engine is with Terraria; `GPU 3D use, all apps on this graphics card (%)` adds every other app on the same card; `GPU dedicated memory, this game (MB)` is Terraria's video memory. They are -1 when not recording, before the first reading, or when Windows has no GPU counters. They appear as `counter_` columns in the samples CSV and in each spike's `context.counters`. Because the frame cap hides graphics card load (a frame waits in presentation either way), these are the way to see whether a scene is heavy for the graphics card: compare DEBUG ON and OFF in the same scene. They are a one-second average, not a per-frame time.

## Output files

Performance recordings are written into the verified source checkout's `Performance/Temporary/Logs/` folder. The location comes from the compiled source path, so a legacy tModLoader save directory does not create another source tree. On a distributed install without that checkout, recordings use `<save folder>/SariaMod/Performance/Temporary/Logs/`. No recording is written to the mod root or its gameplay/asset folders. Existing recordings are not automatically moved.

- `performance-samples-<time>-<role>-<process>.csv` stores the opt-in session samples and is capped at 8 MiB.
- `performance-spikes-<time>-<role>-<process>.jsonl` stores automatic slowdown captures with up to 120 frames of history (including the trigger) and 60 following frames. A continuing slowdown produces subsequent captures. At 16 MiB it continues into a `-partN.jsonl` file. Each frame owns an immutable category vector, the number and total time of updates completed since the previous frame, the latest linked update sequence, its age, and a freshness flag. Separate `maximumFrame` and `maximumUpdate` records identify the exact sequence, timestamp, and category vector for each peak. `categoryOrder` names the entries in each frame's compact `categoryMs` array. Formatting and disk writes run on the background writer. Normal shutdown flushes unfinished captures; a fatal process exit can still lose the unfinished tail.
- `performance-entities-<time>-<role>-<process>.jsonl` records individual active NPC or projectile updates taking at least 4 ms while recording is enabled, and is capped at 8 MiB. Each row includes the content name and type, slot, projectile owner and identity, elapsed time, update sequence, game tick, allocations on the update thread, GC collection deltas, and completed timing scopes within that entity update. `endType` preserves transformations and `failed` indicates an exception escaped the entity callback. The file is created only when a qualifying record reaches the writer.
- `performance-projectiles-<time>-<role>-<process>.csv` has one line per recorded second: Saria's form (`Psychic`, `Water`, `Fire`, or `Form N`), the total projectile update and draw time, and the 12 projectile types with the most update plus draw time as `Content:updates:draws:updateMs:drawMs`. It is capped at 8 MiB. The same per-type totals are kept for every frame (`PerformanceProjectileCosts`): each spike frame's `frameContext.projectiles` names Saria's form and the three costliest projectile types for update and for draw, and a spike's next check names the costliest type when it took at least 2 ms. This finds a spike caused by many cheap projectiles of one type, which the 4 ms entity log cannot see. `Performance/ProjectileCostReport.ps1` summarizes a recording per form. Spike records may be up to 1 MiB; at the older 256 KiB limit busy captures were silently dropped.
- `hookshot-right-click-<time>-<role>-<process>.csv` stores the opt-in Hookshot diagnostic segments and is capped at 8 MiB.

The three tile effects each have an update and a draw total that appear in the PERF panel, the sample CSV (`timing_FireTileUpdate_*`, `timing_FireTileDraw_*`, `timing_IceTileUpdate_*`, `timing_IceTileDraw_*`, `timing_PsychicTileUpdateTotal_*`, `timing_PsychicTileDrawTotal_*`) and every spike frame. They are sums of top-level categories listed in `Performance/Calls/TileEffectRollups.cs`, filled when an update or a frame is committed, so nested timings are never counted twice. The per tile hooks the effects run inside Terraria's tile redraw (`ThermalSpriteCoating`, `FrostNativeLighting`) are outside these totals; with DEBUG on they are counted by "Thermal tile lookups" instead of being timed. The psychic draw total includes `PsychicSpriteCoating`, the psychic coats on objects and walls, counted by "Psychic object coats" and "Psychic wall coats".

The old `performance-live-*.csv` pattern is retained only for cleanup of historical files. New sessions use the session sample path for the live dashboard. Known diagnostic files are pruned to a maximum of 27 files and 128 MiB, with files newer than 15 minutes protected and files older than 7 days eligible for cleanup.

The role is `SP`, `MC`, or `SV`, so simultaneous clients and servers do not overwrite their session files.

## Attributing NPC and projectile stalls

Start a focused recording with `/sariaperf capture 120`, then repeat the route or attack that stutters. Correlate slow-entity rows with the spike file by `updateSequence` and timestamp. A reset restarts update sequences, so use the timestamp too. New rows marked `(recording)` run only during recording. They split NPC and projectile AI, vanilla AI, NPC hit effects and death checks, projectile kills, SariaMod global NPC callbacks, Saria's companion AI, and SariaMod NPC sound playback.

These are inclusive wall-clock scopes: vanilla AI, mod callbacks and sound work can sit inside the same AI total. Do not add their durations together. A vanilla content name identifies the entity, not the owner of all code that ran during its update. `SariaNpcAI` measures SariaMod's global NPC pre-AI, AI and post-AI callbacks; `SariaAI` measures the companion's AI and now runs whenever the profiler is enabled, including automatic captures. Other focused SariaMod probes appear in `timingsMs` when they complete inside the slow entity update. An enclosing scope that has not returned is absent, and nested scopes of the same category remain suppressed. Work outside the installed hook boundary is not attributed by that hook.

GC deltas describe collections observed during the interval, and allocations describe the current thread. Neither proves what caused a collection or a scheduling pause. A slow entity without a large focused scope still needs investigation; its elapsed time can include collision, movement, other callbacks, GC or operating-system scheduling. For a large frame with a short update, inspect its automatic drawing/presentation assessment first.

Ordinary entity updates reuse fixed category-baseline storage, with no per-entity allocations. Only updates crossing the 4 ms threshold allocate a record and immutable category values. JSON formatting and file writes happen on the background writer, through the existing bounded queue and retention policy. Nested entity updates use separate baseline slots, up to 16 levels; deeper calls execute normally without another entity record.

The focused regression harness exercises frame-limiter polls, catch-up frames, menu/render boundaries, exceptions, headless updates, nested entity attribution, exports and writer shutdown without opening a game:

```powershell
dotnet restore Tests/PerformanceProfilerRuntimeHarness.csproj
dotnet run --project Tests/PerformanceProfilerRuntimeHarness.csproj --no-restore
```

Build the mod first. The writer integration fixture uses a unique directory under the harness build output.

## Frost maintenance

The scheduled frost artwork pass keeps ownership, expiry and off-camera edge records current. When both damaging heat tiles and retained beam artwork are absent, it skips building the heat lookup and applying heat suppression. The next scheduled pass checks the sources again, after the usual beam-history update. New terrain heat still applies immediately through the existing attack path. Previously burned frost masks retain their original behavior after heat expires.

When heat is present, maintenance reuses a private list of frost records. Network and joining-player snapshots continue to receive independent lists, so later maintenance cannot alter a snapshot that is already being sent.

Run the targeted checks after building the mod:

```powershell
dotnet restore Tests/ThermalMaintenanceRuntimeHarness.csproj
dotnet run --project Tests/ThermalMaintenanceRuntimeHarness.csproj --no-restore
```

On September 19, the harness passed 389 checks covering thermal transitions, fading and layer ordering, retained beam heat, off-camera authority, snapshots, clock/packet handling and the maintenance shortcut. An isolated fixture with 5,000 frozen tiles and 2,500 frozen walls measured 80 maintenance passes after 10 warm-up passes. Ice-only median time fell from 5.690 to 2.169 ms, with allocations falling from 180,112 to zero bytes per pass. With retained heat present, median time was 5.312 ms before and 5.311 ms after, while allocations fell from 180,112 to 56 bytes per pass. These measurements cover this routine without rendering; another in-game capture is needed to measure frame-pacing improvement. The harness's `--baseline` option is only for measuring a previously built, unmodified DLL before applying the optimization.

## Heat surface-band preparation

The connected heat band reuses immutable node offsets and falloff weights for its two-pixel surface segments. These are calculated once with the original distance and fade functions. Each refresh still checks the current tile shape and neighboring hazards, then applies the live strength to the same nodes in the same order. The four-tick refresh, interpolation, source ownership, capacity admission, draw order, colors, widths and thermal gameplay rules are unchanged.

Run the focused checks after building the mod:

```powershell
dotnet restore Tests/HeatBandPerformanceRuntimeHarness.csproj
dotnet run --project Tests/HeatBandPerformanceRuntimeHarness.csproj --no-restore
```

The harness compares the generated field against the previous algorithm, including exact floating-point values and insertion order. Its `--baseline` option benchmarks a previously built DLL before the optimization. These checks and isolated timings do not measure in-game GPU work or overall FPS.

On September 19, the harness passed 208 grouped checks, including 1,152 shape/neighbor/strength comparisons against the original algorithm, overlapping sources, capacity saturation, cooling, world edges, palette, draw order and gameplay isolation. With 525 separated sources filling the 8,192-node cap, median preparation time fell from 89.005 to 30.425 ms (p95 95.444 to 35.113 ms). With 525 adjacent sources producing 752 nodes, the median fell from 6.168 to 2.756 ms (p95 7.782 to 3.644 ms). Both versions allocated zero bytes per warmed pass. Each fixture measured 80 passes after 12 warm-up passes.

## Heat draw preparation

The subsequent [heated-platform coating and edge-preparation pass](../Learning/Performance/HeatPlatformCoatingWorkLog.md) fixes foreground heat coating truncation at full batches and reduces repeated edge contributions. That work log includes the larger platform benchmark, regression results and the new coating cap/rollover counters.

The heat-band renderer prepares shared vertex samples and source-validity results once per draw, and shares the unchanged pulse calculation across its vertices. These scratch buffers are rebuilt on every draw, including repeated draws during one game tick, so cooling, reheating, liquid, actuation, expiry and section visibility still take effect immediately. The current/previous interpolation, quad admission and draw order are unchanged.

Molten terrain reuses the computed heat strength between its foundation and emission calculations. Quad corners that land exactly on the existing nine color anchors read those colors directly; other points retain the original interpolation. The native artwork pass, palette, geometry, draw count and animation formulas are unchanged.

The terrain artwork field also reuses its fixed 9-by-9 falloff weights and reads each seed's exposure pair once. Terrain eligibility is checked before the pure artwork lookup. Seed order, exposure ordering, bounds and capacity admission remain the same.

`HeatBandPerformanceRuntimeHarness` includes exact comparisons for the draw samples and artwork preparation, including state changes between draws. The separate terrain harness checks the original color formulas and interpolation against the optimized functions:

```powershell
dotnet restore Tests/HeatTerrainPerformanceRuntimeHarness.csproj
dotnet run --project Tests/HeatTerrainPerformanceRuntimeHarness.csproj --no-restore
```

These fixtures measure CPU preparation without GPU submission. Overall FPS still requires a new in-game capture.

Verified on September 19, 2026 against compiled mod `21bbcc94-84f0-4a04-a92f-9024a8bb4921`. The main build completed with 0 errors and 124 existing warnings, and updated the installed mod package. Both runtime harnesses passed: 329 grouped heat-band, artwork and thermal checks, plus 293,042 exact terrain RGBA comparisons and 36 existing molten-terrain checks.

| CPU preparation fixture | Previous median | Optimized median | Previous p95 | Optimized p95 |
| --- | ---: | ---: | ---: | ---: |
| Heat-band draw, 3,000 shared nodes | 3.188 ms | 0.976 ms | 4.382 ms | 2.109 ms |
| Terrain, 2,500 full tiles, both passes | 9.624 ms | 7.270 ms | 12.891 ms | 14.821 ms |
| Terrain, 2,500 mixed slopes and half blocks, both passes | 12.834 ms | 10.861 ms | 16.745 ms | 11.920 ms |

The heat-band comparison runs the retained sampler and optimized preparation in the same process. Terrain results compare the saved pre-change build with the new build using the same fixture. Every case retained its exact output checksum and allocated 0 managed bytes per warmed-up pass. Medians improved by about 69% for heat-band preparation and 15-24% for terrain preparation; the higher full-tile p95 also shows why these short CPU measurements do not establish an overall frame-time improvement. GPU rendering and a new in-game capture remain separate verification steps.

## Adding a probe

Add a fixed enum entry in `PerformanceTypes.cs`, assign it exactly once in `CreateCategoryDomains`, then place a scope around the expensive operation:

```csharp
using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.ExampleWork);
```

Keep string formatting, dictionaries, LINQ, and file access out of measured hot paths. In large loops, accumulate counts locally and call `IncrementCounter` once after the loop. The profiler suppresses nested scopes of the same category so helper methods do not double-count their caller.

Frame hitch vectors aggregate every update completed since the preceding rendered frame. This keeps catch-up updates from disappearing behind only the last update. Update history and the hitch's `maximumUpdate` record still retain individual update duration and categories. A paused/menu frame with no completed update records `updateMs` as zero and leaves its update-domain category entries at zero instead of repeating stale work.

## Recommended live test

Run the normal tModLoader client without the Visual Studio debugger. Start a recording and reproduce the stutter naturally while another process tails the current `performance-samples-<time>-<role>-<process>.csv` shown in the dashboard. Use a Visual Studio CPU trace only if the dashboard shows that most of the delay remains outside the named SariaMod scopes.

Use `Reset` and `Capture` to repeat the same stress test with matching enemy count, zoom, attack duration, and camera position. The dashboard's `Frame` row is a wall-clock timing, not a direct GPU utilization reading.
