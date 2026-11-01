# Omega Shenron ledger: psychic pellets and barriers, plus review of "swarm piece A" (2026-10-31)

Author: Omega Shenron (repeat manager, read-only). I wrote no code and did not touch the user's PC.
I read only staged copies and scratchpad files.

Sources read in full:
- `Learning/Performance/PsychicPelletPerformance.txt` (the outputs copy, 1501 lines; it has 23 more lines than the uploads copy)
- `PsychicBarrierGpuOptimization20261031.txt`, `PsychicBarrierRebuildOptimization20261029.txt`, `FlashBarrierOptimization.txt`
- `PsychicStartupTails.txt`, `PsychicPerformanceMeteorWarning.txt`, `PsychicImpactOptimization20261029.txt`
- `PsychicFieldStress/Motion/Underground` notes, `FrameAttribution.md`, scratchpad `pelletnote.txt`
- `krillin_pellet_inventory.md`, `gohan_pellet_readers.md`

Source checks: the staged sources (copied 2026-10-31 13:18) and the staged
`Tests/bin/Debug/net6.0/tModLoader.dll`. I disassembled `Projectile.Damage`, `Projectile.Kill` and
`Projectile.Update` with `scratchpad/an/ildump.py`. The IL dumps are in `scratchpad/omega_il/`.

Severity tags used in part 2: **[H]** blocks correctness or brings back a measured cost; **[M]** a behaviour or
performance risk that must be handled or named; **[L]** worth checking.

---

## 1. Ledger

### 1.1 Invariants (never break)

| # | Invariant | Origin |
|---|---|---|
| I1 | A commit needs a unique slot and a unique identity (`TryCommit`: one account per slot, one per (owner, session, identity)). | Accounts rule, kept by the 10-30 dictionary rewrite |
| I2 | `WorldPelletCapacity` 105 counts NaturalCount only (FieldExtra + PsychicBonus). `StaffPelletCapacity` 1000 counts Ordinary and test-barrier extras. Staff pellets never use or block the natural allowance. `ExtraCapacity` = 6 + owned fields (hard limit 9). | 10-29 |
| I3 | Sound cap: at most 4 per tick per kind (Launch, Hit, Recall), shared by every pellet on the machine (`AdmitSound`). | 10-29 fast mode, permanent since 10-30 |
| I4 | Every pellet keeps its launch sound request, subject to the cap. | user |
| I5 | Tickets and grants are required. Never spawn a governed pellet as a raw client spawn without an authority grant. | 10-28, 10-29 |
| I6 | Saria attack pellets (`psychicPhase != 0`) stay a separate system. Do not route them in and do not change their code paths. | user insisted |
| I7 | DEBUG left-click = A/B aggressive mode (`PsychicPelletFastMode`). Right-click = packet inspector: never touch it. | 10-29, 10-30 |
| I8 | No eviction: never take an occupied projectile slot. The 1000-slot native pool is the real ceiling for projectile pellets. | 10-24, 10-29 |
| I9 | Profiler timing categories and counters are appended only; old indexes never move. Each label must match its enum slot (there is a registry length check). | 10-24 (a naming bug shifted every label by one) |
| I10 | Pellet gameplay goes in `Items/Strange/`, draw helpers in `Effects/Saria/`, diagnostics in `Performance/Calls/`. Match each file's line endings (CRLF or mixed). Do not remove unrelated features. Helpers are read-only and the lead commits. | user, process |
| I11 | Evidence rules: never add inclusive timing medians together, never treat a fixture timing as live FPS, and keep real user captures while an issue is open. | repeated in every pass |
| I12 | Before 10-29 every change kept the movement/sound/network/random fingerprint `17DF81E0…1652` exact. On 10-29 the user relaxed this for switch-gated changes: performance first, then visuals and gameplay. **A deviation is allowed only if it is named and toggleable.** | 10-29 |

### 1.2 Accepted and retained (permanent unless marked DEBUG)

