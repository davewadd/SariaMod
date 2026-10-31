# Heated platform coating and edge preparation

September 19, 2026. Capture `20260919-174555-627-SP-8524` and `Screenshot (5).png` exposed an abrupt color split across identical platforms in a larger heated area.

The fire-only interval from 17:52:32 through 17:54:55 averaged 59.33 sampled FPS and reached 1,623 heated tiles and 1,064 visible hazard sources. At 17:54:17.889, a 36.995 ms frame included 19.107 ms of heat-cache work, with 11.857 ms in edge construction and 4.070 ms in artwork construction. Different gameplay runs are not controlled performance comparisons.

## Platform coating

Platforms use the native sprite coating path. They are excluded from molten solid-terrain drawing. The coating path previously stopped adding foreground coats after 4,096 commands in one deferred batch, leaving subsequent sprites with their native color. The existing tests explicitly covered this truncation. It is a plausible explanation for the screenshot, but that capture lacks direct coating-limit counts at the screenshot time.

The repair drains supported full foreground thermal batches through the existing shader-aware flush hook, then continues coating. The current native sprite is already queued before the flush and its coating follows it in the next batch. The palette, native geometry, shader, and command order stay the same. Each foreground batch retains the 4,096-coat bound, wall limits keep their existing behavior, and pending wall work remains protected. Inspection of the installed Terraria assembly confirmed that both direct and cached foreground tile passes use SpriteBatch after native wall TileBatch work has drained, so the guard permits normal platform rendering. The chilled-transition correction below extends the initial heat-only continuation to both temperatures.

Coating diagnostics now reset on world load and unload. Previously, reentering a world reset the game clock without resetting the next diagnostic time, hiding later coating counts. The performance capture also records `ThermalCoatingCapSkips` and `ThermalHeatCoatingRollovers` as event rates.

The retained-artwork history also reached its separate 8,192-entry limit in this capture. That retention policy is unchanged. A new capture should distinguish remaining history effects from native coating omissions using the new counters.

## Heat-edge preparation

Each source keeps a small stack buffer of its strongest contribution to each local edge node. Later equal or weaker contributions from the same source are skipped while retaining the original order of useful contributions. Dictionary updates reuse the existing value lookup, and full support-ring admission only counts missing keys when fewer than nine slots remain. Each source also reads its four neighboring hot shapes once instead of repeatedly looking them up for individual edge pixels.

The intensity threshold, winning source on ties, support rings, admission order at capacity, node limit, four-tick refresh, interpolation, and gameplay heat remain unchanged. A failed support-ring admission cannot become admissible later in the same growing dictionary, so removing weaker retries does not change capacity behavior.

## Verification

`HeatBandPerformanceRuntimeHarness` compares exact node strengths, ownership and insertion order against the retained original algorithm. Its fixtures include 1,056 platform tiles, reversed source order, cooled gaps, threshold strengths, slopes, half blocks, and world edges.

`HeatCoatingRuntimeHarness` checks more than 9,000 native heat commands across the former cutoff, exact command geometry/colors/depth/order, mixed heat and frost, queue bounds, batch guards, failure cleanup, world reentry, and the existing sprite and wall suites. It stubs GPU endpoints; it does not claim an in-game visual comparison.

The main build passed with 0 errors and 124 existing warnings. Compiled mod `fb382f0a-2e27-4bee-991c-365519dad2d4` was built and packaged into the installed mod at 18:26 on September 19. Both harnesses passed: 333 heat-band/artwork/thermal checks and 669 coating, sprite, wall and shader-math checks. The new rollover fixture retained all intended coats and reported successful rollovers with no cap skips for 9,001 heat-only commands and 4,501 mixed-temperature commands.

| Edge-construction fixture | Before median | After median | Before p95 | After p95 |
| --- | ---: | ---: | ---: | ---: |
| 525 separated sources, 8,192 nodes | 30.880 ms | 15.347 ms | 85.215 ms | 16.543 ms |
| 525 adjacent sources, 752 nodes | 6.624 ms | 1.381 ms | 31.295 ms | 1.606 ms |
| 1,056 platform sources, 8,192 nodes | 32.100 ms | 9.133 ms | 68.676 ms | 9.798 ms |

These are local CPU-only before/after runs of the same production-call fixture. All warmed-up passes allocated 0 managed bytes and preserved exact output. The platform median fell about 72%. The baseline's variable upper tail reflects host load as well as the routine, so these measurements are not an overall FPS prediction. The coating repair renders previously omitted coats and can add GPU work in saturated scenes; the edge optimization reduces CPU work separately.

Reload the mod and repeat the large heated-platform scene for final in-game confirmation. Check that the color split is gone, inspect the new rollover/cap-skip counters, and compare `HeatHazardBandBuild` and frame hitches. If a split remains with no native coating skips, investigate the separate retained-artwork limit with that capture instead of changing the palette.

## Chilled-transition correction

Capture `20260919-184345-361-SP-13092` exposed an inconsistency in the initial repair: continuation depended on the current sprite having heat opacity above 1/255, even when the pending coating was frost. After a full batch, cold-only sprites lost coatings until another hot sprite triggered a flush. Cooling could therefore change which chilled pixels appeared, despite unchanged cooling and damage rules.

The capture averaged 59.79 sampled FPS, with a minimum sample of 50.73 FPS and a largest captured frame of 55.57 ms. Its 34 fire-only samples averaged 59.71 FPS and had zero coating-cap rejections. After ice began, the diagnostic reports recorded 820,419 rejected coating requests, with 123,258 in the largest 300-tick interval. These count draw requests, not distinct tiles. The remaining frame hitches and missing coatings are separate findings: all seven low-FPS samples had zero coating-cap rejections.

Foreground continuation now applies equally to heat and frost using the same queue bound and ordering safeguards. The palette, heat threshold, cooling/reheating calculations and attack parameters are unchanged. A separate `ThermalFrostCoatingRollovers` event counter and `frostRollovers` diagnostic field distinguish cold-only continuations from heat-present continuations.

The new regression reproduced the old failure against build `fb382f0a-2e27-4bee-991c-365519dad2d4`: 9,001 cold native commands produced only 4,096 frost coats and rejected 4,905. Corrected build `e63930c5-855f-4f46-8ebf-2012c3e4b616` produced all 9,001 frost coats, rejected none, and used two bounded continuations. Eight dense heating/cooling stages also passed, including values immediately above, at and below the heat cutoff, fully chilled tiles, reheating, and heat that rounds to transparent on dim artwork.

The main build passed with 0 errors and 124 existing warnings and updated the installed package at 18:56 on September 19. All 717 coating/sprite/wall checks and 333 heat-band/artwork/thermal checks passed. GPU endpoints are mocked in the coating fixture; the corrected transition still needs a new in-game visual check after reloading the mod.
