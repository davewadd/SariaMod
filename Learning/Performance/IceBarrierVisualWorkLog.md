# Ice barrier visual update

## Scope, September 14, 2026

Give IceBarrier and IceBarrierDummy miniature IceBurst visuals at their existing
250-pixel diameter. Change visuals only, reduce emission counts, and omit cold
tile effects. The user explicitly requested no additional supervisors for this
work. The initial adaptation was rejected for undersized particles and a weak
ring; that is the first failed implementation for this subject.

## Implementation 1

- Added `Items/Sapphire/IceBarrierBurstVisuals.cs`, shared by both barriers.
  It takes the barrier's existing circular radius and owns only visual state.
- Replaced each barrier's old opening 100-particle ring and green light with the
  shared effect and ice-torch light. Suppressed the old projectile sprite.
- Emits at most 16 harmless IcyWindVisual gusts in four opening waves, with
  larger center gusts and smaller edge gusts. Gust placement accounts for the
  rotated sprite fitting inside the existing circular boundary.
- Emits 40 radial snow particles over 24 ticks, using the center-origin
  SnowRingFog/SnowRing pattern and separate shrinking SnowRing accent. Ring
  speed is calibrated from the barrier radius and existing dust damping.
- Emits 19 small shimmers including three late waves, plus 3 SnowfallDust flakes.
  Flakes use the existing weighted dust allocation and admission checks.
- Radial dust and shimmers have a shared 30-slot budget per update, enough for
  two complete opening waves, and use the existing half-pool safety limit.
  Gusts use the existing 138-instance limit.
- Lowered IcyWindVisual's accepted minimum scale to 0.1 so miniature gusts render
  at their requested size. IceBurst's spawn code still clamps its own gusts to
  0.45 through 1.8 and was not edited.
- Both barriers keep their original hitboxes, healing, buffs, damage, sounds,
  immunity, and 24-tick lifetimes. The helper has no tile-glow or tile-changing
  path. No IceBurst damage projectile is created.
- Rollback status: retained. Existing unrelated working changes were preserved;
  no branch switch, commit, or push was performed. The checkout was already on
  DavidAdditions when this work began.

## Verification

- `dotnet restore SariaMod.csproj --ignore-failed-sources --verbosity quiet`: passed.
- `dotnet build SariaMod.csproj --no-restore --verbosity quiet`: passed with
  0 errors and 120 warnings in existing project code.
- Package refreshed at
  `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod`,
  45,217,169 bytes, September 14, 2026, 7:07:07 PM local time.
- `git diff --check`: passed. Reviewed both barrier diffs to confirm the gameplay
  blocks and all gameplay constants remain unchanged.
- In-game visual verification has not been performed. Both variants already
  exist in the Testing Staff selection list. Check each at normal scale for the
  center-origin ring, smaller edge gusts, late shimmers, and unchanged tile state;
  compare healing and the dummy's inability to deal damage with their prior behavior.

## Implementation 1, user feedback and diagnosis

- Result: the user requested another pass because the original barrier ring
  should remain just as noticeable. Only the space and quantity should shrink,
  not the individual visual elements.
- Exact cause: `radius / 400f` was multiplied into gust, snow, and shimmer scales,
  making them 31.25 percent size at the normal 125-pixel barrier radius. The old
  50 SnowRing plus 50 SnowRingFog opening was replaced by sparse periodic emission.
- Rollback status: superseded by Implementation 2 below. The barriers' gameplay
  was not implicated and remains unchanged.

## Implementation 2, full-size particles and original opening ring

- Restore the original two opening ring loops: 50 SnowRing at scale 5.1 with
  radial velocity `0.45 * -18`, and 50 SnowRingFog at scale 5.1 with velocity
  `0.35 * 20`. Every particle starts at the center, matching the original barriers.
- Keep the reduced 16-gust, 19-shimmer, 3-snowflake schedule and eight center
  accents. Remove the radius multiplier from every sprite scale: gusts use
  0.55 to 1.8, shimmers use IceBurst's 0.65 to 1.05, and center accents use 5.
- Rename the remaining spatial multiplier to `areaRatio`; it affects only
  positions, spread, and travel. The existing barrier radius controls gust
  placement. Restore IcyWindVisual's original 0.45 minimum scale.
