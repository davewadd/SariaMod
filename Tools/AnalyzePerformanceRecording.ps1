param([string]$Recording)
$ErrorActionPreference = 'Stop'
# Summarises one performance recording from Performance/Temporary/Logs.
# Run without arguments for the newest recording, or pass its id, for example
#   .\Tools\AnalyzePerformanceRecording.ps1 20261031-161859-652-SP-19956
#
# Prints: a 20-second timeline, cost by swarm pellet load, the biggest
# per-system timings with 600+ swarm pellets compared to an idle scene, and
# the long-frame spikes matched to the per-second samples by time (the spike
# records do not carry the swarm count themselves).

$projectRoot = Split-Path $PSScriptRoot -Parent
$logs = Join-Path $projectRoot 'Performance/Temporary/Logs'
$samplesFile = if ($Recording) { Join-Path $logs "performance-samples-$Recording.csv" }
    else { (Get-ChildItem $logs -Filter 'performance-samples-*.csv' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName }
if (-not $samplesFile -or -not (Test-Path $samplesFile)) { throw "No samples file found in $logs" }
$id = [IO.Path]::GetFileNameWithoutExtension($samplesFile) -replace '^performance-samples-', ''
"Recording $id"

$invariant = [Globalization.CultureInfo]::InvariantCulture
function N($value) { $d = 0.0; if ([double]::TryParse("$value", [Globalization.NumberStyles]::Float, $invariant, [ref]$d)) { $d } else { [double]::NaN } }
function Average($rows, $column) { $v = $rows | ForEach-Object { N $_.$column } | Where-Object { -not [double]::IsNaN($_) -and $_ -ge 0 }; if ($v) { [math]::Round(($v | Measure-Object -Average).Average, 2) } else { '-' } }
function Maximum($rows, $column) { ($rows | ForEach-Object { N $_.$column } | Measure-Object -Maximum).Maximum }
function Short($column) { $column -replace '^(timing|counter)_', '' -replace '_current_ms$', '' }

$rows = Get-Content $samplesFile | Select-Object -Skip 1 | ConvertFrom-Csv
$start = [datetime]$rows[0].utc

"`n=== Timeline (20 s buckets) ==="
$rows | Group-Object { [int](([datetime]$_.utc - $start).TotalSeconds / 20) } | ForEach-Object {
    $g = $_.Group
    $o = [ordered]@{ time = ([datetime]$g[0].utc).ToLocalTime().ToString('HH:mm:ss') }
    foreach ($c in 'fps', 'update_current_ms', 'timing_ProjectilesPhase_current_ms', 'timing_FullDraw_current_ms',
        'timing_PsychicFieldDraw_current_ms', 'counter_GpuGameUsage') { $o[(Short $c)] = Average $g $c }
    foreach ($c in 'counter_SwarmPellets', 'counter_ActiveProjectiles', 'counter_PsychicFieldsActive', 'counter_PsychicDebugMode') { $o[(Short $c)] = Maximum $g $c }
    [pscustomobject]$o
} | Format-Table -AutoSize | Out-String -Width 300

"=== By swarm pellet load ==="
$rows | Group-Object { $s = N $_.counter_SwarmPellets; if ($s -le 0) { '0' } elseif ($s -lt 200) { '1-199' } elseif ($s -lt 600) { '200-599' } else { '600+' } } | ForEach-Object {
    $o = [ordered]@{ swarm = $_.Name; seconds = $_.Count }
    foreach ($c in 'fps', 'frame_p95_ms', 'update_current_ms', 'timing_ProjectilesPhase_current_ms', 'timing_FullDraw_current_ms',
        'timing_DrawProjectiles_current_ms', 'timing_LocatorPelletDamage_current_ms', 'counter_GpuGameUsage') { $o[(Short $c)] = Average $_.Group $c }
    [pscustomobject]$o
} | Format-Table -AutoSize | Out-String -Width 300

$heavy = @($rows | Where-Object { (N $_.counter_SwarmPellets) -ge 600 })
$idle = @($rows | Where-Object { (N $_.counter_SwarmPellets) -eq 0 -and (N $_.counter_ActiveProjectiles) -lt 30 })
if ($heavy.Count -gt 0 -and $idle.Count -gt 0) {
    "=== Added cost with 600+ swarm pellets ($($heavy.Count) s) vs idle ($($idle.Count) s), top 20 ==="
    $rows[0].PSObject.Properties.Name | Where-Object { $_ -match '^timing_.*_current_ms$' } | ForEach-Object {
        $h = Average $heavy $_; $i = Average $idle $_
        if ($h -ne '-' -and $i -ne '-') { [pscustomobject]@{ timing = Short $_; swarm = $h; idle = $i; added = [math]::Round($h - $i, 3) } }
    } | Sort-Object added -Descending | Select-Object -First 20 | Format-Table -AutoSize | Out-String -Width 300
}

$bySecond = @{}
foreach ($r in $rows) { $bySecond[([datetime]$r.utc).ToUniversalTime().ToString('HHmmss')] = $r }
$frame = [regex]'"utc":"(?<utc>[^"]+)".*?"frameMs":(?<ms>[\d.]+)'
$list = [regex]'"frameContributors":\[(?<list>[^\]]*)\]'
$entry = [regex]'"category":"(?<cat>[^"]+)","name":"[^"]*","milliseconds":(?<ms>[\d.]+)'
$frameUtc = [regex]'"frameUtc":"(?<utc>[^"]+)"'
$seen = @{} # a spike can be written again in a later record; keep each frame once
$spikes = foreach ($file in Get-ChildItem $logs -Filter "performance-spikes-$id*.jsonl") {
    # Shared read: the game may still be writing the newest part.
    $reader = New-Object IO.StreamReader([IO.File]::Open($file.FullName, 'Open', 'Read', 'ReadWrite'))
    try { $lines = while (($text = $reader.ReadLine()) -ne $null) { $text } } finally { $reader.Close() }
    foreach ($line in $lines) {
        $m = $frame.Match($line); if (-not $m.Success) { continue }
        $key = $frameUtc.Match($line).Groups['utc'].Value
        if ($key) { if ($seen.ContainsKey($key)) { continue }; $seen[$key] = $true }
        $utc = ([datetime]$m.Groups['utc'].Value).ToUniversalTime()
        $sample = $null
        foreach ($offset in 0, 1, -1) { $key = $utc.AddSeconds($offset).ToString('HHmmss'); if ($bySecond.ContainsKey($key)) { $sample = $bySecond[$key]; break } }
        $top = ($entry.Matches($list.Match($line).Groups['list'].Value) | Select-Object -First 3 |
            ForEach-Object { "$($_.Groups['cat'].Value) $([math]::Round((N $_.Groups['ms'].Value), 1))" }) -join ', '
        [pscustomobject]@{ time = $utc.ToLocalTime().ToString('HH:mm:ss.fff'); ms = [math]::Round((N $m.Groups['ms'].Value), 1)
            swarm = if ($sample) { N $sample.counter_SwarmPellets } else { -1 }
            projectiles = if ($sample) { N $sample.counter_ActiveProjectiles } else { -1 }
            debug = if ($sample) { $sample.counter_PsychicDebugMode } else { '?' }; top3 = $top }
    }
}
$allocationFile = Join-Path $logs "performance-allocations-$id.csv"
if (Test-Path $allocationFile) {
    # Each line: utc, bytes the main thread allocated that second, top categories as Name:bytes.
    $totals = @{}; $seconds = 0; $allBytes = 0L
    foreach ($line in (Get-Content $allocationFile | Select-Object -Skip 2)) {
        $parts = $line.Split(',', 3); if ($parts.Count -lt 3) { continue }
        $seconds++; $allBytes += [long]$parts[1]
        foreach ($entry in $parts[2].Split(';')) {
            $pair = $entry.Split(':'); if ($pair.Count -ne 2) { continue }
            if (-not $totals.ContainsKey($pair[0])) { $totals[$pair[0]] = 0L }
            $totals[$pair[0]] += [long]$pair[1]
        }
    }
    "=== Allocations: $([math]::Round($allBytes / [math]::Max(1, $seconds) / 1KB)) KB per second on the main thread over $seconds s (nested categories overlap) ==="
    $totals.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 20 |
        ForEach-Object { [pscustomobject]@{ category = $_.Key; kbPerSecond = [math]::Round($_.Value / [math]::Max(1, $seconds) / 1KB, 1) } } |
        Format-Table -AutoSize | Out-String -Width 300
}

"=== Long-frame spikes: $(@($spikes).Count) total, $(@($spikes | Where-Object { $_.swarm -gt 0 }).Count) with swarm pellets ==="
"Worst 15 with swarm pellets:"
$spikes | Where-Object { $_.swarm -gt 0 } | Sort-Object ms -Descending | Select-Object -First 15 | Format-Table -AutoSize | Out-String -Width 300
"Worst 10 overall:"
$spikes | Sort-Object ms -Descending | Select-Object -First 10 | Format-Table -AutoSize | Out-String -Width 300
