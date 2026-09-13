# Snow Ice Barrier Frostburn Failure Ledger

## Subject

In the snow biome, keep deliberate ice-barrier healing available but apply the
custom Frostburn effect to a player healed by the barrier for three seconds.
Prevent Saria's automatic healing routines from starting in snow.

## Scope decision

"Automatic healing" was interpreted as every autonomous Saria healing path that
could start without a direct healing command:

- The second-form nearby-ally damage check in `SariaResources.SariaAI`.
- The low-health owner heal in `Saria.AI.cs`.
- The idle-animation owner heal in `Saria.AI.cs`.

The environmental `PassiveHealing` buff from the preceding rain and water glow
change remains unchanged. It is a separate environmental effect and was not
identified by the user as the automatic heal routine. Regular-biome ice-barrier
healing also remains unchanged.

## Supervisor review

Whis reviewed the repository trace before implementation. No files were edited
by the supervisor. The review confirmed that `IceBarrier.cs` and
`IceBarrierDummy.cs` contain equivalent player-healing blocks, so both receive
the same Frostburn behavior. It also identified the two low-health self-heal
routines in `Saria.AI.cs`, while the repository trace identified the nearby-ally
automatic-heal trigger in `SariaResources.cs`.

Whis recommended using the existing custom `Frostburn2` buff, applying it only
inside the accepted player-heal block, using 180 ticks (`3 * 60`), and keeping
the existing `Healed2` cooldown as the anti-repeat guard. The review found no
need for a new network packet path and no repeated implementation approach.

## Files inspected

The implementation trace inspected:

- `Items/Sapphire/IceBarrier.cs`
- `Items/Sapphire/IceBarrierDummy.cs`
- `Items/Sapphire/SapphireBarrierHealing.cs`
- `Items/Sapphire/WaterBarrier.cs`
- `Items/Sapphire/HealBarrier.cs`
- `Items/Strange/Saria.AI.cs`
- `Items/Strange/Saria.Biomes.cs`
- `SariaResources.cs`
- `SariaCombatExtensions.cs`
- `Buffs/Frostburn2.cs`
- `Buffs/Frostburn3.cs`
- `Buffs/PassiveHealing.cs`
- `FairyPlayer.cs`
- `FairyPlayerMiscEffects.cs`
- `Items/Heal.cs`
- `SariaMod/Diagnostics/SariaDebug.cs`
- The existing `Form2PassiveHealingGlowFailureLedger.md`

Repository-wide related-symbol searches also checked the existing water-barrier,
ice-barrier, snow-zone, Frostburn, PassiveHealing, and Saria AI references.

## Attempt 1, initial snow/Frostburn patch

- Approach: add a shared `ApplyIceBarrierSnowFrostburn(Player target)` helper
  with a 180-tick duration, call it from both player-healing barrier variants,
  add `!SariaZoneSnow` to both low-health self-heal conditions, and suppress
  the nearby-ally automatic-heal condition using a `sariaInSnowBiome` local.
- Files edited:
  - `Items/Sapphire/SapphireBarrierHealing.cs`
  - `Items/Sapphire/IceBarrier.cs`
  - `Items/Sapphire/IceBarrierDummy.cs`
  - `Items/Strange/Saria.AI.cs`
  - `SariaResources.cs`
- Exact authored changes before the compile correction:
  - Added `IceSnowFrostburnDurationTicks = 3 * 60` and the helper to
    `SapphireBarrierHealing.cs`.
  - Added `SapphireBarrierHealing.ApplyIceBarrierSnowFrostburn(player2);`
    immediately after `LifeDewBuff.ApplyToPlayer(...)` in both barrier files.
  - Changed the first self-heal condition from beginning
    `if (isOwnerAuthority && player.statLife < (player.statLifeMax2) / 4 ...`
    to beginning
    `if (isOwnerAuthority && !SariaZoneSnow && player.statLife < (player.statLifeMax2) / 4 ...`.
  - Changed the idle self-heal condition from beginning
    `if (Projectile.frame == 18 && player.statLife < ...`
    to beginning
    `if (!SariaZoneSnow && Projectile.frame == 18 && player.statLife < ...`.
  - Added `&& !sariaInSnowBiome` to the nearby-ally heal trigger.
- Diagnostic command:
  - `dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal`
- Result: failed with `CS0103` at
  `SariaResources.cs(487,25)`: `sariaInSnowBiome` did not exist in the
  `SariaAI` method's context. The initial local had been placed in the
  separate `SariaAttacks` method while the condition was in `SariaAI`.
- Rollback status: not rolled back. The intended changes remained in place and
  the incorrect local placement was corrected directly.

## Debug follow-up and correction

After the failed compile, the error output was reduced to compiler/error lines
with this diagnostic command:

```powershell
$buildOutput = dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal 2>&1
$buildCode = $LASTEXITCODE
$buildOutput | ForEach-Object { $_.ToString() } | Select-String -Pattern 'error |Build FAILED|exception' | ForEach-Object { $_.Line }
"BUILD_EXIT=$buildCode"
```

It isolated the `SariaResources.cs(487,25)` scope error. A simple runtime
diagnostic was also added to the new Frostburn helper:

```csharp
SariaDebug.LogSilent(
    "IceBarrierSnow",
    $"target={target.whoAmI}, duration={IceSnowFrostburnDurationTicks}");
```

This records each accepted snow-barrier heal through the existing silent
`debugsaria.txt` path without logging every AI tick.

## Attempt 1 follow-up, corrected scope and verification

- `SariaResources.cs`: removed the misplaced `sariaInSnowBiome` local from
  `SariaAttacks`. Added it at the start of `SariaAI`, immediately after the
  owner `Player` lookup:

  ```csharp
  bool sariaInSnowBiome = projectile.ModProjectile is Saria saria
      && saria.SariaZoneSnow;
  ```

