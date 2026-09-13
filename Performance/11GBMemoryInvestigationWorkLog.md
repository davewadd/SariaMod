# 11 GB Client Memory Investigation Work Log

Date: 2026-09-02
Repository: `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader\ModSources\SariaMod`

## Scope and worktree safety

This log records the current investigation and the latest changes made for the client memory growth reported during the two-player test. The worktree was already heavily modified before this attempt. Existing changes were preserved, and no reset, checkout, deletion, log cleanup, branch creation, or remote push was performed.

The latest attempt did not change HealBall behavior. It focused on the client-side Warden visual path and diagnostic infrastructure because the 11 GB run happened with no Saria summoned.

No supervisor agent, Whis, Omega Shenron, in-mod ledger, or in-mod diagnostic call was used for this attempt, following the user's explicit instruction.

## Evidence inspected

The latest matching no-Saria two-client session was recorded on 2026-09-02:

- `performance-samples-20260902-161244-668-SP-55848.csv`: 587 samples, about 12 minutes, managed memory 288.0 MB to 10,376.9 MB.
- `performance-samples-20260902-161245-751-SP-39668.csv`: 568 samples, about 12.4 minutes, managed memory 288.1 MB to 10,061.1 MB.
- `performance-samples-20260902-161258-293-SV-33164.csv`: 695 samples, about 12 minutes, server memory 605.3 MB to 613.0 MB.
- Client spike files were 11,345,932 bytes and 12,552,595 bytes. The server spike file was 2,130,553 bytes.

Important observations from those files:

- Both clients had `counter_SariaForm=-1` and no active Saria projectile at the start or end of the run. The test therefore reproduced the growth without Saria AI.
- Both clients had Warden vanity/equipment active. The source path applied a custom Warden Grim armor shader during player drawing.
- Client allocation settled around 36 to 50 MB/s while the game was still near normal 60 FPS operation. This began before the later catch-up values of 20,000 to 50,000 updates per second.
- Client managed memory reached roughly 10 GB. The server stayed near 600 MB, so this was not a server simulation or network-state accumulation problem.
- The worst client update stalls were mostly reported as `Unattributed`, consistent with a managed allocation or graphics/resource path outside the explicitly timed gameplay phases.
- Current general log output from that run was small, and the Warden tag appeared only twice. The former per-render Warden log flood was not responsible for that latest 11 GB run.
- Current performance counters also showed no heated tiles, mask-cache entries, Rova beams, flame projectiles, Saria channel attack, or Link Cable activity. NPC and projectile slot scans were present, but their timed categories were negligible and the scans do not retain objects.

The date-filtered session inventory also showed the same client-side upward memory pattern in several shorter sessions, while the server sessions remained stable. That makes the issue persistent client allocation/retention rather than a single long-session artifact.

## Source files inspected

The following files were read directly or searched for persistent containers, diagnostic hooks, draw hooks, resource creation, cleanup, and high-frequency logging:

- `Items/Bands/WardensArmorPlayer.cs`
- `Items/Bands/WardensArmor.cs`
- `Performance/PerformanceTelemetryWriter.cs`
- `Performance/PerformanceProfiler.cs`
- `Performance/PerformanceProfilerSystem.cs`
- `Performance/PerformanceTypes.cs`
- `Performance/UI/PerformanceProfilerUiAdapter.cs`
- `Performance/UI/PerformanceProfilerUIPanel.cs`
- `Performance/HookshotRightClickCapture.cs`
- `SariaMod/Diagnostics/SariaDebug.cs`
- `SariaMod/Diagnostics/NetworkProfiler.cs`
- `SariaMod/Diagnostics/NetworkProfilerUISystem.cs`
- `SariaMod/Diagnostics/NetworkProfilerUIPanel.cs`
- `SariaMod/Diagnostics/PacketSchema.cs`
- `SariaMod.cs`
- `SariaModSystem.cs`
- `FairyPlayer.cs`
- `FairyGlobalNPC.cs`
- `FairyProjectile.cs`
- `FairyPlayerMiscEffects.cs`
- `SariaDrawingExtensions.cs`
- `SariaCombatExtensions.cs`
- `LoopingSoundManager.cs`
- `Items/Bands/Hookshot.cs`
- `Items/Bands/BaseHookshotProjectile.cs`
- `Items/Ruby/EruptionSmokeVisuals.cs`
- `Items/Strange/PsychicField.cs`
- `Items/Strange/SariaExtensions1.cs`
- `Items/Strange/SariaBodyMaskKey.cs`
- `Items/Strange/SariaSilhouetteMaskBuilder.cs`
- `Items/Strange/SariaPsychicEyes.cs`
- `Items/Strange/TextureColorSwap.cs`
- `Items/Ruby/RovaVisualAssets.cs`
- `Items/Sapphire/WaterBallDrawSystem.cs`
- `Items/Sapphire/WaterBall.cs`
- `SariaMod/Gores/FrozenNPCVisualManager.cs`
- `SariaMod/Gores/FrozenGoreSystem.cs`
- `SariaMod/Gores/CharredNPCVisualManager.cs`
- `SariaMod/Gores/BurnedGoreSystem.cs`
- `SariaMod/TileGlow/TileHeatManager.cs`
- `SariaMod/TileGlow/OptimizedTileHeatRenderer.cs`
- `SariaMod/TileGlow/TileGlowManager.cs`
- `SariaMod/TileGlow/TileHeatNetworking.cs`
- `Items/Strange/HealBall.cs` and `Items/Strange/Ztarget.cs`, for preserving the separate HealBall investigation context.
- The installed `C:\Program Files (x86)\Steam\steamapps\common\tModLoader\tModLoader.xml`, for the `ModPlayer` hook documentation.
- The prior Warden copy at `..\Backup files\24\Items\Bands\WardensArmorPlayer.cs`, for comparison with the current untracked Warden file.

The source audit found fixed-size profiler histories, fixed-size network ring buffers, bounded known packet IDs, and lifecycle cleanup for the other inspected visual caches. It found two diagnostic queues that were unbounded before this attempt, plus a packet inspector that performed expensive packet copies and field-string recording even while its panel was closed.

## Exact changes made in this attempt

The Warden file was already untracked and contained earlier work. The following is the exact delta made during this attempt, not a claim that the entire file was newly created here.

### `Items/Bands/WardensArmorPlayer.cs`

1. Removed the field:

Old:

```csharp
private bool loggedWardenGrimShader;
```

New: the field is absent.

2. Removed the one-time log and changed registration in `ApplyWardenArmorVisuals`.

Old:

```csharp
bool wardenShaderRegistered = WardensArmorShader.TryRegister(nameof(ApplyWardenArmorVisuals));
if (wardenShaderRegistered && !loggedWardenGrimShader)
{
    Diagnostics.SariaDebug.LogSilent(
        "WardenGrimDye",
        $"Using the Warden-specific Grim shader {wardenGrimShader} for the cape and wings with direct texture sampling.");
    loggedWardenGrimShader = true;
}
```

New:

```csharp
WardensArmorShader.TryRegister();
```

3. Changed the registration signature.

Old:

```csharp
public static bool TryRegister(string caller)
```

New:

```csharp
public static bool TryRegister()
```

4. Removed every Warden-specific diagnostic call from shader registration. The removed calls were:

```csharp
Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"TryRegister entered: caller={caller}, thread={Environment.CurrentManagedThreadId}, gameUpdate={Main.GameUpdateCount}.");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Warden Grim shader file is missing: {EffectPath}");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Warden Grim effect bytes loaded: {effectBytes.Length} bytes from {EffectPath}.");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Warden Grim palette asset resolved: {PaletteAssetPath}, size={paletteTexture.Width}x{paletteTexture.Height}, loaded={paletteAsset.IsLoaded}.");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Warden Grim sampler diagnostic: uImage1EffectParameter={(paletteParameter == null ? "not-exposed" : "exposed")}; directTextureSlot=1.");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    "Warden Grim palette binding configured with direct GraphicsDevice texture slot 1 (uImage1/s1).");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Warden Grim shader binding completed for item type {wardenArmorType}.");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Registered Warden Grim shader on draw thread {Environment.CurrentManagedThreadId}: custom={ShaderId}, pass=WardenGrimTexture, directTextureSampling=enabled, paletteLut=enabled.");

Diagnostics.SariaDebug.LogSilent(
    "WardenGrimDye",
    $"Warden Grim shader failed to load safely: {exception.GetType().Name}: {exception.Message}");
```

5. Removed the unused catch variable.

Old:

```csharp
catch (Exception exception)
```

New:

```csharp
catch
```

6. Changed the custom shader data to cache the resolved palette texture and shader parameter during registration instead of resolving and logging them on every shader application.

Old:

```csharp
private readonly Asset<Texture2D> paletteAsset;
private bool loggedApplyDiagnostics;
private bool loggedApplyCompletion;
...
this.paletteAsset = paletteAsset;
```

New:

```csharp
private readonly Texture2D paletteTexture;
...
paletteTexture = paletteAsset.Value;
Shader.Parameters["uImageSize1"]?.SetValue(
    new Vector2(paletteTexture.Width, paletteTexture.Height));
```

7. Replaced the per-application diagnostic and parameter setup with only the base shader application and texture-slot binding.

Old:

```csharp
try
{
    Texture2D paletteTexture = paletteAsset.Value;
    EffectParameter imageSizeParameter = Shader.Parameters["uImageSize1"];
    imageSizeParameter?.SetValue(
        new Vector2(paletteTexture.Width, paletteTexture.Height));

    if (!loggedApplyDiagnostics)
    {
        Diagnostics.SariaDebug.LogSilent(
            "WardenGrimDye",
            $"Warden Grim Apply entered: thread={Environment.CurrentManagedThreadId}, palette={paletteTexture.Width}x{paletteTexture.Height}, uImageSize1={(imageSizeParameter == null ? "not-exposed" : "assigned')}.");
        loggedApplyDiagnostics = true;
    }

    base.Apply(entity, drawData);

    if (!loggedApplyCompletion)
    {
        Diagnostics.SariaDebug.LogSilent(
            "WardenGrimDye",
            "Warden Grim base.Apply completed before direct palette texture binding.");
        loggedApplyCompletion = true;
    }

    GraphicsDevice device = Main.graphics.GraphicsDevice;
    device.Textures[1] = paletteTexture;
    bool textureSlotMatches = ReferenceEquals(device.Textures[1], paletteTexture);
    Diagnostics.SariaDebug.LogSilent(
        "WardenGrimDye",
        $"Warden Grim palette texture bound after base.Apply: textureSlot1=assigned, referenceMatches={textureSlotMatches}.");
}
catch (Exception exception)
{
    Diagnostics.SariaDebug.LogSilent(
        "WardenGrimDye",
        $"Warden Grim Apply failed: {exception}");
    throw;
}
```

New:

```csharp
public override void Apply(
    Terraria.Entity entity,
    Terraria.DataStructures.DrawData? drawData = null)
{
    base.Apply(entity, drawData);
    Main.graphics.GraphicsDevice.Textures[1] = paletteTexture;
}
```

8. Removed the second full Warden visual preparation from `ModifyDrawInfo`. `FrameEffects` now performs the preparation once, and `ModifyDrawInfo` copies only the already-prepared draw state.

Old:

```csharp
public override void ModifyDrawInfo(ref PlayerDrawSet drawInfo)
{
    if (!IsWardenArmorVisible())
        return;

    ApplyWardenArmorVisuals();
    drawInfo.colorArmorBody = Color.White;
```

New:

```csharp
public override void ModifyDrawInfo(ref PlayerDrawSet drawInfo)
{
    if (!wardenArmorVisible)
        return;

    // FrameEffects already prepares the visible Warden equipment during
    // Player.Frame. Draw info can be requested by multiple draw passes,
    // so only copy the prepared values here.
    drawInfo.colorArmorBody = Color.White;
```

This removes the repeated `UpdateVisibleAccessory` and `UpdateVisibleAccessories` work from draw-info passes while preserving the prepared armor and dye values.

### `SariaMod/Diagnostics/NetworkProfilerUISystem.cs`

Added the following property after `DebugEnabled`:

```csharp
public static bool PacketInspectorEnabled
{
    get
    {
        if (!_enabled || Main.dedServ || Main.myPlayer < 0 || Main.myPlayer >= Main.maxPlayers)
            return false;

        Player localPlayer = Main.player[Main.myPlayer];
        return localPlayer != null
            && localPlayer.active
            && localPlayer.GetModPlayer<FairyPlayer>().NetworkProfilerOpen;
    }
}
```

This keeps the lightweight packet counters available while making detailed field capture conditional on the network profiler panel actually being open.

### `SariaMod.cs`

1. Added a closed-panel fast path at the start of `OnModPacketSend`.

New:

```csharp
if (!NetworkProfilerUISystem.PacketInspectorEnabled)
{
    orig(self, toClient, ignoreClient);
    return;
}
```

When the inspector is closed, the hook now avoids `MemoryStream.ToArray()`, header probing, packet replay, temporary streams, and field-string generation.

2. Changed `HandlePacket` to pass the capture state through.

Old:

```csharp
DispatchPacket(reader, firstByte, whoAmI);
```

New:

```csharp
DispatchPacket(
    reader,
    firstByte,
    whoAmI,
    NetworkProfilerUISystem.PacketInspectorEnabled);
```

3. Changed the dispatcher signature.

Old:

```csharp
private void DispatchPacket(BinaryReader rawReader, byte firstByte, int whoAmI)
```

New:

```csharp
private void DispatchPacket(
    BinaryReader rawReader,
    byte firstByte,
    int whoAmI,
    bool capturePacketFields)
```

4. Passed the state into `RecordingBinaryReader`.

Old:

```csharp
RecordingBinaryReader reader = new RecordingBinaryReader(rawReader.BaseStream, GetPacketName(firstByte));
```

New:

```csharp
RecordingBinaryReader reader = new RecordingBinaryReader(
    rawReader.BaseStream,
    GetPacketName(firstByte),
    capturePacketFields);
```

### `SariaMod/Diagnostics/NetworkProfiler.cs`

1. Added a field to control field recording.

New:

```csharp
private readonly bool recordFields;
```

2. Changed the reader constructor.

Old:

```csharp
public RecordingBinaryReader(System.IO.Stream stream, string packetName)
    : base(stream, System.Text.Encoding.UTF8, leaveOpen: true)
{
    LastPacketRecord.Begin(packetName);
}
```

New:

```csharp
public RecordingBinaryReader(
    System.IO.Stream stream,
    string packetName,
    bool recordFields = true)
    : base(stream, System.Text.Encoding.UTF8, leaveOpen: true)
{
    this.recordFields = recordFields;
    if (recordFields)
        LastPacketRecord.Begin(packetName);
}
```

3. Wrapped every `LastPacketRecord.AddField` call in the reader with `if (recordFields)`. The raw packet reads still occur exactly as before, but closed-panel packet handling no longer creates field strings or appends `PacketField` objects. `ReadString` also skips UTF-8 byte-count work when field recording is disabled.

### `Performance/PerformanceTelemetryWriter.cs`

This file was already untracked in the dirty worktree. The latest attempt added a hard pending-record cap.

1. Added:

```csharp
private const int MaximumPendingRecords = 1024;
```

2. Added:

```csharp
private static int _pendingRecordCount;
```

3. Reset the count alongside the queue during initialization.

New:

```csharp
Interlocked.Exchange(ref _pendingRecordCount, 0);
```

4. Changed sample enqueueing to return immediately when the queue is full and to use the bounded enqueue helper.

Old:

```csharp
PendingRecords.Enqueue(new PendingRecord(RecordKind.Sample, BuildSampleLine(snapshot)));
WorkAvailable.Set();
```

New:

```csharp
if (Volatile.Read(ref _pendingRecordCount) >= MaximumPendingRecords)
    return;

if (TryEnqueue(new PendingRecord(RecordKind.Sample, BuildSampleLine(snapshot))))
    WorkAvailable.Set();
```

5. Changed spike and hookshot enqueueing to use `TryEnqueue` and return false when the cap is full.

Old:

```csharp
PendingRecords.Enqueue(new PendingRecord(RecordKind.Spike, jsonLine));
WorkAvailable.Set();
return true;
```

New:

```csharp
if (!TryEnqueue(new PendingRecord(RecordKind.Spike, jsonLine)))
    return false;

WorkAvailable.Set();
return true;
```

The equivalent hookshot block now uses `TryEnqueue(new PendingRecord(record))`.

6. Decremented the count immediately after a writer dequeue.

New:

```csharp
wroteAnything = true;
Interlocked.Decrement(ref _pendingRecordCount);
```

7. Added the nonblocking cap helper:

```csharp
private static bool TryEnqueue(PendingRecord record)
{
    int count = Interlocked.Increment(ref _pendingRecordCount);
    if (count > MaximumPendingRecords)
    {
        Interlocked.Decrement(ref _pendingRecordCount);
        return false;
    }

    PendingRecords.Enqueue(record);
    return true;
}
```

This prevents a slow disk or large hitch JSON record from retaining an unbounded queue of diagnostic records. New records are dropped when the cap is reached, and the game thread is not blocked on telemetry I/O.

### `SariaMod/Diagnostics/SariaDebug.cs`

The queue and asynchronous writer were already present in the dirty worktree. The latest attempt added the hard capacity and changed full-queue behavior.

1. Added:

```csharp
private const int MaximumQueuedWrites = 1024;
```

2. Changed queue construction.

Old:

```csharp
new BlockingCollection<QueuedLogWrite>(
    new ConcurrentQueue<QueuedLogWrite>());
```

New:

```csharp
new BlockingCollection<QueuedLogWrite>(
    new ConcurrentQueue<QueuedLogWrite>(),
    MaximumQueuedWrites);
```

3. Changed `TryQueueShared` from an unbounded add to a nonblocking bounded add.

Old:

```csharp
queue.Add(new QueuedLogWrite(path, line));
return true;
```

New:

```csharp
// Never block the game thread on diagnostic I/O. If the bounded
// queue is full, drop this diagnostic line instead of retaining
// an unbounded backlog or falling back to synchronous disk I/O.
queue.TryAdd(new QueuedLogWrite(path, line));
return true;
```

When full, the diagnostic line is intentionally dropped and `WriteShared` does not fall back to synchronous disk I/O. This prevents logging pressure from becoming a growing memory backlog or a frame-stalling disk operation.

## Why other suspected systems were not changed

