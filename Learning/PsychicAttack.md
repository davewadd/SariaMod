# Psychic base attack

October 16, 2026. This replaces Saria's neutral locator volleys with the requested
enemy-centered Psychic sequence. The charged Psychic Field keeps its gameplay.
Work remained with one agent, following the user's request.

## Behavior

- Psychic forms for 18 ticks, holds for 90, contracts for 18, then hits once for
  four sixths of the source damage. Its target-sized hitbox has a six-pixel margin.
  The windup sets affected non-boss enemies' vertical velocity to -0.2 without
  changing horizontal velocity. Hits apply Slow, Confused and SariaCurse2.
- Psychic Upgrade 1 retains its existing field capacity. Upgrade 2 changes the
  base batch from three pellets to five. Upgrade 3 enables nearby collateral;
  each additional enemy hit adds one pellet, up to ten in a batch.
- Pellets form a rotating circle around the victim, then move together to the
  cursor or Saria. Waiting and returning pellets cannot damage enemies. Normal
  mode spends the next attack releasing the group. Right hold releases it while
  starting the next Psychic. Shots are spaced 48 ticks apart.
- Starting right hold stops the waiting volley and brings it to Saria. It waits
  for the incoming batch and another attack before firing. Shots already in
  flight continue. Explicit minion targeting overrides nearest-to-cursor aiming.
- Missed or targetless pellets return, shrink and fade for 12 ticks with the
  heal-bubble pop sound, then become numeric stored power. The reserve is capped
  at 50 per Saria. New batches use available reserve to fill up to ten waiting
  slots, carrying the remainder forward. The reserve ends when that Saria ends.
- Traveling pellets retain piercing, post-hit deceleration/gravity, original
  hit sounds and Overcharged/StatLower hit interactions. Charged-field pellets
  retain their separate original behavior.

## Visuals and recording

Psychic reuses the existing shimmer texture and barrier particle system, with
pink/purple hexagons, a darker inner ring, a shimmer core and one shimmer diamond.
It has no tail. LocatorPellet uses the shared continuous tail with an outer glow
and sparse loose shimmers. Original small dust triangles and lightning remain;
the unwanted large light triangles are not drawn. No sprite assets were added.

The existing PERF recorder covers body, group and pellet updates, shared visual
and tail work, live counts, stored pellets, batch creation, firing, regrouping
and recovery. Required probes are in Performance/Calls. Disposable test logs and
GPU renders are in Performance/Temporary and are removed after verification.

## Verification notes

The runtime fixture exercises the actual Projectile.Damage/NPC.StrikeNPC path,
including collateral collision and debuffs, plus reserve arithmetic, firing
cadence, harmless phases, regrouping, targeting and multiplayer snapshots.
The headless fixture must supply a no-op combat text renderer and initialize
BuffLoader's NPC reapplication hook array, as the other native-damage fixtures
do. Missing these caused fixture exceptions, not gameplay failures. Do not
bypass the native damage path to avoid those fixture requirements.

The Testing Staff catalog grew from 16 to 17 entries, appending Psychic without
shifting existing saved choices. Update catalog-size expectations when adding
entries. The source tree contains mixed encodings; targeted byte-preserving
edits are required in older files instead of converting the entire tree to UTF-8.

Verification completed:

- `dotnet restore SariaMod.csproj` using the local NuGet cache, then
  `dotnet build SariaMod.csproj --no-restore`: 0 errors, 117 existing warnings.
- Psychic runtime filter: 115 checks, including actual engine burst damage,
  upgrade-gated collateral, no repeated burst hits and synchronized recall.
- Locator runtime filter: 686,332 checks covering native shimmer spacing,
  independent rotation, original effects and Testing Staff counts up to 950.
- Performance harness: 443 registry/scope/export checks, 83 boundary/entity/writer
  checks and 22 automatic slowdown checks. New event counters were added to the
  registry fixture's expected rate list; stored/live counts remain gauges.
