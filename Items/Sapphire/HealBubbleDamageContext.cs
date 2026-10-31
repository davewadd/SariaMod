using System;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class HealBubbleDamageContext : ModSystem
    {
        [ThreadStatic]
        private static Projectile currentProjectile;
        [ThreadStatic]
        private static NPC networkTarget;

        public override void Load()
        {
            On.Terraria.Projectile.Damage += WithProjectileDamage;
            On.Terraria.NetMessage.SendData += SendUnrelatedData;
        }

        public override void Unload()
        {
            On.Terraria.Projectile.Damage -= WithProjectileDamage;
            On.Terraria.NetMessage.SendData -= SendUnrelatedData;
            currentProjectile = null;
            networkTarget = null;
        }

        private static void WithProjectileDamage(On.Terraria.Projectile.orig_Damage orig, Projectile projectile)
        {
            Projectile previous = currentProjectile;
            NPC previousNetworkTarget = networkTarget;
            currentProjectile = projectile;
            networkTarget = null;
            try
            {
                orig(projectile);
            }
            finally
            {
                // Nested projectile damage and exceptions must never leave the
                // next unrelated NPC strike marked as a healing-bubble hit.
                currentProjectile = previous;
                networkTarget = previousNetworkTarget;
            }
        }

        internal static bool IsOffensiveHit(NPC target)
        {
            return target != null && (ReferenceEquals(networkTarget, target)
                || currentProjectile?.ModProjectile is HealBubble bubble
                && bubble.IsOffensiveTarget(target));
        }

        internal static void SendOffensiveHit(NPC target, float knockback, int hitDirection)
        {
            if (networkTarget != null || Main.netMode != NetmodeID.MultiplayerClient
                || currentProjectile?.owner != Main.myPlayer
                || currentProjectile.ModProjectile is not HealBubble bubble
                || !bubble.IsOffensiveTarget(target) || !bubble.TrySendOffensiveHitRequest())
                return;

            // This runs inside the strike, before native death/projectile-kill
            // packets. The server receives one combined freeze and damage event.
            FrozenNPCNetworking.SendHealBubbleHitRequest(target.whoAmI, currentProjectile.identity,
                knockback, hitDirection);
        }

        internal static void ApplyNetworkHit(NPC target, float knockback, int hitDirection, Projectile projectile = null)
        {
            NPC previous = networkTarget;
            Projectile previousProjectile = currentProjectile;
            networkTarget = target;
            currentProjectile = null;
            try
            {
                if (projectile != null)
                    NpcFrozenHitContext.ApplyNetworkHit(projectile, target, 1, knockback, hitDirection, false);
                else
                    target.StrikeNPC(1, knockback, hitDirection, crit: false, noEffect: false, fromNet: true);
            }
            finally
            {
                networkTarget = previous;
                currentProjectile = previousProjectile;
            }
        }

        private static void SendUnrelatedData(On.Terraria.NetMessage.orig_SendData orig,
            int msgType, int remoteClient, int ignoreClient, NetworkText text,
            int number, float number2, float number3, float number4, int number5, int number6, int number7)
        {
            // Terraria packet 28 replays raw damage through armor and multipliers.
            // Only this bubble's matching strike uses our fixed-damage relay.
            if (msgType == MessageID.DamageNPC && number >= 0 && number < Main.maxNPCs
                && currentProjectile?.ModProjectile is HealBubble bubble
                && bubble.IsOffensiveTarget(Main.npc[number]))
                return;

            orig(msgType, remoteClient, ignoreClient, text, number, number2, number3,
                number4, number5, number6, number7);
        }
    }
}
