# IceBurst radial dust failure ledger

## Attempt 1: center-emitted ColdWave snow dusts

- Subject: IceBurst radial dusts reaching the circular hitbox edge and matching the eruption accent behavior.
- Exact changes: removed the stationary outer-ring placement from `Items/Sapphire/IceBurst.cs`; emitted `SnowRingFog` and `SnowRing` from `Projectile.Center`; used radial speeds of 15 and 18; retained the existing snow-dust update behavior.
- Diagnostics: the tModLoader build reported 0 compilation errors and 425 warnings.
- Result: the user reported that the particles still did not visibly reach the actual circular edge and that the implementation did not copy the eruption's flame dust behavior.
- Rollback status: superseded in place by the next implementation. The failed approach is recorded here to prevent repeating it.

## Attempt 2: replaced both effects with SmokeDust6

- Subject: IceBurst radial dusts reaching the circular hitbox edge while preserving the separate ring effect.
- Exact changes: replaced the snow-ring and snow-fog emission with five center-emitted `SmokeDust6` particles, copied from `Items/Ruby/Explosion.cs` using speed 13 and scale 3.5; renamed the helper to `SpawnEruptionAccentDust`.
- Diagnostics: source inspection confirmed the copied `SmokeDust6` call matched `Explosion.cs`; the user interrupted before a build or in-game check could run.
- Result: the user clarified that the ring and the center-emitted shrinking snow dust are two separate effects, so replacing both with `SmokeDust6` was conceptually incorrect.
- Rollback status: superseded in place by the next implementation. This approach must not be repeated.

## Omega Shenron review before Attempt 3

- Review scope: prevent another merged implementation of the IceBurst ring and center radial dust effects.
- Required separation: place the snow ring directly on the authoritative circular circumference; emit a separate center snow accent with `SmokeDust6` movement, shrink, and alpha behavior; let only the additional shimmer layer drift beyond the hitbox.
- Required evidence: use `GetCircularHitboxRadius()` for every ring anchor, use an existing snow texture for the new center accent dust, and keep ring placement independent from center velocity and shimmer drift.
- Review outcome: Attempt 3 is materially different from both previous approaches and may proceed. The next implementation must not replace the ring with moving center particles or replace the snow accent with the yellow `SmokeDust6` texture.

## Attempt 3: dedicated snow-textured SmokeDust6 clone

- Subject: preserve the separate edge ring while giving the center snow accent the eruption dust lifecycle.
- Exact changes: added `Dusts/IceBurstSnowDust.cs` with `UpdateType = SmokeDust6` and an attempted `Texture2D` override pointing to the existing `SnowRing` sprite; added direct circumference ring spawning and drifting shimmer particles in `Items/Sapphire/IceBurst.cs`.
- Diagnostics: tModLoader compilation failed with `CS0506`, because this installed version's `ModDust.Texture2D` member is not virtual and cannot be overridden.
- Result: the approach cannot provide a second ModDust type with an existing sprite through that API.
- Rollback status: the invalid clone file is removed and the behavior is being moved into the existing `SnowRing` type with an IceBurst-only marker.

## Attempt 4: separate edge ring, tagged SnowRing accent, and drifting shimmer

- Subject: implement the three visual channels without merging their geometry or textures.
- Exact changes: `IceBurst` now emits a direct 24-sample `SnowRing`/`SnowRingFog` circumference at `GetCircularHitboxRadius()`, emits five center `SnowRing` particles with the `SmokeDust6` spawn and update lifecycle enabled by the `noLight` marker, and adds twelve slowly outward-drifting `IceShimmerDust` particles alongside the original stationary set.
- Diagnostics: tModLoader compilation and packaging completed with 0 errors and 425 warnings. Source inspection confirms the ring uses direct radius placement, the center accent starts at `Projectile.Center`, and the drift layer preserves nonzero velocity in `IceShimmerDust.Update`.
- Omega Shenron outcome: the implementation is materially different from Attempts 1 through 3 and preserves the required separation. No files were edited by the supervisor.
- Rollback status: current implementation retained pending in-game visual confirmation.

## Attempt 5: direct circumference ring

