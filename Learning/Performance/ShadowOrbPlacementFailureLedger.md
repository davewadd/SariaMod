# Placeable Shadow Orb

User confirmed the actual purple, breakable Corruption Shadow Orb. Add one free testing recipe, native placement and native break behavior. Main explained that breaking it retains loot/world-progression effects. Whis supervises the task; Bulma implements the isolated item. Preserve unrelated content.

## Evidence

Installed1.4.3 has no TileObjectData for tile31. Legacy WorldGen.PlaceTile creates one cell, while CheckOrb expects four. Player.PlaceThing_Tiles uses native TileObject.CanPlace/Place and object-placement packets once the missing2x2 metadata is supplied. Native TileFrame continues to route31 to CheckOrb, not CheckModTile. Reuse vanilla item115 artwork and tile31 style0 rather than inventing a decorative replacement.

## Failed implementation attempt 1

- Change: register Style2x2 with AnchorBottom.Empty, StyleHorizontal=true, LavaDeath=false; item createTile31/placeStyle0.
- Diagnostics: successful placement creates four correctly framed cells. Rejection of an occupied footprint throws NullReferenceException inside installed TileObject.CanPlace. Decompilation identifies a zero-anchor division becomingNaN, leaving tileObjectData null on the failed placement path.
- Result: obstruction handling failed. Rollback: removed only AnchorBottom.Empty. No game/save or unrelated source changes.

## Attempt 2

- Retain Style2x2's standard floor anchor. Nonzero anchor count avoids the observed engine failure. Initial placement requires two supporting tiles and clear2x2space. Native CheckOrb still permits the orb to remain after support is removed.
- Register metadata only when absent; hold its exact reference and remove only that registration on unload. TileObjectData has no public removal API in this installed version, so cleanup reads the verified private_data list. It does not erase another mod's replacement.
- Add PlaceableShadowOrb item with vanilla icon, consumable stack999, createTile31/style0, and one free one-item recipe in TestItemRecipes. Tooltip discloses native loot/Eater of Worlds progression. No WorldGen modifications.
- Worker fixture passed82checks using actual placement, TileFrame and KillTile. Correct four-cell purple frames in both world types, obstruction/unsupported rejection, support-removal survival, natural purpleorb/CrimsonHeart before-after comparisons, first-orb Musket+100MusketBall loot, progression/messages, existing-boss third-break guard and unload/reload. No live multiplayer or fresh boss spawn claimed. Main integration pending.

## Fixture setup, not implementation failures

- Standalone csc first rejected split PowerShell /out argument; parenthesized the argument and logged its value.
- Constructing a bare ModItem left Entity null; fixture now uses NewInstance(new Item()).
- Natural unmodified baseline needed null TileLoader Hook arrays initialized empty, then initialized player slots and active player0 for KillTile_DropBait. These were baseline-only startup dependencies; no production fixes made for them.
- Worker full log retained at C:/Users/david/AppData/Local/Temp/SariaShadowOrbTests-6be2c69e2fbc404283e6712f9c5e29e3/failure-ledger.md. Failed implementation count1; Omega's two-failure threshold has not been reached for this separate subject.

## Main verification

- Added Tests/ShadowOrbPlacementRuntimeHarness.csproj for a repeatable isolated run. Main independently executed it and all82checks passed. The tested item source SHA256 is52169EF0A6A9A03B23E530885A5578411D467216C7C8E5AD7671F8854229F33E, the same file compiled into the production mod. Whis found no additional source blocker in its ownership/cleanup or recipe behavior. Package/install pending alongside the sprite correction.

- Build/package/install completed September16,2026 16:32:47local with zero warnings/errors. Placeable Shadow Orb is a free one-item recipe with no station, uses native2x2supported placement and native break consequences. Installed alongside rendererAttempt12. No further orb implementation failure or rollback; live placement/network/boss-spawn testing remains unclaimed.