- `PerformanceProfiler` uses fixed 600-sample histories and fixed category/counter arrays. It creates small snapshots on its interval, but does not retain an ever-growing history.
- `NetworkProfiler` uses 60-slot rings and a small known packet map. Its last-packet field list is replaced per packet rather than appended forever. Detailed field creation is now closed-panel gated.
- Saria projectile, mask, gore, tile heat, Rova, and water-ball structures were checked for world-unload or expiry cleanup. The no-Saria run showed their active counters at zero or near zero. They were not changed in this attempt because the evidence did not connect them to the 11 GB run.
- The high cumulative NPC-anchor and projectile-slot scan counters are CPU work over fixed Terraria arrays. Their timed categories were negligible and the loops do not add retained entries, so they do not explain the steadily retained 10 GB.
- Performance files have unique session names and will accumulate on disk across sessions, but the individual latest sample files are sub-megabyte. The spike files are around 11 to 13 MB each. No old files were deleted.

## Commands run and results

All commands were run from the repository root unless a full path was supplied.

1. Focused source and worktree inspection:

```powershell
git status --short -- Items/Bands/WardensArmorPlayer.cs SariaMod/Diagnostics/NetworkProfilerUISystem.cs SariaMod.cs SariaMod/Diagnostics/NetworkProfiler.cs Performance/PerformanceTelemetryWriter.cs SariaMod/Diagnostics/SariaDebug.cs
```

Result: the inspected tracked files were modified and `WardensArmorPlayer.cs` and `PerformanceTelemetryWriter.cs` were already untracked. Existing unrelated changes were preserved.

2. Process and package status:

```powershell
Get-Process -Name tModLoader,dotnet -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime,Path
Get-Item -LiteralPath 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod' | Select-Object Length,LastWriteTime,FullName
```

Result: no process with either queried name was listed at that moment. The package existed at 333,349,417 bytes and had a normal Archive attribute.

3. File attribute and ACL check:

```powershell
Get-Item -LiteralPath 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod' | Select-Object FullName,Length,LastWriteTime,Attributes,IsReadOnly
Get-Acl -LiteralPath 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod' | Select-Object Owner,AccessToString
attrib 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod'
Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -like '*tModLoader*' -or $_.CommandLine -like '*tModLoader*' -or $_.CommandLine -like '*SariaMod.tmod*' }
```

Result: the file was not read-only. The current user had FullControl. No matching process was reported. Packaging was still denied, which leaves an external file holder such as sync or security software as the likely cause.

4. Date-filtered performance file inventory:

```powershell
Get-ChildItem -LiteralPath 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\SariaModLogs' -Filter 'performance-samples-*.csv' -File | Where-Object LastWriteTime -ge ([datetime]'2026-09-02') | Sort-Object LastWriteTime
Get-ChildItem -LiteralPath 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\SariaModLogs' -Filter 'performance-spikes-*.jsonl' -File | Where-Object LastWriteTime -ge ([datetime]'2026-09-02') | Sort-Object LastWriteTime
```

Result: today's sessions were present, including both 10 GB client files and the stable server file. The first attempt used the incorrect path ending in `tModLoader\SariaModLogs` and returned a path-not-found error; no data was modified. The corrected path uses `tModLoader-1.4.3\SariaModLogs`.

5. CSV analysis:

```powershell
Get-Content <performance-sample-file> | Where-Object { $_ -and -not $_.StartsWith('#') } | ConvertFrom-Csv
```

Result: confirmed client growth from about 288 MB to 10.1 to 10.4 GB, steady allocation around tens of MB/s, no Saria activity, and server memory near 613 MB.

6. Source searches for diagnostics, queues, resource creation, and caches:

```powershell
rg -n --glob '*.cs' 'WardenGrimDye|Warden Grim|Warden-specific|SariaDebug\.Log|LogSilent|TryQueueShared|MaximumQueuedWrites' Items SariaMod.cs SariaMod
rg -n --glob '*.cs' 'new (BlockingCollection|ConcurrentQueue|ConcurrentBag|List<|Dictionary<|HashSet<)|static readonly (List|Dictionary|HashSet|Concurrent|Blocking)' Performance SariaMod.cs SariaMod Items FairyPlayer.cs FairyGlobalNPC.cs FairyProjectile.cs
rg -n --glob '*.cs' 'new\s+(Texture2D|RenderTarget2D|DynamicVertexBuffer|VertexBuffer|IndexBuffer|Effect)|Texture2D\.FromStream|new\s+MemoryStream|ModContent\.Request<|GetFileBytes|SetData\(' .
```

Result: no Warden diagnostic references remain in source. The audit identified the packet inspector copy/replay path and the two unbounded diagnostic queues as high-risk retention paths. Resource constructors were found primarily in load, cache-build, or Saria/Rova/heat paths, not in the no-Saria steady path.

7. tModLoader hook documentation search:

```powershell
rg -n -C 3 'UpdateVisibleVanityAccessories|ModifyDrawInfo|FrameEffects|UpdateVisibleAccessories' 'C:\Program Files (x86)\Steam\steamapps\common\tModLoader\tModLoader.xml'
```

Result: the installed documentation describes `UpdateVisibleVanityAccessories` as a `Player.Frame` preparation hook, `FrameEffects` as the visual equipment hook, and `ModifyDrawInfo` as a draw-parameter hook. This supports doing the Warden preparation in `FrameEffects` and avoiding repeated preparation in draw-info passes.

8. Compile validation:

```powershell
dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal
```

Result: exit code 0. The dirty worktree still has many existing warnings when a full compile is forced, but no compile error was introduced by these changes.

9. Shader validation:

```powershell
& 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe' /nologo /T fx_2_0 /Fo Effects\WardenGrimArmor.fxb Effects\WardenGrimArmor.fx
```

Result: exit code 0. The compiler emitted the expected D3DCompiler effects deprecation warning and wrote the shader object successfully.

10. Whitespace validation:

```powershell
git diff --check
```

Result: no whitespace errors. Git reported existing LF-to-CRLF warnings for many dirty files.

11. First package attempt:

```powershell
dotnet build SariaMod.csproj --no-restore -v:minimal
```

Result: C# compilation succeeded and produced `bin\Debug\net6.0\SariaMod.dll`, but tModLoader packaging failed with:

```text
System.UnauthorizedAccessException: Access to the path 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod' is denied.
```

The running game was not stopped and the package was not manually overwritten.

12. Package retry after the visible process check:

```powershell
dotnet build SariaMod.csproj --no-restore -v:minimal
```

Result: C# compilation again succeeded, but packaging failed with the same `UnauthorizedAccessException` on the existing `.tmod` path. The package output was therefore not updated by this attempt.

13. Final compile check:

```powershell
dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal
```

Result: exit code 0.

14. One diagnostic command used an invalid working directory because `My Games` was accidentally omitted from the path. The command was rejected before execution with directory-not-found error 267. It did not read, write, or delete anything. The same check was immediately rerun with the correct repository path.

## Remaining concerns and next verification

The source and shader compile, but there has not yet been a fresh in-world run after these latest edits. The 11 GB issue is not marked resolved solely from the source audit.

The next controlled test should use a fresh two-player world, leave both players idle, keep Saria unsummoned, keep Warden vanity visible, leave the network profiler panel closed, and run for at least 10 minutes. A successful result should show memory staying near a stable plateau instead of rising by tens of MB/s, with no sudden multi-second red frame stalls.

If memory still rises after this change, the next isolation step should temporarily disable only the custom Warden shader binding while leaving the Warden equipment visibility path intact. That would distinguish a GPU/armor-shader resource problem from the duplicate visual preparation problem without adding high-frequency logging.

The network inspector remains available when explicitly opened. Opening it intentionally re-enables detailed packet copies and field strings, so it should not be used during the baseline no-diagnostic memory test.

The latest package is still blocked by the existing 333 MB `.tmod` path being denied. Closing any application or sync process holding that file, then rerunning the normal build command, is required before tModLoader can load this exact source attempt.

## Follow-up after the 17:29 current-package failure

The package-lock concern above was resolved before the next test. The next two-client run used a package rebuilt at 2026-09-02 17:28:24, immediately before the 17:29 session. The current package facts are:

- Path: `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`
- Length: 333,357,460 bytes.
- SHA-256: `023AE66C1E58F37AAA9786711E6BE0E22F3954A7396AE41DD1D7F42F26AF65E8`.
- Both clients reported the server package as `SariaMod v8.0.3[a3fd5697]`.
- The packaged `SariaMod.dll` and `bin\Debug\net6.0\SariaMod.dll` were both 1,764,352 bytes and had SHA-256 `0C256B3DF2BBBDE0F4C59E0606F5FF773DF73D487F87D6B4C46604D06E749B0D`.

The latest package therefore contained the Warden cleanup, packet-inspector gating, and 1,024-entry queue caps. Those changes did not solve the primary client leak.

### Exact failed-run evidence

The current-build run produced these files:

- `performance-samples-20260902-172912-460-SP-31636.csv`
- `performance-samples-20260902-172913-775-SP-37932.csv`
- `performance-samples-20260902-172936-949-SV-54172.csv`
- `performance-spikes-20260902-172912-460-SP-31636.jsonl`, 11,129,543 bytes.
- `performance-spikes-20260902-172913-775-SP-37932.jsonl`, 12,190,276 bytes.
- `performance-spikes-20260902-172936-949-SV-54172.jsonl`, 1,112,265 bytes.

Client process 31636 ran for 619.6 seconds and increased from 288.0 MiB to 9,713.8 MiB of `GC.GetTotalMemory(false)` managed memory. Its retained slope was about 15.34 MiB/s. Client process 37932 ran for 621.8 seconds and increased from 288.0 MiB to 9,164.2 MiB, about 14.33 MiB/s. The server ran for 599.1 seconds and remained near 600 to 610 MiB.

Both clients entered the world within 184 milliseconds of one another. Their world-aligned memory curves had correlation 0.99810. During the first clean world minute, they retained 16.919 and 17.043 MiB/s respectively. Across all 12 September 2 multiplayer-client sessions, the median retained slope was 15.552 MiB/s and the mean first-minute slope was 17.256 MiB/s. At 60 updates per second, that is approximately 246 to 290 KiB retained per multiplayer-client update.

The newest clients reported generation 2 collections while the baseline kept rising. Client 31636 recorded 26 generation 2 collections and client 37932 recorded 24. Later generation 2 intervals reclaimed little or no memory. This rules out an ordinary temporary allocation backlog waiting for a full collection.

Severe lag followed the memory growth instead of preceding it. Both clients remained near 60 FPS and 60 UPS while allocating roughly 35 to 48 MiB/s. Repeated half-second stalls began around 2.9 to 3.0 GiB, and multi-second stalls appeared later around 6 GiB.

Saria remained absent (`counter_SariaForm=-1`), projectiles were zero, heated tiles were zero, mask-cache entries were zero, and the server remained flat. Warden logs were absent from the current 513-line general diagnostic file.

### Supervisor escalation and non-repetition decision

Repeated implementation failures activated the project supervisor and failure-ledger rules. Whis reviewed the investigation and required exact package provenance plus managed-retention evidence. Omega Shenron catalogued the prior attempts and prohibited another materially equivalent Warden, packet, diagnostic-queue, HealBall, or broad speculative change.

The current evidence-based approach is different from every failed implementation: trace the deterministic multiplayer-client object lifetime that retains one graph per update, remove that strong root, and verify the result against the measured per-update slope.

### Independent audit results

- Bulma analyzed every September 2 performance session. The leak occurs in all 12 multiplayer-client world sessions at a median 15.552 MiB/s retained slope, while eight servers remain flat. The measured signature is about 621 KiB allocated and 265 to 290 KiB retained per 60-Hz update.
- Piccolo audited the current Warden source, compiled IL, effect registration, FNA parameter behavior, package contents, and unload path. The Warden path is bounded and cannot create the measured managed allocation or retention.
- Vegeta audited the core profiler, UI snapshots, hitch captures, hookshot diagnostics, and writer queues. Their retained structures are bounded far below 9 GiB. The profiler has avoidable output churn but is not the primary leak.
- Trunks audited every hook registration and teardown. Duplicate hook log lines have distinct intentional owners. There is one mod load and one packet hook per client. No repeated hook installation explains the run.
- Android 18 audited available external diagnostics and recommended an early/late managed heap comparison on one client while preserving the other as an unprofiled control.
- Tien traced the exact multiplayer-client clone lifecycle and found the strong root described below.

### Identified root cause

`Items/Bands/Hookshot.cs` currently contains this process-wide registry at lines 77 and 78:

```csharp
private static readonly HashSet<HookshotPlayer> RegisteredPlayers = new HashSet<HookshotPlayer>();
private static readonly object RegisteredPlayersLock = new object();
```

Every `HookshotPlayer.Initialize()` adds its instance at current lines 1317 and 1318:

```csharp
lock (RegisteredPlayersLock)
    RegisteredPlayers.Add(this);
```

The installed tModLoader 1.4.3.6 IL establishes the retaining lifecycle:

1. Multiplayer-client `Main.DoUpdate` invokes `TrySyncingMyPlayer()` each update.
2. `TrySyncingMyPlayer()` replaces `Main.clientPlayer` with `Main.player[Main.myPlayer].clientClone()`.
3. `Player.clientClone()` constructs a new `Player`.
4. The `Player` constructor calls `PlayerLoader.SetupPlayer()`.
5. `SetupPlayer()` constructs every `ModPlayer` and calls `Initialize()`.
6. The transient clone's new `HookshotPlayer` is inserted into the static `RegisteredPlayers` set.
7. Every retained `HookshotPlayer` retains its owning cloned `Player`, including its inventory, banks, arrays, and all other ModPlayer objects.

The server never executes this multiplayer-client clone loop, matching the flat server memory. A retained cloned-player graph of approximately 246 to 290 KiB per update matches the measured client slope exactly.

The same registry causes a second amplification. `SariaModSystem.OnPostDraw_CheckFocus()` currently calls `HookshotPlayer.StopAllHookshotChainSounds()` after every rendered frame while the window is unfocused. That method currently allocates an array equal to the growing set size:

```csharp
HookshotPlayer[] registeredPlayers;
lock (RegisteredPlayersLock)
{
    registeredPlayers = new HookshotPlayer[RegisteredPlayers.Count];
    RegisteredPlayers.CopyTo(registeredPlayers);
}
```

After roughly 35,000 leaked updates, this creates an approximately 280 KiB array and traverses all leaked clones every unfocused frame. This explains why the background client's allocation rate rises and why the lag becomes abruptly severe.

### Proposed isolated correction awaiting Omega Shenron review

No project source was changed for this correction at the time this section was written. The proposed isolated change is:

1. Delete the static `RegisteredPlayers` and `RegisteredPlayersLock` fields.
2. Delete the `RegisteredPlayers.Add(this)` registration from `Initialize()`.
3. Reimplement `StopAllHookshotChainSounds()` as an allocation-free loop over the canonical fixed `Main.player` array.
4. Delete `ClearRegisteredPlayers()` and its call from `SariaMod.Unload()`.
5. Run global sound cleanup only on an actual focus-loss transition, plus world/mod unload, instead of on every unfocused rendered frame.

The falsification criterion is exact: if this is the owner, a fresh multiplayer-client run must no longer retain 14 to 17 MiB/s, while ordinary tModLoader client-clone allocation may still appear in transient allocation throughput. If the retained baseline continues, the change is rejected and the external heap census will identify the next root.

## Bounded external heap diagnostic

To avoid adding more in-mod logging, a standalone read-only heap tool was created outside the mod repository:

- `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\SariaHeapInspector\SariaHeapInspector.csproj`
- `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\SariaHeapInspector\Program.cs`

Both files were new, so their old text was absent. The project references the already-cached `Microsoft.Diagnostics.Runtime` 3.1.512801 package and targets the same .NET 6 runtime family as tModLoader. `Program.cs` accepts a PID and bounded output directory, takes a Windows process snapshot, walks live managed objects, reports type/count/size and generation distribution, optionally scans incoming reference types, and can find GC-root paths for a requested exact type. It does not modify the target process or add a persistent in-mod hook.

The tool was tested three times against its own controlled `--victim` mode, which retained 64 one-MiB arrays. It consistently found 66 `System.Byte[]` objects totaling 64.1 MiB. The root-path test found the expected chain:

```text
Stack root
  -> System.Collections.Generic.List<System.Byte[]>
  -> System.Byte[][]
  -> System.Byte[]
```

Every temporary `TestOutput` directory created by those validation runs was resolved to its exact absolute path and removed after inspection. No heap dumps or continuously growing diagnostic files were left behind.

## Follow-up commands and results

Read-only and diagnostic commands run in this follow-up included:

- `git status --short`: confirmed the worktree was already heavily dirty and that changes outside this investigation must be preserved.
- `rg --files` against cached `Microsoft.Diagnostics.Runtime` and `Microsoft.Diagnostics.NETCore.Client` packages: confirmed compatible net6.0 assemblies are present locally.
- `Get-Content` of `tModLoader.runtimeconfig.json`: confirmed tModLoader targets .NET 6.0.
- `rg` against ClrMD XML documentation: confirmed live-process snapshot attachment, heap-object enumeration, generation lookup, incoming references, root enumeration, and `GCRoot` path support.
- PowerShell reflection over `Microsoft.Diagnostics.Runtime.GCRoot`: confirmed public constructors and `EnumerateRootPaths`/`FindPathFrom` APIs.
- Three `dotnet build SariaHeapInspector.csproj --no-restore -v:minimal` validations: all completed with zero errors. The expected .NET 6 end-of-support and unreachable NuGet vulnerability-feed warnings remained.
- Three controlled victim launches and heap inspections: all found the intentionally retained 64 MiB byte-array payload.
- `Get-Process` checks: no tModLoader process was active while the external tool was being prepared.
- Date-filtered `Import-Csv` calculations over the newest client/server files: established generation-collection counts, memory deltas, world-entry timing, retained slopes, and server stability.
- `Get-Content` and `rg` reads of `Items/Bands/Hookshot.cs`, `SariaMod.cs`, and `SariaModSystem.cs`: confirmed the static registry, per-instance registration, unload-only clear, per-unfocused-frame array copy, and all callers.
- `git diff -- Items/Bands/Hookshot.cs SariaMod.cs SariaModSystem.cs`: confirmed these files already contain extensive user changes and isolated the current registry code in that context.

Command errors in this follow-up:

