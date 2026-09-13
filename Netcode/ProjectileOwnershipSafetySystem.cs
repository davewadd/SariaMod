using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SariaMod.Items.Ruby;

namespace SariaMod.Netcode
{
    /// <summary>
    /// Prevents a multiplayer client from sending a kill request for a
    /// projectile owned by another player. The server attributes projectile
    /// kill packets to their sender, so forwarding a remote replica's owner and
    /// identity can otherwise kill an unrelated projectile owned by the sender.
    /// </summary>
    public sealed class ProjectileOwnershipSafetySystem : ModSystem
    {
        private static int suppressedKillOwner = -1;
        private static int suppressedKillIdentity = -1;

        /// <summary>
        /// Runs a projectile's normal local Kill lifecycle while preventing a
        /// multiplayer client from forwarding that cleanup as an authoritative
        /// projectile kill. The server runs the same Rova lifecycle and sends
        /// the canonical removal.
        /// </summary>
        internal static void KillWithoutVanillaPacket(Projectile projectile)
        {
            if (projectile == null || !projectile.active)
            {
                return;
            }

            int previousOwner = suppressedKillOwner;
            int previousIdentity = suppressedKillIdentity;
            int owner = projectile.owner;
            int identity = projectile.identity;
            int mappedSlotBeforeKill =
                owner >= 0
                && owner < Main.projectileIdentity.GetLength(0)
                && identity >= 0
                && identity < Main.maxProjectiles
                    ? Main.projectileIdentity[owner, identity]
                    : -1;
            suppressedKillOwner = projectile.owner;
            suppressedKillIdentity = projectile.identity;
            try
            {
                projectile.Kill();
            }
            finally
            {
                suppressedKillOwner = previousOwner;
                suppressedKillIdentity = previousIdentity;
            }

            RestoreIdentityMapping(
                owner,
                identity,
                mappedSlotBeforeKill);
        }

        internal static void KillLocallyWithoutClientPacket(Projectile projectile)
        {
            KillWithoutVanillaPacket(projectile);
        }

        /// <summary>
        /// Removes a client-only visual projectile from Terraria's network
        /// identity map. NewProjectile always allocates an identity, even when
        /// the projectile will never be synchronized, so leaving that mapping
        /// in place can redirect a later canonical snapshot into the visual.
        /// Identity Main.maxProjectiles is the allocated sentinel column and is
        /// never a valid canonical projectile identity.
        /// </summary>
        internal static void DetachLocalVisualIdentity(Projectile projectile)
        {
            if (projectile == null
                || Main.netMode == NetmodeID.Server
                || projectile.identity < 0
                || projectile.identity >= Main.maxProjectiles)
            {
                return;
            }

            int owner = projectile.owner;
            int oldIdentity = projectile.identity;
            if (owner >= 0
                && owner < Main.projectileIdentity.GetLength(0)
                && Main.projectileIdentity[owner, oldIdentity]
                    == projectile.whoAmI)
            {
                int replacementSlot = -1;
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile other = Main.projectile[i];
                    if (i != projectile.whoAmI
                        && other.active
                        && other.owner == owner
                        && other.identity == oldIdentity)
                    {
                        replacementSlot = i;
                        break;
                    }
                }

                Main.projectileIdentity[owner, oldIdentity] = replacementSlot;
            }

            projectile.identity = Main.maxProjectiles;
            projectile.netImportant = false;
            projectile.netUpdate = false;
        }

        internal static void RestoreIdentityMapping(Projectile projectile)
        {
            if (projectile == null || !projectile.active)
                return;

            RestoreIdentityMapping(
                projectile.owner,
                projectile.identity,
                projectile.whoAmI);
        }

        private static void RestoreIdentityMapping(
            int owner,
            int identity,
            int preferredSlot)
        {
            if (owner < 0
                || owner >= Main.projectileIdentity.GetLength(0)
                || identity < 0
                || identity >= Main.maxProjectiles)
            {
                return;
            }

            int replacementSlot = -1;
            if (preferredSlot >= 0
                && preferredSlot < Main.maxProjectiles)
            {
                Projectile preferred = Main.projectile[preferredSlot];
                if (preferred.active
                    && preferred.owner == owner
                    && preferred.identity == identity)
                {
                    replacementSlot = preferredSlot;
                }
            }

            if (replacementSlot < 0)
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile candidate = Main.projectile[i];
                    if (candidate.active
                        && candidate.owner == owner
                        && candidate.identity == identity)
                    {
                        replacementSlot = i;
                        break;
                    }
                }
            }

            Main.projectileIdentity[owner, identity] = replacementSlot;
        }

        public override bool HijackSendData(
            int whoAmI,
            int msgType,
            int remoteClient,
            int ignoreClient,
            NetworkText text,
            int number,
            float number2,
            float number3,
            float number4,
            int number5,
            int number6,
            int number7)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient
                && msgType == MessageID.SyncProjectile
                && Main.projectile.IndexInRange(number)
                && IsRovaManagedProjectile(Main.projectile[number]))
            {
                // Provisional center/beam identities are admitted through the
                // typed lifecycle packet. Accepted snapshots flow only from the
                // server. Visual children are rebuilt independently on each
                // client and never enter the network graph.
                return true;
            }

            if (msgType != MessageID.KillProjectile)
                return false;

            int packetOwner = (int)number2;
            bool isScopedLocalCleanup = packetOwner == suppressedKillOwner
                && number == suppressedKillIdentity;
            if (isScopedLocalCleanup)
                return true;

            if (IsRovaManagedIdentity(packetOwner, number))
                return true;

            return Main.netMode == NetmodeID.MultiplayerClient
                && packetOwner != Main.myPlayer;
        }

        private static bool IsRovaManagedIdentity(int owner, int identity)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == owner
                    && projectile.identity == identity
                    && IsRovaManagedProjectile(projectile))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsRovaManagedProjectile(Projectile projectile)
        {
            return projectile?.ModProjectile is RovaCenter
                or RovaBeam
                or RovaRing
                or RovaBeamEndpoint
                or RovaFirePillar;
        }
    }
}
