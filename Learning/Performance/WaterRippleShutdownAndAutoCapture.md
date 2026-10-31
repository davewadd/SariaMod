# Water ripple shutdown and automatic slowdown capture

## Evidence, 2026-10-11

The 20:24:59 client crash identifies `WaterSummonPulseRipples.DrawWaves`, line 129, while enumerating `pulses`. Save-and-quit work immediately before it runs on a .NET worker. `OnWorldUnload` cleared the same live list without synchronization. A deterministic GPU regression now clears the list from a worker inside the first ring draw, with a second ring still pending.

The session CSV `performance-samples-20261011-201434-945-SP-7156.csv` contains 60 samples from 20:23:58 through 20:24:59 local time. Its hitch count is already 12 at its first sample and never increases. There is no matching spike JSONL. The old profiler counted hitches while recording was disabled but only saved captures whose trigger occurred during manual recording. The saved final minute has a maximum wall-frame interval of 28.36 ms and maximum update of 9.726 ms. It cannot identify the cause or severity of the earlier reported slowdown.

Evidence copies and command logs are under `Performance/Temporary/Logs/WaterRippleShutdownAndAutoCapture-*`. Before-edit source copies are under `Performance/Temporary/Reports/WaterRippleShutdownAndAutoCapture/Before/`.

## Correction

Pulse mutations and refraction-mask reads share a short lock. Drawing copies value-type pulses into a reusable buffer under that lock, then releases it before GPU work. World exit can clear the live list without mutating the in-progress frame. Mod unload queues shader unsubscription and graphics disposal on the main thread. A bounded world-exit diagnostic records how many active emitters were cleared.

Automatic performance capture is independent of manual CSV/entity recording. A 15-second grace period starts on the first world frame and restarts for each world. Triggers are a frame of at least 20 ms, an update over 1000/58 ms, or a 60-frame rolling rate below 58 FPS or UPS. Menu frames do not trigger automatic capture; paused simulation does not count as low UPS. Headless frames use elapsed wall time between updates. Long stalls over a minute are no longer discarded.

The existing pre/post frame capture includes peak categories, update links, trigger reasons, and timestamped recent allocation/GC/entity context. JSON formatting runs on the background writer after the capture becomes immutable. Spike files continue into numbered parts at 16 MiB using the existing retention rules. Normal mod shutdown flushes incomplete captures, though a fatal process termination can still lose the unfinished tail.

## Validation notes

The first profiler regression runs exposed incomplete pre-existing registration of `ThermalCoatingCapSkips`, `ThermalHeatCoatingRollovers`, and `ThermalFrostCoatingRollovers`: display names and UI order were absent, and the harness rate list predated these counters. Completed those registrations without changing the counters or their producers. Runtime and GPU results are recorded in the task logs. No in-game session has been observed for this change.

Final validation: staged mod build succeeded with zero errors and 127 existing warnings. The profiler harness passed 269 registry/scope/export/UI checks, 20 gameplay/entity/writer checks, and 18 automatic-capture checks. The final water GPU harness passed 170 checks, including concurrent world unload during the first of two ring draws and a clean following frame. The package verifier confirmed assembly MVID `2978ed26-5314-4c40-8e90-37daf0269b78` and byte-identical packaged water shader content.

Installed the verified package into `tModLoader-1.4.3/Mods/SariaMod.tmod`. Installed SHA256 matches the staged package: `F566A266B42A0454C7D52AE80D9182A4A9DF21F10C1961AF03C9D6E3CB61E6D8`. The prior package is preserved at `Performance/Temporary/Builds/WaterRippleShutdownAndAutoCapture/SariaMod-beforeRippleShutdownAndAutoCapture.tmod`.
