# Music box volume

The installed tModLoader 1.4.3 audio update clears active music boxes when Music volume is zero. The separate Music Boxes setting keeps box selection active, applies its volume per audio track, and retains the source of outgoing box tracks during crossfades. A song played normally as biome music uses Music volume even when the same song has a music box.

Implementation checks caught these issues before installation:

1. The menu hook used a generic field matcher with Terraria's static IngameOptions type. The compiler rejected it. Use the matcher overload accepting typeof(IngameOptions).
2. The General settings switch was treated as Instruction[]. MonoMod ILContext exposes normalized switch operands as ILLabel[]. Read the label target instead. The runtime harness reproduces this using the actual installed IngameOptions.Draw method and generates the patched executable method.
3. The minimum scale's stored-local instruction immediately precedes the maximum scale constant. Binding two instructions backward reads a constant instead. Bind the immediate preceding instruction.

Terraria's DrawValueBar moves valuePosition.X from the bar's right edge to its left edge. Restore the right edge before drawing the additional row, or the new bar will be offset by one full bar width.

Regression output belongs in Performance/Temporary/Logs/SariaMusicBoxTests.log. Build output belongs in that folder too. The standalone harness is Tests/SariaMusicBoxVolumeRuntimeHarness.csproj.

The running game locks the installed SariaMod.tmod package. Build with a separate savedirectory under Performance/Temporary/Builds/SariaMusicBoxVolume while it is running. The old loader handles -build before applying -modpath, so -modpath cannot redirect this build output. After the game releases the package, a normal build can update it.

Verification completed on October 11, 2026:

- The full mod build passed with the existing warnings and zero errors.
- The standalone harness passed 31 volume, mute, source selection, crossfade, preferences save/reload, installed-method hook, and free-recipe checks.
- Four hidden native rendering/input checks passed: in-game bar alignment, main-menu bar alignment, mouse mute at the left endpoint, and independent gamepad adjustment. The capture is Performance/Temporary/Reports/SariaMusicBoxVolumeSettings.png, a disposable diagnostic record.
- The installed package was checked against the tested audio/settings implementations and recipe method. Its assembly MVID matched the tested assembly, 5707fa47-adc9-4a57-b71f-4a70a6fdc11f.

Concurrent unrelated source work changed the build DLL after the first installation. Package verification caught the older menu label code. Packaging the freshly tested build DLL and checking the installed result resolved that mismatch. Preserve other active work when comparing whole assembly identities.

Live in-game listening was not performed. Relaunch tModLoader, use Settings > General (or main-menu Settings > Volume), and check a placed and an equipped box with Music at zero and Music Boxes above zero. Then set Music Boxes to zero and Music above zero to check the reverse. Confirm the four Saria boxes appear as free crafts without a station.

## Menu array failure and cursor regression

The user reported missing menu cursors and an array exception after the first installation. The client log at 17:13:02 on October 11, 2026 records IndexOutOfRangeException in the patched Terraria.IngameOptions.Draw method.

The added slider shifts the final General menu spacer from index 15 to index 16. Terraria's rightScale array has only 16 entries. The exception occurs while drawing that last row, before the native DrawCursor call at the end of the menu. The initial GPU test replaced rightScale with a 30-entry array and rendered only isolated slider rows, masking the real failure.

The correction grows rightScale and skipRightSlot to at least 17 entries without discarding their existing values or shrinking larger arrays. It runs at load and at the beginning of the actual native menu draw, before any row accesses. The main-menu slider also explicitly checks for the Volume menu (mode 26). Diagnostics in Performance/Calls/SariaMusicBoxVolumeDiagnostics.cs log capacity growth and the first completed cursor draw for each settings category and main-menu mode.

Tests/SariaMusicBoxVolumeMenuRuntimeTests.cs executes the installed game's complete IngameOptions.Draw control flow with the production hook. It retains native row access, drawing helpers, and cursor rendering; only surrounding application-shell services are omitted in the hidden fixture. With the capacity guard removed, it reproduces the exact index-16 exception and confirms the cursor was skipped. With the guard present, it verifies all rows complete and checks actual cursor pixels. It also tests undersized arrays and confirms seven non-volume main-menu modes leave the slider layout untouched. The full-menu capture is a disposable record at Performance/Temporary/Reports/SariaMusicBoxCompleteGeneralMenu.png. Localization keys appear in this standalone fixture because it does not load the game's language packs.

