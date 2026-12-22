# Form stress test, 2026-11-02

David's stress test from 12:56 to 13:04, single player at 1712x900, using only the first three forms
with a mix of their attacks. Recording `20261102-125622-283-SP-72752` in `Performance/Temporary/Logs/`
(samples, spikes, entities, allocations). Saria was in Fire form from 12:57:26 to 12:58:53, Psychic
from 12:58:54 to 13:00:10, and Water from 13:00:11 to the end.

Analysis scripts: `Performance/Temporary/Reports/StressTestTimeline.ps1` (per form summary and the
largest timings in each slow second). Nested timings overlap, so they are compared, never added.

## Per form

| Form | Seconds | Avg fps | Min fps | Seconds under 55 fps | Update ms | Draw ms | SariaTargeting ms | Tile rebuild ms | NPCs | Projectiles | Dust avg | Dust max |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Fire | 86 | 59.8 | 56.0 | 0 | 5.8 | 7.9 | 0.03 | 0.89 | 143 | 28 | 1985 | 4544 |
| Psychic | 76 | 59.6 | 52.9 | 3 | 5.4 | 8.7 | 0.31 | 0.88 | 103 | 41 | 1602 | 3843 |
| Water | 217 | 46.1 | 33.8 | 198 | 9.7 | 14.3 | 2.69 | 2.91 | 151 | 58 | 3811 | 5868 |

Fire and Psychic held about 60 fps. Water form is where the test dipped: 198 of its 217 seconds were
under 55 fps. GPU use stayed at 14 to 25 percent, so the dips are CPU work, not the graphics card.

## What caused the dips

1. **Water form shot planner (largest single cost).** `Saria.TrySelectWaterShot` runs
   `SariaWaterShotPlanner.TryPlan`, timed as SariaTargeting: 2.69 ms per update on average in Water
   against 0.16 ms in the other forms. The entity log has 677 Saria updates of 4 ms or more in Water,
   averaging 21.5 ms and up to 50.5 ms (13:02:40), with 95 percent of that time in SariaTargeting. One
   plan at 13:03:29 took 35 ms by itself. Why it is expensive:
   - it plans again every 18 ticks, and also whenever Saria's hand moves 48 px, which is nearly every
     tick while she follows the player;
   - it forecasts every chaseable NPC in the world with tile collision for the whole flight horizon,
     not only the NPCs within the 800 px it can shoot at;
   - it allocates a position array and an object per NPC, plus lists and a hit array per candidate;
   - it tests about 65 candidate shots against every forecast NPC on every flight tick.
   With 150 to 200 NPCs that is tens of milliseconds per plan.
2. **Tile target rebuilds cost three times as much in Water.** TerrainTileRebuild (vanilla
   `Main.RenderTiles`) averaged 2.91 ms against 0.89 ms, with single frames of 9.5 to 12.2 ms
   (13:01:19, 13:01:34, 13:03:08). The same seconds show TileHeatUpdate up to 5.4 ms,
   FrostVisualCache 3.8 ms and HeatArtworkPersistence 2.9 ms. Frost counters are only nonzero in Water
   (554 frost tiles, about 54,000 frost material draws and 4,100 native tints per second). The likely
   cause is the frost and heat tile tinting that runs inside each rebuild. Not proven: the camera
   position also differed, so the next recording should count rebuilds and time the tint hooks.
3. **Many medium draw costs at once.** Several 34 to 37 fps seconds have no single large timing:
   HeatTerrainDraw 2.2 to 3.4 ms, interface 1.4 to 2.0 ms, DrawParticles 1.4 to 2.5 ms, about 200 NPCs,
   and more barrier visuals than in the other forms (PsychicTileDraw, PsychicFieldDraw and
   PsychicReserveDraw together about 1.3 ms more; 80 reserve pellets against 33).
4. **Dust volume.** Water averaged 3,811 active dust (peak 5,868) against about 1,800 in the other
   forms. DustPhase plus DrawParticles cost about 0.7 ms more. The emitters are not identified yet.
5. **Garbage every second, in every form.** 15.8 to 18.5 MB allocated per second, about two gen 0
   collections per second. Interface drawing alone allocated 4.6 MB/s in Water. Same issue as
   FutureFixes item 20.
6. **One-off spikes** from the entity log: IceBurst updates up to 12.6 ms (7 times), a Psychic volley
   hit at 12:59:00 to 12:59:05 (LocatorPellet 13.9 ms, LocatorHitVisual 12.7 ms), WaterBarrier 8.6 ms and
   HealBarrier 9.2 ms once each, RovaBeam up to 7.1 ms. A DrawProjectiles second of 7.8 ms at 13:00:23
   could not be traced to a projectile.
7. **Profiler snapshot.** Building the profiler snapshot takes about 2.2 ms once per second
   (`profiler_overhead_ms`). Small, but it is a periodic bump of its own.

## Problems in the recording itself (fixed in 5fc9110)

- Spike records over 256 KiB were dropped without notice. Records were 256 to 262 KiB by 12:58:53,
  so every spike after that, including all of the Psychic and Water dips, is missing. The limit is
  now 1 MiB.
