# Pellet readers: everything that assumes a psychic Locator pellet is a Projectile

Author: Gohan (read-only survey). Nothing was written to the user's PC.

## Method and freshness

- Assembly: `obj/Debug/net6.0/SariaMod.dll`, mtime 1793401130200 ms = **2026-10-30 22:58:50 UTC**, plus `SariaMod.pdb` (portable PDB) for file:line.
- pypi was blocked (proxy 403), so dnfile was unavailable. I wrote a small ECMA-335 metadata, IL and portable-PDB parser
  (`/tmp/claude-0/-home-claude/4a434416-85cb-5f68-ba12-5732daf2a8bd/scratchpad/tools/meta.py`, `scan.py`). It found:
  - 417 method bodies whose IL tokens (call/callvirt/newobj/ldfld/stfld/isinst/castclass/ldtoken, MethodSpec instantiations, TypeSpecs, local signatures) mention `LocatorPellet*`, `LocatorTrailRenderer`, or `PsychicPellet*`. Raw output: `hits.json`.
  - 357 methods that read `Main.projectile`. I screened these by hand for pellet-agnostic scans that pellets still affect. Raw output: `mainproj.json`.
- Source files modified after the DLL: `MusicChanges/SariaMusicBoxVolumeSystem.cs`, `UI/SariaSentryUIPanel.cs`, `Items/Ruby/RovaBeam.MeteorShower.cs`, `Items/Ruby/RovaBeamEndpoint.cs`, `Tests/RovaBeamEmberTests.cs`, `Tests/RovaMeteorShowerTests.cs`, `Tests/SariaMusicBoxVolumeRuntimeTests.cs`. I staged and grepped the 4 non-test files: none mention pellets. The 3 newer test files are not pellet tests. Caveat: the recursive listings of Performance/ and of the repo root were truncated at 2000 entries. I listed Performance/, Performance/Calls/ and Performance/UI/ separately; none had newer .cs files. Performance/Commands, LiveCapture and Temporary were not listed.
- Tests/*.cs is not in the DLL. I staged 70 test files whose names match pellet, psychic, staff, profiler or barrier and grepped them. The other ~180 test files (Heat, Ice, Rova, WaterSummon, DerpyRod and similar) were not read.
- Line numbers come from the PDB sequence points and were spot-checked against the staged sources.

Terms: **gov** = governed pellets with a ticket (`IsGoverned`). These are the staff (`Ordinary`), barrier (`FieldExtra`) and `PsychicBonus` pellets, and they move to the swarm first. **atk** = Saria's attack pellets (`IsPsychicPellet`, not governed), which move later.
Machines: **own** = the owner client, **srv** = the server or single player, **all** = every machine that runs projectile AI (including the server), **cli** = every client that draws.

---

## A. Heavy work (lifecycle, netcode, hits): the swarm must reimplement these

| file:line | method | what it does with pellets | machine | the swarm must provide |
|---|---|---|---|---|
| Netcode/PsychicPelletAuthority.cs:192-211 | SpawnLocally | `HasFreeProjectileSlot` check, `Projectile.NewProjectile(ProjectileType<LocatorPellet>)`, verifies `Main.projectile[index] is LocatorPellet` with the ticket | own (srv in SP) | `Swarm.Spawn(grant) -> bool` with its own capacity check |
| PsychicPelletAuthority.cs:214-223 | InitializeLocal (called from `LocatorPellet.OnSpawn`, Network.cs:17) | installs the account, then sends a bind packet keyed by `projectile.identity` | own | spawn hook. Bind by ticket or swarm slot, not projectile identity |
| PsychicPelletAuthority.cs:225-235 | Bind | scans `Main.projectile` for an identity collision; `identities[(owner, identity)]` | srv | identity-free binding (ticket only) |
| PsychicPelletAuthority.cs:237-263 | Register / ReceivePellet | `grant.Projectile = p`, `TryCommit(slot = whoAmI, identity)`, validates `p.position`/`p.velocity` | srv | commit on (ticket, swarm slot). Server-side position source, or drop this check |
| PsychicPelletAuthority.cs:272-299 | Finish / Exact / IsRegistered / IsAllowedPellet | `grant.Projectile?.ModProjectile is LocatorPellet {ExtraRecalling, ExtraHit}`, `ReferenceEquals(Main.projectile[whoAmI])`, distance from the pellet's Center to the player | srv | per-ticket state lookup: alive, recalling, hit, center |
| PsychicPelletAuthority.cs:301-311 | Flush | `NetMessage.SendData(SyncProjectile, owner, whoAmI)` as the acknowledgement | srv | an ack packet in place of SyncProjectile |
| PsychicPelletAuthority.cs:313-324 | Retire | `grant.Projectile.active = false` | srv | `Swarm.Kill(ticket)` |
| PsychicPelletAuthority.cs:334-351 | Update | `Exact()` each tick; retires after 120 ticks missing | srv | an "is alive" query per ticket. For swarm pellets the server holds no projectile at all, so liveness must come from owner reports or a lifetime |
| PsychicPelletAuthority.cs:353-371 | BlockNativePacket (HijackGetData) | filters SyncProjectile and KillProjectile of `ProjectileType<LocatorPellet>` | srv | not needed for swarm pellets. Keep it while A/B mode is off |
| Netcode/PsychicFieldAuthority.cs:345-354 | PsychicFieldNetworkSystem.HijackSendData | blocks SyncProjectile for `is LocatorPellet` that is not allowed | srv | unaffected for swarm pellets. Keep for the projectile path |
| Netcode/PsychicFieldNetworking.Pellets.cs:89-104 | SpendPellet / FinishPellet | reads `PelletTicket/World/Session`. FinishPellet(recover) also sends `SyncProjectile(whoAmI)` | own | the same calls taking a swarm record. Replace the SyncProjectile with the final position in the finish packet |
| Pellets.cs:113-127 | ReceivePelletRetirement | scans `Main.projectile` for `is LocatorPellet` with the ticket and deactivates it | all clients | `Swarm.KillByTicket(owner, world, session, ticket)` |
| Pellets.cs:129-148 | ReceivePelletGrant | calls `SpawnLocally` | own | the same as SpawnLocally |
| Netcode/LocatorPellet.Network.cs:29-63 (+ Psychic.cs:250-280 Send/ReceiveExtraAI) | WriteAccount / ReadAccount | the account, ExtraHit/Recalling/fade ride on SyncProjectile extra AI to every client | all | a swarm sync packet (spawn: pos, vel, ticket, kind. Events: hit, recall, finish), or simulate the pellets deterministically on remote clients |
| Items/Strange/LocatorPellet.FieldExtras.cs:27-86 | UpdateFieldExtra / TryRecallFieldExtra / FinishExtra / MarkExtraHit | server self-kill if unregistered; kills if the owner is dead; 600-tick ack timeout; sets damage and `TestingStaffDamageOverride`; recall flight to the player using `PsychicPelletGroup.Approach`; recall sound and flash | all (finish on own) | port to struct update. Needs owner, ack flag, recall fade, `Approach` |
| LocatorPellet.cs:67-107 | ModifyHitNPC | `MarkExtraHit`, buffImmune clears plus Slow/SariaCurse2 buffs, hit sound (AdmitSound), `AwardSariaXp(1)`, LocatorShard gore, knockback/4, Kill | own (vanilla client-authoritative hit) | **a full swarm hit routine**: NPC overlap, localNPCHitCooldown 7, penetrate 1, summon damage and crit (`MinionShot` tag bonuses), `StrikeNPC` + `SendData(StrikeNPC)` |
| LocatorPellet.Psychic.cs:41-55 | CanDamage | gates native damage on `MayReachNpc` / `TouchesNpc` (FastMode) | all | folded into the swarm hit routine |
| FairyProjectile.cs:36-39 | CanHitNPC | `is LocatorPellet` returns null, which bypasses the frozen-corpse block | own | the swarm hit routine must apply the same corpse rule |
| FairyProjectile.cs:338-347 | ModifyHitNPC / OnHitNPC | `SapphireColdStatus.ApplyFromProjectileHit`; `RequestHit` (governed pellets are ineligible, so a no-op) | own | call the cold-status equivalent if it matters for pellets (it is Sapphire-only). RequestHit: unaffected |
| NPCs/FairyGlobalNPC.cs:1172 | OnHitByProjectile | frozen-NPC handling for any projectile hit | own | the swarm hit must invoke the same frozen-hit logic (shared helper taking owner and damage) |
| FairyProjectile.cs:126-133 | SupportsTestingStaffDamage | `ProjectileType<LocatorPellet>` gets the staff damage override | own | swarm damage reads `account.Damage` directly |
| Effects/Saria/LocatorPelletCollision*.cs, LocatorPelletDefaults.cs, LocatorPelletVanillaAI.cs | IL patches on `Projectile.Colliding/SetDefaults/VanillaAI/Damage` | speed up the projectile path | all | unaffected (moot for swarm pellets). Keep them for the A/B off path |

## B. Medium work (simulation helpers, sounds, budgets)

| file:line | method | what | machine | must provide |
|---|---|---|---|---|
| LocatorPellet.cs:108-238 | AI | separation, startup spin, launch sound, `ChaseTarget`, recall, field orbit (`FindClosestField`, `ai[0]/ai[1]` = field slot+1) | all | the whole AI ported to struct fields (timeLeft, rotation, cached target, orbit radius and field) |
| LocatorPellet.cs:169-195 + LocatorPelletFastPath.cs:84-160 | TrySeparate / EnsureGrid | a grid of **every** active projectile; neighbours are any same-owner projectile, capped at 32 (FastMode) | all | the swarm's own neighbour grid. Decide whether swarm pellets still push off the owner's real projectiles (today they do) |
| LocatorPelletFastPath.cs:256-275, 303-312 | EnsureChaseList / TargetSearchInterval | counts `is LocatorPellet` in `Main.projectile` to throttle target search (150/400) | all | **a count**: `activePellets = projectile pellets + Swarm.Count` |
| LocatorPelletFastPath.cs:446-458 | HasFreeProjectileSlot | pool check before spawning | own | the swarm capacity check |
| LocatorPelletFastPath.cs:57-65 | AdmitSound | 4 per tick per kind (launch, hit, recall); shared static | all (no audio on the dedicated server) | unaffected if swarm code calls the same function, so the cap stays shared |
| Effects/Saria/LocatorPelletSoundPlayback.cs (Begin at LocatorPellet.cs:202, Psychic.cs:119) | PlaybackScope | IL patch on the SoundEngine active-sound scan during the launch sound | cli | unaffected. Wrap swarm launch sounds in `Begin()` too |
| LocatorPellet.StaffScreen.cs:17-47 | PostAI / KeepStaffPelletOnScreen | reads `TestingStaffPelletOptions.KeepOnScreen`; reflects the velocity of governed `Ordinary` pellets at the owner's zoomed screen edge; sets netUpdate | own | a per-record post-update hook with position, velocity, width (20) and kind. Resync on bounce, or rely on deterministic sim. Toggle UI: `Items/Strange/TestingStaffUIPanel.Pellets.cs:13-22` (does not reference pellets, unaffected) |
| Items/Strange/LocatorPelletVisualBudget.cs:24-82 | VisiblePellets / Refresh / Admit | counts `is LocatorPellet` on screen once per tick; `Admit(Projectile)` keyed by whoAmI/identity/owner | cli (0 on the dedicated server) | **an enumerator of positions** (add swarm positions inside the view to `visiblePellets`) and an `Admit` overload keyed by swarm slot and generation |
| LocatorPelletFastPath.cs:419-436 | TailSampleBudget / TailDetailDivisor | `is LocatorPellet` + VisiblePellets | cli | a count via VisiblePellets. Overloads that take no Projectile |
| Items/Strange/LocatorLightShapeVisuals.cs:16-29 | SpawnPelletTriangle / SpawnPelletLightning | `VisualBudget.Admit(projectile, ...)` | cli | overloads taking a swarm key |
| Items/Strange/LocatorShimmerVisuals.cs:36-49, 168-195 | Update / UpdateOriginalEffects | `is LocatorPellet` for culling and for choosing the budgeted shape spawns; per-pellet instance state | cli | per-record visual state (or a lighter swarm variant). The `is LocatorPellet` test becomes a flag |

## C. Draw path (medium to heavy, client-only)

| file:line | method | what | must provide |
|---|---|---|---|
| LocatorPellet.cs:274-283 | PreDraw | NearView cull, `TryDrawFlightPellet(this, tailVisuals)` | a swarm draw pass in a projectile draw layer (e.g. after DrawProjectiles) with the same SpriteBatch state so the flight batch still merges |
| Items/Strange/LocatorTrailRenderer.FlightBatch.cs:81-140 (+ `SampleFlightTrail`, `WriteTrailVertices`, LocatorTrailRenderer.cs:52-120, 205-216) | TryDrawFlightPellet etc. | reads `Projectile.oldPos`, position, scale, alpha, `GetAlpha` hook, `LocatorPellet.DrawFlightHead()` | a position-history ring buffer per record, and a Projectile-free entry point (positions, count, alpha) |
| LocatorPellet.FastPath.cs:15-80 | DrawAtlasHead | `LocatorPelletHeadAtlas` pieces using Projectile.Center/scale/timeLeft/gfxOffY | inputs: center, scale, rotation, age. The atlas itself (LocatorPelletHeadAtlas.cs) is static and unaffected |
| LocatorPellet.cs:333-338 | DrawHexagonHeadWithSparks | `PsychicPelletFastMode.Enabled` selects the atlas | the same switch |

## D. Profiler and recorder (light: counts only)

| file:line | method | what | machine | must provide |
|---|---|---|---|---|
| Performance/Calls/LocatorVisualDiagnostics.cs:127-141 | LocatorPerformanceTotals.Observe | `case LocatorPellet`: `pellets++`, orbit vs flight via `HasOrbitVisual`; `case PsychicPelletGroup` | cli (profiler on) | **a count** split into flight and orbit (add `Swarm.Count` in `Publish`/`State`) |
| LocatorVisualDiagnostics.cs:88-95 | CaptureState | `foreach Main.projectile` → Observe | cli | the same count |
| LocatorVisualDiagnostics.cs:121-124, 195 | State / Publish | `PerformanceCounter.LocatorVisiblePellets` = VisiblePellets | cli | via VisiblePellets |
| Performance/PerformanceProfilerSystem.cs:207-230, 291-296 | SampleEntityAndStateCounters | `ActiveProjectiles` and `OtherProjectiles` (PsychicReserveDiagnostics.cs:12-23) silently include pellets | cli | when A/B mode is on these counters drop. Add a `SwarmPellets` counter so recordings stay comparable |
| Performance/Calls/PerformanceFrameHooks.cs:191-199 | MeasureProjectileDraw | per-entity draw cost by projectile type (via DrawProj) | cli | swarm draw cost goes to a new category or entity bucket, otherwise it disappears from per-type costs |
| Performance/PerformanceProfiler.cs:953-955 | RecordFrameSample | **DEBUG recording marker**: `PsychicDebug = PsychicPelletFastMode.Enabled`, counter `PsychicDebugMode` (PerformanceTypes.cs:356-357) | cli | unaffected. Its meaning changes to "swarm on". Update the comment in PsychicPelletFastMode.cs |
| PerformanceProfiler.cs:1348-1362 | BuildHitchJson | pelletSoundPlayback / VanillaAI / Collision / Defaults states, `debugAtWrite` | cli | unaffected. Consider adding swarm counts to the JSON |
| Performance/Calls/LocatorPelletCombatDiagnostics.cs:10-16, 18-22 | MeasureDamage (On Projectile.Damage, `is LocatorPellet`) / RecordSpawn | timing category `LocatorPelletDamage`; `FieldPelletSpawnAttempts/SentinelSpawns` | all / own | call `Measure(LocatorPelletDamage)` around the swarm hit pass; call `RecordSpawn` from the swarm spawn |
| Performance/UI/PerformanceProfilerUiAdapter.cs:28-29, 53-58, 81-85, 104-114 | counter lists | display only | cli | unaffected |
| LocatorPellet.cs:172, 214, 245, 336 | Count(Separation/Target/FieldSearches, HeadDraws) | per-pellet counters | all/cli | the swarm loop must keep incrementing them |
| Performance/UI/NetworkProfilerUIPanel.cs:65-71 | DrawDebugToggleButton | the A/B switch UI | cli | unaffected |

## E. Unaffected: FastMode-only readers and palette readers

- Effects/Saria/PsychicFieldDrawSystem.cs:291 DrawField and Tiles/TileGlow/IceTileLighting.cs:107 SlicedBlock read only `PsychicPelletFastMode.Enabled`, for barrier thinning and tile drawing.
- Effects/Saria/PsychicFieldReserveVisuals.Draw.cs:174, 204, PsychicSpriteBatch.cs:268-315 and PsychicSpriteBatch.Profiles.cs:31, 81 use only the `LocatorTrailRenderer` band palette.
- PsychicFieldReserveVisuals.cs:164 reads `StoredPower` and never reads pellets.
- Items/Strange/SariaFireWarmth.cs:42 excludes pellets, so it stays correct either way.
- Netcode/FlashBarrierReflectionNetworking.cs:55 and FairyProjectile.cs:318 (reflection, then `PsychicPelletSources.Reassign`) apply to hostile projectiles only.
- TestingStaffUISystem.cs:140 (free slots) runs only for non-pellet types because pellets return early.
- Items/Strange/LocatorHitVisualBudget.cs:45-56 tracks hit-visual projectiles, not pellets.
- Items/Strange/TestingStaff.cs:175-178 and TestingStaffUISystem.cs:22, 294, 307 choose the pellet type, then call `RequestStaff`. These are unaffected (the authority handles it).
- PsychicField.cs:230 `SpawnPelletsForProjectileHit` → `RequestHit`: governed pellets are ineligible (`PsychicPelletSources.Eligible`, PsychicPelletSources.cs:73-78).

## F. Saria's attack pellets: unaffected in phase 1, only for Saria attack pellets

- Items/Strange/PsychicPelletGroup.cs (29 methods) spawns pellets with `NewProjectile(ProjectileType<LocatorPellet>)` at :139 and :183, and `GetMember` scans `Main.projectile` at :203-212. `Approach` is also used by FieldExtras.
- Items/Strange/LocatorPellet.Psychic.cs (19 methods) contains FindAssignedGroup (:103-111), which scans Main.projectile.
- LocatorPellet.Orbit.cs (23 methods).
- Effects/Saria/PsychicPelletOrbitVisuals.cs:25-120 holds a `LocatorPellet[]` registry and draws the orbit and the head. It is driven from Saria.AI.cs:1961 and Saria.Draw.cs:257, 464.
- Items/Strange/Saria.PsychicAttack.cs:20-68, 104, 130-133 (FindPsychicGroup, CanBegin/BeginPsychicAttack, GetOrCreatePsychicGroup).
- Items/Strange/Psychic.cs:173, 205-206 (AddBatch).
- Netcode/SariaCursorNetworking.cs:284 (`is PsychicPelletGroup`).
- Netcode/PsychicPelletSources.cs:22-35, 165-205 (`OriginalPsychicPellet` only when not governed). Hit validation for field hits.
- LocatorTrailRenderer.cs:205-216 LimitPelletTail (`IsPsychicPellet`).

When attack pellets move in a later phase, everything in this section becomes heavy work: group membership by slot, orbit registry, waiting tail limits, and server source validation.

## G. Tests/*.cs (not built into the mod)

Tests that need fixture rework because they spawn `ProjectileType<LocatorPellet>` or read `Main.projectile`/`is LocatorPellet`:
- LocatorPelletScalingTests (17 LocatorPellet, 8 Main.projectile)
- LocatorPelletDensityTests (11 Main.projectile; calls `VisualBudget.Admit(Projectile, bool)` by reflection)
- LocatorPelletAllocationTests
- LocatorPelletSpawnTests
- LocatorPelletCombatTests
- LocatorVanillaDispatchTests
- LocatorPerformanceRuntimeTests (counters, PsychicPelletGroup)
- LocatorShimmerRuntimeTests
- LocatorAlphaCompatibilityTests
- PsychicReserveRuntimeTests:165-172 (compiles `TryDrawFlightPellet(LocatorPellet, tailVisuals)` by reflection)
- TestingStaffCountRuntimeTests:146-157 (asserts 999 `Main.projectile` entries of the pellet type)
- PsychicPelletRuntimeTests (PsychicPelletSourceGlobal)
- SariaFlashBarrierRuntimeTests:17

Saria-attack tests are unaffected in phase 1: PsychicAttackRuntimeTests (51 Main.projectile, 33 PsychicPelletGroup), PsychicPelletOrbitGpuTests, PsychicSpriteGpuTests.

Account-only tests stay valid: PsychicFieldRulesTests (PsychicPelletAccounts and kinds).

Renderer-only tests (LocatorTrailRenderer/HeadReference) break only if signatures change: LocatorFlightBatchTests, LocatorPelletHeadReference, LocatorTrailPerformanceTests, LocatorVisualGpuTests, LocatorGuidedDustTests, LocatorPelletSoundTests.
