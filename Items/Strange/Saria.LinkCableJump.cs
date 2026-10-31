using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // Only the owner integrates these controls. Other peers receive the
        // resulting position/velocity through the existing projectile channel.
        private bool _linkCableGravity;
        private bool _linkCableJumpWasHeld;
        private int _linkCableJumpHoldRemaining;
        private float _linkCableJumpSpeed;
        private int _linkCableJumpsUsed;
        private bool _linkCableJumpEffectPending;
        private bool _linkCableJumpFlightEffectPending;

        private void ResetLinkCableJump()
        {
            ResetLinkCableWaterSurface();
            ResetWaterDash();
            _linkCableGravity = false;
            _linkCableJumpWasHeld = false;
            _linkCableJumpHoldRemaining = 0;
            _linkCableJumpsUsed = 0;
            _linkCableJumpEffectPending = false;
            _linkCableJumpFlightEffectPending = false;
        }

        private void UpdateLinkCableVerticalMovement(Player owner, FairyPlayer controls, Vector2 input)
        {
            UpdateControlledVerticalMovement(owner, controls, input, controls.LinkCableJumpHeld,
                controls.LinkCableJumpPressed, controls.LinkCableUpHeld);
        }

        private void UpdateControlledVerticalMovement(Player owner, FairyPlayer controls, Vector2 input,
            bool jumpHeld, bool jumpPressed, bool upHeld)
        {
            var run = controls.GetLinkCableRunStats();
            Rectangle body = GetDetectorBodyRect(Projectile.position, Projectile.width, Projectile.spriteDirection);
            SariaLinkCableMotion.GetJumpPhysics(owner, body,
                out float jumpSpeed, out int jumpHoldTicks, out float gravity, out float downwardSpeed);
            bool startedJump = false;
            if (_linkCableManual && IsSwimmingDepth(Projectile.position))
                _linkCableJumpsUsed = 0;
            if (_linkCableJumpsUsed > 0 && Projectile.velocity.Y >= 0f
                && (SariaLinkCableMotion.IsGrounded(Projectile.position, Projectile.width, input.Y > 0f,
                    Projectile.spriteDirection, Projectile.velocity.X)
                    || (Projectile.velocity == Vector2.Zero
                        && SariaLinkCableMotion.HasRestingJumpSupport(Projectile.position,
                            Projectile.width, Projectile.spriteDirection, input.Y > 0f))))
                _linkCableJumpsUsed = 0;
            if (upHeld)
            {
                _linkCableJumpsUsed = 0;
                if (_linkCableGravity)
                {
                    // Up catches the fall immediately, then normal upward
                    // flight acceleration takes over and persists after release.
                    Projectile.velocity.Y = Math.Min(0f, Projectile.velocity.Y);
                    Projectile.netUpdate = true;
                }
                _linkCableGravity = false;
                _linkCableJumpHoldRemaining = 0;
            }
            else if (jumpPressed && !_linkCableJumpWasHeld
                && (_linkCableJumpsUsed < 3 || PsychicFieldSystem.IsInsideField(Projectile.Center)))
            {
                // The field permits extra presses without banking extra jumps
                // outside it or clearing the existing airborne-animation state.
                _linkCableJumpsUsed = Math.Min(3, _linkCableJumpsUsed + 1);
                _linkCableGravity = true;
                _linkCableJumpSpeed = jumpSpeed;
                _linkCableJumpHoldRemaining = jumpHoldTicks;
                Projectile.velocity.Y = -_linkCableJumpSpeed;
                startedJump = true;
                _linkCableJumpEffectPending = true;
                _linkCableJumpFlightEffectPending = true;
                StartLinkCableJumpAnimation();
                Projectile.netUpdate = true;
            }

            if (_linkCableGravity)
            {
                // Player.JumpMovement sustains the initial speed for a finite
                // hold window. Releasing Space ends that extension permanently.
                if (!jumpHeld || input.Y > 0f)
                    _linkCableJumpHoldRemaining = 0;
                else if (!startedJump && _linkCableJumpHoldRemaining > 0)
                {
                    if (Projectile.velocity.Y < 0f)
                    {
                        Projectile.velocity.Y = -_linkCableJumpSpeed;
                        _linkCableJumpHoldRemaining--;
                        if (_linkCableJumpHoldRemaining == 0)
                            Projectile.netUpdate = true;
                    }
                    else
                        _linkCableJumpHoldRemaining = 0;
                }
                Projectile.velocity.Y = Math.Min(downwardSpeed,
                    Projectile.velocity.Y + gravity
                    + (input.Y > 0f ? run.Acceleration : 0f));
            }
            else
            {
                float upwardSpeed = Math.Max(5f, Math.Max(run.Speed, run.AccessorySpeed));
                float verticalAcceleration = input.Y < 0f
                    ? Math.Max(0.4f, run.Acceleration) : run.Acceleration;
                Projectile.velocity.Y = SariaLinkCableMotion.FlightVelocity(
                    Projectile.velocity.Y, (int)input.Y, upwardSpeed, downwardSpeed,
                    verticalAcceleration, run.Slowdown);
            }
        }

        private void StartLinkCableJumpAnimation()
        {
            // Use the existing locomotion frames immediately on an accepted
            // jump, without interrupting another animation or restarting flight.
            if ((Projectile.ai[0] != 0f && Projectile.ai[0] != 3f && Projectile.ai[0] != 4f)
                || Sleep || IsPlayerAsleep || Eating > 0 || Sneezing
                || ChannelState > 0 || IsTransforming
                || (Projectile.frame >= 40 && Projectile.frame < 43))
                return;

            Projectile.frame = 40;
            Projectile.frameCounter = 0;
            // AI's existing owner snapshot publishes this frame and timer.
            // The queued jump effect supplies the single flight ring and sound.
            Projectile.netUpdate = true;
        }
    }

    internal static partial class SariaLinkCableMotion
    {
        internal static bool HasRestingJumpSupport(Vector2 spritePosition, int spriteWidth,
            int direction, bool fallThrough)
        {
            // The body can rest on a slope outside the narrower foot node.
            // Use native contact only to refill jumps; do not change the shared
            // floating/grounded result or apply movement from this query.
            Rectangle body = Saria.GetDetectorBodyRect(Vector2.Zero, spriteWidth, direction);
            Vector2 position = spritePosition + body.TopLeft();
            const float contactTolerance = 0.1f;
            bool previousUp = Collision.up;
            bool previousDown = Collision.down;
            bool previousStair = Collision.stair;
            bool previousStairFall = Collision.stairFall;
            bool previousSloping = Collision.sloping;
            try
            {
                float travel = GetPassageClearance(position, contactTolerance,
                    body.Width, body.Height, fallThrough);
                return travel >= -contactTolerance && travel < contactTolerance - 0.001f;
            }
            finally
            {
                Collision.up = previousUp;
                Collision.down = previousDown;
                Collision.stair = previousStair;
                Collision.stairFall = previousStairFall;
                Collision.sloping = previousSloping;
            }
        }

        internal static void GetJumpPhysics(Player owner, Rectangle body,
            out float jumpSpeed, out int holdTicks, out float gravity, out float fallSpeed)
        {
            // Native Player.Update's unmounted baseline, sampled at Saria's
            // probe body. The owner's wet/gravity/maxFallSpeed and the shared
            // Player.jumpSpeed/height already include somebody else's environment.
            bool savedHoney = Collision.honey;
            bool wet;
            bool honey;
            try
            {
                wet = Collision.WetCollision(body.TopLeft(), body.Width, body.Height);
                honey = wet && Collision.honey;
            }
            finally
            {
                Collision.honey = savedHoney;
            }
            jumpSpeed = wet && !honey ? 6.01f : 5.01f;
            holdTicks = wet && !honey ? 30 : 15;
            gravity = wet ? (honey ? 0.1f : 0.2f) : 0.4f;
            fallSpeed = (wet ? (honey ? 3f : 5f) : 10f) + 0.01f;

            // Use the same altitude scale as Player.Update at HER location.
            if (Main.worldSurface > 0)
            {
                float worldScale = Main.maxTilesX / 4200;
                worldScale *= worldScale;
                float altitude = (float)((body.Y / 16f - (60f + 10f * worldScale))
                    / (Main.worldSurface / 6.0));
                gravity *= MathHelper.Clamp(altitude, 0.25f, 1f);
            }

            // Player.UpdateJumpHeight has already accumulated equipment bonuses
            // in jumpSpeedBoost. Retain them without copying the owner's liquid,
            // mount, stool, sticky-tile or gravity state, or mutating player fields.
            if (owner.jumpBoost)
            {
                holdTicks = 20;
                jumpSpeed = 6.51f;
            }
            if (owner.moonLordLegs)
                holdTicks++;
            if (owner.wereWolf)
            {
                holdTicks += 2;
                jumpSpeed += 0.2f;
            }
            jumpSpeed = Math.Max(0.1f, jumpSpeed + owner.jumpSpeedBoost);
        }
    }
}