- Nothing named the projectile type behind a spike unless one projectile alone took 4 ms. The new
  per type projectile costs (`performance-projectiles-*.csv`, and `frameContext.projectiles` in each
  spike frame, with Saria's form) cover that. `Performance/ProjectileCostReport.ps1` summarizes them
  per form.

## Performance overhaul list (most important first)

1. Water shot planner: forecast only NPCs that can matter, reuse buffers, plan on a steady cadence
   instead of on hand movement, and stop testing candidates against far NPCs. Keep the chosen shots
   the same (compare against the current planner in a harness first).
2. Frost and heat work inside tile target rebuilds: measure first (rebuild count, tint hook time),
   then cache or move per tile tint work out of the rebuild.
3. Dust in Water form: find the emitters (a dust by type counter, like the projectile one) and cap
   the largest.
4. Barrier drawing with many barriers in view (tiles, fields, reserve pellets). Already an open area.
5. Allocation per second (FutureFixes item 20), starting with interface drawing.
6. One-off spikes: IceBurst update, the Psychic volley hit burst, barrier spawn.
7. Profiler snapshot build once per second.

## Test harness debts found while working

- `PerformanceProfilerRuntimeHarness` stops at "PsychicTileUpdate records in its simulation/drawing
  domain with recording off", with or without today's changes.
- `SariaLinkCableRuntimeHarness` with `SARIA_TEST_FILTER=locator` now gets past the shimmer checks
  (1247042) and stops at `CheckTestingStaffCount`, which belongs to the unfinished Testing Staff work.

## Follow-up: Water shot planner behind DEBUG (same day)

With DEBUG on (`Performance/Calls/PsychicPelletFastMode.cs`, on by default):
- `SariaWaterShotPlanner.Fast.cs` makes the same choices as the original planner (300 random
  scenes, 0 differences with the two changes below turned off) but skips NPCs that can never
  reach the ball, forecasts the rest only as far as needed, checks only NPCs near each candidate
  path and allocates nothing per plan. In a 200 enemy test crowd: 6.4 ms down to 1.5 ms per plan.
- Moving 48 px replans at most every 8 ticks instead of every tick (`Saria.WaterAim.cs`).
- Planned balls ease into their stop point over the last 36 px; the planner flies the same motion.
- A ball that would park just in front of a tile flies into it when it hits at least as many
  enemies, so it bursts right away (one test case: tick 73 instead of 133).
Checked with `SariaLinkCableRuntimeHarness`, `SARIA_TEST_FILTER=water`. Needs a recording with DEBUG
on and off in Water form to compare SariaTargeting and fps.

## Follow-up: live Water test with DEBUG, 17:12 to 17:36

Recording `20261102-171253-338-SP-67156`. Samples start at 17:17:03. The game sat paused (counters
frozen) from 17:17:19 to 17:18:17, 17:18:53 to 17:19:44, 17:24:29 to 17:26:38, 17:31:18 to 17:32:27 and
after 17:33:07, so the numbers below use running seconds only. Log retention deleted the spike files
from before 17:19:45 during the session (about 16 MB of spikes per minute).

- Water shot planner: fixed. Saria's own cost (update plus draw) was 13.6 ms per second with DEBUG on
  against 26.3 with it off (only 10 seconds off). SariaTargeting is no longer among the top costs.
- Running seconds with 150 to 200 enemies: Water 44 fps (DEBUG on), Fire 45 fps. Draw about 16 ms,
  update about 7.5 ms per frame.
- Largest cost now: the native foreground tile rebuild (`Main.RenderTiles`), which runs every 4th frame
  (9,135 frames checked, always 4 apart) and took 9.4 ms each time in Water. Rebuild frames averaged
  27.6 ms against 19.1 ms for the others. It was the largest named piece in 613 of the 685 spike
  records after 17:19:45.
- Cause: frost and heat on screen. In the same spot the rebuild cost 2.8 ms with neither, 5.6 ms with
  heat only and 6.9 ms with both, rising as frost spread. Native drawing calls TileLoader.PreDraw,
  DrawSingleTile and TileLoader.PostDraw for every tile, and each call ran
  `IceObjectSpriteRenderer.At` (frost and heat lookups) inside its own timing scope.
  `Tests/ThermalTileDrawRuntimeTests.cs` replays a 12,528 tile rebuild: 5.7 ms with those hooks,
  1.6 ms with no frost or heat. The vanilla 9-piece lighting path was ruled out as the main cause:
  `_highQualityLightingRequirement` is 30 at full quality, so most lit tiles already use it.
- Fix behind DEBUG (c9bd26d): one lookup per tile, reused until that tile's PostDraw, and no timing
  scope per tile. 2.6 ms in the same replay. The "Thermal tile lookups/s" counter shows three lookups
  per tile with DEBUG off and one with it on. Not yet tested in game.
- Next costs: HeatTerrainDraw at 2.4 to 2.9 ms every frame, and NPC drawing spikes of 25 to 32 ms (the
  mask builds from item 6). Two 26 ms HeatTerrainFoundation frames (17:34:50, 17:35:43) came while the
  game was paused and a build was running on the same machine, so they are not conclusive.
- Recording issue: each spike record is about 260 KB and retention removed the start of the session.
  Keep the active session's files, or make the records smaller.

## Follow-up: attack fight, 2026-11-03 14:53 to 14:56

Recording `20261103-145021-455-SP-57540` at 1712x900, DEBUG on throughout, 150 to 200 enemies, Rova and
Water attacks in a heated, frosted cave. Running seconds only: 44 fps in the fights, 60 fps in the 11
quiet seconds. Per frame, fight seconds against quiet seconds (ms): draw 15.7 against 9.2, update 8.3
against 6.9. The extra 8 ms, largest first:

| Cost | Extra ms per frame | What it is |
|---|---|---|
| TerrainTileRebuild | 2.8 (11 ms every 4th frame) | vanilla tile redraw with frost, heat and bright light on screen |
| HeatTerrainDraw | 2.25 (foundation 1.4, relief 0.5) | the molten terrain glow, 6,200 quads per frame |
| TileHeatUpdate + HeatVisualCache | 0.75 (2.7 ms total, 2 ms even when quiet) | the heat simulation |
| PsychicTileDraw | 0.7 | barrier tile tint quads, 4,600 per frame |
| DrawParticles + DustPhase | 0.9 | 4,900 dust against 1,400 |
| NpcsPhase + DrawNpcs | 0.85 | 172 against 132 NPCs |

Projectiles (`ProjectileCostReport.ps1`, Water, ms per second): Saria 15.4 (planner, see below),
Flame 9.7 (up to 49 in bursts, about 0.1 ms per Flame update, 5 to 7 alive), RovaCenter 7.9 (draw
0.15 to 0.22 ms each), RovaHeatField 5.9, RovaEmber 5.6, RovaBeam 2.6 (one 29 ms second), HealBubble
2.3, Explosion3 1.7, IcyWindVisual 1.75. About 70 ms per second in all, so 1.2 ms per frame.

- Water planner, second round. Plans took 7 to 12 ms with DEBUG on, several per second (entity log
  14:54:50, 14:55:29 to 14:55:32), even though the Nov 2 crowd replay cost 1.5 ms. The difference is
  Saria hovering above the crowd: a ball crosses open air for 60 to 100 ticks and every tick tests
  every NPC that could come near. Reproduced in `CheckFastPlannerDenseCrowdCost` (hovering, cave):
  plain loop 11 ms, old planner 26 ms. Fix: each tick's NPC rectangles go into a 128 px grid once per
  plan and the ball only checks the cells it covers (2.8 ms, same choices in 300 random scenes and
  three crowds). With easing on, the full-reach candidates now sit at the distance an easing ball
  reaches in time instead of being evaluated and discarded (29 of 62 candidates were wasted).
- Tile redraw: the Nov 2 lookup fix was active (ThermalTileLookups 70k/s, one per tile) and the
  rebuild still costs 9.4 ms in the worst frames. The rest is inside vanilla drawing. Vanilla draws a
  tile in 9 lit pieces once its light passes 30 (at full quality), 4 past the medium mark, else 1, so a
  bright cave is many times the pushes of a dark one. New counters "Terrain tiles drawn in 9 pieces/s"
  and "4 pieces/s" will show the split next run. With DEBUG, a dark tile the frost tint alone
  brightened keeps its native piece count, the psychic tint rule.
- Not conclusive: 185 to 260 ms interface frames at 14:57 and 17:36 (Nov 2) were both at session end
  while the game was paused.

## Follow-up: tile effects, 2026-11-03 (plan `concurrent-soaring-deer`)

Six steps, each its own commit, all measured against the old path with the DEBUG button:

1. Per effect totals in the profiler (878236c): Fire, Ice and Psychic tile effect update and draw, in the
   PERF panel, the sample CSV and every spike frame (`Performance/Calls/TileEffectRollups.cs`).
2. Testing Staff barriers with chosen tile effects (70722ee): Fire, Ice and Psychic checkboxes in the
   Psychic Field and Combined barrier panels, any mix, applied to the next barriers and to this
   player's placed ones. Fire and ice use the Rova and ice burst calls and durations.
3. Fire glow drawn from a cached image every other frame, never on the tile rebuild frame (6eab4cc).
   Direct path unchanged (benchmark checksum 76E4C075AA7A5173). Expected 2.5 ms per frame down to
   about 1.2 and nothing of it on rebuild frames.
4. Heat display field rebuilt every 8 ticks instead of 4 with the blend spanning the interval, and no
   second history expiry in the authority's tick (68ffe7c). Expected HeatVisualCache 0.6 down to 0.3.
5. Psychic tile material from a dense strength array, same coverage grids (9ea9f30): prepare 0.32 ms
   down to 0.12 per refresh in the twelve field replay.
6. Visible frost tiles indexed by a dense grid for the per tile lookups inside the tile redraw: the
   12,528 tile replay's DEBUG hooks 2.6 ms down to 2.2 (original path 5.7).

Not yet played in game. The next recording should compare the six totals with DEBUG on and off.
Harness state: `PsychicFieldRuntimeHarness` stops at the combined scene shoot check that depends on
the unfinished Testing Staff rework (the held item fixture now carries the staff ModItem, which that
rework needs); the tile path runs with `SARIA_THERMAL_TILE_ONLY=1`. `IceGore3RuntimeHarness` stops at
the Derpy Rod check from the same rework after its frost checks pass.

## Follow-up: psychic tiles reach what fire and ice reach, 2026-11-04

With DEBUG on, the psychic tiles now coat everything that is not terrain surface: platforms, furniture,
doors, trees, grass, vines and walls. They use the same sprite coating path as fire and ice
(`IceObjectSpriteRenderer`, a third tag in `Effects/IceObjectFrost.fx`), at heat's strengths (.76 on
objects, .58 on walls). DEBUG off is the old terrain only psychic, so the two can be compared.