| Date | Idea | Measured result | Notes |
|---|---|---|---|
| 10-16 | FlashBarrier: preload Barrier.mp3 and its loop; cache shimmer geometry; shield scan only for eligible threats | ready AI 0.42→0.18 µs; reflection path 1.02→0.02 µs | Fixed a 131 ms first-play hitch |
| 10-19 | Trail alpha through `ProjectileLoader.GetAlpha`, then the default arithmetic for mod types; one cached curve for both orbit depth passes; verified entity refs in place of scans | long trail 0.69→0.10 ms | Pixel-identical |
| 10-20 | Orbit tails in one submission per depth pass; 16-entry profile cache; head line reuse | −15 to −27% | Pixel-identical |
| 10-24 | One dust slot per bolt or triangle (`LocatorLightShapeDust`); combined flight tails and heads; less repeated separation, field and target maths | AI+dust at 500 pellets 8.7→3.9 ms (fixture) | Native RNG order kept |
| 10-24 | All emitters moved to one-slot carriers (LocatorSmall, guided triangles) | parity only | |
| 10-24 | Profiler: 18 categories and 17 counters | n/a | Fixed the label-shift bug |
| 10-24 | `LocatorAlphaCompatibility` (AlchemistNPCLite GetAlpha checks eligibility before its 255-player scan) | 29.5→5.4 ms draw fixture (−82%) | Pinned module and IL fingerprint |
| 10-24 | 999 staff cap; flight batch uses the full unsigned 16-bit index range; head stroke Begin-epoch reuse | −4.7 to −6.3% | |
| 10-25 | Visual emission budget: full rate up to 100 visible pellets, then 100/visible per emitter (hashed phases, per-slot credit) | particle draw −60%, pellet visuals −12 to −14% | User approved |
| 10-25 | `LocatorPelletSoundPlayback`: custom SoundPlayer slot iterator inside the launch scope | −23 to −25% launch audio CPU | |
| 10-25 | `FindClosestField` checks type before active; separation rejects by distance before reading active/owner | field −42 to −44% | Selection still runs after targeting |
| 10-25 | `SariaFireWarmth` allocation fix; lazy shimmer ring handles; separation sums into a local; `LocatorPelletVanillaAI` aiStyle-0 prefix | 47,952 B/update → 0; −7 to −9% dense AI | |
| 10-25 | `LocatorPelletCollision`: empty loader loops skipped; fast `Projectile.Colliding` dispatch; `FairyProjectile.CanHitNPC` returns null early for pellets | Damage −27 to −33% (fixture) | |
| 10-25 | `LocatorPelletDefaults`: SetDefaults skips 865 vanilla type comparisons | spawn path −29 to −51% | |
| 10-25 | `BuildTrailCore` builds X/Y directly (no Vector2 temporaries) | −5.6 to −14% | |
| 10-27/28 | Barrier field: indexed sprite submission, off-screen quad reject, specialised unblurred shader for masks 0/3/4, sticky shader batching | render −47 to −51% (fixture) | |
| 10-29 | Hit visuals capped at 3 per 192 px; continuous dust contours | impact draw 4.06→0.04 ms clustered | |
| 10-29 | Underground: covered dark tiles use 4 slice pieces instead of 9; pink surface cached at 30 Hz off rebuild frames; tile material caches and merges | p95 26.6→20.3 ms live (12 fields) | Made permanent |
| 10-29 eve | Fast mode, permanent since 10-30: view culling, alpha hook check once per tail, 20 px separation grid, per-tick field list, coarse CanDamage gate, sound cap, full-pool skip, per-tick chaseable NPC list | live ~996 pellets with 150-200 NPCs: 42.3→22 ms | Damage 15→0.1-0.5 ms |
| 10-30 | Target reuse (interval 1 up to 150 pellets, 2 up to 400, else 4, staggered); tail detail divisor; direct flight tail writes; free-slot hint; accounts dictionary + free stack + commit tables (permanent) | ON 17.0 vs OFF 22.4 ms (999 pellets) | Up to 150 pellets, targeting is unchanged by design |
| 10-30 | Testing Staff barriers use the staff allowance; "Keep on screen" bounce | gameplay | User request |
| 10-30 DEBUG | Tail sample budget (24000 samples above 150 visible); separation stops after 32 neighbours; `TouchesNpc` 16 px gate; tinted single-piece tiles | barrier fight Damage 1.29→0.42 ms | Still behind the switch |
| 10-30 DEBUG | Heads atlas (5 textured quads per head) | heads 4.77→0.82 ms | Not pixel-identical; accepted |
| 10-30 DEBUG | GPU tails (`LocatorTails.fx`: 2 vertices per sample) | not yet measured on CPU; GPU 24-29% with 585 pellets | Falls back to the CPU tail when a hook changes colours |
| 10-31 | Barrier shape meshes, stack thinning at 2+, low-res glow layer; made permanent | GPU 84-88% → 27-31%; barrier CPU 1.03→0.55 ms | User: "the buzz went away" |

### 1.3 Rejected (do not repeat without a new mechanism and new evidence)

| Idea | Why rejected | When |
|---|---|---|
| **SIMD vertex writing** (FNA GenerateVertexInfo SIMD quads) | Slower: dust draw 1.7→2.6 ms. The GPU tails note repeats: "SIMD vertex writing was tried earlier and was slower". | 10-25, 10-30 |
| **IL-patched GetAlpha** ("alpha router": native ProjectileLoader.GetAlpha specialised for 0/1 hooks) | Correct, but no gain (25.2→26.5 ms); removed | 10-24 |
| Opaque alpha callback folding / alpha bypass | No proof covering current and previous native hooks | 10-25 |
| **Iterator rewrites** (`HookList.InstanceEnumerator.MoveNext` cursor-local) | Regressed: 24.9→26.5 ms | 10-25 |
| **Span traversal** of the all-slot loops | No consistent benefit | 10-24 |
| **Head trig/geometry caches** (cached hexagon corners, shared inner/outer line maths, per-polygon corner lookup, a per-frame head direction table with deduplicated alpha) | About 2% and mixed, or slower; removed twice | 10-25, 10-30 |
| Dense-head stroke skipping (28→18 strokes above 400 visible) | Superseded by the atlas; removed | 10-30 |
| **Field selection fused into the neighbour or target scan** | Changes hook order (detoured targeting can create or kill fields). Keep `FindClosestField` **after** targeting. | 10-25 |
| `ProjectileLoader.CanHitNPC` empty-loop shortcut | The registry is never empty (Fairy, Derpy), so the guard only adds work | 10-25 |
| Conditional `InitLocals=false` | InvalidProgramException | 10-25 |
| Managed-ref colour/vertex access | Slower (23.8/24.7 vs 23.2/23.6 ms) | 10-25 |
| Shimmer/customData pooling | Cannot prove object identity or attribution | 10-25 |
| Spawn-path shortcuts: source reuse, instance pooling, callback context pooling, cached slot/oldest selection, skipped WetCollision | Change observable native behaviour | 10-25 |
| Under the exact-callback rule, skipping harmless `Projectile.Damage` eligibility through `CanDamage=false`, and "hoisted target state" | Rejected under the exact rule. **Later accepted as named behaviour changes** behind the switch (coarse gate, TouchesNpc, target reuse). Only reuse them in those accepted forms. | 10-25 → 10-29/30 |
| Shape carriers refused by the budget skip creation entirely | Rejected: carriers are created and then retired, to keep the RNG draw order | 10-25, 10-30 |
| Barrier mask4 UV crop | Pixel error up to 56/255 | 10-27, 10-28 |
| Unrestricted NoBlur shader | Failed 29 of 144 moving hashes; only masks 0/3/4 allowed | 10-28 |
| Pink tile: local sampler, scanline, hash mixing | No accepted gain (~1.94-1.97 ms) | 10-29 |
| Old DEBUG barrier thinning (8+ overlaps, ~4 kept, chosen by hash) | Sometimes kept none; replaced by "2+ draws as 2" | 10-31 |
| Methodology: empty-hook benchmarks as proof, warming/priming to hide startup cost, claiming live gains from fixtures | Missed the live Alchemist bottleneck; "do not keep retrying priming" | 10-24, 10-29 |

