using System;
using SariaMod.Diagnostics;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const uint WalkingStartupVisualFlag = 1u << 29;
        private const float WalkingStartupSpeedTolerance = 0.0001f;
        private bool walkingStartupVisual;
        private float walkingStartupPeakSpeed;

        private void UpdateWalkingStartupVisual(float previousVelocityX, float goalDirectionX)
        {
            float speed = Math.Abs(Projectile.velocity.X);
            float previousSpeed = Math.Abs(previousVelocityX);
            bool available = CanMove > 0 && !Sleep && !IsPlayerAsleep && Eating <= 0
                && !Sneezing && ChannelState <= 0 && !IsTransforming
                && (Projectile.ai[0] == 0f || Projectile.ai[0] == 3f || Projectile.ai[0] == 4f);
            bool intended = _linkCableManual
                ? _linkCableLastInput.X * Projectile.velocity.X > 0f
                : Math.Abs(goalDirectionX) > 1f && goalDirectionX * Projectile.velocity.X > 0f;
            bool show = available && intended
                && Projectile.frame >= 0 && Projectile.frame <= SariaIdleAnimator.IdleFrameMax
                && Projectile.velocity.Y > -1f && Projectile.velocity.Y < 1f
                && speed < 4f && Projectile.velocity.X * Projectile.spriteDirection > 0f
                && Projectile.position.X + Projectile.velocity.X != Projectile.position.X
                && (walkingStartupVisual
                    ? speed >= Math.Max(previousSpeed, walkingStartupPeakSpeed) - WalkingStartupSpeedTolerance
                    : speed > previousSpeed + WalkingStartupSpeedTolerance);

            // The existing frame snapshot precedes animation advancement. Keep
            // the pose for that last idle snapshot while normal walking takes over.
            if (walkingStartupVisual && available && Projectile.frame == 36
                && frameToSync <= SariaIdleAnimator.IdleFrameMax)
                show = true;

            // Keep one continuous start through tiny plateaus. Compare with the
            // peak as well so repeated small decreases still become braking.
            float previousPeakSpeed = walkingStartupPeakSpeed;
            walkingStartupPeakSpeed = show
                ? Math.Max(walkingStartupVisual ? walkingStartupPeakSpeed : 0f, speed) : 0f;
            if (show == walkingStartupVisual) return;
            SariaWalkStartupDiagnostics.RecordTransition(
                Projectile, show, previousVelocityX, previousPeakSpeed, goalDirectionX,
                _linkCableManual, intended, available, frameToSync);
            walkingStartupVisual = show;
            Projectile.netUpdate = true;
            // Ending while she stops: hold the pose like a walk stop (Saria.WalkStopAnimation.cs).
            if (!show && available)
                StartWalkStopHoldAfterStartup();
        }

        private WalkingStartupDrawScope BeginWalkingStartupDraw() =>
            new WalkingStartupDrawScope(Projectile, walkingStartupVisual
                && Projectile.frame >= 0 && Projectile.frame <= SariaIdleAnimator.IdleFrameMax);

        private readonly struct WalkingStartupDrawScope : IDisposable
        {
            private readonly Projectile projectile;
            private readonly int originalFrame;

            public WalkingStartupDrawScope(Projectile projectile, bool active)
            {
                this.projectile = active ? projectile : null;
                originalFrame = projectile.frame;
                if (active) projectile.frame = 36;
            }

            public void Dispose()
            {
                if (projectile != null) projectile.frame = originalFrame;
            }
        }
    }
}
