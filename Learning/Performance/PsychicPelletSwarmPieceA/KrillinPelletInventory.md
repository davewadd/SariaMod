# LocatorPellet behaviour inventory (Krillin)

Source: user's PC, staged read-only on 2026-10-30 (fresh copies of every file cited below).
Paths are relative to `SariaMod/`. Line numbers are from the staged copies.

Legend: **[V]** verified in source. **[I]** inferred (vanilla Terraria 1.4.3 / tModLoader behaviour I did not read in this session, or a consequence I worked out but did not test).

Time units: the pellet has `extraUpdates = 1`, so there are **2 updates per tick**. `timeLeft`, `localNPCHitCooldown`, `flightAge` and the "startup" counters all count **updates**. (`PelletLifetime 600` = 300 ticks. The mod states this rule itself at `Gores/LocatorShard.cs:12` and `FairyProjectile.cs:152-153`.) Within one tick, AI sees `numUpdates == 0` and then `numUpdates == -1` [V, per the FairyProjectile comment].

---

## 0. One class, three behaviours

`LocatorPellet : ModProjectile` (partials: `Items/Strange/LocatorPellet*.cs`, `Netcode/LocatorPellet.Network.cs`). At run time it is one of three things:

| Mode | Discriminator | Spawned by | Ticket/account |
|---|---|---|---|
| **Governed: barrier/field hit pellet** (`PsychicPelletKind.FieldExtra`) | `IsGoverned` (`PelletTicket != 0`), `psychicPhase == 0` | server/SP authority via `PsychicPelletAuthority.ReserveHit` | yes |
| **Governed: psychic bonus pellet** (`PsychicPelletKind.PsychicBonus`) | same | same (`HandleHit` when the hit source is psychic) | yes |
| **Governed: Testing Staff pellet** (`PsychicPelletKind.Ordinary`) | same | `PsychicPelletAuthority.HandleStaff` | yes |
| **Saria attack ("psychic") pellet** | `psychicPhase != 0`, not governed | owner client: `PsychicPelletGroup.AddBatch` / `FillAutomaticReserve` | no; vanilla projectile sync + `PsychicPelletSourceGlobal` stamp |

`AI()` dispatch is at `LocatorPellet.cs:108-112`:
`UpdateFieldExtra()` (governed bookkeeping and recall, FieldExtras.cs:27) → if psychic `UpdatePsychic()` (Psychic.cs:136) → otherwise the "ordinary" flight path (LocatorPellet.cs:113-239). Barrier, bonus and staff pellets all use the ordinary flight path. They differ only in account data (`CanRecover`, `Kind`) and the staff screen bounce.

---

## 1. Kinds, sources, machines, ai/localAI, accounts