- Progression/lifecycle protocol harness: 306 checks, including both new upgrade
  bits in the existing eight-byte payload.
- GPU fixture: 30 Psychic size/phase renders, plus 120 existing tail/ring checks.
  Inspected collapse, burst fade and tail glow; the body disappears completely
  by tick 146. These rendered files are disposable diagnostics, not mod assets.

The verified package was installed into
`tModLoader-1.4.3/Mods/SariaMod.tmod`, with matching SHA256
`3AA9E91321B5B34CCEF97E03031D9A895C0C88DE003D3557103984396AEECD28`.
The previous package is retained at
`Performance/Temporary/Builds/PsychicAttack/SariaMod-before-psychic-attack.tmod`.
Task logs, GPU renders and the two profiler fixtures were removed after checking.
In-game appearance and multiplayer play still require a live game session;
fixture renders and packet round-trips are not that verification.

## October 16 correction after Screenshot (481)

The first installed implementation failed in the game. The screenshot showed
screen-wide pink bars, and manual Ztarget attacks stopped when no NPC existed.
These were implementation regressions, not changes requested by the user.

The hexagon renderer supplied a null source rectangle while scaling Terraria's
MagicPixel texture as if it were one pixel. Loading the installed asset in the
GPU fixture showed that it is 1 by 1000 pixels. The old one-pixel substitute hid
the bug. With the actual asset, the previous renderer produced 102,428 colored
pixels outside the intended footprint in the first checked frame. Both hexagon
passes now sample an explicit 1 by 1 source rectangle. The render fixture uses
the real installed XNB and checks bounds, not merely whether pixels were drawn.

The new NPC selection ran after the existing Ztarget priority and overwrote it.
Base targeting now preserves a manual marker and runs before the existing
weakness/sneeze and transformation suppression. Charged attacks bypass the new
base-volley gate. Manual frame 44 casts Psychic at Ztarget even without an enemy;
charged frame 49 still dispatches the original charged-field release.

Psychic can start independently at a point. On creation it checks the normal
42-pixel footprint against enemy bounds. An enemy in that footprint triggers
the existing enemy-sized attack. An empty cast forms at its normal 48-pixel
body size, holds for 90 ticks after formation, then fades for 20 ticks without
an implosion, impact, damage or pellets. Losing an already acquired victim also
fades the visual instead of deleting it. Empty/fade state is synchronized.

Testing Staff Psychic always starts at the cursor, independently of shoot speed
or whether Saria/NPCs exist. A display-order mapping puts it immediately after
the three locator choices without changing saved selection identities or the
barrier-shot indexes. Drawing, clicking and cycling use that same order.

The corrected build has 0 errors and 117 existing warnings. The Psychic runtime
fixture passes 129 checks, including actual empty-manual animation, native hits,
target loss and charged release. The real-texture GPU fixture passes 80 checks
over 37 renders, including constant-size empty fading and complete disappearance.
The initial GPU fixture edit also needed an explicit Psychic type alias because
the projectile and existing dust share that name; this affected only the test
compilation. No new image assets were created.

Locator and Testing Staff regressions pass 686,335 assertions, including the
new menu row mapping and independent cursor spawn. Installed package SHA256:
`99CF9725AA27B7DDB539935E2555F3931FC6218D4B97489E7FDDD211141DE469`.
The installed file was verified against the staged package. The immediate prior
package is backed up in `Performance/Temporary/Builds/PsychicFix/`. Temporary
reproduction logs and render outputs were removed after verification. This
correction has not yet been checked during live gameplay.

## Damage and StoredPower correction

The spawned Psychic body and new grouped pellets had not initialized the source
damage used by Terraria. The original runtime fixture incorrectly assigned
originalDamage automatically in its projectile factory and therefore concealed
the problem. Inspection of the installed engine and a native minion-update
fixture reproduced a pellet falling to damage 0 with originalDamage 0.

