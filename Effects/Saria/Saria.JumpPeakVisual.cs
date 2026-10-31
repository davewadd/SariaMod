using System;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // The last two unused bits of the existing probe snapshot encode
        // no override (0), or one of the three existing flight poses (1-3).
        private const int JumpPeakVisualShift = 30;
        private byte jumpPeakVisualPose;
        private int jumpPeakLastFlightFrame = -1;
        private float jumpPeakPreviousOwnerVelocityY;

        private bool CanShowJumpPeakVisual => CanMove > 0 && !Cursed && !Sleep && !IsPlayerAsleep
            && Eating <= 0 && !Sneezing && ChannelState <= 0 && !IsTransforming
            && (Projectile.ai[0] == 0f || Projectile.ai[0] == 3f || Projectile.ai[0] == 4f);

        private static bool IsJumpFlightFrame(int frame) => frame >= 40 && frame <= 42;
        private static bool IsJumpIdleFrame(int frame) => frame >= 0 && frame <= SariaIdleAnimator.IdleFrameMax;
        private static bool IsJumpMovementFrame(int frame) => (frame >= 36 && frame <= 42) || frame == 97 || frame == 98;

        private void UpdateJumpPeakVisual()
        {
            byte pose = 0;
            Player owner = Main.player[Projectile.owner];
            bool followingJump = !_linkCableManual && !Follow && !_linkCableFollow && !_followSight
                && _idleTeleportTimer <= 0 && _inWallTeleportTimer <= 0 && _pathTeleportTimer <= 0
                && owner.active && !owner.dead && !owner.Fairy().LinkCable
                && (Math.Abs(owner.velocity.Y) > 0.01f
                    || (owner.velocity.Y == 0f && jumpPeakPreviousOwnerVelocityY < 0f)
                    || (Math.Abs(_debugIdlePosition.Y - Projectile.Center.Y) > 1f
                        && (_lastProbeApplyDiagnostics.YellowCorrectionMask & 1) == 0));
            jumpPeakPreviousOwnerVelocityY = owner.velocity.Y;
            bool jumping = CanShowJumpPeakVisual
                && ((_linkCableManual && _linkCableGravity && _linkCableJumpsUsed > 0) || followingJump);
            bool landed = false;
            if (jumping)
            {
                if (IsJumpFlightFrame(Projectile.frame)) jumpPeakLastFlightFrame = Projectile.frame;
                else if (IsJumpFlightFrame(frameToSync)) jumpPeakLastFlightFrame = frameToSync;

                // Check real support only while this jump has a pose to retain.
                // The same native body query handles slopes missed by the foot node.
                landed = jumpPeakLastFlightFrame >= 40 && Projectile.velocity.Y >= 0f
                    && (followingJump
                        ? _dbgGroundTouching || Collision.SolidCollision(
                            new Vector2(Projectile.position.X, Projectile.position.Y + Projectile.height),
                            Projectile.width, 3, true)
                        : SariaLinkCableMotion.IsGrounded(Projectile.position, Projectile.width,
                            _linkCableLastInput.Y > 0f, Projectile.spriteDirection, Projectile.velocity.X)
                        || (Projectile.velocity.Y == 0f
                            && SariaLinkCableMotion.HasRestingJumpSupport(Projectile.position,
                                Projectile.width, Projectile.spriteDirection, _linkCableLastInput.Y > 0f)));
                if (landed) jumping = false;
                else if (IsJumpIdleFrame(Projectile.frame) && IsJumpFlightFrame(jumpPeakLastFlightFrame))
                    pose = (byte)(jumpPeakLastFlightFrame - 39);
                else if (jumpPeakVisualPose != 0 && IsJumpIdleFrame(frameToSync)
                    && IsJumpMovementFrame(Projectile.frame))
                    // The owner snapshot precedes frame advancement. Carry the
                    // presentation through its final idle snapshot, just as walking does.
                    pose = jumpPeakVisualPose;
                else if (Projectile.frame == 97 || Projectile.frame == 98)
                    jumpPeakLastFlightFrame = -1;
            }
            if (!jumping) jumpPeakLastFlightFrame = -1;
            if (pose != jumpPeakVisualPose || (IsJumpIdleFrame(Projectile.frame) && IsJumpFlightFrame(frameToSync)))
                SariaJumpPeakDiagnostics.RecordTransition(Projectile, pose, frameToSync, followingJump,
                    _linkCableManual, landed, owner.velocity.Y, _debugIdlePosition.Y - Projectile.Center.Y);
            if (pose == jumpPeakVisualPose) return;
            jumpPeakVisualPose = pose;
            Projectile.netUpdate = true;
        }

        private JumpPeakDrawScope BeginJumpPeakDraw() => new JumpPeakDrawScope(Projectile,
            jumpPeakVisualPose != 0 && CanShowJumpPeakVisual && IsJumpIdleFrame(Projectile.frame)
                ? 39 + jumpPeakVisualPose : -1);

        private readonly struct JumpPeakDrawScope : IDisposable
        {
            private readonly Projectile projectile;
            private readonly int originalFrame;

            public JumpPeakDrawScope(Projectile projectile, int frame)
            {
                this.projectile = frame >= 0 ? projectile : null;
                originalFrame = projectile.frame;
                if (frame >= 0) projectile.frame = frame;
            }

            public void Dispose()
            {
                if (projectile != null) projectile.frame = originalFrame;
            }
        }
    }
}
