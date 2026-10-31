# SariaMod Live Observation Mode

AI live capture and diagnostics instructions

> **START HERE.** This runbook exists to prevent future agents from rediscovering the live-view system, repeating the same setup, or manipulating the user's desktop while trying to inspect tModLoader.

This file is the entry point for any AI agent investigating SariaMod while tModLoader is running. Read it before using the live capture or performance diagnostics features.

## New-agent mental model

This workflow is a handoff between the AI and the user, not a normal request-and-response action. The capture helper reads the desktop and writes image frames while the AI remains active in the current task. The user then changes the visible window from Codex to Terraria. The AI must inspect a later frame from the still-running capture and continue the investigation.

The following cause-and-effect rules are important:

- The capture helper and the Codex conversation have different lifetimes. A frame can continue to be captured while the user changes windows, but ending the AI task ends the handoff and prevents the AI from continuing to inspect frames.
- Capture-ready means that the helper is working and a fresh frame was inspected. It does not mean that Terraria is visible yet. The first frame showing Codex is expected and is evidence that capture is functioning.
- The user must perform the window switch. The AI cannot regain the intended observation state by focusing Codex again, and it must never focus or manipulate the user's windows itself.
- A final response is not a way to wait. While capture is active, a final response closes the task from the user's perspective and breaks the observation workflow. Waiting, readiness updates, unchanged-frame reports, and handoff instructions must remain active working or typing updates.
- Do not require the user to return to Codex just to confirm that they switched to Terraria. Keep the capture running long enough for the switch, inspect new frames while it runs, and report only what the inspected frame actually shows.
- If the AI has not read this file, it must not claim that live observation is unavailable based on a generic screen or app-view tool description. The repository's `Performance\LiveCapture\Capture-SariaClients.ps1` workflow is the authoritative feature path.

When a new AI is unsure what to do, it should reason in this order: read this file completely, start the documented capture, inspect the first frame, report the actual window, remain active, let the user switch to Terraria, inspect a later frame, and only shut down after the user explicitly asks.

## Official feature name

The complete feature is named **SariaMod Live Observation Mode**.

It has two cooperating parts:

- **Desktop Live Capture:** `Performance\LiveCapture\Capture-SariaClients.ps1` provides numbered screenshots of the user's currently visible desktop window.
- **SariaMod Performance Diagnostics:** the in-game `PERF` panel and `/sariaperf` commands provide local performance telemetry and diagnostic logs.

Refer to the combined workflow as **SariaMod Live Observation Mode**. Do not call it a Terraria viewer or window controller. It observes the current desktop and relies on the user to switch to Terraria after the AI confirms that capture is working.

## Fresh-AI session contract

This section is mandatory. Treat it as a session contract, not as optional advice.

The live capture observes the user's current desktop window. It does not open Terraria, select a window, focus a window, or prove that Terraria is visible by itself. Seeing Codex, Visual Studio, PowerShell, or another window in the first frames is normal. It means the capture is working and is showing the desktop exactly as it currently exists. It is not a capture malfunction.

Use these two separate readiness states:

- **Capture-ready:** The capture helper is running and a new desktop frame has been inspected. Report that capture is working, name the window actually visible, and briefly describe it. If that window is Codex or Visual Studio, say so plainly. Then wait for the user to confirm that the AI is paying attention. Do not ask the user to switch windows before giving this confirmation.
- **Terraria-visible:** After the user confirms, the user switches to Terraria or tModLoader. Inspect a new frame and only then report that Terraria or tModLoader is visible, with a brief factual description of the screen.

The required handoff sequence is:

`Start capture -> inspect the current desktop -> tell the user capture is working and describe the visible window -> wait for the user's confirmation -> the user switches to Terraria -> inspect a new Terraria frame -> remain active while investigating.`

The AI must never switch windows, focus windows, click, type, or send a chat command to make this handoff happen. The user's window switch is the intended handoff from capture setup to game observation.

Once capture or performance diagnostics is active, the AI must remain in the current task's active working or typing phase. It must not provide a final answer, summary, handoff, completion message, blocked message, or closed-task state merely because a frame is unchanged, the current frame is not Terraria, the user has not responded yet, or there is no new diagnostic data. It must wait for the next instruction while remaining active. This restriction ends only when the user explicitly says to stop or the complete shutdown procedure below has been performed and verified.