- Give the original ring priority and allow 222 dust reservations per tick,
  enough for two complete 111-particle opening frames. The global half-pool
  check, existing gust cap, and weighted snowfall limit still apply.
- Debugging: add one opening diagnostic per barrier reporting radius, actual
  ring emissions versus 100, ring scale, gust sizes, and shimmer sizes. This
  distinguishes small images from particle suppression during the next game check.
- No additional supervisors were requested, per the user's instruction for this
  work. This correction follows one failed implementation, not two.
- Verification: `dotnet build SariaMod.csproj --no-restore --verbosity quiet`
  passed with 0 errors and 120 existing warnings. Package refreshed at
  `C:/Users/david/OneDrive/Documents/My Games/Terraria/tModLoader-1.4.3/Mods/SariaMod.tmod`,
  45,492,826 bytes, September 14, 2026, 7:13:25 PM local time. `git diff --check`
  passed. Source review confirms image scales no longer depend on radius, both
  original ring loops are restored, and there are no cold tile effect calls.
  Appearance still needs an in-game check; no runtime appearance was claimed.
- Rollback status: retained after compile/package verification. Only the shared visual helper,
  the prior gust minimum change, and this log were edited in this pass.

## Implementation 2, gust containment feedback

- The user accepted the ring and other effects, requested slightly smaller
  gusts, and reported gusts appearing outside the barrier circle.
- Read-only investigation confirmed the spawn bound assumed a centered sprite,
  but IcyWindVisual used the installed engine's default animated projectile draw.
  Decompiling `Main.DrawProj_DrawNormalProjs` from the installed tModLoader.dll
  revealed a texture-based horizontal draw offset and a projectile-based vertical
  origin. With this 2x2 projectile and measured 98x98 frame, the draw position is
  shifted 48 pixels right and the origin is (49, 1), instead of (49, 49).
  Rotation therefore carries visible pixels beyond the centered-circle estimate.
- Result: the centered placement assumption failed. This is the second partial
  implementation failure in this visual adaptation; the accepted ring is retained.
- Rollback status: the old generic draw remains for full IceBurst gusts; the
  barrier gust path is corrected below. The user's instruction to use no
  additional supervisors for this work remains in effect.

## Implementation 3, smaller gusts with matching draw and placement centers

- Multiply only barrier gust scales by 0.85, yielding 0.4675 to 1.53 at normal
  size. Ring, shimmer, snowflake, center-accent, count, and timing values are unchanged.
- Compute the rotation-independent frame radius from the actual texture frame
  dimensions. Bound gust centers by `barrierRadius - 4 - frameRadius * scale`.
  Skip an impossible fit rather than placing an oversized frame outside a small circle.
- Encode centered drawing in the existing synchronized scale AI parameter's sign.
  IcyWindVisual uses the absolute value for scale and draws those barrier gusts
  explicitly at Projectile.Center with the animation frame's center as origin.
  Positive AI scale values, used by IceBurst, keep their existing default drawing.
- Read scale from AI during drawing as well as AI updates so a freshly received
  gust cannot render once at the default scale before its first update.
- Add a once-per-barrier gust diagnostic with frame dimensions, actual scale,
  center distance, maximum visual extent, circle radius, inset, and draw mode.
- Diagnostics: the first PowerShell geometry probe hit an array-expression
  precedence error before running any cases. The same probe was run in JavaScript
  using the measured image dimensions and decompiled engine draw transform.
  It tested 82,944 rotated corners across center/middle/edge gusts, scale endpoints
  and midpoints, jitter extremes, and three barrier radii. The old draw escaped
  the circle in 31,082 cases; the corrected draw escaped its inset in zero cases.
  At radius 125 the largest corrected extent was 121 pixels, leaving 4 pixels.
- Verification: `dotnet build SariaMod.csproj --no-restore --verbosity quiet`
  passed with 0 errors and 120 existing warnings. `git diff --check` passed.
  Package refreshed at the existing Mods/SariaMod.tmod path, 45,494,398 bytes,
  September 14, 2026, 8:20:23 PM local time. No in-game appearance check was run.
- Rollback status: retained after geometry and build verification. This pass
  changes only the shared barrier visual helper, IcyWindVisual, and this log;
  barrier gameplay and the original ring are preserved.
