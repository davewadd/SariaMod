# Heated tile CPU performance, September 20, 2026

The requested final pass targets roughly 50% less heated-tile CPU preparation while preserving the existing visuals and mechanics. The measured combined reduction is 54.2% for the platform scene and 53.8% for the mixed-shape scene, relative to the build used in the latest game capture.

## Comparison

Baseline assembly: 4ae1c86d-39aa-4683-bcf9-9aaf70d78371.
Final assembly: 8dd99759-4544-4150-9b0a-2ce40a4dfd41.
The installed SariaMod.tmod was rebuilt at 08:39:33 local time on September 20.

The fixture runs the actual UpdateHeatVisualField and four glow command-preparation passes, matching the unchanged four-update rebuild interval. Each scene has 1056 heated source tiles, 8192 retained artwork entries, and a fixed 1920 by 1080 camera. Both reach the 4096 visual-cell limit. It measures CPU work, including indexed-layout construction, field conversion, live-source checks, corner interpolation, colors and a command checksum sink. Native TileBatch submissions, GPU execution, the rest of the game and actual FPS are outside this fixture. Runs are sequential on this laptop and can vary with host load.

| Combined rebuild plus four glow preparations | Before median | After median | Reduction | Before p95 | After p95 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Platforms | 26.369 ms | 12.069 ms | 54.2% | 27.851 ms | 14.869 ms |
| Mixed shapes | 30.671 ms | 14.157 ms | 53.8% | 33.248 ms | 14.942 ms |

Each measured warmed-up combined pass allocated zero managed bytes. This includes the conversion back to the ordinary maps. It is a 54% reduction in this specific CPU workload, not a claim of 54% more FPS or 54% less total fire-attack cost.

For one glow preparation, the platform median fell from 3.549 to 1.164 ms (67.2%); mixed shapes fell from 3.675 to 1.268 ms (65.5%). The separate complete rebuild median fell from 12.639 to 7.819 ms for platforms and 15.424 to 9.149 ms for mixed shapes. Do not add percentages from these overlapping measurements.

Material-grid preparation with 4096 material tiles fell from 3.650 to 1.412 ms. The cache is conditional: platform-heavy scenes with few solid tiles avoid the copying cost. Very sparse oversized fields retain dictionary sampling and incur a small bounds-checking cost in this fixture (3.631 to 3.891 ms).

## Implementation

- Build the band, visual fringe and artwork fields in bounded reusable arrays during their synchronous construction phase. Preserve insertion order, support rings, thresholds, source ownership, exposure dates and capacity decisions, then materialize the same dictionaries once. Unusual bounds or prepopulated fields use the existing path. An unexpected visual/artwork coordinate commits the current prefix before falling back.
- Resolve glow corner indices when the field changes. Each draw rechecks live source validity and computes each node's interpolation and color once, then reuses those exact values for neighboring quads. Compact union fields use a bounded dense index; sparse, oversized and extreme coordinates retain dictionary lookup. Previous-only nodes remain part of the union.
- Prepare bounded dense views of material samples only when enough eligible solid tiles can repay their cost. Keep original eligibility, ordering, arithmetic and previous/current separation.
- Reuse the existing 81-entry terrain falloff kernel in authoritative heat/frost suppression. The kernel values and iteration order are unchanged.

No palettes, shaders, textures, draw order, visual counts, field caps, attack range, damage, heat lifetime, refresh cadence or cooling rules changed. Source validity is never cached across draws, including two draws in the same game update. No recorder categories, background loggers or ongoing report generation were added by this pass. Verification programs are excluded from both game compilation and mod packaging.

## Verification

The main build passed with zero errors and 124 existing warnings using dotnet build SariaMod.csproj --no-restore -v:q -clp:ErrorsOnly. All processes were hidden; no game or other GUI was launched.

The final assembly passed:

- HeatBandDrawCycleRuntimeHarness: 77 exact command, lifecycle, fallback and allocation checks, including a 16384-node union, nonfinite values, missing corners, extreme coordinates, same-update cooling/reheating, actuation, expiry, sections and clearing.
- HeatMaterialPreparationRuntimeHarness: 41092 checks and 738576 exact float comparisons, including small/empty material sets, sparse fallback and stale storage.
- HeatBandPerformanceRuntimeHarness: 500 grouped checks across geometry, palette, gameplay isolation, artwork transfer and exact band construction. The actual dense Finish path has independent legacy-reference comparisons for order, ownership and admission at capacity. Direct per-source benchmark numbers do not exercise the new dense Finish path and are not used for this pass's improvement claim.
- HeatArtworkPerformanceRuntimeHarness: 288 original admission/pair checks, 156398 dense visual construction checks, 43 dense artwork checks and 102 kernel/transfer checks. These cover float bits, dates, ties, NaNs, full-cap admission, unexpected-coordinate fallback, world changes, partial exceptions and zero warm allocations.
- HeatArtworkSampleRuntimeHarness: 45693 exact sampling, mutation, cooling and allocation checks.
- ThermalMaintenanceRuntimeHarness: 389 interaction, persistence, clock, identity, authority, multiplayer synchronization and maintenance checks. The retained-heat authority fixture still has its preexisting 56 bytes per pass; zero-allocation claims above apply only to the specified warmed-up visual fixtures.

Before and after command fingerprints match:

- Platforms: 75F4EBBE3DD15860921EDC1E4F56652582EFD4ED7DED72EACB6B8FBC03BC769E
- Mixed: 2F1CC04C8B351F3873D24C687D3A83E9D6B3B99F26E2EBC38C62C5073B220991

Complete field fingerprints, including float values, exposure dates, source owners, insertion order and material grids, also match:

- Platforms: 37749C8DBD23E125F8E8CEDDFF291C5184EEF8DA88D3BD582C70C90FE81E07D9
- Mixed: 2FB4B5F2FD8D365AC510BCEBDC10C2F15622977E8AEE44050E65CCE76BC77C14

All eight material benchmark fingerprints match their baseline. In-game appearance and frame pacing still require reloading the mod and repeating the dense fire scene; no new in-game result is claimed here. The separate biome-entry hitch was left outside this pass at the user's request.

## Report cleanup

Cleanup completed after all verification processes exited. Removed 153 generated reports and test/build outputs, including the three older root failure ledgers, the agent-generated SoftTileFog report and one profiler fixture capture; all 26 saved performance recorder files; and all eight archived LiveCapture session folders containing 2847 files. Total removed: 445297215 bytes (424.7 MiB). The recorder folder has no remaining performance capture files, and LiveCapture contains only its capture script. Temporary raw benchmark/build reports and performance-analysis exports in this task's scratch folder are gone. Source/DLL backups and technical reference documents are not reports and were retained. No game saves, source code, recorder implementation or configuration were removed.

The existing recorder cap is 27 known diagnostic files / 128 MiB, with a seven-day age limit and fifteen-minute protection for recent files. Individual samples, entity and Hookshot files cap at 8 MiB; spike files cap at 16 MiB. Aggregate pruning runs at writer initialization and only scans known top-level names. It does not prune LiveCapture archives. Each LiveCapture run separately limits itself to 600 seconds, 9000 frames and 384 MiB. All located capture archives were manually cleared here; no retention or recording settings were changed.