The number to hold is the psychic only stretch of `performance-samples-20261104-140338-274-SP-29572.csv`
(14:07:33 to 14:07:48, 24 barriers, DEBUG on, before this change): 60.0 fps, frame p95 17.05 ms, psychic
draw 0.58 ms, psychic update 0.11 ms, whole game draw 6.2 ms, whole game update 2.5 ms, GPU 24%.

Offline costs, not yet played in game:
- Per tile hooks in the 12,528 tile rebuild: 2.4 to 3.2 ms with coats across runs against 2.5 ms
  without, which is run to run noise. The coat reuses the lookup PreDraw already made for that tile.
- Walls in a 10,000 cell pass with 5,024 coats: about 1 ms more to queue them. Drawing 8,000 costs 1.41 ms
  as plain tile batch quads against 2.05 ms through SpriteBatch, with no pixel different on a real GPU.
  The pass runs every 4th frame, so a screen that is half walls should add about 0.5 ms per frame on
  average and about 2 ms on the wall rebuild frame. Those are the numbers to check in the recording.
- `Psychic sprite coating` holds the pushes, the wall mask and the wall coats, and counts toward
  the psychic draw total. Object coats flush with the game's own sprites, so they stay in
  `Thermal sprite flush`.

Lesson: FNA does not apply a custom effect on an empty SpriteBatch End, and TileBatch.Begin ends its
batch empty. To draw a TileBatch through a custom effect, Begin with a null effect and apply the pass
right after Begin.

Played in `performance-samples-20261104-144756-568-SP-37408.csv` (DEBUG on throughout, so no same-spot
comparison). Against the same 6 second window of the earlier run:

| | Before, 24 | Now, 24 | About 290 moving | 282 settled |
|---|---|---|---|---|
| FPS | 60.1 | 59.8 | 58.5 | 60.0 |
| Frame p95 (ms) | 17.11 | 17.27 | 21.88 | 18.86 |
| Psychic tile draw (ms) | 0.65 | 0.54 | 2.54 | 2.18 |
| Surface quads | 4,835 | 4,678 | 19,026 | 16,120 |
| Whole game draw (ms) | 6.44 | 7.14 | 11.77 | 9.74 |
| Whole game update (ms) | 2.48 | 2.14 | 4.97 | 3.77 |

The coats themselves stayed at 0.01 to 0.07 ms per frame. The surface still costs about 0.135 ms per
1,000 quads, the same as before, and reached 8.9 ms on its worst redraw frames, so that is the next
psychic target. Moving about 290 barriers used the whole frame (draw 11.77 plus update 4.97). The wall
coat peak was about 1,400 per pass, so a screen full of walls has still not been measured.

## The DEBUG button emptied, 2026-11-04

