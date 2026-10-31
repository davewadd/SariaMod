using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class SariaJumpPeakDiagnostics
    {
        private static int transitionsLogged;

        internal static void RecordTransition(Projectile projectile, byte pose, int syncedFrame,
            bool followingJump, bool manual, bool landed, float ownerVelocityY, float goalY)
        {
            if (!SariaDebugUISystem.DebugEnabled)
            {
                transitionsLogged = 0;
                return;
            }
            if (Main.dedServ || transitionsLogged >= 256) return;
            transitionsLogged++;
            SariaDebug.LogSilent("JumpPeak",
                $"tick={Main.GameUpdateCount}, identity={projectile.identity}, pose={pose}, "
                + $"frame={projectile.frame}, syncedFrame={syncedFrame}, timer={projectile.frameCounter}, "
                + $"vy={projectile.velocity.Y:R}, ownerVy={ownerVelocityY:R}, goalY={goalY:R}, "
                + $"following={followingJump}, manual={manual}, landed={landed}");
        }
    }
}
