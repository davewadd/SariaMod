using System;
using System.Collections.Generic;
using System.Reflection;
using MonoMod.RuntimeDetour.HookGen;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class DerpyRodGlobalNPC
    {
        // Set from the Derpy Rod "Loot" toggle when this enemy was spawned.
        // Worm segments and Eater splits inherit it from their parent.
        public bool NoLoot;
    }

    // Derpy Rod "Loot: OFF": enemies spawned with it drop no items, coins or
    // hearts/stars when they die. Everything else about the kill (kill hooks,
    // counts, death effects, Saria and barrier reactions) still runs, so loot
    // cost can be compared on its own. Loot is decided where the kill runs
    // (single player or server), so the setting travels with the spawn request.
    public sealed class DerpyRodLootSystem : ModSystem
    {
        private static readonly string[] LootMethods =
        {
            "NPCLoot_DropItems",
            "NPCLoot_DropMoney",
            "NPCLoot_DropHeals",
            "NPCLoot_DropCommonLifeAndMana",
        };
        private static readonly List<MethodInfo> hooked = new();
        private static readonly Action<Action<NPC, Player>, NPC, Player> skipLoot = SkipLoot;

        public override void Load()
        {
            foreach (string name in LootMethods)
            {
                MethodInfo method = typeof(NPC).GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(Player) }, null);
                if (method == null || method.ReturnType != typeof(void)) continue;
                HookEndpointManager.Add(method, skipLoot);
                hooked.Add(method);
            }
            Mod.Logger.Info("Derpy Rod loot toggle hooks: " + (hooked.Count == 0 ? "none found"
                : string.Join(", ", hooked.ConvertAll(method => method.Name))));
        }

        public override void Unload()
        {
            foreach (MethodInfo method in hooked) HookEndpointManager.Remove(method, skipLoot);
            hooked.Clear();
        }

        private static void SkipLoot(Action<NPC, Player> original, NPC npc, Player closestPlayer)
        {
            if (npc.TryGetGlobalNPC(out DerpyRodGlobalNPC global) && global.IsDerpyRodSpawned && global.NoLoot) return;
            original(npc, closestPlayer);
        }
    }
}