Everything the button switched up to this point is now permanent on both sides of it (the user: "move
the current debug stuff to the actual game"): the water shot planner with its eased arrival and 8 tick
replanning, one thermal lookup per tile in the tile redraw, the fire glow cached image, the heat
display field's 8 tick refresh, the dense psychic strength and frost index grids, and the psychic
object and wall coats. The original water planner was deleted with the switch; it had been proved
shot for shot against the new one over 300 random scenes. The heat terrain benchmark checksum is now
921BEECB266166C5 (it was 76E4C075AA7A5173 with the 4 tick refresh, which the button used to restore).
The button now covers only the heated tile rework below.

## Ice caps removed, 2026-11-04

The 15:25 recording pinned frost at every hard cap (8,192 active tiles, 2,048 visible tiles, 1,024
visible walls). All four hard caps are gone (the user: "remove the cap for ice. we will make it
perform well enough to not need one. but keep the old limit as a note"): `FormerMaximum*` in
`TileGlowManager.cs` and `IceWallGlow.cs` keep the old numbers as the collections' starting capacity.
Nothing refuses frost any more, on tiles, walls, join snapshots or the fringe. The soft pressure
targets (3,584 tiles and 1,792 walls, oldest faded first above them) are unchanged and still limit how
much frost stays from normal attacks; the Testing Staff area refreshes faster than the grace period,
so it is not affected by them.

Harness state: `ThermalMaintenanceRuntimeHarness` stops at "artwork persistence: departed beam retains
its coating" and `HeatBandPerformanceRuntimeHarness` at "heat environment: real hot core retains strong
red coating". Both did so before today's changes (checked at 7191db4 with the cap work stashed, and
with the DEBUG side off), so the heat artwork coating was already broken by something earlier.

## Heated tiles reworked behind DEBUG, 2026-11-04

The 15:25 fire recording (area tool, about 30,000 heated tiles after walking) spent, per frame: heated
tile update 4.7 ms, visual states 4.5 ms, heat field rebuild 2.0 ms average (every tick while the camera
moved), the map 12.5 ms (`SariaMapAreas.DrawHeat` drew a quad per heated tile per frame), fire draw 3.6
ms, and the native tile rebuild 5.2 ms (vanilla draws every tile the heat lights as 9 pieces). The
rework, all behind DEBUG so the old side can be recorded:

1. `Tiles/TileGlow/HeatTileSweep.cs`: the heated tile pass reads a tile's terrain every tick only on
   screen and once per 15 tick sweep off screen, and rolls for an ember before reading the tile below.
   The visual states advance in place with a tick stamp marking the live ones. A check runs both sides
   on the same tiles and gets the same expiries and the same state values, bit for bit. 30,000 tiles off
   screen: 7.3 ms down to 3.2 ms per tick for the two passes (offline).
2. `UI/SariaMapAreas.cs`: the map tint is one image, a pixel per tile over the visible range plus 32
   tiles, refreshed every 8 ticks. The fullscreen map keeps the per tile path. The image is sampled by
   the map's own sampler, so tile edges may look a little softer than the quads did.
3. `Tiles/TileGlow/HeatVisualField.cs`: the display field is built 320 px past the screen instead of
   160, and the camera forces a rebuild only when the screen plus 160 px leaves that, instead of after
   4 tiles of travel. The screen's chunks are visited first, so when the 4,096 cell limit is reached the
   margin goes without. A full rebuild costs about 5.4 ms offline, so in a moving fight this is the
   difference between 5 ms every frame and 5 ms every 8th frame.

Not changed: the 4,096 heat visual cell limit (it was pinned in the recording, so the glow was cut off),
the 9 piece tile drawing vanilla chooses under the heat lights, and the lights themselves. The two
passes still cost about 3 ms per tick with 30,000 heated tiles; advancing only the states on screen and
catching the others up when they come back would take that to well under 1 ms, at the cost of a less
exact state for a tile reheated while off screen.

## Testing Staff tile effect area, 2026-11-04

A staff entry that is not a projectile: each use turns a tile effect on or off around the player, past
the screen on every side, with the effects ticked in its own panel. It gives each effect the same ground
with no barrier costs mixed in. `Items/Staffs/TestingStaffTileArea.cs` holds it; only the local game has
it, nothing is sent in multiplayer. It burns and damages its user like any heated ground, on purpose:
that cost can be part of the performance being measured.

Worth remembering when reading a recording made with it:
- Fire and ice refresh one band of rows per tick (about 1 to 1.7 ms offline over solid ground with both
  on). That cost shows under the heat and frost apply rows, not in the per effect update totals.
- Fire and ice keep their normal fade after it turns off (20 and 25 seconds). Wait that long before
  measuring the next effect, or the old one is still in the numbers.
- The effects' own limits are unchanged. Frost draws at most 2,048 tiles and 1,024 walls, and the heat
  field holds 4,096 cells. On a cave or wall heavy screen they can stop partway, and past that point the
  cost stops growing too, so such a screen understates ice and fire compared to psychic.

## Heated tiles at 58,000 tiles, 2026-11-04

The 16:52 recording (area tool, walking, DEBUG on with the earlier rework, up to 59,038 heated tiles) held
31.6 fps with no spare time and only 11% GPU. Per frame at 58,000 tiles: heated tile pass 5.04 ms, visual
states 5.49, heat field bounds 2.45, display field 2.60 on average but about 20 ms on one tick in eight,
Terraria's tile redraw 5.05 (1.66 with no fire, because the heat lights push every tile in view to 9 lit
pieces), fire draw 3.44. So the largest cost was walking every heated tile three times per tick, and the
worst stutter was the single tick that rebuilt the field, artwork and bands together.

Now, behind DEBUG, nothing costs more with more heated tiles off screen:

1. `Tiles/TileGlow/HeatTileSweep.cs`: a sweep every 15 ticks removes expired tiles and tiles whose terrain
   is gone and refreshes the heat field bounds, which a new application also widens at once. Lights replay
   from lists. Ember and surface particle rolls pick random tiles at the rate the per tile rolls added up to.
2. `Tiles/TileGlow/HeatVisualSweep.cs`: one row in eight of the area around the view is walked per tick,
   moving its visual states by as many ticks as passed since the last visit. Every 8 ticks the result
   becomes the display field in one step. A tile with no state that the view reaches off screen starts where
   its heat already is. Artwork and bands refresh every 16 ticks and not on a publish tick, with the artwork
   stamped over several ticks. A first build or camera jump still does it all at once.
3. `Tiles/TileGlow/IceTileLighting.cs`: a tile the last walk saw as heated draws as 4 lit pieces on the
   surface and 1 buried, instead of 9.

Offline, 59,200 heated tiles with the view moving at 1920x1080 (`Tests/TileThermalInteractionRuntimeTests.cs`,
the three update passes only):

| | Average | 95% of ticks | Worst tick |
|---|---|---|---|
| Original | 14.16 ms | 26.44 ms | 37.78 ms |
| DEBUG | 1.83 ms | 3.94 ms | 4.95 ms |

The same history run through both, compared on the screen's tiles (largest difference in the display field,
which runs 0 to 1): 0.045 while the glow rises, 0.017 steady, 0.017 fading, nothing after expiry. Lights
the same colors, hazard sources within 0.01, particle rate within 4%, embers 508 and 559 over 3000 ticks.

Expected in game: about 3.4 ms update and 11 ms draw, against 17 and 14 in the recording. The tile redraw
part of that is an estimate, because it needs the real game to measure.

What looks or behaves differently and may need tying down:
- Heated tiles lose smooth per piece lighting: 4 pieces on the surface, 1 flat piece when buried.
- New heat reaches the glow up to 8 ticks later than the original, and the artwork tint and bands up to
  about 16 ticks later. Lights also update every 8 ticks instead of every tick.
- A tile whose terrain is mined stays in the heated list up to 15 ticks (it stops glowing on the next walk).
- When the 4,096 field cell limit is reached, later tiles stop spreading glow at all, instead of brightening
  cells along the cut off edge. The limit itself is unchanged and a fully heated screen still reaches it.

## The 2026-11-07 recording: zoom, coats and psychic mixes

`performance-samples-20261107-150638-001-SP-66272.csv`, 1712x900 window, DEBUG on the whole time. Fire alone at
50,000 tiles held 60 fps (16.9 ms frames). The drops:

| Stretch | fps | What cost it |
|---|---|---|
| Fire 50k, zoom 100% | 59.9 | fire draw 4.0, tile redraw 3.5 |
| Fire, zooming to about 145% | 52.6 | fire draw 8.8: every zoom change redrew the cached fire image, and it still drew the whole unzoomed screen |
| Fire with psychic | 50.8 | tile redraw 5.6 (psychic strength looked up per tile), psychic surface 2.1 on top of the fire |
| Ice, zoom 100% | 59.2 | frost cache 2.9, artwork history 1.2 |

