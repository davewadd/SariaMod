# Cold breath in frosty areas

## September 18, 2026, scope and attempt 1

- User requests existing fog breath for players and Saria wherever the frost vignette can occur. This is a new subject with zero failed implementation attempts. Whis supervises scope and looping; no Omega requirement.
- Inspected actual player natural-cold predicate, local/remote ShowFogBreath sync and 120-tick packet throttle, Saria natural-zone/underwater conditions, existing Fog dust, SneezeDust cold budget, manager visual sampling and vignette. Current vignette uses positive foreground visual strength within a strict 240px radius, sampled every six ticks. Background-wall-only state does not separately enable that vignette and remains unchanged.
- Added bounded IceFrostBreath cache, built in the same existing source loop before the visible draw cap. Reused point list and 256px integer-linked buckets allow an exact circular query within nine buckets, without per-entity tile or whole-field scans. Sources and bucket storage clear/reuse every cache rebuild and world unload. Local players read the existing NearbyFrost scalar; remote players and Saria use their own positions. Menu, server, dead/inactive player guards apply to new frost eligibility.
- Added frost OR conditions only to existing player local/remote emission gates and Saria's existing breath gate. Saria's underwater exclusion remains outside the whole condition. Natural cold/campfire rules, synced ShowFogBreath state, packet cadence, Fog appearance, idle/moving spawn rates and shared cold dust budgets remain unchanged. No new packet, damage, debuff or duplicate emission path.
- First combined apply_patch failed atomically on an incomplete player-line context, before edits. Reapplied exact verified contexts; no behavior approach failed or changed. Production cached restore and compile succeed. Whis approves design, final code review and tests pending.

## Verification and review

- Full harness passes 2333 checks, including 41 new cache/eligibility/compiled-wiring checks. Strict radius, axial/diagonal bucket boundaries, linked source index zero, brute-force comparison over thousands of positions, visible-cap tail, actual NearbyFrost parity, entity-position independence, guards, camera/expiry/removal/unload clearing all pass. Queries allocate zero bytes over 10000 warmed calls. Existing capacity and rendering regressions remain passing.
- Actual player emission has precisely two new eligibility calls, local and remote; Saria AI has one area query under the preserved underwater exclusion. New eligibility does not use packets or emit particles. Tests do not run full player/Saria gameplay AI or GPU-render a breath puff. Source review verifies unchanged existing Fog type, rates, location and limiter calls.
- Saturated headless update checks still allocate 480 bytes over 20 samples (fixture included); measured averages 3.539ms at4096/2048 and5.560ms at8192/6144. These are synthetic timing observations, not FPS or zero-overhead claims. Cache construction adds bounded work to existing six-tick updates; queries avoid tile scanning.
- Whis final source review reports no blocking findings and no extra attempt warranted. Attempt1 retained, zero failed implementations. Scoped whitespace checks pass. Package is unlocked; installation pending.

## Installed handoff

- Full rebuild/install succeeds with zero warnings/errors. Installed SariaMod.tmod September18, 2026 at11:57:01 local, 46,242,260 bytes. Decoded package checksum passes and DLL exactly matches tested C10209C0B6A8F2CC68D216EB80972437565952675029521B5494A7D4DE34C1A1. Frost shader assets retained; obsolete capture helper absent.
- Attempt1 retained and installed, no failed implementation or rollback. No game launched, save edited, process stopped, branch switched, remote changed or unrelated edits reverted. Manual visual check remains: players and Saria in warm-biome frost areas should use their usual fog breath, Saria outside the area should not inherit her owner's frost proximity, and underwater Saria remains excluded.
