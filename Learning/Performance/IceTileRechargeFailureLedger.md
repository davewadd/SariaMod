# Existing ice-tile recharge, work and failure ledger

## Scope and supervision

- User accepted the prior overhaul rollback, then requested fixing the restored effect: another attack must recharge already chilled tiles, including nearly faded tiles, instead of leaving stale attack outlines.
- This is a separate subject from the rejected field overhaul. Preserve the current renderer, palette, geometry, particle settings, approved snowfall and unrelated dirty edits. No field controllers, damage, overlay, audio or new tile effect is requested.
- Whis supervises scope and loop prevention. There are zero failed implementation attempts for this recharge fix; read-only baseline reproduction is not an implementation failure.

## Baseline investigation

- Both ApplyGlowInRadius and ApplyGlowToTile replace existing data only when the new absolute distance is strictly smaller. They never consider remaining lifetime, despite the radius-path comment claiming extension. Same-center and farther overlap hits keep the old StartTick, Duration and footprint even when nearly expired.
- ColdWaveHitBox, IceBurst and IceImbuedWaterBall reapply periodically (normally every ten ticks). Blindly restarting the current color progress would also restart its initial blue-to-bright ramp, which lasts 22.5 to 112.5 ticks with the default duration. The fix must refresh lifetime independently of that first brightening animation.
- Added a focused installed-engine regression with diagnostic output for previous/new StartTick, current tick, progress, distance and radius. It applies a radius hit at tick 1000, repeats at 2400 and requires fresh progress instead of the previous 0.933 fade state. Baseline verification pending before production edits.

- Baseline reproduction confirmed the reported defect: beforeStart=1000, afterStart=1000, now=2400, progress=0.933, distance=0, radius=64. All 97 earlier checks passed first. This is the unmodified-code negative control, not a failed fix attempt.

## Implementation attempt 1

- Both validated application paths now share RefreshTileGlow. Every valid hit writes the incoming timestamp, duration, distance and radius, regardless of the previous distance or fade state. No new allocations beyond the existing value-type dictionary entry are introduced.
- TileGlowData stores the first ramp's timestamp and duration. Only unexpired existing entries carry them forward. Expired entries, including ones awaiting cleanup, start a genuinely new ramp. GetProgress and expiry still use the latest application and its full duration.
- GetColorProgress preserves the initial ramp and caps its contribution at the current footprint's ramp end, so old fade age cannot survive a refresh. The stored ramp length also avoids making a completed edge ramp unfinished when an overlapping center hit has a longer ramp. Untouched entries return the exact original progress.
- All four tile color calls, both exposed and one-layer-deep drawing/lighting, use this color progress. GetGlowColor itself, gore consumers, fade intensity, depth classification, geometry, particle budgets and attack cadence remain unchanged.
- Whis confirmed the separate-ramp approach and highlighted the edge-to-center/duration regression case before implementation. Expanded verification and packaging pending. No failed implementation attempt yet.

## Executable verification

- Production compilation succeeds. All 131 checks pass: the previous 97 gore/snowfall/WaterBall checks and 34 new recharge checks. The same negative-control diagnostic now reports beforeStart=1000, afterStart=2400, now=2400, progress=0.000, distance=0, radius=64.
- New checks cover equal and farther radius/single-tile hits, changed radius/duration, equal-distance old/new overlapping tiles, exact untouched colors at every tick across three distances (4503 color comparisons), repeated ten-tick application, normal fade/expiry after the final hit, completed edge ramp refreshed by a longer center hit, partial center ramp refreshed at the edge, expired entries before and after cleanup, unaffected tiles outside the attack, liquid/actuated/empty exclusions, client application and world cleanup.
- Tests invoke the actual compiled data/manager and installed Tilemap in memory. They do not render a graphics-device frame or run a multiplayer session. The only test-run warning was unavailable NuGet vulnerability data over the restricted network. git diff --check passes.
- No failed fix attempt has occurred. Packaging/install and final Whis review remain pending; no in-game verification is claimed.

## Final result

- Whis completed the final source/test review with no must-fix findings, confirmed all four color paths and both application paths, and recommended no scope expansion.
- Authorized build/package/install succeeded with zero warnings/errors. SariaMod.tmod was installed at September 14, 2026 20:01:28 local time, size 45,492,970 bytes. Tested and packaged-build DLL hashes match: SHA256 25FBA2628B4FA0C5786F7E0D1348F8ACA1F3D5ED0DC24EE6F28B09DD037CBF8C.
- Attempt 1 is retained and installed. All 131 checks pass, zero failed fix attempts. No process terminated, world edited, branch switched, commit/push performed or unrelated edits reverted.
- In-game confirmation remains for the user: chill a surface, let it nearly fade, then overlap with the same attack and a shifted attack. Rehit tiles should return to the current attack's peak and remain chilled for a full lifetime after last contact; untouched tiles should keep fading. Sustained contact should not repeatedly darken the initial ramp. Rendered and actual multiplayer verification are not claimed.

## September 17, soft-edge overlap follow-up

- The subsequently added outer-quarter taper exposes a new interaction: unconditional latest-footprint replacement lowers stronger existing chill. User asks to retain stronger current chill while still recharging, and apply the reduced edge profile when the target is weaker. This does not authorize restoring the original equal/farther-hit lifetime rejection.
- Rendering ledger Attempt 19 records the full proposal, diagnostics, supervisor approval, implementation and outcome. Both live foreground and same-type wall refresh paths will use the same current-strength comparison; expired entries stay fresh. No change yet at this entry.
- Follow-up completed and installed at 16:59:27 local. Both refresh paths now preserve stronger current chill under soft rim hits and always renew lifetime. All 262 new edge checks plus 1,887 retained checks pass twice. Complete outcome and verification limits are in rendering Attempt 19; no new failed implementation or rollback.
