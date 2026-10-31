# Water field center light, 2026-10-11

The water field now keeps a Tranquility Candle colored accent exactly at its center throughout its lifetime. This is the candle named CalmingCandleTile in code, with light RGB (1, 0.55, 1). The glow extends beyond the small center water ball, fades in with formation, and pulses over three seconds between 20% and 70% intensity instead of turning off. Its radius scales down with the field and uses the existing clipped water shader, so the light cannot spread into dry space. Dismissal releases it through the same short fade as the other accents.

The remaining three accent slots retain the existing spacing and occasional bubble behavior. Their lifetimes are seven to nine seconds instead of six to eight, their pulses are slightly slower, and their light contribution is 12% stronger. Colored bubbles are slightly brighter. The existing shader and image assets are unchanged.

This update is packaged with the rollback documented in `SariaSolidCollisionFailureLedger.md`. The requested Link Cable entry adjustment was canceled and was not implemented.

Verification: restore and staged build passed with zero errors and 127 existing warnings. The existing Saria movement/biome harness passed 201,950 assertions, including the unchanged Veil behavior. The water harness passed 237 runtime, 138 captured-draw, and 19 sentry checks. A ten-minute simulated accent lifecycle kept the same center accent centered and lit, with separated, contained light patches; the colored bubbles averaged 0.36 active at once. The compiled GPU harness passed 142 checks and confirmed zero changed pixels outside the field. Runtime appearance has not been reviewed in-game for this update.

Installed after the game released its package lock. The installed package was verified against SHA256 `9797BE1260C86873A54274C628162A3C2D6F7913D5E7935CC16B676998C2D9CF`, with assembly MVID `bbf974e7-ece7-481a-9a37-94f44835bf39`. Stage and previous-package backup: `Performance/Temporary/Builds/WaterLightsCollisionRollback/`. Build/test logs: `Performance/Temporary/Logs/WaterLightsCollisionRollback-*`. All three restored movement files match the pre-correction snapshots exactly.
