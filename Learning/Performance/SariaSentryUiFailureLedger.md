# Saria Sentries title and input correction

## Scroll boundaries and map numbers, October 26, 2026

Mouse-wheel follow-up: Sentries, Testing Staff, and Derpy Rod (including all variant lists) now share a short ease-out through `UI/SariaScrollMotion.cs`. One normal notch moves one row; partial and multiple wheel deltas retain their magnitude. Reversing cancels the unfinished forward destination, and dragging a thumb, selecting a row, or reopening a menu cancels pending motion. Scroll destinations remain bounded when content changes. The controller keeps only a target and movement flag for each active list.

The follow-up build and staged package passed with zero errors. The focused UI harness passed 252 checks, including initial intermediate movement, exact settling, wheel magnitude, reversal, frame-rate consistency, bounds, dragging, reopen cancellation, and each Derpy variant category. The Derpy menu harness passed 355 interaction/layout checks using `--menu-only`; its row-reveal fixture now waits for easing and navigates by menu length instead of assuming the old three-row wheel jump. The unrestricted Derpy harness encountered an unrelated catalog assertion about Testing Staff's locator choices before reaching menu tests. Test executables use isolated output folders under `Performance/Temporary/Builds/SariaSentryScroll/` because another process held the shared test DLL open. The current Derpy results are `Performance/Temporary/Logs/SariaScrollDerpyRuntimeTests.log`. In-game feel remains unverified.

The list clipped scrolling rows without marking its top and bottom boundaries. Fixed dark bands now sit outside the row viewport, with boundary lines and directional chevrons. The available direction brightens while the exhausted direction stays muted. Row input and drawing use the same inset viewport, including when the panel opens upward.

Hovering the menu now draws its current row numbers above the matching map markers. The initial implementation used map-context properties from newer documentation, which the installed tModLoader does not expose. Build errors identified the mismatch. Cached compiled accessors now read the installed context fields, and the runtime fixture logs those fields and checks pan, zoom, scale, clipping, entry removal, stale identity and hover visibility. The original menu capture is retained during nested pointer masking so minimap labels work without returning input to covered controls.

The staged mod build passed with zero errors. All 206 sentry-focused checks passed using `--sentries-only`, including scroll boundaries at 100%, 150% and 200% UI scale in both opening directions. The broader harness also encountered an unrelated existing Testing Staff count assertion expecting a limit of 950. Visual confirmation in-game remains pending. Current build and test records are `Performance/Temporary/Logs/SariaSentryScrollBuild.log` and `Performance/Temporary/Logs/SariaSentryScrollRuntimeTests.log`; the package is under `Performance/Temporary/Builds/SariaSentryScroll/Mods/`. No new runtime diagnostic services or image assets were added.

## Sickness bar collision correction, October 16, 2026

The first screen-edge placement change clamped each panel to the screen independently. It did not prevent the sickness bar from occupying the sentry header. Its tests covered individual panel placement and item input, but did not drag one panel into the other through the native UserInterface update hook. That hook could mask the sickness bar's coordinates while its drag crossed the header.

The correction stops either panel at the other's header bounds with a four-pixel gap, prevents fast drags from passing through the header, and recovers saved overlapping bar positions to the nearest available space on screen. An active sickness-bar drag retains actual pointer coordinates through the native interface hook. Item-use capture remains active. Limited SariaPanelCollision records report blocked movement and overlap recovery from Performance/Calls/.

Opening direction now depends only on whether the requested list height and gap fit below the header. The earlier condition also required more room above than below, which could incorrectly keep opening downward. The UI harness passes 242 checks, including native drag approaches from four directions, reverse header dragging, saved overlap recovery, screen corners, and the exact opening threshold at 100%, 150%, and 200% UI scale. Appearance still requires an in-game check.

## Slide gap correction, October 11, 2026

The previous slide correction drew the body behind the title and collapse button through separate clipping rectangles. The four-pixel gap between those rectangles stayed empty and cut a vertical strip out of the moving panel. The user reported this remaining gap in both directions.

