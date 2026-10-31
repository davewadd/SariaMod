# Hookshot Platform Pass-Through Failure Ledger

Subject: middle-click laser warning when the right-click path passes through a platform that the left-click path would stop at.

## Attempt 1: Dual scan and flickering warning branch

- Files changed: `Items/Bands/HookshotLaser.cs`.
- Exact changes: added separate `_resolvedLeftClickBeamLength`, `_resolvedRightClickBeamLength`, and `_beamPassThroughWarning` state; ran `PerformBeamHitscan` once with `ignorePlatforms: false` and once with `ignorePlatforms: true`; drew the segment after the left-click endpoint with a slow `Math.Sin` alpha flicker.
- Initial values: `PassThroughWarningThreshold = 2f`, `PassThroughWarningFlickerSpeed = 0.12f`.
- Verification: compile passed with 0 warnings and 0 errors.
- Result: the user later reported that the flashing beam was not visible.
- Rollback: not rolled back. This implementation remains in the working tree.
- Diagnostics: no runtime warning-state log was enabled during this attempt.

## Attempt 2: Higher threshold and brighter warning segment

- Files changed: `Items/Bands/HookshotLaser.cs`.
- Exact changes: changed `PassThroughWarningThreshold` from `2f` to `8f`; changed faded outer alpha from `45 + 45 * flicker` to `60 + 50 * flicker`; changed faded inner alpha from `75 + 75 * flicker` to `95 + 70 * flicker`; changed endpoint alpha from `100 + 100 * flicker` to `120 + 100 * flicker`.
- Verification: compile passed with 0 warnings and 0 errors.
- Result: the user still reported not seeing the flashing beam.
- Rollback: not rolled back. This implementation remains in the working tree.
- Diagnostics: no runtime warning-state log was enabled during this attempt.

## Current evidence

- `ScanForPlatforms` samples one point every 16 pixels and checks only the tile containing that point.
- A diagonal beam can pass through a platform tile between samples, causing the left and right cached lengths to match.
- If those lengths match, `showPassThroughWarning` is false and the flickering draw branch cannot run, regardless of alpha values.

## Next approach constraint

The next implementation must replace the center-point platform sampling with an intersection test that checks the hookshot footprint against platform tile rectangles along the beam. It must also add bounded runtime diagnostics for left length, right length, warning state, and detected platform tile so the next test can distinguish a missed platform scan from a drawing problem. It must not change projectile collision or chain physics.

## Attempt 3: Swept occupied-pixel footprint scan

- Files changed: `Items/Bands/HookshotLaser.cs`.
- Exact changes: replaced the 16-pixel center-point `ScanForPlatforms` loop with a 4-pixel swept scan of the 12 by 12 hook footprint; added platform tile classification for `TileID.Sets.Platforms` and `Main.tileSolidTop`; added occupied-pixel checks that account for platforms, slopes, half-blocks, and actuated tiles; added bounded `HookshotLaserPassThrough` diagnostics containing left length, right length, warning state, platform distance, and platform coordinates.
- Verification: compile passed with 0 warnings and 0 errors.
- Result: the user reported that the in-game beam still did not show the flashing warning visual or match the left-click no-pass threshold.
- Rollback: not rolled back.

## Attempt 3 outcome

- Status: failed in-game verification.
- Required next change: make the active beam itself switch to the flashing discolored warning presentation when the pass-through state is detected, rather than relying only on a separate extension segment.

## Attempt 4: Full-beam warning color presentation

- Files changed: `Items/Bands/HookshotLaser.cs`.
- Required approach from Omega Shenron: keep the existing lengths and threshold, but use a distinct RGB warning palette across the active beam whenever `_beamPassThroughWarning` is true, with an intensified warning section after the left-click endpoint.
- Verification: compile passed with 0 warnings and 0 errors; in-game verification is pending.
- Rollback: not rolled back.

## Color refinement after successful behavior verification

- Changed only the warning RGB palette from orange/amber to pinkish red in `Items/Bands/HookshotLaser.cs`.
- Preserved warning state logic, threshold, flicker speed, laser length, collision, and hook physics.

## Final palette refinement

- Files changed: `Items/Bands/HookshotLaser.cs`.
- Exact changes: lowered only the green and blue warning-channel formulas in the outer beam, inner beam, pass-through tail, and endpoint colors. The outer beam changed from green `45 + 45 * flicker`, blue `125 + 65 * flicker` to green `35 + 40 * flicker`, blue `115 + 55 * flicker`. The inner and endpoint colors changed from green `150 + 55 * flicker`, blue `205 + 40 * flicker` to green `140 + 50 * flicker`, blue `195 + 35 * flicker`. The tail outer changed from green `75 + 55 * flicker`, blue `165 + 55 * flicker` to green `65 + 50 * flicker`, blue `155 + 50 * flicker`. The tail inner changed from green `190 + 45 * flicker`, blue `225 + 25 * flicker` to green `180 + 40 * flicker`, blue `215 + 20 * flicker`.
- Result: the warning palette is shifted slightly toward red while retaining its pink appearance.
- Rollback: not rolled back.
- Unchanged: warning logic, thresholds, scan behavior, flicker timing, laser length, collision, hook, and chain physics.
