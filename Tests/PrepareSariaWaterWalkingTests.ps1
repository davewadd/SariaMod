$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskCurrent = [System.IO.File]::ReadAllText((Join-Path $taskRoot 'Items/Strange/Saria.AI.cs')).Replace("`r`n", "`n")
$taskOriginal = $taskCurrent.Replace("                                int previousWalkingFrame = Projectile.frame;`n", '').Replace("                                ApplySubmergedWalkingFrame(previousWalkingFrame);`n", '')
[System.IO.Directory]::CreateDirectory((Join-Path $taskRoot 'Performance/Temporary/Reports')) | Out-Null
# Compile the actual old and new clock/movement branches in the test harness.
# Idle/action code is verified unchanged above, rather than replaced in gameplay.
$taskFixture = "using System;`nusing Terraria;`nusing Terraria.ModLoader;`nusing SariaMod.Items.Strange;`nusing SariaMod.Netcode.SariaSoundSync;`ninternal static partial class SariaLinkCableRuntimeTests`n{`n"
foreach ($taskVariant in @(@('Original', $taskOriginal), @('Water', $taskCurrent))) {
    $taskText = $taskVariant[1]
    $taskClock = $taskText.IndexOf('                    int frameSpeed = 30;')
    $taskIdle = $taskText.IndexOf('                            if ((Projectile.velocity.Y) > -1f', $taskClock)
    $taskWalk = $taskText.IndexOf('                            if ((Projectile.velocity.Y) < 4f && Math.Abs(Projectile.velocity.X) > 0.25f', $taskIdle)
    $taskEnd = $taskText.IndexOf("`n                        }`n                        Projectile.SariaAttacks", $taskWalk)
    if ($taskClock -lt 0 -or $taskIdle -lt 0 -or $taskWalk -lt 0 -or $taskEnd -lt 0) { throw 'Animation fixture boundaries missing.' }
    $taskFixture += "    private static void Advance$($taskVariant[0])WalkingFixture(Saria saria)`n    {`n        Projectile Projectile = saria.Projectile;`n        uint psychicAnimationFrameStep = 0;`n        if (Projectile.owner != Main.myPlayer) return;`n        void ApplySubmergedWalkingFrame(int frame) => Call(saria, `"ApplySubmergedWalkingFrame`", frame);`n        void PlaySyncedSariaSound(SariaSoundId sound) => Call(saria, `"PlaySyncedSariaSound`", sound, false);`n        void AdvanceMovementHoverSound(bool moving) => Call(saria, `"AdvanceMovementHoverSound`", moving);`n        bool AdvanceEatingFrame() => (bool)Call(saria, `"AdvanceEatingFrame`");`n        void UpdateWalkStopHold() => Call(saria, `"UpdateWalkStopHold`");`n"
    $taskFixture += $taskText.Substring($taskClock, $taskIdle - $taskClock)
    $taskFixture += $taskText.Substring($taskWalk, $taskEnd - $taskWalk)
    $taskFixture += "`n                        }`n                    }`n    }`n"
}
$taskFixture += "}`n"
[System.IO.File]::WriteAllText((Join-Path $taskRoot 'Performance/Temporary/Reports/SariaWaterWalkingAnimationFixture.cs'), $taskFixture)
