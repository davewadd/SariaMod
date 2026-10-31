# Potion Accessory Failure Ledger

## Clicks passing through the storage panel

### Attempt 1, UI-level mouse capture

- Exact changes: the panel sets `Player.mouseInterface` while the pointer is inside its bounds and clears the vanilla left/right mouse-release flags while a button is held.
- Diagnostic: the user reported that inventory items underneath the panel could still be picked up when clicking inside the panel. The UI-level flags alone do not stop `ItemSlot.LeftClick` from processing the underlying array slot.
- Result: failed in user testing, as reported.
- Rollback status: none. Replaced by a direct item-slot input interception.

### Attempt 2, direct item-slot interception

- Exact changes: intercept vanilla `ItemSlot.LeftClick` and `ItemSlot.RightClick` calls while the pointer is over the panel; record the panel bounds for the current game update so retrieval or another panel action cannot close the UI and expose the underlying slot later in the same update.
- Diagnostic: compilation produced `SariaMod.dll` with the array-slot hooks. The tModLoader package step then failed because the installed `SariaMod.tmod` was locked by another process; the game/package was left untouched. A compile-only MSBuild target later completed successfully.
- Result: source compilation passed; package refresh and in-game click-through verification remain pending.
- Rollback status: none.

## Slot feedback size and tooltips

### Attempt 1, fixed-size hit bounds and underlying hover state

- Exact changes: the panel used a fixed 52-pixel slot hitbox/highlight and did not explicitly forward hover to the stored-item array. Vanilla inventory hover could therefore supply the tooltip while the panel covered it.
- Diagnostic: the screenshots show the insert feedback larger than the rendered slot, the accessory tooltip appearing over the panel, and a Swiftness Potion tooltip matching an item underneath rather than the special slot.
- Result: failed in user testing, as reported.
- Rollback status: none. Corrected in place.

### Attempt 2, full-size slot tile and explicit hover routing

- Exact changes: keep the 52-pixel slot hitbox and highlight, draw the vanilla tile at full 52-pixel scale regardless of `Main.inventoryScale`, route hover over the custom slot through vanilla `ItemSlot.MouseHover` for the accessory's stored-item array, suppress other item-array hover while the pointer is over the panel, and suppress the source accessory tooltip while its panel is open. Added hover-transition log fields for stored item type, cursor item type, and slot size. Right-click opening from the equipped armor array remains supported.
- Diagnostic: compilation produced `SariaMod.dll` including the hover hook. The tModLoader package step failed because the installed `SariaMod.tmod` was locked by another process; the game/package was left untouched. A compile-only MSBuild target completed successfully. In-game verification remains pending.
- Result: source compilation passed; package refresh and in-game tooltip/slot verification remain pending.
- Rollback status: none.

## Hover feedback and test potion recipe coverage

### Attempt 1, initial UI feedback and potion recipe filter

- Exact changes: added a custom darker border for an insertable slot, hover and grab sounds, mouse input capture over the panel, and free test recipes selected only by `Item.potion`.
- Diagnostic: user reported that hovering the item made it flash every frame and that only healing potions appeared. Code review confirms the recipe filter used only `sample.potion`, which is too narrow for timed buff potions. The hover feedback relied on one-frame pointer state without stabilization. The equipped-item right-click hook also toggled without checking the right-click edge.
- Result: failed in user testing, as reported.
- Rollback status: none. The behavior is being corrected in place.

### Attempt 2, broader potion detection and stable hover feedback

- Exact changes: include items marked as potions or drinkable items with a timed buff; require a fresh right-click edge before toggling from inventory or equipped slots; require two consistent update frames before changing the highlighted slot; log UI open/close and hover-state transitions to the mod log, rate-limiting hover diagnostics.
- Diagnostic: the first compile caught that `Item.flaskTime` is static and cannot be used to classify a specific item. That invalid item-level check was removed. The two-frame stability check suppresses one-frame hover changes, and transition logs can show whether the panel or insert-ready state is repeatedly changing.
- Result: corrected source compiled and packaged with 0 errors. The reported hover behavior still needs runtime retesting.
- Rollback status: no rollback performed.

## Right-clicking a pouch while equipped

### Attempt 1, standard player arrays only

