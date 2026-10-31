# Connected TrainingDimension sections

2026-10-15

The course previously treated every destination as its own section. Each destination had an automatic wait, and advancing recreated Saria under a fade with a new countdown. This interrupted pillar crossings, tunnels, bridge spans, and ordinary travel repeatedly.

The 119 destinations now belong to 37 sections. Their coordinates, speeds, form requests, encounter IDs, and music-box IDs remain intact. Within a section, the destinations are checkpoints. Advancing a checkpoint preserves Saria, her existing Follow path, the dot's actual position, elapsed time, and the diagnostic movement trail. The dot plans only the next original leg with its existing bound. No changes were made to Saria's Follow planner, manual Link Cable collision, or world generation.

Routine checkpoint waits are removed. Explicit waits remain for the runway stop, house activities, selected exposed ledges, encounters, bookcases, music boxes, and the deliberate gap-edge tests. Uneven terrain remains a separate section. Updated five objective labels that previously advertised a stop at what is now a passing checkpoint.

Full runs continue between adjacent sections without fading, resetting Saria, or freezing her for a completed-section frame. A distant region still uses the existing fade and fixed start. In individual-section mode, the run pauses once at the section's end. Next after completion also continues naturally when the next start is adjacent. Skipping ahead during a section, Previous, and Retry deliberately place Saria at the selected section's first checkpoint.

The menu selects and numbers the 37 sections and displays the active part within each section. Flagged recordings preserve the entire grouped section up to the flag, including preceding checkpoints, and identify both the displayed section and individual checkpoint. Saved worlds and old diagnostic records are not rewritten.

## Files changed

- `SubWorlds/TrainingDimension/TrainingDimensionSession.cs`: continuous checkpoint progression, grouped navigation, and objective wording.
- `SubWorlds/TrainingDimension/TrainingDimensionSession.Sections.cs`: section catalog, deliberate waits, and adjacent-section continuation.
- `Performance/UI/TrainingDimensionOverlay.cs`: grouped section menu and progress display.
- `Performance/Calls/TrainingDimensionRecorder.cs`, `TrainingDimensionIssueFlags.cs`: section/checkpoint identifiers and complete section flag retention.
- `Tests/TrainingDimensionCourseFlowRuntimeTests.cs`, `TrainingFollowSessionRuntimeTests.cs`, `TrainingDimensionLifecycleRuntimeTests.cs`, `TrainingDimensionRuntimeTests.cs`, and the TrainingDimension harness project: regression coverage.

## Verification

- Background restore/compile passed: `BuildTrainingDimension.ps1 -Phase SectionFlowFinal`.
- TrainingDimension harness passed 743 checks. New checks cover all destinations exactly once, bounded routes from consecutive checkpoint endpoints, continuous pillar traversal, arrival and catch-up limits, actor/path preservation, grouped retry/navigation, distant-region placement, and flagged recording retention.
- UI harness passed 73 checks.
- Link Cable/Follow regression harness passed 226,782 assertions against the installed engine libraries.
- Package script confirmed all harnesses used the same mod DLL, then staged `Performance/Temporary/Builds/TrainingDimension/Mods/SariaMod.tmod`.
- DLL SHA256: `3612A53BFD290A1429C4E08D4A059F55DA8B1EAF8FA0ABF48353591A70E22ECA`.
- No Visual Studio or interactive game was launched. Package staged only, not installed. No live in-game playtest was performed.

## In-game checks

1. Select section 6, Pillars and raised openings. She should complete all four checkpoints without a stop or placement between pillars.
2. Select section 19, L-shaped tunnel and shafts. The bends, drop, corridor and exit should run as one section.
3. Use Full run across neighboring early sections. Routine boundaries should continue without fade/reset; the distant runway-to-steps relocation should still fade.
4. Use Retry halfway through a section, then Previous and Next. They should select whole sections, with Retry returning to that section's first checkpoint.
5. Check the house, encounters, music boxes, and selected resting ledges still allow their intended waiting time.