### 1.4 Considered and deferred (not implemented)

- Index-layout prefix cache: a GPU draw hook can mutate the index array.
- GenerateVertexInfo position-prefix memoisation.
- Dedicated streaming buffers and further shader experiments.
- Staff spawn fling (~1000 pellets stacked at one point): a spawn spread or separation cap was left for the user to approve. The DEBUG 32-neighbour cap now hides it.
- Head LOD for dense volleys: a visible change, needs the user's OK.

### 1.5 Process lessons that recur
- Build sequentially. Shared `Tests/obj` lets parallel harness builds race, and a shell session ID is not a finished build.
- After restoring a source file from backup, do a full Rebuild (incremental builds kept a rejected DLL in obj).
- Pin IL fingerprints from runtime IL, not on-disk IL (`!0` vs `T` aliases).
- Fixture failures are not production failures: say which one it was.

### 1.6 Where the cost is now (input to the swarm)
- 585-pellet barrier fight, DEBUG ON: 43-50 fps, CPU-bound. Update 6.5 ms, projectiles 3.3 ms, full draw 10.5 ms.
- 999 staff pellets ON: pellet AI 3.37 ms, ProjectilesPhase 7.5 ms. About 2.7 ms of pellet AI; the rest is native per-projectile overhead, doubled by extraUpdates.
- FieldPelletSpawn: 3-5.5 ms per hit that spawns barrier pellets (NewProjectile per pellet). A swarm spawn removes most of it.
- Not pellet costs: hookshot dash 12-17 ms (native hit pipeline, ~0.08 ms per NPC hit); loot pickup (PlayersPhase 108-206 ms).

The 10-30 plan was: "option 1, one update per tick (sub-steps + swept hitbox), then the swarm". Piece A merges both.
None of the brief's ideas is on the rejected list (part 2 checks each one). Most of the risk is in semantics that
past fixes relied on.

---

## 2. Review of the brief (`swarm_pieceA_spec.md`)

### 2.0 Verdict
None of the rejected patterns comes back: no SIMD, no alpha IL, no iterator or Span rewrites, no head caches, no
field/target fusion. Invariants I2-I7 are restated correctly. Six items need design changes before coding; they are
marked **[H]** below. The four the brief does not anticipate are proxy Kill/identity, shared proxy state, substep
ordering of hits, and visual-budget keying. The other two are the authority Update/Exact liveness check and Finish
credit.

### 2.1 Proxy-Projectile hits (design item 3)

Verified vanilla facts (tModLoader 1.4.3 IL):
- `Projectile.Update`, per update: `numUpdates--` (the first substep sees 0, the second −1), localNPCImmunity
  decay, `AI` (PreAI/AI/PostAI), `HandleMovement`, **`Damage`**, oldPos shift, `timeLeft--`, `Kill` if
  timeLeft ≤ 0, `Kill` if penetrate == 0 (Update.il IL_0455 / IL_0e4e / IL_11a2 / IL_1876 / IL_1884).
- `Projectile.Damage` never calls Kill. It decrements penetrate and breaks at 0 (IL_3cac..IL_3cc0). On the NPC path
  it reads `whoAmI` only in hostile/PvP/javelin branches (IL_08eb, IL_36a4, IL_43f5). For every NPC that passes the
  cheap checks it calls `ProjectileLoader.CanHitNPC`, `NPCLoader.CanBeHitByProjectile` and
  `PlayerLoader.CanHitNPCWithProj` (IL_0d07..0d65). That is the cost the coarse gate and `TouchesNpc` exist to avoid.
- **`Projectile.Kill` starts with `Main.projectileIdentity[owner, identity] = -1` (Kill.il IL_0009)**. It then runs
  PreKill, the global and mod Kill hooks, and sets `active = false`.

Findings:

- **[H] P1. The proxy must never reach vanilla `Projectile.Kill`.**
  - Today `LocatorPellet.ModifyHitNPC` ends with `Projectile.Kill()` (LocatorPellet.cs, the ordinary branch).
  - On a proxy, that call would clear the UUID map entry of whichever real projectile has the same owner and
    identity. A `new Projectile()` has identity 0.
  - The mod already treats this map as load-bearing: `ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket`
    saves and restores it.
  - The call also runs every global's Kill hook and flips `active`, so the proxy would need reactivating.
  - Today Kill only reaches `PsychicPelletSources.Retire`, which returns at once because a proxy's Stamp is 0. That
    stays safe only while the proxy never runs OnSpawn.
  - **Requirement:** proxy mode replaces the `Projectile.Kill()` call with a report to the record. Penetrate 1 still
    ends the vanilla loop after one NPC.
- **[H] P2. Shared proxy instance state.**
  - These fields belong to the LocatorPellet instance and persist between uses:
    - `extraFinished`, `ExtraHit`, `ExtraRecalling`, `extraRecallFade`, `PelletAcknowledged`
    - the installed account (`PelletTicket`, World, Session, Kind, FieldId, Damage, CanRecover)
    - `psychicPhase` (must be 0), `tailVisuals`, the triangle timer, the cached target
  - `MarkExtraHit` calls `SpendPellet(this)` and `FinishExtra` calls `FinishPellet(this, …)`. Both read the proxy's
    account.
  - If `extraFinished` stays true from an earlier pellet, the next pellet's Finish silently no-ops.
  - **Requirement:** copy every field or reset it before each `Damage()`. Keep the order Spend → hit effects →
    Finish(false), with Finish exactly once per record.
  - The global instances on the proxy also persist; they hold harmless defaults because OnSpawn never ran:
    FairyProjectile `TestingStaffDamageOverride = -1`, DerpyRod defaults, PsychicPelletSourceGlobal `Stamp = 0`.
