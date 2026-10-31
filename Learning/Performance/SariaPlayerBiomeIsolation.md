# Player biome isolation during Link Cable, 2026-10-11

The user reproduced Veil freezing the physical player when Saria entered a cold biome while using Link Cable. They requested that effects on the player follow the player's own biome. No subagents were used.

## Cause

SariaPerceptionSystem redirected the global tile scan to Saria and temporarily relocated the real player during Player.UpdateBiomes. It restored the player's position, but deliberately left Saria's zone flags and scene metrics active for the rest of the tick. Veil.Update correctly read player.ZoneSnow and player.ZoneSkyHeight, but those fields now described Saria. The same leak could affect other native and modded gameplay consumers. The baseline regression failed with `camera snow must not become the player's gameplay biome`.

## Correction

The real player now receives the ordinary biome calculation and scene metrics at the real location. Camera metrics are stored separately. A shallow player copy with independent mod-biome flags and buff arrays supplies native camera biome calculations without moving the real player or replacing their gameplay flags. Camera queries evaluate modded biome predicates without running their OnEnter, OnInBiome or OnLeave gameplay callbacks, and do not award player achievements.

Drawing temporarily borrows camera biome flags, metrics and scene effects while keeping the player's body at its real position. Audio also borrows the camera position for depth-dependent tracks. Both scopes restore the real state in finally/Dispose, including after exceptions. A native lighting scan inside drawing performs its own camera scan and a real-player scan under the corresponding contexts, then restores the camera view until drawing ends. Modded tile-count exports are restored as well.

Existing camera shader transition values and blizzard sound volume continue from their previous camera state. Veil.cs was not changed. The original nearby-wall interaction and the preceding solid-collision correction remain intact. Bounded diagnostics are in Performance/Calls/SariaBiomeDiagnostics.cs under the PlayerBiomeIsolation log tag.

## Verification

The mod build completed with zero errors and 127 existing warnings. The Saria/Link Cable harness passed 246,216 assertions. New checks cover both directions of player/camera biome disagreement, independent mod-biome and buff storage, shelter and luck state, drawing and audio restoration after exceptions, nested lighting scans, real registration of the new native hooks, and suppression of camera-only modded gameplay callbacks. The unchanged Veil.Update method was exercised in all four warm/cold player-and-camera combinations and froze only the cold physical player. Existing collision, movement, water, multiplayer and camera tests passed.

Package MVID: `b4865e13-5b52-428b-9f45-d78903e42969`.
Package SHA256: `A3FF37A3BEA941985F0230FF3FC23B1E3AF2C92230CF6CC11B30B576DE94A177`.

Build/test/package logs are in Performance/Temporary/Logs/SariaPlayerBiomes-*. The staged package and previous installed package backup are in Performance/Temporary/Builds/SariaPlayerBiomes/. Before-edit source snapshots are in Performance/Temporary/Reports/SariaPlayerBiomes/.

This was verified through runtime harnesses, not live gameplay observation. The remaining live check is to give the player Veil, leave them in a warm biome and move Saria into snow or space with Link Cable, then reverse their environments. Expected: freezing follows the real player while camera music and backgrounds follow Saria. Check both warm-to-cold freezing and cold-to-warm thawing.
