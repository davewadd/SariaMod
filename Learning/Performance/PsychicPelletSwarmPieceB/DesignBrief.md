# Psychic pellet swarm, piece B: design brief (2026-11-01)

Project: SariaMod, tModLoader 1.4.3 (FNA, C# / .NET 6), branch `DavidAdditions`, local commits only.
Status: **draft, waiting for David's approval.** Nothing in this brief is built yet.

Read first:
- `Learning/Performance/PsychicPelletSwarmPieceA/OmegaShenronLedger.md` (invariants I1 to I12, rejected ideas).
- `Learning/Performance/PsychicPelletSwarmPieceA/DesignBrief.md` (piece A, the single player swarm).
- Sources this brief was written against (2026-11-01, after ad53d31):
  `Items/Strange/PsychicPelletSwarm*.cs`, `Effects/Saria/PsychicPelletSwarm.Draw.cs`,
  `Netcode/PsychicPelletAuthority.cs`, `Netcode/PsychicFieldNetworking.Pellets.cs`,
  `Netcode/LocatorPellet.Network.cs`, `Items/Strange/LocatorPellet*.cs`, `Items/Strange/PsychicPelletAccounts.cs`.

## Goal
David's rule (2026-11-01): every performance fix must also work in multiplayer. Piece A made 1000 governed
pellets cheap in single player (about 33 fps on the projectile path vs 53 to 58 fps on the swarm, recordings
20261031-161859 and 20261031-170349). In multiplayer every governed pellet is still a real, synced
`LocatorPellet` projectile, so a server, the owner and every other client each run two full vanilla updates per
pellet per tick, and the pellets fill the shared 1000-slot projectile pool for everyone.

Piece B makes the swarm the pellet path in multiplayer too, with gameplay the same as the multiplayer
projectile path, except for the named changes at the end.

## How multiplayer pellets work today (the baseline)
Read from the code, not assumed:
1. **Grant.** The server owns the accounts. A hit (`HandleHit`) or a staff use (`HandleStaff`) reserves an
   account and calls `Issue`, which sends one `PelletGrantMessage` (subtype 10) per pellet to the owner.
2. **Spawn.** The owner's `ReceivePelletGrant` calls `SpawnLocally`. A Psychic-form Saria takes barrier pellets
   into her attack group (`TrySpawnInAttackGroup`, ad53d31); otherwise the owner calls `NewProjectile`.
   `OnSpawn` → `InitializeLocal` sends `PelletBindMessage` (ticket, identity), and vanilla `NewProjectile` sends
   `SyncProjectile` (message 27) with the account in `SendExtraAI`.
3. **Server copy.** The server receives message 27, runs `ReadAccount` → `ReceivePellet` → `Register` (commits
   the account to the projectile slot), and then **simulates the pellet every tick** (two vanilla updates).
   `Update` retires any grant whose projectile is missing for 120 ticks. `Flush` sends message 27 back to the
   owner once (acknowledgement); until then the owner's pellet cannot hit (`CanDamage`, `PelletAcknowledged`),
   and an unacknowledged pellet dies after 600 ticks.
4. **Other clients.** The server relays message 27 to every other client, which then simulates its own copy
   (targeting and separation run locally against its own NPC copies). Corrections arrive only when the owner
   sets `netUpdate`: a new barrier orbit (`OrbitFieldClockwise`), recall start (`TryRecallFieldExtra`), and every
   Testing Staff "Keep on screen" bounce. There is no periodic position sync.
5. **Hits** run only on the owner (vanilla `Projectile.Damage` only hits NPCs for `owner == Main.myPlayer`).
   `ModifyHitNPC` sends `PelletSpentMessage` (13); the kill reaches `FinishExtra` → `PelletFinishMessage` (12).
   Vanilla's `KillProjectile` packet for governed pellets is blocked (`BlockNativePacket`).
6. **End.** Server `Finish` → `Retire` releases the account and broadcasts `PelletRetireMessage` (14) to all
   clients, which deactivate their copy and credit StoredPower on the owner. Recovery credit is checked against
   the server's own copy (recalling, not hit, within 160 px of the player, age 40+), refreshed by the extra
   message 27 the owner sends with `Finish(recover: true)`.
7. **Joining.** Pellets are `netImportant`, so a player who joins gets every live pellet with the world.

## Scope of piece B
- Multiplayer only. **Single player stays byte-for-byte as it is** (same code path, same carrier, same tests).
- Governed pellets only (Testing Staff `Ordinary`, barrier `FieldExtra`, `PsychicBonus`), as in piece A.
- **Psychic-form Saria:** barrier and bonus pellets that join her attack group stay real projectiles on the
  existing projectile path (bind, message 27, server copy, attack-group behaviour). `SpawnLocally` already
  checks `TrySpawnInAttackGroup` before the swarm; that order is kept and covered by a test.
- Saria's own attack pellets (`psychicPhase != 0`) are untouched (I6).
- `PsychicPelletSwarm.ForceProjectilePellets` keeps working in multiplayer, so the projectile path stays
  available for tests and as a fallback.

## Design

### 1. Who simulates: the owner's client
The owner's client runs the real record, exactly as in single player: targeting, recall, orbit, staff bounce,
hits through the stand-in, strike budget. This is the same authority split as today, where only the owner's
copy can hit and only the owner starts a recall or finishes a pellet.

- **The server does not simulate governed pellets at all.** It keeps only the grant and the account, and learns
  about each record from the owner's packets. Today the server runs the full pellet AI (about 2.4 ms for 1000
  swarm pellets in single player, far more as projectiles) only to prove the projectile still exists; that
  proof moves to the owner's end report plus a time limit (section 3).
