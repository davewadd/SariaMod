using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;

namespace SariaMod.Netcode
{
    internal static class SariaSentryDismissal
    {
        internal static void Dismiss(Projectile projectile)
        {
            if (Main.netMode == NetmodeID.Server || projectile == null || !projectile.active
                || projectile.owner != Main.myPlayer || SariaSentryGlobalProjectile.GetDefinition(projectile) == null)
                return;

            if (projectile.ModProjectile is RovaCenter center)
            {
                // Rova's existing protocol retires its exact generation and attached beam.
                if (Main.netMode == NetmodeID.MultiplayerClient)
                    RovaLifecycleNetworking.RequestCenterUnsummon(center);
                else
                    center.RetireCanonically(RovaRetireReason.OwnerUnsummon);
                return;
            }

            if (projectile.ModProjectile is PsychicFieldProjectile field)
            {
                PsychicFieldNetworking.RequestDismiss(field);
                return;
            }

            // Owner-authored ordinary projectiles already synchronize their Kill lifecycle.
            projectile.Kill();
        }
    }
}
