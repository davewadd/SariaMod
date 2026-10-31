$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskSource = [System.IO.File]::ReadAllText((Join-Path $taskRoot 'Items/Strange/Saria.AI.cs')).Replace("`r`n", "`n")
$taskStart = $taskSource.IndexOf('                ///Sleep Ai')
$taskEnd = $taskSource.IndexOf('                if (Sleep && MoveTimer >= 8000', $taskStart)
$taskBedStart = $taskSource.IndexOf('                if (player.sleeping.isSleeping && Eating <= 0', $taskEnd)
$taskBedEnd = $taskSource.IndexOf('                ///eatingAI', $taskBedStart)
if ($taskStart -lt 0 -or $taskEnd -lt 0 -or $taskBedStart -lt 0 -or $taskBedEnd -lt 0) { throw 'Sleep fixture boundaries missing.' }
$taskFixture = @'
using System;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Items.Strange;
using SariaMod.Items;
internal static partial class SariaLinkCableRuntimeTests
{
    private static void AdvanceUnderwaterSleepFixture(Saria saria, bool holdingHealBall, bool talking = false)
    {
        Projectile Projectile = saria.Projectile;
        Player player = Main.player[Projectile.owner];
        bool Sleep = saria.Sleep, IsPlayerAsleep = Get<bool>(saria, "IsPlayerAsleep");
        int MoveTimer = Get<int>(saria, "MoveTimer"), SleepHeal = Get<int>(saria, "SleepHeal");
        int Eating = saria.Eating, ChannelState = saria.ChannelState, Mood = saria.Mood;
        bool HoldingHealBall = holdingHealBall, SariaTalking = talking, foundTarget = false;
        bool _linkCableManual = Get<bool>(saria, "_linkCableManual");
        bool _linkCableWakeRequested = Get<bool>(saria, "_linkCableWakeRequested");
        bool CanFallAsleepInCurrentLiquid() => (bool)Call(saria, "CanFallAsleepInCurrentLiquid");
'@
$taskFixture += "`n" + $taskSource.Substring($taskStart, $taskEnd - $taskStart)
$taskFixture += "`n" + $taskSource.Substring($taskBedStart, $taskBedEnd - $taskBedStart)
$taskFixture += @'
        saria.Sleep = Sleep;
        Set(saria, "MoveTimer", MoveTimer);
        Set(saria, "SleepHeal", SleepHeal);
        Set(saria, "IsPlayerAsleep", IsPlayerAsleep);
    }
}
'@
[System.IO.File]::WriteAllText((Join-Path $taskRoot 'Performance/Temporary/Reports/SariaUnderwaterSleepFixture.cs'), $taskFixture)
