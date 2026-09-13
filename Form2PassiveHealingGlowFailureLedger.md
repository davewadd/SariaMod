# Form 2 Passive-Healing Glow Failure Ledger

## Subject

Add the second-form passive-healing glow to exposed rain and replace the current
instant water glow transitions with a tick-based fade-in and fade-out.

## Attempt 1, shared fade state and draw parameter

- Approach: Factor the existing passive-healing environment condition into
  `Saria.HasPassiveHealingEnvironment()`, add a client-side form 2 glow strength
  that moves between 0 and 1 over 30 game ticks, scale the existing blue light by
  that strength, and interpolate the existing bright draw color in both the main
  Saria draw helper and idle limb overlays. Keep Gills water-only.
- Files changed:
  - `Items/Strange/Saria.ColdVisuals.cs`
  - `SariaCombatExtensions.cs`
  - `SariaDrawingExtensions.cs`
  - `Items/Strange/SariaExtensions1.cs`
  - `Items/Strange/SariaIdleAnimator.cs`
  - `Items/Strange/Saria.AI.cs`
- Exact authored changes:
  - Added `Form2PassiveHealingGlowFadeTicks = 30`, the
    `_form2PassiveHealingGlowStrength` state, `Form2PassiveHealingGlowStrength`,
    `HasPassiveHealingEnvironment()`, and `UpdateForm2PassiveHealingGlow()`.
  - Replaced the inline Transform 1 passive-healing condition in
    `SariaCombatExtensions.SariaBiomeEffectivness` with
    `saria.HasPassiveHealingEnvironment()`.
  - Added `float glowStrength = 1f` to `SariaDrawingExtensions.SariaMaindraw`
    and changed the glow branch from directly assigning
    `ResolveChilledAwareGlowColor(...)` to a clamped `Color.Lerp(...)`.
  - Replaced the second-form draw-path `IsMostlyInNonLavaLiquid()` boolean with
    `Form2PassiveHealingGlowStrength` for the eating body, normal body, and
    directional arms.
  - Replaced the idle limb water boolean with the same strength and added the
    matching `glowStrength` parameter to `SariaIdleAnimator.DrawOverlay`.
  - Called `UpdateForm2PassiveHealingGlow()` once per AI tick and scaled the
    existing blue ambient light by the resulting strength, while leaving the
    water-only Gills grant behind `IsMostlyInNonLavaLiquid()`.
- Diagnostic commands:
  - `dotnet restore SariaMod.csproj`
  - `dotnet build SariaMod.csproj --no-restore`
  - `git diff --check`
- Result: The restore succeeded. The build failed with four `CS1739` errors in
  `Items/Strange/SariaExtensions1.cs` because the new named `glowStrength`
  argument was sent through the `SariaModUtilities.SariaMaindraw` forwarding
  wrapper, whose signature had not yet been extended. No game launch or runtime
  test occurred. The build also emitted the repository's existing warnings.
- Rollback status: Not rolled back. The implementation remains in place; the
  wrapper signature is the targeted follow-up correction.
- Debug follow-up added before retry: Extend the forwarding wrapper with the
  same optional `glowStrength` parameter and add a silent `Form2Glow` log only
  when the target changes, reporting rain state and current strength. This is
  intended to confirm transitions without logging every AI tick.

## Supervisor review

Whis reviewed the completed repository trace and identified the same narrow
implementation shape: maintain one per-Saria presentation value from AI and let
drawing read it without mutating it. Whis also identified the separate ambient
blue-light path and the risk of using the short-lived `FairyPlayer.PassiveHealing`
flag as visual state. No files were edited by the supervisor, and no repeated
implementation approach was requested.

## Attempt 1 follow-up, forwarding wrapper and source verification

- Approach: Extend the existing `SariaModUtilities.SariaMaindraw` forwarding
  wrapper with the same optional `glowStrength` parameter used by the underlying
  draw helper. Add transition-only `Form2Glow` diagnostics. Improve multiplayer
  authority by syncing the owner-computed glow target as one appended boolean in
  `Saria.NetSync.cs`; remote clients only advance their local fade from that
  target.
- Exact changes:
  - `SariaModUtilities.cs`: changed the wrapper signature from ending at
    `float alphaScale = 1f` to ending at
    `float alphaScale = 1f, float glowStrength = 1f`, and forwarded
    `glowStrength` to `SariaDrawingExtensions.SariaMaindraw`.
  - `Items/Strange/Saria.ColdVisuals.cs`: made only the owner evaluate
    `HasPassiveHealingEnvironment()`, set `Projectile.netUpdate` when the target
    changes in multiplayer, and retained the 30-tick local fade. Added a silent
    diagnostic on target transitions.
  - `Items/Strange/Saria.NetSync.cs`: appended the target boolean to
    `SendExtraAI` and read it at the matching end position in `ReceiveExtraAI`.
