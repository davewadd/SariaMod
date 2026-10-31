# IceGore3 setup lifetime failure ledger

## Attempt 1: visual fade without lifetime protection

- Subject: keep IceGore3 invisible during launch and fade it in at the start of descent.
- Exact changes: added generation-scoped visual opacity state in `Gores/FrozenGoreSystem.cs`; applied the opacity to the vanilla alpha fallback, the custom frozen-gore body draw, the glow draw, and both lighting paths; latched descent when `velocity.Y` became positive and used a 20-tick fade.
- Diagnostics: the required tModLoader build and package step completed with 0 errors and 120 existing warnings; `git diff --check` passed. No in-game visual check was available.
- Result: the visual behavior was implemented, but it did not change Terraria's independent gore `timeLeft` countdown. A rising gore could therefore expire while still invisible.
- Rollback status: superseded by the lifetime-protection attempt. The visual fade behavior remains part of the current implementation.

## Attempt 2: stateless setup timer refresh

- Subject: prevent IceGore3 from expiring before descent while allowing cleanup under gore pressure.
- Exact changes: added `ApplyIceGore3SetupLifetime` to refresh `timeLeft` to at least 300 while `velocity.Y <= 0`; released the protection at the existing 448-active-gore safety ceiling; cached the active-gore count once per update tick; set `timeLeft` to 1 when the ceiling was reached.
- Diagnostics: source inspection and supervisor review found that the timer could be refreshed forever if a gore never reached positive Y, could revive a timer another system had reduced to 0 or 1, and did not include outstanding IceGore child reservations in the cached pressure check.
- Result: rejected as unsafe before final delivery because the protection was not generation-scoped or one-way.
- Rollback status: superseded in place by the corrected generation-scoped implementation. No files were reverted to the pre-fade behavior.

## Supervisor review before Attempt 3

- Review scope: prevent an indefinite timer-refresh loop, timer revival after explicit retirement, and same-tick capacity oversubscription.
- Required correction: bind the lifetime policy to the existing gore generation state, release it permanently on descent, capacity pressure, a pre-expired timer, or a hard setup timeout, and include `reservedIceGoreChildSlots` in the capacity decision.
- Review outcome: the corrected approach is materially different from Attempt 2 and may proceed.

## Attempt 3: generation-scoped setup lifetime protection

- Subject: keep rising IceGore3 instances alive long enough to become visible without allowing hidden gores to accumulate indefinitely.
- Exact changes: added one-way lifetime fields to `IceGore3VisualState`; moved first lifetime initialization into the state-aware policy so a timer at 0 or 1 is never revived; refreshes the 300-tick lifetime only while the gore is still rising, below the existing safe ceiling, and within a 600-tick maximum setup window; permanently releases protection when descent begins or when the active count plus reserved child slots reaches the 448-gore ceiling; capacity release reduces the timer to 1 so normal vanilla cleanup proceeds; invalidates the cached count on gore creation.
- Diagnostics: tModLoader source compilation and packaging completed with 0 errors and 120 existing warnings; `git diff --check` passed. The supervisor review confirmed that the protection is one-way and that the existing tracked-gore recursive cleanup path is not bypassed. In-game visual verification remains pending.
- Result: current implementation retained.
- Rollback status: retained in source. Attempts 1 and 2 remain recorded and are not being repeated.

## Attempt 4: runtime verification of the generation-scoped protection

- Subject: verify that the protected IceGore3 instances become visible after their upward setup phase.
- Exact changes: no additional behavior changes were made for this verification pass.
- Diagnostics: the latest `SariaModLogs/debugsaria.txt` records repeated `SOURCE_EVENT` and `GORE_CREATED` entries for gore type 1278 from `IceImbuedWaterBall.AI.IceGore3`, confirming that the spawn path is active. The current implementation has no per-gore update or draw-state diagnostic, so the log cannot distinguish a permanently hidden state from a renderer-path problem.
- Result: the user reports that the IceGore3 instances are still not visible in-game. The current behavior is not accepted and requires focused runtime update/draw diagnostics before the next correction.
- Rollback status: current source is retained pending a new supervisor-reviewed approach. No earlier visual or lifetime approach was restored.

## Supervisor review before Attempt 5

- Review scope: explain why type 1278 creation is present while every IceGore3 remains invisible, and prevent another equivalent pre-physics velocity-only correction.
- Review outcome: Omega Shenron identified the pre-physics `velocity.Y > 0` check as the strongest hide-loop cause. The next attempt must observe post-physics position movement or use a finite launch fallback, and must add bounded update and draw diagnostics. The reviewer also flagged the custom renderer's texture lookup as a secondary risk to measure, not assume away.

## Attempt 5: post-physics descent detection and visibility diagnostics

- Subject: restore IceGore3 visibility while preserving hidden setup, descent fade, and bounded lifetime protection.
- Exact changes: tracked each generation's previous position and latches descent when the current pre-update state has nonnegative vertical velocity, the prior vanilla update moved the gore downward, or the 300-tick finite setup fallback is reached. Descent remains one-way and still revokes setup lifetime protection. Added one-time-per-generation `UPDATE`, `DESCENT`, and `DRAW` diagnostics capped at 256 records, including generation, velocity, position delta, lifetime state, registration, screen culling, and gore texture load state.
- Diagnostics: `dotnet build SariaMod.csproj --no-restore` completed successfully with 0 errors and 120 existing warnings. `git diff --check` passed. The runtime log has not yet been collected after this build, so in-game visibility verification is pending.
- Result: FAILED in the user's next in-game reproduction. The 21:07:56 to 21:08:39 runtime diagnostics contain 128 initial DRAW records, 128 initial UPDATE records and no DESCENT records. The first update writes alpha=255 with timeLeft=300 and only 2 to 7 active gores, despite onScreen=True, textureLoaded=True and appearanceRegistered=True. The earlier descent-condition explanation was not established by the evidence.
- Rollback status: retained pending Attempt 6. The forced-visible fallback and persistent alpha assignment are to be removed.