- **[H] P3. Hit timing against the two substeps.** Today a hit is tested after each update's AI and move, using
  that update's state. If update 1 hits, update 2 never runs. The brief runs both substeps' maths first and then one
  hit query. That changes outcomes:
  - **Recall in substep 2.** `TryRecallFieldExtra` can set `ExtraRecalling` in substep 2 (no target, or timeLeft ≤ 60).
    `CanDamage` is then false, so a hit that lands today in substep 1 is lost.
  - **Target lost in substep 2.** `friendly = target != null`, so losing the target in substep 2 makes the pellet
    harmless. The startup window (timeLeft > 500) is also harmless.
  - **Extra substep effects.** After a substep-1 hit, substep 2 still emits triangles or lightning, draws RNG,
    pushes history and decrements timeLeft.
  - **Requirements:**
    - Store a `canDamage` and `friendly` flag per substep, and build the swept box per substep, only for substeps
      that could hit.
    - Put the proxy at the first overlap inside the first damaging substep.
    - Either test hits between the two substeps (the NPC cell gate is per tick, so a test after substep 1 is
      cheap), or name the remaining differences as deliberate.
    - The "swept box" deliberate change must not make harmless pellets (no target, recalling, in startup) able to hit.
- **[M] P4. `whoAmI` for the proxy: no value is safe for every reader.**
  - In vanilla `Damage`, the NPC path does not need `whoAmI`.
  - Mod readers that index by `whoAmI`:
    - `LocatorPelletVisualBudget.Admit`: for whoAmI ≥ 1000 it returns `true`, i.e. **unbudgeted**.
    - `TrySeparate`: whoAmI ≥ 1000 falls back to the full scan; below 1000 it re-files the slot of a live projectile.
    - `ChaseTarget` stagger.
    - `PsychicPelletSources.Register`, which is bounds-guarded.
    - `Exact`, which uses `Main.projectile[whoAmI]`.
  - Slot 1000 is also the native sentinel that full-pool NewProjectile calls initialise.
  - **Requirement:** use the proxy only for `Damage()`, and never pass it to per-slot helpers.
    whoAmI = `Main.maxProjectiles` is the least harmful choice for that.
- **[M] P5. Re-entrancy.**
  - `StrikeNPC` can kill an NPC, which runs loot and OnKill hooks (other systems may spawn projectiles).
  - In SP, `FinishPellet(false)` → authority `Finish` → `Retire` runs **inside the hit pass**. Today Retire sets
    `grant.Projectile.active = false`; for a swarm it would end a record while the pass is iterating.
  - **Requirement:** iterate safely. Defer frees until after the pass and make generations stable.
- **[L] P6. The RequestHit chain is safe.** Two guards stop it: `PsychicPelletSources.Eligible` is false for any
  LocatorPellet unless it is ungoverned **and** `OriginalPsychicPellet`, and `RequestHit` also returns when
  `tag.Stamp == 0` (PsychicPelletAuthority.cs:57-61). There is no barrier pellet chaining and no extra
  `HandleHit` work. **Never** call `ProjectileLoader.OnSpawn` on a proxy: it would stamp it and `Register` it by
  whoAmI.
- **[L] P7. Damage cost.**
  - Each `proxy.Damage()` still loops over all 200 NPCs with three loader callbacks each. That is about 0.005-0.008 ms
    per call with ~150 NPCs (304,920 calls cost 15.8 ms in the 10-25 fixture).
  - The swept-box prefilter must stay at least as tight as `TouchesNpc`. The proxy's own `CanDamage` will repeat
    `MayReachNpc` and `TouchesNpc`; that is cheap.
  - `LocatorPelletCombatDiagnostics.MeasureDamage` (an On-detour, `is LocatorPellet`) will time every proxy call
    **and** the brief adds an outer `LocatorPelletDamage` scope. Nested scopes of the same category were already
    deduplicated (10-25), but there is a scope cost per call. Use one or the other.
- **[L] P8. Hooks the proxy reaches.**
  - `FairyProjectile.CanHitNPC` returns null for pellets.
  - `FairyProjectile.ModifyHitNPC` calls `SapphireColdStatus.ApplyFromProjectileHit`. That source is **not
    staged**, so it is unverified.
  - `FairyProjectile.OnHitNPC` reaches the guarded `RequestHit`, then checks for a Ruby namespace (false).
  - `FairyGlobalNPC.OnHitByProjectile` reads `Main.player[owner]` and thaws frozen NPCs.
  - `DerpyRodGlobalProjectile.CanHitNPC` returns null with defaults.
  - XP: `AwardSariaXp(1)` per hit has no budget. The swept box adds hits, so XP rises slightly; name it.
  - Knockback: ordinary AI forces `knockBack = 10` every update, and the hit divides it by 4. The proxy must carry 10.
  - Copy `direction` as the projectile has it today. How vanilla picks hitDirection for this path is unverified.

### 2.2 Accounts and authority (design item 4)
- **[H] A1. `TryCommit` rejects `slot >= MaximumFieldContributors` (1000)** (PsychicPelletAccounts.cs:159), and
  `slotEntries` has 1000 entries.
  - A swarm handle "that cannot be confused with a projectile slot" therefore fails to commit.
  - Do not change `MaximumFieldContributors`: it is a field constant that is reused here.
  - Give swarm commits their own disjoint space. Either use a separate table, or widen it with a **new** constant
    (1000 + 1105).
  - The identity in `committedIdentities` (owner, session, identity) must not collide with projectile identities
    0..999, and should include the generation.
