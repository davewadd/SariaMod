# Saria MarkedSpot Implementation Work Log

## 2026-08-22: Fixed Saria attack marker positions

### Approved scope

The user approved a permanent Saria-only `MarkedSpot` system for these uncharged normal attack events:

- First-form psychic `Locator` or `Locator2` at frames 47, 49, and 52.
- Water-form frame-45 `IceBarrier` and `IceBarrierDummy`.
- Water-form frame-45 `WaterBallStartup`, including its startup follow position and the resulting `WaterBall` center.

Charged attacks, target detection, attack AI, `CantAttackTimer`, HealBall conditions, projectile type selection, damage, and unrelated forms remain outside scope.

### Supervisor review

Omega Shenron reviewed `Items/Strange/SariaResources.cs` and confirmed the scope before implementation:

- First-form normal psychic events are `SpawnLocator` at frames 47, 49, and 52.
- Water-form normal frame 45 includes `IceBarrier` or `IceBarrierDummy`, plus `WaterBallStartup` when its existing target and HealBall conditions pass.
- The marked lookup must happen only after the existing spawn conditions pass.
- Existing projectile type selection, targeting, damage, timing, HealBall behavior, and attack AI must remain unchanged.
- No attack-arm source or attack behavior changes are needed.

Omega Shenron edited no files.

### Marker-sheet inspection

Inspected:

- `Items/Strange/GlobalSariaAnimations/SariaAttackArmLeftMarker.png`
- `Items/Strange/GlobalSariaAnimations/SariaAttackArmRightMarker.png`

Both sheets were 128x7920 pixels, which is 99 frames of 128x80 pixels. Each marker was a 2x2 pixel dot with RGBA `(255, 38, 220, 58)`.

Extracted marker centers:

| Frame | Left | Right |
|---:|---:|---:|
| 45 | `(82.5, 28.5)` | `(44.5, 28.5)` |
| 46 | `(56.5, 54.5)` | `(70.5, 54.5)` |
| 47 | `(42.5, 52.5)` | `(84.5, 52.5)` |
| 48 | `(32.5, 50.5)` | `(94.5, 50.5)` |
| 49 | `(18.5, 44.5)` | `(108.5, 44.5)` |
| 50 | `(14.5, 36.5)` | `(112.5, 36.5)` |
| 51 | `(16.5, 40.5)` | `(110.5, 40.5)` |
| 52 | `(18.5, 42.5)` | `(108.5, 42.5)` |

All other frame entries are empty. The authored frame center is `(64, 40)`.

## Exact source changes

### New file: `Items/Strange/SariaAttackMarkedSpot.cs`

This is a new file. It stores the extracted marker centers in fixed left/right tables, converts them to Saria-relative world positions using Saria's center, scale, rotation, and `gfxOffY`, and exposes these helpers:

- `TryGetMarkedSpotPosition` for a marked world center.
- `TryGetMarkedProjectileSpawnPosition` for a projectile top-left position from a desired projectile size.
- `TryGetMarkedDustPosition` for future dust calls.

The full new file is:

```csharp
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Permanent position data extracted from the global attack-arm marker sheets.
    /// The data is shared by every Saria form, including the bug form.
    /// </summary>
    internal static class SariaAttackMarkedSpot
    {
        private const int MarkerFrameCount = 99;
        private static readonly Vector2 MarkerSheetCenter = new Vector2(64f, 40f);

        // These are the exact centers of the authored 2x2 marker dots in each
        // 128x80 animation frame. A missing entry means that frame has no marker.
        private static readonly Vector2?[] LeftMarkerCenters = CreateMarkers(
            (45, new Vector2(82.5f, 28.5f)),
            (46, new Vector2(56.5f, 54.5f)),
            (47, new Vector2(42.5f, 52.5f)),
            (48, new Vector2(32.5f, 50.5f)),
            (49, new Vector2(18.5f, 44.5f)),
            (50, new Vector2(14.5f, 36.5f)),
            (51, new Vector2(16.5f, 40.5f)),
            (52, new Vector2(18.5f, 42.5f)));

        private static readonly Vector2?[] RightMarkerCenters = CreateMarkers(
            (45, new Vector2(44.5f, 28.5f)),
            (46, new Vector2(70.5f, 54.5f)),
            (47, new Vector2(84.5f, 52.5f)),
            (48, new Vector2(94.5f, 50.5f)),
            (49, new Vector2(108.5f, 44.5f)),
            (50, new Vector2(112.5f, 36.5f)),
            (51, new Vector2(110.5f, 40.5f)),
            (52, new Vector2(108.5f, 42.5f)));

        internal static bool TryGetMarkedSpotPosition(Projectile saria, out Vector2 position)
        {
            position = default;
            if (saria == null || saria.ModProjectile is not Saria)
                return false;

            int frame = saria.frame;
            if (frame < 0 || frame >= MarkerFrameCount)
                return false;

            Vector2? markerCenter = (saria.spriteDirection == 1
                ? RightMarkerCenters
                : LeftMarkerCenters)[frame];
            if (!markerCenter.HasValue)
                return false;

            Vector2 offset = (markerCenter.Value - MarkerSheetCenter) * saria.scale;
            position = saria.Center
                + new Vector2(0f, saria.gfxOffY)
                + offset.RotatedBy(saria.rotation);
            return true;
        }

        internal static bool TryGetMarkedProjectileSpawnPosition(
            Projectile saria,
            Vector2 projectileSize,
            out Vector2 position)
        {
            if (TryGetMarkedSpotPosition(saria, out Vector2 markedCenter))
            {
                position = markedCenter - projectileSize * 0.5f;
                return true;
            }

            position = default;
            return false;
        }

        internal static bool TryGetMarkedDustPosition(Projectile saria, out Vector2 position)
        {
            return TryGetMarkedSpotPosition(saria, out position);
        }

        private static Vector2?[] CreateMarkers(params (int frame, Vector2 center)[] entries)
        {
            Vector2?[] markers = new Vector2?[MarkerFrameCount];
            foreach ((int frame, Vector2 center) entry in entries)
            {
                if (entry.frame >= 0 && entry.frame < markers.Length)
                    markers[entry.frame] = entry.center;
            }

            return markers;
        }
    }
}
```

