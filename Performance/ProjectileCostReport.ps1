param([string]$Recording, [double]$SlowSecondMs = 80, [int]$Top = 10)
# Summarizes a performance-projectiles-*.csv recording (README, "performance-projectiles").
# Without -Recording it reads the newest one in Performance\Temporary\Logs.
# Per Saria form: the projectile types with the most update plus draw time, then
# every second whose total projectile time reached -SlowSecondMs, with its top types.
if (-not $Recording)
{
    $Recording = (Get-ChildItem "Performance\Temporary\Logs" -Filter "performance-projectiles-*.csv" |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
if (-not $Recording) { "No performance-projectiles recording found."; return }
"Recording: $Recording"
$seconds = Get-Content $Recording | Where-Object { $_ -notmatch '^#' -and $_ -notmatch '^utc,' } | ForEach-Object {
    $columns = $_ -split ',', 5
    $types = @(if ($columns.Count -ge 5 -and $columns[4]) {
        $columns[4] -split ';' | ForEach-Object {
            $parts = $_ -split ':'
            # Content names may contain ':' only in the mod prefix; the last four parts are numbers.
            $n = $parts.Count
            [pscustomobject]@{ Content = ($parts[0..($n - 5)] -join ':'); Updates = [int]$parts[$n - 4]; Draws = [int]$parts[$n - 3];
                UpdateMs = [double]$parts[$n - 2]; DrawMs = [double]$parts[$n - 1] }
        }
    })
    [pscustomobject]@{ Local = ([datetime]::Parse($columns[0]).ToLocalTime().ToString('HH:mm:ss')); Form = $columns[1];
        Total = [double]$columns[2] + [double]$columns[3]; Types = $types }
}
foreach ($form in ($seconds | Group-Object Form))
{
    "--- $($form.Name): $($form.Count) seconds, average projectile time {0:0.0} ms per second" -f ($form.Group | Measure-Object Total -Average).Average
    $form.Group | ForEach-Object { $_.Types } | Group-Object Content | ForEach-Object {
        $g = $_.Group
        [pscustomobject]@{ Content = $_.Name; MsPerSecond = [math]::Round((($g | Measure-Object UpdateMs -Sum).Sum + ($g | Measure-Object DrawMs -Sum).Sum) / $form.Count, 2);
            UpdateMs = [math]::Round(($g | Measure-Object UpdateMs -Sum).Sum / $form.Count, 2); DrawMs = [math]::Round(($g | Measure-Object DrawMs -Sum).Sum / $form.Count, 2);
            UpdatesPerSecond = [math]::Round(($g | Measure-Object Updates -Sum).Sum / $form.Count) }
    } | Sort-Object MsPerSecond -Descending | Select-Object -First $Top | Format-Table -AutoSize | Out-String -Width 160
}
"--- seconds with at least $SlowSecondMs ms of projectile time"
$seconds | Where-Object { $_.Total -ge $SlowSecondMs } | ForEach-Object {
    "{0} {1,-8} {2,6:0.0} ms: {3}" -f $_.Local, $_.Form, $_.Total,
        (($_.Types | Select-Object -First 3 | ForEach-Object { "{0} x{1} {2:0.0} ms" -f $_.Content, $_.Updates, ($_.UpdateMs + $_.DrawMs) }) -join ', ')
}
