using System;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckWeakenedDialogueMenu()
    {
        var sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        VisualSound silent = (in SoundStyle style, Vector2? position) => default;
        var kill = typeof(Projectile).GetMethod("Kill", All);
        Action<Projectile> retire = p => p.active = false;
        HookEndpointManager.Add(sound, silent);
        HookEndpointManager.Add(kill, retire);
        try
        {
            EnvironmentBuff(new SariaBuff(), 317);
            foreach (bool linked in new[] { false, true })
            foreach (int capacity in new[] { 0, 1, 2, 3 })
            {
                foreach (Projectile p in GameMain.projectile) p.active = false;
                GameMain.netMode = NetmodeID.SinglePlayer;
                GameMain.myPlayer = 0;
                var owner = NewOwner();
                owner.LinkCable = linked;
                owner.Player.maxMinions = capacity;
                owner.Player.buffType[0] = ModContent.BuffType<SariaBuff>();
                owner.Player.buffTime[0] = 600;
                owner.SariaUnlockWater = owner.SariaUnlockFire = owner.SariaUnlockElectric = true;
                owner.SariaUnlockRock = owner.SariaUnlockBug = owner.SariaUnlockGhost = owner.SariaUnlockFairy = true;
                owner.PlayercanCharge = true;
                var saria = NewSaria();
                GameMain.projectile[0] = saria.Projectile;
                Call(saria, "UpdateSummonCapacity", owner.Player, true);
                bool canUse = ModContent.GetInstance<HealBall>().CanUseItem(owner.Player);
                GameMain.mouseLeft = true;
                GameMain.mouseMiddle = GameMain.mouseRight = false;
                GameMain.mouseLeftRelease = true;
                owner.Player.channel = !linked && canUse;
                Call(owner, "CaptureLinkCableControls");
                Check((bool)typeof(FairyPlayer).GetProperty("SariaLeftControlDown", All).GetValue(owner),
                    "left press reaches Saria through native item use or Link Cable controls");
                for (int tick = 0; tick < 5; tick++)
                {
                    Call(saria, "UpdateSummonCapacity", owner.Player, true);
                    Call(saria, "UpdateChannelTime", owner.Player, owner);
                    Call(saria, "UpdateSummonCapacity", owner.Player, true);
                }
                int pressTime = saria.ChannelTime;
                GameMain.mouseLeft = false;
                owner.Player.channel = false;
                Call(owner, "CaptureLinkCableControls");
                Call(saria, "HandleChannelRelease", owner.Player, true);
                Console.WriteLine($"Weak menu probe: link={linked}, capacity={capacity}, itemUsable={canUse}, pressTicks={pressTime}, menu={saria.ChangeForm}");
                Check(linked || canUse, "weakened Heal Ball accepts vanilla left click outside Link Cable");
                Check(pressTime == 5 && saria.ChangeForm == 1,
                    "capacity enforcement preserves the short press and opens the shared dialogue menu");

                GameMain.mouseLeft = false;
                Set(owner, "healBallUiPressConsumed", false);
                saria.ChangeForm = 0;
                saria.SariaTalking = true;
                Call(saria, "UpdateSummonCapacity", owner.Player, true);
                Check(saria.SariaTalking, "capacity enforcement preserves an active conversation");
                saria.SariaTalking = false;
                Set(saria, "FormOverlayHealBallUseConsumed", false);
                saria.ChannelTime = 0;
                for (int tick = 0; tick < 120; tick++)
                {
                    Call(saria, "UpdateSummonCapacity", owner.Player, true);
                    Call(saria, "UpdateChannelTime", owner.Player, owner);
                }
                saria.Projectile.frame = 40;
                saria.ChannelState = capacity >= 3 ? 100 : 0;
                saria.IsCharging = capacity >= 3 ? 1 : 0;
                Call(saria, "UpdateChargingArmVisual");
                Call(saria, "HandleChannelRelease", owner.Player, true);
                Check(Get<bool>(saria, "HasReleasedChargingArm") == (capacity >= 3),
                    "only a committed charged release keeps its arm visual after the channel flags clear");
                if (capacity >= 3)
                {
                    Check(Get<int>(saria, "ChargingArmFrame") == 40, "released charge remembers the flying pose instead of switching to standing");
                    saria.Projectile.ai[0] = 2; saria.Projectile.frame = 43;
                    Check(Get<bool>(saria, "HasReleasedChargingArm"), "attack setup retains the released charge through frame 43");
                    saria.Projectile.frame = 44;
                    Check(!Get<bool>(saria, "HasReleasedChargingArm"), "attack frame 44 takes over without extending charging into the attack");
                }
                Check(saria.ChannelTime == 0 && saria.ChannelState == 0 && saria.IsCharging == 0,
                    "hold release clears input timing and charging state");
                Check(capacity < 3 ? saria.ChannelAttack == 0 && saria.Projectile.ai[0] == 0 : saria.ChannelAttack == 1,
                    "long release only starts a charged attack with sufficient slots");
            }
        }
        finally
        {
            HookEndpointManager.Remove(kill, retire);
            HookEndpointManager.Remove(sound, silent);
            GameMain.mouseLeft = false;
            GameMain.screenPosition = Vector2.Zero;
            foreach (Projectile p in GameMain.projectile) p.active = false;
        }
        Console.WriteLine("PASS: weak short-click dialogue menu, conversation preservation and charged release.");
    }
}
