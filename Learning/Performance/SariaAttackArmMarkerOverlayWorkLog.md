# Saria Attack-Arm Marker Overlay Work Log

## 2026-08-22: Global attack-arm marker overlays

### Request

Use the supplied global right and left marker sheets as same-frame overlays over Saria's attacking arm for every form except the bug form. Select the marker by facing direction, and do not alter the underlying arm animations or attack behavior.

### Files inspected

- `Items/Strange/SariaExtensions1.cs`
- `Items/Strange/Saria.Draw.cs`
- `Effects/Saria/SariaDrawingExtensions.cs`
- `Items/Strange/GlobalSariaAnimations/SariaAttackArmRightMarker.png`
- `Items/Strange/GlobalSariaAnimations/SariaAttackArmLeftMarker.png`
- Directional attack-arm sheets under `Items/Strange/2SariaAnimations/`

### Supervisor review

Omega Shenron reviewed the complete WaterBall failure ledger and the current draw path. The review recommended inserting the marker immediately after the existing `SariaAttackArmTopDraw` attack-arm draw, using `DoesitTrail: false` so the marker uses the current frame without creating a second trail.

### Exact code change

File: `Items/Strange/SariaExtensions1.cs`

Old:

```csharp
string attackArmTexturePath = $"SariaMod/Items/Strange/{Transform + 1}SariaAnimations/{Transform + 1}SariaAttackArm{dirSuffix}";
projectile.SariaMaindraw(ModContent.Request<Texture2D>(attackArmTexturePath).Value, true, false, true, 1, 3, lightColor);
```

New:

```csharp
string attackArmTexturePath = $"SariaMod/Items/Strange/{Transform + 1}SariaAnimations/{Transform + 1}SariaAttackArm{dirSuffix}";
projectile.SariaMaindraw(ModContent.Request<Texture2D>(attackArmTexturePath).Value, true, false, true, 1, 3, lightColor);

// The global marker follows the same frame and direction as the
// attack arm. Bug form has its own arm and does not use this overlay.
if (Transform != 5)
{
    string markerTexturePath = $"SariaMod/Items/Strange/GlobalSariaAnimations/SariaAttackArm{dirSuffix}Marker";
    projectile.SariaMaindraw(ModContent.Request<Texture2D>(markerTexturePath).Value, true, false, false, 1, 1, lightColor);
}
```

### Scope protection

- No attack-arm source sheets were edited.
- No frame progression, targeting, attack timing, projectile spawning, WaterBall logic, or form transition logic was edited.
- No marker trail timer or historical-position processing was added.
- `Transform == 5` is excluded.

### Verification

- `dotnet msbuild SariaMod.csproj /t:Compile /p:Configuration=Debug /p:TargetFramework=net6.0 /v:minimal` completed with exit code 0.
- `git diff --check` completed without whitespace errors; existing LF-to-CRLF warnings were reported for the dirty worktree.
- Exact changed lines were inspected at `Items/Strange/SariaExtensions1.cs:902-923`.
- No in-game visual capture has been run.

## 2026-08-22: Keep the bug form's right marker

### Correction

The initial implementation excluded the entire bug form. The user clarified that only the bug form's left attack arm is a separate arm and should omit the marker. The right-facing bug attack arm should still receive the right marker.

Old:

```csharp
if (Transform != 5)
```

New:

```csharp
if (Transform != 5 || isRight)
```

This leaves every non-bug form unchanged, keeps the bug form's right marker, and skips only the bug form's left marker.