Psychic now captures its unscaled source damage on spawn and synchronizes that
value. Its burst uses four sixths of that source. Grouped pellets initialize
originalDamage, retain the existing one-third source damage, and restore their
cached value after the engine's minion calculation on owners and observers.
Their cached damage is included in extra AI. Charged-field pellets keep their
existing separate behavior. The Psychic damage information display also uses
four sixths instead of its previous three-quarter value.

The updated fixture leaves originalDamage at zero on projectile creation, as
the installed engine does, then invokes OnSpawn. It tests an actual minion
update and native NPC hits. After the correction, a source damage of 60 produces
a Psychic burst base of 40 and pellet base of 20. Two native pellet hits dealt
21 and 22 after Terraria's ordinary damage variation; waiting pellets dealt no
damage and the same pellet could pierce a second enemy without repeatedly
damaging the first. The synchronized cache is tested with an observer's native
originalDamage deliberately set to zero.

`UI/StoredPower.cs` adds the requested StoredPower information display. It reads
the local player's actual Saria reserve, appears whenever Saria is active,
including at zero, and uses the standard InfoDisplay inventory hide/show toggle.
It reuses the existing Saria damage icon, adding no images. The shimmer render
fixture now runs actual native dust updates before drawing, so native particle
visibility is checked as well as the body artwork.

The build passed with 0 errors and 117 existing warnings. Verification passed
141 Psychic damage/gameplay/display checks, 88 native-dust/render checks over
37 frames, and 686,335 shared locator/Testing Staff regressions. The headless
dust fixture additionally needed the RGB Lighting.AddLight overload suppressed;
its first run stopped at the uninitialized world lighting service, before the
particle checks. No gameplay particle logic was changed to bypass that fixture
requirement.

Tested staged package SHA256:
`7B7CD73C573A55B6A0D1AA7F447F101F1CCC6370DD2941F050A188CE02C810C1`.
Installation completed after the user closed tModLoader. The installed package
matches the tested SHA256 above. Windows initially blocked replacement while
the game held the mod file open. The prior installed package is retained in
`Performance/Temporary/Builds/PsychicDamage/`. The temporary native inspection
helper was restored, and task reproduction logs and GPU output were removed.
Live gameplay verification remains separate from these engine and render tests.

## Unused pellet linger

Unused grouped pellets now keep their harmless rotating formation for 180 ticks
(three seconds) after no eligible enemies remain. The timer starts after an
incoming formation has gathered. Firing pauses while targetless, including
while an incoming batch is still traveling. An enemy returning during the
window resets the timer and allows an existing volley to resume. A new batch
also resets the timer.

After the full window, the pellets follow the existing return and fade sequence;
only completing that sequence credits StoredPower. The linger timer is included
in group snapshots for multiplayer. The focused runtime fixture checks continued
rotation, harmless waiting, no early storage, target return, a fresh timeout,
incoming batches and snapshot round-tripping.

Verified with a build (0 errors, 117 existing warnings) and 147 focused runtime
assertions. Installed package SHA256:
`6C54F1BD0D41675A6E71F537813A2F5348B18D950B52194DD9CCF9AE4CABA8F4`.
The installed file matched the tested package. The prior package is backed up
in `Performance/Temporary/Builds/PsychicLinger/`. Task logs were removed after
verification. The new duration has not been evaluated during live gameplay.

## StoredPower persistence and faster Psychic pacing

StoredPower now belongs to FairyPlayer and saves in the character's StoredPower
tag, clamped to 0 through 50. Older characters without the tag start at zero.
Saria's existing reserve property delegates to that value, so summoning a fresh
Saria uses the restored reserve. The HUD reads it directly. Progression snapshots
now include the reserve as a ninth payload byte and send reserve changes without
waiting for the XP cooldown. The packet inspector includes that byte. Pellet
group snapshots no longer carry a separate reserve that could overwrite a newer
player snapshot. Performance totals count a shared reserve once per owner.

