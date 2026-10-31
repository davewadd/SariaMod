using System.Collections.Generic;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class SariaWaterDashDiagnostics
    {
        private static readonly Dictionary<int, int> LastPose = new();
        private static int records;

        internal static void RecordPose(Projectile projectile, byte phase, int drawnFrame)
        {
            if (!SariaDebugUISystem.DebugEnabled)
            {
                if (records > 0) { records = 0; LastPose.Clear(); }
                return;
            }
            if (Main.dedServ || records >= 256) return;
            int pose = phase << 16 | projectile.frame << 8 | drawnFrame;
            if (LastPose.TryGetValue(projectile.whoAmI, out int previous) && previous == pose) return;
            LastPose[projectile.whoAmI] = pose;
            records++;
            SariaDebug.LogSilent("WaterDashPose", $"tick={Main.GameUpdateCount}, identity={projectile.identity}, phase={phase}, frame={projectile.frame}, drawn={drawnFrame}, velocity={projectile.velocity}");
        }
    }
}
