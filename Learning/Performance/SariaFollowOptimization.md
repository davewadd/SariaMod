# Follow route performance, October 15, 2026

The requested behavior is the existing dotted trail and movement between selected dots. Ordinary Follow, Relaxed Follow and Link Cable follow retain their destination selection, allowances, neighbor order, movement controls, surface preferences, multiplayer route data and teleport timing. A newly built wall should invalidate the remaining route without repeatedly running A* merely to check that route.

## Recorded problem

The `performance-spikes-20261015-184552-253-SP-23540` session and its two rollover parts contained 326 overlapping captures. There were 33 distinct peak updates over 33 ms, with pathfinding accounting for at least 80% of each. The worst measured update was 124.681 ms, including 120.445 ms in pathfinding. Repeated failures reached the existing 12,000-node search limit. A recorded successful search allocated about 5 MB. A separate 266.17 ms wall frame had a normal update and no measured pathfinding; that frame is not attributed to this issue.

## Changes and preservation checks

- Coordinate tables use an equality-preserving hash that mixes both axes. The installed FNA Point hash produced only 416 distinct hashes for a 128-by-128 group of coordinates. No search decision depends on dictionary enumeration.
- A per-thread workspace reuses the queue, node records, footprint lookups, surface samples and reconstruction scratch list. The caller still owns a separate returned route. Nested searches rent independent storage, exceptions release scratch, oversized storage is discarded and world/mod unload releases the retained workspace.
- Each node stores its parent, cost, raw distance and closed state together. Priority queue behavior, neighbor order, floating-point expressions, raw allowance and the expansion cap stay unchanged.
- Searches without moving water use the same native liquid point test directly. Any active WaterBall or subclass selects the existing dynamic-water reader. Custom occupancy callbacks also retain that reader and uncached footprint checks.
- Remaining route footprints and diagonal clearances are checked directly for solid obstruction. Wall sensor flags alone no longer trigger a route search. Changes to the destination or swimming preference still rebuild normally.
- A per-Saria cache retains up to two failed queries, supporting the forward and reverse attempts. Exact tile states cover the search's observed clearance, support, nudge and liquid dependencies. Changes to these states or search inputs cause another search. No terrain hash is used for validity. Each entry retains at most 65,536 uint tile states, at most 512 KiB total per Saria; larger snapshots and moving water bypass failure reuse.
- The existing PERF recordings include route-validation time and unchanged-failure reuse per second. No buttons or controls were added.

## Validation

The mod compiled and packaged successfully into `Performance/Temporary/Builds/SariaFollowOptimization/Mods/SariaMod.tmod`, with zero errors and the existing Steamworks architecture warning. The final staged build command was:

```powershell
dotnet build SariaMod.csproj --no-restore "-p:ExtraBuildModFlags=-tmlsavedirectory `"<checkout>\Performance\Temporary\Builds\SariaFollowOptimization`" -nosteam"
```

Restore used the installed NuGet cache with `--source C:\Users\david\.nuget\packages -p:NuGetAudit=false` because the online source was unavailable.

- `SariaPathfinderRuntimeHarness`: 475 comparisons and lifecycle checks. A retained copy of the original algorithm is compiled only into this standalone test harness. Checks compare exact route points and failures across open terrain, walls, randomized solids/platforms/actuation, liquids, banks, forms, custom occupancy, reentrancy, exceptions, world edges and later searches. They also cover cached failures, terrain edits, moving-water bypass, memory bounds and unload.
- `SariaLinkCableRuntimeHarness`: 227,164 assertions passed. The new follow fixtures cover all three follow modes, two successive obstructions, exactly one search per new obstruction, 120 subsequent unchanged updates without another search, unchanged dots/marker, a completely blocked route, preserved teleport state and opening a passage.
- `PerformanceProfilerRuntimeHarness`: 323 registry/scope/export/UI checks, 32 gameplay-boundary/entity/writer checks and 22 automatic slowdown checks passed. Normal recordings and automatic captures include the new timing and counter.

Warmed isolated measurements from the final pathfinder run, in milliseconds:

| Fixture | Original median | Optimized median | Original p95 | Optimized p95 | Allocated per optimized call |
| --- | ---: | ---: | ---: | ---: | ---: |
| Open dot segment, full search | 44.638 | 11.758 | 49.127 | 15.440 | 808 bytes |
| Unreachable wall, full search | 44.526 | 12.303 | 47.945 | 13.178 | 0 bytes |
| Same failed route, unchanged terrain | 44.526 full search | 0.435 validation | 47.945 full search | 0.452 validation | 0 bytes |

The original full searches allocated approximately 5 MB each. Checking an existing clear 44-node route averaged 0.0009 ms and allocated zero bytes over 1,000 checks. Full-search measurements use 8 warmups and 30 measured calls; unchanged-failure checks use 100 measurements. These synthetic CPU fixtures do not establish in-game FPS or a guarantee across hardware. Initial searches can still be expensive, and moving-water or oversized failed queries intentionally fall back to normal searches.

## Investigation notes

The first terrain-invalidation test expected a new search after actuating a newly placed platform. Instrumentation showed that two retained snapshots had the same query, so the older snapshot already described the restored passability exactly. Replacing an existing entry for the same query, rather than consuming both slots, now keeps one current snapshot and preserves room for the reverse query.

The first broad movement run encountered a dash-braking assertion after unrelated dash source/tests changed during this work. The test had used a DLL from before those changes. Rebuilding current sources and rerunning the same suite passed. No dash implementation or dash test was changed for this follow work.

Disposable profiler rollover fixtures were removed after verification. The user's recordings and the current build/test logs remain under `Performance/Temporary/` because this is still the active issue.

## Next in-game report

Build and reload the mod, use the normal PERF recording, then follow the same trail in the affected world. Place a solid wall across the remaining route, leave it unchanged, then open a passage. Expected: the selected dot stays governed by the existing trail rules, a newly blocked route is replaced once, an unchanged unreachable route reuses its result, and opening a route is noticed on the existing retry interval. Capture the approximate time and form so the new search, validation, reuse and teleport records can be compared with the earlier session. Manual world and multiplayer observation remain to be done; the standalone harness does not replace that check.