Neutral Psychic releases on animation frame 48 instead of 44. Formation is now
12 ticks, the hold is 45 ticks, and implosion is 12 ticks, placing the hit at tick
69 (1.15 seconds) instead of tick 126 (2.1 seconds). Empty casts start their normal
size fade at tick 57 and expire at tick 77. The charged field still releases on
frame 49. Pellet volleys release every 12 ticks (0.2 seconds), previously 48 ticks
(0.8 seconds). Their flight physics and the three-second unused-pellet linger
remain intact.

Build passed with 0 errors and 117 existing warnings. Verification passed 165
Psychic runtime checks, including character save/load, restored reserves on fresh
Saria projectiles, legacy saves, bounds, snapshots, packet inspection, later manual
casts, empty casts, damage and charged release. Also passed 309 protocol checks,
88 GPU/native-dust checks across 37 rendered frames, 443 performance registry
checks, 84 performance integration checks, 22 automatic capture checks, and
686,335 locator/shared shimmer/Testing Staff checks.

The first performance harness run stopped because its follow fixture created a
Saria without a backing player. The exception identified the reserve getter's
player lookup. The harness now initializes and checks the matching FairyPlayer
before exercising captures. No runtime null bypass was added. The locator
fixture also verifies that two Sarias owned by one player do not double the
reported reserve.

Installed and verified package SHA256:
`51885938490D7B853585FD158B5557096A4B7C9A3FBC9D98A3D8AC8C418EF941`.
The tested package and prior installed package are retained under
`Performance/Temporary/Builds/PsychicPacing/`. Task test logs, performance fixture
outputs and GPU frames were removed after verification. Live gameplay timing
and an actual game close/rejoin have not been observed in this task.

## Pellet control modes and four-tick volleys

Pellet volleys now release every four ticks, about 0.067 seconds, three times
faster than the previous twelve-tick interval. Outside LinkCable, putting away
the Heal Ball stops the volley and recalls waiting pellets and unused flying
shots to Saria. They become StoredPower after the existing return and fade.
A Psychic that finishes after the ball was put away credits its new batch
directly to the reserve instead of creating an idle formation. The cap remains
50. Pellets that already hit an enemy remain spent attacks and cannot be stored.

With LinkCable enabled, putting away the Heal Ball keeps the group available
around Saria. Its settled center follows her exactly. Unattended LinkCable
selects the closest eligible enemy to Saria, ignoring the cursor and stale
minion target. Holding the Heal Ball activates the existing direct control
context; those pellets remain centered on Saria and aim at the cursor without
requiring right hold. Shared LinkCable and held-item state provide this routing;
the owner still determines shot direction. Existing normal cursor control,
right-hold regrouping, three-second targetless linger, manual Ztarget casts,
charged attacks, damage, flight physics and visual assets are preserved.

Verified with a build (0 errors, 117 existing warnings), 183 focused Psychic
runtime checks, 686,335 shared locator/shimmer/Testing Staff checks, 443 profiler
registry checks, 84 performance integration checks and 22 automatic capture
checks. New checks cover put-away recall and fade credit, batches completed
while stowed, storage limits, LinkCable anchoring and nearest-enemy selection,
cursor shots while directly controlled, remote anchoring and an ordinary manual
Ztarget remaining valid after the held item changes. No GPU artwork changed.

Tested package SHA256:
`3903F0024A651C3BFAB4FC2C42B9AFD57E39F3E0291B7ED3356FFED98692ACF0`.
The package and prior installed backup are under
`Performance/Temporary/Builds/PsychicControl/`. Installation completed after the
user closed tModLoader, and the installed file matches the tested SHA256 above.
Windows initially blocked replacement while the game held it open. Task logs and
the performance fixture output were removed after verification. Live gameplay
has not been observed for these changes.

## Megashark cadence and full wait while unequipped

The latest tuning replaces the four-tick volley with a seven-tick interval,
about 0.117 seconds. The runtime fixture initializes the installed game's
Megashark and confirms useTime and useAnimation are both seven, then verifies
pellet releases at ticks 0, 7 and 14.

