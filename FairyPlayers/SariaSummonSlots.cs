using System;
using System.Reflection;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Strange;

namespace SariaMod
{
    // Terraria 1.4.3's replacement loop does not consult the OLD minion's
    // MinionSacrificable flag. Hide only Saria from that synchronous loop and
    // deduct her reserved slots, then restore both fields in finally.
    public sealed class SariaSummonSlots : ModSystem
    {
        private static readonly MethodInfo freeSlots = typeof(Player).GetMethod("FreeUpPetsAndMinions", BindingFlags.Instance | BindingFlags.NonPublic);
        private static bool reserving;
        private static int projectileUpdateIndex = -1;
        public override void Load()
        {
            On.Terraria.Player.FreeUpPetsAndMinions += ProtectSaria;
            On.Terraria.Projectile.Update += TrackProjectileUpdate;
        }
        public override void Unload()
        {
            On.Terraria.Player.FreeUpPetsAndMinions -= ProtectSaria;
            On.Terraria.Projectile.Update -= TrackProjectileUpdate;
            projectileUpdateIndex = -1;
        }

        private static void TrackProjectileUpdate(On.Terraria.Projectile.orig_Update orig, Projectile projectile, int index)
        {
            int previous = projectileUpdateIndex;
            try { projectileUpdateIndex = index; orig(projectile, index); }
            finally { projectileUpdateIndex = previous; }
        }

        public override void PreUpdateProjectiles()
        {
            if (Main.netMode == NetmodeID.Server) return;
            // Native Projectile.Update enforces capacity BEFORE calling AI.
            // Refresh the reservation after equipment/buffs, before any minion
            // is counted, so a capacity loss cannot sacrifice Saria first.
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                if (p.active && p.owner == Main.myPlayer && p.ModProjectile is Saria saria)
                {
                    saria.UpdateSummonCapacity(Main.player[p.owner], true);
                    // The game only counts the slots anew for the living. Without this her cursed form would be gone the moment its owner dies.
                    if (Main.player[p.owner].dead && saria.InCursedForm) Main.player[p.owner].slotsMinions = 0f;
                    float total = 0f;
                    for (int j = 0; j < Main.maxProjectiles; j++)
                    {
                        Projectile other = Main.projectile[j];
                        if (other.active && other.owner == p.owner && other.minion) total += other.minionSlots;
                    }
                    if (total > Main.player[p.owner].maxMinions)
                        ReserveSlots(p, Main.player[p.owner], p.minionSlots);
                }
            }
        }

        private static void ProtectSaria(On.Terraria.Player.orig_FreeUpPetsAndMinions orig, Player player, Item item)
        {
            if (reserving || !player.Fairy().TryGetOwnedSaria(out _, out Projectile saria))
            {
                orig(player, item);
                return;
            }
            int capacity = player.maxMinions;
            bool minion = saria.minion;
            try
            {
                player.maxMinions = Math.Max(0, capacity - (int)Math.Min(Saria.RequiredSummonSlots, capacity));
                saria.minion = false;
                orig(player, item);
            }
            finally { player.maxMinions = capacity; saria.minion = minion; }
        }

        internal static void ReserveSlots(Projectile saria, Player player, float slots)
        {
            if (slots <= 0f) return;
            int capacity = player.maxMinions;
            bool minion = saria.minion;
            bool previous = reserving;
            var counted = new List<(Projectile Projectile, float Slots)>();
            // The ball can summon Saria halfway through the projectile loop.
            // Keep native slot totals accurate when replacing minions that
            // already ran this frame; later minions have not been counted yet.
            for (int i = 0; i <= projectileUpdateIndex; i++)
            {
                Projectile p = Main.projectile[i];
                if (p.active && p != saria && p.owner == player.whoAmI && p.minion
                    && p.type != 625 && p.type != 628)
                    counted.Add((p, p.minionSlots));
            }
            try
            {
                // Use native replacement, including segmented-minion handling.
                // SlimeStaff requests one slot; lower the budget for the rest.
                var reservation = new Item();
                reservation.SetDefaults(ItemID.SlimeStaff);
                player.maxMinions = Math.Max(0, capacity - (int)slots + 1);
                saria.minion = false;
                reserving = true;
                freeSlots.Invoke(player, new object[] { reservation });
            }
            finally
            {
                reserving = previous;
                player.maxMinions = capacity;
                saria.minion = minion;
                foreach (var entry in counted)
                    if (!entry.Projectile.active)
                    {
                        player.slotsMinions = Math.Max(0f, player.slotsMinions - entry.Slots);
                        player.numMinions = Math.Max(0, player.numMinions - 1);
                    }
            }
        }
    }

    public sealed class SariaSummonSlotPlayer : ModPlayer
    {
        public override bool CanUseItem(Item item)
        {
            if (Player.altFunctionUse == 2 || item.shoot <= 0 || !ProjectileID.Sets.MinionSacrificable[item.shoot]
                || !Player.Fairy().TryGetOwnedSaria(out _, out _)) return true;
            float freeCapacity = Math.Max(0, Player.maxMinions - Saria.RequiredSummonSlots);
            return ItemID.Sets.StaffMinionSlotsRequired[item.type] <= freeCapacity;
        }
    }
}
