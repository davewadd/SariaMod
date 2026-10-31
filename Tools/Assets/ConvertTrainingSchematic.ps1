param([Parameter(Mandatory=$true)][string]$Schematic, [Parameter(Mandatory=$true)][string]$Settings,
    [Parameter(Mandatory=$true)][string]$Output, [string]$ClassName = 'TrainingDimensionCabinLayout',
    [int]$CropX = 0, [int]$CropY = 0, [int]$CropWidth = 0, [int]$CropHeight = 0,
    [Parameter(Mandatory=$true)][string]$VersionData, [switch]$LegacyOmitTorches)
$ErrorActionPreference = 'Stop'
[xml]$metadata = Get-Content -LiteralPath $Settings
$types = @{}
foreach ($tile in $metadata.SelectNodes('//Tile')) { $types[[int]$tile.Id] = $tile }
$reader = [System.IO.BinaryReader]::new([System.IO.File]::OpenRead($Schematic))
try {
    $name = $reader.ReadString()
    $fileVersion = $reader.ReadInt32()
    $modern = $fileVersion -gt 10000
    $version = if ($modern) { $fileVersion - 10000 } else { $fileVersion }
    if ($version -ne 192 -and !($modern -and $version -ge 222 -and $version -le 279)) {
        throw 'This converter supports version-192 and embedded-framing version-222 through 279 schematics.'
    }
    if ($modern) {
        $frameCount = $reader.ReadInt16()
        if ($frameCount -le 0 -or $frameCount -gt 4096) { throw 'Invalid embedded framing table.' }
        $frameBytes = $reader.ReadBytes([int][Math]::Ceiling($frameCount / 8))
        $frames = @(for ($i=0; $i -lt $frameCount; $i++) {
            if ($frameBytes[[int][Math]::Floor($i / 8)] -band (1 -shl ($i % 8))) { $i }
        })
    } else {
        $frames = (Get-Content -LiteralPath $VersionData -Raw | ConvertFrom-Json).saveVersions."$version".framedTileIds
    }
    if (!$frames) { throw "Historical framing metadata is required for version $version." }
    $width = $reader.ReadInt32(); $height = $reader.ReadInt32()
    $grid = New-Object 'object[,]' $width,$height
    $recent = [System.Collections.Generic.Queue[string]]::new()
    $tileCounts = @{}; $wallCounts = @{}
    for ($x=0; $x -lt $width; $x++) {
        for ($y=0; $y -lt $height; $y++) {
            $offset=$reader.BaseStream.Position
            $a=$reader.ReadByte(); $b=0; $c=0; $d=0
            if ($a -band 1) { $b=$reader.ReadByte(); if ($b -band 1) { $c=$reader.ReadByte() } }
            if ($version -ge 269 -and ($c -band 1)) { $d=$reader.ReadByte() }
            if ($d -band 30) { throw 'This target Terraria version cannot preserve invisible or fullbright coatings.' }
            $type=-1; $fx=0; $fy=0; $wall=0; $paint=0; $wallPaint=0; $liquid=0; $framed=$false
            if ($a -band 2) {
                $type=[int]$reader.ReadByte(); if ($a -band 32) { $type += 256 * $reader.ReadByte() }
                if (!$types.ContainsKey($type)) { throw "Unknown tile $type at $x,$y (offset $offset)." }
                $framed = $frames -contains $type
                if ($framed) { $fx=$reader.ReadInt16(); $fy=$reader.ReadInt16() }
                if ($c -band 8) { $paint=$reader.ReadByte() }
            }
            if ($a -band 4) { $wall=$reader.ReadByte(); if ($c -band 16) { $wallPaint=$reader.ReadByte() } }
            $liquidType=($a -band 24) -shr 3
            if ($liquidType) { $liquid=$reader.ReadByte() }
            if ($version -ge 269 -and ($c -band 128)) { throw 'This target Terraria version cannot preserve shimmer.' }
            if ($c -band 64) {
                if ($version -lt 222) { throw 'Version 192 does not support high wall IDs.' }
                $wall += 256 * $reader.ReadByte()
            }
            $repeat=0
            switch (($a -band 192) -shr 6) { 1 { $repeat=$reader.ReadByte() }; 2 { $repeat=$reader.ReadInt16() }; 3 { $repeat=$reader.ReadInt16() } }
            $recent.Enqueue("x=$x y=$y offset=$offset flags=$a/$b/$c type=$type frame=$fx/$fy repeat=$repeat")
            if ($recent.Count -gt 12) { $null=$recent.Dequeue() }
            if ($repeat -lt 0 -or $y+$repeat -ge $height) { throw ('Invalid run length. Recent records: '+($recent -join '; ')) }
            # Retain the old lossy projection only as a migration baseline.
            $symbol=if($wall) { '.' } else { ' ' }
            if ($c -band 4) { $symbol=if($wall) { '.' } else { ' ' } }
            elseif ($type -eq 10) { $symbol='D' }
            elseif ($type -eq 19) {
                $symbol='='
                switch (($b -band 112) -shr 4) { 2 { $symbol='>' }; 3 { $symbol='<' } }
            }
            elseif ($type -eq 21 -and $fx%36 -eq 0 -and $fy%36 -eq 0) { $symbol='C' }
            elseif ($type -eq 101 -and $fx%54 -eq 0 -and $fy%72 -eq 0) { $symbol='B' }
            elseif ($type -eq 139 -and $fx%36 -eq 0 -and $fy%36 -eq 0) { $symbol='M' }
            elseif ($type -eq 4 -and !$LegacyOmitTorches) { $symbol='!' }
            elseif ($type -ge 0 -and $types[$type].Solid -eq 'true' -and $types[$type].Framed -ne 'true') {
                $symbol='#'
                switch (($b -band 112) -shr 4) { 1 { $symbol=',' }; 2 { $symbol='/' }; 3 { $symbol='\' }; 4 { $symbol='^' }; 5 { $symbol='v' } }
            }
            $state=(($b -band 112) -shr 4) -bor (($b -band 14) -shl 2)
            if ($c -band 2) { $state=$state -bor 64 }
            if ($c -band 4) { $state=$state -bor 128 }
            if ($c -band 32) { $state=$state -bor 256 }
            if ($framed) { $state=$state -bor 512 }
            $cell=@($type,$fx,$fy,$wall,$paint,$wallPaint,$liquid,[Math]::Max(0,$liquidType-1),$state,[char]$symbol)
            for ($k=0; $k -le $repeat; $k++) { $grid[$x,($y+$k)]=$cell }
            if ($type -ge 0) { $tileCounts[$type]+=$repeat+1 }
            if ($wall) { $wallCounts[$wall]+=$repeat+1 }
            $y += $repeat
        }
    }
    $chests=[System.Collections.Generic.List[object]]::new()
    $chestCount=$reader.ReadInt16(); $slots=$reader.ReadInt16()
    for ($i=0; $i -lt $chestCount; $i++) {
        $chest=@($reader.ReadInt32(),$reader.ReadInt32(),$reader.ReadString())
        for ($slot=0; $slot -lt $slots; $slot++) {
            $stack=$reader.ReadInt16()
            if ($stack -gt 0) { $null=$reader.ReadInt32(); $null=$reader.ReadByte() }
        }
        $chests.Add($chest)
    }
    $signs=[System.Collections.Generic.List[object]]::new()
    $signCount=$reader.ReadInt16()
    for ($i=0; $i -lt $signCount; $i++) {
        $signText=$reader.ReadString(); $signs.Add(@($reader.ReadInt32(),$reader.ReadInt32(),$signText))
    }
    if ($modern -and $reader.ReadInt32() -ne 0) { throw 'Tile-entity schematics require a dedicated migration before importing.' }
    if ($reader.ReadString() -ne $name -or $reader.ReadInt32() -ne $version -or
        $reader.ReadInt32() -ne $width -or $reader.ReadInt32() -ne $height -or $reader.BaseStream.Position -ne $reader.BaseStream.Length) {
        throw 'Schematic footer failed verification. No output was written.'
    }
    if (!$CropWidth) { $CropWidth=$width-$CropX }; if (!$CropHeight) { $CropHeight=$height-$CropY }
    if ($CropX -lt 0 -or $CropY -lt 0 -or $CropX+$CropWidth -gt $width -or $CropY+$CropHeight -gt $height) { throw 'Crop outside schematic.' }
    $packed=[System.IO.MemoryStream]::new()
    $gzip=[System.IO.Compression.GZipStream]::new($packed,[System.IO.Compression.CompressionMode]::Compress,$true)
    $writer=[System.IO.BinaryWriter]::new($gzip)
    try {
        $writer.Write([int]1); $writer.Write([int]$CropWidth); $writer.Write([int]$CropHeight)
        for ($y=$CropY; $y -lt $CropY+$CropHeight; $y++) {
            for ($x=$CropX; $x -lt $CropX+$CropWidth; $x++) {
                $cell=$grid[$x,$y]
                $writer.Write([int16]$cell[0]); $writer.Write([int16]$cell[1]); $writer.Write([int16]$cell[2])
                $writer.Write([uint16]$cell[3]); $writer.Write([byte]$cell[4]); $writer.Write([byte]$cell[5])
                $writer.Write([byte]$cell[6]); $writer.Write([byte]$cell[7]); $writer.Write([uint16]$cell[8]); $writer.Write([byte][char]$cell[9])
            }
        }
        foreach ($collection in @(@{ Items=$chests }, @{ Items=$signs })) {
            $selected=@($collection.Items | Where-Object { $_[0] -ge $CropX -and $_[0] -lt $CropX+$CropWidth -and $_[1] -ge $CropY -and $_[1] -lt $CropY+$CropHeight })
            $writer.Write([int]$selected.Count)
            foreach ($entry in $selected) { $writer.Write([int]($entry[0]-$CropX)); $writer.Write([int]($entry[1]-$CropY)); $writer.Write([string]$entry[2]) }
        }
    } finally { $writer.Dispose() }
    $base64=[Convert]::ToBase64String($packed.ToArray()); $packed.Dispose()
    $hash=(Get-FileHash -LiteralPath $Schematic -Algorithm SHA256).Hash
    $source=@('namespace SariaMod.SubWorlds','{',('    internal static class '+$ClassName),'    {',
        ('        // Original tiles, walls and furniture from '+[System.IO.Path]::GetFileName($Schematic)+'. Chests start empty.'),
        ('        internal const string SourceSha256 = "'+$hash+'";'),
        '        internal static readonly TrainingDimensionSchematic Data = TrainingDimensionSchematic.Decode(')
    for ($i=0; $i -lt $base64.Length; $i+=120) {
        $chunk=$base64.Substring($i,[Math]::Min(120,$base64.Length-$i))
        $source+='            "'+$chunk+'"'+$(if($i+120 -lt $base64.Length) {' +'} else {');'})
    }
    $source+=@('    }','}')
    [System.IO.File]::WriteAllLines($Output,$source)
    "Converted $name, $CropWidth by $CropHeight tiles, $($tileCounts.Count) tile materials, $($wallCounts.Count) wall materials, $chestCount chests and $signCount signs. Verified source footer and SHA256 $hash."
} finally { $reader.Dispose() }