### 1.1 Spawn points [V]
- **Barrier hit / psychic bonus**: some friendly projectile hits an NPC → `FairyProjectile.OnHitNPC` (`FairyProjectile.cs:345-347`) → `PsychicFieldSystem.SpawnPelletsForProjectileHit` (`PsychicField.cs:229`) → `PsychicPelletAuthority.RequestHit` (`PsychicPelletAuthority.cs:57`).
  - Only the source's owner continues, and only if `PsychicPelletSources.Eligible(source)` (`PsychicPelletSources.cs:70-75`). Governed pellets are **not** eligible sources, so barrier pellets cannot chain. An ungoverned pellet counts only if `OriginalPsychicPellet`.
  - A MP client batches the hit (`SendPelletHit`, up to 64 per packet; flushed in `PostUpdateProjectiles`: `PsychicFieldNetworking.Pellets.cs:43-67`, `PsychicFieldAuthority.cs:342`).
  - Server/SP: `HandleHit` (`PsychicPelletAuthority.cs:70-132`) runs these checks in order:
    1. request sequence (`AcceptRequest`)
    2. at least one field exists
    3. NPC `FrozenLifetime` matches
    4. source found in `PsychicPelletSources` (live, or retired ≤120 ticks ago)
    5. world/staff capacity
    6. NPC not friendly
    7. NPC has `PsychicFieldMarks` with a usable team mark
    8. `AcceptHit` (distance allowance ≥2400 px, and a per-NPC cooldown taken from the source's `localNPCHitCooldown`, `PsychicPelletSources.cs:123-136`)
  - It then reserves one `FieldExtra` per marked field. Limits per team: `marks.Power(team)` (≤6) and one live extra per field per owner. Testing Staff barriers (`IsTestField`) use the staff allowance instead.
  - If `source.Psychic` is true, it also reserves `ownedFields` × `PsychicBonus`.
  - Spawn position: target centre + random point in an ellipse of 0.3 × target size. Velocity: outward × 6 × U(0.8, 1.2) (`ReserveHit`, :144-154). Knockback 0.
- **Testing Staff**: `TestingStaff.Shoot` (`TestingStaff.cs:175-178`) → `RequestStaff` → MP client sends `StaffPelletsMessage` (`:69-75`); server/SP runs `HandleStaff` (`PsychicPelletAuthority.cs:165-182`).
  - Validation: held item, finite and bounded position/velocity (|v|² ≤ 10001), damage, knockback, count 1..999.
  - Then up to `count` × `TryReserve(Ordinary)` + `Issue`. All pellets share the same position and velocity. Damage and knockback come from the staff request.
- **Saria attack pellets**: `Psychic` burst (`Psychic.cs:160-179`) or manual miss (`:199-209`) → `Saria.GetOrCreatePsychicGroup` (`Saria.PsychicAttack.cs:126`) → `PsychicPelletGroup.AddBatch` (`PsychicPelletGroup.cs:162-201`).
  - **Owner only.** `Projectile.NewProjectile(source.GetSource_FromThis(), source.Center, Vector2.Zero, LocatorPellet, damage = max(1, sourceDamage/3), knockback 2.5)`, then `InitializePsychic`.
  - Batch size: `GetPelletCount` = 3 (5 when upgraded) + (enemiesHit − 1), clamped to ≤10. A group holds at most 10; extra pellets go to `StoredPower`.
  - Reserve refill (link cable auto mode): `FillAutomaticReserve` (:127-151) spawns from the first member pellet as parent, so the new pellets are also `OriginalPsychicPellet`.
- **Authority spawn of governed pellets** (`Issue` → `SpawnLocally`, :184-212):
  - Server: sends `PelletGrantMessage` to the owner only (`SendPelletGrant`, Pellets.cs:77-85).
  - SP, or owner on a listen host: `Projectile.NewProjectile(new EntitySource_Misc("PsychicPellet"), pos, vel, LocatorPellet, damage, knockback, owner)` with no ai args, after checking `LocatorPelletFastPath.HasFreeProjectileSlot()`.
  - A MP client spawns locally in `ReceivePelletGrant` (Pellets.cs:129-151). If it cannot, it immediately sends `Finish(false)`.
  - `OnSpawn` → `PsychicPelletAuthority.InitializeLocal` (`LocatorPellet.Network.cs:17`, `PsychicPelletAuthority.cs:214-223`) installs the account through the static `spawning` slot.

### 1.2 Accounts / tickets [V] (`Items/Strange/PsychicPelletAccounts.cs`, `Netcode/PsychicPelletAuthority.cs`)
- `PsychicPelletAccount` fields: `Ticket, Owner, OwnerSession, Kind, FieldId, Damage, CanRecover, CreatedTick, ProjectileSlot, ProjectileIdentity, StaffAllowance`.
  - `CanRecover = source.Psychic` (`ReserveHit` :147). `Ordinary` can never recover (`TryReserve` :129).
- Capacities (`PsychicFieldRules.cs`):
  - Natural (FieldExtra + PsychicBonus): `WorldPelletCapacity 105` world-wide.
  - Per player extras: `ExtraCapacity = 6 + ownedFields` (hard limit 9).
  - Staff (Ordinary + test-barrier extras): `StaffPelletCapacity 1000`.
  - `ReservationLifetime 300` ticks; `MarkLifetime 240`.
- `PsychicPelletGrant` (authority side) holds the account, spawn pos/vel/knockback, bound identity, `Projectile` ref, `Spent`, `NeedsAcknowledgement`, `MissingSince`.
- Lifecycle, authority side:
  1. `TryReserve`
  2. `Issue`
  3. the client sends a `Bind` with its identity (or the SP authority runs `Register` directly)
  4. the server receives the client's native `SyncProjectile`; `ReadAccount` → `ReceivePellet` → `Register` = `Accounts.TryCommit(slot, identity)`
  5. `Flush` sends one `SyncProjectile` back to the owner as the ack (`:301-311`)
  6. client sets `PelletAcknowledged`
  7. hit → `Spent`
  8. `Finish(recover)` → `Retire(credit)`
- `Update` (each `PreUpdateProjectiles`, server/SP) retires a grant when:
  - the owner's session ends, or
  - it is still pending after 300 ticks, or
  - it is bound but its projectile has not been the exact match for 120 ticks (`:334-351`).
- Owner-side map on a MP client: `localPellets` (Pellets.cs:31), used to decide credit on retire.

### 1.3 ai[] / localAI [V]
- `ai[0]`, `ai[1]` are used only by the ordinary path's barrier orbit: `ai[0]` = orbit radius (clamped 96..544 = 0.85 × FieldRadius 640), `ai[1]` = field `whoAmI + 1` (`LocatorPellet.cs:251-259`). Both are zeroed when a target is found (:233-234), without a netUpdate.
- **localAI is not used.** No spawn passes ai args: governed spawns pass none, and psychic spawns pass none.
- All other state lives in ModProjectile fields, synced through `SendExtraAI` (Psychic.cs:250-281 + Network.cs:29-63).

---

## 2. Per-update behaviour

### 2.1 `UpdateFieldExtra` (every pellet, every update, all machines) — FieldExtras.cs:27-70 [V]
1. **Not governed**: on the server, if `!PsychicPelletAuthority.IsAllowedPellet` → `Projectile.active = false` (no Kill hook) and return. Allowed = no account was expected and the pellet is `OriginalPsychicPellet`. So a stray ungoverned non-psychic pellet is deleted on the server.
2. **Governed**:
   - On the server, if not `IsRegistered` → `active = false`.
   - If the owner is invalid, inactive or dead → `Kill()`.
   - On a MP client: unacknowledged for ≥600 updates → `Kill()`.
3. Every update: `Projectile.damage = originalDamage = account.Damage`, and `Projectile.Fairy().TestingStaffDamageOverride = account.Damage` (`FairyProjectile.PostAI` then writes this back to `damage` again, `FairyProjectile.cs:80-81`).
4. If `ExtraRecalling`:
   - Set `timeLeft = 600, friendly = false, velocity = 0, scale = 0.5`.
   - On `numUpdates == 0` (once per tick): `Center = PsychicPelletGroup.Approach(Center, owner player Center)`. Approach (`PsychicPelletGroup.cs:347-353`) snaps when within 24 px, otherwise moves max(24, 35 % of distance).
   - Within 8 px: `extraRecallFade++` up to 12. On fade 1, if not dedServ: Item86 sound (budgeted) and `PsychicShimmerDust.SpawnSetupFlash(center, 12, 5)` if near view. On fade 12, owner only: `FinishExtra(true)` + `Kill()`.
   - Every update: `scale *= 1 − fade/12`, `alpha = fade*255/12`, `tailVisuals.Update`. Return true, which skips the rest of AI.

### 2.2 Ordinary path (barrier, bonus, staff) — LocatorPellet.cs:113-239 [V]
Order within one update:
1. `tailVisuals.EmitOriginalEffects = false`, then `tailVisuals.Update(Projectile)` (see §4.3). Set `scale = .5f`, `knockBack = 10`.
2. `emitEffects = NearView(EmissionMargin 192)`.
3. **Triangles**:
   - `triangleSpawnTimer++` (per update). Threshold 8 if speed < 20, else 5.
   - On threshold, if emitting: pick a random `oldPos` index; skip if that pos is (0,0) once centred.
   - Spawn `LocatorLightShapeVisuals.SpawnPelletTriangle(pos, vel*.15, rot U(0,2π), size U(1,2.5), color ∈ {LimeGreen, Cyan, (200,100,255)})`. RNG is drawn even when the visual budget then discards the dust.
4. **Lightning**: if emitting and `timeLeft ≤ 500` and `rand.NextBool(12)`: `SpawnPelletLightning(center + circ(6), vel*.25, vel.ToRotation(), size U(4,9), segments 4..7, doublePrecision = true)`.
5. **Startup** (`timeLeft > 500`, i.e. the first 100 updates = 50 ticks): `rotation += 0.095`. Rotation is never read by drawing.
6. **Separation**, every update. `LocatorPelletFastPath.TrySeparate` (FastPath.cs:121-157), or a full-pool scan as fallback.
   - Every **active projectile with the same owner, of any type** (not only pellets) whose top-left is within `width`(20) horizontally and Manhattan < 20 nudges velocity by ±0.04 per axis.
   - Fast mode caps this at 32 neighbours.
   - The grid is rebuilt once per tick from all active projectiles. A pellet re-files itself on its own update.
7. **Launch sound**: if `timeLeft == 600` (first update only) and `AdmitSound(Launch)`: `DD2_SkyDragonsFuryShot` at Center. It runs on every machine; it is not owner-gated.
8. If still in startup: `friendly = false; velocity *= 0.985;` return.
9. **Target**: `ChaseTarget(range 1000)` (FastPath.cs:316-339).
   - Scan: NPCs in ascending index order with `CanBeChasedBy()`. Accept a candidate when `Distance < best + (w/2 + h/2)`. No line-of-sight check, no boss priority.
   - Re-search interval depends on how many `LocatorPellet` projectiles are active: 1 if ≤150, 2 if ≤400, otherwise 4. The update index `(GameUpdateCount*2 + (numUpdates&1) + whoAmI) % interval` staggers the searches. Between searches the cached target is kept while it stays chaseable and in range.
   - `friendly = target != null`.
10. `TryRecallFieldExtra(target == null)`. Owner only, and only when governed, `CanRecover`, not hit, not already recalling, and (no target OR `timeLeft ≤ 60`). Sets `ExtraRecalling`, `friendly = false`, `velocity = 0`, `timeLeft = 600`, `netUpdate`, and returns.
11. **No target**:
    - If any `PsychicFieldProjectile` is active (any owner; it does not need to be acknowledged), take the closest (`FindClosestField`) and run `OrbitFieldClockwise` (:249-272): tangent speed 22 + radial correction clamp(err*.12, ±8), inertia 20, `rotation = vel.ToRotation()`.
    - Otherwise `velocity *= 0.985`. Return.
12. **Homing**: `ai = 0`; `desired = dirTo(target.Center) * 70`; `velocity = (velocity*18 + desired)/20`; `rotation = velocity.ToRotation()`.
13. Then vanilla moves by velocity (`ShouldUpdatePosition` is true), then `PostAI` (StaffScreen.cs:17) runs `KeepStaffPelletOnScreen`. That only applies on the owner, with the option on, to Ordinary kind, not recalling. It reflects a velocity component that would leave the zoom-adjusted screen minus (10+8) px and clamps the Center back inside; a MP client then sets `netUpdate`.

No explicit end-of-life: when `timeLeft` reaches 0 → vanilla `Kill()` [I] → `Kill` hook (Psychic.cs:282): `ClearOrbitTrail`, `FinishExtra(false)` (owner only → Finish packet), `tailVisuals.Clear`.
- A governed pellet that cannot recover (staff pellets, or extras from non-psychic sources) lives 600 updates, unless it hits first.
- A recoverable one with no target recalls immediately (step 10). With a target, it recalls at `timeLeft ≤ 60`.

### 2.3 Saria attack (psychic) path — Psychic.cs:136-215 + Orbit.cs [V]
State `psychicPhase`:
- 0 = n/a (governed or ordinary)
- 1 = waiting in the group orbit
- 2 = flying
- 3 = recalling to Saria

`InitializePsychic` (:58-72) sets:
- `phase 1`, `incoming = true`, `psychicDamage = damage`, `originalDamage`
- `DamageType = Summon`, `friendly = false`, `penetrate = -1`, `localNPCHitCooldown = -1`
- `timeLeft = 600`, `netUpdate`

Each update:
- `damage = psychicDamage; scale = .5`.
- Find Saria by (owner, identity). If she is missing, the owner calls `Kill`.
- `friendly = phase == 2`.

**Phase 1**:
- `timeLeft` is pinned to 600.
- If the assigned group is missing, the owner calls `BeginRecall`.
- Position is **written by the group** each tick (`PsychicPelletGroup.AI` :273-307):
  - Ready pellets: `SetWaitingOrbit(saria, groupCenter, slot, total, orbitRotation)`. That is an "atom" orbit: 3 tilted ellipses (radii 58/61/56, ±60° tilt, minor 18), with an entrance blend over 12 calls, spring jitter and a harmonic bob (Orbit.cs:44-114).
  - Incoming pellets: a ring around the incoming centre, via `SetIncomingOrbit`.
  - Velocity is forced to 0 in both cases.
- `ShouldUpdatePosition` is false in phases 1 and 3.

**Launch** (`LaunchPsychic`, owner only, called by the group volley at interval `GetShotInterval`):
- Aim at the cursor (manual) or at `Psychic.FindTarget`. No target → `BeginRecall`.
- `flightDirection` normalised. `flightDistanceLimit = max(1200, min(4000, dist) + 800)`. `velocity = dir*6`.
- `phase 2`, `timeLeft = 600`, `friendly`, `netUpdate`, then the launch sound once (`playedLaunch`).

**Phase 2**:
- `flightAge++` per update.
- Before any hit: `velocity = dir * min(70, 6 + flightAge*.75)`; `flightDistance += |v|`. The owner recalls when the distance limit is reached, or `flightAge ≥ 120` updates, or `timeLeft ≤ 60`.
- After a hit: `velocity *= .98; vel.Y = min(16, vel.Y + .1)` (falls). It cannot recall (`BeginRecall` refuses when `hitCount > 0`) and dies when `timeLeft` runs out.
- `rotation = vel.ToRotation()`.

**Phase 3** (`BeginRecall`):
- Owner sets phase 3, `friendly = false`, `velocity = 0`, `timeLeft = 600`, `netUpdate`.
- Each tick (`numUpdates == 0`): `timeLeft = 600`.
- Destination = the group's `RecallDestination`, or `GetDestination`: Saria's centre or the cursor. When the destination moves, the pellet is translated with it.
- If the group is holding this volley's recovery: arrive on a 44 px ring at angle `(GameUpdateCount%1800)*.035 + identity*2.39996`. Otherwise go straight in, using `Approach`.
- Within 8 px: `recallFade++`. Every update until the fade completes: `scale *= clamp(1 − fade/12)`, `alpha = fade*255/12`. At fade 1: Item86 (budgeted) + setup flash. At fade ≥12, owner only: `StoredPower = AddStoredPower(+1, cap 50 + 10*fields, max 80)`, group `netUpdate`, `Kill`.

Then:
- `UpdateOrbitTrail()` (Orbit.cs:144-174, client only): keeps a 31-entry `Vector3(x, y, depth)` history. In orbit it is resampled by angle; in flight it is a shift-register. It survives up to 42 updates after the pellet leaves the orbit. Orbit dust is emitted every 24 ticks through Saria.
- `if (!orbitWaiting) tailVisuals.Update`.
- **Psychic pellets skip separation, targeting and the launch-at-600 sound.** Their `EmitOriginalEffects` stays at the default `true`, so they emit triangles and bolts through `LocatorShimmerVisuals.UpdateOriginalEffects` instead (different sizes: triangles 2–5, bolts 8–18 when `timeLeft ≤ 400`, `doublePrecision = false`).

### 2.4 Owner-only vs everywhere [V]
- **Everywhere** (server, owner, remote clients):
  - all movement, separation, targeting, field orbit
  - startup slowdown, `friendly` toggling, damage reset
  - the launch sound call (no sound plays on a dedicated server)
  - psychic phase 2 flight and phase 3 approach
- **Owner only**:
  - `TryRecallFieldExtra`, `FinishExtra`, `SpendPellet`
  - `LaunchPsychic`, `BeginRecall` decisions, recovery credit
  - Kill when Saria/the group is missing, the screen bounce
  - LocatorShard gore, LocatorHitVisual / LocatorSmall spawns, `Projectile.NewProjectile` in hits
- **Hit hooks** run where vanilla `Projectile.Damage()` runs: the owner's machine for a player-owned friendly projectile [I]. So XP and buffs are applied on the owner.
- **Client only (not dedServ)**: visuals, orbit trail, dust, lights.

---

## 3. Hitting [V unless marked]
- Hitbox 20×20 (`SetDefaults` :44-45). There is no `Colliding` override, so the vanilla rectangle test applies [I]. `scale` (0.5) does not change the hitbox.
- `friendly = true` from `SetDefaults`, then toggled every update as above. `minion = true`, `minionSlots = 0`, `MinionContactDamage() => true`, `ProjectileID.Sets.MinionShot = true`. `CanCutTiles => false`. `tileCollide = false`, `ignoreWater = true`.
- **Penetrate / immunity**:
  - Governed and ordinary: `penetrate = 1`, `usesLocalNPCImmunity`, `localNPCHitCooldown 7`. `InstallAccount` re-sets these (Network.cs:25).
  - Psychic: `penetrate = -1`, `localNPCHitCooldown = -1`, so each NPC is hit at most once per pellet and the pellet passes through.
- **`CanDamage`** (Psychic.cs:41-56):
  - `false` while `ExtraRecalling`, or when governed on a MP client without `PelletAcknowledged`.
  - Phase 0: `null` (default) but `false` when `!friendly`. Psychic: `phase == 2`.
  - A PvP-hostile owner keeps the full checks.
  - Otherwise `false` unless `MayReachNpc`: a 128 px NPC cell grid grown by 96 + NPC speed, tested with the pellet box grown by its speed.
  - **Fast mode** additionally requires `TouchesNpc`: a 64 px cell grid of NPC boxes grown by 16, against the pellet box grown by 16.
- `FairyProjectile.CanHitNPC` returns `null` for pellets (`FairyProjectile.cs:38`).
- `FairyProjectile.ModifyHitNPC` → `SapphireColdStatus.ApplyFromProjectileHit` (not read; presumably a no-op for pellets [I]).
- **`ModifyHitNPC`** (LocatorPellet.cs:67-107):
  - `MarkExtraHit()`: if governed, `ExtraHit = true`; the owner sends `SpendPellet` (Pellets.cs:90-94).
  - **Psychic** → `HitPsychic(target)` (Psychic.cs:217-248):
    - `Psychic.ApplyDebuffs`: clears immunity and adds Slow 300 + Confused 300 + SariaCurse2 50 (`Psychic.cs:270-281`).
    - Sound by `hitCount`: 0 = `DD2_WitherBeastDeath`, 1 = `Sounds/AttackHit`, ≥2 = `Sounds/CriticalHit` (budgeted).
    - `hitCount++`.
    - Owner: XP +1. Spawns `LocatorHitVisual` at target.Center with the pellet's velocity (a separate synced projectile: 60-tick hexagon dust, and its own unbudgeted WitherBeastDeath on each machine, `LocatorHitVisual.cs:47-52`). With the Overcharged buff and mana ≥3: −3 mana, `manaRegenDelay 30`, spawns a `LocatorSmall` (damage = pellet damage, ai0 = owner, ai1 = pellet `whoAmI`). With the StatLower buff: 3 LocatorShard gores + `Kill()`. Sets `netUpdate`.
    - Then `knockback /= 4` and return. The pellet is **not killed** otherwise.
  - **Ordinary / governed**:
    - Clears `buffImmune` for CursedInferno, Confused, Slow, ShadowFlame, Ichor, Burning2, Frostburn, Poisoned, Venom, Electrified.
    - `AddBuff(Slow, 300)`, `AddBuff(SariaCurse2, 50)`.
    - Hit sound `DD2_WitherBeastDeath` (budgeted). XP +1 (`AwardSariaXp`).
    - Owner: 1 LocatorShard gore (it only appears with the StatLower buff, `Gores/LocatorShard.cs:28`).
    - `knockback /= 4`, then **`Projectile.Kill()` inside ModifyHitNPC**: the hit still lands [I], and the Kill hook sends `Finish(false)`.
- No `OnHitNPC` override on the pellet. The global `FairyProjectile.OnHitNPC` still calls `RequestHit`; it is a no-op for governed pellets and a real source for psychic ones.
- **Knockback**:
  - Ordinary AI forces `knockBack = 10` → 2.5 after /4.
  - Psychic: spawned with 2.5, never reset → 0.625 after /4.
  - Staff: the request value is overwritten to 10 by AI.
- **Damage**:
  - Governed: `account.Damage`, written every update. The value:
    - field hits from a psychic attack: `SourceDamage/3`
    - from an original psychic pellet: its baseline
    - otherwise: `round(p.damage*.2)` (`PsychicPelletSources.cs:32-34`)
    - staff: the requested value
  - Psychic: `max(1, sourceDamage/3)`.
  - No damage-class scaling in the mod.
- **DamageType**: psychic pellets set `DamageClass.Summon` explicitly. Governed and ordinary pellets never set it, so the tML default (`DamageClass.Default`) applies [I].
- **Crits**: the mod has no crit code. The vanilla/tML roll decides (minion/summon or default class typically does not crit in 1.4.3 [I]).
- `MinionShot` / `minion`: whip-tag bonus damage and the other vanilla minion-shot handling in `Projectile.Damage` apply [I].
- **Hit validation path for barrier pellets is not on the pellet**. It is on the *source* hit (`HandleHit`, §1.1). Pellet hits themselves are not validated by the server. They only tell it `Spent` (blocks recovery credit) and `Finish`.

---

## 4. Drawing

### 4.1 PreDraw (LocatorPellet.cs:274-284) [V]
1. `HasOrbitVisual` (client, has `orbitOwner` Saria, and orbit history count > 0) → return false. **Saria draws it** (§4.5).
2. `!NearView(DrawMargin 160)` → return false. The view is the zoom-adjusted screen ± margin, tested against the bounding box of Center plus all non-zero `oldPos` (FastPath.cs:24-47).
3. `LocatorTrailRenderer.TryDrawFlightPellet(this, tailVisuals)` → return false.
4. Fallback: `tailVisuals.Draw` (own `End` → `DrawUserIndexedPrimitives` → `Begin(Deferred, AlphaBlend, DefaultSamplerState, None, Rasterizer, null, GameViewMatrix)`), then `DrawHexagonHeadWithSparks` through `spriteBatch.Draw(MagicPixel)`.

- **Layer**: the normal `Main.DrawProjectiles` pass. No `hide`, no `DrawBehind`, no `DrawScreenCheckFluff` set (default 480) [V for absence].
- Vanilla culls a projectile whose hitbox is outside camera ± fluff before calling PreDraw [I; the mod mirrors that test at `PsychicPelletOrbitVisuals.cs:151-157`]. A tail longer than ~480 px whose head is off-screen is therefore not drawn [I].
- Projectiles draw in slot order [I], which decides pellet-over-pellet overlap.

### 4.2 Tail
- **History** [V]: `TrailCacheLength 30`, `TrailingMode 0` (vanilla shift of `position` into `oldPos[0]` each update [I on exact timing]).
- **Sampling** (`SampleTrail`, LocatorTrailRenderer.cs:114-174):
  - `history[0] = Center`, then each `oldPos + Size/2`.
  - Stop at (0,0), at a jump > 160 px, or at a point > 5000 px from Center. Skip moves < 0.1 px.
  - Spacing `4 * TailDetailDivisor`, where the divisor = clamp(visiblePellets/125, 1, 7) (permanent).
  - Fast mode with >150 visible pellets: spacing ≥ length / max(10, 24000/visible).
  - Coarse spacing also thins history points. Catmull-Rom, 1..12 steps per segment, ≤361 samples.
- `LimitPelletTail` (:205-232, **psychic only**): truncates the tail to `lerp(min(len, 54), len, TailFlightGrowth) * TailRetraction`.
  - `TailRetraction = Smooth((timeLeft−4)/56) * (1 − Smooth(recallFade/10))`
  - `TailFlightGrowth = phase 2 ? Smooth(flightAge/30) : 0` (Orbit.cs:40-42)
- **Geometry**: 9 bands per sample (offsets ±24, ±14, ±6, ±2.4, 0) × taper `lerp(1, .12, p)` × `projectile.scale`. Colour = band colour (pink (255,125,215,0) → purple (145,55,215,0) with |offset|) × strength {0, .07, .22, .48, .7, …} × `(1−p)^1.3` (`Profile.cs:23-34`).
- **Alpha**: `NeedsHookedAlpha` asks `ProjectileLoader.GetAlpha` once per tail. If no hook answers, it uses the default fade `rgb*(255−alpha)/255`, `A − alpha`.
- Screen offset uses `gfxOffY`.
- **Visible only once** `LocatorShimmerVisuals.age ≥ 3` (ticks of `tailVisuals.Update`).
- **Lights**: `AddLight(sample, DeepPink * .22 * (1 − i/n))` every `12/divisor` samples.

### 4.3 LocatorShimmerVisuals for pellets [V] (`{DrawRings = false, DrawCore = false}`, Psychic.cs:33)
`Update` runs per update, but parts of it are per tick:
- `age++` once per tick.
- Every 4–6 ticks, if not culled and `|v|² ≥ .01` and ≥4 trail points: one `PsychicShimmerDust.TrySpawnLoose` next to the trail (positions use `oldPos`, `scale`).
- `EmitOriginalEffects` (psychic pellets only): §2.3.

Rings and core are off for pellets, so `Clear()` is a no-op.

### 4.4 Flight batch [V] (`LocatorTrailRenderer.FlightBatch.cs`)
- A hook on `SpriteBatch.End` (`HookEndpointManager.Add`, :50-55).
- Batching needs the current batch to be begun Deferred, AlphaBlend, no effect, transform == `GameViewMatrix.TransformationMatrix`. Reflection getters read the `SpriteBatch` private fields.
- Tail vertices are written straight into a shared `VertexPositionColor` buffer (≤65532 vertices).
- If other sprites were queued since the last pellet, the batch is `End`ed and restored first. This flushes the earlier pellet geometry and keeps the draw order exact.
- The head is drawn with `captureFlightHead = true`: each head line becomes an untextured quad in the same buffer (`TryDrawFlightHeadLine`).
- Fast mode: 5 atlas quads per head in a separate `VertexPositionColorTexture` buffer, drawn after all tails of the batch with `LinearClamp`.
- Flush: on `SpriteBatch.End`, on overflow, or on state mismatch. It uses `BasicEffect` (VertexColor), AlphaBlend, CullNone, no depth.

### 4.5 Head [V] (LocatorPellet.cs:333-418; atlas variant FastPath.cs partial :18-78)
- `t = Main.GlobalTimeWrappedHourly`. Rotation `t*4.5` (**not** `Projectile.rotation`).
- Radius `8*scale`, line width `1.75*scale`. `hexColor = lerp(DeepPink, HotPink, sin(2.2t)*.5+.5)`.
- Fill: 4 spokes, `MediumPurple*.7*.5`, width ×2.
- Outline: outer `hexColor`, inner `lerp(hex, White, .5)*.9` at .45 width.
- `AddLight(center, hexColor*.65)`.
- Expanding hexagon: `progress = ((600 − timeLeft)*.01) % 1.5`; radius `lerp(r, 2.5r)`; alpha `1 − .8p`. Colour pink→White→MediumPurple. Outline widths .8/.3. `AddLight(center, expandColor*alpha*.4)`.
  - Because it depends on `timeLeft`, it is frozen at 0 while psychic `timeLeft` is pinned.
- All colours go through `LocatorTrailRenderer.ApplyAlpha(Projectile, …)`.
- Atlas mode (`PsychicPelletFastMode.Enabled`): pre-rasterised at scale .5 with 48 expanding frames. **Not pixel-identical** to the line head: the frames are quantised, overlapping lines become union coverage, and filtering differs. The lights are identical.
- The old `greenTriangles` / `DrawGreenLightTriangles` / `DrawTriangleLine` code (:22-32, 286-331) is dead (never called) [V].

### 4.6 Orbit visual (psychic, drawn by Saria) [V]
- `Saria.Draw.cs:257` (back) and `:464` (front) call `DrawPsychicPelletOrbits`. `PsychicPelletGroup.PreDraw` calls `DrawPsychicCursorOrbitIfOffscreen` when Saria herself is culled.
- `PsychicPelletOrbitVisuals.Draw` (Effects/Saria/PsychicPelletOrbitVisuals.cs:83-137):
  - Ends the batch. For each registered pellet, a `DepthTrailCache` built from `OrbitHistory` goes into a `DepthTrailBatch`. Front and back index sets are split on the sign of depth.
  - Restores the batch, then draws each head with `DrawOrbitHead` (same hexagon) in the pass matching `OrbitDepth ≥ 0`.
  - Orbit triangle "dust" are private particles (64 slots), drawn with the vanilla dust texture.
- Updated from `Saria.AI.cs:1961`.

### 4.7 Fields the renderer reads [V]
`Center/position`, `width/height (Size)`, `oldPos[]`, `scale`, `alpha`, `gfxOffY`, `timeLeft` (expanding hexagon, psychic tail retraction), `type` + `ModProjectile` (alpha hook path, profile choice), `velocity` (shimmer emission, culling of emission), `whoAmI/identity/owner` (visual budget emitter state), `active`.

Also the pellet's private state: `psychicPhase`, `flightAge`, `recallFade`, orbit fields.

`ProjectileLoader.GetAlpha` is called with the projectile, which matters for compatibility patches like `LocatorAlphaCompatibility` for AlchemistNPCLite.

### 4.8 Budgets [V]
- `LocatorPelletVisualBudget`: above 100 visible pellets (view ± 96), each pellet's triangles and bolts are thinned to a total of about 100 per update. It uses a per-slot credit, seeded by identity/owner/`whoAmI`. The dust is still created, then deactivated, so the RNG is consumed as before.
- `LocatorHitVisualBudget`: ≤3 hit visuals within 192 px.

---

## 5. Sounds [V] (`LocatorPelletFastPath.AdmitSound`: ≤4 per kind per `GameUpdateCount`, kinds Launch/Hit/Recall, shared across all pellets on that machine)

| Event | Sound | Where | Budgeted |
|---|---|---|---|
| ordinary/governed spawn (first update) | `DD2_SkyDragonsFuryShot` | every machine (no-op on dedServ) | yes + `LocatorPelletSoundPlayback.Begin()` scope |
| psychic launch | same | owner at launch, remotes on first phase-2 update; once (`playedLaunch`) | yes + scope |
| ordinary hit | `DD2_WitherBeastDeath` | hit machine (owner) | yes |
| psychic hit | WitherBeastDeath / `SariaMod/Sounds/AttackHit` / `SariaMod/Sounds/CriticalHit` by `hitCount` | owner | yes |
| psychic hit visual | `DD2_WitherBeastDeath` | every client when `LocatorHitVisual` initialises | **no** |
| recall end (fade 1) | `Item86` | every client | yes |
| group volley | `SariaMod/Sounds/Psychic` | group, not pellet | n/a |

`LocatorPelletSoundPlayback` (Effects/Saria/LocatorPelletSoundPlayback.cs) IL-patches `SoundPlayer.Play_Inner` so that, inside the scope, it walks active sounds with a custom enumerator. This is a performance change only.

---

## 6. Network [V]
- **Governed spawn**:
  1. client sends Hit/StaffPellets packets
  2. server sends Grant (10) to owner only
  3. owner `NewProjectile` → Bind (11)
  4. vanilla `SyncProjectile` (27) to server, carrying extra AI with the account
  5. server `ReceivePellet`/`Register`; vanilla relays 27 to other clients [I]
  6. server `Flush` sends 27 back to owner = ack
  - `PelletAcknowledged` is set on the owner by that ack, and set immediately on other clients.
- Server packet filtering:
  - `HijackGetData` → `PsychicPelletAuthority.BlockNativePacket` (:353-371): drops a client's **KillProjectile** for any bound pellet, and drops `SyncProjectile` unless it is a LocatorPellet carrying extra AI (flag bit 4, i.e. bit index 2) with a current grant.
  - `HijackSendData` (`PsychicFieldAuthority.cs:347-355`): the server never sends 27 for a pellet that is not allowed.
- **netUpdate** sites:
  - field-orbit assignment (LocatorPellet.cs:259)
  - `TryRecallFieldExtra`
  - staff bounce (MP client)
  - `InitializePsychic`, `LaunchPsychic`, `BeginRecall`, `HitPsychic`
  - `SetWaitingOrbit` first assignment (owner)
  - The vanilla `Projectile.Update` sends 27 from the owner when `netUpdate` is set [I].
- **Extra AI layout**:
  1. psychic block (`SendExtraAI`, Psychic.cs:250-260)
  2. account block (Network.cs:29-37): `IsGoverned`, then world, session, ticket, kind, field, damage, canRecover, `ExtraHit`, `ExtraRecalling`, `extraRecallFade`
  3. global extras: `PsychicPelletSourceGlobal` stamp/parent (`PsychicPelletSources.cs:182-188`) and `FairyProjectile` (`TestingStaffDamageOverride`, `FairyProjectile.cs:88-105`)
- **Spent**: owner sends `PelletSpentMessage` (13); SP/server calls `MarkSpent` directly.
- **Finish** (12): owner sends from the Kill hook (`recover = false`) or at the end of recall (`true`). For `true`, a MP client first sends a fresh 27 so the server sees `ExtraRecalling` and the position.
  - The server credits only when the pellet is recalling, not hit, not spent, ≥40 ticks old and within 160 px of the player (:272-281).
- **Retire** (14): broadcast. Every client sets `p.active = false` for the matching pellet without running the Kill hook (Pellets.cs:114-127). The owner credits `StoredPower` when the server flagged credit.
- **Kill sync**:
  - Governed: the native kill from the client is dropped on the server, which deactivates through Finish→Retire. Server housekeeping also retires missing or stale grants.
  - Psychic: ordinary vanilla `KillProjectile` [I].
- **Psychic pellets**: plain vanilla sync. The server validates them only through `IsAllowedPellet`, which needs an `OriginalPsychicPellet` parent proven by `TryOriginalParent`.

---

## 7. Projectile fields and vanilla work relied on

**Set/used [V]**:
- spatial: `width=height=20`, `position/Center`, `velocity`
- lifetime and update: `timeLeft (600)`, `extraUpdates=1`, `numUpdates`
- trail: `oldPos (30, TrailingMode 0)`
- combat flags: `friendly` (toggled), `penetrate` (1/−1), `usesLocalNPCImmunity`, `localNPCHitCooldown` (7/−1), `minion`, `minionSlots 0`, `tileCollide=false`, `ignoreWater=true`
- network: `netImportant`, `netUpdate`
- damage: `damage/originalDamage`, `knockBack`, `DamageType` (psychic)
- drawing: `scale`, `alpha`, `rotation` (written, never drawn), `gfxOffY` (read)
- identity: `owner`, `identity`, `whoAmI`, `type`, `active`
- `ai[0..1]` (field orbit)
- `Main.projFrames = 1`
- hooks: `ShouldUpdatePosition`, `CanDamage`, `CanCutTiles`, `MinionContactDamage`, `ModifyHitNPC`, `PreDraw`, `PostAI`, `Kill`, `OnSpawn`, `Send/ReceiveExtraAI`
- global hooks on every pellet: `PsychicPelletSourceGlobal` (OnSpawn stamp/register, Send/Receive, Kill → `Retire`), `FairyProjectile` (OnSpawn, AI, PostAI, CanHitNPC, ModifyHitNPC, OnHitNPC, Send/Receive)
- probably also `DerpyRodGlobalProjectile`, `SariaSentryGlobalProjectile`, `SariaAttackAttachmentGlobalProjectile` (from an older snapshot, not re-verified)

**Vanilla `Projectile.Update` per update [I unless noted]**:
- the `numUpdates` loop (2 iterations)
- `playerImmune` decrement
- `localNPCImmunity` decrement over all NPCs
- `ProjectileLoader` PreAI/AI/PostAI for every GlobalProjectile
- `VanillaAI` → returns at once for `aiStyle 0` (mod IL patch, `LocatorPelletVanillaAI.cs:53-67`) [V]
- water/lava checks (subject to `ignoreWater`)
- `HandleMovement` = `position += velocity` (no tile collision)
- `Damage()` on the owner: `CanDamage` gate, then the per-NPC loop. `LocatorPelletCollision` patches skip empty hook loops in `NPCLoader.CanBeHitByProjectile`, `PlayerLoader.CanHitNPCWithProj` and `ProjectileLoader.Colliding`, and give mod `aiStyle 0` types a fast path in `Projectile.Colliding` [V patches exist]
- `CutTiles` (disabled)
- `oldPos` shift
- `timeLeft--` → `Kill` at 0
- netUpdate send
- `LocatorPelletDefaults` IL-patches `Projectile.SetDefaults` to skip the vanilla type-comparison chain for mod types [V].

---

## 8. Assessment for a struct swarm

**Pure data, easy to port**:
- Ordinary flight: startup slowdown, separation rule, homing, field-orbit maths, timers, the recall `Approach`, fade, staff bounce. All are float/Vector2 maths over position, velocity, timeLeft and a few ints.
- `ChaseTarget`, `MayReachNpc`, `TouchesNpc`, `AdmitSound`, `NearView` are already static helpers. They take a Projectile today, but only read position, size, velocity, `whoAmI` and `numUpdates`.
- Head and tail drawing maths. It only needs Center, `oldPos`-like history, scale, alpha, `timeLeft` and `gfxOffY`. A 30-entry ring buffer per pellet replaces `oldPos`.
- Account data: already a readonly struct.

**Needs special care**:
1. **Hit pipeline.** Vanilla `Projectile.Damage` gives the swarm, for free: the `CanDamage` gate, per-NPC immunity, `StrikeNPC` with crit/knockback/whip tags, `ModifyHitNPC`/`OnHitNPC` for all globals and other mods, PvP, and MP hit sync (NPC damage packets). A swarm must call `NPC.StrikeNPC` itself (and in MP `NetMessage.SendData(28…)`) [I]. It must also reproduce Kill-on-hit (`penetrate 1`) and psychic multi-hit with per-NPC once-only immunity, plus `ApplyDebuffs`/buff packets and XP. Global hooks such as `FairyProjectile.OnHitNPC` → `RequestHit` must not be lost. For psychic pellets this is the barrier bonus source, and `PsychicPelletSources` keys sources on (owner, session, stamp) plus projectile identity and type.
2. **Netcode identity.** Accounts commit a projectile slot and identity (`TryCommit`, `Bind`, `ReceivePellet`, `Exact`). The ack is a vanilla `SyncProjectile`. `BlockNativePacket` and `HijackSendData` filter native packets. Retire deactivates projectiles by scanning `Main.projectile`. All of this needs a swarm-side id instead of a slot or identity.
3. **Psychic pellets are external state of other projectiles.** `PsychicPelletGroup` stores identities and slots, `GetMember` scans `Main.projectile`, and it writes `Projectile.Center`/`velocity` directly. The orbit visual registry stores `LocatorPellet` refs. `FillAutomaticReserve` uses a pellet as an `EntitySource_Parent`. `PsychicPelletSourceGlobal` provenance uses `EntitySource_Parent`.
4. **Separation counts every same-owner projectile**, not only pellets: a swarm needs both swarm and `Main.projectile` neighbours. `TargetSearchInterval` and `VisiblePellets` count `LocatorPellet` projectiles, so swarm counts must be added.
5. **Rendering hooks**: the flight batch depends on running inside `Main.DrawProjectiles` with a Deferred/AlphaBlend batch and on draw order relative to other sprites. The alpha path calls `ProjectileLoader.GetAlpha(projectile, …)`, so other mods' alpha hooks cannot be called without a Projectile. Vanilla culling with fluff 480 must be reproduced. Saria's depth passes depend on pellet refs.
6. **Order-sensitive RNG and sound**: identical visuals need the same `Main.rand` draw order (triangle, lightning, shimmer). Sound and visual budgets count per tick across all pellets.
7. **timeLeft/numUpdates semantics**: two sub-updates per tick, tick-only blocks (`numUpdates == 0`), `age` per tick, and `timeLeft == 600` on the first AI.
