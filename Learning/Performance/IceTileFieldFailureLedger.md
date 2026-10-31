# Local ice-tile fields, work and failure ledger

## Scope and supervision

- User confirmed the preceding snowfall tuning works. New request: replace the old blue ice-tile effect with a white/light-blue version of RovaBeam's tile-shaped heat coating and 2-to-4-pixel contour, separate anchored local fields rather than one owner-wide projectile, structure edges outside a central full-tile exception, sparse icy dust, moderate temporary snow buildup, and a slight white screen overlay inside the areas.
- User then explicitly approved contact damage/chill for enemies, with the existing frozen buff after three hits, and added nearby-player IceLoop ambience using the existing managed-loop method. No player/PvP damage or permanent world-block replacement was requested.
- Whis supervises loop prevention and final review. Bulma owns the ice renderer partial, Piccolo the per-field server combat controller and contact-counter verification, and Trunks the managed audio integration. Main owns field state, caller integration, compatibility facade and field/geometry regression checks.
- No failed production implementation attempts have occurred yet. The source changes below are the first integrated implementation. Omega Shenron is not required at this point.

## First implementation

- Replaced TileGlowManager's active tile renderer/update/particle dictionary with a small compatibility facade. Its existing frozen-gore color function is retained unchanged. Radius and single-tile legacy calls create cosmetic-only bounded areas, never authoritative damage from an old visual packet.
- Added IceTileFieldSystem with independent integer handles and fixed centers. Source motion outside its anchor neighborhood creates a new patch; radius grows only locally, at most 600 pixels. Duration is capped at 1800 ticks, retaining callers' normal 1500-tick duration. At most 64 fields and 32768 tracked field-tile entries. Capacity rejects new patches without evicting active fields.
- Edge eligibility uses the same heat terrain/platform/door rules and actual structure geometry. Fully buried eligible tiles are included only within min(64 pixels, radius / 4). Tiles are rescanned when an area grows and periodically, with at most one background rescan per tick. Drawing aggregates unique visible tiles by maximum intensity/snow amount, not additive overlap.
- Snow builds over 180 ticks to at most three pixels inside exposed top surfaces. The outer contour keeps heat's original wave, thickness and atlas opacity profile with a cold palette. No tile type, wall, save or collision geometry is changed.
- Ambient snowfall uses the approved weighted SnowfallDust helper, at most one attempt per field per 24 ticks and one globally per 6 ticks. Shimmers use the cold dust limiter, at most one per field per 90 ticks and globally per 12 ticks. Only visible fields are considered. White overlay caps at 0.06 opacity, uses maximum area strength, and eases out after leaving.
- ColdWaveHitBox, IceBurst and IceImbuedWaterBall retain a field handle. WaterBall's field update occurs before its client-only visual guard so the server sees authoritative terrain too. Other projectile visuals/gameplay remain intact.
- Each damaging field gets its own fixed-area server/SP IceTileField helper, never an owner-wide union. Damage copies heat's source-damage/5 rule with minimum 1. Exact tile/half/slope/platform contact has a four-pixel allowance. A per-NPC contact cooldown is shared across overlapping fields; only actual positive-damage hits count, with EnemyFrozen on every third qualifying hit for non-bosses. Existing freeze preservation and real-owner loot credit are retained. Clients cannot deal this damage.
- IceFieldAudio uses one FadingSoundPlayer.PlayManaged loop per local listener, tracks nearby actual affected tiles within 240 pixels, caps base target volume at 0.35, fades on leaving, and relies on LoopingSoundManager for focus/world/mod cleanup. The new Sounds/IceLoop.wav exists and is 359914 bytes.

## Pre-verification review adjustments

- Harmonized field eligibility and renderer eligibility after spotting that the initial field predicate admitted furniture the heat renderer would not draw. Doors retain the heat renderer's texture-shaped coating instead of a rectangular fill/contour/snow cap. This was caught during integration, before runtime verification.
- Piccolo identified that matching AI values alone did not authenticate a damage helper. Added IsAuthoritativeController requiring the field's registered Projectile reference plus slot/type/owner/field checks. All damage/collision/hit hooks now use it, and OnHitNPC rechecks live tile contact before changing the counter. No remote exploit is claimed; the missing source boundary was corrected during review.
- Two editing operations were rejected without changing the old manager: apply_patch disallowed delete/add of the same file in one patch, then a whole-file context replacement did not match. Replaced the exact scoped file using separate apply_patch delete/add operations with the old text and unchanged gore palette retained in tool-session storage. These were editor-operation failures, not failed behavior implementations.