- **Other clients** run a **replica**: a swarm record flagged remote, updated by the same code with the
  owner-only steps already gated off (`TryRecallFieldExtra`, `FinishExtra`, `KeepStaffPelletOnScreen` and hits
  all require `Owner == Main.myPlayer`). This matches what other clients do today with their projectile copy.
- Why not server simulation: the server would need to send positions for every pellet every few ticks for
  other clients to draw them, which costs far more bandwidth than today; and hits would move from the owner to
  the server, a gameplay change (hit timing and feel under lag). The owner-simulated split keeps today's feel.

### 2. Spawn: grant, swarm bind, acknowledgement, relay
1. Grant: unchanged (`Issue` → subtype 10). **New: grant runs.** A staff use reserves up to 999 accounts with
   the same position, velocity, damage and knockback and consecutive tickets. Those are sent as one
   `PelletGrantRunMessage` (first ticket, count, shared fields) instead of 999 packets. The owner expands the run
   into ordinary grants. Barrier and bonus grants stay one per packet (each has its own position). This also
   helps the projectile path (attack-group grants).
2. Owner: `SpawnLocally` → attack group first (unchanged) → `UsesSwarm` (now true in multiplayer clients) →
   `SpawnInSwarm`. In multiplayer it does not commit locally (the owner has no accounts). It stores the handle
   on its local grant (`localPellets`), marks the record **unacknowledged**, and queues the ticket for a
   `PelletSwarmBindMessage` that is flushed once per tick (ticket runs, so a staff volley is one short entry).
3. Server: for each bound ticket, checks the grant (owner, session, pending, reservation lifetime, as `Bind`
   does) and commits with `TryCommitSwarm`, using the **account's own table index** as the swarm slot (unique
   across all owners; the owner's local slot is not, two owners can both use slot 0) and the owner's handle as
   the identity. The grant is marked `RemoteSwarm`.
4. Server → owner: `PelletSwarmAckMessage` (ticket runs, once per tick). The owner marks those records
   acknowledged. Same rule as today: an unacknowledged record cannot hit, and dies after 600 ticks.
5. Server → every other client: `PelletSwarmSpawnMessage`, once per tick, built from the server's own grant
   (owner, ticket, kind, position, velocity), in runs where consecutive tickets share position and velocity.
   The owner's bind carries no positions, so a client cannot make the server relay a made-up pellet.
6. Other clients create a replica with `timeLeft` 600 at the granted position, so it plays the launch sound
   (through `AdmitSound`) and starts its startup spin like today's remote copy.
7. Attack-group grants never send a swarm bind; they bind as projectiles, exactly as today.

