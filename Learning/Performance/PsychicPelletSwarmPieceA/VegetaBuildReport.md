# Vegeta report: psychic pellet swarm, piece A (2026-10-31)

Working copies are in `/mnt/user-data/outputs/SariaMod/`. Nothing was written to the PC.
A unified diff of the 11 edited files (CR stripped) is at
`/tmp/claude-0/-home-claude/4a434416-85cb-5f68-ba12-5732daf2a8bd/scratchpad/vegeta_pieceA.diff`.
The edit scripts are in `scratchpad/vegeta_edits/` and the new-file sources in `scratchpad/vegeta_src/`.
I followed the brief, with Omega Shenron's six corrections where they conflicted.

## Files

### Edited

Each staged original was copied to outputs before editing. Line endings are kept: the editor reads the file, edits
it with LF, and writes it back with the file's own ending. The old outputs copies of these files were byte-identical
to the fresh originals.

| File | Device mtimeMs of the staged original | Endings | Change |
|---|---|---|---|
| Items/Strange/LocatorPellet.cs | 1793389174941 | CRLF | In `ModifyHitNPC`, `if (SwarmStandIn) { EndSwarmStandInHit(); return; }` runs before `Projectile.Kill()`. Only stand-ins set the flag, so the attack (`IsPsychicPellet`) branch is unchanged. |
| Items/Strange/LocatorPelletFastPath.cs | 1793389175376 | LF | `EnsureChaseList`: `activePellets` now starts at `PsychicPelletSwarm.Count`. New `SeparateFromProjectiles`: the TrySeparate rule against the projectile grid, for a position that is not in the grid. New `ChaseSwarmTarget`: the ChaseTarget rule and stagger, using the swarm slot in place of whoAmI. New `CollectTouchingNpcs`: NPCs touching a box, from the per-tick touch grid, deduplicated with a stamp array. `Clear` resets the stamp. |
| Items/Strange/LocatorPelletVisualBudget.cs | 1792905649657 | LF | `Refresh` adds `PsychicPelletSwarm.CountVisible(view)` to `visiblePellets`. New `AdmitSwarm(slot, handle, position, lightning)`: the same credit, with its own `SwarmEmitter[1105]` keyed by handle (slot + generation). New `IsVisible(Vector2, w, h)` overload. `Clear` also clears the swarm emitters. |
| Items/Strange/LocatorLightShapeVisuals.cs | 1792905549607 | CRLF | New `SpawnSwarmPelletTriangle` and `SpawnSwarmPelletLightning`. Each creates the dust, then retires it if the budget refuses, as before. |
| Items/Strange/LocatorShimmerVisuals.cs | 1793383368207 | CRLF | New `ResetForSwarm()`, so each slot reuses its pooled instance. New `UpdateSwarm(slot, position, velocity, scale, culled)`: Update's ordinary-pellet path (per-tick age and the loose shimmer every 4 to 6 ticks), reading history through `PsychicPelletSwarm.OldPosition`. |
| Items/Strange/PsychicPelletAccounts.cs | 1793368879419 | LF | New `SwarmCommitBase` (= MaximumFieldContributors, which is unchanged) and a separate `swarmEntries[1105]` table. New `TryCommitSwarm`: commits slot `1000 + swarmSlot` with the handle as the identity (always 2048 or more), and adds the handle to `committedIdentities`. `RemoveAt` frees the swarm table entry. `ResetLookups` clears the table. |
| Netcode/PsychicPelletAuthority.cs | 1793383369109 | LF | `PsychicPelletGrant.SwarmHandle`. `SpawnLocally`: when `PsychicPelletSwarm.UsesSwarm` (single player and FastMode on), it calls `SpawnInSwarm`, which does Spawn, `RecordSpawn(0 or maxProjectiles)`, `TryCommitSwarm` and `TryGet`, and removes the record if the commit fails. `Exact` has a swarm branch (`Holds`). `Finish` credit has a swarm branch (`CanCredit`: recalling, not hit, within 160 px). The 40-tick age check moved earlier in the `&&` chain (pure, same result). `Retire` ends a swarm record with `Remove`. |
| Performance/Calls/LocatorVisualDiagnostics.cs | 1793303812051 | LF | `State` and `Publish` add `PsychicPelletSwarm.Count` to the pellet and flight counts. `Publish` sets the `SwarmPellets` gauge. |
| Performance/PerformanceTypes.cs | 1793458577085 | CRLF | `SwarmPellets` appended after `GpuGameMemoryMegabytes`, before `Count`. |
| Performance/PerformanceProfiler.cs | 1793458577586 | CRLF | `"Swarm pellets"` appended after `"GPU dedicated memory, this game (MB)"`. It is not in the rate list, so it is a gauge. |
| Performance/Calls/PsychicPelletFastMode.cs | 1793470591158 | CRLF | The comment now says what DEBUG left-click does for the swarm. No code change. |