What David saw, and why:
- Cold walls cut off at a line that moved with the zoom: frost and heat wall coats stopped after 1,024 per
  draw pass (13,000 to 15,000 skipped per second at 100%), and Terraria draws walls one column at a time,
  so the cut was a column whose place depended on how many frosted walls each column showed.
- With psychic on, sprites lost heat coats: psychic coats shared the same 4,096 per pass room (8,948 skipped
  per second in the fire and psychic stretch).
- The coat values themselves match the original offline (within 0.03 at steady heat).
- Zoom was already recorded, but only under the psychic name `PsychicFieldZoomPermille`.

Changed (all behind DEBUG except the counters): `CameraZoomPermille`, `CameraViewTilesWide` and
`CameraViewTilesHigh` are recorded every frame and shown in PERF; no coat limit per pass, with frost and heat
wall coats drawn as tile batch quads; fire and ice take over psychic tiles (the psychic surface, tint and
coats step aside, fire and ice lean 35% toward the psychic pink, scaled by the psychic strength); the tile
redraw reads psychic strength from the dense grid; the fire draw covers only the zoomed view and zooming in
keeps its cached image. None of this has been played yet.

## Follow-up the same day: the band drifting with zoom, heat on objects, ice spikes

David: the red cloudy band near the player moved to tiles further away as the view widened; heat did not
reach trees and crates the way ice does, nor walls; the cave recording's slowdowns were not all fixed.

- The band holds 2,048 hot surface tiles, the glow 4,096 cells and the tint 4,096 cells. Both paths filled
  them from the top row of the view down, so at 100% zoom the limit was spent above the player. DEBUG now
  fills all three in square rings out from the view's center. Offline at 59,200 tiles the glow keeps the
  player's surroundings and drops the view's far corner instead.
- Heat now coats every object and wall in its radius like frost does (visual only, never part of the
  gameplay heat): `Tiles/TileGlow/HeatObjectCoats.cs`. Psychic already coated objects and walls; what cut
  them was the shared coat limit lifted earlier.
- Ice in the recording: frost display rebuild 21 to 24 ms every 6 ticks, the frost history pass 12 to 15 ms
  every 12. Offline with 23,833 frosted tiles and 5,400 walls, camera moving: worst frost tick 16.75 ms to
  5.69 ms (the picture is built over six ticks and matches the original exactly), history pass worst
  10.0 ms to nothing (tiles and their fringe are remembered when frost lands).

Still open: the 2,048 / 8,192 / 4,096 limits themselves; the frost soft targets (3,584 tiles, 1,792 walls)
keep fading the oldest frost when an area holds more than that.

## 2026-11-19: the rework leaves the DEBUG button; new work goes on it

Recording `performance-samples-20261119-184618-430-SP-13332.csv` (1920x1024 view, 120 by 64 tiles, zoom 100%,
cave, area tool). Averages per frame:

| Mix | fps | Update | Draw | Largest parts |
|---|---|---|---|---|
| Fire, 34k tiles | 60 | 4.1 | 12.3 | Terraria's tile redraw 4.7 (about 19 ms on every fourth frame), fire draw 3.1 |
| Fire and psychic, 41k | 57 | 4.5 | 15.5 | tile redraw 4.2, fire draw 4.6, psychic 0.8 for a surface it no longer shows |
| Fire and ice | 49 | 7.3 | 16.2 | heat and frost check 2.5 (25 to 30 ms every 12th tick), frost picture 3.2 |
| Fire, ice and psychic | 44 | 8.2 | 18.1 | tile redraw 7.3, frost picture 3.8, heat and frost check 2.0 |
| The same with DEBUG off | 22 | 21.4 | 39.4 | |

David also saw: psychic clearing the heat coat off crates and trees, and heated tiles at the screen edges
with no glow (the 4,096 cell limit covers about a third of that view).

Done:

1. Everything on the button up to 2026-11-07 always runs now (`Performance/Calls/ThermalRework.cs`). The
   original passes remain only for the regression harnesses, which turn the rework off to check them.
2. On the button (`ThermalRework.Debug`):
   - Sprites: a heat or frost coat stays at full strength under psychic with a faint psychic coat over it.
     Before, the coat was cut to 40% and the psychic coat left off.
   - Glow: kept in a grid over the walked area with no cell limit (`HeatVisualDense.cs`). Offline at 59,200
     tiles and 1920x1080: 3,726 heated tiles in view had no glow, now none; update 1.89 to 2.01 ms.
   - Draw: a smoothly lit full tile is one quad instead of four (fire, psychic, frost); pink turn in whole
     numbers; psychic surface not rendered when fire or ice has every psychic tile in view.
   - Heat and frost check: a twelfth of the frost records per tick. Worst tick 12.5 to 1.9 ms offline, same
     end marks.
   - Tile redraw: plain heated tiles buried two deep or more are drawn by a second fire image, right after
     Terraria's solid tiles, and Terraria skips them (`HeatMoltenTerrain.Native.cs`). Offline, 7,464 of the
     7,668 solid tiles around a full view are taken. The fire draw keeps drawing anything the last redraw
     skipped, so a tile is never drawn by neither; a check covers heat ending, a stale prepare and the
     button going off. The in game saving is not measured yet: expected most of the 4.7 ms.
     `Heated tiles drawn in the fire image` is the new counter.

Not changed: the hazard band limits (2,048 sources, 8,192 nodes) and the artwork tint limit (4,096 coarse
cells), which fill outward from the player; the frost soft targets.

## 2026-11-20: why the 11-19 button work did not help, and the fire glow on the graphics card

Recording `performance-samples-20261120-153532-536-SP-21604.csv` (fire only, 20k to 43k heated tiles, 1712x900,
zoom 100%). David: "this didnt seem to improve it at all besides the visuals maybe". Single frame readings:

| | DEBUG on | DEBUG off |
|---|---|---|
| fps | 51 to 53 | 57 to 59 |
| Fire image redraw (every other frame) | 11 to 13 ms (15,000 glow cells) | 5 to 6 ms (4,096 cell limit) |
| Terraria tile redraw (every 4th frame) | 7 to 8 ms | 12 to 13 ms |
| Terraria wall redraw (every 4th frame) | 5 to 7 ms | 5 to 7 ms |

The full screen glow gave the CPU three to four times the cells to color, which cost more than the buried
tile skip saved. Lesson: a visual that grows with screen area cannot stay on the CPU path that colors every
cell every other frame.

On the button now:

- The fire glow is drawn by the graphics card (`Tiles/TileGlow/HeatMoltenTerrain.Gpu.cs`,
  `Effects/HeatMoltenTerrain.fx`). Per heat publish the heat becomes a texture (one texel per 8 px, previous
  and current) and the tiles become quads in a vertex buffer; per frame the shader blends and colors each
  pixel from a palette texture filled from the C# palette functions. On a real device
  (`Tests/HeatGpuGlowGpuHarness.csproj`, RTX 2060, 8,248 cells, 1920x1080): mean difference 0.4 of 255 from
  the CPU glow, worst 12; CPU cost per frame 6.0 ms to 0.55 ms including the rebuild every 8th frame.
  Works at any zoom.
- The buried tiles Terraria skips are quads drawn by the same shader after Terraria's solid tiles, with the
  light at each corner. Skips and quads are made together when Terraria starts its redraw, so they cannot
  disagree. Device check: pixel exact against SpriteBatch.
- Psychic over a heat or frost coated object or wall: one coat carrying the pink instead of a second,
  psychic coat (the recording had 22k to 30k psychic wall coats a second from psychic leftovers under fire).
  A heat coat's pink is read by `IceObjectFrost.fx` from blue below alpha; plain coats draw exactly as before.

Known difference: a mined heated tile keeps its glow until the next heat publish (up to 8 ticks).
Still open: Terraria's wall redraw (5 to 7 ms every 4th frame), the hazard band draw (about 1 ms a frame).

## 2026-11-21: the 11-20 work kept, and ice made to mix with the others

Recording `performance-samples-20261120-222022-687-SP-21864.csv` (1712x900, zoom 100%, cave, tile effect area).
Per frame, read from the spike log's frames (the CSV averages lag ten seconds):

| Mix | DEBUG | fps | Frame | Largest parts |
|---|---|---|---|---|
| Fire and psychic, 45k tiles | on | 50.5 | 19.8 | coats 2.3 (5.5 on wall redraw frames), wall redraw 2.2, tile redraw 2.0, fire draw 1.7 |
| Fire and psychic, 40k tiles | off | 44.7 | 22.4 | fire draw 3.7, tile redraw 2.9 |
| Fire, ice and psychic | on | 38.8 | 25.8 | frost picture and heat check 4.3, coats 3.3 (7.3 on wall frames), frost draw 1.9, psychic draw 1.3, the area tool's frost 0.9 |
| Ice and psychic | on | 51.7 | 19.3 | frost picture 2.5, frost draw 2.0, psychic draw 1.4 |
| Ice only | on | 59.4 | 16.8 | frost picture 2.3, frost draw 1.8 |

David: "lets keep these". The 11-19 and 11-20 button work now always runs (`ThermalRework.Second`); only the
harnesses turn it off to compare.

On the button now, each checked offline against what it replaces:

| Change | Before | After | Same result |
|---|---|---|---|
| Fire meets ice (10,769 frost records) | 0.73 ms a tick | 0.19 | the same marks on all but 12 of 6,492 records |
| Frost on terrain drawn by the graphics card (2,893 tiles, RTX 2060) | 0.72 ms a frame | 0.16 | mean 0.56 of 255, worst 3 |
| Frost picture rebuild (23,833 tiles, 5,400 walls) | 1.47 ms a tick | 1.09 | every value of the picture |
| Wall pass with fire, ice and psychic coats (10,000 walls) | 12.1 ms a pass | 7.2 | the same 14,829 coats |
| Psychic surface drawn by the graphics card (3,798 tiles) | 2.8 ms a frame | 0.85 | mean 1.7 of 255, none past 24 |

Lessons:
- Spreading a pass over twelve ticks raised its total work, because each twelfth rebuilt the heat around it from
  scratch though the twelfths share most of it. Keep what the slices share for the whole cycle.
- A dictionary of large structs is slow to read through: each entry copies its value (150 to 180 bytes here). Read
  keys only, or the value in place (`CollectionsMarshal`).
- A graphics card path only saves CPU time when its rebuild is cheap: the first psychic build made 120,000
  vertices through lists and cost more than the CPU drawing it replaced. One quad for a smooth tile, the two
  passes in one, and writing straight into the array brought it to a third.

Not changed: Terraria's own tile and wall redraw, the tile effect area's frost application (0.9 ms a frame while
it refreshes), the heat display walk (1.2 to 1.7 ms), the hazard band draw (about 1 ms), and the frost fringe step.

## 2026-11-21, later: where the hitches came from

Recording `performance-samples-20261121-085925-204-SP-28436.csv` with its spike log (fire and psychic, then fire,
ice and psychic, DEBUG on with short stretches off). The three other logs of that morning were menus and pauses
with no effects. Per second the game held 55 to 60 fps with DEBUG on in the full mix (50 to 55 off), so the
hitches David saw were single frames: 742 of the 7,467 frames in the spike log took 24 ms or more.

Terraria redraws its solid tiles when `Main.renderCount` reaches 3 (every fourth draw) and its walls on the next
draw. Grouping every frame by what ran in it gave a fixed four frame rhythm (fire, ice and psychic, DEBUG on):

| Draw | What runs | Frame |
|---|---|---|
| A, solid tile redraw | tile redraw 6.8 to 8.5 ms; on every other one also the fire publish (about 3 ms) and the fire's graphics card rebuild (about 4.8 ms) | 17 to 24 ms, 25 to 36 with the fire work |
| B, wall redraw | wall redraw with coats 5 to 5.8 ms, psychic refresh 0.9 | 15 to 20 ms |
| C | nothing large | 10 to 15 ms |
| D | psychic refresh 0.9, frost picture step | 13 to 17 ms |

The fire's 8 tick work landed on the solid tile redraw every single time in this session (850 of 850 rebuilds),
and those frames were 604 of the 742 slow ones. The frost picture added 1.3 to 4 ms on every tick, redraw frames
included (its fringe step is the heaviest: 1.9 ms offline at 23,833 tiles). Other hitches: Saria's own draw took
7 to 10 ms in 256 frames, about every 15 frames during the fight, which is not tile effect work and was left
alone; the burning player's flame mask build (6 to 10 ms, once); dust (16 ms, once); the interface (229 ms, once,
a menu).

On the button now (all keep the same pictures, a frame or two later at most):
- `TerrariaRedrawRhythm` counts which draws carried a solid tile or wall redraw.
- The heat publish, the artwork restart and the bands wait up to two ticks for an update whose draw has no
  redraw, then keep their 8 tick rhythm there.
- The fire's graphics card rebuild waits the same way; the last picture stays as it ended, and the new one's
  blend runs from its build. On the card: the late picture differs from the last one by a mean of 0.01 of 255.
- The fire's heat texture holds one value per tile (0.8 of it) and the card blends them, which gives exactly
  the old corner values: 3.08 ms to 0.17 ms per rebuild at 8,248 cells, and the glow's cost per frame 0.52 to
  0.20 ms with its rebuilds.
- The frost picture's fringe, material and swap steps wait the same way; a picture takes 8 ticks instead of 6
  and its blend spans what the last one took.
- The psychic surface refreshes on the two frames of four with no redraw instead of every other frame.

