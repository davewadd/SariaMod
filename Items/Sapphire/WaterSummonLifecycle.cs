using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonLifecycle : ModSystem
    {
        public override void Load() => On.Terraria.Projectile.Kill += DeferRemovalForWaterBurst;

        public override void Unload() => On.Terraria.Projectile.Kill -= DeferRemovalForWaterBurst;

        private static void DeferRemovalForWaterBurst(On.Terraria.Projectile.orig_Kill orig, Projectile projectile)
        {
            if (projectile.active && projectile.ModProjectile is WaterSummon core && !core.IsExpirationComplete)
            {
                core.BeginUnsummon();
                return;
            }
            if (projectile.active && projectile.ModProjectile is WaterSummonField field && !field.IsExpirationComplete)
            {
                field.BeginUnsummon();
                return;
            }
            orig(projectile);
        }
    }
}