- Subject: preserve the ColdWave-style center-emitted ring while extending it to IceBurst's attack range.
- Exact changes: replaced the prior moving snow-ring particles with 24 `SnowRing`/`SnowRingFog` particles placed directly at `GetCircularHitboxRadius()`, while retaining a separate center snow accent and outward shimmer layer.
- Diagnostics: tModLoader compilation and packaging completed with 0 errors and 425 warnings.
- Result: the user rejected the geometry because the ring must start at the center and move outward exactly like the ColdWaveHitBox effect, not spawn on the circumference.
- Rollback status: superseded in place by the next implementation. Direct circumference placement must not be repeated.

## Omega Shenron review before Attempt 6

- Review scope: prevent another direct-edge placement and restore the exact ColdWave radial-emission geometry.
- Required geometry: every ring dust must be created at `Projectile.Center`; use one `SnowRingFog` emission with positive radial velocity and three `SnowRing` emissions with negative radial velocity, matching `Items/Sapphire/ColdWaveHitBox.cs`.
- Allowed adjustment: change only the velocity-radius calibration so the slowest emission reaches IceBurst's authoritative 400 pixel radius over the 25 active burst ticks. The separate center SmokeDust6-style snow accent and independent shimmer drift must remain unchanged.
- Prohibited repeat: no dust may be positioned directly at `GetCircularHitboxRadius()`.
- Review outcome: the center-emitted ColdWave-pattern implementation is approved. No files were edited by the supervisor.

## Attempt 6: center-emitted ColdWave ring calibrated to IceBurst range

- Subject: make the IceBurst ring start in the center, match ColdWaveHitBox's pattern exactly, and reach the full circular attack range.
- Exact changes: removed all direct circumference placement; `SpawnSnowRingDust()` now uses the ColdWave one-`SnowRingFog` plus three-`SnowRing` loops, `Main.rand.NextVector2CircularEdge`, the original `15f` and `-18f` velocity signs, the original `4f` and `5.2f` scales, and `Projectile.Center` as the spawn position. Its velocity-radius is calibrated from the 400 pixel hitbox radius over 25 active ticks using the slower `15f` fog multiplier. The separate five-particle center SmokeDust6-style snow accent remains separate.
- Diagnostics: source search found no direct ring placement using `GetCircularHitboxRadius()`; `git diff --check` completed without whitespace errors; tModLoader compilation and packaging completed with 0 errors and 425 existing warnings.
- Result: the requested center-emitted geometry is implemented and compiles successfully. In-game visual confirmation remains pending.
- Rollback status: current implementation retained pending in-game visual confirmation. Attempts 1 through 5 remain recorded and are not being repeated.

## Omega Shenron review before Attempt 7

- Review scope: respond to the user's in-game report that Attempt 6's center-emitted ring still stops short of the IceBurst circumference.
- Required preservation: keep every ring particle at `Projectile.Center`; keep the exact ColdWave one-`SnowRingFog` plus three-`SnowRing` pattern, radial-edge randomization, velocity signs, scales, and separate center accent.
- Required correction: compensate for normal dust velocity damping over the 25 active ticks and add only a modest 5 to 10 percent reach margin. No circumference placement or particle-pattern changes are allowed.
- Approved calibration: use `d = 0.99`, the geometric travel sum across 25 ticks, and an `M = 1.08` safety margin. This changes the sphere-radius parameter from approximately `1.0667` to `1.2963`, about a `1.215x` increase, while preserving all ring behavior.
- Required diagnostic: add a one-time displacement log for the first `SnowRingFog` particle at the 25-tick mark, comparing observed travel to the 400 pixel radius plus the safety margin.
- Review outcome: Attempt 7 is approved as a parameter-only correction. No files were edited by the supervisor.

## Attempt 7: damping-compensated extended ring

- Subject: extend the center-emitted IceBurst ring to the full attack circumference after the user reported Attempt 6 was too small.
- Exact changes: kept the ColdWave ring loops, dust types, signs, scales, radial-edge velocity generation, and `Projectile.Center` spawn position unchanged. Replaced the nominal `radius / (15 * 25)` estimate with a geometric damping-compensated travel calculation using `0.99` velocity retention over 25 ticks and an `1.08` reach margin. Added a one-time diagnostic that records the tracked fog particle's displacement after 25 active updates and logs its observed distance, target distance, calibration radius, and pass status.
- Diagnostics: tModLoader compilation and packaging completed with 0 errors and 425 existing warnings. The diagnostic is source-compiled but has not yet produced an in-game log because the game has not been run in this attempt.
- Result: the ring now has approximately 1.215 times the prior velocity-radius calibration while remaining center-emitted and ColdWave-identical in structure. In-game visual confirmation remains pending.
- Rollback status: current implementation retained pending the user's in-game range check. Direct circumference placement and the prior undersized calibration are not being restored.