### New (CRLF, no BOM)

| File | Content |
|---|---|
| Items/Strange/PsychicPelletSwarm.cs | `public sealed partial class PsychicPelletSwarm : ModSystem`. Fixed SoA arrays (capacity 1105) with a free stack. Handles are `(generation << 11) \| slot`, with the generation bumped on release. Frees during the update pass are deferred. Also: Spawn, Remove, Holds, CanCredit, OldPosition (30-entry ring, read newest first like oldPos), CountVisible, carrier management (`EnsureCarrier`, `KeepsCarrier`) and reset on world load, unload and mod unload. |
| Items/Strange/PsychicPelletSwarm.Update.cs | Runs in `PostUpdateProjectiles`. Two updates per record in vanilla order: UpdateFieldExtra or recall (`numUpdates == 0` block in the first update), ordinary AI, staff bounce, move, hit test for that update, history push, `timeLeft--`, end at 0. Also the Kill equivalent, FinishExtra, TryRecallFieldExtra, OrbitFieldClockwise, NearView, and the swarm separation grid. |
| Items/Strange/PsychicPelletSwarm.Hits.cs | Builds a swept box per damaging update, gathers candidates with `CollectTouchingNpcs`, and sorts them by an exact entry time (slab test matching the integer `Rectangle.Intersects` of `Projectile.Damage`). Then loads the stand-in and calls `projectile.Damage()` per contact until one lands. |
| Items/Strange/LocatorPellet.Swarm.cs | Stand-in mode: `SwarmStandIn`, `SwarmStandInStruck`, `MarkSwarmStandIn`, `LoadSwarmStandIn(world, account)` (resets every per-pellet field, then `InstallAccount`), and `EndSwarmStandInHit` (sets struck, `timeLeft = 0`, `active = false`; no Kill). |
| Items/Strange/PsychicPelletSwarmCarrier.cs | A plain ModProjectile, not a LocatorPellet. Texture `SariaMod/Items/Strange/LocatorPellet`, 2x2, harmless, owner 255, `DrawScreenCheckFluff = 32000`, kept at screen centre. It kills itself when the swarm is empty, and its PreDraw calls `PsychicPelletSwarm.Draw`. |
| Effects/Saria/PsychicPelletSwarm.Draw.cs | A partial of the swarm. Per frame: the vanilla camera ± fluff cull and the `NearView(DrawMargin)` cull. Then it loads the draw stand-in (position, oldPos from the ring, scale, alpha, timeLeft, rotation, friendly, hostile = false, gfxOffY = 0) and calls the unchanged `LocatorTrailRenderer.TryDrawFlightPellet(pellet, recordVisuals)`. If that returns false, it falls back to `visuals.Draw` + `DrawFlightHead`. |

