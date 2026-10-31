using Microsoft.Xna.Framework;
using SariaMod.Items.zTalking;
using Terraria;
using Terraria.ID;

namespace SariaMod
{
    public partial class FairyPlayer
    {
        private uint linkCableMovementInputTick;
        private bool linkCableMovementInputActive;
        private Vector2 linkCableMovementInput;
        private bool linkCableJumpHeld;
        private bool linkCableUpHeld;
        private bool linkCableJumpPressed;
        private bool linkCableRawJumpWasHeld;

        internal bool LinkCableJumpHeld => LinkCableMovementInputAge <= 1 && linkCableJumpHeld;
        internal bool LinkCableJumpPressed => LinkCableMovementInputAge <= 1 && linkCableJumpPressed;
        internal bool LinkCableUpHeld => LinkCableMovementInputAge <= 1 && linkCableUpHeld;
        // Main.DoUpdateInWorld increments its uint counter after updating players
        // and before updating projectiles. Keep this capture through Saria's AI
        // phase, then expire it if the next player update never captures controls.
        internal uint LinkCableMovementInputAge =>
            unchecked((uint)Main.GameUpdateCount - linkCableMovementInputTick);

        internal bool LinkCableMovementInputActive =>
            LinkCableMovementInputAge <= 1 && linkCableMovementInputActive;

        internal Vector2 LinkCableMovementInput =>
            LinkCableMovementInputAge <= 1
                ? linkCableMovementInput : Vector2.Zero;

        private void CaptureLinkCableMovementControls()
        {
            bool rawJumpHeld = Player.controlJump;
            bool jumpPressed = rawJumpHeld && !linkCableRawJumpWasHeld;
            linkCableRawJumpWasHeld = rawJumpHeld;
            linkCableMovementInputTick = (uint)Main.GameUpdateCount;
            linkCableMovementInputActive = false;
            linkCableMovementInput = Vector2.Zero;
            linkCableJumpHeld = false;
            linkCableUpHeld = false;
            linkCableJumpPressed = false;
            if (Main.netMode == NetmodeID.Server || Main.myPlayer != Player.whoAmI
                || !Player.active || Player.dead || !LinkCableControlActive)
                return;

            // These are Terraria's mapped controls, including rebound keys and
            // gamepad input. SetControls precedes the native PlayerControls
            // packet, so the player continues syncing normally with these off.
            if (!Main.blockInput && !Main.drawingPlayerChat && !Main.editSign
                && !Main.editChest && !SariaUISystem.IsDialogueActive && !UI.SariaSentryUISystem.BlocksKeyboard
                && !Performance.TrainingDimensionOverlay.BlocksKeyboard)
            {
                linkCableMovementInputActive = Player.controlLeft || Player.controlRight
                    || Player.controlUp || Player.controlDown || Player.controlJump;
                linkCableJumpHeld = Player.controlJump;
                linkCableJumpPressed = jumpPressed;
                linkCableUpHeld = Player.controlUp;
                linkCableMovementInput = new Vector2(
                    (Player.controlRight ? 1 : 0) - (Player.controlLeft ? 1 : 0),
                    (Player.controlDown ? 1 : 0) - (Player.controlUp ? 1 : 0));
            }

            Player.controlLeft = false;
            Player.controlRight = false;
            Player.controlUp = false;
            Player.controlDown = false;
            Player.controlJump = false;
        }
    }
}
