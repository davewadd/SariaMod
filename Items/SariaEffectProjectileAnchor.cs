using Terraria;
using Terraria.ModLoader;
using SariaMod.Items.Strange;

namespace SariaMod.Items
{
    internal static class SariaEffectProjectileAnchor
    {
        internal static float GetVerticalNodeCenterX(
            Projectile sariaProjectile,
            float anchorOffsetX,
            int nodeWidth)
        {
            int nodeLeft = (int)anchorOffsetX;
            if (sariaProjectile != null
                && sariaProjectile.spriteDirection == -1
                && sariaProjectile.width > 0)
            {
                nodeLeft = sariaProjectile.width - nodeLeft - nodeWidth;
            }

            return nodeLeft + nodeWidth * 0.5f;
        }

        internal static Projectile FindSaria(Projectile effectProjectile)
        {
            if (effectProjectile == null)
                return null;

            int sariaType = ModContent.ProjectileType<Saria>();
            int parentIndex = (int)effectProjectile.ai[1];
            if (parentIndex >= 0 && parentIndex < Main.maxProjectiles)
            {
                Projectile parent = Main.projectile[parentIndex];
                if (parent.active
                    && parent.owner == effectProjectile.owner
                    && parent.type == sariaType)
                {
                    return parent;
                }
            }

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate.active
                    && candidate.owner == effectProjectile.owner
                    && candidate.type == sariaType)
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