- Two PowerShell calculations initially attempted to pipe a `foreach` block directly and produced `ParserError: An empty pipe element is not allowed`. Both were rerun with an intermediate array and succeeded. No files were changed.
- The first heap-tool build call reached its 30-second yield after restore and did not report a final exit code in that call. A subsequent `--no-restore` build completed with exit code 0.
- An early hypothesis incorrectly treated `LifeDewVisuals.PlayerGlowTextureSize` as 256 before the source was opened. The actual constant is 65, the resulting array is only about 16.5 KiB, and the texture is cached and disposed. This hypothesis was immediately rejected without a source change.

## Separate accumulating-disk findings

These are real cleanup problems but are not being mixed into the isolated memory-root correction:

- `SariaModLogs` currently contains 2,256 files totaling about 1,212.8 MiB.
- Performance spike files account for about 657 MiB.
- Session samples account for about 202.9 MiB.
- Duplicate live sample files account for about 201.5 MiB.
- Performance telemetry writes each sample to both a session file and a live file and has no age, count, or total-size retention policy.
- `Performance/LiveCapture` contains 2,848 files totaling about 369.2 MiB, and those JPEG frames are currently packaged into the 333 MB `.tmod`.

A separate, independently verifiable cleanup will make continuous telemetry opt-in or bounded, eliminate duplicate sample output, add retention pruning, and exclude development captures/ledgers/test artifacts from the `.tmod`. Those changes must remain separate from the live-memory fix so the decisive test has one causal variable.

## Omega Shenron review outcome

Omega Shenron read the complete ledger and authorized exactly one isolated Hookshot lifetime correction. The review found that this approach is not a repeat of any Warden, packet, queue, profiler, HealBall, or logging attempt. The static root, multiplayer-client clone lifecycle, server/client split, per-update frequency, and measured clone-sized retention together were judged sufficient to implement without waiting for an additional heap dump.

Omega Shenron's guardrails were followed:

- No replacement registry, weak collection, periodic clear, or event-held player reference was introduced.
- The strong registry was removed rather than conditionally bypassed.
- Cleanup scans only the fixed `Main.player` array.
- The scan uses no LINQ, `ToArray`, temporary collection, or retained player reference.
- Focus cleanup runs only on the focused-to-unfocused transition.
- Existing per-instance cleanup, world-unload cleanup, and mod-unload cleanup remain.
- No Warden, packet, queue, HealBall, telemetry-retention, packaging, or unrelated change was included in the implementation.
- No per-update, per-player, per-draw, or per-frame diagnostic logging was added.

## Exact Hookshot lifetime correction

### `Items/Bands/Hookshot.cs`

The now-unused collection import was removed.

Old text:

```csharp
using System.Collections.Generic;
```

New text: absent.

The process-wide strong registry was removed.

Old text:

```csharp
private static readonly HashSet<HookshotPlayer> RegisteredPlayers = new HashSet<HookshotPlayer>();
private static readonly object RegisteredPlayersLock = new object();
```

New text: absent.

The allocating registry snapshot and registry clear were replaced with an allocation-free canonical-player scan.

Old text:

```csharp
internal static void StopAllHookshotChainSounds()
{
    HookshotPlayer[] registeredPlayers;
    lock (RegisteredPlayersLock)
    {
        registeredPlayers = new HookshotPlayer[RegisteredPlayers.Count];
        RegisteredPlayers.CopyTo(registeredPlayers);
    }

    foreach (HookshotPlayer hookshotPlayer in registeredPlayers)
        hookshotPlayer.StopHookshotChainSound();
}

internal static void ClearRegisteredPlayers()
{
    lock (RegisteredPlayersLock)
        RegisteredPlayers.Clear();
}
```

New text:

```csharp
internal static void StopAllHookshotChainSounds()
{
    Player[] players = Main.player;
    if (players == null)
        return;

    for (int i = 0; i < players.Length; i++)
    {
        Player player = players[i];
        if (player != null && player.TryGetModPlayer(out HookshotPlayer hookshotPlayer))
            hookshotPlayer.StopHookshotChainSound();
    }
}
```

The clone-capturing registration was removed from `Initialize()`.

Old text:

```csharp
forceHoldItemType = -1;
lock (RegisteredPlayersLock)
    RegisteredPlayers.Add(this);
```

New text:

```csharp
forceHoldItemType = -1;
```

No other `HookshotPlayer.Initialize()` reset changed.

### `SariaMod.cs`

The obsolete registry-clear call was removed while sound cleanup remains.

Old text:

```csharp
Items.Bands.HookshotPlayer.StopAllHookshotChainSounds();
Items.Bands.HookshotPlayer.ClearRegisteredPlayers();
Diagnostics.SariaDebug.Shutdown();
```

New text:

```csharp
Items.Bands.HookshotPlayer.StopAllHookshotChainSounds();
Diagnostics.SariaDebug.Shutdown();
```

### `SariaModSystem.cs`

The every-unfocused-frame cleanup was removed.

Old text:

```csharp
if (Main.gameMenu || !Main.hasFocus)
    HookshotPlayer.StopAllHookshotChainSounds();

if (Main.gameMenu)
    return;
```

New text:

```csharp
if (Main.gameMenu)
    return;
```

The cleanup was added to the existing scalar focus-transition branch.

Old text:

```csharp
if (currentFocus != lastKnownFocusState)
{
    lastKnownFocusState = currentFocus;
    LoopingSoundManager.SetFocus(currentFocus);
```

New text:

```csharp
if (currentFocus != lastKnownFocusState)
{
    lastKnownFocusState = currentFocus;

    if (!currentFocus)
        HookshotPlayer.StopAllHookshotChainSounds();

    LoopingSoundManager.SetFocus(currentFocus);
```

`SariaModSystem.Unload()` and `SariaModSystem.OnWorldUnload()` still call `StopAllHookshotChainSounds()`.

## Correction validation and package provenance

1. Source-symbol check:

```powershell
rg -n "RegisteredPlayers|RegisteredPlayersLock|ClearRegisteredPlayers" Items\Bands\Hookshot.cs SariaMod.cs SariaModSystem.cs
```

Result: exit code 1 with no matches, which is the expected successful absence result.

2. Whitespace check:

```powershell
git diff --check -- Items\Bands\Hookshot.cs SariaMod.cs SariaModSystem.cs
```

Result: exit code 0. Git emitted only the existing LF-to-CRLF notices.

3. Compile validation:

```powershell
dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal
```

Result: exit code 0. The repository's existing compiler warnings remained; the correction introduced no compile error.

4. Initial package attempt inside the restricted workspace sandbox:

```powershell
dotnet build SariaMod.csproj --no-restore -v:minimal
```

Result: C# compilation succeeded, then packaging received `UnauthorizedAccessException` for the external `tModLoader-1.4.3\Mods\SariaMod.tmod` path. No tModLoader process was running. This was a sandbox write-boundary failure, not a source or package lock.

5. Approved normal package build outside that sandbox boundary:

```powershell
dotnet build SariaMod.csproj --no-restore -v:minimal
```

Result: exit code 0, zero warnings in the packaging invocation, zero errors, and `Build succeeded`.

6. The new package was opened through tModLoader's own `TmodFile` API and inspected:

- Package path: `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`.
- Package timestamp: 2026-09-02 18:03:39 local time.
- Package length: 333,361,915 bytes.
- Package SHA-256: `0CA0251C56719BD0A27259AB6E9B48F1D46F3C8C260B4604BF8F25C5B862B62C`.
- Entry count: 3,792.
- Packaged DLL length: 1,763,840 bytes.
- Packaged DLL SHA-256: `12FF2D966138A52414071E0592C8AEAA71C0D9D565E10577E8D0D48412FADF2C`.
- Local compiled DLL had the same length and SHA-256.
- UTF-8 symbol scans of the packaged DLL found neither `RegisteredPlayers` nor `RegisteredPlayersLock`.

7. Mono.Cecil inspected the actual built DLL. `HookshotPlayer` has no static player collection field. Its `Initialize()` IL contains only field resets and returns. `StopAllHookshotChainSounds()` loads `Terraria.Main.player`, loops over that fixed array, calls `TryGetModPlayer<HookshotPlayer>()`, and invokes `StopHookshotChainSound()`. It contains no `newarr`, collection construction, LINQ call, static player-field write, or registry operation.

## Runtime status after the isolated correction

At the time the package was produced, no tModLoader process was running. Runtime resolution is therefore not being claimed from compilation alone. The decisive test is the same two-client idle multiplayer world for at least six minutes using package SHA-256 `0CA0251C56719BD0A27259AB6E9B48F1D46F3C8C260B4604BF8F25C5B862B62C`.

The previous implementation crossed 2.9 GiB and began repeated half-second stalls after about 140 seconds. Strong success means the new clients remain on a bounded or collectible sawtooth memory baseline rather than retaining 14 to 17 MiB/s. A large reduction with a smaller residual slope will be treated as partial confirmation, not complete resolution. An unchanged 14 to 17 MiB/s slope will falsify this as the primary cause and trigger the already prepared bounded heap census, not another speculative source change.

## Yamcha independent retention and render audit

Yamcha completed an independent read-only audit after the correction was packaged. No file was edited by this agent.

The audit independently reconstructed the complete retention chain from the installed tModLoader IL and PDB:

```text
Main.DoUpdate (multiplayer client, every update)
  -> Main.TrySyncingMyPlayer
  -> Main.player[Main.myPlayer].clientClone()
  -> new Player()
  -> PlayerLoader.SetupPlayer
  -> one new instance of every ModPlayer
  -> HookshotPlayer.Initialize
  -> former static RegisteredPlayers.Add(this)
  -> cloned Player and its inventory, armor, dyes, banks, buffs, and ModPlayer array remain rooted
```

The audit confirmed that the static registry had no legitimate gameplay, networking, camera, projectile, or drawing consumer. Its only consumer was the all-chain-sounds shutdown routine. It also independently checked the replacement and found it bounded by `Main.player`, allocation-free at the collection level, safe for inactive player slots, and safe to exclude transient `Main.clientPlayer` clones because their sound field initializes to null and `HookshotPlayer` does not copy it through `clientClone` or `CopyClientState`.

The measured rate fits the exact object-creation path:

- 246 KiB retained per update at 60 updates per second is 14.41 MiB/s.
- 290 KiB retained per update at 60 updates per second is 16.99 MiB/s.
- The failed clients retained approximately 14 to 17 MiB/s.
- The dedicated server did not execute `TrySyncingMyPlayer`, matching its stable heap.

The former unfocused-client behavior amplified the leak. Every draw while unfocused copied the entire growing registry into a new array and walked it. With two clients on one computer, this produced an increasingly expensive allocation and scan on the background client, explaining freeze-like stalls after the retained heap grew large.

Files and installed code inspected during this final audit included:

- `Items/Bands/Hookshot.cs`
- `SariaModSystem.cs`
- `SariaMod.cs`
- `Performance/UI/PerformanceProfilerUISystem.cs`
- `SariaMod/Diagnostics/NetworkProfilerUISystem.cs`
- `Items/zTalking/SariaUISystem.cs`
- `Items/zTalking/DialogueEditorUISystem.cs`
- `Items/Strange/DerpyRodUISystem.cs`
- `Items/Strange/TestingStaffUISystem.cs`
- `Items/Strange/FeelingRodUISystem.cs`
- `Items/Strange/SariaDebugUISystem.cs`
- `Items/Sapphire/WaterBallDrawSystem.cs`
- `SariaMod/TileGlow/TileGlowManager.cs`
- `SariaMod/TileGlow/TileHeatManager.cs`
- `SariaMod/Gores/FrozenGoreSystem.cs`
- `SariaMod/Gores/BurnedGoreSystem.cs`
- `FairyGlobalNPC.cs`
- `SariaMod/Visuals/BurningBodyFlameVisuals.cs`
- `Items/Bands/HookshotCursorOverlay.cs`
- `Items/zPearls/OcarinaTimeSystem.cs`
- `Items/zPearls/OcarinaOfTimeUI.cs`
- `Items/Ruby/EruptionVisualLimits.cs`
- Installed `tModLoader.dll` and its PDB, specifically `Main.DoUpdate`, `Main.TrySyncingMyPlayer`, `Player.clientClone`, `Player..ctor`, `PlayerLoader.SetupPlayer`, `PlayerLoader.NewInstances`, `PlayerLoader.clientClone`, `ModPlayer.Player`, and the default `ModPlayer.clientClone`.

The remaining render systems were either bounded, explicitly cleared, or gated out of the zero-Saria, zero-projectile reproduction. One separate latent issue was recorded for later isolation: `WaterBallDrawSystem` has an unbounded set of previously logged projectile identities that clears only during mod unload. It cannot explain this reproduction because no projectile existed, but it should be removed or bounded with the diagnostic cleanup work.

Yamcha's read-only command work comprised repository-wide `rg` inventories, focused `Get-Content` reads, `git diff`, `git status`, `git blame`, and Mono.Cecil inspection. Non-destructive command issues were recorded: some empty `rg` searches, invalid Windows literal wildcard paths, PowerShell range expression type errors, truncated broad output, and an abandoned broad binary-string search before switching to precise Mono.Cecil inspection.

## Post-package waiting status

Commands run after packaging while waiting for the fresh test:

```powershell
Get-Process -Name tModLoader -ErrorAction SilentlyContinue | Select-Object Id, StartTime, PrivateMemorySize64, WorkingSet64, MainWindowTitle
```

Result: exit code 1 with no output. No tModLoader process was running, so no corrected runtime sample was available yet.

```powershell
git status --short
git diff -- Items/Bands/Hookshot.cs SariaMod.cs SariaModSystem.cs
Get-Content -LiteralPath 'Performance\\11GBMemoryInvestigationWorkLog.md' -Tail 160
rg -n "Yamcha|WaterBallDrawSystem|No tModLoader|18:03|Current replacement" Performance\\11GBMemoryInvestigationWorkLog.md
```

Results: the working tree remains extensively dirty with the user's pre-existing work. The focused diff still contains the isolated correction among earlier unrelated edits in those large files. No unrelated working-tree content was reset, reformatted, moved, or deleted. The work-log searches confirmed the new independent-audit section had not yet been recorded before this append.

## Gohan independent static-root audit

Gohan independently confirmed the same deterministic client-only root using installed tModLoader 1.4.3.6 IL, repository source, and the two September 2 telemetry files. No file or external state was changed by this agent.

The independently calculated failing slopes were:

- Client PID 31636: 396.1 MiB to 9,713.8 MiB over 601 seconds, 15.50 MiB/s, equivalent to 264.6 KiB retained per 60 Hz update.
- Client PID 37932: 398.4 MiB to 9,164.2 MiB over 600.2 seconds, 14.60 MiB/s, equivalent to 249.3 KiB retained per update.
- Both clients had no Saria, zero projectiles at the end, zero mask-cache entries, and zero heated tiles.
- The server stayed effectively flat because it does not execute the multiplayer-client clone loop.

Gohan found no legitimate consumer for the historical process-wide registry. He verified that all cleanup callers only need canonical world-player slots, that networking clones never execute gameplay updates or create a chain sound, and that the current fixed-array scan preserves focus-loss, world-unload, and mod-unload cleanup without retaining clones.

His ranked technical shortlist was: historical `HookshotPlayer.RegisteredPlayers` as the confirmed primary root; hitch telemetry as secondary bounded memory churn and potentially large disk output; bounded gore registries; and looping-sound wrappers that enlarge each retained clone but do not independently root clones. Body masks, WaterBall, Rova, flame, heat, Warden shader, cloud replacement, and texture readbacks were inactive or bounded in the no-Saria reproduction.

Files specifically traced included `Items/Bands/Hookshot.cs`, `SariaModSystem.cs`, `SariaMod.cs`, `Performance/PerformanceProfiler.cs`, `Performance/PerformanceTelemetryWriter.cs`, `SariaMod/Gores/FrozenGoreSystem.cs`, `SariaMod/Gores/BurnedGoreSystem.cs`, `FairyPlayerMiscEffects.cs`, `FadingSoundPlayer.cs`, and `LoopingSoundManager.cs`, plus the Warden, cloud, mask, heat, WaterBall, Rova, dialogue-texture, UI-layer, and diagnostic systems. Installed tModLoader IL was inspected with the locally cached dnlib library. One null-unsafe IL filter and two PowerShell range-print expressions failed non-destructively and were rerun with null checks and simpler loops. An official-source web search returned no result and contributed no evidence.

## Separate diagnostic and artifact disk-growth audit

This work remains isolated from the corrected memory package until the client runtime test is complete. Read-only inspection found the following current directory totals in `tModLoader-1.4.3\SariaModLogs`:

| Kind | Files | Size | Newest observed |
|---|---:|---:|---|
| `performance-spikes-*` | 559 | 658.5 MiB | 2026-09-02 18:09:48 |
| `performance-samples-*` | 559 | 203.1 MiB | 2026-09-02 18:09:48 |
| `performance-live-*` | 545 | 201.6 MiB | 2026-09-02 18:09:48 |
| Other diagnostic files | 413 | 144.0 MiB | 2026-09-02 18:09:49 |
| `hookshot-right-click-*` | 213 | 7.4 MiB | 2026-09-02 18:09:48 |
| Shared `debugsaria*` files | 3 | below 0.1 MiB | 2026-09-02 18:09:49 |

`PerformanceTelemetryWriter.Initialize()` currently starts recording automatically on every mod load and creates four process-unique files. Every one-second sample is written twice, once to `performance-live-*` and again to `performance-samples-*`. The in-memory queue is capped at 1,024 records, so it is not the 9 GiB retained-heap source, but there is no age, count, or byte-budget retention policy for completed files. Hitch captures can create much larger `performance-spikes-*` output once the game is already stalling. The automatic duplicate sample stream and unbounded historical files explain the observed disk growth.

`SariaDebug` uses a bounded 1,024-entry producer queue, but the process-unique owner and client follow-trace files also have no historical retention policy. The three shared `debugsaria*` files are recreated per mod-load session and are currently negligible. Repository `Performance\LiveCapture` contains 2,848 capture artifacts, approximately 369.2 MiB, and no `buildIgnore` currently excludes it, explaining most of the 333 MiB development package.

Read-only commands used for this disk audit:

```powershell
rg -n --glob '*.cs' --glob '*.csproj' --glob 'build.txt' "SariaModLogs|performance-samples|LiveCapture|File\.(Append|AppendAllText|WriteAllText|Create)|StreamWriter|Directory\.CreateDirectory|buildIgnore|includeSource" .
rg --files Performance | Sort-Object
Get-Content -LiteralPath 'build.txt'
Get-Content -LiteralPath 'SariaMod.csproj'
```