## Omega Shenron review before Attempt 8

- Review scope: extend the ring again after the user's visual report and add the requested gust size, timing, and late shimmer changes without disturbing the established ring geometry.
- Required ring preservation: every ring particle remains center-emitted; keep exactly one `SnowRingFog` and three `SnowRing` particles, the ColdWave radial-edge velocity generation, original velocity signs, original scales, and no IceBurst accent marker on the ring particles.
- Approved ring correction: apply a bounded `1.20x` multiplier over Attempt 7's calibrated velocity radius. This predicts approximately 518 px of limiting fog travel under the existing damping model, enough to reach the 400 px circumference with visible margin. The displacement diagnostic must remain.
- Approved visual changes: normalize each gust's final post-jitter radius against the hitbox radius and map that value monotonically to larger center scales and smaller edge scales; schedule distinct owner-only gust waves at active ticks 0, 2, 4, and 6; add limited late shimmer waves at active ticks 17, 20, and 23 using the existing limiter and dust behavior.
- Review outcome: Attempt 8 is approved as a materially different parameter and visual-timing correction. No files were edited by the supervisor.

## Attempt 8: extended ring, distance-scaled gusts, and timed visual waves

- Subject: make the ring visibly reach beyond the attack circumference, strengthen center gusts relative to edge gusts, stagger additional opening gusts, and add shimmer activity near the end of the attack.
- Exact changes: increased the ring's calibrated velocity radius by `1.20x` over Attempt 7 while preserving center emission and the exact ColdWave particle pattern. Gust scale now uses normalized distance from the actual circular hitbox after radius jitter, with a 1.35 center multiplier tapering to a 0.55 edge multiplier. Owner-only gusts now spawn in four opening waves at active ticks 0, 2, 4, and 6, for additional temporal layering. The existing initial shimmer population remains unchanged, with three additional six-stationary plus three-drifting shimmer waves scheduled at active ticks 17, 20, and 23.
- Diagnostics: the tModLoader source compiler reported 0 compilation errors and 425 existing warnings before packaging. A compiler-only MSBuild `CoreCompile` target also exited successfully. Full packaging could not complete because `SariaMod.tmod` is locked by an already-running `dotnet` tModLoader process; the attempt returned the existing file-in-use `IOException`. No process was terminated.
- Result: the requested range, gust scaling, early timing, and late shimmer changes are present in source and compile successfully. The packaged `.tmod` could not be refreshed until the running tModLoader process releases the file.
- Rollback status: current source implementation retained. No direct circumference ring placement, ring-pattern replacement, or center-accent merge was introduced.

## Omega Shenron review before Attempt 9

- Review scope: add the bounded chilled WaterBall lifetime and flight visuals, depth-aware frozen-tile shimmer sampling, a small shared shimmer fade extension, and one additional IceBurst gust wave/count increase.
- Repeat-risk assessment: the IceBurst ring geometry, center accent, and established distance-scaled gust logic were preserved; the new WaterBall work was isolated to its derived class plus the required base lifetime hook and read-only tile-glow query.
- Required constraints: cover every base lifetime reset; keep the 240-tick chilled lifetime separate from the 62-tick expiration tail; cap ColdWave-style IceGore3 emission; keep WaterBall shimmers in their own helper; restrict tile shimmer to a fixed 5x5 neighborhood and buried depth 0 or 1; add the explicit active-tick-8 gust wave with modest fixed counts; do not terminate the process holding the packaged mod.
- Review outcome: the corrected Attempt 9 was approved. No files were edited by the supervisor.

## Attempt 9: chilled WaterBall lifetime and flight visuals

