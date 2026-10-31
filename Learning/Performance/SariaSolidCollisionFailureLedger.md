# Saria wall collision, 2026-10-11

## Rejected and rolled back, 2026-10-11

The user reported broad collision regressions after this change, including repeatedly sticking while following through three-tile passages. This was not an isolated tunnel issue. Runtime `SolidMovement` records confirmed that the added solver rejected sustained horizontal motion with both active and deliberately disabled probes. The previous harness passing did not establish parity with the user's carefully adjusted following behavior.

At the user's request, the entire correction below was rolled back. `Saria.AI.cs`, `Saria.LinkCableMovement.cs`, and `Saria.RemoteMovement.cs` were restored byte-for-byte from the snapshots taken before this correction. The new PostAI movement integration, probe sweep, embedded-body constraint, and their diagnostic helper were removed. Tests that required those rejected additions were archived with the rejected source, and the original native-integration expectation was restored. No new tunnel exception, geometry adjustment, or Link Cable entry behavior was added. The separate player-biome isolation fix remains.

Rejected source is retained in `Performance/Temporary/Builds/SariaCollisionRollback/`, and the runtime log is in `Performance/Temporary/Logs/SariaCollisionRollback/RejectedMovement.log`. The original water/wall/teleport issue remains unresolved. Any subsequent attempt must start from this restored movement baseline and avoid imposing manual-control collision rules on following or overriding its intentional probe suppression.

The history below describes the rejected implementation, not the current behavior.

The user reported that normal following beside a wall could enter tiles while in water or standing on water, repeatedly run the stuck teleport, and then move back into the wall. Taking manual Link Cable control after penetration could continue through the wall. The nearby interaction that holds an idle position and follows the owner's facing should remain. No subagents were used.

## Cause and reproduction

The installed Terraria.Projectile.Update saves `wetVelocity = velocity` before calling AI. Its later UpdatePosition uses that saved velocity when wet. Saria has `tileCollide = false`; her ordinary probe pass only corrects her current position/velocity. It did not constrain the later wet displacement. The native-method regression reproduced a stopped Saria moving from X=604.5 to X=607.5 with velocity zero, entering the wall at X=640 with her 22-pixel body. Dry movement had a related gap: discrete probes did not sweep the full movement. Probe suppression in cramped spaces could remove the steering corrections. Native tile sweeps also assume the body starts clear, while manual-entry recovery only clears up to two pixels of overlap.

The initial test fixture used a vanilla-range projectile ID. After the correction, that ID bypassed ModProjectile.ShouldUpdatePosition, so the test still moved. The fixture now temporarily uses a mod-range ID when invoking the native position method. This was a fixture dispatch error, not a second gameplay diagnosis.

## Change

- Normal movement integrates the current AI velocity once in PostAI through the existing Link Cable native tile/slope/body/head solver. ShouldUpdatePosition disables the engine's second displacement in every mode. Manual movement and remote interpolation keep their existing integration.
- Close following and path following retain solid movement even if steering probes are suppressed. The existing distant autonomous catch-up phasing remains.
- Probe position nudges use the shared body sweep before being accepted, without applying a second head correction or step-up.
- The shared solver checks initial full/half-block penetration. It allows movement that decreases overlap and rejects movement that increases or maintains it. A small directional probe prevents high speed from treating the far side of a wall as an escape. Native slope and one-way platform handling remain in place.
- The nearby held-position/facing interaction and recovery teleport sequence remain unchanged. Bounded debug records live in Performance/Calls/SariaSolidMovementDiagnostics.cs.

## Verification

`dotnet restore SariaMod.csproj` succeeded. The staged mod build succeeded with zero errors and 127 existing warnings. `Tests/SariaLinkCableRuntimeHarness.csproj` passed 246,025 assertions using the installed engine. New coverage includes 14,400 repeated wall-pressure ticks, both wall faces, wet/dry states, active/suppressed probes, fractional and high speeds, real manual takeover, 0.25-12 pixel starting overlaps and retreat, floor/probe displacement, teleport arrival, distant catch-up, and remote integration. Existing step, slope, passage, jump, swimming, controls, networking, and camera checks also passed.

Package assembly MVID: `a7860651-2d2c-4e95-98a6-501386ab98ff`.
Staged package SHA256: `CC02AB59C1A66B3D0452D29D7CF559BEC9C1843648D937C05839380CA5D5AD9E`.

Installed after the game released the mod file; the installed SHA256 matched the tested package. The subsequent player-biome correction retains this collision change.

Logs and before-edit source snapshots are under Performance/Temporary/Logs/SariaSolidCollision-* and Performance/Temporary/Reports/SariaSolidCollision/. The staged package and installed-package backup are under Performance/Temporary/Builds/SariaSolidCollision/.

Live gameplay has not been observed for this correction. The remaining manual check is to stand beside the original wall in water and on the water surface, let the nearby facing interaction engage, turn in place, then enter Link Cable and hold toward/away from the wall. Expected: the physical body stays on its original side, turning/retreat/jumping remain available, and ordinary wall contact never starts repeated escape teleports.