The `rg --files` output was very large because it enumerated every recorded JPEG under `Performance\LiveCapture`; output was truncated after confirming the scope. `build.txt` contains only display name, author, version, and build version. The project excludes `Tests\**\*.cs` from compilation but has no package-artifact exclusion.

```powershell
$p='Performance\PerformanceTelemetryWriter.cs'; $lines=Get-Content -LiteralPath $p; ...
$p='SariaMod\Diagnostics\SariaDebug.cs'; $lines=Get-Content -LiteralPath $p; ...
rg -n --glob '*.cs' "PerformanceTelemetryWriter\.|SariaDebug\.(Log|LogSilent|Initialize|Shutdown)|Warden|IceGoreTrace|IceWaterBallStuckDiagnostics" .
$p='Performance\PerformanceProfiler.cs'; $lines=Get-Content -LiteralPath $p; ...
Get-ChildItem -LiteralPath 'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\SariaModLogs' -File | Group-Object ...
```

Files inspected in these commands were `Performance/PerformanceTelemetryWriter.cs`, `Performance/PerformanceProfiler.cs`, `SariaMod/Diagnostics/SariaDebug.cs`, `build.txt`, `SariaMod.csproj`, and all call-site filenames returned by the focused `rg` search. No diagnostic file was deleted or rewritten. Prevention changes remain pending so the current package hash and isolated memory experiment stay unchanged.

## Chi-Chi disk and package audit

Chi-Chi completed a separate read-only audit. No file, package, or historical diagnostic was edited or deleted. Exact current inventory at the agent's stable snapshot was 2,256 files and 1,212.828 MiB under `SariaModLogs`, spanning 41.929 days and averaging 28.926 MiB plus 53.81 files per day. The category snapshot was 553 spike files at 656.98 MiB, 553 timestamped sample files at 202.93 MiB, 539 live sample files at 201.48 MiB, 400 follow traces at 144.00 MiB, 207 hookshot captures at 7.35 MiB, and four fixed-name text files at 0.08 MiB.

Every one of the 539 live CSV files was paired by role and PID to its corresponding timestamped session CSV and SHA-256 compared. All 539 pairs were byte-for-byte identical, proving 211,271,147 bytes, or 201.484 MiB, of duplicate output. The duplicate comes directly from the two writes in `PerformanceTelemetryWriter.WriterLoop()`.

The current package at 18:03:39 contained 3,792 entries and 333,131,648 stored payload bytes. Package manifest inspection corrected an earlier suspicion: root `.vs`, `.git`, `.github`, `bin`, and `obj` were already excluded. The dominant package garbage is exactly 2,848 entries under `Performance/LiveCapture`, with 287,499,599 stored bytes, or 274.18 MiB and 86.24 percent of the package. Another 55 nested `Tests/bin` and `Tests/obj` outputs contribute 568,328 stored bytes. Fourteen Markdown work logs and ledgers contribute only 64,729 stored bytes.

Chi-Chi inspected the installed tModLoader 1.4.3.6 `BuildProperties`, `ModCompile`, and `TmodFile` implementations with Mono.Cecil. `buildIgnore` is one comma-separated property; masks are trimmed, slash-normalized, case-insensitive whole-relative-path matches, where `*` also spans directory separators and `?` matches one character. Repeating the property replaces rather than appends, so all masks must be on one line. A candidate mask line was tested through the installed matcher against the actual 3,792-entry manifest. It matched 2,928 entries and 288,167,018 stored bytes, leaving 864 entries and 44,964,630 bytes, or 42.882 MiB, without excluding the mod DLL, PDB, icon, description, music, sounds, or runtime assets.

The exact proposed `build.txt` addition, not yet applied because the active memory package must stay unchanged through its runtime test, is:

```text
buildIgnore = Performance\LiveCapture\*, Performance\HeapCaptures\*, Tests\*, TestResults\*, Backup files\*, *.md, Learning\*, Extras\SariaRefactorPlan.txt, Properties\*, AlphaCounterSystem_Explanation.txt, client-crashlog.txt, fake-messagebox.txt, MusicTracks.txt, Tasks for next day.txt, SariaModLogs\*, debugsaria*.txt, performance-live-*.csv, performance-samples-*.csv, performance-spikes-*.jsonl, hookshot-right-click-*.csv, saria-follow-trace-*.tsv, *.gcdump, *.diagsession, *.etl, *.blg, *.dmp, .vs\*, .git\*, .github\*, .codex\*, .agents\*, bin\*, obj\*
```

The validated prevention design is to alias `LiveLogPath` to the single session CSV and remove its second writer; make telemetry and follow tracing opt-in after the current heap test; lazily create spike, hookshot, and trace files only on first use; cap individual files; retain at most nine three-process sessions and seven days; impose a 128 MiB budget only over known SariaMod diagnostic filenames; never delete unknown or recently modified files; and use an exclusive cleanup lock so simultaneous clients cannot prune each other's active files. Existing historical data remains untouched pending explicit cleanup authority.

Files inspected by Chi-Chi were `build.txt`, `.gitignore`, `SariaMod.csproj`, `Performance/PerformanceTelemetryWriter.cs`, `Performance/PerformanceProfiler.cs`, `Performance/PerformanceProfilerSystem.cs`, `SariaMod/Diagnostics/SariaDebug.cs`, `Performance/LiveCapture/Capture-SariaClients.ps1`, all 2,256 current log files, every entry in both observed package versions, installed `tModLoader.dll`, installed `Mono.Cecil.dll`, installed `Ionic.Zip.Reduced.dll`, the local ExampleMod `build.txt`, repository root artifact directories, every questionable packaged text/config path, all `LogFollowTrace` callers, and current Git tracking/ignore state for `Performance/LiveCapture`.

Principal read-only commands included `Get-ChildItem` inventory and grouping, `Get-Item`, `Get-FileHash -Algorithm SHA256`, repository and installation `rg` searches, Git tracking/ignore queries, installed matcher calls, package enumeration through `TmodFile`, and Mono.Cecil method inspection. Non-destructive errors were: a `foreach` expression piped directly and corrected through an array; an obsolete `Terraria.ModLoader.IO.TmodFile` namespace corrected to `Terraria.ModLoader.Core.TmodFile`; PowerShell auto-enumeration of `TmodFile` corrected with `Write-Output -NoEnumerate`; default reflection flags missing `Close`; a static-versus-instance `FitsMask` invocation corrected after Cecil inspection; a broad binary search replaced by targeted inspection; and an overly granular trace grouping corrected to owner/client grouping.

## Goku allocation-topology audit

Goku completed a separate read-only IL and allocation audit and confirmed the old registry as the only candidate matching role, timing, frequency, and retained size. No file was changed. His inspection counted 946 declared `Player` instance fields, 44 `newarr` sites and 38 `newobj` sites in the constructor, and 260 cloned inventory/equipment/bank `Item` objects per `clientClone`. tModLoader's `Item.Clone()` also creates a closure, delegate, LINQ `Select` iterator, and global-item array per item. This explains why total allocation remains high after the fix while retained memory should become collectible.

Goku verified the current DLL SHA-256 `12FF2D966138A52414071E0592C8AEAA71C0D9D565E10577E8D0D48412FADF2C`, no registry field, no `ClearRegisteredPlayers`, no collection mutation in `Initialize`, and a bounded `Main.player` scan in `StopAllHookshotChainSounds`. He also scanned every current SariaMod `ModPlayer.Initialize` override and found no second static collection registration.

Files inspected included the pre-fix and current `SariaMod.dll` and PDB, installed `tModLoader.dll`, Mono.Cecil, and the source paths for Hookshot, system teardown, players, global NPC/projectile state, perception/spawning, Rova networking, UI systems, lightning projectiles, drawing extensions, burning masks, tile heat/glow, optimized heat rendering, body masks, psychic eyes, silhouettes, texture swaps, dialogue faces, frozen/charred/burned visuals, Life Dew, gore, clouds, sound lifecycle, and telemetry. Commands were read-only `rg`, `Get-Item`, `Get-FileHash`, `Get-Process`, and Mono.Cecil analyses. Corrected non-destructive errors included a PowerShell variable-colon parser error, truncated broad output, several guessed paths resolved by `rg --files`, an external-type resolver failure avoided without `Resolve()`, and a null-operand IL scan replaced by the targeted successful scan.

## Corrected runtime test, start and early heap census

The user reported both clients in-world. Current processes are .NET host processes rather than processes named `tModLoader`:

| Role | PID | Process start | Private bytes at 18:10:51 | Managed bytes at 18:10:51 |
|---|---:|---|---:|---:|
| Client | 51968 | 18:09:33 | 2,170.6 MiB | 560.8 MiB |
| Client | 35488 | 18:09:32 | 2,185.9 MiB | 560.6 MiB |
| Server | 26352 | 18:09:54 | 771.7 MiB | 606.4 MiB |

The first attempted PID-formatting command used a PowerShell `foreach` block directly before a pipe and failed with `ParserError: An empty pipe element is not allowed`. It was rerun through a `$processRows` array. The role embedded in each telemetry filename is the role at writer initialization; row-level `role` correctly changed to `MC` once each client joined.

The external heap inspector usage check was:

```powershell
dotnet run --project '...\SariaHeapInspector.csproj' -- --help
```

It printed usage and exited 1 because `--help` is not a recognized argument. A first direct live attach to PID 51968 failed with `InvalidOperationException: Unable to suspend threads`. A normal snapshot attach then failed with access denied and its fallback failed to suspend. The same read-only command was approved outside the restricted sandbox and succeeded. Snapshot creation reported Windows error 1450, then the inspector's suspended-live fallback walked the heap successfully.

Baseline heap census at 18:11:37:

- 1,393,189 valid managed objects.
- 598.9 MiB total live managed size.
- 297 `Terraria.Player` objects totaling 907.2 KiB.
- 295 exact `SariaMod.Items.Bands.HookshotPlayer` instances.
- Ten root paths found for three sampled HookshotPlayer instances.
- Output: `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\HeapCaptures\corrected-baseline-51968\heap-census-20260902-181137-841-pid-51968.json` and companion types CSV.

At 18:12:28, 149 to 153 seconds of multiplayer rows were available. Client 51968 was 540.3 MiB managed with a whole-run regression slope of 0.028 MiB/s. Client 35488 was 542.3 MiB with a slope of 0.191 MiB/s. Both remained near 60 FPS and 60 UPS. The former build retained 14 to 17 MiB/s and crossed roughly 2.9 GiB with repeated stalls near this elapsed time. This early result passes the former failure threshold but the six-minute watch remains active.

## Ten-minute corrected runtime result

The user requested extending the acceptance run through the former ten-minute crash window. Both clients remained in the same multiplayer world with Saria unsummoned. No player movement was required. Continuous CSV reads and OS private-byte samples were taken without modifying either game process. Three explicitly approved managed-heap censuses briefly paused PID 51968.

Matched first 625 seconds of multiplayer-client rows:

| PID | Samples | Duration | First joining sample | End | Steady range after 60s | Whole-run regression | Final 5-minute regression | Median allocation | Median FPS | Median UPS |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 51968 | 610 | 624.8s | 377.9 MiB | 540.7 MiB | 533.0 to 568.3 MiB | -0.0139 MiB/s | +0.0112 MiB/s | 35.42 MiB/s | 59.98 | 59.98 |
| 35488 | 613 | 624.9s | 380.9 MiB | 537.5 MiB | 533.5 to 565.0 MiB | +0.0025 MiB/s | +0.0163 MiB/s | 34.89 MiB/s | 59.98 | 59.98 |

The important distinction is between allocation and retention. tModLoader continued allocating approximately 35 MiB/s while constructing synchronization clones, but those clones were collected and the live heap stayed in a narrow sawtooth band. The old package retained 14 to 17 MiB/s and reached 9.16 to 9.71 GiB over the same period. At 621 and 625 seconds the live readings were 539.4 and 537.5 MiB, both near 60 FPS and UPS.

The dedicated server's 60-to-625-second control rows remained collectible as well, with a regression of -0.0603 MiB/s across a 542.3 to 647.7 MiB sawtooth range.

Managed heap census comparison for PID 51968:

| Census | Live size | Valid objects | `Terraria.Player` | Exact `HookshotPlayer` |
|---|---:|---:|---:|---:|
| Early, 18:11:37 | 598.9 MiB | 1,393,189 | 297 | 295 |
| Six minutes, 18:16:31 | 593.6 MiB | 1,331,440 | 286 | 285 |
| Ten minutes, 18:20:30 | 594.3 MiB | 1,329,599 | 286 | 285 |

The Player and HookshotPlayer populations decreased after the early census and were exactly unchanged between six and ten minutes. The former registry would have retained approximately 36,000 additional clone-owned HookshotPlayers over ten minutes at 60 updates per second. This directly proves the old per-update clone graphs are now collectible.

Heap outputs were written outside the mod source and outside `SariaModLogs`:

- `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\HeapCaptures\corrected-baseline-51968`
- `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\HeapCaptures\corrected-six-minutes-51968`
- `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\HeapCaptures\corrected-ten-minutes-51968`

The early direct attach failed because the restricted process could not suspend the client. A normal snapshot attempt then failed with access denied and its suspended fallback failed. The approved external retry reached the process; Windows snapshot creation returned error 1450, after which the tool's suspended-live fallback completed successfully. The six- and ten-minute Windows process snapshots completed normally. The .NET SDK emitted the existing net6 end-of-support and offline NuGet vulnerability-source warnings; these did not affect collection.

Two PowerShell monitoring-analysis commands initially failed with `ParserError: An empty pipe element is not allowed` because a `foreach` block was piped directly. Both were corrected by accumulating results in arrays before formatting. No game or diagnostic data was changed by those errors.

## Dende final Hookshot review

Dende independently inspected current source, the exact 18:03 package, packaged IL, installed tModLoader IL, current client/server logs, telemetry, and current debug output. No files were changed. The review passed the correction with no blocker: no strong player registry or registration call remained; canonical `Main.player` scanning covers every legitimate sound owner; synchronization clones initialize the sound field to null and never run the gameplay `PostUpdate` path; focus-loss cleanup is edge-triggered; and world/mod unload cleanup remains connected and idempotent.

Dende additionally confirmed the loaded package's tModLoader internal hash `BDE9CBBADA932DA189CBA770C1ED04DEF40FA410`, displayed multiplayer prefix `bde9cbba`, and both client logs reporting `SariaMod v8.0.3[bde9cbba]`. No C# source file was newer than that package before the test. The remaining manual behavior checks are Hookshot audio on local and remote focus loss, remote disconnect, world exit, mod unload, retraction, death, and incapacitation; the idle memory test did not create a Hookshot sound.

## Whis final primary-leak supervision

Whis confirmed that the corrected package had passed the old 140-second failure window by more than 99.8 percent relative reduction in retained slope, with correct package deployment and no looping or repeated speculative implementation. Whis required continuing through at least six minutes and comparing Player counts; both requirements passed, and the user extended the test to ten minutes. The later census also resolved Whis's concern about the initially elevated approximately 295-player baseline because the population decreased and then remained exactly fixed.

The causal attribution is isolated across package versions: the 17:28 failing package already contained the earlier Warden, packet-inspector, and bounded-queue work and still retained 14 to 17 MiB/s. The only source edits in the 18:02 correction window were the registry and cleanup changes in `Items/Bands/Hookshot.cs`, `SariaMod.cs`, and `SariaModSystem.cs`. The matched 18:03 package then eliminated the growth. This before/after control, exact rate fit, installed tModLoader clone chain, removed GC root, and stable object counts identify the Hookshot registry as the primary root rather than merely showing that a larger bundle happened to help.

## Separate diagnostic and package-garbage implementation

These changes were applied only after the isolated package completed its ten-minute test and heap census. They do not alter the proven Hookshot retention correction. Existing historical logs and captures were deliberately left untouched.

### `Performance/PerformanceTelemetryWriter.cs`

Added explicit file ceilings:

Old text:

```csharp
private const int MaximumPendingRecords = 1024;
```

New text:

```csharp
private const int MaximumPendingRecords = 1024;
private const long MaximumSampleFileBytes = 8L * 1024L * 1024L;
private const long MaximumSpikeFileBytes = 16L * 1024L * 1024L;
private const long MaximumHookshotFileBytes = 8L * 1024L * 1024L;
```

Removed the duplicate PID-based live CSV and retained API compatibility by aliasing it to the one session path:

Old text:

```csharp
LiveLogPath = Path.Combine(directory, "performance-live-" + role + "-" + process + ".csv");
SessionLogPath = Path.Combine(directory, "performance-samples-" + stem + ".csv");
```

New text:

```csharp
SessionLogPath = Path.Combine(directory, "performance-samples-" + stem + ".csv");
LiveLogPath = SessionLogPath;
```

Changed automatic recording to opt-in:

```csharp
// Old
_recording = true;

// New
_recording = false;
```

Hookshot records now require explicit recording:

```csharp
// Old
if (_writerThread == null || !_writerThread.IsAlive)

// New
if (!_recording || _writerThread == null || !_writerThread.IsAlive)
```

The writer loop no longer opens four files during every mod load. It now starts with null sample, spike, and hookshot writers; opens each file only upon the first accepted record of that type; writes samples once; and tracks encoded bytes before every line. The old unconditional block:

```csharp
liveWriter = OpenWriter(LiveLogPath, false);
sessionWriter = OpenWriter(SessionLogPath, false);
spikeWriter = OpenWriter(SpikeLogPath, false);
hookshotWriter = OpenWriter(HookshotLogPath, false);
...
liveWriter.WriteLine(record.Text);
sessionWriter.WriteLine(record.Text);
```

was replaced by per-record lazy initialization and one bounded `TryWriteLine(...)` call. `TryWriteLine` computes UTF-8 bytes including the newline, rejects a line that would cross the stream cap, writes it once, and advances the local byte count. Spike and hookshot files are not created unless those explicit diagnostic streams receive a record.

### `Performance/HookshotRightClickCapture.cs`

Normal gameplay no longer buffers up to eight 1,200-sample diagnostic sessions. `Record(...)` now returns immediately unless performance recording is explicitly enabled. `End(...)` removes any old session and returns with state `disabled` when recording is off. Gameplay and right-click behavior are unchanged; only diagnostic collection is gated.

### `SariaMod/Diagnostics/SariaDebug.cs`

