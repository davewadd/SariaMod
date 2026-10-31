# Locator visual recording, October 15, 2026

The existing PERF recorder now measures the manual Locator, Saria's Locator2,
and Testing Staff LocatorLoop. Runtime diagnostic ownership and counters are in
`Performance/Calls/LocatorVisualDiagnostics.cs`. Gameplay files contain only
measurement and counter calls. The old once-per-type visual text logs were
replaced by recorder data.

There are 14 appended timing categories and 13 appended counters. Update scopes
cover original effects, loose shimmer emission and locator-owned shimmer updates.
Render scopes cover the original triangles, connected rings, core and tail. Tail
geometry, batch flush, primitive submission, batch restoration and lighting are
separate. Live counts are sampled in the existing entity pass; automatic spikes
freeze exact variant/shimmer counts in `locatorAtTrigger`. Normal CSV and spike
history/peak exports retain these rows through the existing bounded writer.

Measurements are inclusive. SpriteBatch.End can flush previously queued sprites;
its cost is shared work, not proof the locator alone caused it. CPU submission
times are not GPU execution times. Native triangle/lightning dust lifetime work
remains in the engine's All dust category, with locator emission counters.

Validation:

- Mod compilation and packaging succeeded, 117 existing warnings, zero errors.
- Profiler harness passed 404 registry/scope/export/UI checks, 69 boundary/entity/
  writer checks and 22 automatic slowdown checks, including the locator probes.
- GPU fixture passed 51 checks. Profiling on/off produced identical pixels, and
  actual draws reached every locator render bucket.
- Gameplay harness passed 229101 assertions, including original effect cadence,
  shimmer emission, Testing Staff counts and locator variants.
- 10,000 warmed locator probe iterations allocated zero managed bytes.

Two existing test expectations needed extension: the registry had no locator
event rates, and an entity test assumed every later category was update-only.
The former now includes the new rate counters; the latter ends at the existing
follow category. New locator tests independently cover both timing domains.

Installed package SHA256:
`B780BEE54B59FF5EAE15FDFBF88157ECE1511FA1C5390964A1ECC8653F76168A`.
The installed legacy tModLoader Mods package was verified against the staged
build. Its backup remains in `Performance/Temporary/Builds/LocatorPerformance/`.
Disposable harness records and rendered diagnostic images were removed after
validation. No live Terraria frame was inspected or gameplay recording started
in this implementation session. Reload the mod before reproducing the lag with
the existing PERF Capture control. Actual lag attribution still needs that data.
