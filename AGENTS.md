# Repository Guidelines

## Project Structure

SariaMod is a C# tModLoader mod targeting .NET 6. The root retains the mod entry point, shared core files (`EntityStuff.cs`, `FairyConfig.cs`, `FairyProjectile.cs`, `SariaCommand.cs`, `SariaModMenu.cs`, `SariaModSystem.cs`, and `TestItemRecipes.cs`), project/build metadata, repository settings, `icon.png`, and the two Saria map icons. Player state and player-control helpers belong in `FairyPlayers/`; NPC hooks and spawning belong in `NPCs/`, with frozen NPC behavior in `NPCs/Frozen/`. Gameplay stat displays and their matching icons belong together in `UI/`, as explicitly requested. Do not introduce separate `Projectiles/`, `Players/`, `Config/`, `Commands/`, `Systems/`, or `Utilities/` root folders for this cleanup.

Feature code stays in the existing `Items/` folders by form or system. Most projectiles remain beside their items, and the shared circular-hitbox base lives directly in `Items/`. Saria helpers remain in `Items/Strange/`; dialogue text helpers live in `Items/zTalking/`. Do not place stat display code or its icons in `Items/Strange/`; keep both in `UI/` and update their explicit texture paths together. `Buffs/`, `Dusts/`, `Gores/`, `Sounds/`, `MusicChanges/`, `Tiles/`, and `Effects/` contain their supporting code and assets. Saria drawing helpers live in `Effects/Saria/`, with color palettes in `Effects/Saria/Palettes/`.

Keep multiplayer code in `Netcode/`, including tile-effect synchronization in `Netcode/TileGlow/`. All diagnostic source files and folders MUST be under `Performance/`, with diagnostic panels in `Performance/UI/`. All temporary project files and folders MUST be under `Performance/Temporary/`; removable captured records belong in `Performance/Temporary/Logs/`. Tile heat/frost logic lives in `Tiles/TileGlow/`; body status visuals live in `Effects/StatusVisuals/`. Do not create a second `SariaMod/` source folder inside the project or duplicate these category folders elsewhere. Existing code namespaces and content identities do not have to match the physical folder layout. Preserve them during file moves, and update asset references when moving textures. GitHub workflows and issue templates are in `.github/`.

`Tests/` contains standalone regression harness projects, excluded from the mod's compilation and package. Build the mod before running a relevant harness. Keep manual asset/build utilities in `Tools/Assets/`; these also stay out of the mod package. Keep failure ledgers, troubleshooting lessons, and work logs in `Learning/` (performance-related notes in `Learning/Performance/`). Learning references must not compile into the mod. Keep the active profiler guide and live-capture runbook in `Performance/`. Saria's psychic ring visuals live in `Effects/Saria/` and retain their existing namespaces and asset paths.

Keep `TestItemRecipes.cs` in the project root as requested. It and the Testing Staff, Derpy Rod, Feeling Rod, and their UI/projectile helpers are active in-game developer content, not recorded data or standalone tests. Removing them requires checking callers and UI gates. Do not delete runtime diagnostics merely because they are in `Performance/`; gameplay code references several of those services. Preserve namespaces, content identities, explicit texture paths, project exclusions, script-relative paths, and documentation links when moving files.

## Diagnostics, Temporary Files, and Images

- Diagnostic notes in code, logging helpers, debug message formatting, and diagnostic call implementations MUST live in `Performance/Calls/`. Prefer self-contained hooks there; keep only the minimal calls needed at gameplay measurement points. Do not scatter new diagnostic messages or investigation notes throughout gameplay files. Durable troubleshooting lessons still belong in `Learning/`.
- Use `Performance/Temporary/` for removable experiments and self-contained temporary instruments. Use its `Logs/`, `Reports/`, `Builds/`, and `LiveCapture/` subfolders for disposable recordings, audit results, staged builds/backups, and screenshots. Keep these data/output subfolders excluded from source compilation and the mod package. Do not exclude temporary diagnostic C# instruments that are still meant to run. A helper with required gameplay callers belongs in `Performance/Calls/`, not among files advertised as safe to delete.
- No generated images may be added to or kept as new mod assets unless the user specifically requests them and verifies/approves the result. This includes AI-generated and script-generated image assets. If an existing generated image is found, identify it and ask the user whether it should be removed; do not silently remove it or assume approval. Diagnostic screenshots are records, stored under `Performance/Temporary/`, not mod assets.
- New files MUST follow the naming scheme of their surrounding feature: descriptive PascalCase C# filenames matching their types, established `Saria`/`Fairy` prefixes where appropriate, and existing matching names for code and assets. Avoid unrelated generic names and new duplicate category folders.

