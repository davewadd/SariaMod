# Follow surfaces and Separated water return

October 13, 2026.

The surface rules belong to general Follow routing, including cable orders,
Relaxed following and its training observation. Fire-water Separated adds its
own waiting destination; it is not the scope of the general routing change.

- Keep the existing A* footprint, diagonal clearance, distance allowance and recovery.
- Favor actual supported stretches of five or more tile columns, including a small gap.
- A short ledge on the natural route remains usable at the same cost as air. Do not
  add an avoidance penalty or divert toward it. A destination ledge keeps its landing preference.
- Non-water forms prefer walking above water for a destination at least five tiles
  above it. Lower destinations, an underwater owner or already swimming select
  shoulder-depth surface travel. Water form prefers swimming.
- Use the physical foot/shoulder offsets when translating water route nodes.
- At an automatic shore exit, use the existing jump visual and normal collision.
  Relaxed movement uses its existing controlled jump and gravity.
- Manual shore exits require a fresh press toward an already encountered walkable
  bank. Sweep the current body/head collision upward and forward before accepting
  it. Stop the upward assist at the bank height instead of carrying flight momentum.
- Fire-water separation first seeks a reachable surface when her head is submerged.
  Sight through water is insufficient to return. A fully dry player must have a
  collision-clear, head-dry direct route to the actual idle destination. Otherwise
  use the existing clearance A*. A player swimming at the surface is approached at
  shoulder depth; a deep player leaves Saria waiting. Having reached land, she does
  not turn back into the pool just to wait. Sickness remains independent.
- Planning and movement decisions remain owner-side. Existing path and projectile
  sync carry the result; the wire layout is unchanged. Surface travel uses the existing
  two-update movement cadence. Protected actions do not trigger the surface helper.

Implementation checks caught and corrected:

1. Counting empty space beyond one end of a ledge consumed the other side's gap
   allowance. Scan gaps separately in each direction. The three-plus-gap-plus-four
   fixture now qualifies from both ends.
2. Shore ascent initially retained flight velocity after reaching land, lifting her
   too high. Clamp the assist at its collision-checked landing height and clear its
   upward momentum there. Test the exact landing height in both directions.
3. Follow hands off to a rising waypoint before reaching its column. Shore detection
   must include that existing lookahead, or a successful water crossing has no jump
   transition. Test complete ordinary and Relaxed crossings, including the jump effect.
4. Clear a surface hold after leaving water, even when the ordinary helper has no
   further correction to apply. It must not bias subsequent dry routes toward swimming.
5. The earlier visible-player exit was wrong: native sight passes through water.
   Removing the visibility restriction alone would still allow an unsafe direct
   return. Check the player's full body for water, sample the direct head-clear route,
   and test submerged starts with both visible deep and visible dry players.
6. The original 48-pixel shore scan missed banks beside partially filled water tiles.
   Measure from shoulders to physical feet plus one normal tile step, and use native
   movement for both obstruction detection and upward/forward clearance. Full, half,
   and sloped banks are covered in both directions at four liquid amounts.
7. Keeping contact across neighboring liquid heights initially recaught a deliberate
   Down release. Preserve the existing release direction until clear of the surface.
   The native gravity continuation regression reproduced this and now passes.
8. Horizontal entry still bypassed the catch when the surface was 20 pixels above
   the shoulders: the post-collision scan only searched 16 pixels on level movement.
   Search the shoulder-height range, then resolve the correction through the same
   collision solver. Eight horizontal entry fixtures now catch with a dry head.

Additional water feedback corrections in this pass:

- WaterLeap uses Terraria's SoundID.Splash on both the owner and receiving clients.
- Ordinary liquid falling uses the original thresholds. Directional water dashes
  immediately draw the appropriate flight/falling frames at 1.1 times normal speed,
  preserving the underlying animation state and all protected actions.
- Extra water-form jump lift requires six continuously held updates. A surface tap
  performs the ordinary jump; pending extra lift is canceled on release. Boundary
  launches from directional dashes remain unchanged.

Verification uses the installed native Terraria collision/movement APIs through
`Tests/SariaFollowSurfaceRuntimeTests.cs` plus the established regression harnesses.
The water-correction movement run passed 262,769 movement/control/environment/sync
checks. Logs are under `Performance/Temporary/Logs/`, with the movement prefix
`SariaRelaxedFollow-VerifyWaterEntryDepth`. Training and menu checks run against
the same compiled DLL before packaging.

The package is staged under `Performance/Temporary/Builds/TrainingDimension/Mods/`.
No Visual Studio session or game client was launched, and the installed mod was not
replaced. In-game visual acceptance and live multiplayer testing remain for the user.
