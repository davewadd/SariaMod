using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Gores
{
    // Choose the thermal family when an application succeeds. Buff.Update only
    // maintains that choice, so buff-slot order cannot alternate fire and ice.
    public sealed class NpcThermalStatus : ModSystem
    {
        public override void Load()
        {
            On.Terraria.NPC.AddBuff += AfterAddBuff;
        }

        public override void Unload()
        {
            On.Terraria.NPC.AddBuff -= AfterAddBuff;
        }

        private void AfterAddBuff(On.Terraria.NPC.orig_AddBuff orig, NPC npc, int type, int time, bool quiet)
        {
            if (type == ModContent.BuffType<EnemyFrozen>() && NpcFrozenController.IsBossFamily(npc)) return;
            bool eligible = npc != null && type > 0 && time > 0
                && type < npc.buffImmune.Length && !npc.buffImmune[type];
            orig(npc, type, time, quiet);
            if (!eligible || !IsWorldNPC(npc) || !npc.HasBuff(type)) return;

            // Native AddBuff may reject a new buff when all five debuff slots
            // are occupied. Only a retained application replaces the old family.
            if (type == ModContent.BuffType<Burning2>())
                CharredNPCVisualManager.ApplyCharredEffect(npc.whoAmI);
            else if (type == ModContent.BuffType<EnemyFrozen>())
                FrozenNPCVisualManager.MarkNPCAsFrozenLocal(npc.whoAmI);
            else if (type == ModContent.BuffType<Frostburn2>() || type == ModContent.BuffType<Frostburn3>())
                FrozenNPCVisualManager.MarkNPCAsChilledLocal(npc.whoAmI);
        }

        internal static bool IsWorldNPC(NPC npc)
            => npc != null && npc.active && npc.whoAmI >= 0 && npc.whoAmI < Main.npc.Length
                && ReferenceEquals(Main.npc[npc.whoAmI], npc);

        internal static bool HasColdBuff(NPC npc)
            => npc.HasBuff(ModContent.BuffType<Frostburn2>())
                || npc.HasBuff(ModContent.BuffType<Frostburn3>())
                || npc.HasBuff(ModContent.BuffType<EnemyFrozen>());

        internal static bool ApplyCold(NPC npc)
        {
            if (!IsWorldNPC(npc)) return false;
            bool changed = CharredNPCVisualManager.HasCharredEffect(npc.whoAmI);
            int burning = ModContent.BuffType<Burning2>();
            // DelBuff compacts the arrays. Descending removal never skips or
            // removes a neighboring status after that compaction.
            for (int i = NPC.maxBuffs - 1; i >= 0; i--)
            {
                if (burning <= 0 || npc.buffType[i] != burning) continue;
                npc.DelBuff(i);
                changed = true;
            }
            CharredNPCVisualManager.UnmarkNPC(npc.whoAmI);
            if (npc.TryGetGlobalNPC(out FairyGlobalNPC fairy))
            {
                changed |= fairy.Burning2;
                fairy.Burning2 = false;
            }
            return changed;
        }

        internal static bool ApplyCharred(NPC npc)
        {
            if (!IsWorldNPC(npc)) return false;
            bool changed = FrozenNPCVisualManager.IsNPCFrozen(npc.whoAmI);
            int frostburn = ModContent.BuffType<Frostburn2>();
            int arctic = ModContent.BuffType<Frostburn3>();
            int frozen = ModContent.BuffType<EnemyFrozen>();
            bool thawed = false;
            for (int i = NPC.maxBuffs - 1; i >= 0; i--)
            {
                int type = npc.buffType[i];
                if (type <= 0 || type != frostburn && type != arctic && type != frozen) continue;
                thawed |= type == frozen && npc.buffTime[i] > 0;
                npc.DelBuff(i);
                changed = true;
            }
            FrozenNPCVisualManager.UnmarkNPC(npc.whoAmI);
            if (npc.TryGetGlobalNPC(out FairyGlobalNPC fairy))
            {
                changed |= fairy.Frostburn2;
                fairy.Frostburn2 = false;
            }
            // The authoritative side sends the existing shatter effect once.
            // Client prediction waits for that relay instead of duplicating it.
            if (thawed && Main.netMode != NetmodeID.MultiplayerClient)
                SariaMod.PlayFrozenHitEffect(npc.whoAmI);
            return changed;
        }

        internal static void SyncChangedState(NPC npc, bool changed)
        {
            if (changed && Main.netMode == NetmodeID.Server) npc.netUpdate = true;
        }
    }
}