## Evidence and supervisor review before Attempt 6

- Installed runtime evidence: read the actual installed `C:/Program Files (x86)/Steam/steamapps/common/tModLoader/tModLoader.dll` using its bundled Mono.Cecil. `Terraria.Gore.Update` calls `ModGore.Update` at IL_0020. At IL_2146 it reads gore.alpha, compares with 255, then at IL_2154 sets gore.active=false when alpha is at least 255, independently of timeLeft. All previous attempts wrote alpha=255 during hidden setup, causing first-update deactivation.
- Candidate: keep setup opacity out of persistent engine alpha. Use the existing custom body's/glow's opacity and a ModGore.GetAlpha draw-only fallback, including suppressing the draw before first update. Retain vanilla Update and collision. Require positive velocity or observed downward movement to start fade, remove zero-velocity and forced-visible fallback. Keep one-way setup protection and count pressure release. Add regression verification against the installed engine and bounded post-update/visible-draw diagnostics.
- Omega Shenron review: full updated ledger read and Attempt 6 approved. Separating visual opacity from engine alpha addresses the confirmed deactivation path and is distinct from prior attempts. The installed-engine evidence supersedes the earlier descent-timing hypothesis. Require read-only GetAlpha (including birth and temporary suppression), strict downward motion, vanilla physics, one-way protection, no revival, and bounded regression/diagnostic verification.

## Attempt 6: rendering opacity independent of engine retirement alpha

- Exact changes: removed the setup alpha assignment from IceGore3.Update. Added a read-only GetAlpha draw fallback that is transparent before descent and respects the custom draw hook's temporary suppression. Kept shared opacity for frozen body/glow and lighting. Removed zero-velocity and 300-tick visibility fallback triggers. Added POST_UPDATE survival/retirement records and VISIBLE_DRAW confirmation with source rectangle, within the existing 256-entry cap.
- Diagnostics and result: `dotnet run --project Tests/IceGore3RuntimeHarness.csproj --no-restore -v:q` passed all 14 regression checks using the installed Gore.Update and compiled SariaMod.dll with an in-memory tile grid and plain vanilla physics type index. Negative control reproduces alpha=255 killing a gore with time remaining. Positive checks cover invisible birth and ascent, survival, actual descent, partial then full 20-update fade, temporary draw suppression, real tile collision, eventual retirement, zero-velocity invisibility, no timed reveal, pressure release at 448, permanent revocation, and no revival of timeLeft=1. This does not render the custom sprite on a graphics device or replace a client visual check.
- Build: compilation succeeded with the existing warnings. Initial package attempt failed because the running game held SariaMod.tmod open; a second run with full packaging output confirmed the IOException and no source compile error. After the user closed tModLoader, `dotnet build SariaMod.csproj --no-restore -v:minimal -p:WarningLevel=0` successfully packaged the mod. Warnings were suppressed only in that final verification command, not by a project change.
- User visual confirmation: RESOLVED. The user confirmed "ok so this works" after loading Attempt 6. Their follow-up concerns the projectile's separate one-active-gore spawn limit. No further movement, collision, spawn-rate, texture, or rendering-order changes were made for the visibility fix.
- Omega Shenron final review: complete final ledger read. Attempt 6 did not repeat a prior failed product approach; harness initialization and file-lock corrections only affected verification. All 14 engine checks and successful packaging are recorded. Supervisor review of this attempt complete; overall subject remains unresolved until user visual confirmation.
- Rollback status: current candidate; no reactivation or reset of expired engine alpha/timeLeft was introduced.

## Attempt 6 verification harness setup record

- Harness setup 1: direct startup used legacy Tile[,] and mutable GameUpdateCount assumptions. Compiler rejected these before engine tests ran. Installed metadata inspection confirmed Tilemap, private UInt16 dimensions constructor, tile value handles, and the private uint _gameUpdateCount backing field. Replaced the fixture initialization with those installed APIs.
- Harness setup 2: direct access to the Tilemap constructor and mutation through its indexer were inaccessible. Compiler diagnostics identified constructor visibility and value-return mutation. Switched only test setup to reflection construction and a local Tile handle. No production behavior changed.
- Harness setup 3: first engine initialization threw ArgumentNullException from Main's static constructor because Program.SavePath was unset. Inspected the actual initializer and initialized Program.SavePath/SavePathShared to the temporary directory in the test process. No save files were opened or written.
- Harness setup 4: engine tests reproduced the original deactivation and verified corrected upward survival, then hit an uninitialized Lighting._activeEngine at descent. Inspected Lighting initialization and selected its real Color mode in test setup. All 14 checks then passed. Production lighting code was not stubbed or changed.
- Rollback status: obsolete fixture assumptions superseded. Final harness retained under Tests, which is excluded from the mod compile and package by existing project settings. Runtime product correction remained unchanged throughout harness setup.
