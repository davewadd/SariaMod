# Locator shimmer refinement

## Current request, independent pointed rings

The user relaxed the alignment requirement: rings should now spin independently
of one another and the center while growing. Each wave uses its own age and
rotation speed (96 or 120 ticks per turn), with a different initial angle. The
center retains its opposite direction at 128 ticks per turn, 25 percent slower
than before. Birth cadence, lifetime, growth, fade and color pulse are unchanged.

The user also said the rings read too much as squares. Their outline now uses
four seven-cell strips of the existing shimmer lattice, rotated to form straight
diamond sides with a long axis one-third larger than the short axis. Rotate the
particles with their side to preserve native shared-edge spacing. The short
axis retains the previous radius. No texture stretching, custom packing, new
sprites or mod image assets are used. Small dust triangles, lightning, tail,
core frames and performance measurements are preserved.

The first taller-outline attempt selected a weighted boundary from one grid.
Although its cells stayed on the native lattice, GPU inspection showed obvious
notches. Do not repeat that boundary selection. The corrected outline checks
straight sides and native neighbor distance through every corner, using the
existing GetCenter offsets for each strip rather than a custom packing pitch.

Validation passed: mod build (117 warnings, no errors), focused locator/shared
shimmer suite (686332 assertions), and the GPU suite. Inspected the corrected
render before installation. Installed package SHA256:
`1C76F3CFDA52E3420E3452FE661B7848F07EAF203DC6BCF2661442B1E9DCC29B`.
Staging and backup are under Performance/Temporary/Builds/LocatorIndependentRings.
Disposable renders and test logs were removed after inspection. Live in-game
appearance remains for user verification.

## Previous correction, native rings and aligned counter-rotation

The user rejected the dense custom texture ring and the remaining large light
triangle outlines. Earlier passing pixel-connectivity checks validated the wrong
visual requirement. Do not repeat the custom 0.3-frame spacing, force overlapping
copies through every animation frame, or restore those large light triangles.
The original small green/cyan/purple dust triangles and purple lightning remain.
The large triangle renderer and its secondary LocatorSmall emitter are removed.

Use real PsychicShimmerDust particles owned by each locator. Each ring is a
24-cell outline from GetCenter on the existing diamond lattice. Transform the
whole lattice and particle scale together, retaining native relative spacing,
frame sequence, initial spin, opacity and fade. The established tail and core
texture remain. No new sprites or image assets are authorized or created.

The user's additional request requires continuous counter-rotation and outward
motion. Outer rings rotate together at one turn per 96 game ticks; the center
rotates oppositely. Rings are born every 36 ticks, when their relative angle is
a multiple of a diamond's quarter turn. Two 72-tick waves crawl from radius 20
toward 65, scaled by projectile scale, while the existing shimmer animation
pulses and fades. Each new wave starts next to the center. Owned dust follows
the final projectile position after extra movement steps and retires on death
or projectile-slot reuse. This applies to manual, Saria and staff-loop locators.

Native ring updates and live ring counts join the existing performance recorder.
Loose counts remain separate. Native drawing is included in All dust, not the
retired custom ring/large-triangle draw scopes. Particle allocation respects the
existing shared half-pool budget. Keep all removable captures under
Performance/Temporary; preserve required diagnostics in Performance/Calls.

Validation now checks native cells, ownership, aligned births, opposite rotation,
outward motion, frame/fade behavior, final-position following and cleanup. The GPU
fixture draws the existing texture using native dust frames, color and pivot.
It checks layer clearance, tail continuity/glow, zoom and batch restoration.
The first fixture failure reused a cleared pattern across projectile scales;
inactive particles, not a null array, are the correct retired-pattern condition.
An unrelated full-suite failure occurred later in the shoulder-deep swimming
bubble test. The focused locator/shared-shimmer suite can be selected with
SARIA_TEST_FILTER=locator; it includes the original shared barrier/trail tests.

Final validation: mod build passed with 117 warnings and no errors; the focused
locator/shared shimmer suite passed 593902 assertions, the GPU suite passed, and
the performance recorder checks passed (including separate ring counts in spike
captures and CSV). These are harness checks, not live in-game acceptance.
Installed the tested package and verified SHA256
`8D29ACE64076BB8DA1B571AED2CCB911DCBCB34CA62DD5E3EF6421826B67DD42`.
The staged package and prior-package backup remain in
Performance/Temporary/Builds/LocatorNativeRings until user verification.

The entries below are prior attempts and their historical validation, not the
current implementation or evidence that the user accepted those visuals.

The first shimmer conversion removed the old lightning and triangle emitters. Its overlapping rectangle tail showed segment boundaries, and the two expanding diamond layers crowded the head. A speed check also prevented the small Testing Staff loop from emitting loose shimmer particles.

