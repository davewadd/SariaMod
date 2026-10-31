$ErrorActionPreference = 'Stop'
# Compiles Effects/LocatorTails.fx into Effects/LocatorTails.xnb (the file the mod loads).
# Run from anywhere:  powershell -ExecutionPolicy Bypass -File Tools\Assets\BuildLocatorTails.ps1
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$compiler = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe'
$sourcePath = Join-Path $projectRoot 'Effects/LocatorTails.fx'
# The raw compiler output is a temporary file, kept out of the mod's folders.
$buildPath = Join-Path $projectRoot 'Performance/Temporary/Builds/LocatorTails'
New-Item -ItemType Directory -Path $buildPath -Force | Out-Null
$bytecodePath = Join-Path $buildPath 'LocatorTails.fxb'
$contentPath = Join-Path $projectRoot 'Effects/LocatorTails.xnb'

# 1. fxc turns the HLSL text into shader bytecode. fx_2_0 = a whole "effect"
#    (parameters + technique + passes), the format FNA's MojoShader reads.
& $compiler /T fx_2_0 /Fo $bytecodePath $sourcePath
if ($LASTEXITCODE -ne 0) { throw 'LocatorTails effect compilation failed.' }

# 2. Wrap the bytecode in an XNB file so tModLoader's content loader can read it:
#    'XNB' header, platform 'w', version 5, the reader name, then the bytecode.
$bytecode = [System.IO.File]::ReadAllBytes($bytecodePath)
$writer = [System.IO.BinaryWriter]::new([System.IO.File]::Create($contentPath))
try {
    $writer.Write([byte[]]@(88,78,66,119,5,0)) # X N B w, version 5, uncompressed
    $writer.Write([int]0)                       # total size, filled in below
    $writer.Write([byte]1)                      # one content reader
    $writer.Write('Microsoft.Xna.Framework.Content.EffectReader, FNA')
    $writer.Write([int]0)                       # reader version
    $writer.Write([byte]0)                      # no shared resources
    $writer.Write([byte]1)                      # the asset uses reader 1
    $writer.Write([int]$bytecode.Length)
    $writer.Write($bytecode)
    $length = [int]$writer.BaseStream.Position
    $writer.BaseStream.Position = 6
    $writer.Write($length)
}
finally { $writer.Dispose() }
Write-Output "Compiled locator tails effect: $contentPath"
