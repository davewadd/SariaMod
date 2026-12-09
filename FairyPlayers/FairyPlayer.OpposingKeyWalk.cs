using System;
using Terraria;
using Terraria.GameInput;

namespace SariaMod
{
    public partial class FairyPlayer
    {
        /// <summary>
        /// Saria switches from her walking to her running animation at a sideways
        /// speed of 4. Opposing-key walking stays right at the edge below that.
        /// </summary>
        internal const float OpposingKeyWalkSpeed = 3.99f;

        // -1 = left was pressed first, 1 = right was pressed first, 0 = neither held.
        private int opposingKeyFirstDirection;
        private bool opposingKeyWalking;
        private uint opposingKeyWalkingTick;

        /// <summary>True this update while both directions are held and the first one is kept.</summary>
        internal bool OpposingKeyWalking =>
            opposingKeyWalking && unchecked((uint)Main.GameUpdateCount - opposingKeyWalkingTick) <= 1;

        /// <summary>
        /// Holding one direction and then also holding the opposite direction keeps
        /// moving in the first direction at walking speed. Runs before the Link Cable
        /// capture so Saria receives the same kept direction.
        /// </summary>
        private void ApplyOpposingKeyWalk()
        {
            opposingKeyWalking = false;
            opposingKeyWalkingTick = (uint)Main.GameUpdateCount;

            if (Player.controlLeft != Player.controlRight)
            {
                opposingKeyFirstDirection = Player.controlLeft ? -1 : 1;
                return;
            }

            // Vanilla clears both controlLeft and controlRight before SetControls when
            // both are held, so read the held keys from the same input vanilla copied.
            TriggersSet keys = PlayerInput.Triggers.Current;
            bool inputCopied = Main.hasFocus && !Main.drawingPlayerChat && !Main.editSign
                && !Main.editChest && !Main.blockInput && !Main.mapFullscreen;
            bool keyboardBlocked = UI.SariaSentryUISystem.BlocksKeyboard
                || Performance.TrainingDimensionOverlay.BlocksKeyboard;

            if (!inputCopied || keyboardBlocked || !keys.Left || !keys.Right)
            {
                opposingKeyFirstDirection = 0;
                return;
            }

            // Both pressed on the same tick: keep the way the player is facing.
            if (opposingKeyFirstDirection == 0)
                opposingKeyFirstDirection = Player.direction < 0 ? -1 : 1;

            Player.controlLeft = opposingKeyFirstDirection < 0;
            Player.controlRight = opposingKeyFirstDirection > 0;
            opposingKeyWalking = true;
        }

        public override void PostUpdateRunSpeeds()
        {
            if (!OpposingKeyWalking)
                return;
            Player.maxRunSpeed = Math.Min(Player.maxRunSpeed, OpposingKeyWalkSpeed);
            Player.accRunSpeed = Math.Min(Player.accRunSpeed, OpposingKeyWalkSpeed);
        }

        public override void PreUpdateMovement()
        {
            // The slower accessory acceleration step can pass the cap by a fraction.
            if (OpposingKeyWalking)
                Player.velocity.X = Math.Clamp(Player.velocity.X, -OpposingKeyWalkSpeed, OpposingKeyWalkSpeed);
        }
    }
}