## Working Rules

Work directly on the `DavidAdditions` branch; do not create or switch branches for repository changes. Never push to a remote unless the user explicitly asks for it. Treat the repository as the source of truth: before making an important change, inspect the relevant implementation, callers, configuration, assets, logs, and recent history. Prefer tracing behavior through code over guessing from filenames or asking the user questions that the repository can answer. Ask only when the required intent, authority, or external information cannot be established locally.

When the user asks to watch or observe the running game, read `Performance\AI_LIVE_CAPTURE_INSTRUCTIONS.md` completely before making any capability claim or using a generic screen tool. Follow that runbook's active-session and shutdown rules, including remaining active until the user explicitly stops live observation.

Ask before adding to a design. Anything beyond the request, such as a safety feature, a convenience, extra behavior, or a guard around a decision, needs the user's approval before it is built. Suggesting it is welcome. When the user says something that was added is unnecessary, remove it and only that: do not alter it, replace it, or add anything around the removal. Tests covering what was requested are normal work.

## GitHub and User-Visible Writing

Use the authenticated `gh` CLI as the default interface for GitHub work in this repository, including issue and pull request lookup, comments, labels, and state changes. Before a GitHub write, run `gh auth status` and confirm the repository with `gh repo view`. After a write, verify the result with the appropriate `gh issue view`, `gh pr view`, or related command. Use connectors or MCP tools only when `gh` cannot perform the required operation, and verify the final state before continuing.

Anything visible to users or maintainers must use normal human project language. This includes issue comments, pull request descriptions, review replies, commit messages, and status updates. Avoid AI-sounding boilerplate, filler, excessive headings, and unexplained jargon. Do not use em dash or en dash characters in user-visible text. Use commas, periods, colons, or parentheses instead. Keep the writing concise and explain what changed, why it changed, and how it was verified when that context is useful.

## Build and Development Commands

```powershell
dotnet restore SariaMod.csproj
dotnet build SariaMod.csproj
```

Restore dependencies before the first build; the project imports `..\tModLoader.targets`. The CI compile check runs `dotnet build SariaMod.csproj --no-restore` after preparing those targets. For behavior verification, launch the installed tModLoader client and load the mod in-game. Review `debugsaria*.txt` when diagnosing runtime issues.

Keep temporary staged mod packages and old build backups in `Performance/Temporary/Builds/`, and task-specific audit results in `Performance/Temporary/Reports/`. Do not create custom staging folders such as `bin/LinkCableRingFix/`. The standard generated `bin/Debug/`, `bin/Release/`, and `obj/` outputs may remain where the compiler expects them; existing harnesses reference the normal mod DLL output.

## Coding Style and Naming

Use four-space indentation and preserve the surrounding style in large existing files. Use PascalCase for types and methods, camelCase for private fields and locals, and descriptive names matching the existing `Fairy*` and `Saria*` conventions. No formatter or linter is configured; `.editorconfig` disables analyzer diagnostics.

Preserve gameplay behavior, visual output, numeric values, conditions, draw order, and public/protected APIs unless the change explicitly requests otherwise. When editing the body-mask system, apply every mask type to every supported body part.

## Testing and Pull Requests

Test changes manually in tModLoader, covering the affected form, item, hook, or multiplayer path. Include reproduction steps, expected/actual behavior, and screenshots or relevant log excerpts for visual or runtime changes.

Commit subjects are short and imperative, commonly using `fix:`, `feat:`, or `refactor:` prefixes. Pull requests should summarize the change, list affected areas, report the build command used, and describe manual in-game checks. Keep secrets out of the repository; publishing credentials belong in GitHub Actions secrets. Changes to `AGENTS.md` should be intentional and kept separate from unrelated code changes.