## How Omega's six corrections are met
1. **Proxy Kill.** The stand-in never calls `Projectile.Kill`, so `Main.projectileIdentity` is untouched. `ModifyHitNPC` reports through `EndSwarmStandInHit`. Penetrate 1 still breaks the vanilla loop.
2. **Per-pellet state.** `LoadSwarmStandIn` resets these before every `Damage()`: ExtraHit, ExtraRecalling, extraRecallFade, PelletAcknowledged, unacknowledged ticks, the triangle timer and the cached target. It sets `extraFinished = true`, because the record finishes, not the stand-in. It then calls InstallAccount (account, phase 0, damage, penetrate 1, cooldown 7). `StrikeFrom` then sets active, whoAmI 1000, owner, position, velocity, numUpdates, timeLeft, scale, alpha, rotation, friendly, hostile, knockBack 10, direction, penetrate, the local immunity flags, the cleared `localNPCImmunity` and `TestingStaffDamageOverride`. The order is: MarkExtraHit (MarkSpent) → buffs, sound, XP, gore (in ModifyHitNPC) → after `Damage()` returns, `extraHit = true; Kill(slot)` → Finish(false), once per record (`extraFinished[slot]`).
3. **Timing.** Each update is AI → move → hit test for that update only. A hit ends the record, so the second update never runs. Only updates where `friendly` is true after AI can hit: no startup, a target present, not recalling. The recall `numUpdates == 0` block runs in the first update. Target search uses the existing stagger rule in every update (`ChaseSwarmTarget`), so up to 150 pellets search every update.
4. **Authority.** Swarm commits use their own table and `MaximumFieldContributors` is untouched. `Exact` sees live records through `Holds`, so `Update` does not retire them after 120 ticks. `Retire` removes the record. `Finish` credits from the record's state.
5. **Visual budget.** `AdmitSwarm` is keyed by slot and handle; the stand-in's whoAmI never drives it. `VisiblePellets` counts swarm pellets, which feeds `TailSampleBudget` and `TailDetailDivisor`. Shimmer, triangle and lightning have Projectile-free entry points. Existing signatures are unchanged. New methods use **new names**, not overloads, because `Tests/LocatorPelletDensityTests` looks up `Admit`, `SpawnPelletTriangle` and `SpawnPelletLightning` with `GetMethod(name)`, and an overload would throw AmbiguousMatchException.
6. **Carrier.** It is not a LocatorPellet. Owner 255 keeps it out of every separation neighbour test, since those only count same-owner projectiles. Fluff is 32000 and it stays at screen centre. It is not counted as a pellet anywhere and it dies when the swarm is empty.

