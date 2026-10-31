# Ice WaterBall emission failure ledger

Subject: match ColdWaveCenter's continuous IceGore3 emission while preserving the resolved hidden-ascent and fade-on-descent behavior.

## Attempt 1: two rolls gated by projectile update index

- Exact changes: removed the one-active-gore reference, 24-total cap and suppression message; added two independent NextBool(7) rolls and a guard requiring Projectile.numUpdates == 0; kept the existing velocity, scale, light, appearance registration and visual lifecycle phases.
- Diagnostics: compilation, installation and source assertions passed. All 14 gore physics/visibility regression tests passed, but those tests did not exercise projectile scheduling or the emission method.
- Result: FAILED. The user reports no pieces at all. The September 14 runtime log repeatedly reports IceWaterBallVisuals with iceGores=0 while other visual phases run.
- Confirmed cause: the installed tModLoader.dll Projectile.Update sets numUpdates=extraUpdates at IL_0076, checks numUpdates>=0 at IL_1926, decrements at IL_0089, and only then calls AI at IL_0455. A WaterBall with extraUpdates=0 therefore reaches AI with numUpdates=-1, so the new guard rejected every update.
- Rollback status: retained pending the evidence-based correction below. No changes to shared gore opacity, lifetime or collision are needed.

## Review before Attempt 2

- Whis supervision requested to prevent another source-only test from missing actual engine scheduling. The old gore lifetime/alpha subject was explicitly resolved by the user and is not being repeated. This emission subject has one failed implementation so far.
- Candidate: use a per-projectile Main.GameUpdateCount stamp to allow two rolls once per real game tick, independent of numUpdates. Add bounded scheduling, attempted-roll, allocation-failure and successful-spawn diagnostics. Exercise the compiled emission method with the installed engine's update index, repeated calls within one tick, additional updates, server mode and more than 24 simultaneous pieces.
- Separate requested feature: add a Testing Staff choice that emits one real IceGore3 with normal launch/fade/collision, without WaterBall or random emission gating.

## Attempt 2 verification fixture diagnostics

- Fixture setup 1: the original 14 physics checks passed, then the emission fixture stopped before running the projectile because ModProjectile.Projectile has no setter. Exact diagnostic: ArgumentException, Property set method not found, at the fixture's projectile binding. Installed metadata confirms Projectile delegates to ModType<TEntity>.Entity, which has the protected setter. Bound the fixture through Entity instead. No production behavior was changed for this fixture correction.
- Fixture setup 2: the first actual Projectile.Update stopped in UpdateEnchantmentVisuals before AI with a NullReferenceException. Installed IL reads Main.player[owner].frostBurn before the AI call; the headless fixture had not created a player. Added an in-memory Player at index 0. No production behavior changed, no world or saved player was loaded.
- Fixture setup 3: all 120-tick extraUpdates=0 emission checks passed, including the negative control for the old guard. The extraUpdates=1 fixture stopped between AI calls because the dummy owner was inactive. Installed Projectile.Update IL_05ac through IL_05c0 kills a projectile owned by an inactive player. Activated the in-memory owner and explicitly set dummy penetrate=-1 like WaterBall. Added state details to the fixture's early-exit diagnostic. No production behavior changed.

## Attempt 2: game-tick emission and independent staff test

- Exact production changes: replaced the numUpdates guard with an instance-owned Main.GameUpdateCount stamp initialized to ulong.MaxValue. The client performs two independent one-in-seven rolls once per eligible tick, regardless of extraUpdates. Kept all existing visual phases, launch values, fade, lifetime and collision. Added roll and unsuccessful-allocation counters, a first-eligible-update diagnostic, a first-live-spawn diagnostic, and counters in the existing flight summary. Inactive/null allocations do not increment the live spawn count.
- Separate feature: Testing Staff appends IceGore3 (single piece) after the existing 12 entries, preserving prior indices and saved names. One left-click spawns one normal piece at the cursor with the standard upward launch and appearance registration. Auto-repeat and default projectile firing are disabled for this selection. The menu explains the hidden ascent and unused speed/damage settings. Each deliberate use reports success/failure in chat and a detailed TestingStaffIceGore3 log entry with the actual slot and gore state.
- Executable verification: all 14 original actual Gore.Update physics/visibility checks and 19 new emission checks passed. The latter run installed Projectile.Update with an AI callback into the compiled emitter and an in-memory allocator detour. For each extraUpdates value 0, 1 and 2, 120 ticks yield exactly 240 forced-success rolls and 240 retained live fixture allocations; duplicate same-tick calls emit nothing more, server mode emits nothing, allocation failures are counted separately, launch values/alpha are preserved, and the old index guard fails its negative control. The test prints assembly identities and is bounded to 30 seconds. The compiled DLL and tested copy have identical SHA256 hashes.
- Limits: forced rolls and fixture allocations are not a graphics-device allocation or a client visual test. The 14 actual gore physics checks separately cover fade and collision. Natural in-game density, staff interaction and on-screen rendering await user verification.
- Static verification: staff single-allocation, cursor, no-repeat, no-default-projectile, registration and diagnostic assertions passed. git diff --check passed.
- Build/install: restore and compilation succeeded. Authorized packaging completed successfully and installed SariaMod.tmod at September 14, 2026 17:59:53 local time, size 45,209,831 bytes. Final packaging command used WarningLevel=0 without changing project warning settings.
- Whis final review: evidence supports the scheduling correction, fixture fixes were not further product attempts, and no repeated failed production approach is present. Stop expanding the fixture. No Omega Shenron escalation is required at one failed production implementation.
- Result and rollback status: Attempt 1's faulty index guard is replaced, Attempt 2 is retained and installed. Awaiting user visual confirmation. No branches, commits, pushes, process termination or saved-world edits.
