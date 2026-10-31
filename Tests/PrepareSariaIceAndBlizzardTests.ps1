$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskText = [System.IO.File]::ReadAllText((Join-Path $taskRoot 'FairyPlayers/FairyPlayerMiscEffects.cs')).Replace("`r`n", "`n")
$taskStart = $taskText.IndexOf('                if (player.ZoneSnow && Main.raining')
$taskEnd = $taskText.IndexOf("`n                {", $taskStart)
if ($taskStart -lt 0 -or $taskEnd -lt 0) { throw 'Blizzard condition missing.' }
$taskCondition = $taskText.Substring($taskStart, $taskEnd - $taskStart).Trim().Substring(4)
$taskCondition = $taskCondition.Substring(0, $taskCondition.Length - 1)
$taskFixture = @'
using Terraria;
using Terraria.ModLoader;
using SariaMod.Buffs;
internal static partial class SariaLinkCableRuntimeTests
{
    private static bool HasNativeBlizzardExposure(Player player, bool immunityToCold, bool Warm) =>
'@
$taskFixture += "`n" + $taskCondition + ";`n}`n"
[System.IO.File]::WriteAllText((Join-Path $taskRoot 'Performance/Temporary/Reports/SariaBlizzardConditionFixture.cs'), $taskFixture)