## First-run checklist

Follow this order every time:

1. Read this file completely.
2. Use `Performance\LiveCapture\Capture-SariaClients.ps1`. Do not search for or invent another screen-view mechanism first.
3. Start a short bounded capture and inspect its newest frame with the image viewer.
4. Enter the **Capture-ready** state: tell the user capture is working and describe the current visible window, even if it is Codex or Visual Studio. Wait for the user's confirmation that the AI is paying attention.
5. After that confirmation, wait for the user to switch to Terraria or tModLoader, then inspect a new frame and enter the **Terraria-visible** state. Never change focus or send input yourself.
6. After the user has the affected state visible, use `/sariaperf` and the mod log workflow below.
7. At handoff, state whether an actual tModLoader frame was inspected and whether the newly built mod was loaded.

The known-good capture path is:

`Performance\LiveCapture\Capture-SariaClients.ps1`

The known-good instruction path is:

`Performance\AI_LIVE_CAPTURE_INSTRUCTIONS.md`

## What this feature provides

- `LiveCapture\Capture-SariaClients.ps1` captures the current desktop into numbered image frames. It is capped at 600 seconds, 9,000 frames, and 384 MiB per output directory, and each run uses a new directory.
- The in-game `/sariaperf` command controls the SariaMod performance dashboard and telemetry capture.
- The in-game `PERF` button opens the same performance dashboard. It shows frame and update timing, counters, subsystem timing, and capture paths.
- `Performance\Calls\SariaDebug.cs` writes the mod's bounded diagnostic log to the active tModLoader save folder.

The live capture is a desktop view. It proves that the capture helper is working as soon as a fresh frame is inspected, but it is proof that Terraria is visible only after an inspected frame visibly contains Terraria or tModLoader.

## Non-negotiable desktop safety rules

1. Never activate, focus, restore, move, resize, minimize, maximize, or close the user's windows.
2. Never call `SetForegroundWindow`, `AppActivate`, `ShowWindow`, `SendKeys`, `keybd_event`, `mouse_event`, `SendInput`, `AttachThreadInput`, or an equivalent focus or input API.
3. Never click the game, type into the game, or send a chat command automatically. Ask the user to bring tModLoader forward and perform any in-game action.
4. The capture helper must observe the current desktop only. During setup, if the frame shows Codex, Visual Studio, or another window, report that exact window as the normal **Capture-ready** state. Wait for the user's confirmation before asking them to switch to Terraria. After confirmation, if a new frame still shows another window, report what is actually visible and wait. Never treat this alone as a malfunction and never foreground the game yourself.
5. A process title such as `Terraria: ...` is diagnostic evidence, not permission to manipulate that process or its window.
6. Stop the capture helper when the user says the screen view is no longer needed. Remove only temporary capture files created by the agent, after verifying the exact path is inside the workspace.

## Safe live-capture workflow

Use a short, bounded capture first. The helper also enforces its 600-second, 9,000-frame, and 384 MiB limits. Run it outside the sandbox only when the sandbox reports `CopyFromScreen: The handle is invalid` or cannot access the desktop. The elevated request must explain that it is only reading the current desktop.

```powershell
$sariaModRoot = (Get-Location).Path
$captureOutput = Join-Path $sariaModRoot 'Performance\Temporary\LiveCapture\SariaSession'
$captureScript = Join-Path $sariaModRoot 'Performance\LiveCapture\Capture-SariaClients.ps1'
& $captureScript `
    -OutputDirectory $captureOutput `
    -DurationSeconds 20 `
    -FramesPerSecond 2 `
    -CaptureWidth 1920 `
    -CaptureHeight 1040
