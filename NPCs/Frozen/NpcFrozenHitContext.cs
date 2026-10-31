using System;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SariaMod
{
    // Tie lethal eligibility to the actual strike, never a timer that a different
    // player's later hit could consume. Requests precede projectile kill packets.
    public sealed class NpcFrozenHitContext : ModSystem
    {
        private const int MaximumDepth = 16;
        private static readonly Projectile[] projectiles = new Projectile[MaximumDepth];
        private static readonly bool[] requested = new bool[MaximumDepth * Main.maxNPCs];
        private static int depth;
        private static NPC freezingDeathTarget;
        private static Projectile networkProjectile;

        public override void Load()
        {
            On.Terraria.Projectile.Damage += WithDamage;
            On.Terraria.NPC.StrikeNPC += WithStrike;
            On.Terraria.NetMessage.SendData += SuppressDuplicate;
        }

        public override void Unload()
        {
            On.Terraria.Projectile.Damage -= WithDamage;
            On.Terraria.NPC.StrikeNPC -= WithStrike;
            On.Terraria.NetMessage.SendData -= SuppressDuplicate;
            depth = 0; freezingDeathTarget = null; networkProjectile = null;
            Array.Clear(projectiles, 0, projectiles.Length); Array.Clear(requested, 0, requested.Length);
        }

        internal static bool FreezesDeath(NPC npc) => ReferenceEquals(freezingDeathTarget, npc);

        public override void OnWorldLoad() => FrozenNPCNetworking.ResetFrozenHits();
        public override void OnWorldUnload() => FrozenNPCNetworking.ResetFrozenHits();

        private static void WithDamage(On.Terraria.Projectile.orig_Damage original, Projectile projectile)
        {
            if ((!SapphireColdStatus.FreezesOnDeath(projectile) && !SapphireColdStatus.PreservesFrozenRemains(projectile)) || depth >= MaximumDepth)
            { original(projectile); return; }
            int index = depth++;
            projectiles[index] = projectile;
            Array.Clear(requested, index * Main.maxNPCs, Main.maxNPCs);
            try { original(projectile); }
            finally { projectiles[index] = null; depth--; }
        }

        private static double WithStrike(On.Terraria.NPC.orig_StrikeNPC original, NPC npc,
            int damage, float knockback, int hitDirection, bool crit, bool noEffect, bool fromNet)
        {
            Projectile projectile = networkProjectile ?? (depth > 0 ? projectiles[depth - 1] : null);
            if (projectile != null && NpcFrozenController.IsCorpse(npc)
                && SapphireColdStatus.PreservesFrozenRemains(projectile)) return 0;
            NPC previous = freezingDeathTarget;
            bool freezing = projectile != null && SapphireColdStatus.FreezesOnDeath(projectile) && damage > 0;
            freezingDeathTarget = freezing ? npc : null;
            // A lethal freezing hit anywhere on a shared-health creature leaves
            // its whole body frozen. This strike-scoped eligibility does not
            // apply a freeze buff to the living leader on nonlethal body hits.
            if (freezing && npc.realLife >= 0 && npc.realLife < Main.maxNPCs
                && Main.npc[npc.realLife]?.active == true)
                freezingDeathTarget = Main.npc[npc.realLife];
            try
            {
                if (freezing && depth > 0 && networkProjectile == null && projectile.ModProjectile is not HealBubble
                    && Main.netMode == NetmodeID.MultiplayerClient && projectile.owner == Main.myPlayer
                    && npc.TryGetGlobalNPC(out FairyGlobalNPC fairy) && fairy.FrozenLifetime != 0)
                {
                    FrozenNPCNetworking.SendFrozenHitRequest(npc, projectile, damage, knockback, hitDirection, crit);
                    requested[(depth - 1) * Main.maxNPCs + npc.whoAmI] = true;
                }
                return original(npc, damage, knockback, hitDirection, crit, noEffect, fromNet);
            }
            finally { freezingDeathTarget = previous; }
        }

        internal static void ApplyNetworkHit(Projectile projectile, NPC npc, int damage, float knockback, int direction, bool crit)
        {
            Projectile previous = networkProjectile;
            networkProjectile = projectile;
            try { npc.StrikeNPC(damage, knockback, direction, crit, false, true); }
            finally { networkProjectile = previous; }
        }

        private static void SuppressDuplicate(On.Terraria.NetMessage.orig_SendData original,
            int type, int remote, int ignore, NetworkText text, int number, float number2,
            float number3, float number4, int number5, int number6, int number7)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && type == MessageID.DamageNPC && depth > 0
                && (uint)number < Main.maxNPCs && requested[(depth - 1) * Main.maxNPCs + number])
            {
                requested[(depth - 1) * Main.maxNPCs + number] = false;
                return;
            }
            original(type, remote, ignore, text, number, number2, number3, number4, number5, number6, number7);
        }
    }

    public sealed class FrozenHitNetworkPlayer : ModPlayer
    {
        public override void PlayerDisconnect(Player player) => FrozenNPCNetworking.ResetFrozenHits(player.whoAmI);
    }
}
