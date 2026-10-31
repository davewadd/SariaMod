using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items;
using SariaMod.Items.Strange;
using SariaMod.Items.zTalking;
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
        int menuCloseSounds = 0;
        VisualSound silent = (in SoundStyle style, Vector2? position) =>
        {
            if (style.SoundPath == "SariaMod/Sounds/ZtargetCancel") menuCloseSounds++;
            return default;
        };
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

                var overlay = new FormChangeOverlay();
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(overlay,
                    new Projectile { owner = 0, active = true, type = 610, whoAmI = 20 });
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(overlay.Projectile, overlay);
                Register(overlay);
                GameMain.projectile[20] = overlay.Projectile;
                GameMain.mouseLeft = false;
                overlay.AI();
                Call(saria, "UpdateSummonCapacity", owner.Player, true);
                Check(overlay.Projectile.active && saria.ChangeForm == 1,
                    "shared menu survives overlay AI and the following capacity update");

                Vector2 anchor = linked ? saria.Projectile.Center : owner.Player.Center;
                Vector2[] offsets = { new(0, -175), new(-130, -125), new(-175, 0), new(-130, 125),
                    new(0, 175), new(130, 125), new(175, 0), new(130, -125) };
                for (int form = 0; form < offsets.Length; form++)
                {
                    saria.ChangeForm = 1;
                    saria.PendingTransform = -1;
                    saria.TransformTimer = 0;
                    saria.SelectSound = false;
                    overlay.Projectile.active = true;
                    GameMain.screenPosition = anchor + offsets[form] - new Vector2(10, -5);
                    GameMain.mouseX = GameMain.mouseY = 0;
                    GameMain.mouseLeft = true;
                    overlay.AI();
                    Check(capacity < 3
                        ? saria.PendingTransform == -1 && saria.TransformTimer == 0
                        : saria.PendingTransform == form && saria.TransformTimer == Saria.TransformDuration,
                        $"form {form} selection obeys available summon capacity");
                    Check(Get<bool>(saria, "FormOverlayHealBallUseConsumed"), "menu click is consumed and cannot become a charged attack");
                }

                saria.ChangeForm = 1;
                saria.PendingTransform = -1;
                saria.TransformTimer = 0;
                saria.SelectSound = true; // Existing head hover handled by Saria.Draw.
                overlay.Projectile.active = true;
                GameMain.screenPosition = saria.Projectile.Center;
                overlay.AI();
                Call(saria, "UpdateSummonCapacity", owner.Player, true);
                Check(overlay.Projectile.active && saria.ChangeForm == 1,
                    "clicking Saria leaves the shared menu available to the existing dialogue handler");
                saria.ChangeForm = 0;
                saria.SariaTalking = true;
                var dialogueField = typeof(SariaUISystem).GetField("DialogueUI", All);
                object previousDialogue = dialogueField.GetValue(null);
                var dialogue = (DialogueUIState)RuntimeHelpers.GetUninitializedObject(typeof(DialogueUIState));
                Set(dialogue, "_isActive", true);
                dialogueField.SetValue(null, dialogue);
                try
                {
                    Check(Get<bool>(owner, "HealBallMouseInputBlocked"), "actual Saria dialogue blocks Heal Ball input");
                    saria.ChangeForm = 1;
                    overlay.Projectile.active = true;
                    GameMain.screenPosition = anchor + offsets[0] - new Vector2(10, -5);
                    overlay.AI();
                    Check(overlay.Projectile.active && saria.ChangeForm == 1
                        && saria.PendingTransform == -1 && saria.TransformTimer == 0,
                        "UI still suppresses form selection while the menu is open");
                    saria.ChangeForm = 0;
                    foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient })
                    {
                        GameMain.netMode = mode;
                        GameMain.myPlayer = 0;
                        overlay.Projectile.active = true;
                        int soundsBeforeClose = menuCloseSounds;
                        overlay.AI();
                        Check(!overlay.Projectile.active && saria.ChangeForm == 0 && saria.SariaTalking
                            && saria.PendingTransform == -1 && saria.TransformTimer == 0,
                            "opening dialogue retires the closed form menu while input is blocked, without selecting a form");
                        Check(menuCloseSounds == soundsBeforeClose + 1,
                            "dialogue closure plays the existing menu-close sound exactly once on the owner");
                    }
                    saria.SariaTalking = false;
                    overlay.Projectile.active = true;
                    int soundsBeforeOtherClose = menuCloseSounds;
                    overlay.AI();
                    Check(!overlay.Projectile.active && menuCloseSounds == soundsBeforeOtherClose,
                        "non-dialogue menu cleanup does not add a second sound after form selection");
                    saria.SariaTalking = true;
                    foreach (int mode in new[] { NetmodeID.MultiplayerClient, NetmodeID.Server })
                    {
                        GameMain.netMode = mode;
                        GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 1;
                        overlay.Projectile.active = true;
                        int soundsBeforeRemote = menuCloseSounds;
                        overlay.AI();
                        Check(overlay.Projectile.active, "server and observers still wait for the owner's normal menu kill packet");
                        Check(menuCloseSounds == soundsBeforeRemote, "server and observers do not play the owner's UI sound");
                    }
                }
                finally
                {
                    dialogueField.SetValue(null, previousDialogue);
                    GameMain.netMode = NetmodeID.SinglePlayer;
                    GameMain.myPlayer = 0;
                    overlay.Projectile.active = false;
                    GameMain.mouseLeft = false;
                    Set(owner, "healBallUiPressConsumed", false);
                }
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
        Console.WriteLine("PASS: weak short-click dialogue menu, all eight form restrictions, menu lifetime, conversation preservation and charged release.");
    }
}
