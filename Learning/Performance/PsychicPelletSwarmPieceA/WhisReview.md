# Whis review: psychic pellet swarm, piece A (2026-10-31)

Reviewer: Whis (supervisor). I read the brief, Omega's ledger and all 26 checklist items, Vegeta's report and diff,
all 6 new files and the 11 edited files in full, and every original they rely on (LocatorPellet partials, FastPath,
ShimmerVisuals, VisualBudget, LightShapeVisuals, TrailRenderer FlightBatch, Accounts, Authority, PsychicPelletSources,
FairyProjectile, DerpyRod/Sentry globals, SapphireColdStatus, ProjectileOwnershipSafetySystem, profiler files).
I checked APIs against the staged `Tests/bin/Debug/net6.0/tModLoader.dll` with a small metadata script
(`scratchpad/whis_tools/flags.py`) and Omega's IL dumps. Nothing was written to the PC. No device_commit_files.

## Verdict

**Ready to build** (one small fix applied, below). I found no compile error. It has still never been compiled or
run, so `dotnet build SariaMod.csproj` and an in-game check come first.

## Fix made

| File:line | Change | Why |
|---|---|---|
| `Items/Strange/PsychicPelletSwarm.Hits.cs:89` and `:91` | Slab upper bound `npc.X + npc.Width - 1 - inset` became `npc.X + npc.Width - inset` (same for Y / Height). | Off by one pixel. `Projectile.Damage` truncates the pellet position and uses strict `Rectangle.Intersects`, so a contact exists for position in `[npc - 19, npc + npcSize)`. The old bound stopped one pixel early on the right and bottom sides, so a pellet whose update ended with a 1 px overlap on those sides missed a hit that the projectile path lands, and entry from the right or bottom was placed one pixel too deep. The low bound was already right. |
| `Items/Strange/PsychicPelletSwarm.Hits.cs:81-83` | Three comment lines stating the interval and why the inset exists. | Explains the bound in plain words. |

The file keeps CRLF on all 150 lines. Vegeta's version is saved at `scratchpad/whis_tools/PsychicPelletSwarm.Hits.cs.vegeta`.

## Compile check (priority A)

- **`Projectile.Damage()`**: public, non-virtual in the 1.4.3 dll. The mod already calls it in `Items/Strange/Psychic.cs:166` and hooks it with `On.Terraria.Projectile.Damage`. Settled.
- **Expression-bodied static constructor** (`static PsychicPelletSwarm() => ResetStorage();`): legal since C# 7. All static field initialisers of every partial part run before a static constructor body, so `separationHeads` (Update partial) exists when `ResetStorage` calls `ClearSeparationGrid`. Settled.
- **Pattern variables in the ternary** (`Finish`, `Exact`): `?:` binds looser than `&&`, so the whole `is LocatorPellet ... pellet && pellet...` chain is the false operand, and `pellet` is definitely assigned where read. Each method declares `pellet` once. Legal. Settled.
- Other APIs confirmed public in the dll: `SetDefaults`, `Kill`, `localNPCImmunity`, `numUpdates`, `originalDamage`, `usesLocalNPCImmunity`, `localNPCHitCooldown`, `Entity.direction`, `Entity.Hitbox`, `Main.Camera` (field) with `ScaledPosition`/`ScaledSize`, `Main.left/right/top/bottomWorld`, `ProjectileID.Sets.DrawScreenCheckFluff`, `ModSystem.PostUpdateProjectiles/OnWorldLoad/OnWorldUnload`, `ModType.Unload`, the ModProjectile hooks the carrier overrides.
- No member of the swarm collides with a ModSystem or ModType member name (checked against the dll).
- Partial classes agree (`public sealed partial class PsychicPelletSwarm`, same namespace in the Effects/Saria file). Private members used across partial files belong to the same class. No public member exposes an internal type. Every type used resolves through the file's using directives (the `Fairy()` extension is in namespace `SariaMod`, an enclosing namespace). `ref fastTargets[slot]`, `out grant.Account` (a class field) and the `ref float credit = ref (cond ? ref a : ref b)` form are all valid.
- No non-ASCII characters in the new code.

## Behaviour check (priority B), single player, DEBUG on

