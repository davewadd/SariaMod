$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskText = [System.IO.File]::ReadAllText((Join-Path $taskRoot 'Items/Strange/Saria.AI.cs')).Replace("`r`n", "`n")
$taskStart = $taskText.IndexOf('                    int frameSpeed = 30;')
$taskEnd = $taskText.IndexOf("`n                        }`n                        Projectile.SariaAttacks", $taskStart)
if ($taskStart -lt 0 -or $taskEnd -lt 0) { throw 'Jump animation fixture boundaries missing.' }
$taskBody = $taskText.Substring($taskStart, $taskEnd - $taskStart)
# Preserve the actual animation branches. Healthy fixtures must never enter this unrelated heal effect.
$taskBody = $taskBody.Replace('SetMoodFor(MoodState.Sad, 420, priority: 1);', 'AssertNoPassiveHeal();')
$taskFixture = @'
using System;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Items.Strange;
using SariaMod.Items;
using SariaMod.Items.Emerald;
using SariaMod.Buffs;
using SariaMod.Netcode.SariaSoundSync;
internal static partial class SariaLinkCableRuntimeTests
{
    private static void AdvanceJumpPeakAnimationFixture(Saria saria)
    {
        Projectile Projectile = saria.Projectile;
        Player player = Main.player[Projectile.owner];
        var IdleAnimator = saria.IdleAnimator;
        bool Sleep = saria.Sleep, IsPlayerAsleep = Get<bool>(saria, "IsPlayerAsleep");
        bool Sneezing = Get<bool>(saria, "Sneezing"), BloodSneeze = Get<bool>(saria, "BloodSneeze");
        int MoveTimer = Get<int>(saria, "MoveTimer"), Eating = saria.Eating;
        int ChannelState = saria.ChannelState, IsCharging = saria.IsCharging;
        bool NotActive = true, SariaZoneSnow = false;
        bool IsTestSaria = Get<bool>(saria, "IsTestSaria");
        uint psychicAnimationFrameStep = 0;
        void ApplySubmergedWalkingFrame(int frame) => Call(saria, "ApplySubmergedWalkingFrame", frame);
        void PlaySyncedSariaSound(SariaSoundId sound) { }
        void AdvanceMovementHoverSound(bool moving) => Call(saria, "AdvanceMovementHoverSound", moving);
        void AssertNoPassiveHeal() => throw new InvalidOperationException("Unexpected passive heal in jump fixture.");
'@
$taskFixture += "`n" + $taskBody + "`n                        }`n                    }`n    }`n}`n"
[System.IO.File]::WriteAllText((Join-Path $taskRoot 'Performance/Temporary/Reports/SariaJumpPeakAnimationFixture.cs'), $taskFixture)