### 3. Liveness and the authority (server)
- `Exact(grant)` for a `RemoteSwarm` grant: true while the owner's session is current and the grant is younger
  than a backstop limit. Pellets live at most 600 updates (300 ticks) unless recalling, and a recall reaches the
  player within a few ticks (`PsychicPelletGroup.Approach` closes 35% of the distance per tick), so the backstop
  is **900 ticks**. Hitting the backstop is counted (a diagnostics counter), because it means an owner failed to
  report an end.
- The owner **must report every end**: hit, timeout, owner dead, recall finished, out of world, and a local
  removal. Today the out-of-world release relies on the server's 120-tick missing check; in multiplayer it
  sends an end report instead.
- Owner disconnect: the session stops being current and `Update` retires every grant of that owner (unchanged).
- Caps: the 105 natural and 1000 staff caps still come only from the server's accounts (I2). The server's
  "no pellets while all 1000 projectile slots are used" rule (`HandleHit`, `HandleStaff`) stays as it is.

### 4. Hits, spending and recovery
- Hits: owner only, through the existing stand-in and vanilla `Projectile.Damage`, which in multiplayer sends
  the normal NPC strike packet. The strike budget (32 per tick per owner) and the swept box carry over from
  piece A. `LocatorPellet.ModifyHitNPC` on the stand-in still sends `PelletSpentMessage`, as today.
- End reports: the swarm's `FinishExtra` goes through the network in multiplayer. Ends are batched into one
  `PelletSwarmEndMessage` per tick: ticket and a recover flag, plus the record's centre when recovering.
- Recovery credit (server `Finish`): for a `RemoteSwarm` grant the server checks the reported centre against its
  own copy of the player's position (within 160 px), the age (40+ ticks), `CanRecover` and not spent. Today the
  same facts come from the owner's message 27 (the recalling flag and the position are the owner's word in both
  cases), so the trust level is unchanged. `localPellets` on the owner keeps its `Spent` flag for the credit
  check in `ReceivePelletRetirement`, as today.
- Retirement: the existing broadcast (subtype 14) also ends replicas: clients look up `(owner, ticket)` in a
  preallocated ticket → slot table. **New: retirement runs.** Retirements are batched per tick into one
  broadcast; the batch is always flushed before any grant packet so a client never sees a new grant before the
  end of the one it replaces.

### 5. How other players see the pellets
- Replicas run the swarm update (same targeting, separation, orbit and visuals) against the client's own NPCs,
  as today's remote projectile copies do. No periodic position stream, same as today.
- Corrections are sent at the moments the owner sets `netUpdate` today, batched per tick in one
  `PelletSwarmEventMessage` (owner → server → others):
  - **Recall start:** ticket, position. The replica enters the recall (fade, sound, flash) like today's copy.
  - **New barrier orbit:** ticket, position, velocity, orbit radius. Today this is a full message 27.
  - **Keep on screen:** instead of one correction per bounce (today a full message 27 per bounce per pellet),
    the owner sends its keep-on-screen rectangle when it changes, and replicas of that owner's staff pellets
    bounce off it with the same rule. A bounce then costs nothing on the network.
- Drawing: single player keeps the carrier projectile. **Multiplayer cannot use the carrier**: a client-local
  projectile with owner 255 can be matched and overwritten by a world projectile the server sends with the same
  identity (vanilla matches message 27 by owner and identity), and owner = me would sync it. In multiplayer the
  swarm draws from an `On.Terraria.Main.DrawProjectiles` hook right after the vanilla call, in a batch begun with
  the same state the carrier draws in (Deferred, AlphaBlend, the game view matrix). The draw code itself
  (`PsychicPelletSwarm.Draw`) is shared; only the entry point differs.
- Replica capacity: the world can hold at most 1105 governed pellets (105 + 1000), the swarm size, so owned
  records plus replicas fit. Lag can briefly overlap an end and a new spawn; if an owner's own spawn finds the
  swarm full, the oldest replica is dropped (replicas are visual only). Owned records are never dropped.