- **Spawn, accounts, caps.** `SpawnLocally` goes to `SpawnInSwarm` only when `UsesSwarm` is true (SP and FastMode). Accounts still decide the 105 and 1000 caps. Swarm commits use their own table (`swarmEntries`, slot `1000 + swarmSlot`). Handles are 2048 or more, so they never match a projectile identity (0..999) in `committedIdentities`. `MaximumFieldContributors` is unchanged. `RecordSpawn` keeps its meaning.
- **Liveness.** `Exact` calls `Holds` for swarm grants, so the 120-tick missing check leaves live records alone. Retire removes the record. A record that leaves the world is released silently and retired after 120 ticks, as today.
- **Recall credit.** `CanCredit` checks recalling, not hit, ticket and 160 px using the record's centre after the approach. Age, Spent, CanRecover and Pending stay in `Finish`. StoredPower is credited as before.
- **Hits through the stand-in.** It is created with `new Projectile()` and `SetDefaults` only, whoAmI 1000, and is never in `Main.projectile`. It never calls `OnSpawn` (stamp 0, so `RequestHit` and `Retire` do nothing). `ModifyHitNPC` returns before `Projectile.Kill()` only for stand-ins, so `Main.projectileIdentity` is never touched. Every field is reset before each `Damage()`: account, hit, recall, fade, acknowledgement, phase 0, damage, originalDamage, penetrate 1, cooldown 7, cleared immunity, knockBack 10, direction, friendly/hostile, TestingStaffDamageOverride. The order is Spend → buffs, sound, XP, gore → StrikeNPC → Finish(false) once (`extraFinished` per slot). Releases during the pass are deferred and generations change at release.
- **Vanilla damage paths I checked in IL.** `Damage` uses whoAmI only on the player-hurt, PvP and javelin paths. hitDirection is `direction`. For aiStyle 0, `AutomaticallyChangesDirection` returns true, so `velocity.X < 0 ? -1 : 1` matches. The minion damage rescale at the start of `Update` is overwritten by AI and PostAI before `Damage`, so `account.Damage` is the damage used, as today.
- **Two updates per tick.** Order per update: field-extra recall (`numUpdates == 0` block in update 1) or ordinary AI (visuals, triangles, lightning, startup, separation, launch sound at 600, target, recall, field orbit after targeting, homing), then the staff bounce, then the move (none while recalling), the hit test for that update, the history push, `timeLeft--`, and the end at 0. This matches the vanilla `Update` IL order (HandleMovement → Damage → oldPos shift → timeLeft). A hit in update 1 stops update 2. Only updates where the pellet is friendly after AI can hit (not in startup, not without a target, not while recalling). Targets are searched every update when there are 150 pellets or fewer, with the slot as the stagger.
- **Budgets.** Triangles and bolts go through `AdmitSwarm` (its own per-slot credit keyed by handle). The stand-in never reaches `Admit(Projectile)`. `VisiblePellets` adds swarm pellets, which drives the emission budget, `TailDetailDivisor` and `TailSampleBudget`. Every sound goes through `AdmitSound`, and the launch sound also uses `LocatorPelletSoundPlayback.Begin()`. Every swarm pellet requests its launch sound.
- **Drawing.** The carrier is not a LocatorPellet. It is harmless, owned by 255 (so it is never a same-owner separation neighbour), SP only, uses a fluff of 32000 and is moved to the screen centre each tick. Each record is culled exactly as vanilla culls a pellet (camera ± 480 fluff) and with NearView(160). The draw stand-in gets position, oldPos (from the ring), scale, alpha, timeLeft, rotation, friendly, hostile = false, gfxOffY = 0 and phase 0. Then the unchanged `TryDrawFlightPellet` draws it, falling back to the old pellet draw.
- **Cleanup.** World load, world unload and mod unload clear the storage, separation grid, swarm emitters and touch stamps, and Clear the pooled visuals. When the owner dies, the authority retires all of the owner's grants in PreUpdateProjectiles (`IsCurrent` needs a living player) and removes the records, as it deactivates projectiles today. A record that still updates kills itself on the dead-owner check.

## Isolation (priority C)

- **Multiplayer** never takes the swarm (`UsesSwarm` needs SP). All the new branches are inert there: `SwarmHandle` stays 0, `Count` is 0, `CountVisible` loops 0 slots, `SwarmStandIn` is false, and swarm entries never match in `RemoveAt`. The `Finish` change only reorders pure `&&` terms.
- **DEBUG off** takes the old projectile path. A record keeps its mode after a toggle. DEBUG right-click code is untouched.
- **Saria's attack pellets** are not touched. `IsPsychicPellet → HitPsychic` is byte-for-byte the same, and `PsychicPelletGroup`, the orbit visuals, `LocatorShimmerVisuals.Update`, `Admit`, `SpawnPelletTriangle/Lightning` and `TryDrawFlightPellet` keep their signatures and behaviour. Attack pellets only share the counts (VisiblePellets, sound cap), as intended.

## Performance (priority D)

No per-tick allocations found. The only allocations are one-time: one LocatorShimmerVisuals per slot on first use, two stand-ins, and the carrier's entity source when it spawns. There is no LINQ, boxing or closure in the hot loops. The HashSet keys are ValueTuples (IEquatable, no boxing). Dictionaries are cleared, never reallocated. Fixed arrays throughout. No rejected pattern came back (no SIMD vertex writes added, no GetAlpha IL, no iterator or Span rewrites, no head trig caches, no field/target fusion; shape dust is still created and then retired when refused).

## Omega checklist (26 items)

Items 1-25 pass. Item 26 is met by Vegeta's report and the list below, not by the brief itself. Notes:
- Item 7: there is one outer `LocatorPelletDamage` scope, and the existing detour nests inside it (deduplicated by depth). The prefilter has no margin, so it is tighter than `TouchesNpc`.
- Items 16 and 18: new method names (`AdmitSwarm`, `SpawnSwarmPellet*`, `UpdateSwarm`) are used in place of overloads, because tests look these methods up by name. Acceptable.
- Item 17: the carrier is kept out of separation by its owner (255) instead of by type. The effect is the same.

