# Saria cloud visibility work log

Date: 2026-08-22

## Request

Keep the rare Saria cloud in a nearer visual layer because its 65x49 texture can be difficult to see when it spawns in the far-back cloud layers.

## Files inspected

- `Items/SariaCloud.cs`, read completely before editing. This contains the `Cloud.RollRareCloud` and `Cloud.addCloud` hooks, rare-cloud selection, custom texture installation, and the rate controller.
- `Items/SariaCloud.png`, inspected visually and measured as 65x49 pixels.
- `Items/MorshuCloud.png`, measured as 208x184 pixels for comparison.
- `SariaMod.csproj`, inspected for the target framework and tModLoader build target.
- `ModSources/Backup files/20/Items/SariaCloud.cs`, `21/Items/SariaCloud.cs`, `22/Items/SariaCloud.cs`, and `23/Items/SariaCloud.cs`, inspected around the rare-cloud selection and spawn code. No earlier cloud-positioning fix or cloud-specific failure ledger was found.
- Repository-wide `rg` scans covered C# source, text, markdown, and cloud-related filenames. The scans identified `Items/SariaCloud.cs` as the only implementation of this feature.
- Vanilla `Terraria.Cloud` reference source was inspected at [Cloud.cs](https://github.com/AliceSavard/Terarria1405/blob/master/Cloud.cs). The relevant behavior randomizes cloud scale from 0.70 through 1.30 and sorts active clouds by scale, so scale is the layer/depth control relevant to this request.

## Supervisor review

Whis performed a read-only review of the current implementation and watched for repeated approaches. The first review considered moving the Saria cloud down by 100 pixels, matching the existing large-cloud adjustment. After the vanilla `Cloud.scale` behavior was verified, the follow-up review approved the more direct scale-based approach and flagged no loop or repeat risk. No supervisor edits were made.

## Change made

Only `Items/SariaCloud.cs` was changed for the feature.

Old text at the constant list:

```csharp
private const int MaximumRareCloudRatePercent = 100;
private const int MorshuCloudWeight = 2;
```

New text:

```csharp
private const int MaximumRareCloudRatePercent = 100;
private const float SariaCloudMinimumScale = 1.15f;
private const int MorshuCloudWeight = 2;
```

Old text after the new cloud was obtained:

```csharp
Cloud newCloud = Main.cloud[newCloudIndex];
if (newCloud == null || !newCloud.active || IsRareCloudType(newCloud.type))
    return;
```

New text:

```csharp
Cloud newCloud = Main.cloud[newCloudIndex];
if (newCloud == null || !newCloud.active)
    return;

if (newCloud.type == SariaCloudType)
{
    ApplySariaCloudVisibility(newCloud);
    return;
}

if (IsRareCloudType(newCloud.type))
    return;
```

Old text after the additional rare-cloud type was selected:

```csharp
newCloud.type = rareCloudType;
newCloud.width = (int)(TextureAssets.Cloud[rareCloudType].Width() * newCloud.scale);
newCloud.height = (int)(TextureAssets.Cloud[rareCloudType].Height() * newCloud.scale);
```

New text:

```csharp
newCloud.type = rareCloudType;

if (rareCloudType == SariaCloudType)
{
    ApplySariaCloudVisibility(newCloud);
    return;
}

newCloud.width = (int)(TextureAssets.Cloud[rareCloudType].Width() * newCloud.scale);
newCloud.height = (int)(TextureAssets.Cloud[rareCloudType].Height() * newCloud.scale);
```

New helper:

```csharp
private static void ApplySariaCloudVisibility(Cloud cloud)
{
    cloud.scale = Math.Max(cloud.scale, SariaCloudMinimumScale);
    cloud.width = (int)(TextureAssets.Cloud[SariaCloudType].Width() * cloud.scale);
    cloud.height = (int)(TextureAssets.Cloud[SariaCloudType].Height() * cloud.scale);
}
```

This handles both paths: Saria selected directly by `RollRareCloud`, and Saria selected by the additional rare-cloud conversion in `AddCloud`. Rarity weights, rate control, horizontal spawn position, vanilla rare clouds, and Morshu clouds are unchanged.

## Commands and results

1. `Get-Location; rg -n -i "rare|cloud|saria" --glob "*.cs" .; rg --files ...`
   - Result: identified `Items/SariaCloud.cs` and the existing cloud hooks. The repository already had extensive unrelated modified and untracked files.
2. Targeted `rg` scans for `rare`, cloud filenames, Git status, and recent history.
   - Result: `Items/SariaCloud.cs` was untracked, and the worktree was already dirty. No unrelated files were edited.
3. `Get-Content Items\SariaCloud.cs` and targeted searches for its loading references.
   - Result: read the complete current implementation and confirmed no other caller needed changes.
4. Image inspection and dimensions via `System.Drawing`.
   - Result: `Items/SariaCloud.png 65x49`; `Items/MorshuCloud.png 208x184`.
5. Initial backup search command using `rg ... -LiteralPath $file.FullName`.
   - Result: failed with `rg: unrecognized file type: eralPath` because `-LiteralPath` was passed to ripgrep instead of PowerShell.
6. Corrected backup search using `rg ... $file.FullName`.
   - Result: successfully inspected backup versions 20, 21, 22, and 23. No prior positioning implementation was found.
7. Applied the source patch with `apply_patch`.
   - Result: succeeded. Added the Saria minimum scale and visibility helper, then wired both rare-cloud paths to it.
8. `dotnet build SariaMod.csproj --no-restore`.
   - Result: C# compilation completed with 120 existing warnings, but the tModLoader packaging target exited with code 1.
9. `dotnet build SariaMod.csproj --no-restore -clp:ErrorsOnly`.
   - Result: isolated the MSBuild wrapper error `MSB3073`; the child tModLoader error was not shown by MSBuild.
10. Direct tModLoader packaging command matching the MSBuild command.
    - Result: source DLL loaded and packaging began, then failed with `System.UnauthorizedAccessException` when writing `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`.
11. Re-ran the direct tModLoader packaging command with approved elevated permission.
    - Result: succeeded. tModLoader read the project, loaded `SariaMod.dll`, and completed packaging without a source error.
12. Final line-number inspection and targeted Git status.
    - Result: confirmed the intended edits at `Items/SariaCloud.cs` lines 19, 101-111, 122-132, and 223-228. The only feature source/assets shown as untracked are the pre-existing `Items/SariaCloud.cs`, `Items/SariaCloud.png`, and `Items/MorshuCloud.png`; the work log is newly added.

## Failure ledger

### Attempt 1: minimum scale 1.15f

- Approach: clamp Saria clouds to a minimum scale of `1.15f` after either rare-cloud selection path, then recalculate width and height.
- Exact change: `private const float SariaCloudMinimumScale = 1.15f;` and `cloud.scale = Math.Max(cloud.scale, SariaCloudMinimumScale);`.
- Verification: C# compilation completed with existing warnings, and elevated tModLoader packaging succeeded.
- Result: the user reported that the cloud was still much too small in-game.
- Rollback status: not rolled back; superseded by the follow-up value below.

### Attempt 2: minimum scale 2.60f, current

- Supervisor review: Whis reviewed the complete ledger and current source. The review confirmed that `2.30f` would double the prior configured minimum, but not every prior vanilla spawn because vanilla could reach `1.30f`. The approved `2.60f` value is at least twice the previous maximum scale and is a materially larger parameter change, not a new selection hook or repeated rarity approach.
- Approach: change only the Saria minimum scale from `1.15f` to `2.60f`, retaining the existing helper and both call sites.
- Exact source change:

```csharp
-private const float SariaCloudMinimumScale = 1.15f;
+private const float SariaCloudMinimumScale = 2.60f;
```

- Verification status: C# compilation completed with the repository's existing 120 warnings. The MSBuild wrapper again failed only at the external packaging write step, then the direct elevated tModLoader packaging command succeeded.
- Rollback status: no rollback needed.

### Attempt 3: restore original cloud scale behavior, current

- Supervisor review: Omega Shenron read the complete ledger and confirmed that this is an exact rollback of both failed scale-based approaches, not another scale adjustment. The review required restoring the original combined early-return condition as well as removing the helper calls and helper method.
- Approach: remove only the scale constant, both Saria-specific visibility branches, the helper method, and the altered early-return split. Restore the original rare-cloud flow.
- Exact source changes:

```csharp
-private const float SariaCloudMinimumScale = 2.60f;
```

```csharp
-if (newCloud == null || !newCloud.active)
-    return;
-
-if (newCloud.type == SariaCloudType)
-{
-    ApplySariaCloudVisibility(newCloud);
-    return;
-}
-
-if (IsRareCloudType(newCloud.type))
+if (newCloud == null || !newCloud.active || IsRareCloudType(newCloud.type))
     return;
```

```csharp
 newCloud.type = rareCloudType;
-
-if (rareCloudType == SariaCloudType)
-{
-    ApplySariaCloudVisibility(newCloud);
-    return;
-}
```

The `ApplySariaCloudVisibility` method was removed in full. Rarity weights, rate control, custom assets, spawn position, and Morshu behavior were not changed.

- Verification status: C# compilation completed with the repository's existing 120 warnings. The MSBuild wrapper failed only at the external packaging write step, then the direct elevated tModLoader packaging command succeeded.
- Rollback status: the two scale changes are rolled back; this is the requested final behavior.

## Follow-up commands and results

13. Read the complete work log and current source before the follow-up edit.
    - Result: confirmed the previous attempt's failure ledger and the current helper call sites. No other scale-shrinking path was found.
14. Whis follow-up supervisor review.
    - Result: approved the larger-scale approach, recommended `2.60f` when “at least twice” is interpreted against the previous possible maximum `1.30f`, and identified foreground overlap and faster movement as the remaining visual risks. No files were edited by the supervisor.
15. Applied the follow-up source patch with `apply_patch`.
    - Result: changed only `SariaCloudMinimumScale` from `1.15f` to `2.60f` and updated this work log.
16. `dotnet build SariaMod.csproj --no-restore -clp:ErrorsOnly`.
    - Result: C# compilation completed with 120 existing warnings; the MSBuild wrapper exited at the external tModLoader packaging step with `MSB3073`.
17. Direct tModLoader packaging command with approved elevated permission.
    - Result: succeeded. tModLoader loaded the rebuilt `SariaMod.dll` and completed packaging.
18. Initial combined supervisor/read-only inspection wrapper.
    - Result: the orchestration wrapper failed while serializing one tool result. No source edit occurred; the complete log and source were immediately read successfully in a separate command.
19. First attempt to append the follow-up verification record with `apply_patch`.
    - Result: failed because one expected context line did not match the current work-log text. No file changes were made. `Select-String` and a numbered `Get-Content` read located the exact lines, and the corrected `apply_patch` succeeded.
20. Final `rg` check, targeted Git status, and package inspection.
    - Result: `SariaCloudMinimumScale` is `2.60f`, both helper call sites are present, the four feature/work-log files remain the only targeted untracked files, and `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod` was rebuilt at 333313121 bytes.
21. Read the complete failure ledger and current source before the rollback.
    - Result: confirmed two failed scale attempts and the exact modified control-flow regions.
22. Omega Shenron supervisor review.
    - Result: confirmed the rollback was genuinely different and required restoring the original combined early-return condition. No files were edited by the supervisor.
23. Applied the rollback with `apply_patch`.
    - Result: removed the Saria scale-resizing mechanism and restored the original rare-cloud flow. The work log was updated with the exact rollback.
24. `dotnet build SariaMod.csproj --no-restore -clp:ErrorsOnly`.
    - Result: C# compilation completed with 120 existing warnings; the MSBuild wrapper exited at the external tModLoader packaging step with `MSB3073`.
25. Direct tModLoader packaging command with approved elevated permission.
    - Result: succeeded. tModLoader loaded the restored `SariaMod.dll` and completed packaging.
26. Final `rg` check, targeted source inspection, Git status, and package inspection.
    - Result: no `SariaCloudMinimumScale` or `ApplySariaCloudVisibility` references remain. The original combined early-return condition and rare-cloud dimension flow are restored. The rebuilt package is 333329875 bytes.

## Remaining concerns

- The Saria cloud now uses the original vanilla-selected scale and layer behavior. No custom size or depth guarantee remains.
- In-game verification is recommended to confirm the cloud matches the pre-change appearance.
- The worktree contains many unrelated user changes. They were preserved and not included in this feature edit.
