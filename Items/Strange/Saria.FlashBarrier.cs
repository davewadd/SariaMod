using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private int initialFlashBarrierTicks;

        private void UpdateInitialFlashBarrier(Player owner, FairyPlayer controls, bool isOwnerAuthority)
        {
            if (!isOwnerAuthority)
                return;
            if (initialFlashBarrierTicks < 90) initialFlashBarrierTicks++;
            if (initialFlashBarrierTicks >= 90)
                TrySetUpFlashBarrier(owner, controls);
        }

        internal bool TrySetUpFlashBarrier(Player owner, FairyPlayer controls)
        {
            if (Main.myPlayer != Projectile.owner || Main.netMode == NetmodeID.Server
                || FlashCooldownTimer > 0 || owner.HasBuff(ModContent.BuffType<Sickness>())
                || owner.HasBuff(ModContent.BuffType<BloodmoonBuff>())
                || owner.HasBuff(ModContent.BuffType<EclipseBuff>()))
                return false;

            int type = ModContent.ProjectileType<FlashBarrier>();
            for (int i = 0; i < Main.maxProjectiles; i++)
                if (Main.projectile[i].active && Main.projectile[i].owner == Projectile.owner && Main.projectile[i].type == type)
                    return false;

            Vector2 center = controls.LinkCable && owner.HeldItem.type == ModContent.ItemType<HealBall>()
                ? Projectile.Center : owner.Center;
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), center.X, center.Y, 0, 0,
                ModContent.ProjectileType<FlashBarrier>(), Projectile.damage, 0f,
                Projectile.owner, 0f, Projectile.identity);
            Projectile.netUpdate = true;
            return true;
        }
    }
}
