# IceBurst Visual Spawn Failure Ledger

## Subject

Adapting the IcyWindVisual spawn call to the installed tModLoader `Projectile.NewProjectile` API.

## Attempt 1

- Approach: Spawn each visual with the vector-position overload and three custom AI values, using the scale, initial rotation, and rotation speed as `ai[0]`, `ai[1]`, and `ai[2]`.
- Intended change: Pass `Projectile.Center`, zero velocity, the visual projectile type, zero damage, zero knockback, the owner, and three visual parameters.
- Diagnostic: The build reported that the vector-position overload was unavailable for this tModLoader version.
- Result: Compile failed. The approach was replaced with the available X/Y position form.
- Rollback status: No user changes were rolled back. The call was mechanically adapted for the next attempt.

## Attempt 2

- Approach: Keep the X/Y position overload while still passing three custom AI values to preserve scale, rotation, and rotation speed.
- Intended change: Replace the vector position argument with `position.X` and `position.Y`.
- Diagnostic: `IceBurst.cs(218,28): error CS1501: No overload for method 'NewProjectile' takes 12 arguments`.
- Result: Compile failed. This confirms the installed API supports fewer custom AI arguments than the attempted call.
- Rollback status: No rollback performed. The next attempt must encode the visual parameters within the supported argument count.

## Next approach

Use the verified X/Y overload with its two supported custom AI slots. Store scale and initial rotation in those slots, derive the remaining turn rate deterministically from the synchronized projectile identity and lifetime, then rebuild before any further behavior changes.

## Omega Shenron review

- Review: The next approach is genuinely different because it removes the unsupported third custom AI value instead of retrying either failed overload shape. The X/Y overload itself is acceptable only after confirming the local known-good two-AI-argument call pattern.
- Loop check: Do not retry a three-AI-argument call or assume the vector overload exists. Use projectile identity for the unsent turn-rate variation.

## Attempt 3

- Approach: Confirmed the local two-AI-argument `NewProjectile` pattern, sent scale and initial rotation only, and derived each visual's turn rate from its synchronized projectile identity and elapsed lifetime.
- Diagnostic: `dotnet tModLoader.dll -server -build ...` completed with `Compilation finished with 0 errors and 425 warnings` and `Packaging: SariaMod`.
- Result: Compile and packaging succeeded.
- Rollback status: No rollback. The corrected implementation remains in place.
