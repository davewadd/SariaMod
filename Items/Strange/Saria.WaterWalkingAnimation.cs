using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private static float SwimmingShoulderOffsetY => _detectorConfigs[0].AnchorOffset.Y - 46f;
        // Runs only when the existing walking branch advances a frame.
        private void ApplySubmergedWalkingFrame(int previousFrame)
        {
            if (!Projectile.wet || Sleep || IsPlayerAsleep || Eating > 0 || Sneezing
                || ChannelState > 0 || IsTransforming || Projectile.velocity.Y < -1f)
                return;

            bool grounded = _linkCableManual
                ? SariaLinkCableMotion.IsGrounded(Projectile.position, Projectile.width,
                    _linkCableLastInput.Y > 0f, Projectile.spriteDirection, Projectile.velocity.X)
                : _dbgGroundTouching || Collision.SolidCollision(
                    new Vector2(Projectile.position.X, Projectile.position.Y + Projectile.height),
                    Projectile.width, 3, true);
            if (grounded || !IsSubmergedToShoulders())
                return;

            Projectile.frame = previousFrame >= 36 && previousFrame < 43
                ? (previousFrame < 40 || previousFrame == 42 ? 40 : previousFrame + 1)
                : 36;
            Projectile.frameCounter = 0;
        }

        internal bool IsSubmergedToShoulders()
        {
            // Shoulders sit just under three tiles above the actual foot anchor,
            // independent of the sprite's head padding or the current pose.
            float shoulderY = Projectile.position.Y + SwimmingShoulderOffsetY;
            return WaterBallLiquidSystem.TryGetLiquidAtPoint(new Vector2(Projectile.Center.X, shoulderY), out _);
        }
    }
}
