param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory,

    [int]$DurationSeconds = 600,
    [int]$FramesPerSecond = 5,
    [int]$CaptureWidth = 1920,
    [int]$CaptureHeight = 1040,
    [long]$JpegQuality = 82
)

$ErrorActionPreference = 'Stop'
$maximumCaptureDurationSeconds = 600
$maximumCaptureFrames = $maximumCaptureDurationSeconds * 15
$maximumCaptureOutputBytes = 384L * 1024L * 1024L
$metadataReservationBytes = 4L * 1024L * 1024L
$maximumErrorCharacters = 64 * 1024

if ($DurationSeconds -le 0) {
    throw 'DurationSeconds must be positive.'
}
if ($DurationSeconds -gt $maximumCaptureDurationSeconds) {
    throw "DurationSeconds must not exceed $maximumCaptureDurationSeconds seconds."
}
if ($FramesPerSecond -lt 1 -or $FramesPerSecond -gt 15) {
    throw 'FramesPerSecond must be between 1 and 15.'
}
if ($CaptureWidth -le 0 -or $CaptureHeight -le 0) {
    throw 'Capture dimensions must be positive.'
}
if ($JpegQuality -lt 1 -or $JpegQuality -gt 100) {
    throw 'JpegQuality must be between 1 and 100.'
}

$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)
[System.IO.Directory]::CreateDirectory($resolvedOutput) | Out-Null

function Get-CaptureOutputBytes {
    [long]$total = 0
    foreach ($path in [System.IO.Directory]::EnumerateFiles(
        $resolvedOutput,
        '*',
        [System.IO.SearchOption]::TopDirectoryOnly)) {
        $total += (Get-Item -LiteralPath $path).Length
    }
    return $total
}

$existingFrames = @([System.IO.Directory]::EnumerateFiles(
    $resolvedOutput,
    'frame_*.jpg',
    [System.IO.SearchOption]::TopDirectoryOnly))
if ($existingFrames.Count -gt 0) {
    throw 'OutputDirectory already contains capture frames. Use a new directory for each capture.'
}

$markerNames = @(
    'frames.csv',
    'recording.ready',
    'recording.stop',
    'recording.complete',
    'recording.error.txt'
)
foreach ($markerName in $markerNames) {
    if ([System.IO.File]::Exists((Join-Path $resolvedOutput $markerName))) {
        throw "OutputDirectory already contains $markerName. Use a new directory for each capture."
    }
}

$initialOutputBytes = Get-CaptureOutputBytes
if ($initialOutputBytes -gt ($maximumCaptureOutputBytes - $metadataReservationBytes)) {
    throw 'OutputDirectory is too large to start a bounded capture.'
}

Add-Type -AssemblyName System.Drawing

$jpegCodec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() |
    Where-Object { $_.MimeType -eq 'image/jpeg' } |
    Select-Object -First 1
if ($null -eq $jpegCodec) {
    throw 'The JPEG image codec is unavailable.'
}

$qualityEncoder = [System.Drawing.Imaging.Encoder]::Quality
$encoderParameters = New-Object System.Drawing.Imaging.EncoderParameters 1
$encoderParameters.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter(
    $qualityEncoder,
    $JpegQuality
)

$captureProcess = [System.Diagnostics.Process]::GetCurrentProcess()
try {
    $captureProcess.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal
}
catch {
    # Priority is only a performance safeguard. Capture can continue if Windows rejects it.
}

$manifestPath = Join-Path $resolvedOutput 'frames.csv'
$readyPath = Join-Path $resolvedOutput 'recording.ready'
$stopPath = Join-Path $resolvedOutput 'recording.stop'
$completePath = Join-Path $resolvedOutput 'recording.complete'
$errorPath = Join-Path $resolvedOutput 'recording.error.txt'

$manifest = New-Object System.IO.StreamWriter($manifestPath, $false, [System.Text.Encoding]::UTF8)
$manifest.AutoFlush = $true
$manifest.WriteLine('frame,local_time,elapsed_ms,capture_ms,file')

$frameIntervalMs = 1000.0 / $FramesPerSecond
$runTimer = [System.Diagnostics.Stopwatch]::StartNew()
$frameNumber = 0
$limitReason = 'duration'

try {
    [System.IO.File]::WriteAllText(
        $readyPath,
        [DateTimeOffset]::Now.ToString('O'),
        [System.Text.Encoding]::UTF8
    )

    while ($runTimer.Elapsed.TotalSeconds -lt $DurationSeconds -and
           -not [System.IO.File]::Exists($stopPath)) {
        if ($frameNumber -ge $maximumCaptureFrames) {
            $limitReason = 'frame-limit'
            break
        }

        $scheduledStartMs = $frameNumber * $frameIntervalMs
        $remainingMs = $scheduledStartMs - $runTimer.Elapsed.TotalMilliseconds
        if ($remainingMs -gt 1) {
            [System.Threading.Thread]::Sleep([int][Math]::Floor($remainingMs))
        }

        $captureTimer = [System.Diagnostics.Stopwatch]::StartNew()
        $capturedAt = [DateTimeOffset]::Now
        $fileName = 'frame_{0:D6}.jpg' -f $frameNumber
        $framePath = Join-Path $resolvedOutput $fileName
        $temporaryFramePath = $framePath + '.tmp'
        $bitmap = New-Object System.Drawing.Bitmap(
            $CaptureWidth,
            $CaptureHeight,
            [System.Drawing.Imaging.PixelFormat]::Format24bppRgb
        )
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.CopyFromScreen(
                    0,
                    0,
                    0,
                    0,
                    (New-Object System.Drawing.Size($CaptureWidth, $CaptureHeight)),
                    [System.Drawing.CopyPixelOperation]::SourceCopy
                )
            }
            finally {
                $graphics.Dispose()
            }

            $bitmap.Save($temporaryFramePath, $jpegCodec, $encoderParameters)
        }
        finally {
            $bitmap.Dispose()
        }

        try {
            if ((Get-CaptureOutputBytes) -gt ($maximumCaptureOutputBytes - $metadataReservationBytes)) {
                $limitReason = 'byte-limit'
                break
            }

            [System.IO.File]::Move($temporaryFramePath, $framePath)
        }
        finally {
            if ([System.IO.File]::Exists($temporaryFramePath)) {
                [System.IO.File]::Delete($temporaryFramePath)
            }
        }

        $captureTimer.Stop()
        $manifestLine = '{0},{1},{2:F3},{3:F3},{4}' -f @(
            $frameNumber,
            $capturedAt.ToString('O'),
            $runTimer.Elapsed.TotalMilliseconds,
            $captureTimer.Elapsed.TotalMilliseconds,
            $fileName
        )
        $manifest.WriteLine($manifestLine)
        $frameNumber++
    }

    if ([System.IO.File]::Exists($stopPath)) {
        $limitReason = 'requested-stop'
    }

    [System.IO.File]::WriteAllText(
        $completePath,
        ('frames={0};reason={1};finished={2}' -f @(
            $frameNumber,
            $limitReason,
            [DateTimeOffset]::Now.ToString('O')
        )),
        [System.Text.Encoding]::UTF8
    )
}
catch {
    $errorText = $_.Exception.ToString()
    if ($errorText.Length -gt $maximumErrorCharacters) {
        $errorText = $errorText.Substring(0, $maximumErrorCharacters) + "`r`n[truncated]"
    }
    [System.IO.File]::WriteAllText(
        $errorPath,
        $errorText,
        [System.Text.Encoding]::UTF8
    )
    throw
}
finally {
    $runTimer.Stop()
    $manifest.Dispose()
    $encoderParameters.Dispose()
}
