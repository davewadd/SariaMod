$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$compiler = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe'
$sourcePath = Join-Path $projectRoot 'Effects/RovaBeamHeatWarp.fx'
$buildPath = Join-Path $projectRoot 'Performance/Temporary/Builds/RovaBeamHeatWarp'
New-Item -ItemType Directory -Path $buildPath -Force | Out-Null
$bytecodePath = Join-Path $buildPath 'RovaBeamHeatWarp.fxb'
$contentPath = Join-Path $projectRoot 'Effects/RovaBeamHeatWarp.xnb'
& $compiler /T fx_2_0 /Fo $bytecodePath $sourcePath
if ($LASTEXITCODE -ne 0) { throw 'RovaBeamHeatWarp effect compilation failed.' }

# Standard XNB5 EffectReader envelope, owned and disposed by tML's asset repository.
$bytecode = [System.IO.File]::ReadAllBytes($bytecodePath)
$writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create($contentPath))
try {
    $writer.Write([byte[]]@(88,78,66,119,5,0))
    $writer.Write([int]0)
    $writer.Write([byte]1)
    $writer.Write('Microsoft.Xna.Framework.Content.EffectReader, FNA')
    $writer.Write([int]0)
    $writer.Write([byte]0)
    $writer.Write([byte]1)
    $writer.Write([int]$bytecode.Length)
    $writer.Write($bytecode)
    $writer.Flush()
    $length = $writer.BaseStream.Length
    $writer.BaseStream.Position = 6
    $writer.Write([int]$length)
} finally { $writer.Dispose() }