Keep the manual locator, Saria-targeted locator, and staff-only circle preview on the same visual helper. The refined tail uses shared mesh vertices and a feathered cross-section, with a narrow bright center and a broader purple glow. Ring connections must consist of the psychic shimmer sprites themselves. Solid pixel lines with shimmer accents do not meet the request. Preserve the original repeating expansion, fade, color pulse and rotation; a small sine pulse around a fixed radius is also not an acceptable substitute. Loose shimmer emission alternates between the tail center and its surroundings and accepts the loop's slow movement.

The attempted restoration was also wrong: it invented large green startup triangles, changed the original color selection, shortened the dust-triangle trail range, and changed update timing. The user rejected those replacements and explicitly requested the original effects. The current triangle and lightning body is copied directly from commit 0806f70's Locator implementation, verified against both original locator variants. Preserve its original probabilities, sizes, colors, motion, and per-AI-update timing. Only the new shimmer emission and animation use the once-per-game-tick guard. All visual work remains disabled on dedicated servers. Future changes to the tail, core, or rings do not authorize replacing or restyling other effects.

Validation uses the installed engine assemblies. The Link Cable runtime harness checks the three render routes, slow-motion shimmer emission, removal of the invented green outlines, original dust-triangle cadence and palette, full trail coverage, launch-phase lightning, staff selection, and harmless circular motion. It now samples two complete original ring animation cycles on all three variants and three projectile scales. The Locator GPU harness renders the actual shimmer texture without a line texture, checks pixel connectivity around all four sides, spacing between layers throughout growth, fade and restart, continuous tails, glow falloff, camera zoom and resumed sprite drawing. Its PNG records belong only in Performance/Temporary/Reports and can be removed after inspection. They are not mod assets.

GPU fixture lessons: initialize SpriteViewMatrix with the test graphics device, and transform the post-draw marker through that matrix before checking its screen pixel. An untransformed marker near the viewport corner leaves the screen when zooming and does not indicate a ribbon failure.

Current validation: mod build succeeded with 117 existing warnings and no errors; the runtime suite passed 227050 assertions; all Locator GPU checks passed. The restored effect body also passed a direct comparison against the historical implementation. The tested package is staged in Performance/Temporary/Builds/LocatorOriginalEffects. Installation initially failed because the running game held SariaMod.tmod open. Retain the staged package and backup until installation finishes.

Installation completed with the subsequent Testing Staff count build in Performance/Temporary/Builds/TestingStaffCount. That package includes the restored original effects and connected rings. The installed package was verified against its staged SHA256. The combined build passed 229101 runtime assertions and 112 UI checks.

The user rejected that ring implementation: the connections were solid lines,
and the growth/restart behavior had been removed. The correction restores the
original 0.01-per-AI-update clock, 1.5 cycle, outward expansion, 0.8 fade rate,
pink/white/purple color cycle and 4.5-radians-per-second rotation. Two waves are
staggered by half a cycle. The ring base radius is 20 pixels so their separation
is 22.5 pixels, allowing the wider shimmer sprites to remain distinct. The
resulting radius reaches 65 pixels, within the previous ring envelope. The core
stays at 16 pixels. Neighbor spacing is based on the smallest shimmer frame and
recomputed as the ring expands; no line connector or extra dust slots are used.

GPU investigation found that a single midpoint pixel is not a valid gap check
when one layer has a larger rotating shimmer frame. The test now measures an
actual empty run between rings. It also caught a real narrow gap with a 16-pixel
ring base, which led to the 20-pixel base above. This change preserves the
earlier request for separated layers while restoring the original animation.

Ring correction validation: mod compilation and packaging passed with 117
existing warnings and no errors. The gameplay suite passed 284217 assertions;
the GPU suite passed 109 checks, including connected pixel components for each
ring, separation at rotated animation phases, fade/restart, and intact tail and
core rendering. Protected file hashes confirm no edits to Locator, Locator2,
LocatorLoop, LocatorTrailRenderer, LocatorLightShapeVisuals, PsychicShimmerDust
or TestingStaff during this correction. The ring source and its tests are the
only functional changes. Performance recording scopes remain in place.

Installed package SHA256:
`BC0F2F2E885D1FEAAC15B1A6666AF7B7C4EE1456E381F8B33966AB6F71C0CBD6`.
Staged package and backup: `Performance/Temporary/Builds/LocatorRingAnimation/`.
Windows initially blocked replacement while the game held the package open.
After the user confirmed tModLoader was closed, installation succeeded and the
installed SHA256 matched the tested staged package.
Rendered diagnostic images were inspected, then removed together with the
disposable test logs. No live game session was observed during this correction.
