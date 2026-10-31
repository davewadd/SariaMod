# TrainingDimension demonstration course

TrainingDimension is a single-player course for recording movement while manually controlling Saria through Link Cable. Demonstrations can be previewed before saving. The preview uses recorded movement choices through the existing Link Cable physics and collision code, with positional correction and the existing A* for recovery. It does not change following outside TrainingDimension or train a general AI model.

## Using it

1. Use TrainingDimension in single-player. The original world and character save through the normal Terraria travel lifecycle, with a fade during loading. Multiplayer travel is blocked.
2. Summon Saria, activate Link Cable, and hold the Heal Ball. The first recording arms automatically. Each recording, reset and preview fades out, places Saria at its start, fades in and waits three seconds. Leaving manual control pauses the countdown or exercise. The real player stays at the entrance.
3. Follow the golden simulated-player dot. Cyan is the suggested A* path from Saria to the dot, gold is the dot's upcoming route, and dim pink is your recent movement. Paths remain visible without requiring the projectile debug option. Searches use Saria's existing 2 by 3 footprint and 200 allowance. A legend appears in the panel.
4. Follow objectives test how you respond to geometry. Independent objectives show a destination without prescribing a route. Pause holds the dot but continues recording manual movement. Previous/Next step and Mark correction remain available. Raw mistakes are retained.
5. At the end, or with Finish + preview, Saria returns to the beginning and performs the demonstrated movement herself using actual collision, acceleration, jumps, gravity and hovering. The preview can pause if blocked; it cannot bypass walls by replaying positions. Stop preview returns control.
6. Preview draft retries without saving. Save draft keeps the run. Reset run deletes only the current draft after pending writes close and starts a new recording. It does not reset construction or delete saved runs.
7. Previous/Next run selects an individual saved run or Combined. Preview saved loads files afresh. Combined selects demonstrated sections from the saved runs, preferring completed sections, fewer marked corrections/recoveries, and fewer stalls. It does not average conflicting jump decisions. Delete saved removes the selected individual run. Deleting its file also removes its contribution; an active preview stops if a source file disappears.
8. Use the dimension item again to save construction and return home. Save and Quit also saves the personal course and restores the original character at the menu. An unfinished draft can be reviewed next visit.

The course uses a practice copy of the current character on each visit. Training inventory and progression do not replace the original character. Course construction and chest contents persist. Chests currently provide scenery and player-activity objectives, not Saria's future inventory system. Music boxes, Strange Bookcases and ordinary bookcases provide interaction destinations.

## Expanded map and exercises

The world is 2400 by 800 tiles and remains empty outside the course. The original training strip is retained. The eastern wing adds a layout adapted from the user's `Tall cabin.TEditSch`, narrow and high ledges, reading rooms, a three-tile entrance and opposing L-shaped tunnel bends with platform descents.

The complete 979 by 265 layout from `Castle Bigger.TEditSch` is included at tile (1200,120), without cropping. Its geometry is adapted to Pearlwood and the course's forest setting. Doors, empty chests, bookcases, music boxes, torches, platforms, stair slopes and solid geometry are reconstructed. This is not an inventory or wiring import. Exercises visit the courtyard, balconies, central staircase, library, upper tower, long bridge and lower gallery. Independent objectives allow alternative routes back through those spaces.

Older personal worlds expand within Terraria's already allocated tile and map buffers. Existing coordinates, construction, chests and tile entities stay in place. Before expansion, the original `.wld` and `.twld` are copied once to `Backups/BeforeCastleExpansion`. New wings are generated only if their designated areas are empty. Occupied areas are preserved and the user is told to skip unavailable objectives. Normal worlds are unaffected.

Scripted encounters wait for both the dot and Saria to arrive, then allow a two-second setup before enemies approach from a distance. The Wraith encounter includes a slime and a ranged enemy first, followed by a Wraith from the far side of a wall. During scripted NPC AI only, the simulated player position substitutes for the real player's position; the real position and velocity are restored even if AI throws. No ambient enemies spawn.