### `Items/Strange/SariaResources.cs`, first-form psychic `SpawnLocator`

Old:

```csharp
if (projectile.spriteDirection == -1 && Main.myPlayer == projectile.owner)
{
    Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 40, projectile.position.Y + 20, 0, 0, locatorType, (int)(projectile.damage), 0f, projectile.owner, projectile.whoAmI, 0);
}
if (projectile.spriteDirection == 1 && Main.myPlayer == projectile.owner)
{
    Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 70, projectile.position.Y + 20, 0, 0, locatorType, (int)(projectile.damage), 0f, projectile.owner, projectile.whoAmI, 0);
}
```

New:

```csharp
if (Main.myPlayer == projectile.owner)
{
    Vector2 spawnPosition = projectile.spriteDirection == -1
        ? projectile.position + new Vector2(40f, 20f)
        : projectile.position + new Vector2(70f, 20f);
    if (SariaAttackMarkedSpot.TryGetMarkedProjectileSpawnPosition(
        projectile,
        new Vector2(100f, 100f),
        out Vector2 markedSpawnPosition))
    {
        spawnPosition = markedSpawnPosition;
    }

    Projectile.NewProjectile(
        projectile.GetSource_FromThis(),
        spawnPosition,
        Vector2.Zero,
        locatorType,
        (int)(projectile.damage),
        0f,
        projectile.owner,
        projectile.whoAmI,
        0);
}
```

The existing `Locator` versus `Locator2` selection and the three frame calls at 47, 49, and 52 were not changed.

### `Items/Strange/SariaResources.cs`, water-form barrier spawn

Old:

```csharp
if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 40, projectile.position.Y + 20, 0, 0, barrierType, (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
```

New:

```csharp
if (Main.myPlayer == projectile.owner)
{
    Vector2 barrierPosition = projectile.position + new Vector2(40f, 20f);
    if (SariaAttackMarkedSpot.TryGetMarkedProjectileSpawnPosition(
        projectile,
        new Vector2(250f, 250f),
        out Vector2 markedBarrierPosition))
    {
        barrierPosition = markedBarrierPosition;
    }

    Projectile.NewProjectile(
        projectile.GetSource_FromThis(),
        barrierPosition,
        Vector2.Zero,
        barrierType,
        (int)(projectile.damage),
        0f,
        projectile.owner,
        player.whoAmI,
        projectile.whoAmI);
}
```

The existing HealBall choice between `IceBarrier` and `IceBarrierDummy` is unchanged. Both use the same frame-45 marked center with their 250x250 size.

### `Items/Strange/SariaResources.cs`, water-form `WaterBallStartup` spawn

Old:

```csharp
Vector2 handPosition =
    WaterBallStartup.GetHandPosition(projectile);
Projectile.NewProjectile(
    projectile.GetSource_FromThis(),
    handPosition - new Vector2(44f, 44f),
    projectile.DirectionTo(targetCenter) * 2f,
    ModContent.ProjectileType<WaterBallStartup>(),
    projectile.damage,
    0f,
    projectile.owner,
    projectile.whoAmI);
```

