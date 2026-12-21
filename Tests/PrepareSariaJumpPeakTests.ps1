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
        bool AdvanceEatingFrame() => (bool)Call(saria, "AdvanceEatingFrame");
        void UpdateWalkStopHold() => Call(saria, "UpdateWalkStopHold");
        bool StartOrKeepWalkStopHold() => (bool)Call(saria, "StartOrKeepWalkStopHold");
        void AssertNoPassiveHeal() => throw new InvalidOperationException("Unexpected passive heal in jump fixture.");
'@
$taskFixture += "`n" + $taskBody + "`n                        }`n                    }`n    }`n"
# The owner's sync change check (the block just before the frame clock), run against the real fields.
$syncStart = $taskText.IndexOf('                    bool newLegsIsCasual')
$syncEnd = $taskText.IndexOf('                    int frameSpeed = 30;', $syncStart)
if ($syncStart -lt 0 -or $syncEnd -lt 0) { throw 'Sync change check fixture boundaries missing.' }
$taskFixture += @'
    private static void RunOwnerSyncChangeCheckFixture(Saria saria)
    {
        Projectile Projectile = saria.Projectile;
        var IdleAnimator = saria.IdleAnimator;
        ref int frameToSync = ref saria.frameToSync;
        ref int syncedFrameCounter = ref saria.syncedFrameCounter;
        ref int directionToSync = ref saria.directionToSync;
        ref bool LegsIsCasual = ref saria.LegsIsCasual;
        ref bool LegsGoingToCasual = ref saria.LegsGoingToCasual;
        ref bool LegsIsProper = ref saria.LegsIsProper;
        ref bool LegsGoingToProper = ref saria.LegsGoingToProper;
        ref bool ArmsIsDown = ref saria.ArmsIsDown;
        ref bool ArmsGoingUp = ref saria.ArmsGoingUp;
        ref bool ArmsIsUp = ref saria.ArmsIsUp;
        ref bool ArmsGoingDown = ref saria.ArmsGoingDown;
        ref bool EyesLooking = ref saria.EyesLooking;
        ref bool EyesBlinking = ref saria.EyesBlinking;
        ref bool EyesOpening = ref saria.EyesOpening;
        ref int DisplayedMoodSync = ref saria.DisplayedMoodSync;
        ref int EatingFrame = ref saria.EatingFrame;
        int eatingFrameToSync = Get<int>(saria, "eatingFrameToSync");
'@
$taskFixture += "`n" + $taskText.Substring($syncStart, $syncEnd - $syncStart)
$taskFixture += "        Set(saria, `"eatingFrameToSync`", eatingFrameToSync);`n    }`n}`n"
[System.IO.File]::WriteAllText((Join-Path $taskRoot 'Performance/Temporary/Reports/SariaJumpPeakAnimationFixture.cs'), $taskFixture)