While a run is active, leaving the course bounds returns Saria to her last supported spot before she falls far into the empty world. The fall is recorded. A preview pauses after recovery. This is a course boundary measure, not a general background-renderer change.

## Storage and learning limits

- Personal world: `SubWorlds/Saves/<character GUID>/TrainingDimension/TrainingDimension.wld` and `.twld`.
- Practice character and native map: `SubWorlds/Saves/<character GUID>/PracticeCharacter/`.
- Native save archives: `Backups` beside the private world/character.
- Distributed installs without this checkout use `Main.SavePath/SariaMod/SubWorlds` instead.
- Drafts: `Performance/Temporary/Logs/TrainingDimension/<character GUID>/*.draft.jsonl`.
- Accepted runs: the same directory's `Saved/*.jsonl`.
- Records include objectives, raw input, movement examples, Saria state, routes, nearby enemies, tile snapshots, attack-projectile creation, correction/recovery markers and missing-record counts.

Saved files are the only persistent source of adjusted preview behavior. Repeating the course supplies alternative examples from which Combined can choose; it does not itself improve the A* algorithm or teach movement on arbitrary unseen terrain. Preview currently reproduces movement and form choices, not manual item-interaction clicks or attack aiming. Those events remain in the raw records for later analysis.

## Verification and manual checks

The native runtime harness checks all prescribed A* legs and independent destinations, native tile/world serialization, enlargement with construction retention, character isolation, travel guards, fade lifecycle, single-pixel route rendering dimensions, draft/save/delete ownership and flush ordering, combined section selection, and preview source handling. The movement harness compares recorded and previewed motion through native collision at normal and fast speeds and the actual recording cadence, alongside the existing Link Cable regression suite.

The expanded castle, tunnel comfort, visible routes, sound/interaction destinations, enemy pacing, preview controls and construction persistence still need in-game confirmation. No game or Visual Studio session is launched by the verification scripts. The tested mod is staged at `Performance/Temporary/Builds/TrainingDimension/Mods/SariaMod.tmod`, without overwriting the installed mod.

The large-line rendering defect came from scaling the entire MagicPixel texture as though it were a single pixel. World-space route lines and the dot now use an explicit one-pixel source rectangle. The schematic converter also uses the format version's frame-important list when supplied; old version 192 does not store water-candle frames, unlike current tile metadata. Using current frame metadata on the larger castle was caught by a run-length diagnostic before any world was modified.

## First in-game travel failure, October 12

The first attempt reached world selection behind an incomplete black overlay. The client log recorded successful home saving, training generation and world-save validation, but never `LoadingTraining`. The generated `.wld` and `.twld` exist and were retained.

Cause: generation completion was polled in `ModSystem.UpdateUI`. Although Main calls `SystemLoader.UpdateUI` during menus, that dispatcher explicitly skips the mod callbacks when `Main.gameMenu` is true in tModLoader 2022.9.48.2. Inspect the called dispatcher, not just its caller. Testing the generation and fade methods separately missed this lifecycle condition.

Correction: await the generation task and queue its completion using `Main.QueueMainThreadAction`, which the native update consumes in menus. The continuation checks that its visit and generation task are still current before proceeding. Errors use the same main-thread route. The fade now covers the graphics viewport rather than the zoom-adjusted `Main.screenWidth` and `Main.screenHeight`.

The regression harness reproduces native UI callback suppression in menus, then exercises successful, failed and already-completed generation tasks through Terraria's actual main-thread queue. Transition diagnostics now include menu and generation/load state. Evidence is in `Performance/Temporary/Logs/TrainingDimension-MenuFailure-evidence.log`. Full in-game travel still needs a retry with the corrected package.

## Preview timing regression

The movement harness also reproduces a fast-speed failure with three-tick recording intervals. Comparing each live frame against the older sample made positional correction oppose correctly demonstrated movement. The reference now interpolates between recorded positions for the current held-input time, and advancement checks the end of that interval. Only the reference moves; Saria still traverses the world through normal movement and collision. Normal and fast recorded controls are tested at both one- and three-tick sampling intervals.