```

Inspect the newest `frame_*.jpg` with the image viewer. First report **Capture-ready** using the window that is actually visible. Do not claim to see Terraria until a later inspected frame visibly contains Terraria or tModLoader and the user has confirmed the handoff. If the user has confirmed and Terraria is not yet in the frame, report the visible window and wait for the user to switch it, without changing focus yourself.

## Performance diagnostics workflow

Once the user has loaded a world, ask the user to run these commands in tModLoader chat when appropriate:

```text
/sariaperf open
/sariaperf status
/sariaperf capture 10
/sariaperf record on
```

Use `/sariaperf record off` when continuous recording is no longer needed. Read the paths reported by `status` or the `PERF` panel. Do not invent a log path. The dashboard is local-process telemetry and does not replace the crash log or a screenshot of the affected state.

For the Saria development debug panel, confirm that the loaded build contains `SariaMod.TestItemRecipes`. Do not assume the panel exists in every build.

## tModLoader and build checks

- Inspect running processes read-only with `Get-Process` if needed. Do not activate or terminate them automatically.
- If a build compiles the DLL but tModLoader packaging reports access denied for `SariaMod.tmod`, the running game is probably holding the package open. Ask the user to stop the debug session, then rebuild. Do not kill the game process automatically.
- Use `dotnet build SariaMod.csproj --no-restore` and distinguish compiler success from tModLoader packaging success.
- The current debug visual code logs one bounded `PlayerVisuals` line with the player-array sizes as `PLAYER_FADE_INIT`. Check the active tModLoader diagnostic log for that entry after a test run.

## Crash-investigation rules

When a previous attempt did not solve the issue:

1. Preserve the user's existing changes and inspect the exact source line and callers.
2. Add only bounded diagnostics, such as one initialization line or one log per distinct failure, never a per-frame spam loop.
3. Rebuild and record compiler warnings, compiler errors, packaging errors, and remaining concerns.
4. Validate the loaded mod version before interpreting a runtime result. A running old tModLoader process can still show behavior from an older `.tmod`.
5. Keep screenshots and logs separate from source changes. Temporary capture output belongs under `Performance/Temporary/LiveCapture/`, with a new named directory for each session, and should be cleaned up after the investigation.

## What the AI must report

The handoff must explicitly state:

- whether an actual Terraria/tModLoader frame was inspected;
- which diagnostic files and commands were used;
- whether the DLL compiled and whether `.tmod` packaging completed;
- whether the runtime test used the newly built mod;
- any remaining action required from the user, such as foregrounding tModLoader or stopping the current debug session.

## Required readiness message

When a fresh frame has been captured and inspected, report the correct readiness state immediately:

- Before the user's confirmation: say, "Capture is working and I am paying attention. I can currently see [actual window and short description]. Confirm when you are ready, then switch to Terraria." Do not call this a Terraria-ready state.
- After the user's confirmation and a frame containing Terraria or tModLoader: say, "I can see [actual Terraria/tModLoader screen description]." This is the **Terraria-visible** state.

If a frame does not show Terraria or tModLoader, do not invent a game view and do not call the capture broken. State exactly what is visible, then wait for the user to switch windows. Never change window focus yourself.

## Required shutdown procedure

When the investigation is finished, shut down only the diagnostics feature. Do not close, stop, focus, or otherwise manipulate the user's tModLoader or Visual Studio windows.

1. Ask the user to run `/sariaperf record off` if continuous recording is enabled.
2. Ask the user to run `/sariaperf close` to close the in-game performance dashboard.
3. For a capture started with `Capture-SariaClients.ps1`, create a file named `recording.stop` in that capture's exact output directory. The script will stop at its normal loop boundary and write `recording.complete`.
4. Wait briefly and verify `recording.complete` exists. If `recording.error.txt` exists instead, report that error.
5. Confirm the capture helper process has exited using a read-only process check.
6. Remove only temporary capture frames and marker files created by the agent, after verifying the resolved directory is inside the workspace or an explicitly chosen temporary directory.
7. Tell the user that diagnostics are shut off. Do not claim that tModLoader was closed.

If the helper is already gone, do not restart it just to shut it down. Preserve any completed frames or logs until the user confirms they are no longer needed.

## Active-session persistence rule

While the live capture or performance diagnostics feature is active, the AI must keep the current task active. It must not mark the task complete, mark it blocked, close the task, end the investigation, or provide a finished-task handoff before the required shutdown procedure has been completed and verified.

While the feature is active, remain in the active working or typing phase and wait for the user's next instruction. Do not send a final response, summary, or status that implies the task has ended. Continue observing available frames and diagnostics when useful, but do not end the task merely because there is nothing new to report, the user has not replied, or the visible window is still Codex or Visual Studio. The task may end only after the user explicitly asks to stop or the shutdown procedure has finished, including verification that recording is off, the capture helper has exited, and `recording.complete` is present when applicable.
