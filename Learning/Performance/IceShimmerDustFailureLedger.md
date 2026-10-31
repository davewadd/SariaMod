# IceShimmerDust Failure Ledger

## Subject

Tracking animation age for the new `IceShimmerDust` ModDust on the installed tModLoader API.

## Attempt 1

- Approach: Use `Dust.frameCounter` as the shimmer's local age and animation timer while using `Dust.fadeIn` for the starting scale.
- Exact change: Initialize `dust.frameCounter = 0` in `OnSpawn` and read/increment it in `Update`.
- Diagnostic: The tModLoader build reported `IceShimmerDust.cs(29,18)` and `(39,28)`, `CS1061`, because `Dust` has no `frameCounter` definition.
- Result: Compile failed before the new dust could load.
- Rollback status: No user changes were rolled back. The unsupported field references were replaced.

## Next approach

Use the supported `Dust.alpha` integer as the bounded local age counter. Keep the visual fade in `GetAlpha`, store the initial scale in `Dust.fadeIn`, and continue setting the frame rectangle explicitly within the 18x80 texture.

## Verification note

- Approach: Rebuilt after replacing the unsupported field references, then captured the complete tModLoader output and direct process status.
- Diagnostic: Compilation completed with 0 errors and 425 warnings. Packaging reached `SariaMod`, then `TmodFile.Save` reported that `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod` was in use by another process and returned exit code 1.
- Result: Source compilation succeeded. Package verification is blocked by the external file lock, not by the IceShimmerDust code.
- Rollback status: No rollback. No process was terminated and no package file was deleted or overwritten.

## Attempt 2

- Approach: Let the shimmer linger slightly longer during its final fade after the animation loop boundary.
- Exact change: Increased `FadeOutTicks` in `Dusts/IceShimmerDust.cs` from 8 to 12, extending the total local age from 20 to 24 ticks while preserving the growth, four-frame animation, scale, and fade phases.
- Diagnostic: The required tModLoader build completed with 0 compilation errors and 425 existing warnings. `git diff --check` passed, and the packaged mod was refreshed successfully.
- Result: The shared shimmer now fades out over four additional frames. This intentionally applies to IceBurst and the new chilled WaterBall shimmers.
- Rollback status: No rollback. The extension is retained pending manual in-game visual confirmation.
