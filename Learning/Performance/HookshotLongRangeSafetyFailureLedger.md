# Hookshot Long-Range Safety Failure Ledger

Subject: MaxShot releasing the player before a full-range left-click grapple reaches the hook.

## Investigation: fixed timeout did not account for extra projectile updates

- Files inspected: `Items/Bands/BaseHookshotProjectile.cs`, `Items/Bands/Hookshot.cs`, `Items/Bands/HookshotBase.cs`, `Items/Bands/MaxShot.cs`, `Items/Bands/Longshot.cs`, and `Learning/Performance/HookshotPlatformPassThroughFailureLedger.md`.
- Evidence: `BaseHookshotProjectile` uses `Projectile.extraUpdates = 2`, increments `AttachedTimer` on each projectile AI update, and disconnects at the derived projectile's `TimeoutFrames`. MaxShot had a 4,800 pixel range, a 24 pixel per game-frame pull-speed cap, and `TimeoutFrames => 480`.
- Diagnosis: the fixed 480 projectile-update timeout is approximately 160 normal game frames with two extra updates. A full 4,800 pixel pull to the 48-pixel arrival distance can require about 200 normal game frames, so MaxShot can release before arrival. Longshot's shorter 1,920 pixel range does not reach this limit.
- Supervisor review: Omega Shenron reviewed the complete platform pass-through ledger and the relevant timing code, confirmed the diagnosis, and recommended a MaxShot-only timeout increase to 720.

## Fix: MaxShot long-range grapple timeout

- File changed: `Items/Bands/MaxShot.cs`.
- Exact change: `protected override int TimeoutFrames => 480;` changed to `protected override int TimeoutFrames => 720;`.
- Scope: MaxShot's left-click attached-grapple safety timeout only. Laser range, hook range, collision, chain visuals, retract speed, and shorter shot variants were not changed.
- Verification: `dotnet build SariaMod.csproj --no-restore -t:Compile -p:WarningLevel=0 -v:minimal` passed with 0 warnings and 0 errors; `git diff --check` passed.
- Rollback: not rolled back.
- Remaining test: manually verify a full-range MaxShot pull, including slopes and collision-heavy terrain.
