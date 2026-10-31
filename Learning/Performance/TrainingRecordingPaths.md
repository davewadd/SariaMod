# Training recording path cleanup, October 15, 2026

The copy failures came primarily from accumulated synthetic test data. The training harness nested a complete SariaMod/Performance/Temporary/Logs tree under its build output, then added owner IDs and timestamp/GUID filenames. The longest path was 317 characters. The recorder's names were also needlessly long.

Removed 984 disposable files from the harness Runtime and BackupFixtures directories after checking their resolved paths and rejecting directory links. Actual training worlds, practice players, and the staged mod package were outside those directories.

Preserved the two explicitly saved issue flags as flag-001.jsonl and flag-002.jsonl. SHA-256 checks confirmed unchanged contents. The abandoned unflagged Follow recording was removed during the broader cleanup.

New training records use run-NNN.jsonl and flag-NNN.jsonl. Dates, owner identity, and section information stay inside the records. FileMode.CreateNew prevents overwriting an existing recording; duplicate numbers are skipped.

Keep the user's requested file-based lifecycle: every section starts a temporary file automatically. Flag issue saves a snapshot of that section. Leaving or retrying a section removes the previous temporary file and opens a fresh one; ending a run removes the remaining temporary file. On mod startup, remove abandoned JSONL files only from recognized owners' PendingObservations folders. Saved IssueFlags are never included. Exclusive file access and DeleteOnClose allow cleanup without deleting another running game's active recording. Reject linked paths. Do not replace this contract with memory-only recording.

The runtime harness redirects recording output to a dedicated temporary test directory instead of nesting another mod save tree. It waits for recorder completion and removes its synthetic files in a finally block. The test runner fails if either fixture directory remains. Cleanup checks exact allowed roots and rejects links before descending into directories.

The movement-check script now uses short Follow-build.log and Follow-tests.log names, instead of concatenating the feature, phase, and full harness name. Packaging reads the matching result and still checks the requested phase and tested DLL hashes.

An initial rename command used an unsupported Split-Path parameter combination. The renames themselves succeeded, but the index destinations were empty. Reconstructed the three destinations from their known names, verified each against the original SHA-256, and corrected the index. Future filesystem commands should use ErrorActionPreference Stop and Path.GetDirectoryName for this operation.

Removed the obsolete ToRemoveFrozenChilledPerformance instrumentation and its dedicated test, while retaining the general profiler and functional NPC tests.

Validation: mod compilation succeeded; 751 training checks, 73 UI checks, and 226782 Link Cable runtime assertions passed. Recording checks cover section creation, replacement, end-of-run deletion, startup orphan removal, saved flags, and files held open by another instance. Temporary test fixtures are cleaned up automatically. The verified package is staged at Performance/Temporary/Builds/TrainingDimension/Mods/SariaMod.tmod, without installation or game launch. Its SHA-256 is 8847E904A26EA33C257931142D8CE03F8871CB64BDAE629085B948CF57A2C081.

Keep disposable diagnostic output only while it serves the active issue. A change of subject permits removing the previous issue's output under the user's instructions. Keep reusable tools and runtime services that still have callers; do not retain obsolete builds or captured data just because they might be useful someday.

The broader cleanup removed 2659 additional disposable files (7,367,933,609 bytes), with no locked or changed files skipped. Thirteen purposeful files remain in Performance/Temporary: the current package and its result, two saved flags, original artwork, a shader comparison fixture used by a test, and seven build/test support files. Preserved files were hash-checked. No remaining workspace file path exceeds 240 characters (longest 226, excluding Git internals).