- `SapphireBarrierHealing.cs`: retained the shared helper and added the
  transition/event diagnostic. The helper uses `target.ZoneSnow`, because the
  recipient is the player actually touching the healing area.
- `IceBarrier.cs` and `IceBarrierDummy.cs`: both call the helper after
  `LifeDewBuff.ApplyToPlayer(...)` and before the existing `Healed2` cooldown.
- `Saria.AI.cs`: both autonomous owner-heal conditions contain
  `!SariaZoneSnow`.
- `SariaResources.cs`: the nearby-ally autonomous-heal condition contains
  `!sariaInSnowBiome`.
- No passive rain/water condition, WaterBarrier code, NPC healing code, or
  regular-biome ice-barrier behavior was changed.

## Exact post-change line map

- `Items/Sapphire/SapphireBarrierHealing.cs:22-35`
  - New duration constant: `internal const int IceSnowFrostburnDurationTicks = 3 * 60;`.
  - New helper checks `target.ZoneSnow`, applies
    `ModContent.BuffType<Frostburn2>()` for that constant, and logs the accepted
    event.
- `Items/Sapphire/IceBarrier.cs:85-87`
  - Old sequence: `LifeDewBuff.ApplyToPlayer(...)` followed directly by
    `player2.AddBuff(ModContent.BuffType<Healed2>(), 30);`.
  - New sequence inserts
    `SapphireBarrierHealing.ApplyIceBarrierSnowFrostburn(player2);` between
    those two lines.
- `Items/Sapphire/IceBarrierDummy.cs`
  - Same old/new insertion as `IceBarrier.cs` in its equivalent player-heal
    block.
- `Items/Strange/Saria.AI.cs:2044`
  - Old condition began
    `if (isOwnerAuthority && player.statLife < (player.statLifeMax2) / 4 ...`.
  - New condition begins
    `if (isOwnerAuthority && !SariaZoneSnow && player.statLife < (player.statLifeMax2) / 4 ...`.
- `Items/Strange/Saria.AI.cs:2428`
  - Old condition began
    `if (Projectile.frame == 18 && player.statLife < ...`.
  - New condition begins
    `if (!SariaZoneSnow && Projectile.frame == 18 && player.statLife < ...`.
- `SariaResources.cs:477-478`
  - New local is
    `bool sariaInSnowBiome = projectile.ModProjectile is Saria saria`
    followed by `&& saria.SariaZoneSnow;`.
- `SariaResources.cs:486-490`
  - Old nearby-ally condition began with `if (Transform == 1` followed by
    `&& projectile.ai[0] == 0`.
  - New condition inserts `&& !sariaInSnowBiome` between those lines.

## Verification

- `dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal`
  - Passed after the scope correction with `BUILD_EXIT=0` and no compiler
    errors.
- Static behavior verification passed nine assertions covering the duration,
  shared helper, both barrier calls, both self-heal gates, the nearby-ally gate,
  and the existing silent debug path.
- `git diff --check` passed with exit code 0. Git reported only its existing
  LF-to-CRLF working-copy warnings for modified C# files.
- `dotnet build SariaMod.csproj --no-restore -v:minimal`
  - Source compilation reached the tModLoader packaging step, then failed when
    tModLoader could not open
    `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`.
  - The error was `UnauthorizedAccessException`, followed by MSB3073 from the
    tModLoader packaging target. This is the same external output-file access
    issue recorded by the earlier glow task, not a source compiler error.
- Read-only process check found no `tModLoader` or `Terraria` process. No
  process was terminated and no `.tmod` file was deleted or overwritten.

Final post-cleanup verification repeated the source compile, all nine static
assertions, and `git diff --check`; each exited successfully. The final
targeted status showed the four edited C# files, the existing untracked
`Items/Sapphire/IceBarrierDummy.cs`, and this new ledger. The dummy file was
already untracked in the worktree and was edited in place rather than replaced.

## Command inventory

- `git status --short --branch` and `git log -8 --oneline --decorate` confirmed
  work on `main` with an extensive pre-existing dirty worktree.
- The initial combined `rg -n -i "ice.?barrier|IceBarrier|Frostburn|PassiveHealing|SariaZoneSnow|SariaBiomeEffectivness" -g "*.cs"` returned exit code 1 with no matches. Targeted `rg` attempts using the same fixed-string form also returned exit code 1, so the trace was continued with direct `Get-Content` reads and `Select-String` searches, which returned the relevant files and lines.
- Direct reads covered the barrier implementations, shared healing helper,
  Saria AI, Saria resources, biome flags, passive-healing and Frostburn buffs,
  player state, and diagnostics listed above.
- The first compile command and its filtered retry were:
  `dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal`.
  The first exited 1 with the `sariaInSnowBiome` scope error. The filtered
  retry isolated the same error at `SariaResources.cs(487,25)`.
- The corrected compile command was rerun and exited 0.
- The full build command was
  `dotnet build SariaMod.csproj --no-restore -v:minimal`. It reached source
  compilation and exited 1 only at tModLoader packaging because the `.tmod`
  output path returned `UnauthorizedAccessException`.
- The static script was rerun before and after the final cleanup, passing all
  nine assertions both times. `git diff --check` was also rerun and exited 0.

## Current status

The snow behavior implementation compiles successfully at the C# source target.
One implementation compile attempt failed due to a local-variable scope error,
was diagnosed, corrected, and verified. There has not been a second failed
implementation attempt, so Omega Shenron escalation is not required. The full
package and in-game test remain pending until the tModLoader `.tmod` output file
is writable.