Putting away the Heal Ball outside LinkCable now pauses firing while keeping
the harmless rotating pellets visible. It uses the existing 180-tick waiting
timer after the incoming formation settles, even if enemies remain present.
Re-equipping with a valid enemy before expiry allows firing to resume. At the
full timeout, unused pellets return and fade before crediting StoredPower.
Switching items no longer interrupts already launched shots. Batches completed
while the ball is put away also form and wait rather than being stored directly.
This supersedes the immediate put-away recall and direct reserve credit described
in the previous section. LinkCable anchoring and its automatic/cursor aiming
rules remain as previously implemented.

Build passed with 0 errors and 117 existing warnings. All 193 focused runtime
checks passed, including native Megashark timing, continued rotation and harmless
waiting while unequipped, re-equipping before expiry, the final waiting tick,
multiplayer lifetime snapshots, new batches while unequipped, delayed storage,
the reserve cap, existing aiming modes, damage, charged release and save/load.

Installed package SHA256:
`9F0608EA7DCAACFB42F204468A0AE40DC9694005858A5BEE8309F00C951A1697`.
The installed file matches the tested package. That package and the prior
installed backup remain under `Performance/Temporary/Builds/PsychicMegashark/`.
Task build and runtime logs were removed after verification. Live gameplay has
not been observed for this tuning.

## Idle LinkCable, missed shots, manual reload and moving cursor recovery

Idle LinkCable groups now count the existing three-second waiting period after
their incoming formation settles, including when an eligible enemy remains
nearby. Waiting for a new manual batch also counts as idle. If no new volley
starts, pellets return and fade into StoredPower without requiring another
attack. Beginning a valid volley clears the idle timer.

An unhit pellet now has a flight-distance budget ending 160 pixels beyond its
aimed point, with an overall limit based on twice Psychic's targeting range and
a 120-subupdate safety timeout. Aiming across the normal range still works;
pellets stop flying far past a missed shot and begin harmless recall instead.
The existing fade credits each pellet to StoredPower once. Pellets that hit
retain their piercing, deceleration and gravity. Distance state is included in
pellet extra AI. Megashark's seven-tick release interval is unchanged.

Saria records manual casts on their Psychic body. A manual miss now loads its
pellets when the empty visual begins fading, without impact damage or an
explosion. It uses the waiting pellets and StoredPower first, creates only
enough new pellets to guarantee a minimum of three, admits at most ten to the
group, and retains excess reserve. Manual cursor volleys can launch without an
eligible NPC. Manual-cast and batch-resolved flags synchronize, preventing a
second reload from the same body. Nonmanual empty visuals retain their existing
harmless fade without a fallback batch.

The cursor stall had two causes: the incoming formation waited to catch the
cursor with a capped proportional chase, and recalls could remain outside their
fade threshold while chasing a moving cursor. Group and recall motion now carry
the destination's movement while closing their relative gap, with a minimum
approach step and an exact final arrival. Switching between cursor and Saria
destinations preserves travel instead of applying the destination jump as motion.
The existing evenly spaced orbit remains in use. These movement histories are
local presentation state and reset when a synchronized snapshot is received.

Build passed with 0 errors and 117 existing warnings. Verification passed 235
focused runtime assertions, 686,335 shared locator/shimmer/Testing Staff checks,
443 performance registry checks, 84 performance integration checks and 22
automatic capture checks. New cases reproduce idle absorption in both LinkCable
control states, manual misses with reserves 0/2/8/15/50, targetless manual firing,
an 80-pixel-per-tick moving cursor during gathering and absorption, and bounded
misses at short, long and cross-screen aiming distances. Existing actual damage,
charged release, save/load and mode regressions also passed. No visual artwork
or assets changed.

Installed and verified package SHA256:
`591938F414E4252B19DA679056ED3EBF5E525586BB16C985042C1DFAC9CCB0F5`.
The tested package and prior installed backup remain under
`Performance/Temporary/Builds/PsychicRecovery/`. Task logs and the performance
fixture output were removed after verification. These cases have not been
observed during live gameplay in this task.