- Exact changes: the right-click hook opened the panel only when the clicked item came from `player.inventory` or `player.armor`, with a fresh right-click edge.
- Diagnostic: the user reports that right-clicking the pouch while it is in an accessory slot does not open the panel. Local tModLoader API inspection confirms dedicated contexts for vanilla and modded accessory slots, so an equipped item can be passed through a different item array.
- Result: failed in user testing for accessory-slot interaction.
- Rollback status: none. Replaced by context-aware accessory-slot routing.

### Attempt 2, route pouch items from item-slot arrays

- Exact changes: let the array-slot hook handle a pouch in any item-slot array while the player inventory is open; classify the incoming context as a player array, known vanilla/modded accessory slot, or other array; pass the source array into the UI state so it stays bound to an equipped pouch; retain a rate-limited right-click route log with context and edge state.
- Diagnostic: the installed tModLoader API defines separate constants for vanilla and modded accessory-slot contexts. Compile-only MSBuild succeeded with no errors; runtime route and equipped-slot behavior still need in-game verification.
- Result: failed in user testing, as reported. The change still depended on the later `ItemSlot.RightClick` callback, which does not reliably capture the equipped-slot click in the user's setup.
- Rollback status: no rollback performed.

### Attempt 3, capture the hovered equipped slot before vanilla right-click handling

- Exact changes: hook `ItemSlot.OverrideHover(Item[], context, slot)`, which vanilla calls only after the cursor is inside that slot's bounds; on a fresh right-click edge, open/close the pouch, retain its source array, and consume the edge before vanilla can unequip it. Keep the later right-click hook as a fallback and log which input route was reached.
- Diagnostic: the intermediate assembly compiled from this source contains `OnItemSlotOverrideHover`. The installed `.tmod` is timestamped 18:02:46, while the source/intermediate assembly changed at 18:12; the running Terraria client started at 18:06:55 and therefore loaded the prior package. The package was left untouched while the client is running.
- Result: source compilation passed; Attempt 3 has not yet been tested in-game because the current client has the previous package loaded.
- Rollback status: no rollback performed.

## Special accessory and stored-item tooltip placement

### Attempt 1, absolute cursor-coordinate replacement after vanilla placement

- Exact changes: added an IL hook to `MouseText_DrawItemTooltip` that replaced the tooltip X/Y arguments with positions derived directly from `Main.mouseX` and `Main.mouseY` plus the measured tooltip width and height. It applied only to equipped accessory slots and stored items in the custom panel.
- Diagnostic: the user reports that these tooltips appear far toward the middle of the screen, shift left and right unexpectedly, and sit too low relative to the cursor. Cecil inspection of the local tModLoader assembly shows that `MouseText_DrawItemTooltip` first adjusts its X/Y arguments for `toolTipDistance` and cursor/UI state, then applies screen-edge positioning; the previous hook replaced those final coordinates after Terraria's positioning logic. The tooltip background uses bounds based on X-14, Y-9, width+28, and height+13.
- Result: failed in user testing, as reported.
- Rollback status: no rollback performed; the positioning hook is being revised in place.

### Attempt 2, adjust before vanilla clamping with a forward-scanned size local

- Exact changes: moved the IL injection before Terraria's screen-clamp logic, switched the size lookup to scan forward from the start of the draw routine, and added once-per-second logging for the selected placement.
- Diagnostic: user reports that the tooltip still stays far from the cursor and only follows horizontal movement. Cecil inspection shows the forward scan selects local `V_39`, the dimensions of an individual tooltip line at instruction 598, instead of local `V_16`, the complete tooltip bounds used by the background at instruction 728. Using line dimensions makes the placement reserve too little width and height, explaining why the actual tooltip card extends away from the cursor. The position logger also did not report fallback decisions.
- Result: failed in user testing, as reported.
- Rollback status: no rollback performed; the bounds lookup and fallback diagnostics are being corrected in place.

### Attempt 3, use the size local nearest the tooltip background

- Exact changes: select the `Vector2` local used immediately before the tooltip background draw instead of the first `Vector2` encountered in the method; retain pre-clamp positioning; clamp the tooltip to the top edge rather than reverting to vanilla when there is insufficient space above the cursor; try the right side only when there is insufficient room to the left. Add rate-limited logs for placement/fallback and the selected bounds local.
- Diagnostic: Cecil inspection confirmed the nearest bounds local is `V_16`; `V_39` was only an individual tooltip-line size. The user's screenshot still shows the custom tooltip stranded near the screen center while the normal Slime Staff tooltip remains beside the cursor. The source positions the special tooltip from raw `Main.mouseX`/`Main.mouseY`, while Terraria's vanilla tooltip draw uses its own `X`/`Y` arguments and UI/cursor offsets. This shows the absolute screen-coordinate anchor is not in the same draw coordinate space as the vanilla tooltip.
- Result: failed in user testing, as shown in the screenshots.
- Rollback status: no rollback performed; the next change derives the special position from the incoming vanilla tooltip coordinates.