Added:

```csharp
private const long MaximumLogFileBytes = 8L * 1024L * 1024L;
private const bool FollowTraceEnabled = false;
private static readonly ConcurrentDictionary<string, byte> CappedPaths =
    new ConcurrentDictionary<string, byte>();
```

Removed the two per-process trace-file creations from every mod load:

```csharp
TryInitFile(OwnerTracePath, CreateTraceHeader("OWNER", ts));
TryInitFile(ClientTracePath, CreateTraceHeader("CLIENT", ts));
```

`LogFollowTrace(...)` now immediately returns while `FollowTraceEnabled` is false. The three fixed-name debug files remain available and are recreated instead of accumulated; writes stop at 8 MiB per file, and capped paths are remembered so later calls avoid repeated disk writes. This preserves useful bounded diagnostics without creating two unique follow archives per process.

### `Items/Sapphire/WaterBallDrawSystem.cs`

Removed `using System.Collections.Generic`, the unbounded `HashSet<int> loggedWorldStageParents`, the two one-time stage flags, their unload resets, and all per-stage/per-projectile logging branches. The actual IL draw injection and WaterBall drawing loops are unchanged. Load/injection status can still use the fixed bounded debug log. This removes a latent projectile-identity retention path that was unrelated to the idle leak but was not acceptable as permanent diagnostic state.

### `build.txt`

Added the single validated tModLoader 1.4.3 property:

```text
buildIgnore = Performance\LiveCapture\*, Performance\HeapCaptures\*, Tests\*, TestResults\*, Backup files\*, *.md, Learning\*, Extras\SariaRefactorPlan.txt, Properties\*, AlphaCounterSystem_Explanation.txt, client-crashlog.txt, fake-messagebox.txt, MusicTracks.txt, Tasks for next day.txt, SariaModLogs\*, debugsaria*.txt, performance-live-*.csv, performance-samples-*.csv, performance-spikes-*.jsonl, hookshot-right-click-*.csv, saria-follow-trace-*.tsv, *.gcdump, *.diagsession, *.etl, *.blg, *.dmp, .vs\*, .git\*, .github\*, .codex\*, .agents\*, bin\*, obj\*
```

### `.gitignore`

Added:

```text
# Local screen, heap, and profiler captures
Performance/LiveCapture/
Performance/HeapCaptures/
*.gcdump
*.diagsession
*.etl
*.blg
*.dmp
```

This prevents accidental source-control additions; `buildIgnore`, rather than `.gitignore`, controls package contents.

## Diagnostic-garbage validation and final package

Commands:

```powershell
git diff --check -- Performance/PerformanceTelemetryWriter.cs Performance/HookshotRightClickCapture.cs SariaMod/Diagnostics/SariaDebug.cs Items/Sapphire/WaterBallDrawSystem.cs build.txt .gitignore
rg -n "performance-live-|liveWriter|loggedWorldStageParents|loggedBehindTilesStage|loggedOverPlayersStage|FollowTraceEnabled|MaximumSampleFileBytes|LiveLogPath = SessionLogPath|_recording = false|buildIgnore" ...
dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal
```

Results: whitespace check passed with only existing LF-to-CRLF notices; symbol assertions matched the intended new fields and found none of the removed fields; compilation exited 0 with the repository's existing warnings and no new error.

After all test processes exited:

```powershell
dotnet build SariaMod.csproj --no-restore -v:minimal
```

Result: exit 0, `Build succeeded`, zero packaging warnings, zero errors.

Final package identity:

- Path: `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`
- Timestamp: 2026-09-02 18:25:00 local.
- Length: 45,001,420 bytes, 42.917 MiB.
- SHA-256: `92A7B35E769325CBD847301E3C2D61AB80295A35E0467E437EBAF65804036300`.
- tModLoader internal hash: `FC7B210C4D7E8744B452B5DC24803C0A7DA62B73`.
- Multiplayer prefix: `fc7b210c`.
- Entries: 864, down from 3,792.
- Packaged DLL length: 1,763,328 bytes.
- Packaged DLL SHA-256: `DAAE214EE877BADF2ED19FF66F7F76DC80E73BCAFE11AEC61BD9ABBD7679F58F`.
- Local DLL had the identical length and SHA-256.
- Forbidden package entries found: zero.

The package fell from 333,361,915 to 45,001,420 bytes without deleting source captures. The manifest contains no `Performance/LiveCapture`, `Tests`, Markdown, or known diagnostic archive entries.

The first post-build `TmodFile.GetBytes` inspection failed because PowerShell had not preloaded `Ionic.Zip.Reduced.dll`. The opened read-only scope was disposed. After loading the installed dependency explicitly, the same inspection completed and produced the manifest and DLL hashes above.

Final source and built-DLL scans found no `RegisteredPlayers`, `RegisteredPlayersLock`, `ClearRegisteredPlayers`, `performance-live-`, `liveWriter`, `loggedWorldStageParents`, `loggedBehindTilesStage`, or `loggedOverPlayersStage` symbol. Final `git diff --check` passed with only line-ending notices. No historical log or capture file was deleted, moved, truncated, or rewritten by this work.

## Aggregate diagnostic retention follow-up

Omega Shenron's post-runtime review agreed that the 11 GB managed-memory leak was identified and resolved by the isolated Hookshot lifetime fix. The review also required one genuinely separate follow-up before declaring the diagnostic-garbage work complete: individually capped explicit recordings could still accumulate across many launches. Chi-Chi independently reported the same aggregate-retention gap from a snapshot taken before this follow-up was added. Neither supervisor found evidence that the separate disk changes reintroduced the fixed player-clone root.

### Exact `Performance/PerformanceTelemetryWriter.cs` retention changes

The generic collection import was added for the bounded retention list and duplicate-path set.

Old text:

```csharp
using System.Collections.Concurrent;
using System.Globalization;
```

New text:

```csharp
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
```

The following retention constants and exact known filename patterns were added after the existing per-file caps. There was no previous aggregate retention text.

```csharp
private const int MaximumRetainedDiagnosticFiles = 27;
private const long MaximumKnownDiagnosticBytes = 128L * 1024L * 1024L;
private static readonly TimeSpan MaximumDiagnosticAge = TimeSpan.FromDays(7);
private static readonly TimeSpan RecentFileProtection = TimeSpan.FromMinutes(15);
private static readonly string[] KnownDiagnosticSearchPatterns =
{
    "performance-live-*.csv",
    "performance-samples-*.csv",
    "performance-spikes-*.jsonl",
    "hookshot-right-click-*.csv",
    "saria-follow-trace-*.tsv"
};
```

Initialization changed from:

```csharp
Directory.CreateDirectory(directory);
SessionLogPath = Path.Combine(directory, "performance-samples-" + stem + ".csv");
```

to:

```csharp
Directory.CreateDirectory(directory);
PruneKnownDiagnostics(directory);
SessionLogPath = Path.Combine(directory, "performance-samples-" + stem + ".csv");
```

The following complete methods were added. There was no old method text.

```csharp
private static void PruneKnownDiagnostics(string directory)
{
    Mutex retentionMutex = null;
    bool ownsMutex = false;
    try
    {
        retentionMutex = new Mutex(false, "SariaMod.PerformanceTelemetry.Retention");
        try
        {
            ownsMutex = retentionMutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            ownsMutex = true;
        }

        if (!ownsMutex)
            return;

        DateTime utcNow = DateTime.UtcNow;
        DateTime maximumAgeCutoff = utcNow - MaximumDiagnosticAge;
        DateTime recentFileCutoff = utcNow - RecentFileProtection;
        List<FileInfo> retainedFiles = new List<FileInfo>();
        HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int patternIndex = 0; patternIndex < KnownDiagnosticSearchPatterns.Length; patternIndex++)
        {
            string pattern = KnownDiagnosticSearchPatterns[patternIndex];
            foreach (string path in Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly))
            {
                if (!seenPaths.Add(path))
                    continue;

                FileInfo file = new FileInfo(path);
                if (file.LastWriteTimeUtc < recentFileCutoff
                    && file.LastWriteTimeUtc < maximumAgeCutoff
                    && TryDeleteDiagnosticFile(file))
                {
                    continue;
                }

                retainedFiles.Add(file);
            }
        }

        retainedFiles.Sort((left, right) => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));
        long retainedBytes = 0L;
        for (int fileIndex = 0; fileIndex < retainedFiles.Count; fileIndex++)
            retainedBytes += retainedFiles[fileIndex].Length;

        int retainedFileCount = retainedFiles.Count;
        for (int fileIndex = retainedFiles.Count - 1; fileIndex >= 0; fileIndex--)
        {
            FileInfo file = retainedFiles[fileIndex];
            bool recentlyModified = file.LastWriteTimeUtc >= recentFileCutoff;
            bool withinCountLimit = retainedFileCount <= MaximumRetainedDiagnosticFiles;
            bool withinByteLimit = retainedBytes <= MaximumKnownDiagnosticBytes;
            if (withinCountLimit && withinByteLimit)
                break;
            if (recentlyModified)
                continue;

            long fileLength = file.Length;
            if (TryDeleteDiagnosticFile(file))
            {
                retainedBytes -= fileLength;
                retainedFileCount--;
            }
        }
    }
    catch (Exception exception)
    {
        if (string.IsNullOrEmpty(LastError))
            LastError = "Diagnostic retention cleanup failed: " + exception.Message;
    }
    finally
    {
        if (ownsMutex)
            retentionMutex?.ReleaseMutex();
        retentionMutex?.Dispose();
    }
}

private static bool TryDeleteDiagnosticFile(FileInfo file)
{
    try
    {
        file.Delete();
        return true;
    }
    catch (IOException)
    {
        return false;
    }
    catch (UnauthorizedAccessException)
    {
        return false;
    }
}
```

The first draft sorted newest first and then iterated index zero upward. A pre-test source review caught that this would remove newer eligible files before older ones under count or byte pressure. No build or runtime test used that draft. The exact loop correction was:

Old text:

```csharp
for (int fileIndex = 0; fileIndex < retainedFiles.Count; fileIndex++)
{
    FileInfo file = retainedFiles[fileIndex];
    bool recentlyModified = file.LastWriteTimeUtc >= recentFileCutoff;
    bool withinCountLimit = retainedFiles.Count <= MaximumRetainedDiagnosticFiles;
```

New text:

```csharp
int retainedFileCount = retainedFiles.Count;
for (int fileIndex = retainedFiles.Count - 1; fileIndex >= 0; fileIndex--)
{
    FileInfo file = retainedFiles[fileIndex];
    bool recentlyModified = file.LastWriteTimeUtc >= recentFileCutoff;
    bool withinCountLimit = retainedFileCount <= MaximumRetainedDiagnosticFiles;
```

and successful deletion gained this exact line:

```csharp
retainedFileCount--;
```

A final source review found that `LastError` was being cleared after retention ran, which would hide a cleanup error. The reset was moved before cleanup.

Old text:

```csharp
try
{

    string saveRoot = !string.IsNullOrWhiteSpace(Main.SavePath)
```

and later:

```csharp
LastError = string.Empty;
_stopping = false;
```

New text:

```csharp
try
{
    LastError = string.Empty;

    string saveRoot = !string.IsNullOrWhiteSpace(Main.SavePath)
```

and later:

```csharp
_stopping = false;
```

The retention operation is nonblocking across simultaneous clients because it uses one named mutex with `WaitOne(0)`. It only enumerates the five known SariaMod diagnostic patterns, protects files modified within 15 minutes, removes known files older than seven days, and then removes oldest eligible known files until both 27 files and 128 MiB are satisfied. Unknown files are not candidates. Individual file caps and the 1,024-record in-memory queue remain in place.

### Exact `.gitignore` correction

Chi-Chi found that ignoring the complete capture directory also hid the authoritative capture script named by `Performance/AI_LIVE_CAPTURE_INSTRUCTIONS.md`. The package exclusion remains controlled separately by `buildIgnore`.

Old text:

```gitignore
Performance/LiveCapture/
```

New text:

```gitignore
Performance/LiveCapture/*
!Performance/LiveCapture/Capture-SariaClients.ps1
```

`git check-ignore -v` then reported the negation rule for `Capture-SariaClients.ps1`, reported the wildcard ignore for a generated JPEG fixture name, and `git status` exposed the script as an untracked source file. It was not staged or committed.

## Aggregate retention fixture and errors

The behavioral fixture created only disposable sparse files below the writable visualization directory. Before every recursive fixture cleanup, the script resolved the absolute path, required it to remain below the exact visualization root, and required the leaf name to match `RetentionPolicyTest-*`.

The first reflection invocation used:

```powershell
$method.Invoke($null,@($countDir))
```

PowerShell wrapped the argument as `PSObject`, producing `Object of type 'System.Management.Automation.PSObject' cannot be converted to type 'System.String'`. The method did not run. The unchanged fixture showed 40 known files and 40 MiB in the count case, five stale files, and 22 files totaling 220 MiB in the byte case. The exact validated fixture path was safely removed. This was a test-harness invocation error, not a source failure.

The invocation was corrected to an explicit one-element object array:

```powershell
$countArgs = [System.Object[]]::new(1)
$countArgs[0] = [string]$countDir
[void]$method.Invoke($null, $countArgs)
$bytesArgs = [System.Object[]]::new(1)
$bytesArgs[0] = [string]$bytesDir
[void]$method.Invoke($null, $bytesArgs)
```

The next harness run guessed `C:\Program Files (x86)\Steam\steamapps\common\tModLoader\FNA.dll` and failed before invoking the method because that file does not exist. The fixture path was again validated and removed. The exact dependency discovery command was:

```powershell
rg --files 'C:\Program Files (x86)\Steam\steamapps\common\tModLoader' | rg '(FNA|ReLogic|Ionic\.Zip\.Reduced)\.dll$'
```

It found:

```text
C:\Program Files (x86)\Steam\steamapps\common\tModLoader\ModCompile\FNA.dll
C:\Program Files (x86)\Steam\steamapps\common\tModLoader\Libraries\ReLogic\1.0.0\ReLogic.dll
C:\Program Files (x86)\Steam\steamapps\common\tModLoader\Libraries\FNA\1.0.0\FNA.dll
C:\Program Files (x86)\Steam\steamapps\common\tModLoader\Libraries\Ionic.Zip.Reduced\1.9.1.8\Ionic.Zip.Reduced.dll
```

The successful fixture loaded the installed library paths, `tModLoader.dll`, and the newly compiled SariaMod DLL. It constructed:

- Count case: five recent 1 MiB known files, 30 one-day-old 1 MiB known files, five eight-day-old 1 MiB known files, and one unknown 1 MiB file.
- Byte case: two recent 10 MiB known files and 20 one-day-old 10 MiB known files.

Exact result:

```text
CountFixtureKnownFiles  : 27
CountFixtureMiB         : 27
CountFixtureStaleFiles  : 0
CountFixtureRecentFiles : 5
UnknownFilePreserved    : True
ByteFixtureKnownFiles   : 12
ByteFixtureMiB          : 120
ByteFixtureRecentFiles  : 2
RETENTION_FIXTURE_PASS
```

The successful fixture at `C:\Users\david\.codex\visualizations\2026\09\01\01a05ee2-0eab-7460-adae-640febfe8762\RetentionPolicyTest-20260902-1843` was validated and removed after assertions passed. No real SariaMod log was deleted, moved, truncated, or rewritten by the fixture. The existing historical archive remains on disk at this point; on a later mod initialization, the new code may remove only eligible historical files matching the five known patterns.

## Final build and package after aggregate retention

Commands run after the retention implementation included:

```powershell
dotnet msbuild SariaMod.csproj /t:Compile /p:Restore=false /v:minimal
dotnet build SariaMod.csproj --no-restore -v:minimal
```

The compile passed. The first package build after retention passed with zero errors and produced a superseded 18:35 package. After moving the `LastError` reset, the authoritative package build passed with 120 existing repository warnings and zero errors. No warning originated in the changed retention code.

The package was then opened read-only through tModLoader 1.4.3.6 `Terraria.ModLoader.Core.TmodFile`. `Ionic.Zip.Reduced.dll` was preloaded from its installed library directory. `GetFileNames()` enumerated the manifest, `GetBytes("SariaMod.dll")` read the embedded assembly in memory, and SHA-256 was computed without extracting or rewriting the package.

The superseded 18:35 package had:

- Length 45,003,549 bytes.
- SHA-256 `C6A7E71E70C9CB4265633EDD544EE943D5C26D96B4475833BEAED93F0DDE017B`.
- Internal hash `09CF17CB5725D930AD0E0A922694E943A44DD501`.
- Embedded DLL SHA-256 `3237991339BC061C39BCB02F8313FB0EA73022B93C364A48AA980398EE454E28`.

The authoritative final package has:

- Path `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`.
- Timestamp 2026-09-02 18:36:43.209 -05:00.
- Length 45,003,546 bytes, 42.919 MiB.
- SHA-256 `5C0D208E81463E95378D3721276515F2ACCDC013A50DE9741B20D1F657A26CCF`.
- tModLoader internal hash `D32F68916EDE11972D56B2BAA8611A637E4EF1AF`.
- Multiplayer prefix `d32f6891`.
- 864 entries.
- Embedded DLL length 1,765,888 bytes.
- Embedded DLL SHA-256 `A8319C03034F2D26025AB8A6A93E51E62F8E0B3924391CAFF4F01814CD892840`.
- Local DLL length 1,765,888 bytes with the identical SHA-256.
- Zero forbidden package entries matching capture, heap, test, ledger, Markdown, Git, IDE, build-output, or known diagnostic archive paths.

The exact final package assertion printed `FINAL_PACKAGE_VERIFICATION_PASS`.

## Final static checks and corrected scan

The first broad removed-symbol scan included the `Performance` directory without a `*.cs` restriction and therefore counted 32 historical mentions in this work log. It did not indicate live code. The corrected source-only command was:

```powershell
rg -n -g '*.cs' 'RegisteredPlayers|RegisteredPlayersLock|ClearRegisteredPlayers|liveWriter|loggedWorldStageParents|loggedBehindTilesStage|loggedOverPlayersStage' Items/Bands SariaMod.cs SariaModSystem.cs Performance Items/Sapphire
```

Result: `REMOVED_SOURCE_SYMBOL_MATCHES=0` and `REMOVED_SOURCE_SYMBOL_CHECK_PASS`.

