# Hookshot Indicator Failure Ledger

Subject: the non-middle-click red cursor dot disappearing when left click can hook a platform from below.

## Investigation: the pass-through scan erased left-click indicator state

- Files inspected: `Items/Bands/HookshotLaser.cs`, `Items/Bands/BaseHookshotProjectile.cs`, `Items/Bands/Hookshot.cs`, `Learning/Performance/HookshotPlatformPassThroughFailureLedger.md`, and `Learning/Performance/HookshotLongRangeSafetyFailureLedger.md`.
- Evidence: `HookshotLaser.AI()` resolves the left-click scan with `ignorePlatforms: false`, then resolves the right-click pass-through scan with `ignorePlatforms: true`. `PerformBeamHitscan()` resets `_hitAnything` and `_hitNPC` on every pass. The second scan can therefore erase a platform hit found only by the left-click scan before non-middle-click `PreDraw()` checks whether to draw the red dot.
- Diagnosis: the actual hook attachment is independent and already detects the platform correctly. The failure is limited to the indicator state used by `HookshotLaser.PreDraw()`.
- Supervisor review: Omega Shenron reviewed both existing hookshot ledgers and confirmed that separate left-click indicator state is the minimal fix. Middle-click should continue using the existing pass-through scan state.

## Fix: preserve the left-click indicator result

- File changed: `Items/Bands/HookshotLaser.cs`.
- Exact changes: added `_leftClickIndicatorHitAnything` and `_leftClickIndicatorHitNPC`; copied `_hitAnything` and `_hitNPC` into them immediately after the left-click scan; made non-middle-click `PreDraw()` use the preserved values for its early-return test and marker texture selection. Middle-click continues using `_hitAnything` and `_hitNPC`.
- Scope: indicator rendering only. Hook collision, platform attachment, laser lengths, pass-through behavior, and middle-click visuals were not changed.
- Verification: `dotnet build SariaMod.csproj --no-restore -t:Compile -p:WarningLevel=0 -v:minimal` passed with 0 warnings and 0 errors; `git diff --check` passed.
- Rollback: not rolled back.
- Remaining test: manually point upward at the underside of a platform outside middle-click mode and confirm the red dot appears before firing.
