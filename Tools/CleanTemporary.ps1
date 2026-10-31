$ErrorActionPreference = 'Stop'
# Clears the disposable output folders under Performance/Temporary.
# Double-click Tools/CleanTemporary.cmd (or run this file) to use it.
#
# Cleared:  Performance/Temporary/Logs        recordings and logs (files at the top of
#                                             the folder; its subfolders are kept)
#           Performance/Temporary/Builds      scratch build output (shader bytecode,
#                                             staged test builds, packaged .tmod copies)
#           Performance/Temporary/LiveCapture screenshot captures
# Kept:     Performance/Temporary/Reports     test reference data the Tests read
#
# Everything goes to the Recycle Bin, so it can be restored. The folders themselves
# stay (the performance recorder writes into Logs). Files in use, such as a
# recording that is still running, are skipped.

Add-Type -AssemblyName Microsoft.VisualBasic
$projectRoot = Split-Path $PSScriptRoot -Parent
$temporary = Join-Path $projectRoot 'Performance/Temporary'

$targets = @(
    @{ Name = 'Logs';        Path = Join-Path $temporary 'Logs';        TopFilesOnly = $true  },
    @{ Name = 'Builds';      Path = Join-Path $temporary 'Builds';      TopFilesOnly = $false },
    @{ Name = 'LiveCapture'; Path = Join-Path $temporary 'LiveCapture'; TopFilesOnly = $false }
)

$plan = @()
foreach ($target in $targets) {
    if (-not (Test-Path $target.Path)) { continue }
    if ($target.TopFilesOnly) {
        $items = @(Get-ChildItem -LiteralPath $target.Path -File)
    } else {
        $items = @(Get-ChildItem -LiteralPath $target.Path)
    }
    $bytes = 0
    foreach ($item in $items) {
        if ($item.PSIsContainer) {
            $bytes += (Get-ChildItem -LiteralPath $item.FullName -Recurse -File -ErrorAction SilentlyContinue |
                Measure-Object -Property Length -Sum).Sum
        } else {
            $bytes += $item.Length
        }
    }
    $plan += [pscustomobject]@{ Name = $target.Name; Items = $items; Bytes = $bytes }
}

$totalItems = ($plan | ForEach-Object { $_.Items.Count } | Measure-Object -Sum).Sum
if (-not $totalItems) {
    Write-Output 'Nothing to clean: the temporary folders are already empty.'
    return
}

Write-Output 'Performance/Temporary cleanup'
foreach ($entry in $plan) {
    Write-Output ('  {0,-12} {1,5} item(s)  {2,8:N1} MB' -f $entry.Name, $entry.Items.Count, ($entry.Bytes / 1MB))
}
Write-Output '  Reports      kept (test reference data)'
$answer = Read-Host 'Send these to the Recycle Bin? (Y/N)'
if ($answer -notmatch '^[Yy]') {
    Write-Output 'Cancelled. Nothing was removed.'
    return
}

$removed = 0
$skipped = 0
foreach ($entry in $plan) {
    foreach ($item in $entry.Items) {
        try {
            if ($item.PSIsContainer) {
                [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($item.FullName,
                    [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
                    [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
            } else {
                [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($item.FullName,
                    [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
                    [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
            }
            $removed++
        }
        catch {
            # Usually a file still open, e.g. a recording in progress.
            $skipped++
            Write-Output ("  skipped (in use?): " + $item.Name)
        }
    }
}
Write-Output ("Done: {0} item(s) sent to the Recycle Bin, {1} skipped." -f $removed, $skipped)
