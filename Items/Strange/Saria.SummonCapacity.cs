using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal const int RequiredSummonSlots = 3;
        private bool summonWeakened;
        public bool IsSummonWeakened => !IsTestSaria && (Main.netMode != NetmodeID.Server && Main.myPlayer == Projectile.owner
            ? Main.player[Projectile.owner].maxMinions < RequiredSummonSlots : summonWeakened);

        internal void UpdateSummonCapacity(Player owner, bool authority)
        {
            // Test Sarias (Saria.TestSpawn.cs) do not count toward summon slots.
            if (!authority || IsTestSaria) return;
            bool weak = owner.maxMinions < RequiredSummonSlots;
            float slots = Math.Min(RequiredSummonSlots, Math.Max(0, owner.maxMinions));
            if (Projectile.minionSlots != slots)
            {
                SariaSummonSlots.ReserveSlots(Projectile, owner, slots);
                Projectile.minionSlots = slots;
                Projectile.netUpdate = true;
            }
            if (summonWeakened != weak)
            {
                summonWeakened = weak;
                Projectile.netUpdate = true;
                SariaDebug.LogSilent("SariaSummonSlots", $"owner={Projectile.owner} weakened={weak} slots={slots} capacity={owner.maxMinions}");
            }
            if (!weak) return;
            bool cancelCharge = ChannelState != 0 || IsCharging != 0
                || ChannelAttack != 0 || Projectile.ai[0] != 0;
            // Use the existing timed transformation, sound, sphere and owner
            // completion path. Do not restart its countdown on every slot check.
            bool returnToFirstForm = (Transform != 0 || PendingTransform > 0)
                && (PendingTransform != 0 || TransformTimer <= 0);
            if (returnToFirstForm)
            {
                PendingTransform = 0;
                TransformTimer = TransformDuration;
                SariaDebug.LogSilent("SariaSummonSlots", $"owner={Projectile.owner} returning from form={Transform} to first form");
            }
            bool changed = returnToFirstForm || cancelCharge;
            // ChangeForm is also the dialogue menu, and ChannelTime measures its
            // opening click. Preserve both unless cancelling an actual charge.
            if (cancelCharge) ChannelTime = 0;
            ChannelState = IsCharging = ChannelAttack = 0;
            Projectile.ai[0] = Projectile.ai[1] = 0f;
            if (changed)
            {
                if (Projectile.frame >= 44 && Projectile.frame <= 59) Projectile.frame = 0;
                Projectile.netUpdate = true;
                // Cancel unlaunched charge objects. Keep the shared dialogue
                // menu and already fired shots on their normal lifetimes.
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile p = Main.projectile[i];
                    if (!p.active || p.owner != Projectile.owner) continue;
                    if (p.ModProjectile is Transform
                        || p.ModProjectile is ZtargetReal || p.ModProjectile is Ztarget2
                        || p.ModProjectile is Ztarget3 || p.ModProjectile is Ztarget4
                        || p.ModProjectile is Ztarget5 || p.ModProjectile is Ztarget6)
                        p.Kill();
                }
            }
        }
    }
}