- Diagnostic commands:
  - `dotnet build SariaMod.csproj --no-restore`
  - `dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal`
  - `dotnet build SariaMod.csproj --no-restore -v:minimal`
- Result: The C# compile phase succeeded after the wrapper correction. The
  dedicated `Compile` target exited successfully. The full build produced the
  mod DLL but tModLoader packaging returned code 1 because it could not open
  `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`
  (`UnauthorizedAccessException`, access denied). No glow-related compiler
  errors remain. The package lock prevented a fresh in-game runtime check.
- Rollback status: The wrapper fix, owner-authority target, appended sync field,
  and diagnostic remain in place. No unrelated working-tree changes were
  reverted.

## Current status

One implementation attempt has failed at compile time. The wrapper correction and
owner-authority target correction now compile successfully. The full package
build remains blocked by the external `.tmod` file lock. No failure-ledger
escalation to Omega Shenron is required because the implementation itself has
not had a second failed attempt.

## Final verification after the follow-up

- `dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal` exited
  with code 0. This verifies the C# compile target without invoking the locked
  package output step.
- The static verification script passed six assertions covering the shared
  passive-healing helper, the AI update call, both `glowStrength` signatures,
  and the appended send/receive sync field.
- `git diff --check` exited with code 0. Git reported only its existing
  LF-to-CRLF working-copy warnings for modified C# files, with no whitespace
  errors.
- Targeted status confirms the eight modified C# files and this new ledger are
  the only files in this change set. No unrelated working-tree changes were
  reverted.
- Remaining concern: a full `dotnet build SariaMod.csproj --no-restore` and
  in-game check still require the tModLoader package output file to be unlocked.
  No process was terminated and no `.tmod` file was deleted or overwritten.
- Read-only process check: `Get-Process ...` found no `tModLoader` or
  `Terraria` process. The package output may therefore be held by a stale
  handle, OneDrive, or a file permission state rather than an active game
  process. No cleanup action was taken.

## Exact authored change map

The following records the old and new text for each implementation edit. Line
numbers refer to the post-change working tree.

1. `Items/Strange/Saria.ColdVisuals.cs:2-10`.
   - Old imports: the file did not import `SariaMod`,
     `SariaMod.Diagnostics`, `SariaMod.Items.Sapphire`, or `Terraria.ID`.
   - New imports: added `using SariaMod;`,
     `using SariaMod.Diagnostics;`, `using SariaMod.Items.Sapphire;`, and
     `using Terraria.ID;`.

2. `Items/Strange/Saria.ColdVisuals.cs:16-85`.
   - Old text: there was no form 2 passive-healing glow state or shared
     passive-healing environment helper before `HasColdWaterFormChilledVisual`.
   - New text: added the following state and transition logic:

     ```csharp
     private const int Form2PassiveHealingGlowFadeTicks = 30;
     private float _form2PassiveHealingGlowStrength;
     private bool _form2PassiveHealingGlowTarget;
     private bool _form2PassiveHealingGlowTargetInitialized;

     internal float Form2PassiveHealingGlowStrength => _form2PassiveHealingGlowStrength;
     ```

     `HasPassiveHealingEnvironment()` now returns the exact five existing
     passive-healing sources: exposed rain, non-lava liquid, Sapphire water
     balls, thunder clouds, and water barriers. `UpdateForm2PassiveHealingGlow()`
     advances the strength by `1f / 30` per AI tick, clamps it to `0f..1f`,
     and syncs only the owner-computed target.

3. `SariaCombatExtensions.cs:111`.
   - Old text: the Transform 1 branch contained the full inline condition
     beginning with `(saria.SariaZoneRain && !saria.SariaZoneSpace && NoCover)`
     and continuing through the wet-collision, water-ball, thunder-cloud, and
     water-barrier checks.
   - New text:

     ```csharp
     if (saria.HasPassiveHealingEnvironment())
     {
         player.AddBuff(ModContent.BuffType<PassiveHealing>(), 2);
     }
     ```

4. `SariaDrawingExtensions.cs:115-133`.
   - Old signature ended with `float alphaScale = 1f)`.
   - New signature ends with
     `float alphaScale = 1f, float glowStrength = 1f)`.
   - Old glow body was:

     ```csharp
     if (Glowinthedark)
     {
         drawColor = Saria.ResolveChilledAwareGlowColor(projectile, lightColor);
     }
     ```

   - New glow body is:

     ```csharp
     if (Glowinthedark)
     {
         Color glowColor = Saria.ResolveChilledAwareGlowColor(projectile, lightColor);
         drawColor = Color.Lerp(
             lightColor,
             glowColor,
             MathHelper.Clamp(glowStrength, 0f, 1f));
     }
     ```