Required-symbol scans found the fixed-player Hookshot sound cleanup, the four retention bounds, the retention call and method, `LiveLogPath = SessionLogPath`, recording-off initialization, and disabled follow tracing. `git diff --check` passed. Git emitted only its existing LF-to-CRLF notices.

Files inspected during this final follow-up were:

- `Performance/PerformanceTelemetryWriter.cs`
- `Performance/11GBMemoryInvestigationWorkLog.md`
- `.gitignore`
- `Performance/LiveCapture/Capture-SariaClients.ps1` through Git status and ignore checks
- `Items/Bands/Hookshot.cs`
- `SariaMod.cs`
- `SariaModSystem.cs`
- `Performance/HookshotRightClickCapture.cs`
- `SariaMod/Diagnostics/SariaDebug.cs`
- `Items/Sapphire/WaterBallDrawSystem.cs`
- `build.txt`
- `bin/Debug/net6.0/SariaMod.dll`
- the installed final `SariaMod.tmod`
- installed `tModLoader.dll`, `FNA.dll`, `ReLogic.dll`, and `Ionic.Zip.Reduced.dll`

No branch was created or switched, no file was staged or committed, no remote was contacted, and no real capture or historical diagnostic file was manually removed.

## Remaining bounded concerns

Chi-Chi identified that one explicitly enabled Hookshot diagnostic segment can generate 1,202 records while the shared queue is capped at 1,024. This can drop diagnostic tail records if the writer cannot drain concurrently, but it cannot produce unbounded memory or disk growth and is not part of the 11 GB gameplay leak. Chi-Chi also noted lower-risk diagnostic shutdown and soft-cap details in `SariaDebug`. Those were not expanded into this completed memory correction.

The 10-minute multiplayer proof used the isolated Hookshot lifetime package. The later telemetry, package-exclusion, WaterBall diagnostic cleanup, and retention changes were compiled and directly fixture-tested where applicable, and the final package was inspected byte-for-byte, but the final 18:36 package has not received a separate in-game smoke launch. These later changes do not alter the proven Hookshot player lifetime path.

## Closing verification details

One attempted untracked-file whitespace harness redirected Git standard error into standard output and therefore treated the normal `LF will be replaced by CRLF` notice as a whitespace finding for `Items/Sapphire/WaterBallDrawSystem.cs`. It stopped at the first file and made no change. The corrected harness kept standard error separate and accepted exit codes zero or one from `git diff --no-index --check`, because exit one means the untracked file differs from the empty `NUL` device.

Exact corrected commands:

```powershell
git diff --check -- '.gitignore' 'Items/Bands/Hookshot.cs' 'SariaMod.cs' 'SariaMod/Diagnostics/SariaDebug.cs' 'SariaModSystem.cs' 'build.txt'

$untracked=@(
    'Items/Sapphire/WaterBallDrawSystem.cs',
    'Performance/11GBMemoryInvestigationWorkLog.md',
    'Performance/HookshotRightClickCapture.cs',
    'Performance/LiveCapture/Capture-SariaClients.ps1',
    'Performance/PerformanceTelemetryWriter.cs'
)
foreach ($path in $untracked) {
    $checkOutput=@(git diff --no-index --check -- NUL $path 2>$null)
    $checkCode=$LASTEXITCODE
    if ($checkCode -notin @(0,1) -or $checkOutput.Count -gt 0) {
        throw "Untracked whitespace check failed: $path"
    }
}
```

Result: every listed tracked and untracked investigation file passed, and the harness printed `ALL_RELEVANT_WHITESPACE_CHECKS_PASS`. Git printed only existing line-ending notices for tracked files.

The three remaining open review agents were then closed after completion. Whis had supervised the successful corrected-package run. Omega Shenron had confirmed the root-cause proof and required aggregate retention. Chi-Chi had independently approved the source, compile, package, runtime assets, and bounded collections while identifying the now-resolved aggregate-retention and capture-script-ignore gaps. Closing agents changed no repository or game state.

## Current recording-status check

At the user's request, a read-only status check was performed after the final package build. `Performance/AI_LIVE_CAPTURE_INSTRUCTIONS.md` was read completely before making a current live-capture claim.

Commands used `Get-Process` to look for Terraria or tModLoader, `Get-CimInstance Win32_Process` to look for a command line containing `Capture-SariaClients.ps1` or `Performance\LiveCapture`, and two file snapshots separated by three seconds. The first guessed log path, `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader\SariaModLogs`, did not exist. This was corrected read-only with:

```powershell
rg --files 'C:\Users\david\OneDrive\Documents\My Games\Terraria' |
    Where-Object { $_ -match '[\\/]SariaModLogs[\\/]' }
```

The actual archive is `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\SariaModLogs`, with 2,298 currently discoverable files.

Current results:

- Running Terraria or tModLoader processes: none.
- Running `Capture-SariaClients.ps1` or `Performance\LiveCapture` helper processes: none.
- Newest archive file: `performance-live-SV-26352.csv`, 835,131 bytes, last written 2026-09-02 23:24:35 UTC.
- That archive file's path, size, and timestamp did not change during the three-second observation.
- Newest generated LiveCapture artifact: `Performance\LiveCapture\ai-session-nine-minutes\recording.error.txt`, 987 bytes, last written 2026-08-14 21:25:13 UTC.
- The LiveCapture artifact's path, size, and timestamp did not change during the three-second observation.

Therefore neither historical collection was being written at the time of this check. No process was stopped, no capture was started, and no file was created, changed, moved, or deleted.

## 2026-09-03 bounded recording audit and diagnostic limits

### Request and scope

The user asked for every mod-owned data recorder to be listed and bounded so a small investigation cannot grow into a gigabyte-scale collection. The user also specified that logging and diagnostics should be capped, while direct gameplay caches or gameplay persistence should be reported separately with a proposed solution instead of being silently changed. The user explicitly said not to use agents for this task, so no agents were used in this follow-up.

The implementation scope in this section is limited to diagnostic logging, telemetry, diagnostic export, the manual desktop-capture helper, and bounded diagnostic inspector state. Gameplay cache and progression changes are listed below but were not implemented in this section.

### Files inspected in this audit

Runtime and diagnostic writers:

- `SariaMod/Diagnostics/SariaDebug.cs`
- `SariaMod/Diagnostics/NetworkProfiler.cs`
- `SariaMod/Diagnostics/NetworkProfilerUIPanel.cs`
- `SariaMod/Diagnostics/NetworkProfilerUISystem.cs`
- `SariaMod/Diagnostics/PacketSchema.cs`
- `SariaMod/Diagnostics/IceGoreTrace.cs`
- `Performance/PerformanceTelemetryWriter.cs`
- `Performance/PerformanceProfiler.cs`
- `Performance/HookshotRightClickCapture.cs`
- `Performance/Commands/SariaPerformanceCommand.cs`
- `Performance/BuildLoadCounterSystem.cs`
- `Performance/LiveCapture/Capture-SariaClients.ps1`
- `Performance/README.md`
- `Performance/AI_LIVE_CAPTURE_INSTRUCTIONS.md`
- `Items/zTalking/CreatedDialogueIO.cs`
- `Items/Strange/TextureColorSwap.cs`
- `Items/zTalking/DialogueFaceSetRegistry.cs`
- `Items/Sapphire/WaterBallDrawSystem.cs`
- `Performance/IceWaterBallStuckDiagnostics.cs`
- `SariaMod.cs`
- `SariaSpawnSystem.cs`
- `.gitignore`
- `build.txt`

Gameplay state and cache audit:

- `Items/zTalking/SariaInteractionTrackerPlayer.cs`
- `Items/zTalking/PendingCutscene.cs`
- `Items/zTalking/NewDialogueDatabase.cs`
- `Items/zTalking/CompletedDialogueDatabase.cs`
- `Items/zTalking/DialogueNode.cs`
- `Items/zTalking/InteractionManager.cs`
- `Items/Strange/SariaBodyMaskKey.cs`
- `Items/Strange/SariaFaceColorKey.cs`
- `Items/Strange/SariaPsychicEyes.cs`
- `Items/Strange/SariaSilhouetteMaskBuilder.cs`
- `Items/Strange/SariaExtensions1.cs`
- `Items/Strange/SariaIdleAnimator.cs`
- `SariaDrawingExtensions.cs`
- `SariaCombatExtensions.cs`
- `Items/Ruby/RovaLavaCoreVisual.cs`
- `Items/Ruby/RovaLavaGlobVisual.cs`
- `Items/Ruby/EruptionSmokeVisuals.cs`
- `SariaMod/Visuals/BurningBodyFlameVisuals.cs`
- `SariaMod/TileGlow/TileHeatManager.cs`
- `SariaMod/TileGlow/TileGlowManager.cs`
- `SariaMod/TileGlow/OptimizedTileHeatRenderer.cs`
- `SariaMod/TileGlow/TileHeatNetworking.cs`
- `Netcode/RovaLifecycleNetworking.cs`
- `SariaMod/Gores/BurnedGoreSystem.cs`
- `SariaMod/Gores/FrozenGoreSystem.cs`
- `SariaMod/Gores/FrozenNPCVisualManager.cs`
- `SariaMod/Gores/CharredNPCVisualManager.cs`
- `LoopingSoundManager.cs`

### Commands and results

The following searches were used to find direct disk writers, logger calls, process console output, static collections, cache cleanup, and call sites:

```powershell
rg -n --glob '*.cs' --glob '!bin/**' --glob '!obj/**' "File\.(WriteAll|AppendAll|ReadAll|Open)|StreamWriter|FileStream" .
rg -n --glob '*.cs' --glob '!bin/**' --glob '!obj/**' "Logger\.(Info|Warn|Debug|Error)|Mod\.Logger|SariaDebug\.(Log|LogFollow|LogFollowTrace|Write|Append|Start|Stop)" .
rg -n --glob '*.ps1' --glob '*.cmd' --glob '*.bat' "Out-File|Set-Content|Add-Content|WriteAll|StreamWriter|frame_|recording\." Performance .
rg -n --glob '*.cs' --glob '!bin/**' --glob '!obj/**' "Logger|logger" .
rg -n --glob '*.cs' --glob '!bin/**' --glob '!obj/**' "Console\.(Write|WriteLine)|Debug\.(Write|WriteLine)|Trace\.(Write|WriteLine)" .
rg -n "LoadSwapMap|TextureColorSwap\.Apply|TryResolveMouthTexture|Register\(new DialogueFaceSet|DialogueFaceSetRegistry\.Register" Items SariaMod.cs SariaModSystem.cs
rg -n "ChargeGlobVortices|RetiredCenters|RetiredBeams|_recoloredMouthCache|ClearCache|ClearAll|Unload\(" SariaCombatExtensions.cs Netcode/RovaLifecycleNetworking.cs Items/zTalking/DialogueFaceSetRegistry.cs Items/Strange/TextureColorSwap.cs Items/Strange/SariaBodyMaskKey.cs Items/Strange/SariaPsychicEyes.cs SariaMod/TileGlow/TileHeatManager.cs SariaMod/TileGlow/TileGlowManager.cs SariaMod/TileGlow/OptimizedTileHeatRenderer.cs
rg -n "CompletedInteractions|LostInteractions|CompletedCutsceneIDs|PendingCutscenes|SaveData|LoadData" Items/zTalking/SariaInteractionTrackerPlayer.cs Items/zTalking/PendingCutscene.cs Items/zTalking/NewDialogueDatabase.cs Items/zTalking/CompletedDialogueDatabase.cs Items/zTalking/InteractionManager.cs
rg -n "FrameHistorySize|Maximum|PreFrame|PostFrame|Samples|new PerformanceFrameSample|CaptureForSeconds|CaptureDuration" Performance/PerformanceProfiler.cs
rg -n "MaximumSessions|MaximumSamples|MaximumUpdates|Sessions|Samples|Updates|Enqueue" Performance/HookshotRightClickCapture.cs
rg -n "WindowSize|_byId|new Stats|GetSnapshot|Fields|PacketInspectorEnabled|ReadString" SariaMod/Diagnostics/NetworkProfiler.cs SariaMod/Diagnostics/NetworkProfilerUIPanel.cs SariaMod/Diagnostics/NetworkProfilerUISystem.cs
rg -n "MaxTracked|Maximum|Clear|OnWorldUnload|Unload|Remove|Count <|Count >" SariaMod/Gores/BurnedGoreSystem.cs SariaMod/Gores/FrozenGoreSystem.cs SariaMod/Gores/FrozenNPCVisualManager.cs SariaMod/Gores/CharredNPCVisualManager.cs Items/Ruby/EruptionSmokeVisuals.cs Items/Ruby/RovaLavaGlobVisual.cs LoopingSoundManager.cs
```

The searches found five mod-owned direct recording surfaces: the bounded SariaDebug files, the bounded performance telemetry files, the bounded build-counter file, the user-triggered dialogue source export, and the manual desktop-capture helper. Water-ball and ice-gore diagnostics route through SariaDebug. The only active direct console output in `SariaMod.cs` is inside unused debug helper methods, and test `Console.WriteLine` calls are test-only output. No other runtime `File.WriteAll*`, `StreamWriter`, or `FileStream` writer was found outside those surfaces.

A targeted tile-glow check found that `TileGlowManager.glowingTiles` expires entries and clears on world load, world unload, and mod unload. `TileHeatManager` clears `heatedTiles`, `visualHeatStates`, `platformHeatSpreadSamples`, `buriedDepthCache`, and the fixed owner/projectile arrays on world load, world unload, and mod unload. The tile maps are gameplay state, not log files, and are discussed separately below.

The PowerShell parser check was:

```powershell
$tokens = $null
$errors = $null
[System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path 'Performance/LiveCapture/Capture-SariaClients.ps1'), [ref]$tokens, [ref]$errors) | Out-Null
if ($errors.Count -gt 0) {
    $errors | ForEach-Object { "$($_.ErrorId): $($_.Message) at $($_.Extent.StartLineNumber):$($_.Extent.StartColumnNumber)" }
    exit 1
}
'CAPTURE_SCRIPT_PARSE_PASS'
```

Result: `CAPTURE_SCRIPT_PARSE_PASS`. The capture helper was not started.

The first build command was:

```powershell
dotnet build SariaMod.csproj --no-restore -v:minimal
```

The C# compilation completed, but the tModLoader packaging target initially failed with `CS0160` in `SariaMod/Diagnostics/SariaDebug.cs` because an intermediate patch placed `catch (InvalidOperationException)` before its subtype `catch (ObjectDisposedException)`. The exact intermediate order was:

```csharp
catch (InvalidOperationException)
{
    return false;
}
catch (ObjectDisposedException)
{
    return false;
}
```

It was corrected to:

```csharp
catch (ObjectDisposedException)
{
    return false;
}
catch (InvalidOperationException)
{
    return false;
}
```

The next non-elevated build reached the packaging target but could not write the installed package, reporting `System.UnauthorizedAccessException` for `C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`. The standard build was then rerun with the required filesystem approval. Final result:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

The resulting package was written to:

`C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod`

The package size was 45,004,023 bytes, and its SHA-256 was:

`1E1CDBC48DFCC9EA0ABF5673027F2BA8DEF75D24FCCC52500F15CE8C66DDCB69`

The final whitespace check was:

```powershell
git diff --check -- '.gitignore' 'Items/Strange/TextureColorSwap.cs' 'Items/zTalking/CreatedDialogueIO.cs' 'Items/zTalking/DialogueFaceSetRegistry.cs' 'SariaMod/Diagnostics/NetworkProfiler.cs' 'SariaMod/Diagnostics/SariaDebug.cs'
$untracked = @(
    'Performance/PerformanceProfiler.cs',
    'Performance/Commands/SariaPerformanceCommand.cs',
    'Performance/PerformanceTelemetryWriter.cs',
    'Performance/BuildLoadCounterSystem.cs',
    'Performance/README.md',
    'Performance/AI_LIVE_CAPTURE_INSTRUCTIONS.md',
    'Performance/LiveCapture/Capture-SariaClients.ps1',
    'Performance/11GBMemoryInvestigationWorkLog.md'
)
foreach ($path in $untracked) {
    $checkOutput = @(git diff --no-index --check -- NUL $path 2>$null)
    $checkCode = $LASTEXITCODE
    if ($checkCode -notin @(0, 1) -or $checkOutput.Count -gt 0) {
        throw "Untracked whitespace check failed: $path"
    }
}
'ALL_CURRENT_WHITESPACE_CHECKS_PASS'
```

Result: `ALL_CURRENT_WHITESPACE_CHECKS_PASS`. Git printed only its normal LF-to-CRLF notices for tracked files.

One targeted search used the Windows wildcard path `Items/zTalking/DialogueUIState*.cs` directly with `rg` and returned `os error 123` because PowerShell passed the wildcard as an invalid filename. This was a search-command error only. The same source was inspected through the directory and explicit file paths, and no source change was made because of that error.

### Exact diagnostic changes in this attempt

#### `SariaMod/Diagnostics/SariaDebug.cs`

Old line:

```csharp
using System.IO;
```

New line sequence:

```csharp
using System.IO;
using System.Text;
```

Old constant area contained only:

```csharp
private const long MaximumLogFileBytes = 8L * 1024L * 1024L;
```

New constant area is:

```csharp
private const long MaximumLogFileBytes = 8L * 1024L * 1024L;
private const int MaximumLogLineCharacters = 4096;
```

Old `AppendShared` wrote an unrestricted formatted line after checking only whether the file was already at the cap:

```csharp
using FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
using StreamWriter w = new StreamWriter(fs);
w.WriteLine(line);
```

New `AppendShared` bounds the encoded line before writing and refuses any line that would cross the file cap:

```csharp
string safeLine = LimitText(line);
byte[] lineBytes = Encoding.UTF8.GetBytes(safeLine + Environment.NewLine);
using FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
long remainingBytes = MaximumLogFileBytes - fs.Length;
if (lineBytes.LongLength > remainingBytes)
{
    CappedPaths.TryAdd(path, 0);
    return;
}

fs.Write(lineBytes, 0, lineBytes.Length);
fs.Flush(true);
if (fs.Length >= MaximumLogFileBytes)
    CappedPaths.TryAdd(path, 0);
```

New helper:

```csharp
private static string LimitText(string value)
{
    string safeValue = value ?? string.Empty;
    if (safeValue.Length <= MaximumLogLineCharacters)
        return safeValue;

    const string suffix = " [truncated]";
    return safeValue.Substring(0, MaximumLogLineCharacters - suffix.Length) + suffix;
}
```

