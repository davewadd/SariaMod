# Heat visual rebuild performance

September 19, 2026. The user confirmed that the chilled coating transition was repaired, then requested a substantial fire performance improvement with the same visuals and gameplay.

## Capture evidence

Capture 20260919-190423-677-SP-27000 uses compiled mod e63930c5-855f-4f46-8ebf-2012c3e4b616. The clean fire window from 19:07:46 through 19:07:54 contains 112 captured refresh frames and 336 intervening frames. Median frame time was 32.93 ms on refreshes and 12.63 ms between refreshes. Refresh CPU work averaged 13.84 ms in HeatVisualCache, including 4.87 ms in HeatHazardBandBuild and 3.60 ms in HeatArtworkBuild. The remaining roughly 5.36 ms includes seed/fringe work, artwork transfer, and material-grid preparation. These categories overlap their parent and must not be added to it.

At 19:08:34.120, a 48.293 ms frame included 27.597 ms in HeatVisualCache, with 10.439 ms artwork construction and 10.341 ms band construction. The recurring every-fourth-update hitch is therefore visible in CPU measurements. The separate 97.606 ms and 108.832 ms frames at 19:08:19.126 and 19:08:25.485 were dominated by NPC updates.

All coating-cap counters are zero in this capture. Across 38 native coating reports, 16,475,073 coating requests include 13,003,381 heat coats. The separate retained-artwork history still reaches its 8192-entry cap; this change preserves that policy. No GPU duration is available in this capture.

## Changes

Heat-band construction now reuses the ordered contributions for an immutable combination of the tile shape and its four current neighboring shapes. It still checks current neighbor heat and occupancy for every source. Each profile retains every strictly increasing weight in the original encounter order, preserving source ownership, thresholds and support-ring admission at capacity. The profile cache has 512 entries; unseen shapes beyond that budget use the existing calculation. World cleanup clears the profiles.

Artwork construction combines the strongest and newest contributions to the same cell into one dictionary access, while applying both values and dates in their original order. Seed and visual fringe updates reuse dictionary value lookups, and the fringe support ring skips a capacity probe only when nine spare entries guarantee that the entire ring fits. The 25 fringe weights are calculated once from the unchanged formula. When fewer than nine slots remain, both fringe and band admission stop counting as soon as the support ring cannot fit. A missing center in a full field is rejected immediately. The original final capacity guard remains for unusual over-capacity inputs.

Native artwork queries reuse the previous/current interpolated pair for repeated coordinates and frost dates. The live frost lookup and frame blend still run on every query. Field mutations invalidate all cached pairs, including mutations between two queries in the same update. Collisions replace calculated results without limiting coverage.

No palette, shader, texture, draw order, heat coverage, beam range, damage, lifetime, update interval or cooling rules are changed.

## Verification

The final build passed with 0 errors and 124 existing warnings using dotnet build SariaMod.csproj --no-restore -v:q -clp:ErrorsOnly. It packaged compiled mod 4ae1c86d-39aa-4683-bcf9-9aaf70d78371 into the installed tModLoader mod at 19:33 on September 19. All build and runtime processes were hidden.

The tests run CPU code against the actual previous and new mod assemblies. They do not measure in-game FPS or GPU time. These are local sequential runs, not simultaneous A/B frame captures; host load can affect timing.

| Entire visual rebuild, 8192 retained artwork cells | Before median | After median | Before p95 | After p95 | Median reduction |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1056 heated platforms with nearby solid scenery | 21.389 ms | 12.649 ms | 22.820 ms | 13.503 ms | 40.9% |
| 1056 mixed tile shapes with nearby solid scenery | 32.924 ms | 15.599 ms | 33.676 ms | 16.096 ms | 52.6% |

The whole-rebuild fixture invokes the actual UpdateHeatVisualField with a fixed 1920 by 1080 camera and world. Every measured warmed-up pass allocated 0 managed bytes. The complete before/after output fingerprints matched for current and previous visual fields, artwork fields, paired exposure dates, band strengths and ownership, cell order, and material grids. Both scenes reach the 4096 visual-cell cap, so these are deliberately crowded workloads. The platform scene has 8190 band nodes and 252 material cells; the mixed scene has 8192 band nodes and 727 material cells.

| Artwork construction | Before median | After median | Median reduction |
| --- | ---: | ---: | ---: |
| 300 seeds, no retained history | 2.980 ms | 1.277 ms | 57.1% |
| 300 seeds, 8192 retained cells | 4.174 ms | 2.031 ms | 51.3% |
| 500 seeds, no retained history | 4.988 ms | 2.102 ms | 57.9% |
| 500 seeds, 8192 retained cells | 6.269 ms | 2.983 ms | 52.4% |

| Band construction | Before median | After median | Median reduction |
| --- | ---: | ---: | ---: |
| 525 exposed sources, 8192 nodes | 15.804 ms | 3.626 ms | 77.1% |
| 525 adjacent sources, 752 nodes | 1.414 ms | 0.515 ms | 63.6% |
| 1056 platform sources, 8192 nodes | 9.225 ms | 5.842 ms | 36.7% |