- **[H] A2. `PsychicPelletAuthority.Update` retires any grant that is not `Exact` for 120 ticks.**
  - `Exact` requires the grant's Projectile to be live in `Main.projectile[whoAmI]`. Unchanged, it retires every
    swarm pellet about 2 s after spawn.
  - `Retire` only deactivates "exact" pellets, so the record would live on with a **released account**. Swarm
    pellets would then exceed the 105/1000 caps (an I2 break).
  - `Exact`, `IsRegistered` and `Retire` need swarm-handle branches. Retire must end the record.
- **[H] A3. `Finish` credit.** Credit requires all of:
  - `grant.Projectile?.ModProjectile is LocatorPellet { ExtraRecalling: true, ExtraHit: false }`
  - its Center within 160 px of the player
  - an age of at least 40 ticks

  With swarm records, recall would **never** grant StoredPower. That is a silent gameplay loss for psychic-sourced
  barrier pellets. Credit needs the record's recalling, hit and centre state.
- **[M] A4. Spawn path.**
  - `SpawnLocally` gates on `HasFreeProjectileSlot()`. The swarm must use its own capacity (1105), while still calling
    `RecordSpawn` so the counters keep their meaning (sentinel = swarm full).
  - Note that the staff's 999 now really fits: the projectile pool no longer caps it near 995.
  - `InitializeLocal` is driven from OnSpawn through the static `spawning`. The swarm must install the account and
    `Register` directly.
- **[L] A5. Spawns arriving during the projectile phase.**
  - A real projectile's `OnHitNPC` can call `HandleHit` → `SpawnLocally` before the swarm's PostUpdateProjectiles
    pass. That record then updates in the same tick. Today a NewProjectile into a lower slot waits one tick.
  - Decide which behaviour is wanted, and keep "first AI sees timeLeft 600" (the launch sound) and "a new pellet
    always searches on its first update".

### 2.3 Two substeps vs `numUpdates` (design item 2)
- **[M] S1. `numUpdates == 0` is the FIRST substep**, not the last (the FairyProjectile comment says the final one is −1).
  - These blocks therefore belong to substep 1: the recall `Approach`, the recall fade, its sound and flash, and
    Finish(true).
  - Map each block explicitly.
- **[M] S2. Target search "once per tick" changes natural play.**
  - The 10-30 rule: "up to 150 active pellets search every update exactly as before (natural play is unchanged)".
    Barrier pellets alone are at most 105.
  - Keep a search per substep when `TargetSearchInterval == 1`, or get the user's OK for a named change.
  - The stagger formula uses `numUpdates & 1` and `whoAmI`; replace `whoAmI` with the swarm slot.
  - The interval must count projectile pellets + `Swarm.Count`.
- **[M] S3. Order inside one substep must be kept:**
  1. UpdateFieldExtra (damage, recall)
  2. ordinary AI: visuals, startup, separation, launch sound at timeLeft 600, target, `TryRecallFieldExtra`,
     field orbit (`FindClosestField` **after** targeting: the rejected fusion), homing
  3. PostAI staff bounce (**before** the move)
  4. move, skipped while recalling
  5. hit
  6. history push of the post-move position
  7. `timeLeft--`
  8. end at 0
- **[M] S4. `LocatorShimmerVisuals.Update` has a per-tick block** (age++, then every 4-6 ticks
  `Main.rand.Next(4,7)` and a loose shimmer).
  - It runs on the **first** call of the tick and reads `oldPos` from the start of the tick.
  - It takes a `Projectile` and reads `oldPos` (up to 55 entries), scale and velocity.
  - Swarm records need a Projectile-free entry point (see V1).
- **[L] S5. Separation once per tick, applied twice.** This is close to today: the grid is already "up to one tick
  stale" and that was accepted. Keep the 32 cap. Neighbours include the owner's real projectiles of any type
  (Saria, her attack pellets, fields), as today. Exclude the carrier (D1).
- **[M] S6. Name these deliberate changes in the brief:**
  - Global Main.rand order changes, because swarm pellets update after all projectiles instead of in slot order
    (the fingerprint of I12).
  - Other mods' and the mod's GlobalProjectile AI/PostAI/PreDraw hooks no longer run on swarm pellets. For example,
    the FairyProjectile.AI scope stops counting them.
  - Projectile-path pellets (DEBUG OFF) do not see swarm pellets as separation neighbours; the push is one-way.

### 2.4 Visual budgets and counts (design items 2 and 6)
- **[H] V1. `LocatorPelletVisualBudget.Admit(Projectile)` is keyed by `whoAmI`, identity, owner and reference.**
  - A shared update proxy at whoAmI ≥ 1000 → every swarm triangle and bolt is admitted (**the accepted 10-25 budget
    is lost**; it saved about 60% of particle drawing).
  - A shared proxy at a low whoAmI → all swarm pellets share one credit (near-zero emission), or it reseeds every call.
  - `SpawnPelletTriangle`/`Lightning` and `LocatorShimmerVisuals.Update` also take a Projectile.
  - Add overloads keyed by (swarm slot, generation) with their own emitter array. Do not drive the update path
    through a proxy loaded with a 30-entry oldPos per substep: that copy work eats the saving.
- **[H] V2. `VisiblePellets.Refresh` scans only `Main.projectile`.** If swarm positions are not added:
  - the budget sees about 0 visible pellets and emits at full rate;
  - `TailDetailDivisor` and `TailSampleBudget` fall back to 4 px, i.e. the 35-41 ms tail-vertex launch hitch
    (10-30) returns.

  Brief item 6 lists this; Whis must check it is actually done.