## Verification fixture corrections

- First new-test compile reported CS1612 on Tilemap indexer property assignments. Changed only the fixture to keep a local Tile value before changing its backed properties, matching the installed 1.4.3 Tilemap API. Production source compiled successfully.
- The next run passed all 97 prior regressions, then stopped in fixture Reset at a null Main.GameViewMatrix. The headless fixture had not created the view matrix normally initialized by the client. Added a SpriteViewMatrix fixture initialization before zoom-dependent field checks. No production behavior changed for either setup correction.
- The installed SpriteViewMatrix constructor requires a GraphicsDevice argument (CS7036), unlike a parameterless matrix. The geometry-only fixture supplies null and accesses only Zoom, not graphics-dependent transforms or drawing.
- The separate contact fixture initially qualified SlopeType under Terraria.Enums (CS0234). Corrected only that fixture to the installed Terraria.ID.SlopeType namespace. Production code was already using the installed type.

## Result

- Compilation succeeded. Integrated executable verification and final review are in progress. No install or in-game visual/audio verification is claimed yet. Existing unrelated dirty edits are preserved, with no branch switch, commit or push.
- The initial integrated runtime pass now succeeds: all 97 previous regressions plus 36 new field/geometry checks (133 total). New checks cover buried core versus exposed edges, fixed anchors and separate casts, overlap deduplication, bounded snow accumulation, nearby-tile audio source/expiry, terrain edits, independent expiry, caps/invalid inputs, world cleanup, exact half-block/slope contact, dedicated-server terrain state, client rejection, and overlay entry/exit. Three-hit/controller identity tests are being added separately. No production correction was needed for these 36 checks.

## Final executable and installation result

- All 160 checks pass: 97 existing regressions, 36 new area/terrain checks and 27 new contact/controller/buff checks. The latter call the actual compiled combat hooks, installed NPC.GetGlobalNPC and NPC.AddBuff with in-memory entities; they do not simulate a complete network session or StrikeNPC damage pipeline.
- Verified registered-controller identity, rejection of copied AI values and stale/reused slots, altered field/owner/network-owner values, no client damage, no hit-count/credit/chill from forged callbacks, exact field damage/owner credit, zero-damage rejection, and shared 60-tick cooldown across overlapping fields from different owners.
- Accepted hits at ticks 1020, 1080 and 1140 apply no early hard freeze and apply the actual EnemyFrozen buff on the third hit, with the real freeze initiator. Bosses remain hard-freeze immune. Later cold contact preserves an existing freeze; SetDefaults/OnSpawn and new NPC instances clear the count and cooldown.
- IceLoop asset header is standard PCM mono 44100 Hz, 16-bit WAV. Audio source selection and expiry are covered by the core checks; actual playback, volume and rendered appearance still require an in-game check. No GPU-rendered, audible or multiplayer-session verification is claimed.
- Restore, compilation and authorized packaging/install succeeded. SariaMod.tmod installed at September 14, 2026 19:28:50 local time, size 45,503,838 bytes. The installed-build and tested DLL hashes match: SHA256 89358002FA13DE574A1E8C764C6FCCAC168D8A0B712B853536C796AEF1FD04E4. git diff --check passes.
- Result and rollback status: first implementation retained and installed, no failed production attempt. Existing unrelated modifications, the user's IceLoop asset and approved snowfall behavior were preserved. No process was terminated, no game save edited, no branch switched and no commit/push performed.

## Failed implementation attempt 1: refresh scheduling at full capacity

- Whis's final source review identified starvation in the first-overdue background scan: with 64 fields and a 60-tick interval, fields at the start become overdue again before the last four receive their first refresh. This was outside the earlier 160 checks. The preceding installed build is therefore not the final corrected build.
- Added a focused executable regression and console diagnostics: create 64 independent fields over one tile at tick 1000, add an adjacent eligible tile, then run the actual system update for ticks 1060 through 1123. Require every field's scan timestamp to advance and every field to contain the new tile. Failure diagnostics print refresh count, oldest scan, field ID, tile count and expiry.
- Negative control against the first implementation failed as predicted. The last four field IDs (136 through 139 in this run) still contained only the original tile, while preceding refreshed fields contained both. The failure was in production scheduling, not terrain geometry or the test fixture.
- Rollback status: replacing only first-overdue selection; no rollback of renderer, combat, audio or validated area behavior. One failed production attempt is recorded. The two-failure threshold for Omega Shenron is not reached.