- Subject: extend the shimmer fade, shorten IceImbuedWaterBall to about four seconds, add ColdWave-style in-flight ice gore and shimmer effects, attach smaller shimmers to nearby active cold-glow tiles, and add a bounded late IceBurst gust wave.
- Exact changes: added `ActiveLifetimeTicks` to `Items/Sapphire/WaterBall.cs` and routed all base lifetime resets and droplet elapsed-time calculations through it; overrode it with 240 ticks in `Items/Sapphire/IceImbuedWaterBall.cs`; added capped client-only `IceGore3` flight emission with the ColdWave velocity/scale/light values and `IceGoreTrace` source; added bounded flying-ball `IceShimmerDust` waves; added local tile glow plus a fixed 5x5, buried-depth-0-or-1 shimmer sampler through `TileGlowManager.TryGetActiveGlowTile`; increased shared `IceShimmerDust` fade-out from 8 to 12 ticks intentionally; increased fixed gust counts and added active tick 8.
- Diagnostics: `git diff --check` passed. The direct `dotnet msbuild ... /t:CoreCompile` preflight failed before resolving System/Terraria references, confirming it is not a valid standalone target in this tModLoader setup. The required tModLoader compiler then reported 1 error and 425 existing warnings: `Items/Sapphire/IceBurst.cs(302,25): CS0103, The name 'SariaDebug' does not exist in the current context`.
- Result: source compilation failed only because the new IceBurst gust diagnostic lacked the existing `SariaMod.Diagnostics` using directive. No in-game or package verification was reached.
- Rollback status: behavioral changes retained; this is a narrow corrective compile attempt, not a rollback or repeat of any prior ring implementation.

## Omega Shenron review before Attempt 10

- Review scope: correct the single Attempt 9 compiler error without changing behavior.
- Required correction: add only `using SariaMod.Diagnostics;` to `Items/Sapphire/IceBurst.cs`, rerun the required tModLoader compiler, run `git diff --check`, and do not repeat the invalid standalone compiler target or terminate the process that may hold the package.
- Review outcome: Attempt 10 was approved as a narrow, non-repeating compile correction. No files were edited by the supervisor.

## Attempt 10: compile correction

- Subject: resolve the missing diagnostics namespace found in Attempt 9.
- Exact changes: added only `using SariaMod.Diagnostics;` to `Items/Sapphire/IceBurst.cs`.
- Diagnostics: the required tModLoader build completed with 0 compilation errors and 425 existing warnings; `git diff --check` passed. The packaged mod exists at `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod` with size 45,019,766 bytes and a last-write time of 9/13/2026 5:58:33 PM. The prior tModLoader process was no longer present during the final read-only check, and no process was terminated.
- Result: source compilation and packaging completed successfully. No in-game visual verification was performed in this attempt.
- Rollback status: the Attempt 9 behavior remains in source. No earlier IceBurst ring approach was restored or repeated.

## Omega Shenron review before Attempt 11

- Review scope: shorten the chilled WaterBall active lifetime to two seconds and add a chilled-only light-blue visual tint.
- Repeat-risk assessment: the lifetime change is a narrow parameter correction, and the tint is isolated through the existing WaterBall color seam. No IceBurst ring, gust, shimmer-wave, direct-placement, merged-effect, or unsupported dust-state approach is repeated.
- Required constraints: set only `IceImbuedWaterBall.ChilledLifetimeTicks` to `2 * 60`; preserve the `ActiveLifetimeTicks` hook, normal WaterBall lifetime, the separate 62-tick expiration tail, and existing IceBurst timing; apply tint only to `IceImbuedWaterBall` after pulse brightness is calculated; preserve pulse amplitude, hitboxes, particles, and draw timing; do not alter `IceBurst.cs`; run only the required tModLoader build and `git diff --check`.
- Review outcome: Attempt 11 was approved as a narrow lifetime and derived-color correction. No files were edited by the supervisor.

## Attempt 11: chilled WaterBall timer and tint

- Subject: make the chilled WaterBall expire into its existing automatic burst after about two seconds and give the chilled ball a light-blue overall tint.
- Exact changes: changed `Items/Sapphire/IceImbuedWaterBall.cs` `ChilledLifetimeTicks` from `4 * 60` to `2 * 60`; added the `WaterBall.FullyLitTint` virtual color seam with a white default and overrode it in `IceImbuedWaterBall` with `new Color(180, 230, 255)`; updated `GetFullyLitWaterBallColor` to preserve its pulse brightness while applying the derived projectile tint, leaving normal WaterBall output unchanged.
- Diagnostics: `git diff --check` passed. The required tModLoader build completed with 0 compilation errors and 425 existing warnings. The packaged mod was refreshed at `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod`, size 45,019,885 bytes, last-write time 9/13/2026 6:27:13 PM.
- Result: source compilation and packaging succeeded. The chilled active lifetime is now 120 ticks, while the existing expiration tail remains separate and unchanged. No in-game visual timing or tint check was performed in this attempt.
- Rollback status: changes retained. Existing IceBurst, gust, shimmer, gore, and tile-glow behavior was not altered.