### Attempt 4, offset Terraria's vanilla tooltip coordinates

- Exact changes: derive the cursor anchor from `MouseText_DrawItemTooltip`'s incoming X/Y arguments, subtract the exact vanilla cursor, held-item, thick-cursor, and opaque-box offsets, then shift by the full measured card dimensions. Inject after those vanilla offsets but before its screen-edge clamp. Keep top/side edge handling and log both vanilla and derived cursor coordinates.
- Diagnostic: source compilation passed. Cecil verification confirms the selected complete tooltip bounds are local `V_16`, the new injection point is before the vanilla screen clamp at IL_657, and the tooltip background is drawn at IL_752. This avoids mixing raw mouse coordinates with the tooltip's UI draw coordinates, which the screenshots show were not aligned.
- Result: failed in user testing. The user reports this attempt brought back the original behavior where the tooltip overlaps and covers the content. The reconstructed cursor anchor/offset strategy therefore did not preserve the expected vanilla-adjacent placement and is not an acceptable fix.
- Rollback status: no rollback performed.

## Omega Shenron supervisor review

- Omega Shenron received and reviewed the complete failure ledger and the current tooltip hook/helper excerpt before the next attempt.
- No-repeat findings: raw `Main.mouseX`/`Main.mouseY` placement after vanilla positioning failed; moving before the clamp with the wrong line-size local `V_39` failed; using full-card local `V_16` with raw mouse coordinates failed; reconstructing the cursor by subtracting guessed offsets from incoming vanilla X/Y failed. Do not repeat these with different constants, nearby injection points, or another size-local scan.
- Review recommendation: before another placement change, record the actual `DrawInvBG` rectangle and the hovered accessory/stored-slot rectangle in the same update and coordinate space, plus a loaded-build identity. Compare the measured rectangles to distinguish coordinate conversion errors from later vanilla clamping or a stale package. Only then choose a new placement strategy and verify it does not intersect the hovered item.
- Root cause remains unproven until a runtime trace confirms the build identity and actual rectangles. Omega Shenron remains assigned to review subsequent attempts on this unresolved subject.

### Attempt 5, runtime tooltip geometry diagnostics

- Exact changes: add an `ItemSlot.Draw` hook that records the hovered accessory or stored-item slot's actual background texture position and scaled bounds, then instrument the vanilla tooltip background call to capture the final `DrawInvBG` rectangle after vanilla placement/clamping. Log both rectangles, tooltip arguments and measured size, mouse coordinates in raw/input/UI forms, UI matrix scale, overlap result, and the loaded assembly MVID. No tooltip position or clamp behavior is changed.
- Omega Shenron review: this diagnostic-only step is distinct from the failed coordinate/offset edits and provides the geometric evidence required before choosing another placement strategy.
- Diagnostic verification: `dotnet msbuild SariaMod.csproj -target:CoreCompile -nologo -verbosity:quiet -clp:ErrorsOnly` succeeded. Cecil inspection of `obj/Debug/net6.0/SariaMod.dll` confirmed the new draw hook and geometry logger; compiled MVID is `ecff7ed2-139e-404c-b402-0dacade07ab3`.
- Result: the user reports the issue remains. A subsequent in-game run loaded the diagnostic assembly (MVID `ecff7ed2-139e-404c-b402-0dacade07ab3`). Steam's `tModLoader-Logs/client.log` on 2026-09-24 at 16:47 confirms the stored-item tooltip overlaps its slot. This step collected evidence; it was not a placement fix.
- Rollback status: none; placement behavior is unchanged.

### Evidence from the Attempt 5 runtime trace