The lines David saw fully zoomed in were not in the overlays themselves: drawn at 2x on the card over real tile
textures (`Performance/Temporary/Reports/HeatGpuGlow/zoom-*.png`) the fire, frost and psychic overlays show no
seams. A likely source is the tiles under them: a tile the frost or psychic tint (or heat) brightens is drawn
as 1 or 4 flatly lit pieces (`IceTileLighting.SlicedBlock`) instead of Terraria's 9, so neighbors step in
brightness at tile edges. Not confirmed in game.

Lessons:
- Work on a period that is a multiple of Terraria's four frame redraw can lock onto the redraw frame for a whole
  session. Group frames by what ran in them; averages hide it.
- A harness that times many large uploads back to back slows the driver for the checks after it. Time those
  last.

## 2026-11-21, afternoon: the tile redraw is what is left, and the button work kept

Recording `performance-spikes-20261121-134337-995-SP-20564-part11` to `part18`. The session ran 34 minutes and
wrote 18 spike parts; the recorder's 128 MB limit deleted its first 20 minutes, where fire met ice, while it was
still recording. The session being written now keeps its files up to 512 MB and older sessions go first
(`PerformanceTelemetryWriter.PruneKnownDiagnostics`).

What survived (14:02 to 14:08 in play: a small fire of 550 to 640 heated tiles, three psychic fields, no frost,
DEBUG on throughout):
- None of the 2,250 fire rebuilds fell on a redraw frame; they now average 16.2 ms frames.
- Frames where Terraria redraws its solid tiles average 23.2 ms against 14.5 to 15.4 for the others, with the tile
  redraw itself at 9.3 ms. They are 1,221 of the 1,226 frames over 24 ms.

The button work of 2026-11-21 is kept (`ThermalRework.Third`, always on; the harnesses turn it off to compare).

What our hooks cost inside that redraw, measured offline:
- A detour on FNA's `SpriteBatch.PushSprite` that only forwards costs 16.4 ns a sprite (SpriteBatch alone: 72),
  and it runs for every sprite the game draws, every lit piece of every tile in a redraw included.
- The three per tile detours (`TileLoader.PreDraw`, `DrawSingleTile`, `TileLoader.PostDraw`) cost 126 ns a tile
  with no effect active (1.58 ms per 12,528 tile redraw) and 2.6 to 2.9 ms with effects.
- The coat lookups themselves are cheap for plain ground: heat and psychic object coats skip terrain outright.
Next: patch those call sites with one static check instead of detouring them.

Fire meeting ice was not in the surviving part, so its in-game cost is still unmeasured.

## 2026-12-16: the lines fully zoomed in

David's screenshot showed thin dark lines, one per tile row, across deep heated ground at full zoom. They were
1 screen pixel tall, 32 apart, and only where the graphics card draws buried tiles in Terraria's place. Cause:
on a view an odd number of pixels tall (1009 here), Terraria's 2x zoom translation is a half pixel, so the
screen's sample points sit exactly on the edges of each tile's frame in its sheet. Point sampling then rounds
some rows into the transparent 2 px gap between frames, and the black behind shows. Terraria's own tiles never
show this because its tile image is drawn at 1x and scaled as one picture.