- **[L] V3. `activePellets` (the targeting interval) and `LocatorPerformanceTotals` must add the swarm.**
  - The "Swarm pellets" counter must be **set as a gauge**. Event counters are rates, and a counter treated as a
    rate was a past harness bug.
  - Its enum slot (after `GpuGameMemoryMegabytes`) and name (after "GPU dedicated memory…") line up. The
    `CounterNames.Length == CounterCount` check exists (PerformanceProfiler.cs:498).

### 2.5 Carrier projectile and draw proxy (design item 5)
- **[M] D1. The carrier is a real same-owner projectile.**
  - `EnsureGrid` inserts **every** active projectile, and separation pushes off any same-owner projectile. A carrier
    kept on screen will nudge both projectile-path and swarm pellets near it.
  - Exclude it by type in both neighbour queries.
- **[M] D2. The carrier must not be a LocatorPellet type.** Readers that test `is LocatorPellet`:
  - VisiblePellets, `activePellets`, LocatorPerformanceTotals
  - CanDamage, the MeasureDamage detour, LocatorPelletCollision fast paths

  It also needs friendly = false, hostile = false, damage 0, CanDamage false, SP only, and no netUpdate.

  Real-projectile side effects (all harmless):
  - OnSpawn stamps it and registers it in PsychicPelletSources; it is ineligible because damage is 0.
  - FairyProjectile and DerpyRod AI/PostAI run on it.
  - It counts in ActiveProjectiles and occupies one pool slot.
- **[M] D3. Culling.**
  - Vanilla culls a projectile before PreDraw (hitbox vs camera ± fluff). The carrier is moved in Update, but it is
    drawn every frame, at higher frame rates and with camera smoothing. A missed frame makes the **whole swarm
    flicker**.
  - Give it a hitbox or `DrawScreenCheckFluff` that cannot miss, or use the brief's alternative (a hook inside
    `Main.DrawProjectiles` while the batch is still begun).
  - Flight batching needs a Deferred/AlphaBlend batch with no effect and the GameViewMatrix transform; the carrier's
    PreDraw satisfies that.
- **[L] D4. The draw proxy feeds `TryDrawFlightPellet`.**
  - It reads `oldPos`, position, scale, alpha, `gfxOffY`, timeLeft (expanding hexagon), type/ModProjectile,
    `psychicPhase` (`LimitPelletTail` is psychic-only, so it must be 0), and the `tailVisuals.age >= 3` gate from the
    record's visuals.
  - `GetAlpha` hooks see the proxy: `friendly` and `hostile` must match the pellet. The Alchemist compatibility
    branch keys on `hostile && !friendly`.
  - Keep `TryDrawFlightPellet(LocatorPellet, tailVisuals)` unchanged: tests call it by reflection and attack pellets
    use it. Add overloads.

### 2.6 Separation rule: Saria attack pellets
- **[M] R1. `LocatorPellet` is shared with attack pellets.**
  - Proxy-mode branches in `ModifyHitNPC`, `CanDamage` and `Kill` must hinge on a flag that only proxies set.
  - The `IsPsychicPellet → HitPsychic` path must stay byte-for-byte unchanged.
  - Shared helpers used by attack pellets keep their current signatures and behaviour; add overloads only. These
    are `LocatorTrailRenderer`, `LocatorShimmerVisuals` (`EmitOriginalEffects`), `VisualBudget`, `AdmitSound` and
    `PsychicPelletGroup.Approach`.
- **[L] R2. Entry point.** The only way into the swarm is `SpawnLocally` with a governed grant. `PsychicPelletGroup.AddBatch`,
  `FillAutomaticReserve` and the `PsychicPelletOrbitVisuals` registry stay untouched.
- **[L] R3. Shared budgets.** Shared caps (sound, VisiblePellets) still count attack pellets with everything else, as
  today. That is intended sharing, not routing.

### 2.7 Smaller items
- **[L] Cleanup.** World unload must also clear the swarm's emitter-budget array, its grid, and the pooled
  `LocatorShimmerVisuals`. Release `PsychicShimmerDust` handles; do not just drop them.
- **[L] Expectations.**
  - The projectile phase was 3.3 ms in the 585-pellet fight and the full draw 10.5 ms. The swarm removes update
    overhead and spawn cost (3-5.5 ms per volley), not draw cost.
  - Do not promise an fps figure; the next recording decides.
- **[L] Tests.** Gohan section G lists the tests that will need fixture rework. They are not in the mod build.

---

## 3. Checklist for Whis (review of Vegeta's code)

**Hit proxy**
1. [ ] The proxy is created with `new Projectile()` + `SetDefaults`. No `NewProjectile`, no `OnSpawn`, and it is never
       stored in `Main.projectile`. `whoAmI` is out of slot range (e.g. 1000).
2. [ ] Proxy mode never reaches vanilla `Projectile.Kill()`, so `Main.projectileIdentity` is untouched. Penetrate 1
       still stops after one NPC.
3. [ ] Before each `Damage()`, every per-instance field is copied or reset:
       - account (ticket, world, session, kind, field, damage, canRecover)
       - ExtraHit, ExtraRecalling, extraRecallFade, `extraFinished`, PelletAcknowledged
       - psychicPhase 0
       - friendly, penetrate 1, localNPCHitCooldown 7, cleared localNPCImmunity, `knockBack` 10, direction, damage,
         `originalDamage`
4. [ ] Order is Spend (MarkExtraHit) → buffs, sound, XP, gore → end record, with Finish(false) exactly once and the
       tail cleared. No double Finish when the record also times out.
5. [ ] Hits respect per-substep `friendly`/`canDamage` state (startup, no target, recalling cannot hit). A substep-1
       hit prevents the substep-2 effects, or the brief names the difference.
6. [ ] Ending records during the hit pass (Retire from Finish, NPC death side effects) is safe: frees are deferred
       and generations checked.
7. [ ] Only one `LocatorPelletDamage` timing scope (the outer one, or the existing detour). The prefilter is at least
       as tight as `TouchesNpc`.