- At update 457, the UI mouse is `(1545.38,747.9)`, the stored slot is `(1545,735,52,52)`, and the actual tooltip background is `(1382,735,200,158)`, with `overlapsHoveredSlot=True`. The diagnostic build is confirmed loaded.
- The logged supposed final X/Y are `(244,1396)`. The actual background requires text X/Y of `(1396,744)` because the vanilla background begins at `(X-14,Y-9)`. Therefore the numeric parameter lookup does not address the real X and Y arguments.
- At update 367, the helper receives supposed vanilla X/Y `(0,1557)` with the mouse at `(1521,798)`. Zero is the tooltip's `diff` byte, and 1557 is the real X. The helper writes -12 into that byte, which appears afterward as 244. It changes the real X with the intended Y value and never writes the real Y.
- The installed method is an instance method (`HasThis=True`). Its source metadata declares `info,rare,diff,X,Y`, but MonoMod's runtime method adds an explicit receiver parameter. Hard-coded parameter indices 3/4 therefore bind to `diff`/`X` in the hook. Earlier claims of a proven mouse coordinate-space mismatch were incorrect inferences; the trace shows UI mouse and `Main.mouseX/Y` agree at UI scale 1.19.

### Omega Shenron review before Attempt 6

- Reviewed the complete ledger and runtime trace. Approved correcting the IL parameter binding as a distinct, evidence-based approach: previous attempts wrote `diff` and `X` rather than `X` and `Y`.
- Required validated, unambiguous `Int32` X/Y parameter selection in both placement and diagnostics, with failure leaving vanilla drawing intact. Required a regression test using MonoMod's real static clone of the instance method, checking that X and Y change independently and `diff` remains untouched.
- Required checking full hovered-slot bounds, including mouse positions at its center and edges. Eight pixels from the cursor alone does not guarantee the complete slot stays visible.
- Reviewed and approved fixed horizontal clearance of the rendered slot width plus 8 pixels. This keeps the complete slot visible while preserving 1:1 mouse movement on both axes; clamping directly to the slot edge would pin a coordinate. If neither horizontal side fits, use the slot height plus 8 pixels as vertical clearance. Only screen-edge constraints should clamp movement.

### Attempt 6, correct actual X/Y argument binding

- Exact changes: resolve the named X and Y parameters and require each to be a unique `Int32` before installing the hook. Both placement and the final geometry probe now use those parameter definitions. Missing, ambiguous, or wrong-type parameters leave vanilla placement intact. The runtime log identifies the bound parameters and checks that the final arguments agree with the actual drawn background.
- Placement: remove cursor reconstruction from vanilla offsets. Use the UI-space mouse position already shared with the storage panel. Position the complete tooltip background above-left with fixed clearance based on the rendered hovered-slot width. Mirror to the right when needed; use full-slot vertical clearance if neither horizontal side fits, and clamp the complete background to the viewport. Normal inventory tooltips retain vanilla positioning.
- Hover geometry: record hover identity and slot draw geometry in either order, so equipped slots (hover before draw) and stored slots (draw before hover) both provide same-update bounds.
- Omega Shenron review: approved the causal binding correction and fixed slot-width clearance before implementation. These address proven parameter corruption and mouse tracking rather than repeat failed offset/injection-point adjustments.
- Verification: `dotnet restore SariaMod.csproj --ignore-failed-sources` and compile succeeded. `dotnet run --project Tests/PotionAccessoryTooltipRuntimeHarness.csproj` passed 232 checks. The executable MonoMod fixture reproduced the old byte corruption (`244`) and unchanged Y, then proved independent X/Y movement without changing opacity/rarity. The actual installed tooltip method was patched and inspected in both original instance and MonoMod static-clone forms. Geometry tests covered the recorded failure, both mouse axes, slot centers/corners, viewport edges, and both hover/draw orders.
- Build: the first full build compiled successfully but packaging was denied access to the installed Mods directory by the sandbox. The approved full-build retry succeeded with 0 errors and the existing Steamworks architecture warning. The installed `SariaMod.tmod` was refreshed at 2026-09-24 22:03:09 UTC. Assembly MVID: `63cf3c2b-a365-4a7f-b583-562fb6cef338`.
- Installed-package verification: opened the installed `.tmod` using tModLoader's package reader and compared the embedded `SariaMod.dll` MVID with the tested assembly. They match. The reader initially needed non-public constructor access in the test utility; correcting those reflection flags completed the read-only check without changing mod behavior.
- Result: corrected source and regression checks pass, and the installed package has been updated. In-game visual confirmation of this placement fix remains pending; do not treat the subject as user-resolved yet.
- Final Omega Shenron review: no repeat concern with Attempt 6; the runtime-proven binding correction, regression results, and matching package identity support this implementation. If the user reports another failure, obtain a new trace/screenshot and identify new evidence before changing this placement strategy again.
- Rollback status: replaced the faulty numeric argument selection and offset reconstruction; preserved the native tooltip renderer and input/storage behavior.