## Omega Shenron review before Attempt 12

- Review scope: move chilled WaterBall shimmers outside the ball, extend chilled visuals and Snow2/Cold dusts across startup, active, and expiration phases, tint all droplet/glob paths, shorten the active lifetime to 108 ticks, stop the expiring ball at tiles, and extend the IceBurst ring multiplier to 1.30.
- Repeat-risk assessment: the corrected plan keeps Snow2/Cold emission in one WaterBall-owned path, adds phase-reset cooldowns for the other visual emitters, reuses the existing derived tint seam, and changes only the established ring calibration parameter. It does not repeat the prior direct-edge ring, merged-effect, invalid texture override, or Dust.frameCounter approaches.
- Required constraints: keep Projectile.active and explicit phase gating; preserve the 108-tick active lifetime and separate 62-tick expiration tail; keep the chilled shimmer in a 1.05 to 1.55 rendered-radius annulus with bounded varied scales; enable tile collision only during chilled expiration and stop without killing or bouncing; preserve IceBurst center emission, one fog plus three ring particles, damping, diagnostic, gusts, hitboxes, and damage; run source checks, the tModLoader build, package freshness, and a focused in-game check.
- Review outcome: Attempt 12 was approved. No files were edited by the supervisor.

## Attempt 12: phased chilled visuals, droplet tint, expiration collision, and ring range

- Subject: extend the chilled WaterBall visual effects to startup and expiration, move its shimmers outside the ball with varied sizes, tint its droplets/globs, reduce its active lifetime to 1.8 seconds, stop it at tiles while expiring, and extend the IceBurst ring slightly.
- Exact changes: made the WaterBall-owned Snow2/Cold updater phase-aware across startup, active, and expiration; added explicit IceImbuedWaterBall phase tracking and cooldown resets for gore, shimmers, and frozen-tile shimmers; moved chilled IceShimmerDust to a 1.05 to 1.55 rendered-radius annulus with 0.45 to 1.2 scale variation; applied the existing IceImbued-only tint to attached, released, splash, startup, and expiration droplet/glob visuals; changed `ChilledLifetimeTicks` to `2 * 60 - 12` (108 ticks); enabled tile collision only while expiring and stopped the projectile on expiration-phase tile collision; changed `SnowRingRangeExtensionMultiplier` from 1.20 to 1.30.
- Diagnostics: `git diff --check` passed. The required tModLoader compiler completed with 0 compilation errors and 425 existing warnings. Packaging then failed with `System.IO.IOException` because `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod` was in use by another process. A read-only process check observed dotnet PID 21156; no process was terminated and no packaging retry was attempted. The package file was left in place but was not treated as verified after the lock failure.
- Result: source compilation succeeded, but package freshness and focused in-game verification remain pending until the external lock is released.
- Rollback status: source changes are retained. No IceBurst gust, hitbox, damage, IcyWindVisual, or IceShimmerDust animation changes were rolled back or repeated.

## Omega Shenron review before Attempt 13

- Review scope: correct the reported expiration tile-overlap behavior and add bounded emission controls for IceGore3, IcyWindVisual, IceBurst dust, and chilled WaterBall dust.
- Repeat-risk assessment: the collision work adds a new bounded full-rectangle separation path and does not repeat any earlier ring, dust-texture, or shimmer-animation approach. The emission controls are scoped budgets and active-instance tracking, not changes to the established visual geometry or timing.
- Required constraints: resolve against the complete 88x88 projectile rectangle using the pre-collision direction, use finite one-pixel steps with fallback directions and a failure diagnostic, preserve the expiration tail and active release behavior, keep at most one active IceGore3 per chilled WaterBall source, allow exactly 138 resident gusts for two complete 69-gust bursts, allow 106 IceBurst opening-frame dust reservations, and keep a separate 18-slot chilled WaterBall dust budget. Verify the source build and stop if the package lock recurs.
- Review outcome: Attempt 13 was approved as a genuinely different, bounded correction. No files were edited by the supervisor.