### 6. Players joining mid-volley
Today a joining player receives every live pellet. With no server simulation, the server knows only where each
pellet started. Two options:
- **(a) Recommended:** a joining player sees only pellets spawned after they join. Governed pellets live about
  5 seconds, so at most one volley is missing on their screen. Gameplay and accounts are unaffected (hits and
  credit happen on the owner and the server).
- (b) The server asks each owner to send a one-time snapshot of its live records (position, velocity,
  timeLeft, recall state) for the new player. About 30 bytes per pellet once; more code (a request and a
  snapshot message).

### 7. Packet budget
Estimates from the message layouts in the code (bytes include the 3-byte packet header; message 27 for a
governed pellet is about 140 bytes: 25 base, about 10 of damage/knockback/UUID, 59 of LocatorPellet extra AI,
38 of account, plus globals). Four players, one owner.

| Per pellet | Today (projectile) | Piece B (swarm) |
|---|---|---|
| Grant (server → owner) | 60 | 60 for a barrier pellet; a staff volley is one run (about 55 for all) |
| Bind (owner → server) | 30 | 8 per ticket, batched; a staff volley is one run |
| Spawn copy (owner → server) | 140 | 0 |
| Relay to 3 other clients | 3 × 140 = 420 | 3 × 26 = 78 per barrier pellet; a staff volley is one run per client |
| Acknowledgement (server → owner) | 140 | 8, batched; a staff volley is one run |
| End (owner → server) | 31 (+140 when recovering) | 9 (17 when recovering), batched |
| Retirement (to 4 clients) | 4 × 26 = 104 | 4 × 9 = 36, batched |
| Orbit / recall correction | 140 + 3 × 140 each | about 30 + 3 × 30 each |
| Keep-on-screen bounce | 140 + 3 × 140 each | 0 (one rectangle per owner when it changes) |
| **Total, barrier pellet, no corrections** | **about 925** | **about 200** |
| **1000-pellet staff volley** | **about 925 KB, about 5000 packets in the spawn tick** | **about 45 KB, a handful of packets per tick** |

