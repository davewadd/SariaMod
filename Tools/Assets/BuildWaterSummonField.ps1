$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$effectDirectory = Join-Path $projectRoot 'Effects'
$compiler = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe'
$sourcePath = Join-Path $effectDirectory 'WaterSummonField.fx'
$bytecodePath = Join-Path $effectDirectory 'WaterSummonField.fxb'
$contentPath = Join-Path $effectDirectory 'WaterSummonField.xnb'
& $compiler /Od /T fx_2_0 /Fo $bytecodePath $sourcePath
if ($LASTEXITCODE -ne 0) { throw 'WaterSummonField effect compilation failed.' }

# Standard uncompressed XNB5 EffectReader envelope. tML's content repository
# loads XNB effects on its graphics thread and owns their disposal.
$bytecode = [System.IO.File]::ReadAllBytes($bytecodePath)
$writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create($contentPath))
try {
    $writer.Write([byte[]]@(88,78,66,119,5,0)) # XNB, Windows, version5, uncompressed
    $writer.Write([int]0)
    $writer.Write([byte]1) # One reader, small seven-bit integer.
    $writer.Write('Microsoft.Xna.Framework.Content.EffectReader, FNA')
    $writer.Write([int]0)
    $writer.Write([byte]0) # No shared resources.
    $writer.Write([byte]1) # Reader index.
    $writer.Write([int]$bytecode.Length)
    $writer.Write($bytecode)
    $length = [int]$writer.BaseStream.Position
    $writer.BaseStream.Position = 6
    $writer.Write($length)
}
finally { $writer.Dispose() }
Write-Output "Compiled water field effect: $contentPath"