**Authority**
8. [ ] Commit uses a slot and identity space disjoint from projectiles. `MaximumFieldContributors` is unchanged;
       there is a new constant or table.
9. [ ] `Exact`, `IsRegistered`, `Retire` and `Finish` have swarm branches: the authority's 120-tick check sees swarm
       records as alive, Retire ends the record, and recall credit uses the record's recalling/hit/centre/age.
10. [ ] The swarm spawn does not call `HasFreeProjectileSlot`. It calls `RecordSpawn` and checks its own capacity.
        The 105 and 1000 caps still come only from accounts.

**Substeps**
11. [ ] `numUpdates == 0` blocks run in substep 1. timeLeft is in updates, and launch at 600 happens on the first AI.
        The startup window is timeLeft > 500.
12. [ ] Order per substep: field extra → AI (target, then recall, then `FindClosestField`) → staff bounce → move →
        hit → history push → timeLeft-- → end.
13. [ ] With 150 or fewer pellets (projectile + swarm), target search runs every substep, or the user approved
        otherwise. The stagger uses the swarm slot.
14. [ ] The shimmer per-tick block runs once per tick, at substep 1, with the start-of-tick history.

**Budgets and draw**
15. [ ] `VisiblePellets`, `activePellets`, tail budgets and LocatorPerformanceTotals include swarm records.
16. [ ] VisualBudget, triangle/lightning and shimmer have overloads keyed by swarm slot + generation. No shared proxy
        passes through `Admit(Projectile)`.
17. [ ] The carrier is not a LocatorPellet type. It is excluded from the separation grid queries, harmless, and SP
        only. It cannot be culled for a frame and despawns when the swarm is empty.
18. [ ] The draw proxy copies oldPos/position/scale/alpha/gfxOffY/timeLeft/friendly/hostile. GetAlpha and the
        GPU-tail fallback behave as for projectile pellets.

**Separation and invariants**
19. [ ] Attack-pellet paths are unchanged: `IsPsychicPellet` branches, `PsychicPelletGroup`, orbit visuals.
        Existing signatures are kept and only overloads added.
20. [ ] Sound goes only through `AdmitSound` (and `LocatorPelletSoundPlayback.Begin()` for launch). Every swarm pellet
        requests its launch sound.
21. [ ] Multiplayer and DEBUG OFF still take the projectile path. A record keeps its mode after a toggle. DEBUG
        right-click code is untouched.
22. [ ] The "Swarm pellets" counter is set as a gauge, appended after the GPU counters in the enum and in
        CounterNames.
23. [ ] No per-tick allocation, LINQ, boxing or closures in hot loops. Fixed arrays; world/mod unload clears everything.
24. [ ] No rejected pattern was reintroduced: SIMD vertices, GetAlpha IL, iterator or Span rewrites, head trig caches,
        field/target fusion, carriers skipped when refused by the budget.
25. [ ] Line endings match each file. Comments explain why. Files are in `Items/Strange`, `Effects/Saria` or
        `Performance/Calls`.
26. [ ] The brief names every deliberate change:
        - swept box
        - the carrier's draw-order slot
        - Main.rand order
        - global AI/Draw hooks no longer running
        - same-tick update of mid-phase spawns
        - any target-search change

---

## 4. Round 2 (2026-10-31 evening, after the first in-game test of Piece A)

Recording 20261031-161859 (`Tools/AnalyzePerformanceRecording.ps1` summarises it):
- 1000 swarm pellets: 56 fps average, update 4.8 ms, full draw 10.5 ms. The same volley on the projectile
  path (DEBUG off): about 33 fps, ProjectilesPhase 6-11 ms, separation 8.6-9 ms in its spikes.
- Added steady cost with 600+ swarm pellets: draw +3.9 ms (tail build 1.16, heads 0.45, shapes 0.34,
  particles +0.95), update +2.4 ms (pellet update 1.95: separation 0.39, targeting 0.26, damage 0.24).
- Dips: a volley reaching about 200 enemies in one tick (ProjectilesPhase 25 ms, LocatorPelletDamage 16 ms,
  SariaNpcHitEffect 9.7 ms, DrawNpcs 29 ms with 2 body-mask builds); tail build stalls of 16 ms (submit only
  4.5 ms of it); the tail effect loading on the first volley (about 30 ms); a 48.6 ms barrier draw when the
  first barriers opened (glow layer target creation, one time).

| Date | Idea | Status |
|---|---|---|
| 10-31 | Strike budget: at most 64 swarm strikes per tick; a pellet touching an enemy after that goes back to its update's start and retries next tick (homing, so the hit lands a tick or two later, not lost). Counters "Swarm strikes" / "...held to a later tick". | Built, swarm only (DEBUG on). Waiting for the user's approval and a recording. |
| 10-31 | Load the GPU tail effect and size its buffers at world load (main thread). | Built. |
| 10-31 | GPU tails through a streaming vertex buffer (PsychicSpriteBatch.Stream pattern). | Deferred again: the 16 ms tail spike was CPU build, the submit only 4.5 ms of it. Revisit if the next recording still shows submit stalls. |
| 10-31 | Barrier stack thinning on bodies only, one pass in field id order; every rim drawn. | Built (see Learning/Performance/PsychicBarrierGpuOptimization20261031.txt). The fade in crowds was the existing merge look; the user kept it. |

Recording 20261031-170349 (second test, after the strike budget):
- Strike budget works: about 700 strikes/s with 140-185 enemies, up to 270/s held a tick.
- 1000 swarm pellets with no enemies 58 fps; with enemies and 6 barriers 53-54 fps.
- Reserve pellets (circling barriers) cost PsychicReserveDraw 2.24 ms for about 200 visible: their own CPU 9-band tail and line heads, about 3x the per-pellet cost of free swarm pellets.
- With 289 barriers, every idle pellet scanned every barrier twice a tick and jumped to whichever was closest (user: the free pellets "went crazy").
- 100 Psychics cast on one spot: one 197 ms frame, LocatorRingDraw 184 ms, GPU 70%.

