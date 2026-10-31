using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void ClearSneezeStateOutsideAnimation()
        {
            if (!Sneezing || (Projectile.frame >= 12 && Projectile.frame < 36)
                || Main.netMode == NetmodeID.Server || Main.myPlayer != Projectile.owner)
                return;

            Sneezing = false;
            BloodSneeze = false;
            frameToSync = Projectile.frame;
            syncedFrameCounter = Projectile.frameCounter;
            Projectile.netUpdate = true;
        }

        internal bool TryInterruptNormalSneeze(out bool interrupted)
        {
            interrupted = false;
            if (Main.netMode == NetmodeID.Server || Main.myPlayer != Projectile.owner)
                return false;
            if (!Sneezing)
                return true;

            Player owner = Main.player[Projectile.owner];
            // Match the dust's blood checks, including effects acquired after
            // the sneeze started. Cursed also protects its forced sneeze.
            if (BloodSneeze || Cursed || owner.HasBuff(ModContent.BuffType<StatLower>())
                || owner.HasBuff(ModContent.BuffType<Sickness>())
                || owner.HasBuff(ModContent.BuffType<BloodmoonBuff>())
                || owner.HasBuff(ModContent.BuffType<EclipseBuff>()))
                return false;

            Sneezing = false;
            BloodSneeze = false;
            Projectile.frame = frameToSync = 0;
            Projectile.frameCounter = syncedFrameCounter = 0;
            // Movement re-evaluates every remaining lock in its normal branch.
            Projectile.netUpdate = true;
            interrupted = true;
            return true;
        }
    }
}
