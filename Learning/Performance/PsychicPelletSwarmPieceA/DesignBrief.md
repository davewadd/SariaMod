# Psychic pellet swarm, piece A: design brief (2026-10-31)

Project: SariaMod, tModLoader 1.4.3.6 (FNA, C# / .NET 6). User's mod folder on Windows:
`C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader\ModSources\SariaMod`
(reach it only with the `mcp__remote-devices__*` tools; `device_stage_files` copies into
`/mnt/user-data/uploads/SariaMod/...`). Working copies are edited in `/mnt/user-data/outputs/SariaMod/...`.
Nothing is committed to the PC by helpers; the lead commits. There is no C# compiler here: code must be
checked by careful reading against the real APIs used elsewhere in the mod.

Background inventories (read them first, they are accurate as of 2026-10-30):
- `scratchpad/krillin_pellet_inventory.md`: exact behaviour of LocatorPellet (all modes).
- `scratchpad/gohan_pellet_readers.md`: every reader that assumes a pellet is a Projectile.
(scratchpad = /tmp/claude-0/-home-claude/4a434416-85cb-5f68-ba12-5732daf2a8bd/scratchpad)

## Goal
Governed psychic pellets (Testing Staff `Ordinary`, barrier `FieldExtra`, `PsychicBonus`) stop being
`Projectile`s and live in one struct-of-arrays system ("swarm") that updates them in one pass per tick.
Today each pellet is a full Projectile with extraUpdates = 1: two full vanilla Projectile.Update calls per
tick (all GlobalProjectile hooks, immunity loops, Damage NPC loop, oldPos shift, netcode). Fights with
~200-600 pellets run at 43-50 fps, CPU-bound (update ~6.5 ms, ProjectilesPhase ~3.3 ms, draw ~10.5 ms).

## Scope of piece A
- **Single player only** (`Main.netMode == NetmodeID.SinglePlayer`) and only while
  `SariaMod.Diagnostics.PsychicPelletFastMode.Enabled` (DEBUG left-click, default ON). Multiplayer and
  DEBUG OFF keep the existing projectile path untouched (piece B = multiplayer later).
- Decided at spawn: a pellet spawned in swarm mode stays in the swarm until it ends, even if DEBUG is
  toggled; new pellets follow the current mode.
- **Saria's attack ("psychic", `psychicPhase != 0`) pellets are NOT part of this and must stay separate.**
  The user insisted on this. Do not route them into the swarm, do not change their code paths.
- Behaviour must match the projectile path (same look, sounds, damage, hooks, budgets) except where this
  brief names a deliberate change.

## Design
1. **Storage**: `Items/Strange/PsychicPelletSwarm*.cs` (partial static class or ModSystem; follow the mod's
   naming, e.g. `PsychicPelletSwarm.cs`, `.Update.cs`, `.Hits.cs`, `.Draw.cs`). Fixed arrays sized
   `PsychicFieldRules.StaffPelletCapacity + PsychicFieldRules.WorldPelletCapacity` (1105); slot + generation
   handles; free list; no per-tick allocation. Per record: position (top-left like Projectile.position) and
   size 20x20, velocity, timeLeft (in *updates*, starts 600 like today), the account data the projectile
   carries (owner, ticket, world, session, kind, fieldId, damage, canRecover, extraHit, extraRecalling,
   extraRecallFade, acknowledged), cached target, field-orbit radius + field slot (today ai[0], ai[1]),
   triangle timer, rotation, a 30-entry position history ring (replaces oldPos, 2 entries per tick), and
   one pooled `LocatorShimmerVisuals` per slot (same settings as the projectile: DrawRings/DrawCore off).
2. **Update once per tick** (from a ModSystem hook in the projectile phase, e.g. PostUpdateProjectiles;
   check ordering against `PsychicPelletAuthority.Update` and `LocatorPelletFastPath` grid rebuild),
   with **two movement substeps** so pellets move exactly as with extraUpdates = 1:
   - Do per-update maths twice (cheap): velocity blend / damping / startup spin / timers / position +=
     velocity / history push / recall approach rules (respect the `numUpdates == 0` once-per-tick blocks).
   - Do the expensive parts once per tick: target search (`ChaseTarget` rules and stagger), separation
     neighbour query (apply its nudge for both updates), NPC hit query.
   - Port `UpdateFieldExtra`, the ordinary flight path (LocatorPellet.cs), `TryRecallFieldExtra`,
     `OrbitFieldClockwise`/`FindClosestField`, staff screen bounce (`LocatorPellet.StaffScreen.cs`),
     end of life (timeLeft 0 -> same effects as the Kill hook: FinishExtra(false), tail clear).
   - Visual effects (triangles, lightning, shimmer via the pooled LocatorShimmerVisuals) and the launch,
     hit and recall sounds through the same budget functions (`AdmitSound`, `LocatorPelletVisualBudget`,
     `LocatorPelletSoundPlayback.Begin()`), so the shared caps stay shared with projectile pellets.
   - Separation: neighbours are other swarm pellets of the same owner AND the owner's real projectiles
     (today: any same-owner projectile). Keep the 32-neighbour fast-mode cap.
3. **Hits through a proxy Projectile** (keeps every hook: FairyProjectile, FairyGlobalNPC.OnHitByProjectile,
   other mods, crits, whip tags, knockback, damage variance, immunity, XP, buffs, sounds):
   - One hidden, never-registered LocatorPellet Projectile created with SetDefaults (not NewProjectile,
     not in Main.projectile; use a whoAmI that cannot alias a live slot, verify what is safe).
   - Each tick, prefilter with the swept box of the two substeps against NPCs (reuse the existing NPC
     grids / `MayReachNpc` / `TouchesNpc` ideas). Only for a real candidate: copy the record into the proxy
     (position at the first overlapping point, velocity, damage, owner, friendly, penetrate 1,
     localNPCHitCooldown 7, usesLocalNPCImmunity, cleared local immunity, account fields) and call the
     vanilla `proxy.Damage()`.
   - LocatorPellet gets a **proxy mode**: its hooks (`ModifyHitNPC`, `CanDamage`, Kill paths) report to the
     swarm record instead of killing / despawning the proxy. The hit marks the record (ExtraHit / spend)
     and ends it like today (penetrate 1).
   - Swept box is a deliberate change: a fast pellet can no longer skip a small enemy between its two
     update positions.
   - Wrap the hit pass in the existing `LocatorPelletDamage` timing category.
4. **Accounts / authority (SP)**: `PsychicPelletAuthority.SpawnLocally` (and the paths that bind/register,
   `Exact`, `IsRegistered`, `Finish`, `Retire`, `Update` liveness, `ReceivePelletRetirement`) learn about
   swarm handles. In SP the authority is local, so binding is direct. Use a handle that cannot be confused
   with a projectile slot/identity in `PsychicPelletAccounts.TryCommit`. Capacity checks must count swarm
   pellets the same way (WorldPelletCapacity 105, StaffPelletCapacity 1000, per-player extras).
5. **Drawing**: one local "carrier" projectile (SP only, never synced, spawned/kept while the swarm has
   records, its Center kept on screen so vanilla culling never drops it) whose PreDraw draws every visible
   swarm pellet through the existing `LocatorTrailRenderer.TryDrawFlightPellet` path, using a second hidden
   LocatorPellet draw proxy whose position/oldPos/scale/alpha/timeLeft/gfxOffY are copied from the record,
   with the record's own LocatorShimmerVisuals. Same NearView culling, same heads (atlas in fast mode), same
   lights. Deliberate change: swarm pellets draw together at the carrier's slot in the projectile order.
   Alternative acceptable if cleaner: a draw hook that runs inside Main.DrawProjectiles' batch.
6. **Counts and recorder**: `TargetSearchInterval`, `VisiblePellets`, tail detail budgets and
   `LocatorPerformanceTotals` must include swarm pellets. Add a profiler counter "Swarm pellets" at the end
   of `PerformanceCounter` (before Count) + name in `PerformanceProfiler.CounterNames` (append after the
   GPU counters). Keep incrementing the existing per-pellet counters (separation/target/field searches,
   head draws, spawn attempts).
7. **Cleanup**: world unload / mod unload clear the swarm; owner leaving / dying ends records like today.

## Invariants from the ledger (Omega Shenron) - never break
- Commit needs a unique slot + identity (here: unique swarm handle).
- WorldPelletCapacity 105; StaffPelletCapacity 1000.
- 4-per-tick sound cap (`AdmitSound`), shared across all pellets.
- Every pellet keeps its launch sound (subject to the cap, as today).
- Tickets/grants required: never spawn a governed pellet without an authority grant.
- Saria attack pellets stay a separate system.
- Rejected before (do not reintroduce): SIMD vertex writing (was slower), IL-patching GetAlpha,
  iterator rewrites, caching head trig.
- DEBUG button: left-click = A/B aggressive mode (PsychicPelletFastMode); right-click = packet inspector,
  never touch it.

## User preferences
Optimization is very important (no per-tick allocations, no LINQ, no boxing in hot loops). Follow the
existing naming schemes and file layout (`Items/Strange/` for pellet gameplay, `Effects/Saria/` for
draw-only helpers, `Performance/Calls/` for diagnostics). Do not remove or change unrelated features.
Match line endings of each edited file (many use CRLF; some mix). Comments explain *why* in plain words.