## Deviations from the brief (and why)
- **Hits:** tested per update (swept over that update's move) instead of once per tick. Required by Omega item 3.
- **Target search:** per update with the existing stagger, not once per tick. Required by Omega item 3.
- **Separation:** found once per tick (start-of-tick grid) and the same push applied in both updates, as the brief says. The 32 cap keeps following the live FastMode flag, as TrySeparate does. Swarm neighbours are checked first, then projectiles, sharing the cap.
- **Emission view test:** NearView(EmissionMargin) is computed once per tick, at the start. The first update reads exactly what today's code reads; the second reuses it, where today it recomputes (visual only).
- **Counters:** separation, target and field counters still increment per update, as today, so recordings stay comparable, even though the separation query now runs once per tick.
- **Timing scope:** a single `LocatorPelletDamage` scope wraps the strike loop only when there is a real contact. The cheap prefilter counts toward `PsychicPelletUpdate`, which wraps the whole swarm pass once per tick (today it wraps each AI call). The `Damage` detour nests inside the outer scope and is deduplicated by depth.
- **New method names:** used in place of overloads (see item 5 above).
- **Draw partial:** placed in `Effects/Saria/` as a partial of the swarm class (draw-only code). The carrier ModProjectile stays in `Items/Strange/` beside the pellets.
- **Spawn counter:** `RecordSpawn(0)` on success and `RecordSpawn(Main.maxProjectiles)` when the swarm is full, so "attempts without a slot" keeps its meaning.

## Deliberate behaviour changes (for the brief and the user)
- Swept hit test: a fast pellet no longer skips a small enemy inside one update. The stand-in is placed at the first contact point along the move, so sound and gore come from there. XP per pellet is unchanged, but slightly more pellets land hits.
- Draw order: all swarm pellets draw together at the carrier's projectile slot.
- `Main.rand` order: swarm pellets update after all projectiles, in slot order.
- Mid-phase spawns: a pellet spawned during the projectile phase (barrier hits) updates in the same tick. Its first AI still sees timeLeft 600 and it still searches for a target immediately.
- GlobalProjectile hooks: AI, PostAI, PreDraw and others no longer run on swarm pellets. The FairyProjectile.AI timing scope no longer counts them, and per-type draw cost now goes to the carrier type.
- One-way push: projectile-path pellets (DEBUG off, spawned earlier) do not see swarm pellets as separation neighbours.
- Minion bookkeeping: vanilla's minion step, which happens because LocatorPellet sets `minion = true`, is not repeated. Today each pellet raises `player.numMinions` once per tick (in update 2), which shifts `minionPos` of later minions. The overfilled-slot kill branch cannot fire for minionSlots 0, because slotsMinions only accumulates entries that fit.
- Separation: one query per tick instead of two; the push is applied twice.
- Profiler: the `ActiveProjectiles` and `OtherProjectiles` counters drop while swarm pellets exist. The new `SwarmPellets` gauge keeps recordings comparable.

## Behaviour I could not reproduce exactly
- **Stand-in `identity`:** left at the `new Projectile()` default (0). It is never written to the identity map, but other mods' hooks that read `projectile.identity` during the hit see 0, not a real value. whoAmI is 1000 (the native sentinel), as Omega recommended.
- **CritChance, ArmorPenetration, DamageType:** come from `SetDefaults`. I believe that matches a pellet created with `NewProjectile(EntitySource_Misc, …)`, which does not take item stats [I, not verified against tML 1.4.3 NewProjectile].
- **Hit direction:** `direction = velocity.X < 0 ? -1 : 1`. This is Update's post-move rule from Omega's IL (IL_0e54), assuming `AutomaticallyChangesDirection()` returns true for this type [I].
- **Bad positions:** a NaN or infinite position ends the record silently. Vanilla only drops a projectile at the world edge (I copied that test too, from Update IL_00c4 to IL_0123). For NaN, its `blt.un` check would let the projectile continue.
- **Stand-in shimmer:** the hit stand-in's own `tailVisuals` is never updated or used (no AI runs); only the record's visuals are.
- `IsRegistered(LocatorPellet)` and `ReceivePelletRetirement` have no swarm branch. The first is only called for projectile pellets on the server; the second only runs on MP clients. Neither is reachable for swarm pellets.

## Compile risks (no compiler here)
Everything was checked against usage elsewhere in the mod or against Omega's IL. Points I am least sure of:
1. `Projectile.Damage()` is called directly on a non-pool projectile. It is public in 1.4.3 (On-hookable, and tests call it by reflection). If it is not public, `StrikeFrom` will not compile.
2. Two static constructs: the expression-bodied static constructor `static PsychicPelletSwarm() => ResetStorage();` in a ModSystem, and static field initialisers spread across partial files (the separation dictionary is in the Update partial). C# runs every initialiser before the static constructor body, so this should be fine.
3. Pattern variable `pellet` inside the false branch of the ternary in `Finish`, and inside `Exact` (expression-bodied). Both are legal C# 9 as far as I can tell.
4. `npc.Hitbox`, `Main.Camera.ScaledPosition/ScaledSize`, `Main.leftWorld/rightWorld/topWorld/bottomWorld` and `ProjectileID.Sets.DrawScreenCheckFluff` are all used elsewhere in the mod or in the IL.

## Open risks / things to test in game
- **Never run:** nothing here has been compiled or run. Build with `dotnet build SariaMod.csproj` first.
- **Carrier:** owner 255 in single player is unusual. Watch for a mod or system that kills or ignores world-owned projectiles in SP; I found none in this mod. If the projectile pool is ever completely full, the carrier cannot spawn and swarm pellets are not drawn until a slot frees.
- **Damage cost:** each real contact calls `Damage()`, which loops over 200 NPCs; the prefilter is tighter than `TouchesNpc`. Barrier fights with big NPCs (the box crosses more than 16 cells and falls back to scanning all NPCs) are worth profiling.
- **Profiler UI:** `PerformanceProfilerUiAdapter` lists counters by hand. "Swarm pellets" appears in CSV and JSON, but not in the panel unless it is added there.
- **Tests:** Gohan's section G fixtures that assume `Main.projectile` pellets will see none while DEBUG is on in SP.