Old `TryQueueShared` ignored the `TryAdd` result and caught only `InvalidOperationException`. New code returns the bounded queue result and catches `ObjectDisposedException` before `InvalidOperationException`. Old `WriteShared` fell back to synchronous `AppendShared` when queueing failed. New code only calls `TryQueueShared`, so diagnostic disk I/O never runs synchronously on the game thread when the queue is full or shutting down. The existing queue cap is 1,024 entries.

`Log`, `LogFollow`, and the disabled `LogFollowTrace` path now apply `LimitText` to tags, event names, and messages. The three fixed text files remain capped at 8 MiB each, follow tracing remains disabled, and trace messages are bounded if that feature is intentionally re-enabled later.

#### `SariaMod/Diagnostics/NetworkProfiler.cs`

New bounded packet-inspector limits:

```csharp
internal const int MaximumPacketFields = 256;
internal const int MaximumPacketFieldTextCharacters = 512;
```

New `LimitPacketFieldText` returns the original value up to 512 characters and truncates longer values with ` [truncated]`. Both `LastPacketRecord.Begin` and `LastSentPacketRecord.Begin` now preallocate a 256-entry list and bound the packet name. Both `AddField` methods now add nonnegative byte totals, stop retaining fields after 256 entries, and bound stored field names and values to 512 characters. Full byte totals remain counted even when the display field list is full. This is diagnostic inspector memory, not gameplay state.

The existing packet-ID map is byte-keyed, so it can contain at most 256 IDs, and each `Stats` object retains fixed 60-slot rings. The packet inspector is still gated by `NetworkProfilerUISystem.PacketInspectorEnabled`.

#### `Performance/PerformanceProfiler.cs`

Old capture clamp:

```csharp
int safeSeconds = Math.Max(1, Math.Min(seconds, 3600));
```

New declaration and clamp:

```csharp
public const int MaximumCaptureSeconds = 600;
int safeSeconds = Math.Max(1, Math.Min(seconds, MaximumCaptureSeconds));
```

The profiler's frame history and hitch capture arrays were already fixed-size. Hitch records retain 120 pre-frames and 60 post-frames. The user-requested maximum is now 10 minutes.

#### `Performance/Commands/SariaPerformanceCommand.cs`

Old validation rejected values above 300 seconds and reported `Capture length must be from 1 to 300 seconds.` New validation uses `PerformanceProfiler.MaximumCaptureSeconds` and reports the constant-backed 600-second limit. The default capture behavior was not changed.

#### `Performance/PerformanceTelemetryWriter.cs`

New record-size guard:

```csharp
private const int MaximumDiagnosticRecordBytes = 256 * 1024;
```

`EnqueueSpike` now rejects any UTF-8 JSON diagnostic record larger than 256 KiB before it enters the queue. Existing hard per-file limits are 8 MiB for samples, 16 MiB for spikes, and 8 MiB for Hookshot records. The pending queue remains capped at 1,024 records. Known diagnostic retention remains bounded to 27 files and 128 MiB as old files become eligible, with a 15-minute recent-file protection window and a seven-day maximum age. The recent-file protection is intentionally a short-lived safety exception so an active run is not deleted while it is being written.

`HookshotRightClickCapture` remains bounded to eight concurrent sessions, 1,200 samples per segment, and 1,200 updates per segment. One segment can enqueue 1,202 records including its start and end records, which can exceed the shared 1,024-entry queue if the writer cannot drain concurrently. That is bounded record loss, not an unbounded memory or disk path, and remains a diagnostic follow-up concern.

#### `Performance/BuildLoadCounterSystem.cs`

New constant:

```csharp
private const long MaximumCounterFileBytes = 4096L;
```

The launch read path now treats an oversized counter file as empty, and both saved-position reads use the new `ReadCounterText` helper. The helper opens with shared read/write access and returns an empty string when the file exceeds 4 KiB. The writer already truncates and rewrites the counter, so this closes the oversized-input path without changing the stored counter format.

#### `Items/zTalking/CreatedDialogueIO.cs`

New export limits:

```csharp
private const int MaximumGeneratedSourceBytes = 4 * 1024 * 1024;
private const int MaximumGeneratedSourceCharacters = 4 * 1024 * 1024;
private const int MaximumDialogueFieldCharacters = 256 * 1024;
```

`SaveToFile` now generates into a bounded 4 MiB-character `StringBuilder`, checks the UTF-8 output against a 4 MiB byte cap, and throws before writing if the export is too large. `Escape` rejects any single dialogue field over 256 KiB. This export is user-triggered editor output, not an automatic recurring log, but it is now protected against an accidental giant generated file.

#### `Items/Strange/TextureColorSwap.cs`

Old map loading emitted one debug or info line for every image row, including every skipped transparent row and duplicate mapping. The row-level logging was removed. The map loader retains only the finite asset-not-found, asset-size, loading-summary, and loaded-count messages. The existing apply path caches by original texture and group, so its cache-miss messages are finite for the loaded asset set. The edit also changed the remaining long dash in the loading summary to a comma in accordance with repository writing rules.

#### `Items/zTalking/DialogueFaceSetRegistry.cs`

New diagnostic notice bound:

```csharp
private const int MaximumRecolorFailureNotices = 64;
private static readonly HashSet<(string MouthPrefix, int Transform)> _recolorFailureNotices = new();
```

Repeated mouth-recolor failure and fallback messages now go through `LogRecolorFailure`, which permits at most 64 unique mouth-prefix/transform notices. The per-form retry behavior and the recolored texture cache behavior were not changed. Verbose per-success color-frequency logging and the uncapped no-color warning were removed.

#### `Performance/LiveCapture/Capture-SariaClients.ps1`

New capture limits:

```powershell
$maximumCaptureDurationSeconds = 600
$maximumCaptureFrames = $maximumCaptureDurationSeconds * 15
$maximumCaptureOutputBytes = 384L * 1024L * 1024L
$metadataReservationBytes = 4L * 1024L * 1024L
$maximumErrorCharacters = 64 * 1024
```

The helper now rejects durations over 600 seconds, rejects reuse of a directory that already contains frame or marker files, checks initial output size, limits the run to 9,000 frames, writes each JPEG to a temporary path before committing it, checks the output byte budget before the commit, records the completion reason, and truncates error text to 64 KiB. Each output directory is capped at 384 MiB including its metadata reservation. The script was parsed but not run, so no desktop capture was started by this audit.

#### Documentation and package boundaries

`Performance/README.md` now documents the 600-second capture ceiling, recording-off initialization, the 8 MiB, 16 MiB, and 8 MiB telemetry file caps, the 27-file and 128 MiB known-diagnostic retention policy, and the fact that new telemetry sessions use the session sample path. `Performance/AI_LIVE_CAPTURE_INSTRUCTIONS.md` now documents the 600-second, 9,000-frame, and 384 MiB capture bounds. Existing `.gitignore` and `build.txt` package rules were inspected and continue to keep generated captures and known diagnostics out of the mod package while retaining the authoritative capture script.

### Direct gameplay caches and gameplay persistence, not changed here

These are not diagnostic logs. Capping or evicting them can change visual or gameplay behavior, so they are reported for a separate decision.

| Area | Current behavior | Proposed solution |
| --- | --- | --- |
| `Items/zTalking/DialogueFaceSetRegistry.cs`, `_recoloredMouthCache` | Holds generated `Texture2D` objects keyed by mouth prefix and transform. There is no visible unload or world-clear cleanup in this registry. Built-in face sets are finite, but additional registrations can increase the key count. | Add an explicit clear-and-dispose method on mod unload, preserve base asset textures, and use a bounded entry or byte-aware LRU only if custom face-set registration is expected to be dynamic. |
| `SariaCombatExtensions.cs`, `ChargeGlobVortices` | Holds one `List<RovaLavaGlob>` per projectile identity. Each list is limited to six globs, but the dictionary has no visible removal or world/unload clear at the point inspected. | Remove and recycle the list when the charge projectile becomes inactive or leaves the fire-charge state, clear the dictionary on world unload and mod unload, and enforce a key ceiling no larger than the active projectile identity space. This is the highest-priority gameplay-cache cleanup found in the audit. |
| `Netcode/RovaLifecycleNetworking.cs`, `RetiredCenters` and `RetiredBeams` | Protocol sets are cleared on reset and world unload, but entries are added during each Rova lifecycle. A very long world session can accumulate retired generation keys. | Replace indefinite retention with a protocol-safe recent-retirement window or epoch-based pruning, retaining every key still referenced by active manifests. This needs a multiplayer protocol review before implementation. |
| `SariaMod/TileGlow/TileHeatManager.cs`, `heatedTiles` and `visualHeatStates` | These are active world heat maps. Entries expire and all maps clear on world load, world unload, and mod unload, but a large simultaneous heat field can use substantial memory while active. | Measure the maximum live count during the reported lag scenario, then add a server-authoritative active-tile budget or a spatial/TTL policy. A silent cap could change fire and heat gameplay, so it should be tuned from observed counts. |
| `SariaMod/TileGlow/TileGlowManager.cs`, `glowingTiles` | Active glow state expires and clears on world load, world unload, and mod unload. | Keep the lifecycle cleanup. Add a live-count diagnostic or an explicitly tuned active-tile ceiling only if runtime counts show growth rather than normal effect duration. |
| `SariaMod/TileGlow/OptimizedTileHeatRenderer.cs` | Chunk, shape, tile-texture, spill, and coverage dictionaries are initialized, cleared for world state, and unloaded. Most keys are tile types or visible world chunks. | Keep current lifecycle cleanup. Add a byte or entry ceiling only if diagnostics show dynamic keys growing beyond tile-type and visible-world bounds. |
| `Items/Strange/TextureColorSwap.cs`, `SariaBodyMaskKey.cs`, `SariaPsychicEyes.cs`, `SariaSilhouetteMaskBuilder.cs`, and `SariaMod/Visuals/BurningBodyFlameVisuals.cs` | Generated visual textures are cleared and disposed at unload where applicable. Burning-body masks already have 1,024-entry and 32 MiB caps. | No immediate change. Preserve unload disposal and existing caps. Add eviction only if a future feature introduces dynamically unbounded source textures. |
| `SariaInteractionTrackerPlayer.cs` and `PendingCutscene.cs` | Player save data contains completed/lost interaction sets, completed cutscene IDs, and pending cutscene entries. These are progression data, not a cache, and load accepts the serialized list sizes. | Add migration-safe load validation with generous maximum counts and field-length limits, deduplicate as today, reject malformed entries, and preserve valid progression. This should be a separate save-compatibility change. |
| `NewDialogueDatabase.cs`, `CompletedDialogueDatabase.cs`, and `DialogueNode.cs` | Keyed gameplay/content dictionaries replace by `LocationID`; they do not repeatedly append duplicate keys, but custom content can create many distinct nodes and large fields. | Bound editor/import field lengths and optionally enforce a generous node-count limit at registration, with an explicit user-facing rejection. Do not evict registered gameplay nodes as an LRU. |
| `LoopingSoundManager.cs`, gore managers, `EruptionSmokeVisuals.cs`, `RovaLavaGlobVisual.cs`, projectile-indexed visual timers, and cursor caches | These use inactive/expiry removal, fixed player/NPC/projectile slot keys, explicit pools, or unload/world clear. | No change from this audit. Continue to verify cleanup paths if a future performance capture identifies one of these systems. |

The existing `SariaModLogs` archive was measured read-only after the build. It contained 2,298 files totaling 1,287,109,435 bytes, or approximately 1,227.48 MiB. The existing `Performance/LiveCapture` output directories contained eight historical directories totaling approximately 369.19 MiB, with the largest individual directory approximately 115.86 MiB. These historical files were not deleted or modified in this audit. The new telemetry retention runs during the next telemetry initialization and applies to its known diagnostic filename patterns. The desktop helper's new limits apply to future runs and require a new output directory, but do not retroactively remove old capture directories.

### Remaining concerns

- The diagnostic caps prevent a new individual diagnostic artifact from approaching a gigabyte. The telemetry aggregate retention target is 128 MiB after the short recent-file protection window, and the largest individual telemetry file is 16 MiB. The manual desktop helper allows up to 384 MiB per output directory because a 10-minute, 15 FPS, 1920x1040 capture needs a larger artifact than text telemetry. Repeated old capture directories still require the documented cleanup workflow.
- tModLoader's global client and server logs are owned by tModLoader rather than this mod and are not forcibly truncated by the mod. The mod's direct global logger usage was reduced to finite load messages and at most 64 unique recolor-failure notices.
- The package build succeeded after the catch-order correction. No in-game runtime smoke test was started in this audit, and no Terraria or tModLoader process was running during the read-only size inventory.
- No file was staged, committed, or pushed. No historical diagnostic or capture file was removed.

### 2026-09-03 read-only monotonic-growth inventory

The user asked for every process or retained data structure that can climb in size without an active local stopping rule, including small cases. No agents were used. This was a read-only audit of collection declarations, add/remove/clear paths, dynamic writers, and capture retention behavior. No gameplay code was changed.

#### Definite or practical monotonic growth surfaces

| Area | Exact retained surface | Why it can climb | Scope and qualification |
| --- | --- | --- | --- |
| `Netcode/RovaLifecycleNetworking.cs` | `RetiredCenters` and `RetiredBeams` | New lifecycle retirement keys are added. They are removed only when an active manifest supersedes the key and are otherwise cleared by `Reset()`, world load, or world unload. There is no age, count, or byte limit during one long world session. | Highest-confidence runtime accumulator. It can grow with repeated Rova center and beam generations in one world. |
| `SariaCombatExtensions.cs` | `ChargeGlobVortices` | A list is created and stored for each previously seen projectile identity, but the dictionary has no visible removal or world/unload clear. Each list is limited to six globs, so the total is finite at the projectile identity-slot ceiling, but stale keys can still climb and never be released during the session. | Small direct gameplay cache, not an infinite process, but it matches the user's no-stale-retention concern. |
| `Items/zTalking/DialogueFaceSetRegistry.cs` | `_sets` and `_registrationOrder` | Distinct face-set names are retained. Re-registering the same name replaces the value, but there is no clear or count limit for new names. | Usually finite for built-in content, but custom or repeatedly generated face-set registrations can accumulate. |
| `Items/zTalking/DialogueFaceSetRegistry.cs` | `_recoloredMouthCache` | Successful recolors create retained `Texture2D` entries keyed by mouth prefix and transform. There is no visible clear, disposal, age limit, entry limit, or byte limit in this registry. | Content-driven and likely small with current assets, but it is a real retained GPU-resource cache. |
| `Items/zTalking/DialogueNode.cs`, `NewDialogueDatabase.cs`, and `CompletedDialogueDatabase.cs` | Each static `_nodes` dictionary | New distinct `LocationID` values remain until the explicit database clear. Duplicate IDs replace instead of growing, but there is no registration-time node count or field-size limit. | Usually content-bounded and cleared with the dialogue database, not a per-frame leak. Custom content can make it grow during a session. |
| `Items/zTalking/SariaInteractionTrackerPlayer.cs` | `CompletedInteractions`, `LostInteractions`, and `CompletedCutsceneIDs` | Each new integer or string progression ID is retained and serialized. There is no count or string-length validation on load. | Intentional save progression, not a transient cache. It is technically monotonic for every distinct ID until the relevant reset or save/player reset. |
| `Items/zTalking/DialogueUIState.cs` | `_locationHistory` | Every forward route pushes the previous location. A cyclic dialogue route can push repeatedly before the user presses Back. It is cleared when dialogue opens/closes, but there is no stack depth cap or cycle check during one active dialogue. | Small, UI-local gameplay state. It cannot explain a multi-gigabyte process by itself, but it is an uncapped growth path. |
| `Performance/LiveCapture` as a directory aggregate | One new capture directory per run | `Capture-SariaClients.ps1` caps one output directory at 384 MiB and requires a new directory, but there is no aggregate cap or automatic pruning of sibling capture directories. | The individual run is bounded. The root folder can still grow indefinitely across repeated runs unless old directories are removed. |

#### Data that grows temporarily but has a stopping rule

The existing SariaModLogs directory is an unbounded aggregate for legacy or unknown filenames. Current known telemetry patterns have retention, and the three current SariaDebug paths are fixed and capped, but retention does not guarantee removal of every old filename pattern. The measured 1,227.48 MiB is historical accumulation, not proof that the current writer is still producing an unbounded file. It remains an unbounded directory total until legacy files are explicitly cleaned or an aggregate policy is added.

The following were inspected and are not classified as no-stop growth: `TileHeatManager.heatedTiles`, `visualHeatStates`, cooldown maps, and optimized heat renderer maps expire or clear; `TileGlowManager.glowingTiles` expires or clears; Rova beam, ring, water-ball, smoke, gore, and projectile visual lists have age, active-slot, pool, or count limits; texture mask and eye caches clear and dispose on unload; `NetworkProfiler` uses byte-keyed packet tables, fixed rings, and field caps; `SariaDebug` uses three fixed log paths capped at 8 MiB each; `PerformanceTelemetryWriter` caps individual files at 8 MiB, 16 MiB, or 8 MiB and retains known diagnostic files to 27 files and 128 MiB after the recent-file protection window; and the build counter and generated-dialogue export overwrite fixed files.

`TileHeatNetworking.receivedBeamPlatformTiles` is cleared before each packet and limited by `MaxBeamPlatformBatchTiles`. `PsychicField` search collections are reused once per update. `InteractionManager.interactiveHistory` is explicitly limited to three entries. Projectile-indexed timers and caches remove inactive identities. These are not monotonic retained growth paths.

#### Commands and results

Inspected with `rg` and `Get-Content` from the repository root:

```powershell
rg -n --glob '*.cs' --glob '!bin/**' --glob '!obj/**' "static[^;=]*(Dictionary|HashSet|List|Queue|Stack|ConcurrentQueue|BlockingCollection)<|static[^;=]*\b(Dictionary|HashSet|List|Queue|Stack|ConcurrentQueue|BlockingCollection)\b" .
rg -n -C 4 "RetiredCenters|RetiredBeams|Reset\(\)" Netcode/RovaLifecycleNetworking.cs
rg -n -C 4 "ChargeGlobVortices|DrawFireChargeGlobVortex|globs\.Count" SariaCombatExtensions.cs
rg -n -C 3 "_sets|_registrationOrder|_recoloredMouthCache|Register\(" Items/zTalking/DialogueFaceSetRegistry.cs
rg -n -C 2 "static.*Dictionary|RegisterOrReplace|Clear\(" Items/zTalking/NewDialogueDatabase.cs Items/zTalking/CompletedDialogueDatabase.cs Items/zTalking/DialogueNode.cs
rg -n -C 3 "CompletedInteractions|LostInteractions|CompletedCutsceneIDs|PendingCutscenes|_locationHistory|ChangeLocation|Pop\(" Items/zTalking/SariaInteractionTrackerPlayer.cs Items/zTalking/DialogueUIState.cs
rg -n -C 4 "retainedFiles|SearchOption|EnumerateFiles|performance-live|debugsaria|MaximumKnownDiagnosticBytes" Performance/PerformanceTelemetryWriter.cs SariaMod/Diagnostics/SariaDebug.cs
```