The menu correction passes 35 volume, persistence, recipe, hook, and capacity checks, four slider rendering/input checks, and eleven complete-menu reproduction, cursor, and menu-scope checks. Logs are Performance/Temporary/Logs/SariaMusicBoxMenuFixTests.log. The live game should record "Music box settings draw completed after cursor" after opening settings successfully.

## Muted-area fallback and Link Cable playback

The user reported that muting Music Boxes suppressed the normal area music, then identified entering Link Cable as a trigger for box playback cutting out. They explicitly required leaving Link Cable unchanged. No Link Cable or perception implementation files were edited for this correction.

The first audio implementation intentionally preserved box priority at zero box volume. That expectation was wrong for the requested behavior. Zero box volume must skip the music-box override after Terraria has selected its biome or event track. With Music also at zero, the native silent selection remains in effect. Raising Music Boxes re-enables the override, independently of Music.

The source lookup also assumed Main.SceneMetrics.ActiveMusicBox always represented the last visual scan. Native SceneMetrics.ScanAndExportToMain resets ActiveMusicBox every call, but detects placed boxes only when VisualScanArea is present. The existing perception scope temporarily supplies a separate camera scene during audio. Its biome-only scan can have no box even though the latest visual scan detected one. With Music at zero, the old lookup then drops to silence.

The music-box system now remembers the result of successful visual scans, including scans that find no active box. Biome-only scans cannot erase that result. Each native audio update captures its selected box once, preferring an equipped box, and uses that same selection for the native box mapping, mute gates, and track classification. Menu and world transitions discard or ignore stale world sources. Unloaded mod music slots cannot reach native fade-array indexing. The system does not change either volume setting during playback.

Bounded audio selection logs and the first three native audio exceptions per world are recorded by Performance/Calls/SariaMusicBoxVolumeDiagnostics.cs. The native audio method otherwise swallows these exceptions and eventually mutes Music, so retaining the original exception and source information helps distinguish future failures.

Tests/SariaMusicBoxVolumeAudioRuntimeTests.cs runs the installed native music-box selection block with the production IL patch. Its normal biome/event track is supplied as the block's input. It reproduces the prior mute behavior and prior source lookup through the unchanged SariaPerceptionSystem.Hook_UpdateAudio, then verifies 120 alternating camera transitions with the correction. It also runs actual native visual tile scanning, a nonvisual scene reset, tile deactivation, stale-slot rejection, world cleanup, and actual hook registration/unloading. The standalone scan fixture initially lacked TileLoader.HookNearbyEffects, which the game loader normally initializes; setting the empty hook array fixes the fixture without changing production behavior.

Verification on October 11, 2026:

- Full mod build: zero errors, 127 existing warnings.
- 405 audio selection, scan, source transition, and mute checks passed.
- Existing 35 settings/source/persistence/recipe checks, four rendering/input checks, and eleven complete-menu/cursor checks passed.
- Logs: Performance/Temporary/Logs/SariaMusicBoxAudioBuild.log and SariaMusicBoxAudioTests.log.
- Tested package assembly MVID: 0f3fde15-aeee-4250-81f0-93b8120675cd.
- The tested staged package was copied to tModLoader-1.4.3/Mods/SariaMod.tmod and its SHA256 compared with the installed file. The previous package is backed up under Performance/Temporary/Builds/SariaMusicBoxAudio/.

Live listening has not been performed for this correction. After reloading, verify a placed or equipped box with Music at zero and Music Boxes audible, enter and leave Link Cable, then set Music Boxes to zero with Music audible and confirm normal area music returns. Logs include selectedBox, visualBox, sceneBox, cameraContext, and both volumes if further investigation is needed.

## Abrupt stop when leaving music-box range

The user clarified the remaining failure: entering the box's range fades in correctly, but leaving its range with Music at zero stops the song abruptly. The previous source-selection correction did not address the native playback fade, and the earlier bounded selection tests ended before that code ran.

