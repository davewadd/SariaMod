using System;
using SariaMod.Netcode.SariaSoundSync;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // When she stops walking, she goes forward to the next stop pose of the walk cycle
        // (walking frame 1 or 3, F37 or F39) and holds it this many ticks before the idle frames.
        // Walking frame 1 or 3 stays where it is, 2 goes to 3, 4 goes to 1.
        // The same hold is used when the walking start pose ends with her stopped (a quick tap).
        private const int WalkStopHoldTicks = 10;
        private const int FirstWalkingFrame = 36;   // F37
        private const int LastWalkingFrame = 39;    // F40

        // Owner only: the frame itself is what other players get, through the normal frame sync.
        private int walkStopHoldTimer;

        private static bool IsWalkingFrame(int frame) => frame >= FirstWalkingFrame && frame <= LastWalkingFrame;

        // Called on the idle frame step, before the frame advances. True while the stop pose is held,
        // so the step leaves the frame alone (charging and the rest still set their own frames).
        private bool StartOrKeepWalkStopHold()
        {
            if (walkStopHoldTimer > 0)
                return IsWalkingFrame(Projectile.frame);
            if (Eating != 0 || Sneezing || Sleep || !IsWalkingFrame(Projectile.frame))
                return false;
            int step = Projectile.frame - FirstWalkingFrame;   // 0 to 3 = walking frames 1 to 4
            Projectile.frame = FirstWalkingFrame + (step == 1 ? 2 : step == 3 ? 0 : step);
            walkStopHoldTimer = WalkStopHoldTicks;
            return true;
        }

        // The walking start pose (walking frame 1, drawn over an idle frame) just ended before her frame ever
        // stepped into walking. Her frame becomes walking frame 1, so she keeps the pose: stopped, it is held
        // like any walk stop; still moving, the walk carries on from it.
        private void StartWalkStopHoldAfterStartup()
        {
            if (Projectile.frame < 0 || Projectile.frame > SariaIdleAnimator.IdleFrameMax
                || Projectile.velocity.Y <= -1f || Projectile.velocity.Y >= 1f
                || Eating != 0 || Sneezing || Sleep)
                return;
            // Sent in the same update as the pose ending, so other players never see a frame of idle between them.
            Projectile.frame = frameToSync = FirstWalkingFrame;
            if (IdleAnimator.IsActive)
                IdleAnimator.Deactivate();
            if (Math.Abs(Projectile.velocity.X) <= .25f)
                walkStopHoldTimer = WalkStopHoldTicks;
        }

        // Every tick on the owner: count the hold down, then go to the idle frames. Ends early when
        // she moves again or anything else has set her frame.
        private void UpdateWalkStopHold()
        {
            if (walkStopHoldTimer <= 0)
                return;
            bool stillStopped = (Projectile.ai[0] == 0 || Projectile.ai[0] == 3 || Projectile.ai[0] == 4)
                && Projectile.velocity.Y > -1f && Projectile.velocity.Y < 1f
                && Math.Abs(Projectile.velocity.X) <= .25f
                && Eating == 0 && IsWalkingFrame(Projectile.frame);
            if (!stillStopped)
            {
                walkStopHoldTimer = 0;
                return;
            }
            if (--walkStopHoldTimer > 0)
                return;
            Projectile.frame = 0;
            Projectile.frameCounter = 0;
            PlaySyncedSariaSound(SariaSoundId.Step1);
        }
    }
}
