using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void TrySpawnFireSneeze(Vector2 sneezeSpot, int facing)
        {
            // Friendly projectiles follow the same owner authority as her attacks.
            if (Main.myPlayer != Projectile.owner || IsSummonWeakened
                || !SariaFireSneeze.HasNearbyTarget(sneezeSpot)) return;

            int index = Projectile.NewProjectile(Projectile.GetSource_FromThis(), sneezeSpot,
                new Vector2(facing * SariaFireSneeze.Speed, 0f),
                ModContent.ProjectileType<SariaFireSneeze>(), CurrentDamageScaleValue, 0f, Projectile.owner);
            if (index >= 0 && index < Main.maxProjectiles)
                Main.projectile[index].originalDamage = CurrentDamageScaleValue;
        }
    }
}
