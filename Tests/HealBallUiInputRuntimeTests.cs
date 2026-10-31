using System;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckHealBallUiInput()
    {
        var kill = typeof(Projectile).GetMethod("Kill", All);
        Action<Projectile> retire = projectile => projectile.active = false;
        HookEndpointManager.Add(kill, retire);
        var blockers = new (string Name, Action<FairyPlayer, bool> Set)[]
        {
            ("interactive UI/minimap", (p, v) => p.Player.mouseInterface = v),
            ("fullscreen map", (p, v) => GameMain.mapFullscreen = v),
            ("native mouse capture", (p, v) => GameMain.blockMouse = v),
            ("native input capture", (p, v) => GameMain.blockInput = v),
            ("options", (p, v) => GameMain.ingameOptionsWindow = v),
            ("modal UI", (p, v) => GameMain.inFancyUI = v),
            ("chat", (p, v) => GameMain.drawingPlayerChat = v),
            ("sign editor", (p, v) => GameMain.editSign = v),
            ("chest editor", (p, v) => GameMain.editChest = v)
        };
        bool Blocked(FairyPlayer player) => (bool)typeof(FairyPlayer)
            .GetProperty("HealBallMouseInputBlocked", All).GetValue(player);
        void Buttons(int button, bool down)
        {
            GameMain.mouseLeft = button == 0 && down;
            GameMain.mouseRight = button == 1 && down;
            GameMain.mouseMiddle = button == 2 && down;
        }
        try
        {
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
            foreach (Projectile projectile in GameMain.projectile) projectile.active = false;
            GameMain.projectile[0] = NewSaria().Projectile;
            foreach (bool linked in new[] { false, true })
            foreach (var blocker in blockers)
            foreach (int button in new[] { 0, 1, 2 })
            {
                FairyPlayer owner = NewOwner();
                foreach (var reset in blockers) reset.Set(owner, false);
                owner.LinkCable = linked;
                owner.Player.channel = owner.Player.controlUseItem = owner.Player.controlUseTile = true;
                owner.HealBallRightHoldTimer = 9;
                owner.HealBallRightHoldActive = owner.HealBallRightClick = true;
                Set(owner, "healBallPrevRightDown", true);
                Buttons(button, true);
                blocker.Set(owner, true);
                Call(owner, "CaptureHealBallUiInput");
                Call(owner, "CaptureLinkCableControls");
                Check(Blocked(owner) && owner.LinkCable == linked,
                    $"{blocker.Name} captures mouse button {button}, linked={linked}, without toggling cable");
                Check(!(bool)typeof(FairyPlayer).GetProperty("SariaLeftControlDown", All).GetValue(owner)
                    && !(bool)typeof(FairyPlayer).GetProperty("SariaRightControlDown", All).GetValue(owner),
                    "UI input cannot channel or aim behind the interface");
                Check(owner.HealBallRightHoldTimer == 0 && !owner.HealBallRightHoldActive
                    && !owner.HealBallRightClick && !Get<bool>(owner, "healBallPrevRightDown"),
                    "UI cancels the right-click gesture instead of manufacturing a release click");
                Check(!owner.Player.controlUseItem && !owner.Player.controlUseTile && !owner.Player.channel,
                    "only the Heal Ball's world use controls are suppressed");
                var healBall = ModContent.GetInstance<HealBall>();
                healBall.RightClickTimer = 9;
                healBall.HoldItem(owner.Player);
                Check(healBall.RightClickTimer == 0 && !healBall.RightClickShort && !healBall.RightCharging
                    && !healBall.CanUseItem(owner.Player) && !healBall.AltFunctionUse(owner.Player),
                    "item entry points reject UI clicks and clear pending native aiming");
                Check(!healBall.Shoot(owner.Player, null, Vector2.Zero, Vector2.Zero, 0, 0, 0),
                    "UI clicks cannot spawn a ball or transform projectile");
                blocker.Set(owner, false);
                Call(owner, "CaptureHealBallUiInput");
                Call(owner, "CaptureLinkCableControls");
                Check(Blocked(owner) && owner.LinkCable == linked,
                    "dragging outside UI while still held cannot start a new action");
                Buttons(button, false);
                Call(owner, "CaptureHealBallUiInput");
                Check(Blocked(owner) && Blocked(owner), "release is consumed throughout the update");
                // A genuinely new press is allowed in the following control update.
                Buttons(0, true);
                owner.Player.channel = true;
                Call(owner, "CaptureHealBallUiInput");
                Call(owner, "CaptureLinkCableControls");
                Check(!Blocked(owner) && (bool)typeof(FairyPlayer).GetProperty("SariaLeftControlDown", All).GetValue(owner),
                    "a fresh world click restores normal controls without an extra cooldown");
            }

            FairyPlayer local = NewOwner();
            foreach (var reset in blockers) reset.Set(local, false);
            Buttons(0, false);
            // UI may capture the pointer after SetControls, during drawing.
            Call(local, "CaptureHealBallUiInput");
            GameMain.mouseLeft = true;
            local.Player.mouseInterface = true;
            Check(Blocked(local), "late UI capture latches immediately");
            local.Player.mouseInterface = false;
            GameMain.mouseLeft = false;
            Call(local, "CaptureHealBallUiInput");
            Check(Blocked(local), "late capture survives into its release update");

            Saria saria = NewSaria();
            GameMain.projectile[0] = saria.Projectile;
            saria.ChannelTime = 80;
            saria.ChannelState = 45;
            saria.IsCharging = 1;
            saria.Projectile.frame = 9;
            saria.Projectile.frameCounter = 17;
            Vector2 position = saria.Projectile.position;
            Call(saria, "CancelHealBallUseForUI");
            Check(saria.ChannelTime == 0 && saria.ChannelState == 0 && saria.IsCharging == 0
                && saria.ChannelAttack == 0 && saria.ChangeForm == 0 && saria.Projectile.ai[0] == 0,
                "UI cancellation never fires the charge or opens the form menu");
            Check(saria.Projectile.frame == 9 && saria.Projectile.frameCounter == 17
                && saria.Projectile.position == position && saria.Projectile.netUpdate,
                "charge cancellation syncs state without changing movement or animation frames");
            GameMain.myPlayer = 1;
            GameMain.mapFullscreen = true;
            local.Player.channel = true;
            Check(!Blocked(local) && (bool)typeof(FairyPlayer).GetProperty("SariaLeftControlDown", All).GetValue(local),
                "an observer's UI cannot block another player's replicated input");
            saria.ChannelTime = 80;
            Call(saria, "CancelHealBallUseForUI");
            Check(saria.ChannelTime == 80, "observers cannot cancel another owner's charge");
            Console.WriteLine("PASS: Heal Ball UI capture, nine UI states, all three buttons, normal/Link Cable, drag/release latch, fresh click, charge cancellation and observer isolation.");
        }
        finally
        {
            HookEndpointManager.Remove(kill, retire);
            GameMain.myPlayer = 0;
            GameMain.netMode = NetmodeID.SinglePlayer;
            Buttons(0, false);
            foreach (var reset in blockers) reset.Set(NewOwner(), false);
        }
    }
}