## Attempt 13: collision separation and scoped visual budgets

- Subject: push a chilled WaterBall out of solid tiles during expiration instead of only stopping its velocity, while bounding overlapping cold visuals without changing ordinary single-burst output.
- Exact changes: added `TryPushProjectileOutOfSolidTiles` to `Items/Sapphire/IceImbuedWaterBall.cs`. It checks the full 88x88 projectile rectangle with Terraria's solid-tile collision routine, walks backward along the pre-collision velocity in bounded one-pixel steps, tries horizontal, vertical, and cardinal fallbacks, verifies a clear position before applying it, and logs only successful corrections or the first unresolvable overlap. The same resolver is used by the existing active inner-tile transition and the expiration `OnTileCollide` path. Added an active `Gore` reference so each chilled WaterBall suppresses a second `IceGore3` while its first is alive, while retaining the existing total ceiling and ColdWave spawn behavior. Added a centralized 138-instance `IcyWindVisual` cap, matching two complete bursts at the current 69 gusts per burst, and gated every IceBurst gust spawn through it. Added separate limiter budgets in `VisualDustLimiter`: 106 IceBurst dust reservations per update and 18 chilled WaterBall reservations per update. Routed IceBurst ring, center, and shimmer dusts, plus chilled WaterBall Snow2/Cold, ball shimmer, and frozen-tile shimmer emissions through their scoped budgets, which still use the half-pool safety check.
- Diagnostics: `git diff --check` passed. The required tModLoader build compiled the source with 0 errors and 425 existing warnings. Packaging then failed with the exact existing file-lock error, `System.IO.IOException: The process cannot access the file 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod' because it is being used by another process.` A read-only process check observed `dotnet` PID 18352. No process was terminated and no packaging retry was attempted.
- Result: the requested collision resolver and scoped limiter changes are present and source-compiled. The refreshed package cannot be treated as verified while the external lock remains, and focused in-game checks for single, double, and triple bursts, gore suppression, and tile separation are still pending.
- Rollback status: source changes are retained. The established IceBurst ring geometry, gust schedule and scaling, hitbox, damage, chilled WaterBall lifetime, tint, shimmer placement, and normal WaterBall behavior were not rolled back or repeated.

## Omega Shenron review before Attempt 14

- Review scope: remove all active chilled WaterBall tile collision behavior and retain only a final-phase circular contact stop.
- Repeat-risk assessment: this is a rollback of the Attempt 13 full-rectangle push-out and `tileCollide` phase switch, not another separation algorithm. The final check is passive, occurs only after the existing expiration burst boundary, and does not move the projectile or trigger an earlier burst. Active target steering was retained without its tile probes so no flight-time tile handling remains.
- Required constraints: keep `Projectile.tileCollide` false in every phase; remove the active inner-tile transition, rectangle push-out, and `OnTileCollide` path; expose the existing `expirationBurstStarted` state from `WaterBall`; call the final check only after `base.AI()` and only on lifecycle authority; use `HitboxRadius * Projectile.scale`; zero velocity once with a guarded diagnostic; preserve Attempt 13 gore, gust, and dust limits; run source audits, `git diff --check`, and the required tModLoader build. If packaging is locked, record the lock and do not terminate a process or retry.
- Review outcome: Attempt 14 was approved as a genuinely different rollback and lifecycle-boundary correction. No files were edited by the supervisor.

## Attempt 14: final-phase circular tile contact

