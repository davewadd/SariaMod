# Relaxed Follow reset, October 15, 2026

The approved reset makes Relaxed an activation state for existing Follow. It removes the independent Relaxed controller and the entire adaptive training workflow. No subagents, Visual Studio, interactive game launch, branch change, commit, or remote operation were used.

## Implementation

- `Items/Strange/Saria.RelaxedFollow.cs` retains the toggle and synchronized flag, and activates ordinary Follow. Manual Link Cable and cable orders take precedence. There is no separate Relaxed route allowance, controller, gravity/jump selection, waypoint steering, learned speed, or direction stabilization.
- The original trail block from `Saria.AI.cs` is now `Saria.FollowTrail.cs`. A normalized source comparison confirms the body is unchanged except the target-center parameter and removal of the obsolete Relaxed exclusion. It retains trail placement, dot selection, short dot searches, shortcuts, and teleport recovery. The existing near-visible-player case and its constants were not redesigned.
- `Saria.FollowPath.cs`, `Saria.FollowSurfaces.cs`, `Saria.RemoteMovement.cs`, and manual-control gates no longer route Relaxed through the deleted controller. `Saria.Separated.cs` includes active Relaxed in the existing independent enemy targeting/spawn-anchor eligibility.
- A water-shore support helper formerly housed in the Relaxed file is retained in `Saria.LinkCableMovement.cs`. No manual collision algorithm was replaced. Manual player-control recording and learned playback injection are removed.
- Training observation supplies a cached geometry-only player target for the existing Follow system. The owner remains the actual player for buffs, items, ownership, and environmental state. The idle wall scan accepts that same geometry target. Its original public entry point still uses the owner as before.
- The training UI retains start, pause/resume, stop, retry, Previous/Next, section selection, full run, continue from here, movable/collapsible panels, readable labels, cursor/input capture, sounds, objective display, and the menu keybind. Full runs advance automatically. Single sections wait for the user.
- Demonstrations, policies, templates, name/save/copy/merge/select controls, selected-style hover text, feedback comments, review panels, and behavior adjustments are removed from runtime source. Existing saved data is left inert; no user recordings or personal worlds were deleted.
- The world/course generation, structures, scripted encounters, music boxes, travel, and personal world persistence remain. The course shows the actual Follow route instead of computing a second Saria-to-dot path. The simulated player's own course route is reused until it needs replacement.
- Section recordings and issue flags remain diagnostic only. A flag saves the current section's earlier activity and Follow snapshot. Stopping deletes unflagged pending observation data.

## Cause of the old slowdown

The deleted Relaxed controller repeatedly aimed its direct planner at the moving idle destination with a 200-tile allowance. A failure could trigger another search with the 450-tile player allowance. Training separately recomputed a Saria-to-dot route every 30 updates. This duplicated work and bypassed ordinary Follow's stable trail-dot routing. The reset removes those extra planners. It does not claim that a long search is always expensive or that live-game frame rates were measured.

## Validation

- Background restore and compile passed (`BuildTrainingDimension.ps1 -Phase FollowResetReady`).
- TrainingDimension harness: 646 assertions, including course routes, native save/reload, travel guards, delayed loading, stop during fade, Previous/Next, retry, automatic full-run continuation, simulated target isolation, absence of adaptive runtime types, and flagged-record retention.
- UI harness: 73 assertions, including cursor restoration after layer masking, readable labels, menu sounds, dragging/focus release, and hide/show keybind behavior.
- Link Cable regression harness: 226,782 assertions, including installed-engine collision/movement, water/shore behavior, multiplayer serialization/interpolation, camera, UI cancellation, and Relaxed versus ordinary Follow routing.
- The distant-target fixture retained its selected dot across 120 target updates, with the existing teleport timer active. Its final run took 314.40 ms total. This is a synthetic fixture, not an in-game FPS measurement.
- Packaging verified that the course, UI, and movement harnesses tested the same DLL. No manual in-game playtest was performed.

The staged package is `Performance/Temporary/Builds/TrainingDimension/Mods/SariaMod.tmod`. It was not installed over the running mod. DLL SHA256: `A84CDEABC3D0204DD66D4C4A6F41DAAD2200426A63C627C243537C58558E4C26`. Package SHA256: `9F1B3601192668A31FA3CA39F05FA50EAE09F1DACE68EC5CF69EDEDE5D470954`.

## Integration failures caught before packaging

- The first compile identified the shared water-shore helper in the removed Relaxed file. It was preserved with the movement code.
- A generated edit inserted header hit-testing into drawing as well as input. The compiler identified the misplaced statements; only the input method retains them.
- The UI harness needed its FairyPlayer registration because the observation panel now captures overlapping controls while compact. The fixture was corrected, and runtime cursor/capture checks passed.
- The new full-run continuation fixture initially remained in Terraria's main-menu state. Explicit active-world setup and status logging reproduced that guard, then verified automatic continuation without changing production navigation to accommodate the fixture.

## In-game checks after installing the staged build

1. Toggle Relaxed with the Feeling Rod, walk around obstacles and far away, and verify the normal Follow dots and teleport recovery.
2. Verify enemies can target Saria in Relaxed, and manual Link Cable movement still overrides following.
3. In TrainingDimension, Start a section, use Next and Previous during observation, then Retry. The camera and observation should remain active.
4. Run Full run, or use Continue all during a section. Completion should advance automatically; Stop and the menu keybind should remain usable.
5. Confirm the course still has its saved edits and scripted encounters, the Follow route is visible, and Flag issue preserves a diagnostic recording. There should be no AI setup, demonstration, feedback, or style controls.

## Authorized backup and saved-data deletion, October 15, 2026

After the reset, the user explicitly requested erasing the obsolete backups and saved adaptive data as well. Removed `FollowResetBackup`, both October 12 Relaxed source backup folders, and the old `SariaRelaxedFollow` and `SariaRelaxedTraversal` staged builds, totaling 91 backup files. Removed 39 old training data files, including four AI setups, two demonstration/run drafts, and obsolete observation recordings (one was empty). Approximately 195.76 MiB was removed in total.

Automatic approval review rejected the initial whole-folder recording cleanup because a current Follow recording could be lost. The narrower cleanup used an inspected per-file manifest, excluded issue flags and records whose header identifies normal Follow, verified file hashes before deletion, and removed only those files. Empty legacy folders were removed afterward without recursive deletion. The manifest in `Performance/Temporary/Reports/ObsoleteAdaptiveDataRemovalManifest.json` contains only paths, hashes, and metadata, not the deleted recordings.

The current normal-Follow observation, both flagged issue reports, personal world/character saves, current source, and current staged TrainingDimension package were preserved. Current package SHA256 remains `30536E714E7E6EE2D9829E0B15B933AD5ED06779B21F40F0ED661617639D40DA`. No rebuild or game launch was needed for this data-only cleanup.