## Attempt 2: oldest-overdue refresh selection

- Choose the field with the oldest LastTerrainScan among all overdue fields, then refresh only that field. This preserves the one-rescan-per-tick limit but gives never-refreshed fields priority over a recently refreshed field becoming overdue again.
- Whis identified the distinct scheduling correction and explicitly reported no other must-fix findings. Pending final regression run and replacement package verification.
- Verified result: all 161 checks pass (14 gore, 64 snowfall, 19 WaterBall, 37 ice-field and 27 contact/buff checks). The new scheduling probe reports refreshed=64/64 and oldestScan=1060; every field includes the newly added terrain.
- Corrected package installed successfully at September 14, 2026 19:34:08 local time, size 45,503,902 bytes, replacing the earlier build. Tested and packaged-build DLL hashes match: SHA256 961A935CA9C269AC776DAD9A99B92083716BCC08F3561B593256BE0EBB180FCF. git diff --check passes.
- Attempt 2 retained and installed. Whis's sole must-fix finding is resolved by the targeted executable regression; no further scope or tuning changes were made. One failed implementation remains in the subject history, so Omega Shenron was not required. In-game rendering/audio and an actual multiplayer play session remain unverified.

## Attempt 2 rejected in-game and user-requested rollback

- User reported many issues with the installed change and explicitly requested undoing it. No individual symptoms were supplied and no root cause is inferred. This makes Attempt 2 a second failed implementation outcome despite its passing headless checks. The previously approved snowfall tuning remains out of rollback scope.
- Whis supervises rollback scope and loop prevention. Omega Shenron read the complete ledger plus this new user report before rollback and approved the anti-repeat review: a full rollback has not been attempted before, is not equivalent to the initial implementation or scheduling correction, and follows the user's request rather than attempting another repair.
- Saved a recovery-only snapshot of all fourteen scoped source/test files before editing at C:/Users/david/.codex/visualizations/2026/09/14/01a09d3d-517b-7b22-bf00-8967ba168107/IceTileField-rejected-source-backup.json. Existing files in that snapshot also contain earlier work and must not blindly overwrite future changes.
- Restored TileGlowManager from the exact pre-overhaul tool-session snapshot, after verifying its current facade still matched the original replacement. Reversed only field handles and field calls in ColdWaveHitBox, IceBurst and IceImbuedWaterBall, restored the WaterBall client-only visual ordering, and removed IceTileField from freeze preservation.
- Removed the five feature-owned production files and two feature-only test files, all retained in the recovery snapshot. Removed only those two test includes/calls from the existing harness. No changes to Rova heat, the shared looping audio system, approved snowfall, the user's IceLoop.wav, unrelated work, or historical ledgers.
- Rollback verification and package/install are pending. No fix or in-game verification is claimed.

## Rollback verification and installation result

- The restored manager matches the exact stored pre-overhaul source after line-ending normalization. Compared all six edited callers/status/harness files against their pre-rollback snapshots with only the specified inverse hunks applied; every comparison matches. No removed-feature references remain in C# or project files. Whis confirmed the bounded scope and required no further engineering changes.
- Dependency restore and compilation succeeded. All preceding 97 executable checks pass: 14 gore, 64 snowfall and 19 WaterBall emission checks. The test run emitted only a NuGet vulnerability-data network warning; no test failed. git diff --check passes.
- Authorized packaging/install succeeded with zero warnings or errors. SariaMod.tmod was replaced at September 14, 2026 19:48:18 local time, size 45,492,807 bytes. No file lock or process termination was needed.
- Final rollback status: the rejected ice-field implementation is removed from active source and the previous tile effect is installed. Approved snowfall and IceBurst snow emissions, unrelated work and IceLoop.wav remain. Removed files are recoverable from the external snapshot. User in-game confirmation is still pending; no rendered/audio/multiplayer verification is claimed. Do not resume feature fixes without a new user request, and retain Omega Shenron's complete history for any future implementation attempt until the user declares the subject resolved.