Fix: every quad drawn straight to the screen from a tile sheet or atlas reads 1/64 texel inside its frame
(`IceObjectFrostMath.SheetInset`: the fire's relief and buried tiles, the psychic surface, the frost). Drawn on
a 1920x1009 view at 2x, the seam rows went from 8 to 0; at 1x the buried tiles still match Terraria's exactly.

Lesson: per tile quads drawn at a zoom must not sample their frame's exact edge; the view's size parity decides
whether the zoom adds a half pixel.

## 2026-12-22: Terraria's own redraws, drawn in one go

Measured in the real game this time, by itself: a small helper mod turns on the Testing Staff's tile area, times
every part of each frame and compares pictures. 1920x1080, every tile on screen lit, Ryzen 9 5950X, RTX 3090.

Where the time went with no effect on at all (ms per redraw, each once every four frames):

| Place | Solid tiles | Cave background | Terraria without the mod |
|---|---|---|---|
| Cave | 14 to 17 | 11 to 14 | 9.9 and 9.6 |
| Solid rock | 20 to 24 | 8 to 10 | 14.9 and 7.2 |

- Terraria draws every lit tile, and every piece of cave background behind it, as up to nine sprites: about
  100,000 for a full screen. The background was not in any of our recordings' notes; it is as heavy as the tiles.
- Our own hooks added about 4 ms to a solid tile redraw with nothing active (switched off one at a time in the
  running game: `SpriteBatch.PushSprite` 2.0, the three per tile detours 1.5, `Lighting.GetColor` and the tile
  texture 0.9). With all of them off it still took 15 ms, so removing hooks alone was not the answer.

What the DEBUG button now switches (`ThermalRework.Debug`, listed in `PsychicPelletFastMode.cs`):
- Plain blocks and the cave background are one quad each, and their light is one small image with four by four
  pixels per tile, multiplied over them once (`Tiles/TerrainRedraw/`). Terraria still draws everything special.
- Walls and their coats go into two vertex buffers in Terraria's order, and the coats are read on several cores
  (`IceObjectSpriteRenderer.Walls.cs`).
- The fire's and the frost's quads are made by several cores, the haze over hot ground is one buffer, and a heat
  sweep over more than 8,192 tiles is shared (eight players' fire, 360,000 tiles: 20 ms to 4 to 8 ms).

Two runs of each, before and after by turns, 20 scenes (cave, solid rock, open cave with walls, surface; nothing,
ice, fire, psychic, all three), 4,000 frames each:

| | Before | After |
|---|---|---|
| Average frame | 12.6 ms | 7.7 ms |
| Slowest 1% of frames | over 32.8 ms | over 15.7 ms |
| Frames over 16.7 ms | 1,123 | 21 |

Fire on the surface gained least (8.7 to 8.3 ms), and the surface with all three effects nothing (9.1 and 9.4). In a
cave and in solid rock with no effect on, 95% of the frames now take under 9.4 and 8.6 ms, against 15.4 and 20.2 for
Terraria without the mod on the same PC.

The view moving 3 pixels a tick, 480 frames a scene, average and 95%: solid rock 9.9 and 21.6 ms to 4.6 and 6.6, cave
with ice and psychic 13.6 and 24.0 to 9.2 and 11.4, open cave with all three only 14.6 and 19.4 to 13.7 and 19.1 (103
frames over 16.7 ms to 55). Moving with fire on is what is left to improve. The whole run used less processor time than
before, about 53 s against 59, so the shared work is not paid for with other cores.

**Dedicated servers swept every heated tile on every tick.** `UpdateHeatVisualField` has nothing to do on a server, so
it cleared the display field there each tick, and `ClearHeatVisualSweep` also restarts the heat sweep's 15 tick clock.
Single player and hosting from the game were never affected. Fire from eight players on a real dedicated server with
one client on it, 900 ticks a run: 15 to 18 ms a tick before (112 to 788 ticks over 16.7 ms), 2.4 to 2.8 after (at most
one). The lists that were cleared there stay empty on a server (counted over 900 ticks), and embers fall as often.

Is it the same picture? The same frame was drawn both ways in the running game and every pixel of Terraria's tile,
wall and background images compared, on over 400 screens: a tour of the world, screens of random blocks, paints,
slopes, liquids and walls, 100 to 200% zoom, Spelunker and Dangersense on, all effects on. Walls are identical.
Tiles and background are at most 1 of 255 off on a few percent of the pixels, the graphics card's rounding. The
fire's and the frost's quads are the same bytes and the haze the same pixels; how the psychic surface is made was not
touched. The harnesses end as they did before, their known failures included.

Lessons:
- Compare whole pictures over random tiles, not a few chosen scenes. That is what found the Grate, the one block
  that holds liquid inside itself, and that the dirt background draws unlit pieces black instead of not at all.
- The .NET 6 that tModLoader runs on can compile `Vector128.Create(a, b, c, d)` to wrong values (see
  `TerrainLight.cs`). Load the values from memory instead.
- Sampling profilers blame short native calls such as `Stopwatch` for work around them. Switch a thing off, or
  time it, before believing it.
- A gain larger than the change explains is a finding of its own. The server's was, and led to its real cause.
- Look into every freeze before calling it noise. One of 1.3 s, in the build from before this work, was caught with
  the game's thread waiting on the graphics driver's lock (its `wchan`), most likely held by another program on the
  shared test PC. One of 0.7 s in the new build looked the same (in the draw, outside every timed part) but was not
  caught in the act, and did not come back in nine more runs.
- Hitches at fixed places while moving are in both builds: 50 to 60 ms in solid rock (41 in Terraria without the mod),
  30 to 50 ms where a new block type is first drawn (27 without the mod), and one of 65 to 80 ms in the open cave
  that did not show in the one run without the mod. That last one is worth a look.
- Sharing work between all cores made the slowest frames slower on a busy PC. Eight threads and small parts, with
  the game's own thread helping, did not.

Not changed, and now the largest that are left with all three effects on: `RunFrostStep` (1.0 ms a tick, up to 3.8),
`UpdateHeatVisualFieldFast` (0.9, up to 3.7, mostly the walk and `StampHeatArtworkSeeds`), `UpdateAuthoritativeArtwork`
(0.4) and the psychic surface refresh (0.4). With another mod that draws on every tile or wall, Terraria's own
drawing is used for those, as before.

## 2026-12-22: the same in normal play

The numbers above are for a screen with every tile lit, which is close to the worst case. These are from normal play
in the real game: only the game's own light, Saria thrown out with the HealBall and following, attacking and charging
in all seven forms, enemies spawning, the player running, flying, digging and placing torches. The DEBUG button was
pressed every 120 ticks, so old and new drawing are measured in the same fight. 28 situations, three runs of each.

| | Average, ms | Slowest 1%, ms | Frames over 16.7 ms |
|---|---|---|---|
| Exploring (11 places) | 7.6 to 5.9 | 24.7 to 15.5 | 4.7% to 0.8% |
| Blood moon, goblin army, pumpkin moon | 8.2 to 6.9 | 20.8 to 14.8 | 3.8% to 0.7% |
| Ten bosses, King Slime to Moon Lord | 8.5 to 7.1 | 26.3 to 17.9 | 6.1% to 1.4% |
| Charged attacks in caves | 11.5 to 8.7 | 26.4 to 18.8 | 12.5% to 1.8% |
| All | 8.8 to 7.0 | 25.5 to 17.3 | 3,960 of 57,994 to 707 of 58,174 |

- Most gained: underworld (26% late frames to 1.8), Wall of Flesh (25.9 to 2.2), Plantera (16 to 1.6), all three charged
  attacks in one cave (18.5 to 3.5). Least: Skeletron, Duke Fishron with the water summon and the Eye of Cthulhu, 8 to
  10% off the average. Where late frames were already rare (jungle, King Slime, Skeletron) their number did not change.
- Of the old late frames 78% were the solid tile redraw. What is left is mostly images used for the first time and
  effects drawn outside of the redraws (33%), Terraria's lighting (29%) and the game update (19%).
- In normal play the fire sentry heats about 100 tiles around itself. Heat over the whole screen, where the gain is
  small, only happens with the Testing Staff.
- Two real clients on a dedicated server, bosses, fire with psychic and then water with fire: 11.4 to 10.3 and 10.9 to
  9.7 ms on average, late frames 420 to 75 of 3,360 and 215 to 42 of 2,240. The server itself: 2 ms a tick either way.
- The build from before this work and this one, played side by side for nine minutes each: 1,063 and 200 late frames
  of 23,100. Memory grew by about the same in both (583 to 628 MB and 585 to 616 MB) and levelled off.
- Pictures compared in these same situations, on about 240 screens: as above, walls identical, tiles and background
  at most 1 of 255 off, effects the same bytes. Also at the four edges of the world, at three window sizes, 100 to 200%
  zoom, lowest and highest quality, with painted, actuated and flooded ground, after leaving and coming back, and after
  a mod reload. In white, retro and trippy light, and with another mod that draws on every tile and wall, Terraria's own
  drawing is used. The camera mode uses it too.
- Found this way: with an effect on and few walls in view, reading the walls' coats on several cores took longer than
  on one (0.3 ms to 0.5 and more a redraw). Fewer than 1,000 walls are read by the game's own thread now. The table
  was measured before that change.

Two older faults showed up when reloading mods, neither of them from this work. Both are fixed since the same day:
- Thirteen places freed textures or effects from the loading thread when the mod unloads, which tModLoader refuses
  once Saria has been used, and then asks for a restart. They go through `Main.QueueMainThreadAction` now, as elsewhere
  in the mod. The places were found in the compiled mod, by following every `Unload` to the FNA calls that check the
  thread. Ordinary sounds may be stopped from any thread, only streamed ones may not.
- `SariaCloud.Unload` put Terraria's cloud images back while a Saria or Morshu cloud could still be in the sky of the
  menu. Its type is past the end of the list, and Terraria stopped with an error in `Cloud.Update`. Such a cloud becomes
  an ordinary one now, in the same step on the game's own thread.
- Checked with real reloads after playing in every form, with something to free in each place and a dozen Saria and
  Morshu clouds in the sky: before, a restart message and the cloud error; after, three reloads in a row, everything
  freed.

## Next recording

Fire meeting ice for a minute or two, then fire with psychic and ice alone, with DEBUG on and then off (the button now
covers only the work of 2026-12-22). Group the spike log's frames by redraw as above, and look closely at blocks, cave
background and walls while pressing the button: nothing should change but the frame rate.
