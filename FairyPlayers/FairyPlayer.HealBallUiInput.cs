using SariaMod.Items.Strange;
using SariaMod.Items.zTalking;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;

namespace SariaMod
{
    public partial class FairyPlayer
    {
        private bool healBallUiPressConsumed;
        private bool healBallUiBlockedThisUpdate;

        internal bool HealBallMouseInputBlocked
        {
            get
            {
                if (Main.myPlayer != Player.whoAmI)
                    return false;

                bool uiOwnsMouse = Player.mouseInterface || Main.mapFullscreen
                    || Main.blockMouse || Main.blockInput || Main.ingameOptionsWindow
                    || Main.inFancyUI || Main.InGameUI?.CurrentState != null
                    || Main.drawingPlayerChat || Main.editSign || Main.editChest
                    || PlayerInput.WritingText || SariaUISystem.IsDialogueActive
                    || SariaUISystem.BlocksMeterBarMouse || UI.SariaSentryUISystem.BlocksMouse
                    || Performance.TrainingDimensionOverlay.BlocksMouse;
                if (uiOwnsMouse && (Main.mouseLeft || Main.mouseRight || Main.mouseMiddle))
                    healBallUiPressConsumed = true;

                return uiOwnsMouse || healBallUiPressConsumed || healBallUiBlockedThisUpdate;
            }
        }

        private void CaptureHealBallUiInput()
        {
            healBallUiBlockedThisUpdate = false;
            if (Main.myPlayer != Player.whoAmI)
                return;

            healBallUiBlockedThisUpdate = HealBallMouseInputBlocked;
            // Retain the block through the release update, including projectile AI.
            // The following fresh press may belong to gameplay again.
            if (!Main.mouseLeft && !Main.mouseRight && !Main.mouseMiddle)
                healBallUiPressConsumed = false;

            if (!healBallUiBlockedThisUpdate)
                return;

            HealBallRightHoldTimer = 0;
            HealBallRightHoldActive = false;
            HealBallRightClick = false;
            healBallPrevRightDown = false;
            if (Player.HeldItem.type == ModContent.ItemType<HealBall>())
            {
                Player.controlUseItem = false;
                Player.controlUseTile = false;
                Player.channel = false;
                if (Player.HeldItem.ModItem is HealBall healBall)
                    healBall.ResetRightClickState();
            }
        }
    }
}