The overlap now uses one clip spanning the title, gap, and button. The tabs still draw in front; the fully open layout and spacing are unchanged. A limited SariaSentrySlide diagnostic records the clip and whether it covers the gap once for each animation direction. Compile verification and in-game visual confirmation are separate; no standalone test executable or game is launched for this correction.

## Centering and red follow-up, October 9, 2026

The user reported that the six-pixel shift still did not center the title and the red looked too dark. The previous fix adjusted the padded line box by a constant without measuring the rendered letters. That approach is superseded by measuring ReLogic's cropped glyph bounds, including kerning and glyph padding, once per font/title. The visible letters are centered in the artwork's brown interior, which is offset by its asymmetric shadow. The title is fitted to that interior while keeping the same compact tab.

The requested brighter red is now RGB 164, 20, 38. The title draws directly without the black outline that darkened its appearance. Diagnostics record the glyph bounds, interior, visible top-left, center and color. The user previously directed this correction to remain solo; no agents are used. Compile verification does not establish the in-game visual result.

## Title spacing and placement follow-up, October 9, 2026

The user reported that the words were crowded and the lettering extended above the brown interior. The previous title string had no separating space, and the centered draw used the full MouseText line height. The draw-call checks verified that submitted line-box center, not the visible glyph placement.

The title now reads "Saria Sentries" and its draw anchor is six UI pixels lower. The compact 196 by 36 tab, requested lettering scale and burgundy color remain. The one-time title diagnostic now records the text and anchor offset. Existing draw-call checks were updated to match, but no executable harness or game was launched for this correction. Visual confirmation still requires the user to reload and inspect it in-game. The user explicitly requested that this correction remain solo.

## Reported failure, October 9, 2026

The user wanted the name lettering enlarged, but earlier work enlarged the containing title box. This is one reported UI implementation failure, separate from the WaterSummon appearance history. The title also used the generic ten-pixel content inset and automatic fitting, which could silently reduce the requested text scale.

The corrected title uses a compact 196 by 36 box and dedicated horizontal/vertical padding with a requested font scale of 1.15. Its burgundy color and centered position remain. Bulma's harness captures the actual title draw call and verifies its larger submitted scale, bounds and color. This change does not resize the full Sentries panel or row controls.

Sounds now play on control hover changes, collapse/expand, starting move/resize/scroll, dismissal, shortcut assignment, clearing and cancellation. Hover sounds do not repeat each frame, and wheel sounds require an actual scroll change.

## Pointer handling

Setting mouseInterface and clearing player actions alone does not stop lower UI from processing hover or clicks. SariaSentryInputCapture now masks Main and PlayerInput pointer coordinates and scroll values during lower GameInterfaceLayer draws and UserInterface updates. Native zoom methods reconstruct Main coordinates, so the scoped mask is reapplied after those methods. Exact pointer/wheel state is restored in finally. Actual mouse button states are preserved to avoid a fabricated press when leaving the panel while held.

The sentry interface, layers above it, cursor and mouse-text layer keep normal input. Pointer capture uses fresh scaled panel bounds and stays active during inventory autopause. Testing Staff and Derpy Rod have direct wheel consumers outside UserInterface.Update; those are guarded too. Their existing scrollbar drags freeze while masked, with release handling retained so a covered drag cannot jump to zero or remain stuck.

Bulma implemented input routing and 42 focused runtime checks; Whis reviewed scope, native routing and loop avoidance. The harness exercises native UI/layer/zoom behavior and real panel action code with audio playback and GPU submission isolated. Fixture diagnostics corrected version-specific UIScale and SpriteBatch.Begin assumptions. The newly found scrollbar regression was first reproduced against the older DLL, then passed after rebuilding the source guard. These fixture and old-DLL findings are not a second rejected UI approach.

All 42 checks passed again against final mod MVID 0358f637-46ee-47f5-9e0f-647d039e76d8. Results are in Performance/Temporary/Logs/SariaSentryUiRuntimeTests.log. The combined update was installed after the user closed the game, with SHA256 C3715EA2654446882287BB136CB600091A2C481B52FC3292541E41AB3A692ABB. Test in-game by placing Sentries over inventory and other mod panels, hovering and clicking its controls, scrolling each exposed list, and moving an active lower scrollbar across it. Actual visual and audible confirmation remains separate from the passing runtime checks.
