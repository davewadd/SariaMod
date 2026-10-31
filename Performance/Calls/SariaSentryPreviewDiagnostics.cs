using System.Runtime.CompilerServices;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    internal static class SariaSentryPreviewDiagnostics
    {
        private sealed class Sample
        {
            internal int LastLayers = -1;
            internal int Reports;
            internal ulong NextCheck;
        }

        private static readonly ConditionalWeakTable<ModProjectile, Sample> Samples = new();

        internal static void RecordComposition(Projectile projectile)
        {
            Sample sample = Samples.GetOrCreateValue(projectile.ModProjectile);
            if (sample.Reports >= 4 || Main.GameUpdateCount < sample.NextCheck) return;
            sample.NextCheck = Main.GameUpdateCount + 120;

            int layers = 0;
            if (projectile.ModProjectile is WaterBall)
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile child = Main.projectile[i];
                    if (!child.active || child.ModProjectile is not WaterBallVisualLayer layer
                        || !layer.MatchesParent(projectile)) continue;
                    if (layer is WaterBallFrontOverlay) layers |= 1;
                    if (layer is WaterBallFoamUnderlay) layers |= 2;
                    if (layer is WaterBallFoam) layers |= 4;
                }
            }
            if (sample.LastLayers == layers) return;
            sample.LastLayers = layers;
            sample.Reports++;

            string composition = projectile.ModProjectile is WaterBall
                ? $"native water base, front={(layers & 1) != 0}, foamUnderlay={(layers & 2) != 0}, foam={(layers & 4) != 0}, live droplets"
                : projectile.ModProjectile is RovaCenter
                    ? "native Rova animated core, spiral ribbons, furnace glow"
                    : "native psychic outer ring, inner ring, center hex";
            SariaDebug.LogSilent("SariaSentryPreview",
                $"type={projectile.ModProjectile.FullName}, owner={projectile.owner}, identity={projectile.identity}, composition={composition}.");
        }
    }
}