5. `SariaModUtilities.cs:47`.
   - Old wrapper ended with
     `float alphaScale = 1f) => SariaDrawingExtensions.SariaMaindraw(..., alphaScale);`.
   - New wrapper ends with
     `float alphaScale = 1f, float glowStrength = 1f) => SariaDrawingExtensions.SariaMaindraw(..., alphaScale, glowStrength);`.
     This was the targeted correction for the four initial `CS1739` errors.

6. `Items/Strange/SariaExtensions1.cs:284-304`.
   - Old text used separate instant booleans named `submerged`, `glowBody`,
     and `liquid`, each assigned from
     `projectile.IsMostlyInNonLavaLiquid()`.
   - New text reads the shared strength once:

     ```csharp
     float form2GlowStrength = projectile.ModProjectile is Saria saria
         ? saria.Form2PassiveHealingGlowStrength
         : 0f;
     bool form2Glow = form2GlowStrength > 0f;
     ```

     The four form 2 draw calls now use `form2Glow` and pass the named
     `glowStrength: form2GlowStrength` argument.

7. `Items/Strange/SariaIdleAnimator.cs:481-497`, `:549-563`, and `:1423-1447`.
   - Old text used `bool form2WaterGlow = transform == 1 && projectile.IsMostlyInNonLavaLiquid();`
     and passed that boolean to the idle overlay. The helper signature ended
     with `bool glowInDark = false)` and directly selected the full glow color.
   - New text reads `Form2PassiveHealingGlowStrength`, passes
     `glowStrength: form5Glow ? 1f : form2GlowStrength`, and changes the helper
     signature to end with `bool glowInDark = false, float glowStrength = 1f)`.
     Its glow branch now uses the same clamped `Color.Lerp` interpolation as
     `SariaDrawingExtensions.SariaMaindraw`.

8. `Items/Strange/Saria.AI.cs:154` and `:789-806`.
   - Old text had no call to `UpdateForm2PassiveHealingGlow()`, and the form 2
     ambient blue light was inside `if (Projectile.IsMostlyInNonLavaLiquid())`
     at full intensity.
   - New text calls `UpdateForm2PassiveHealingGlow()` after
     `Projectile.SariaBiomeEffectivness(...)`. The ambient light is now:

     ```csharp
     if (Main.netMode != NetmodeID.Server
         && Form2PassiveHealingGlowStrength > 0f)
     {
         Lighting.AddLight(
             Projectile.Center,
             Color.Blue.ToVector3()
                 * (1.2f * Form2PassiveHealingGlowStrength));
     }
     ```

     The existing Gills path remains separately guarded by
     `Projectile.IsMostlyInNonLavaLiquid()`.

9. `Items/Strange/Saria.NetSync.cs:126` and `:247-248`.
   - Old text ended the matching extra-AI send/receive sections without the
     glow target field.
   - New send text appends `writer.Write(_form2PassiveHealingGlowTarget);`.
     New receive text appends
     `_form2PassiveHealingGlowTarget = reader.ReadBoolean();` and
     `_form2PassiveHealingGlowTargetInitialized = true;`.

10. `Form2PassiveHealingGlowFailureLedger.md`.
    - Old text: this external work log did not exist.
    - New text: records the inspection, supervisor review, failed compile,
      correction, diagnostics, verification, rollback status, and remaining
      package-lock concern.

## Files inspected during the repository trace

The direct implementation trace inspected `SariaMod.csproj`,
`Items/Strange/Saria.AI.cs`, `Items/Strange/Saria.Biomes.cs`,
`Items/Strange/Saria.ColdVisuals.cs`, `Items/Strange/Saria.Draw.cs`,
`Items/Strange/Saria.cs`, `Items/Strange/Saria.NetSync.cs`,
`Items/Strange/SariaExtensions1.cs`, `Items/Strange/SariaIdleAnimator.cs`,
`SariaCombatExtensions.cs`, `SariaDrawingExtensions.cs`,
`SariaModUtilities.cs`, `FairyPlayer.cs`, `Buffs/PassiveHealing.cs`,
`SariaMod/Diagnostics/SariaDebug.cs`, and the existing
`WardenBodyGlowFailureLedger.md`. Repository-wide symbol searches also checked
`Items/Strange/SariaPsychicEyes.cs`, `Items/Strange/SariaPathfinder.cs`,
`Items/Sapphire/WaterBall.cs`, `Items/Sapphire/WaterBallProjectile.cs`,
`Items/Sapphire/WaterBallPlayer.cs`, `SariaModUtilities2.cs`, and
`MiscUtilities.cs` for related water, rain, drawing, and debug behavior.