The 18:03 client log confirms Music=0 and Music Boxes=1 in the loaded prior build. It also confirms the selected box survives the initial Link Cable scene changes. The log's 40 selection records were consumed by harmless sceneBox alternation while the actual selected track remained the same. Diagnostic change detection now ignores those scene-only oscillations, retaining the scene value in useful transition records.

Native LegacyAudioSystem.UpdateCommonTrackTowardStopping normally decreases the outgoing fade by 0.005 per audio update when another main track is audible. With curMusic=0, it instead resets that fade directly to zero and stops the track. Turning down Music makes the next selection silence when leaving a box, even though the outgoing box still has an independent audible volume.

ShouldFadeOutTrack now enables the native gradual stopping path specifically for a remembered outgoing music-box track when curMusic is zero and Music Boxes is still above zero. It does not retain box priority, change either setting, or modify Link Cable. Turning Music Boxes explicitly to zero keeps immediate silence. Returning into range during a fade resumes the same song from its current fade level.

Tests/SariaMusicBoxVolumePlaybackRuntimeTests.cs executes the complete patched native UpdateAudio selection/fade loop and the actual LegacyAudioSystem.UpdateCommonTrack and UpdateCommonTrackTowardStopping methods. The fixture supplies the biome selector's result, a ready audio device, and recording track objects, so it verifies native volume/stop calls without audible hardware output. Before the correction, the first out-of-range update produced fade=0, volume=0, playing=False. After correction it produces fade=0.995, volume=0.7, playing=True and finishes the fade over 200 further updates. The audible-background case retains its original crossfade. Additional checks cover reentry without song restart, direct box muting, unchanged ordinary Music muting, and swallowed audio errors. The initial fixture compile required implementing IAudioSystem's inherited IDisposable; that was confined to the test fixture.

Verification on October 11, 2026:

- Full mod build passed with 127 existing warnings and zero errors.
- 916 complete audio-loop/playback checks passed, along with the existing 405 selection/scan checks, 35 source/settings/recipe checks, and 15 rendering/menu checks.
- Failure reproduction: Performance/Temporary/Logs/SariaMusicBoxFadeReproduction.log.
- Corrected behavior: Performance/Temporary/Logs/SariaMusicBoxFadeTests.log.
- Tested assembly MVID: ed753e8b-26e5-42f0-8d50-b257d766145a.
- The tested package was installed into tModLoader-1.4.3/Mods/SariaMod.tmod. Installed SHA256 matches the tested staged package: 1147A63647C5CF48E125534066B3EA45F32AB1367EF31F11CE299D8EA307F3D3.
- Prior package backup: Performance/Temporary/Builds/SariaMusicBoxFade/SariaMod.before-fade-fix.tmod.

No live desktop capture or in-game listening was performed. Reload the installed mod and walk out of a playing box's range with Music=0 and Music Boxes above zero. The song should fade out; reentering during that fade should fade the same playback back in. Runtime diagnostics record the start of this path as "Music box fading out to silence" with the native fade step.

## Music Boxes volume not saving

The user reported the Music Boxes slider resetting after a restart. The installed config.json (tModLoader-1.4.3) had no SariaMusicBoxVolume key at all, and the October 30 client log showed boxes=0 on world entry, which is the Music volume fallback used when the key is missing.

Cause: the installed Main.SaveSettings calls Configuration.Clear() before it puts the vanilla settings and calls Configuration.Save(). The old On.Terraria.Main.SaveSettings hook put the value before calling orig, so the clear erased it every time. The persistence check passed because it replaced orig with a stub that never cleared.

Fix: the value is now written from Main.Configuration.OnSave (Action<Preferences>). Preferences.Save raises that event after the clear and before serializing, the same way vanilla systems such as PlayerResourceSetsManager, FilterManager and CloudSocialModule store their own keys. Settings are loaded in Main.ClientInitialize before mods load, so the existing read in Load() is unchanged. The persistence check now clears a real Preferences file first, the way the native save does, then saves and reloads it.

Note: if SariaMod is disabled and the game saves settings, the key is dropped with the clear, as it is for any unloaded mod's preference.
