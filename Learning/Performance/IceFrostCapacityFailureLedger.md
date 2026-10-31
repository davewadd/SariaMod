# Frost capacity and oldest-first retirement

## September 18, 2026: new subject

- User explicitly confirms the frost effect works. Prior rendering and wall-visibility investigation is resolved by user acceptance. This request only changes active capacity and pressure-driven lifetime cleanup, not the accepted appearance.
- Baseline: independent foreground/wall active caps 4096/2048, visible budgets 2048/1024. IceBurst applies its 400px circle every ten ticks during its 200-tick life. Existing hits recharge at the hard cap, new coordinates are rejected. Prior logs reached both active caps.
- Whis supervises scope and looping. Bulma writes disjoint capacity regressions. Zero failed implementations for this new subject. Omega Shenron is not required for a resolved, separate subject or a first attempt.

## Attempt 1

- Soft targets 3584 foreground/1792 walls are 12.5 percent below prior hard caps. Hard caps 8192/6144 each add 4096 state slots, enough for two dense 400px circles of roughly 1965 grid cells per layer. Visible, coating, fog, lighting and particle budgets are unchanged.
- IceFrostCapacity.cs checks each over-target layer at most every 30 ticks, after its regular expiry/invalid cleanup. A reused candidate list sorts by age since last refresh, with stable coordinate ties. Entries younger than 120 ticks are protected. Only the excess over target is scheduled; already retiring or naturally expiring within 156 ticks counts toward that excess, preventing a cascading cleanup of the entire field.
- TileGlowData adds a separate pressure clock: a 120-tick smooth fade plus 36 ticks for existing visual smoothing to finish. Original StartTick, Duration, ramp and display history remain unchanged. A normal refresh constructs new data, cancelling pressure and restoring normal lifetime while retaining visual continuity. Original natural expiry can still happen sooner.
- Sparse existing IceTileFog diagnostics now include newly scheduled foreground/wall pressure fades and both targets/caps. No new logging system or process. Changes are retained pending executable checks and supervisor review; no failed implementation or rollback at this checkpoint.
- A combined apply_patch was rejected before any edits because its final ledger context did not match. Verified all production files remained unchanged, then applied the same production patch and separate ledger edits. This was an atomic tooling rejection, not a failed implementation or behavior attempt.
- Whis approves the design subject to tests: count retiring entries once, do not cancel fades when below target, include pressure in current chill, preserve refresh continuity and clear scheduler state. Notes that state caps double/triple, but the absolute 4096 allowance corresponds to two dense bursts. More active state can cost update work even with unchanged draw budgets, so measure the new saturation path.

## Source review and compilation

- Cached-package restore and production compile succeed. Whis reviewed the actual implementation and reports no must-fix findings; all reviewed conditions hold, including offscreen participation, value-type writeback and cleanup reset. Inclusive pressure boundary remains alive at tick 156 and expires at 157, consistent with the existing lifetime convention.
- Direct grid count for a 400px disk is 1961 tile-centered or 1976 corner-centered cells. Two require 3922 or 3952 slots, below the added 4096 allowance. This is active storage, not additional simultaneous rendering.
- SnowfallDust, Cold4 and IceTileParticles hashes are unchanged from the accepted build. Renderer, shader and FrostWave files are untouched. Fresh DLL passes obsolete-capture-removal checks. Current package is unlocked, but not overwritten before tests.
- Existing checkout is DavidAdditions, not main; preserved the dirty checkout rather than switching branches or discarding user work. No remote operations.

## Executable verification

- Initial complete harness passes 2282 checks, including 98 new capacity checks and three strengthened foreground cap checks. Main reviewed Bulma's fixtures, then added bounded tail-rehit, skipped-sample, below-target continuation and full-cap cost checks. Final expanded harness passes all 2292 checks, including 108 capacity checks. No production implementation failure or rollback.
- Actual radius applications admit both disjoint 400px disks in both layers: 1961 cells per disk, from 4096/2048 baseline to 8018/5970 active, then settle to exactly 3584/1792. Fresh grace and unchanged visible limits are verified. Oldest ordering follows latest hit, not insertion order; existing and natural retirements are counted once, preventing repeated cleanup from draining the whole field.
- Shared smoothstep equation maximum error 2.98e-8. Maximum six-tick visual drop 0.072089, final smoothing-tail strength 0.0018801 (below 1/255). Actual foreground and wall cache boundaries have zero measured jumps; tail rehit and skipped cache update preserve recharge and do not resurrect expired state.
- Headless installed-engine full-view update measurement, with both pools resident throughout 20 updates: former capacity 4096/2048 averages 3.047ms/update; new 8192/6144 averages 4.675ms/update. Each allocates 480 bytes total, including fixture clock reflection. This is a synthetic dense update measurement, not client FPS or GPU performance. The extra stored entries have a measurable transient update cost; rendering limits remain unchanged. Another 60-update test retires 4608 foreground entries and uses 2872 bytes total.
- Existing snowfall, Cold4 lighting, edge recharge, visual transitions, native lighting, frost material, objects, water, walls and wall submission tests remain passing. Final package install pending.

## Installed handoff

- Authorized full rebuild and installation succeeded with zero warnings/errors. Installed SariaMod.tmod September 18, 2026 at 10:15:00 local, 46,241,394 bytes. Tested and rebuilt DLL SHA256 is unchanged: 3998729A760116FD885E7C67A170D3C61DCC0EA3AF0A1C5A6A2CD67108D0E81E.
- Decoded installed TMOD, verified payload checksum and exact packaged DLL match, retained both frost shader assets, and confirmed obsolete capture code is absent. Attempt 1 retained and installed; zero failed implementations and no rollback. Prior rendering remains user-resolved.
- No live GPU/FPS or visual acceptance claimed for this capacity change. User can reload and apply bursts to separate areas near saturation: oldest areas should ease out, new/recharged areas retain normal life, and below-target fields remain unchanged. No game launched, process killed, save edited, branch switched, remote written or unrelated work reverted.
