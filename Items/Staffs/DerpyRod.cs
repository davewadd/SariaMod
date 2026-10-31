using System;
using Microsoft.Xna.Framework;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Strange
{
    public class DerpyRod : ModItem
    {
        public override string Texture => "SariaMod/Items/Staffs/DerpyRod";

        public int SelectedNPCIndex;
        public DerpyRodAIMode SelectedAIMode = DerpyRodAIMode.Stand;
        public DerpyRodCondition SelectedCondition = DerpyRodCondition.Chilled;
        public int SelectedDurationSeconds = 10;
        public int SelectedHealthPercent = 100;
        public int SelectedSpawnCount = 1;
        // Off: enemies from this rod drop no items, coins or hearts (for testing loot cost).
        public bool SelectedDropLoot = true;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Derpy Rod");
            Tooltip.SetDefault(MiscUtilities.ColorMessage(
                "Left-click: summon the selected enemy\nRight-click: open or close the enemy menu",
                new Color(0, 200, 250, 200)));
            ItemID.Sets.GamepadWholeScreenUseRange[Item.type] = true;
            ItemID.Sets.LockOnIgnoresCollision[Item.type] = true;
        }

        public override void SetDefaults()
        {
            Item.knockBack = 13f;
            Item.mana = 1;
            Item.width = 32;
            Item.height = 32;
            base.Item.useTime = (base.Item.useAnimation = 10);
            Item.useStyle = 1;
            Item.value = Item.sellPrice(0, 30, 0, 0);
            Item.rare = ItemRarityID.Cyan;
            Item.autoReuse = true;
            Item.noMelee = true;
            Item.damage = 80;
            Item.DamageType = DamageClass.Summon;
            Item.shoot = ProjectileID.None;
        }

        public override void SaveData(TagCompound tag)
        {
            tag["NPC"] = DerpyRodUISystem.GetNPCName(SelectedNPCIndex);
            tag["AIMode"] = (int)SelectedAIMode;
            tag["Condition"] = (int)SelectedCondition;
            tag["DurationSeconds"] = SelectedDurationSeconds;
            tag["HealthPercent"] = SelectedHealthPercent;
            tag["SpawnCount"] = SelectedSpawnCount;
            tag["DropLoot"] = SelectedDropLoot;
        }

        public override void LoadData(TagCompound tag)
        {
            SelectedNPCIndex = tag.ContainsKey("NPC")
                ? DerpyRodUISystem.GetNPCIndex(tag.GetString("NPC"))
                : 0;

            DerpyRodAIMode savedAIMode = tag.ContainsKey("AIMode")
                ? (DerpyRodAIMode)tag.GetInt("AIMode")
                : DerpyRodAIMode.Stand;
            SelectedAIMode = Enum.IsDefined(typeof(DerpyRodAIMode), savedAIMode)
                ? savedAIMode
                : DerpyRodAIMode.Stand;

            DerpyRodCondition savedCondition = tag.ContainsKey("Condition")
                ? (DerpyRodCondition)tag.GetInt("Condition")
                : DerpyRodCondition.Chilled;
            SelectedCondition = Enum.IsDefined(typeof(DerpyRodCondition), savedCondition)
                ? savedCondition
                : DerpyRodCondition.Chilled;

            int savedDuration = tag.ContainsKey("DurationSeconds")
                ? tag.GetInt("DurationSeconds")
                : 10;
            SelectedDurationSeconds = Math.Clamp(
                savedDuration,
                DerpyRodUISystem.MinimumDurationSeconds,
                DerpyRodUISystem.MaximumDurationSeconds);

            int savedHealthPercent = tag.ContainsKey("HealthPercent")
                ? tag.GetInt("HealthPercent")
                : 100;
            SelectedHealthPercent = DerpyRodUISystem.IsValidHealthPercent(savedHealthPercent)
                ? savedHealthPercent
                : 100;

            SelectedSpawnCount = Math.Clamp(
                tag.ContainsKey("SpawnCount") ? tag.GetInt("SpawnCount") : 1,
                1,
                DerpyRodUISystem.MaximumSpawnCount);
            SelectedDropLoot = !tag.ContainsKey("DropLoot") || tag.GetBool("DropLoot");
        }

        public override bool AltFunctionUse(Player player) => true;

        public override bool CanUseItem(Player player)
        {
            bool openingMenu = player.altFunctionUse == 2;
            Item.autoReuse = !openingMenu;
            Item.shoot = ProjectileID.None;

            if (!openingMenu
                && Main.myPlayer == player.whoAmI
                && DerpyRodUISystem.IsMouseOverPanel())
            {
                return false;
            }

            return base.CanUseItem(player);
        }

        public override bool? UseItem(Player player)
        {
            if (Main.myPlayer != player.whoAmI)
                return true;

            if (player.altFunctionUse == 2)
            {
                DerpyRodUISystem.ToggleUI();
                return true;
            }

            Vector2 spawnPosition = Main.MouseWorld;
            int npcIndex = DerpyRodUISystem.SelectedNPCIndex;
            DerpyRodAIMode aiMode = DerpyRodUISystem.SelectedAIMode;
            DerpyRodCondition condition = DerpyRodUISystem.SelectedCondition;
            int durationSeconds = DerpyRodUISystem.SelectedDurationSeconds;
            int healthPercent = DerpyRodUISystem.SelectedHealthPercent;
            int spawnCount = DerpyRodUISystem.SelectedSpawnCount;
            bool dropLoot = DerpyRodUISystem.SelectedDropLoot;

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                DerpyRodNetworking.SendSpawnRequest(
                    player,
                    spawnPosition,
                    npcIndex,
                    aiMode,
                    condition,
                    durationSeconds,
                    healthPercent,
                    spawnCount,
                    dropLoot);
            }
            else
            {
                DerpyRodNetworking.SpawnBatchOnServer(
                    player,
                    spawnPosition,
                    npcIndex,
                    aiMode,
                    condition,
                    durationSeconds,
                    healthPercent,
                    spawnCount,
                    dropLoot);
            }

            return true;
        }
    }
}
