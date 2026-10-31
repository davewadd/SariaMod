using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class WaterSummonDropletDiagnostics
    {
        private static int releases;

        internal static void RecordRelease(Projectile field, Vector2 position, Vector2 velocity, float angle)
        {
            if (!SariaDebugUISystem.DebugEnabled || Main.dedServ || releases >= 8) return;
            releases++;
            SariaDebug.LogSilent("WaterSummonDropletRelease",
                $"field={field.identity}, position={position}, velocity={velocity}, releaseAngle={angle:F3}, radius={28f * field.scale:F1}");
        }
    }
}