Three initial parallel inspection invocations were rejected before any file was touched because one supplied working directory omitted My Games from the Terraria path. Each returned CreateProcessAsUserW failed: 267 (The directory name is invalid.). The same inspections were rerun with the correct repository path and completed successfully. No game or mod process was affected.

The static collection scan found no additional unbounded diagnostic queue or writer. The read-only audit did not start Terraria, tModLoader, a capture, or any new logging session. No file was deleted, staged, committed, or pushed.

### 2026-09-03 face registry clarification

The follow-up inspection confirmed that the three previously named face-registry surfaces belong to the Saria dialogue face system. DialogueFaceSet contains the face-set name and the eyes, mouth, and optional extra texture prefixes. The registry currently installs the built-in Default and Shocked sets, while Register permits additional dialogue face sets. The dialogue UI and dialogue editor call the eyes, mouth, extra-texture, Get, and RegisteredNamesInOrder members. The recolored-mouth cache stores generated mouth Texture2D objects derived from a registered mouth prefix and transform, rather than storing dialogue history or every Saria image. No gameplay or diagnostic code was changed.

### 2026-09-03 Rova bounded-limit safety review

The user requested a simple bound for Rova-related accumulation that would not require extensive gameplay testing. The review confirmed that ChargeGlobVortices is a visual-only stale-list cache and can receive explicit inactive-projectile cleanup and world-clear protection with no intended effect on Rova admission, targeting, damage, or synchronization. RetiredCenters and RetiredBeams are different: they are protocol tombstones consulted by IsRetired, FindAcceptedCenter, and FindAcceptedBeam. Arbitrary count-based eviction, clearing, or ignoring new retirements could allow an old replica or packet to pass a stale-key check, so a raw cap cannot honestly be treated as gameplay-neutral. A protocol-preserving compact representation or a fail-closed behavior at an extreme threshold would require focused invariant verification. No gameplay code was changed in this review, and no agents were used.

### 2026-09-03 Rova constant-space cleanup implementation

The user's clarified requirement is constant-space operation during a long-running world: repeated Rova use must not append one more retained object, key, log record, or visual cache entry forever. The implementation therefore uses fixed owner and projectile slots plus monotonic fences. It does not impose a finite-use lockout such as rejecting the 8,001st use.

No agents were used for this task, as explicitly requested by the user.

#### Files inspected

The implementation and lifecycle review covered:

- `Netcode/RovaLifecycleNetworking.cs`
- `Netcode/RovaLifecycleProtocol.cs`
- `Netcode/RovaRetirementIndex.cs`
- `Items/Ruby/RovaCenter.cs`
- `Items/Ruby/RovaBeam.cs`
- `Items/Ruby/RovaBeamEndpoint.cs`
- `Items/Ruby/RovaFirePillar.cs`
- `Items/Ruby/RovaRing.cs`
- `Items/Ruby/RovaLavaGlobVisual.cs`
- `Items/Ruby/RovaLavaCoreVisual.cs`
- `Items/Ruby/EruptionSmokeVisuals.cs`
- `Items/Ruby/RovaProjectileLink.cs`
- `SariaCombatExtensions.cs`
- `SariaModSystem.cs`
- `Tests/RovaLifecycleProtocolHarness.csproj`
- `Tests/RovaLifecycleProtocolTests.cs`
- this work log

#### Exact protocol-retirement change

The old networking fields were:

```csharp
private static readonly HashSet<RovaCenterKey> RetiredCenters =
    new HashSet<RovaCenterKey>();
private static readonly HashSet<RovaBeamKey> RetiredBeams =
    new HashSet<RovaBeamKey>();
```

Every retired center generation and beam shot could add another key during one world session. The new networking field is:

```csharp
private static readonly RovaRetirementIndex RetirementIndex =
    new RovaRetirementIndex(Main.maxPlayers, Main.maxProjectiles);
```

`Netcode/RovaRetirementIndex.cs` stores only fixed arrays sized by the engine's owner and projectile limits. Its retained state is:

```csharp
private readonly RovaCenterKey[] latestCenterKeys;
private readonly int[] retiredCenterEpochThrough;
private readonly RovaCenterKey[] beamFenceCenters;
private readonly int[] retiredBeamShotThrough;
private readonly ulong[] retiredBoundaryBeamIdentities;
private readonly bool[] retireAllBoundaryBeamIdentities;
private readonly RovaBeamKey[] activeBeamKeys;
```

Center epochs collapse into one retired-through watermark per owner. Beam shots collapse into one retired-through watermark per owner and center generation. Only the current boundary shot's exact projectile identities use a fixed bitset. A no-beam manifest marks all identities in the completed boundary shot retired while leaving the next pending shot open. An active exact center or beam key remains an explicit fixed-slot exception so valid current gameplay is not rejected.

All former retirement-set call sites in `Netcode/RovaLifecycleNetworking.cs` now call one of `ObserveActiveCenter`, `ObserveActiveBeam`, `RetireCenter`, `RetireBeam`, `ApplyManifest`, or `RetirementIndex.Clear`. This includes server admission, server pre-kill notification, watchdog repair, client retirement packets, manifest application, duplicate cleanup, `IsRetired`, `FindAcceptedCenter`, and `FindAcceptedBeam`.

#### Boundary-invariant correction found during verification

The first compact implementation had this exact boundary transition:

```csharp
private void AdvanceBeamBoundary(RovaBeamKey key)
{
    if (key.ShotSequence > retiredBeamShotThrough[owner])
        retiredBeamShotThrough[owner] = key.ShotSequence;

    if (key.ShotSequence == retiredBeamShotThrough[owner])
        SetBoundaryIdentityRetired(owner, key.BeamIdentity);
}
```

During a focused test, a temporary diagnostic line was added and then removed before the final source:

```csharp
Console.WriteLine(
    $"DEBUG no-beam: shot2/90={retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 2, 90))}, shot3/90={retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 3, 90))}");
```

It showed that an exact identity bit from an earlier center could survive into a new center's boundary because the bitset itself was fixed by owner and the old bits were not cleared. The corrected code now clears the fixed owner slice whenever the shot watermark or center fence advances, and tracks the no-beam all-identities state:

```csharp
if (key.ShotSequence > retiredBeamShotThrough[owner])
{
    retiredBeamShotThrough[owner] = key.ShotSequence;
    ClearBoundaryIdentities(owner);
    retireAllBoundaryBeamIdentities[owner] = false;
}

if (key.ShotSequence == retiredBeamShotThrough[owner])
{
    if (retireAllBoundaryIdentities)
        retireAllBoundaryBeamIdentities[owner] = true;
    else
        SetBoundaryIdentityRetired(owner, key.BeamIdentity);
}
```

The same fixed slice is cleared when `EnsureBeamFence` switches to a new center generation. `Contains(RovaBeamKey)` returns retired for every identity at an all-retired boundary, or for the exact identity bit at an exact boundary, while an exact active beam is still accepted first. This preserves same-shot replacement behavior without retaining a historical tombstone per use.

#### Exact visual-cache change

The old charge vortex cache was:

```csharp
private static readonly Dictionary<int, List<RovaLavaGlob>> ChargeGlobVortices = new();
```

The new cache is fixed by projectile slot:

```csharp
private static readonly List<RovaLavaGlob>[] ChargeGlobVortices =
    new List<RovaLavaGlob>[Main.maxProjectiles];
private static readonly int[] ChargeGlobProjectileOwners =
    new int[Main.maxProjectiles];
private static readonly int[] ChargeGlobProjectileIdentities =
    new int[Main.maxProjectiles];
private static readonly bool[] HasChargeGlobProjectile =
    new bool[Main.maxProjectiles];
```

Each slot's list is limited to six globs. When a projectile slot is reused by another owner or identity, the old list is recycled and reused instead of leaving a dictionary entry behind. `SariaCombatExtensions.ClearTransientVisualCaches()` recycles all slots on world unload and mod unload. `SariaModSystem.OnWorldUnload` and `SariaModSystem.Unload` now call that method.

#### Other Rova collection review

The remaining Rova collections were inspected rather than blindly capped because their current limits already make them constant-space:

- `RovaBeam` limits beam globs to 42, core splash globs to their existing active budget, impact zones to their short cooldown lifetime, and fire pillars to five active projectile references.
- `RovaRing` limits ambient and charge globs and clears both lists on kill.
- `RovaBeamEndpoint` limits cap globs to 16 and flying globs to 36.
- `RovaFirePillar` creates a fixed set of flame, ribbon, flare, and ember description entries once per projectile, and its erupting glob list is one finite burst with expiry cleanup.
- `RovaLavaGlobVisual.TrailPool` is explicitly limited to 512 arrays.
- `EruptionSmokeVisuals.globalPuffOrder` is governed by a 512 active-puff budget and removes inactive queue heads.
- `RovaLavaCoreVisual.States` is keyed by the finite projectile index space and removes the state when its center projectile is killed.
- The center and beam admission replay dictionaries remove the previous key per owner, so they retain at most one terminal outcome per connected owner rather than one outcome per historical request.
- Rejected transport-identity `HashSet<int>` instances are bounded by the projectile identity space, cleared when a new identity search starts, and cleared on reset.

These remaining structures can retain a small fixed capacity after first use, but they do not grow with the number of later Rova uses.

#### Test harness correction and results

The focused harness initially failed before this change because the SDK default compile items included the unrelated `Tests/SariaLayerMaskMathTests.cs` file:

```text
CS0234: The type or namespace name 'Items' does not exist in the namespace 'SariaMod'
```

`Tests/RovaLifecycleProtocolHarness.csproj` was narrowed with:

```xml
<EnableDefaultCompileItems>false</EnableDefaultCompileItems>
```

and explicit compile includes for the Rova and protocol test files. The harness then passed 300 assertions before the boundary correction. After adding tests for shot-boundary clearing, center-fence clearing, all-identity no-beam retirement, and pending-shot exact retirement, the final result was:

```text
Rova lifecycle protocol tests passed: 302
EXIT=0
```

The run emitted only the existing `NETSDK1138` net6.0 end-of-support warning and `NU1900` vulnerability-feed connection warning against `127.0.0.1:9`.

The final source compile command was:

```powershell
dotnet msbuild SariaMod.csproj "/t:ResolveReferences;CoreCompile" /p:RestoreIgnoreFailedSources=true /v:minimal
```

Result: exit code 0. It emitted the repository's existing unused-using, unused-field, and similar warnings, with no compile errors from the constant-space changes.

A full package build was attempted earlier while the tModLoader clients were active. C# compilation reached the packaging target, but writing the installed package was blocked by:

```text
System.UnauthorizedAccessException: Access to the path
'C:\Users\david\OneDrive\Documents\My Games\Terraria\tModLoader-1.4.3\Mods\SariaMod.tmod' is denied.
```

The running clients were not stopped or disturbed. The compile-only check above verifies the source, but the installed `.tmod` was not replaced by this final source edit. No in-game multiplayer stress test was started during this implementation.

#### Remaining concerns

- The Rova retirement and charge-vortex paths now have fixed memory ceilings determined by `Main.maxPlayers`, `Main.maxProjectiles`, and the existing small visual budgets. Repeated use should settle at those fixed allocations instead of climbing with use count.
- Center epochs and beam shot sequences are currently `int` protocol fields. Their practical wrap point is billions of lifecycle events, not thousands, but a truly mathematical forever guarantee across integer wrap would require a wire-protocol revision and is intentionally outside this cleanup.
- The final installed package needs to be rebuilt after the active tModLoader clients exit before runtime testing can exercise the new code.
- No historical logs, captures, save data, or user files were deleted. No file was staged, committed, or pushed.

### 2026-09-13 HealBall target visibility and multiplayer synchronization

#### Reported behavior

Single-player HealBall targeting worked, but when Player A selected an NPC in multiplayer, Player B did not see the owner's `Ztarget` react or show the selected enemy.

#### Investigation and supervisor review

This was a new target-synchronization subject. The existing failure ledger and the rest of this work log contain no previous implementation that sends `Player.MinionAttackTargetNPC` from the HealBall click path, so no earlier failed approach was repeated.

Whis was used as the required supervisor. Whis inspected the complete work log and the target, input, and networking paths. Whis confirmed that `Player.MinionNPCTargetAim(false)` only changes the local `Player.MinionAttackTargetNPC` field and contains no network send. Whis also confirmed that `SariaCursorNetworking` synchronizes cursor coordinates only and is not the correct channel for an NPC target index. No files were edited and no runtime state was changed by the supervisor.

The installed tModLoader assembly was inspected with `dnlib` at:

```text
C:\Program Files (x86)\Steam\steamapps\common\tModLoader\tModLoader.dll
```

The inspection found these relevant vanilla behaviors:

- `Terraria.Player.MinionNPCTargetAim(bool)` searches the local NPC array and assigns `MinionAttackTargetNPC`; it does not send a packet.
- `Terraria.NetMessage.SendData` serializes `MessageID.MinionAttackTargetUpdate`, value `115`, with the player's current target as an `Int16`.
- `Terraria.MessageBuffer.GetData` applies message `115` to the authenticated sending player and the server relays it to the other clients.
- `Terraria.Main.TrySyncingMyPlayer` also checks this field, but it runs before `DoUpdateInWorld`. The custom release-edge call occurs in `FairyPlayer.PostUpdate`, after that snapshot, so an explicit event send is needed for immediate synchronization.

The visual side had a second, direct cause. `Items/Strange/Ztarget.cs` intentionally gated its entire alpha state machine with `isLocalOwner`, which forced every observer copy to keep the marker hidden even when the target index was available.

#### Exact implementation

Files changed:

- `FairyPlayer.cs`
- `Items/Strange/HealBall.cs`
- `Items/Strange/Ztarget.cs`

In `FairyPlayer.cs`, the new helper at lines 684-728 is:

```csharp
private void SyncMinionAttackTargetIfChanged(int previousTarget)
{
    if (previousTarget == Player.MinionAttackTargetNPC
        || Main.netMode == NetmodeID.SinglePlayer)
    {
        return;
    }

    bool canPublish = Main.netMode == NetmodeID.Server
        || (Main.netMode == NetmodeID.MultiplayerClient
            && Player.whoAmI == Main.myPlayer);
    if (!canPublish)
        return;

    NetMessage.SendData(
        MessageID.MinionAttackTargetUpdate,
        -1,
        -1,
        null,
        Player.whoAmI);

    if (Main.netMode == NetmodeID.MultiplayerClient
        && Main.clientPlayer != null)
    {
        Main.clientPlayer.MinionAttackTargetNPC = Player.MinionAttackTargetNPC;
    }
}
```

`ClearMinionAttackTargetAndSync` at lines 720-728 changes the target to `-1` only when it was not already `-1`, then uses the same helper. This makes hold-threshold clearing and LinkCable clearing transition-only operations. The local `Main.clientPlayer` snapshot is updated after an explicit send because this custom action occurs after vanilla's normal snapshot; that prevents vanilla from sending a duplicate copy on the next frame.

The release-edge click at lines 1057-1059 now stores the previous target, calls `Player.MinionNPCTargetAim(false)`, and sends only if the target index changed. The LinkCable and hold-threshold clear sites at lines 1012, 1268, and 1278 use `ClearMinionAttackTargetAndSync`. The direct target writes previously present in `HealBall.cs` lines 62 and 100 were replaced with that helper. A client observing another player cannot claim that player's target slot because the helper only publishes for the server or the local owning client.

`FairyPlayer.SyncPlayer` lines 765-773 now sends the server's current target to a late joiner with the same vanilla `MinionAttackTargetUpdate` packet.

In `Items/Strange/Ztarget.cs` lines 75-100, the old owner-only visual gate was replaced with:

```csharp
bool isLocalOwner = Main.myPlayer == Projectile.owner;
bool hasVisibleTarget = player.HasMinionAttackTargetNPC && !modPlayer.LinkCable;
if (hasVisibleTarget && Projectile.alpha >= 200)
{
    if (isLocalOwner)
    {
        SoundEngine.PlaySound(
            new SoundStyle("SariaMod/Sounds/ZtargetEnemy"),
            Projectile.Center);
    }
    Projectile.alpha = 0;
    Projectile.scale = (float).7;
}
if (!hasVisibleTarget && Projectile.alpha <= 100)
{
    // Existing cancel-sound handling remains owner-only.
    Projectile.alpha = 300;
}
```

The owner and every observer now render the same target state from their synchronized player copy. Target and cancel sounds remain local to the owner, so showing the marker to Player B does not create extra sound events.

#### Verification

Source compile command:

```powershell
dotnet msbuild SariaMod.csproj "/t:ResolveReferences;CoreCompile" /p:RestoreIgnoreFailedSources=true /v:minimal
```

Result: exit code `0`. The output contained only the repository's existing unused-using, unused-field, and similar warnings. There were no compile errors from the target synchronization change.

Additional source checks:

```powershell
git diff --check
rg -n -C 3 "MinionAttackTargetNPC\s*=|MinionNPCTargetAim" --glob '*.cs' --glob '!Tests/**' --glob '!Performance/**' --glob '!07,07,2026 old modsourcestuff/**' .
```

`git diff --check` reported no whitespace errors. The assignment search shows the gameplay target field is now written through the guarded helper, the one intentional `Main.clientPlayer` snapshot alignment, and the vanilla `MinionNPCTargetAim(false)` call. There are no target sends in `Ztarget.AI`, `Saria.AI`, or cursor publishing, and there is no per-tick target broadcast loop.

No live multiplayer test was started during this source change, and the installed `.tmod` was not replaced. The active tModLoader clients can keep running, but the package must be rebuilt after they exit before Player A and Player B can verify the marker in-world. No historical logs, captures, save data, or user files were deleted. No file was staged, committed, or pushed.