New:

```csharp
Vector2 handPosition =
    WaterBallStartup.GetHandPosition(projectile);
Vector2 startupPosition =
    handPosition - new Vector2(44f, 44f);
if (SariaAttackMarkedSpot.TryGetMarkedProjectileSpawnPosition(
    projectile,
    new Vector2(88f, 88f),
    out Vector2 markedStartupPosition))
{
    startupPosition = markedStartupPosition;
}

Projectile.NewProjectile(
    projectile.GetSource_FromThis(),
    startupPosition,
    projectile.DirectionTo(targetCenter) * 2f,
    ModContent.ProjectileType<WaterBallStartup>(),
    projectile.damage,
    0f,
    projectile.owner,
    projectile.whoAmI,
    1f);
```

The final `1f` is an internal `ai[1]` flag telling the startup projectile to use the marked position. It does not alter type, damage, velocity, targeting, or existing conditions.

### `Items/Sapphire/WaterBallStartup.cs`, preserve marked position during startup

Old:

```csharp
Projectile.Center = GetHandPosition(Main.projectile[parentIndex]);
```

New:

```csharp
Vector2 startupCenter = GetHandPosition(Main.projectile[parentIndex]);
if (Projectile.ai[1] > 0f
    && SariaAttackMarkedSpot.TryGetMarkedSpotPosition(
        Main.projectile[parentIndex],
        out Vector2 markedStartupCenter))
{
    startupCenter = markedStartupCenter;
}

Projectile.Center = startupCenter;
```

The old hand-position behavior remains the fallback when the startup was not marked or the current frame has no stored marker. `FireWaterBall()` still creates the actual `WaterBall` from the startup projectile's center.

### `Items/Strange/SariaExtensions1.cs`, remove temporary overlay

Old:

```csharp
projectile.SariaMaindraw(ModContent.Request<Texture2D>(attackArmTexturePath).Value, true, false, true, 1, 3, lightColor);

// The global marker follows the same frame and direction as the
// attack arm. Bug form's left attack arm is its own arm and does not
// use the left marker, while its right arm still uses the overlay.
if (Transform != 5 || isRight)
{
    string markerTexturePath = $"SariaMod/Items/Strange/GlobalSariaAnimations/SariaAttackArm{dirSuffix}Marker";
    projectile.SariaMaindraw(ModContent.Request<Texture2D>(markerTexturePath).Value, true, false, false, 1, 1, lightColor);
}
```

New:

```csharp
projectile.SariaMaindraw(ModContent.Request<Texture2D>(attackArmTexturePath).Value, true, false, true, 1, 3, lightColor);
```

The attack-arm source texture and animation call remain unchanged. Only the temporary marker overlay draw was removed.

### Removed assets

Removed exactly:

- `Items/Strange/GlobalSariaAnimations/SariaAttackArmLeftMarker.png`
- `Items/Strange/GlobalSariaAnimations/SariaAttackArmRightMarker.png`

## Commands and results

Inspected the dirty worktree, targeted source ranges, attack branches, projectile sizes, startup behavior, marker dimensions, and marker pixel colors with PowerShell, `rg`, and `System.Drawing`. Existing unrelated user modifications were preserved.

An `apply_patch` binary-delete attempt failed with `invalid utf-8 sequence`. No partial deletion occurred. The two exact PNG paths were then removed with explicit non-recursive `Remove-Item -LiteralPath` commands. Follow-up checks returned `exists=False` for both.

Build command:

```powershell
dotnet msbuild SariaMod.csproj /t:Compile /p:Configuration=Debug /p:TargetFramework=net6.0 /v:minimal
```

Result: exit code 0. The build emitted existing warnings in unrelated files and no compile errors.

Whitespace check:

```powershell
git diff --check
```

Result: no whitespace errors. Git reported existing LF-to-CRLF working-tree warnings.

Final targeted searches confirmed:

- The first-form calls remain at frames 47, 49, and 52.
- The water-form barrier and startup helpers are used only at frame 45.
- The charged branches remain separate.
- No marker overlay references remain in `SariaExtensions1.cs` or the marker directory.

## Remaining concerns

- No in-game visual or multiplayer test was run in this pass.
- The first runtime check should verify both facing directions, locator shots, both barrier variants, and WaterBall startup-to-fire continuity.
- No separate Saria-side dust spawn was present in these requested branches, so no dust call site was changed. The reusable `TryGetMarkedDustPosition` helper is available for later dust applications.

## 2026-08-22: Runtime position failure diagnosis

### User report

The user reported that the spawned positions were dramatically wrong even though the authored marker dots were exact.

### Cause identified