- Subject: let the chilled WaterBall pass through tiles during flight and eruption, then stop it only when its circular hitbox touches a non-passable tile during the final expiration phase.
- Exact changes: exposed `WaterBall.IsExpirationFinalPhase` from the existing `expirationBurstStarted` flag; moved the only chilled WaterBall tile contact call to immediately after `base.AI()` and `UpdateReleaseCollisionState()`; kept `Projectile.tileCollide = false` in the release-state updater; removed the active `TryHandleInnerTileCollision` path, swept inner-tile helpers, full-rectangle `Collision.SolidCollision` push-out, and `OnTileCollide` override. The final check uses `HitboxRadius * Projectile.scale` with the projectile's circular hitbox center, sets velocity to zero once, preserves the expiration tail, and logs the first final-phase stop. Removed tile probes from target course correction while preserving target movement correction. Attempt 13's active gore cap, gust cap, and scoped dust budgets remain in place.
- Diagnostics: the first required tModLoader compile reported `IceImbuedWaterBall.cs(172,17): error CS0103` because the call-site typo used `IsFinalExpirationPhase` instead of the declared `IsExpirationFinalPhase`. The call was corrected to `base.IsExpirationFinalPhase`, then the required build completed with 0 compilation errors and 425 existing warnings. Packaging succeeded and refreshed `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod` at 45,022,039 bytes, last-write time 9/13/2026 7:56:39 PM. `git diff --check` passed; its LF-to-CRLF notices were existing working-copy normalization warnings.
- Result: the source compiles and the packaged mod was refreshed. Source audits show no `tileCollide = true`, `Collision.SolidCollision`, `OnTileCollide`, active swept inner-tile collision, or push-out helper in `IceImbuedWaterBall.cs`. No focused in-game collision check was performed in this attempt.
- Rollback status: Attempt 14 collision changes are retained. The Attempt 13 emission limiters and unrelated chilled visual behavior remain retained. The Attempt 13 rectangle separation behavior was removed as requested.

## Omega Shenron review before Attempt 15

- Review scope: restore the chilled WaterBall's main released-flight response to solid tiles while avoiding the rectangular tile-collision bump and preserving the separate final-phase stop.
- Repeat-risk assessment: literal `Projectile.tileCollide`, `OnTileCollide`, `TileCollideStyle`, `Collision.SolidCollision`, rectangle overlap, push-out, or a reused Attempt 13 resolver would repeat the rejected rectangular behavior. A manual circle contact test using the existing inner radius is a genuinely different implementation.
- Required constraints: keep `Projectile.tileCollide` false in every phase; test only the released active-flight phase; use the circular inner radius and the shared circular intersection geometry; check the current and next circle positions; stop at the current position without moving, pushing, bouncing, changing Y, or triggering an early IceBurst; preserve target movement correction, NPC touch handling, final-phase contact, and lifecycle authority; add one-shot active-contact diagnostics; run source audits, `git diff --check`, and the required tModLoader build.
- Review outcome: Attempt 15 was approved only as a manual circular contact implementation. No files were edited by the supervisor.

## Attempt 15: active-flight circular tile contact

- Subject: make the main released chilled WaterBall respond to solid tiles again, using its circular inner hitbox without the upward bump or position correction caused by Terraria's rectangular tile-collision path.
- Exact changes: added a `Vector2` center overload to `CircularHitboxUtility.Intersects`, with the existing rectangle overload delegating to it. Added `TryHandleActiveFlightTileContact` to `Items/Sapphire/IceImbuedWaterBall.cs`; it runs only during the released active phase on lifecycle authority, tests the current center and the next center against non-passable solid tiles using `InnerCollisionRadius * Projectile.scale`, zeroes velocity at the current position, and starts the normal expiration sequence. The active test runs before NPC touch handling so one collision transition owns the tick. Added a one-shot diagnostic recording the phase, inner radius, current/next contact result, and velocity before stopping. Kept `Projectile.tileCollide = false` in every phase and left the separate post-`base.AI()` final-phase `HitboxRadius` stop unchanged.
- Diagnostics: `git diff --check` passed with the existing LF-to-CRLF normalization notices. The required tModLoader build completed with 0 compilation errors and 425 existing warnings. Packaging succeeded and refreshed `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod` to 45,022,632 bytes, last-write time 9/13/2026 8:56:29 PM. The source audit found no `tileCollide = true`, `OnTileCollide`, `TileCollideStyle`, `Collision.SolidCollision`, rectangular push-out, or direct `Projectile.Center` correction in `IceImbuedWaterBall.cs`.
- Result: source compilation and packaging succeeded. Main-flight tile contact now uses the circular inner radius and stops the projectile in place before its normal expiration tail, without enabling Terraria's rectangular collision response. No focused in-game collision check was performed in this attempt.
- Rollback status: changes are retained. Attempt 14's final-phase-only circular stop, Attempt 13's visual limiters, and the existing IceBurst and chilled visual behavior remain in source. No rectangular collision or push-out approach was restored.