For 3000 tiles queried through the native pre-draw, single-tile and post-draw pattern, artwork sampling fell from 4.432 to 2.217 ms. Mixed foreground/wall queries fell from 5.859 to 3.030 ms. Unique queries are effectively unchanged within this run's variation: 1.679 ms before and 1.757 ms after, compared with 1.731 ms for the independent uncached oracle in the after process. All sample checksums match, and all warmed-up benchmark passes allocate 0 managed bytes.

The final verification passed:

- HeatBandPerformanceRuntimeHarness: 352 grouped exact comparison, palette, thermal interaction, occupancy, capacity, cache lifecycle and allocation checks. Profile tests include cooling, reheating, actuation, slopes, half blocks, expiry, unloaded sections, live strength changes and the 512-profile fallback.
- HeatArtworkPerformanceRuntimeHarness: 288 admission/pair comparisons plus 102 artwork-kernel, full field and transfer checks. These preserve float bits, thresholds, exposure date ties, NaN handling, insertion order, support rings and unusual private-helper coordinates. The two complete rebuild fingerprints also match the previous assembly.
- HeatArtworkSampleRuntimeHarness: 45693 exact sampling, mutation, cooling and allocation checks. It covers repeated queries, live frame blending, same-update frost and reheating, separate wall/foreground frost dates, logical frost, expiry, eligibility, cache collisions, field clear/rebuild, generation rollover and invalidation between reads.

No in-game screenshot or FPS improvement is claimed from these CPU fixtures. Reload the mod, repeat the dense fire scene, and compare the new capture's HeatVisualCache, HeatArtworkBuild, HeatHazardBandBuild and frame times. Confirm the appearance and chilled transitions remain correct. The existing capture does not measure GPU time, and the separate NPC hitches are outside this change.


## September 20 in-game follow-up

Capture 20260920-074640-131-SP-21788 confirms the final mvid-4ae build was loaded. There are 265 samples from 07:48:40.874 through 07:53:12.855 local time. Every sample and all 70 native coating reports show zero coating-cap rejections. Frost capacity-hit counters are also zero.

For an uninterrupted busy fire window, 07:49:55 through 07:50:03, the 119 refresh frames averaged 9.285 ms in HeatVisualCache, 1.710 ms in HeatArtworkBuild and 4.464 ms in HeatHazardBandBuild. The previous 19:07:46 through 19:07:54 window averaged 13.837, 3.604 and 4.874 ms respectively. Current sampled source counts average about 830 versus 702 previously. Camera coverage and solid-terrain workloads differ, so this is supporting in-game evidence, not a controlled benchmark. Median refresh update time fell from 17.018 to 12.230 ms, while refresh frame time fell from 32.930 to 30.410 ms. Intervening frames were 12.633 and 11.987 ms respectively. The every-four-update pacing pattern persists. Heavy fire samples with at least 500 sources and no active frost averaged 59.850 FPS versus 58.971 previously.

The largest late-session frame occurred at 07:53:06.759: 517.799 ms, including a 476.462 ms game update. Of that update, 472.665 ms lies outside the seven broad measured entity/world phases. Heat updating took 0.306 ms, heat visual rebuilding was zero, native coating took 0.047 ms, and there were no visible hazard-band sources. The one-second intervals around it report no generation-1 or generation-2 collections. The counters do not prove which unmeasured function blocked, nor exclude a small collection or OS scheduling delay. The previous session's two largest hitches, 108.832 and 97.606 ms, were predominantly in NPC updating and cannot be identified as the same desert-entry failure. Captures contain no biome-entry marker to identify the user's earlier corruption transition conclusively.

The mod selects distinct Ogg music tracks for surface desert and corruption. Their scene predicates are simple zone-flag checks. Installed loader inspection shows music decoder objects are constructed during mod loading, so the evidence does not support claiming a first-entry file load. The music playback/reuse path remains a candidate for targeted timing, along with the broader biome/scene update. No asset-loading or audio timing in this capture establishes it as the cause.

Further optimization candidates from the code audit, not implemented in this follow-up:

- Build an indexed band node/quad layout at the existing field refresh. Recompute live source validity, strength interpolation and node colours once per draw, then reuse shared corner values without four dictionary probes and colour conversions per quad. Preserve draw order and same-update cooling. Measure rebuild plus four draws together to account for preparation cost. The existing band draw averages roughly 2.54 ms per ordinary frame in the selected fire stretch.
- Prepare a bounded dense read-only view of the two material fields during material-grid construction. Each current implementation performs 18 dictionary probes per material tile, and neighbours reread the same field nodes. Preserve original field iteration, grid arithmetic and a sparse fallback for large extents. Add separate fringe, transfer and material-grid timings before attributing the unseparated cache cost to one of them.
- Reuse the unchanged 81-entry artwork falloff kernel in the authoritative heat/frost interaction pass. That path still recomputes square roots and falloff for every support node, up to 1024 nodes per slice. Keep the existing twelve-tick cadence, paired exposure dates and suppression order.
- Review duplicate artwork-history expiry scans with an explicit tick-and-mutation guard. Do not skip a scan merely because the camera or entry count did not change: imports, new attacks and expiry dates can alter the result.

This follow-up changed documentation only. No new game build, visual change or gameplay change was made.
