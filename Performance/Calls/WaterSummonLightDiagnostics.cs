using Microsoft.Xna.Framework;
using Terraria;
using SariaMod.Items.Strange;

namespace SariaMod.Diagnostics
{
    internal static class WaterSummonLightDiagnostics
    {
        private static int records;

        internal static void Record(Projectile field, Vector3 light, int age)
        {
            if (!SariaDebugUISystem.DebugEnabled || Main.dedServ || records >= 12
                || (age != 150 && age != 300)) return;
            records++;
            SariaDebug.LogSilent("WaterSummonCenterLight",
                $"identity={field.identity}, position={field.Center}, nativeLight={light}, age={age}, radius={28f * field.scale}");
        }
    }
}