## Remaining risks I could not settle

1. **Never compiled or run.** Build first. Then test in game: a staff 999 volley, a barrier fight, a recall with psychic-source barrier pellets (StoredPower goes up), death mid-volley, leave and re-enter the world, and toggling DEBUG during a volley.
2. **Other mods' hit hooks** see the stand-in: identity 0, whoAmI 1000, not in `Main.projectile`. Their per-instance global state also persists from one swarm hit to the next on the same stand-in. The mod's own globals are safe (checked). Other mods were not checked.
3. **Unstaged mod files.** Gohan's DLL scan covers pellet readers, but generic `OnHitNPCWithProj`-style hooks in files nobody staged were not read.
4. **Float precision far east.** Past x = 131072 px (only in large worlds), the 0.01 inset is under one float step. A contact point can rarely round just outside the NPC. The pellet then hits on its next update (one update late), never wrongly.
5. **Full projectile pool.** If all 1000 slots are taken, the carrier cannot spawn, and swarm pellets keep flying and hitting but are not drawn until a slot frees.
6. **Profiler panel.** "Swarm pellets" reaches CSV and JSON, but not the in-game panel (its list is hand-written).
7. **Tests.** Gohan's section G harnesses that count `Main.projectile` pellets will see none with DEBUG on in SP. They are not part of the mod build.

## Files to commit (lead only)

Edited. I re-listed the device folders: every mtimeMs and size matches the staged originals and Vegeta's report.

| File | Device mtimeMs | Endings |
|---|---|---|
| Items/Strange/LocatorPellet.cs | 1793389174941 | CRLF |
| Items/Strange/LocatorPelletFastPath.cs | 1793389175376 | LF |
| Items/Strange/LocatorPelletVisualBudget.cs | 1792905649657 | LF |
| Items/Strange/LocatorLightShapeVisuals.cs | 1792905549607 | CRLF |
| Items/Strange/LocatorShimmerVisuals.cs | 1793383368207 | CRLF |
| Items/Strange/PsychicPelletAccounts.cs | 1793368879419 | LF |
| Netcode/PsychicPelletAuthority.cs | 1793383369109 | LF |
| Performance/Calls/LocatorVisualDiagnostics.cs | 1793303812051 | LF |
| Performance/PerformanceTypes.cs | 1793458577085 | CRLF |
| Performance/PerformanceProfiler.cs | 1793458577586 | CRLF |
| Performance/Calls/PsychicPelletFastMode.cs | 1793470591158 | CRLF |

New files (CRLF, no BOM; none of them exist on the device yet):
- Items/Strange/PsychicPelletSwarm.cs
- Items/Strange/PsychicPelletSwarm.Update.cs
- Items/Strange/PsychicPelletSwarm.Hits.cs (includes my fix)
- Items/Strange/LocatorPellet.Swarm.cs
- Items/Strange/PsychicPelletSwarmCarrier.cs (texture `Items/Strange/LocatorPellet.png` exists on the device)
- Effects/Saria/PsychicPelletSwarm.Draw.cs

Source paths: `/mnt/user-data/outputs/SariaMod/<path>`. Endings and BOMs match the originals, and my diff of the 11 edited
files has the same 324 changed lines as Vegeta's diff.

## Behaviour changes the user should know about

All of these apply only in single player with DEBUG on, to Testing Staff, barrier and psychic bonus pellets spawned
while it is on.
1. These pellets are no longer projectiles. They live in one swarm system and stay in it until they end, even if DEBUG is turned off.
2. Hits are tested along each update's whole path. A fast pellet no longer skips a small enemy, so slightly more pellets land hits (XP per hit is unchanged). The hit sound and gore come from the first contact point.
3. All swarm pellets draw together at one projectile's place in the draw order (the carrier), not each at its own slot.
4. The random-number order changes: swarm pellets update after all projectiles.
5. Projectile hooks that run every update or every draw (AI, PostAI, PreDraw), from this mod and from other mods, no longer run on these pellets. Hit hooks still run.
6. Pellets of the old type (spawned with DEBUG off) are not pushed by swarm pellets, although swarm pellets are pushed by them.
7. Separation is found once per tick and applied in both updates. The off-screen effect test is also done once per tick.
8. A pellet spawned during the projectile update (barrier hits) moves in the same tick. It still plays its launch sound and looks for a target at once.
9. Pellets no longer add to `numMinions` each tick, so the minion positions of other minions do not shift.
10. The pellet's account is released just after the enemy is struck, instead of just before (same hit).
11. A full 999 staff volley really spawns 999 pellets now, because the projectile pool no longer limits it. One projectile slot is used by the carrier.
12. Profiler: Active and Other projectiles drop while swarm pellets exist (Other gains 1 for the carrier). There is a new "Swarm pellets" gauge. "Psychic pellet update" now times the whole swarm pass, hits included. Per-type draw cost goes to the carrier type.