| Date | Idea | Status |
|---|---|---|
| 10-31 | Idle pellets keep their barrier while it exists and they are within 1.5 field radii (LocatorPelletFastPath.KeepOrFindField), both paths. | Built; user chose this ("stick to its barrier"). |
| 10-31 | Psychic stacks: same kind, spot (16 px), animation time, size and fade draw only 3, each standing for its share (PsychicSpriteBatch.StackWeight, alpha 1-(1-a)^w). | Built. Harness: 100 stacked 265-350 ms -> 3 weighted 8-10 ms. Not identical (100 real copies saturate more: shader strength and screen-blended lights compound); user accepted the look. An exact composite (render once to black and white targets, compose per channel) is possible if ever needed. |
| 10-31 | Reserve pellets draw through the free pellet renderer via a draw-only LocatorPellet stand-in (LocatorPellet.Reserve.cs); their lights stay in UpdateLighting, so the stand-in skips draw-time lights. Head-cover hiding dropped (free pellets have none). | Built; user chose "match free pellets fully". Falls back to the reserve renderer when the stand-in cannot be made. Not yet seen in game. |

Barrier fight recording (11-01): DrawParticles 3.4 ms, LocatorShapeDraw 1.71 ms, about 580 live shapes from pellets circling barriers.

| Date | Idea | Status |
|---|---|---|
| 11-01 | Shape limiter per number of active pellets: swarm pellets 96-192 px outside the view made shapes without taking the budget. All swarm pellets that make shapes now share the shapes of 100 pellets (credit 100 / emitting pellets). Unchanged up to 100. | Built, swarm only. |
| 11-01 | Refused swarm shapes are not created at all (they were spawned, searching the dust pool for a slot, then retired, only to keep Main.rand in step). The projectile path keeps that, its test checks it. | Built, swarm only. |
| 11-01 | Shape point lights merged per tile inside the shape before LocatorPelletLights (same maximum, fewer table lookups). | Built, all shapes; same light result. |
| 11-01 | Swarm shapes drawn in one batch before Terraria's dust pass and hidden from that pass (no per-shape tile light lookup, invisible sprite or timer). Same sprites; they now sit under other dust instead of in index order. | Built, swarm only. Waiting for a recording. |
Barrier fight recording 20261101-091759 (6 barriers, 1000 pellets vs none): pellets add draw 4.5 ms and update 3.4 ms per frame (pellet update 2.4, particles 1.9, projectile draw 1.8, shapes 1.2). About 2600 live dust with pellets against 300 without: about 500 shapes and about 2000 loose shimmer sparkles.

| Date | Idea | Status |
|---|---|---|
| 11-01 | Swarm shimmer sparkles share the same limiter as the shapes (LocatorPelletVisualBudget.AdmitSwarmShimmer, its own credit). Each pellet made one every 4 to 6 ticks, living about 72 ticks, with no limit. Unchanged up to 100 pellets. | Built, swarm only. Waiting for a recording. |
| 11-01 | Swarm sparkle lights go through LocatorPelletLights (merged per tile, none inside solid tiles), like the pellets. Other shimmer users keep Lighting.AddLight. | Built, swarm only. |
| 11-01 | Swarm per-pellet detail timers (separation, targeting, field search, move and hit, history, shapes, shimmer) off by default (PsychicPelletSwarmDiagnostics.MeasureDetail, SARIA_SWARM_DETAILED_TIMING=1 turns them on). The profiler is on in every game; 1000 pellets ran about 16000 scopes a tick, about 1 ms of the 2.5 ms update. PsychicPelletUpdate still times the whole swarm. | Built, swarm only. Expect PsychicPelletUpdate near 1.5 ms with 1000 pellets in the next recording. |

Barrier draw and reserves (11-01). Recording 20261101-135446 (9 barriers): PsychicFieldDraw 1.54 ms, PsychicReserveDraw 1.41 ms, PsychicReserveUpdate 0.45 ms. Recording 20261101-082944 (about 600 barriers, few on screen): PsychicFieldDraw 2.7 ms and 8.9 ms of unattributed update time. Harness split for 9 barriers (per frame): interiors 0.74 ms, rim strips 0.44, rim exposure 0.17, flushes 0.25. Reserve draw time in game is mostly the free pellet renderer per reserve (LocatorTrailRenderer), which was out of scope.

| Date | Idea | Status |
|---|---|---|
| 11-01 | Barrier link and separation passes (BuildAcceptedLinks, SeparateIncompatibleFields, SeparateFullGroups) only visit pairs in the same or a neighbouring grid cell, sorted into the old every-pair order (PsychicFieldSystem.NearPairs.cs). This was the unattributed update time. Probably also the 8 to 11 ms reserve update seen with 999 barriers: after a barrier is added or removed, the first caller of the cluster cache (often the reserve update) rebuilds it (not measured). | Built. Harness: 709 barriers 6.18 -> 0.55 ms per tick, 9 barriers unchanged. Same link and separation results (cluster checks pass). |
| 11-01 | Body thinning (PrepareThinning) looks up kept barriers through a grid instead of every kept barrier, four times per frame. | Built. Same thinned set. Harness: 9 visible plus 700 distant 2.92 -> 2.16 ms. |
| 11-01 | Thin foreground edge reuses the rear pass's rim points and exposure from the same frame (PsychicFieldDrawSystem.RimReuse.cs); ring anchors cached; ribbon rows swap buffers instead of copying. | Built. 34 pinned stress frames hash-identical to the old DLL. 9-barrier saving is small (within harness noise, about 0.1 to 0.2 ms expected). |