Also gone: the server's per-pellet simulation, every client's per-pellet projectile updates, and 1000 pellets
filling the shared projectile pool (in multiplayer the pool is shared by all players, so a full staff volley
today blocks everyone's projectiles).

### 8. New packets (packet 253; subtypes 0 to 20 are taken)
| Subtype | Name | Direction | Contents |
|---|---|---|---|
| 21 | `PelletGrantRunMessage` | server → owner | world, session, first ticket, count, kind, field, damage, recover, position, velocity, knockback |
| 22 | `PelletSwarmBindMessage` | owner → server | world, session, ticket runs (first, count) with each ticket's handle |
| 23 | `PelletSwarmAckMessage` | server → owner | world, session, ticket runs |
| 24 | `PelletSwarmSpawnMessage` | server → others | world, owner, runs of (first ticket, count, kind, position, velocity) |
| 25 | `PelletSwarmEventMessage` | owner → server → others | recall starts, orbit corrections, keep-on-screen rectangle |
| 26 | `PelletSwarmEndMessage` | owner → server | ticket, recover, centre if recovering |
| 27 | `PelletRetireRunMessage` | server → all | world, runs of (owner, session, ticket, credit) |
Every receiver validates world, session, owner and finiteness like the existing handlers, and every batch has
a size limit (as `MaximumHitBatch` does).

### 9. Counters
Appended only (I9): "Swarm replicas" (gauge), "Swarm network bytes sent" and "Swarm network bytes received"
(per-tick sums, set as gauges), "Swarm backstop retirements" (event).

## Build steps (each one builds, keeps single player identical, and passes the harnesses)
1. Storage: record flags (owned / replica, acknowledged), ticket → slot table, replica eviction; the server never
   holds records; `UpdateSwarm` stops resetting in multiplayer.
2. Owner path: multiplayer `SpawnInSwarm`, bind batch, acknowledgement gate and 600-tick limit, end batch, end
   reports for every removal.
3. Server path: swarm bind, `RemoteSwarm` grants, `Exact` with the 900-tick backstop, recovery credit from the
   end report, acknowledgement and spawn relay batches in `Flush`.
4. Replicas: spawn relay, event corrections, keep-on-screen rectangle, retirement ends replicas.
5. Multiplayer draw hook.
6. Grant runs and retirement runs.
7. Turn on: `UsesSwarm => Main.netMode != NetmodeID.Server && !ForceProjectilePellets` (the server never spawns).

## Test plan
Harnesses: `Tests/PsychicFieldRuntimeHarness.csproj` (contains `PsychicPelletRuntimeTests`,
`PsychicFieldStaffRuntimeTests`, `TestingStaffSceneRuntimeTests`) and `Tests/SariaLinkCableRuntimeHarness.csproj`
(contains `SariaBarrierMultiplayerRuntimeTests`, `PsychicAttackRuntimeTests`). They switch `Main.netMode` inside
one process and feed packets through `SariaMod.HandlePacket`; `SariaBarrierShotMultiplayerRuntimeTests` shows
how to capture `ModPacket.Send`. Build the mod first; run harnesses one at a time (shared `Tests/obj`).

New `Tests/PsychicPelletSwarmNetworkTests.cs` (in `PsychicFieldRuntimeHarness`), playing server, owner (player
0) and a watcher (player 1) by switching `netMode`/`myPlayer` and passing captured packets between them:
1. Barrier hit: server grant → owner record (unacknowledged, cannot hit) → bind → server commit → ack → owner can
   hit; watcher gets one replica at the grant position.
2. Staff volley of 999: one grant run, one bind run, one ack run, one spawn run per watcher; 999 records and 999
   replicas; accounts StaffCount 999; no projectiles created.
3. Hit: owner strike → spent + end → server retire → owner and watcher both lose the record; accounts released
   exactly once.
4. Recovery: recall start reaches the watcher; recover end within 160 px credits StoredPower once; outside
   160 px or spent gives none.
5. Psychic-form Saria: a barrier grant joins her attack group as a projectile, sends a projectile bind and no
   swarm bind.
6. Liveness: no end report → server retires at 900 ticks; owner disconnect → all retired; out-of-world removal
   sends an end.
7. Hostile packets: wrong world/session/owner, unknown ticket, a bind for another owner's ticket, oversized
   batches, non-finite values are all rejected; a bind cannot make the server relay a position it did not grant.
8. Capacity: replicas plus records never exceed 1105; an owned spawn into a full swarm drops a replica.
9. `ForceProjectilePellets` in multiplayer still runs today's projectile path (the existing
   `PelletNetworkRules` tests keep passing unchanged).
10. Single player: every existing swarm and pellet test passes unchanged.

Manual server test for David afterwards: listed in the final report (two clients on one server, barrier fight,
staff volley of 999, Psychic-form Saria, joining mid-volley, one client leaving mid-volley).

## Deliberate changes (need David's OK)
Multiplayer swarm pellets follow the single player swarm rules David already accepted (swept box, strike
budget, shape and sparkle limits, global projectile hooks no longer run on pellets). On top of those:
1. The server no longer simulates governed pellets; it trusts the owner's end report plus a 900-tick limit.
2. Joining mid-volley: option (a) or (b) above.
3. Multiplayer draw order: swarm pellets draw right after all projectiles instead of at a carrier's slot.
4. Keep-on-screen replicas bounce off the owner's rectangle instead of receiving each bounce.
5. Under lag, a replica may be dropped to make room for an owned pellet (visual only).
6. Grants and retirements of a staff volley arrive as runs (same content, fewer packets).

## Invariants (from the ledger)
- I1: commits stay unique (swarm commits use the account index as slot and the owner's handle as identity).
- I2: the 105 and 1000 caps come only from the server's accounts.
- I3/I4: every replica and record requests its launch sound through `AdmitSound`.
- I5: no governed record exists without a server grant; replicas only from the server's relay.
- I6: attack pellets untouched; attack-group barrier pellets stay projectiles.
- I7: DEBUG right-click packet inspector untouched.
- I8: no projectile slot is taken; replica eviction only touches swarm replicas.
- I9: counters appended only.
- I10: gameplay in `Items/Strange/` and `Netcode/`, draw in `Effects/Saria/`, diagnostics in `Performance/Calls/`.
- I12: single player fingerprint unchanged; every multiplayer difference is named above.
