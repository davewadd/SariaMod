# Heated tile scan and drawing reuse, September 20, 2026

The attack rate in the latest game capture represents normal use, with larger coverage possible. This change reduces repeated terrain and visual construction work while retaining the existing gameplay, visual values, coverage limits, refresh timing and draw order.

## Implemented behavior

- Burial classification checks each relevant terrain cell once instead of repeatedly scanning overlapping neighborhoods. The original fallback remains for unusual out-of-world inputs. Artwork transfer no longer performs a depth >= 3 test because the production classifier only returns 0, 1 or 2.
- Adjacent heat sources share neighbor classifications during one synchronous outline build. The table is cleared for every build. Cooling, expiry, section visibility and terrain changes are freshly observed, and drawing retains its immediate live checks.
- Each immutable outline profile has bounded compiled stamps. Stamps preserve the first qualifying contribution order, exact float cutoff decisions, support rings, maximum strengths and source ownership.
- A completed outline records an indexed construction plan during the existing build pass. Subsequent refreshes validate source order, current geometry and all strength cutoffs before reusing it. Strengths and winning owners are recalculated. Changed coverage, geometry or cutoffs use a fresh build and record a replacement plan. Recording reuses existing shape results and dense node indices, so it does not add a second geometry scan or dictionary construction pass.
- Artwork exposure and interpolation use bounded arrays shared across native drawing passes, with live frost dates and original blending arithmetic retained. Sparse or oversized inputs use the existing fallback. Buffers are reused; no recording or recurring logging was added.
- External project builds explicitly enable optimization while retaining Debug configuration, symbols and defines. The user-tested baseline DLL disabled JIT optimization. Normal in-game tModLoader compilation already optimizes unless DEBUG is requested.

## Results

Baseline assembly: `8dd99759-4544-4150-9b0a-2ce40a4dfd41`.
Installed final assembly: `9e92cba8-0b00-40ae-997d-4efeb3cc17d3`.

Two alternating runs compared the actual baseline and final DLLs, with tiered compilation disabled for both comparison processes. Values below are the mean of the two measured medians. Each scene contains 1,056 heated tiles, retained artwork history, and a saturated 8,190 or 8,192-node outline. The complete cycle includes the visual rebuild and four glow command preparations, but excludes GPU submission and native tile-coating passes.

| CPU preparation workload | Before | Final | Reduction |
| --- | ---: | ---: | ---: |
| Platforms, rebuild plus four glow preparations | 12.298 ms | 8.817 ms | 28.3% |
| Mixed shapes, rebuild plus four glow preparations | 14.532 ms | 10.193 ms | 29.9% |

Separate native coating benchmarks use 3,000 coordinates across drawing passes. These compare the actual baseline sampler with the final sampler, including cold-refresh preparation.

| Tile-coating sampling workload | Before | Final | Reduction |
| --- | ---: | ---: | ---: |
| Cold refresh, three native passes | 4.863 ms | 1.093 ms | 77.5% |
| Cold refresh, foreground and wall queries | 4.781 ms | 1.126 ms | 76.4% |

The isolated final outline builder was also compared in alternating modes within one process. Reuse took 1.816 ms for platforms and 1.805 ms for mixed shapes. Forced fresh construction, including recording its replacement plan, took 2.208 and 2.265 ms. Changing strengths within the same cutoff intervals retained reuse. Crossing cutoffs on every pass rebuilt correctly at a 2.276 ms median. All these warmed visual paths allocated zero managed bytes in the measured intervals.

These are CPU preparation measurements, not a demonstrated 50% improvement in the whole attack or game frame rate. GPU work and other game systems are excluded. A new game capture after reloading the mod is required to judge actual frame pacing and the desired performance threshold.

For context, the baseline game capture's contiguous 441-frame fire segment had 111 rebuild frames with median wall time 30.938 ms, versus 11.533 ms between rebuilds. Its median HeatVisualCache time was 9.030 ms and nested HeatHazardBandBuild time was 5.110 ms. Nested profiler categories must not be added to their parent totals.

## Verification

`dotnet build SariaMod.csproj --no-restore -v:q -clp:ErrorsOnly` succeeded with zero errors. The following harnesses were rebuilt and passed against the final DLL: HeatBandDrawCycle, HeatArtworkPerformance, HeatArtworkSample, HeatBandPerformance, HeatMaterialPreparation and ThermalMaintenance. The replay-specific run also passed.

Coverage includes 221,702 burial comparisons, 54,871 artwork sampling checks, 333 band comparisons, 31 neighbor-cache checks, 313 replay/invalidation/draw checks, 77 draw-cycle checks, 156,398 visual construction checks, and 738,576 material float comparisons. Existing thermal interaction, persistence, section synchronization, authority and multiplayer codec checks also passed. These are headless checks; no new in-game visual inspection was performed.

The baseline and final builds produced identical ordered field and draw fingerprints, including float values, support zeros, source ownership, palettes and command order:

- Platform fields: `37749C8DBD23E125F8E8CEDDFF291C5184EEF8DA88D3BD582C70C90FE81E07D9`
- Mixed fields: `2FB4B5F2FD8D365AC510BCEBDC10C2F15622977E8AEE44050E65CCE76BC77C14`
- Platform draw commands: `75F4EBBE3DD15860921EDC1E4F56652582EFD4ED7DED72EACB6B8FBC03BC769E`
- Mixed draw commands: `2F1CC04C8B351F3873D24C687D3A83E9D6B3B99F26E2EBC38C62C5073B220991`

The installed TMOD integrity check passed. Its embedded DLL exactly matches the tested build, SHA-256 `0DBCDC1B662E6019278717E944AB377C698B5E9C71341440A16FC65B2BFE93D7`, with JIT optimization enabled. Temporary comparison binaries and raw verification reports are removed at task completion; this summary stays in Performance.
