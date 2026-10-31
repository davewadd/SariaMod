using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class SariaWalkStartupDiagnostics
    {
        private static int transitionsLogged;

        internal static void RecordTransition(Projectile projectile, bool shown,
            float previousVelocityX, float previousPeakSpeed, float goalDirectionX,
            bool manual, bool intended, bool available, int syncedFrame)
        {
            if (!SariaDebugUISystem.DebugEnabled)
            {
                transitionsLogged = 0;
                return;
            }
            if (Main.dedServ || transitionsLogged >= 256) return;
            transitionsLogged++;
            SariaDebug.LogSilent("WalkStartup",
                $"tick={Main.GameUpdateCount}, identity={projectile.identity}, shown={shown}, "
                + $"frame={projectile.frame}, syncedFrame={syncedFrame}, timer={projectile.frameCounter}, "
                + $"vx={previousVelocityX:R}->{projectile.velocity.X:R}, peak={previousPeakSpeed:R}, "
                + $"vy={projectile.velocity.Y:R}, goalX={goalDirectionX:R}, "
                + $"manual={manual}, intended={intended}, available={available}");
        }
    }
}