The marker pixels themselves were extracted correctly. The error was the conversion after extraction:

```csharp
position = markedCenter - projectileSize * 0.5f;
```

I treated the `Projectile.NewProjectile` argument as a projectile top-left position. For this API path, the supplied spawn coordinate is the projectile's intended spawn center. The extra half-size subtraction moved the spawned center up and left by:

- 50 pixels for the 100x100 locator projectiles.
- 125 pixels for the 250x250 ice barriers.
- 44 pixels for the 88x88 WaterBall startup.

That is why the results were far away from the green dots. The marker coordinate conversion itself, based on `SariaMaindraw`'s centered 128x80 frame, was the correct part.

There is also an existing related conversion in `WaterBallStartup.FireWaterBall()`:

```csharp
Projectile.Center - new Vector2(44f, 44f)
```

That line predates this MarkedSpot pass but uses the same incorrect top-left assumption for the actual WaterBall spawn and must be reviewed together with the helper correction.

### Status

No code correction was made during this diagnostic response. The next correction should remove the half-size subtraction from the marked-spawn helper and preserve the marker center directly for `Projectile.NewProjectile`. The existing default fallback positions should remain unchanged until the user approves the correction.

## 2026-08-22: Corrected marked-center conversion

The user approved fixing the reported position error.

### Exact changes

File: `Items/Strange/SariaAttackMarkedSpot.cs`

Old:

```csharp
internal static bool TryGetMarkedProjectileSpawnPosition(
    Projectile saria,
    Vector2 projectileSize,
    out Vector2 position)
{
    if (TryGetMarkedSpotPosition(saria, out Vector2 markedCenter))
    {
        position = markedCenter - projectileSize * 0.5f;
        return true;
    }
```

New:

```csharp
internal static bool TryGetMarkedProjectileSpawnPosition(
    Projectile saria,
    out Vector2 position)
{
    if (TryGetMarkedSpotPosition(saria, out Vector2 markedCenter))
    {
        position = markedCenter;
        return true;
    }
```

The helper now returns the authored marked center directly. The projectile-size argument was removed because `Projectile.NewProjectile` receives the intended spawn center in these call paths.

File: `Items/Strange/SariaResources.cs`

Removed the size arguments from the three helper calls:

```csharp
new Vector2(250f, 250f)
new Vector2(88f, 88f)
new Vector2(100f, 100f)
```

The existing fallback positions remain unchanged when no marker exists:

- Barrier fallback: `projectile.position + new Vector2(40f, 20f)`.
- WaterBall startup fallback: `handPosition - new Vector2(44f, 44f)`.
- Locator fallback: the existing left `(40f, 20f)` and right `(70f, 20f)` offsets.

File: `Items/Sapphire/WaterBallStartup.cs`

Old:

```csharp
Projectile.Center - new Vector2(44f, 44f),
```

New:

```csharp
Projectile.Center,
```

This makes the final WaterBall center remain at the marked startup center instead of applying the same erroneous half-size shift again.

### Verification result

The correction was verified on 2026-08-22.

Commands run:

```powershell
dotnet msbuild SariaMod.csproj /t:Compile /p:Configuration=Debug /p:TargetFramework=net6.0 /v:minimal
git diff --check
rg -n -C 3 "TryGetMarkedProjectileSpawnPosition|position = markedCenter|SariaAttackMarkedSpot|Projectile\\.Center - new Vector2\\(44f, 44f\\)" Items/Strange/SariaAttackMarkedSpot.cs Items/Strange/SariaResources.cs Items/Sapphire/WaterBallStartup.cs
```

Results:

- The compile command exited with code 0.
- `git diff --check` reported only the repository's existing LF-to-CRLF working-copy warnings. It reported no whitespace errors.
- The targeted search confirmed that the helper now returns `position = markedCenter`, all three SariaResources call sites use the no-size overload, and WaterBallStartup fires WaterBall from `Projectile.Center`.
- The fallback offsets and attack conditions were not changed by this correction.
- No runtime game test has been run yet, so the remaining verification is to launch the affected attacks in-game and compare the projectile centers to the authored green-dot marker centers.

### Omega Shenron supervisor review

Omega Shenron reviewed the complete position-failure ledger before this correction. His independent diagnosis matched the implemented fix: the marked positions were being converted from centers to top-left coordinates even though these `Projectile.NewProjectile` call sites need the authored world-space center. He also confirmed that no direction, attack-arm, targeting, or attack-AI change was needed for this correction. Omega identified the expected erroneous shifts as 50 pixels for the locator, 125 pixels for the IceBarrier, and 44 pixels for the WaterBall startup and final WaterBall paths. The correction removes those shifts without changing the fallback offsets.
