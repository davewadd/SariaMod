using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Bands
{
    public enum PotionAccessoryTier : byte
    {
        PotionPouch = 0,
        AlchemistsBandolier = 1,
        PhilosophersSatchel = 2,
    }

    public abstract class PotionAccessoryBase : ModItem
    {
        private Item[] storedItems;

        public abstract PotionAccessoryTier Tier { get; }
        public abstract int SlotCount { get; }

        public Item[] StoredItems
        {
            get
            {
                EnsureStoredItems();
                return storedItems;
            }
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 1;
            Item.consumable = false;
            Item.accessory = true;
            EnsureStoredItems();
        }

        public override bool CanRightClick() => true;

        public override void RightClick(Player player)
        {
            if (Main.myPlayer == player.whoAmI)
                PotionAccessoryUISystem.Toggle(this, Item);
        }

        public override bool ConsumeItem(Player player) => false;

        public override bool CanEquipAccessory(Player player, int slot, bool modded)
        {
            return !PotionAccessoryRules.IsTierAlreadyEquipped(player, Tier, Item, slot);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            PotionAccessoryPlayer accessoryPlayer = player.GetModPlayer<PotionAccessoryPlayer>();
            accessoryPlayer.RegisterAccessory(this);

            foreach (Item storedItem in StoredItems)
            {
                if (!PotionAccessoryRules.IsValidStoredItem(storedItem))
                    continue;

                int buffType = storedItem.buffType;
                int buffIndex = player.FindBuffIndex(buffType);
                if (buffIndex < 0 || player.buffTime[buffIndex] < 3)
                    player.AddBuff(buffType, 2);
            }
        }

        public override void SaveData(TagCompound tag)
        {
            List<TagCompound> slots = new List<TagCompound>(SlotCount);
            foreach (Item storedItem in StoredItems)
            {
                slots.Add(PotionAccessoryRules.IsValidStoredItem(storedItem)
                    ? ItemIO.Save(storedItem)
                    : new TagCompound());
            }

            tag["Slots"] = slots;
        }

        public override void LoadData(TagCompound tag)
        {
            EnsureStoredItems();
            ClearStoredItems();

            if (!tag.ContainsKey("Slots"))
                return;

            try
            {
                IList<TagCompound> slots = tag.GetList<TagCompound>("Slots");
                for (int i = 0; i < SlotCount && i < slots.Count; i++)
                {
                    TagCompound slotTag = slots[i];
                    if (slotTag == null || slotTag.Count == 0)
                        continue;

                    Item loadedItem = ItemIO.Load(slotTag);
                    if (PotionAccessoryRules.IsValidStoredItem(loadedItem))
                    {
                        loadedItem.stack = 1;
                        storedItems[i] = loadedItem;
                    }
                }
            }
            catch
            {
                ClearStoredItems();
            }
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((byte)SlotCount);
            foreach (Item storedItem in StoredItems)
            {
                bool hasItem = PotionAccessoryRules.IsValidStoredItem(storedItem);
                writer.Write(hasItem);
                if (hasItem)
                    ItemIO.Send(storedItem, writer, writeStack: true, writeFavorite: true);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            EnsureStoredItems();
            ClearStoredItems();

            int receivedSlotCount = reader.ReadByte();
            for (int i = 0; i < receivedSlotCount; i++)
            {
                bool hasItem = reader.ReadBoolean();
                Item receivedItem = hasItem
                    ? ItemIO.Receive(reader, readStack: true, readFavorite: true)
                    : new Item();

                if (i < SlotCount && PotionAccessoryRules.IsValidStoredItem(receivedItem))
                {
                    receivedItem.stack = 1;
                    storedItems[i] = receivedItem;
                }
            }
        }

        internal void SetStoredItem(int slot, Item storedItem)
        {
            EnsureStoredItems();
            if (slot < 0 || slot >= SlotCount)
                return;

            if (!PotionAccessoryRules.IsValidStoredItem(storedItem))
            {
                storedItems[slot] = new Item();
                return;
            }

            storedItem.stack = 1;
            storedItems[slot] = storedItem;
        }

        internal void ClearStoredItems()
        {
            EnsureStoredItems();
            for (int i = 0; i < storedItems.Length; i++)
                storedItems[i] = new Item();
        }

        private void EnsureStoredItems()
        {
            if (storedItems != null && storedItems.Length == SlotCount)
            {
                for (int i = 0; i < storedItems.Length; i++)
                {
                    if (storedItems[i] == null)
                        storedItems[i] = new Item();
                }

                return;
            }

            Item[] previousItems = storedItems;
            storedItems = new Item[SlotCount];
            for (int i = 0; i < storedItems.Length; i++)
            {
                storedItems[i] = previousItems != null && i < previousItems.Length && previousItems[i] != null
                    ? previousItems[i]
                    : new Item();
            }
        }
    }

    public sealed class PotionPouch : PotionAccessoryBase
    {
        public override PotionAccessoryTier Tier => PotionAccessoryTier.PotionPouch;
        public override int SlotCount => 1;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Potion Pouch");
            Tooltip.SetDefault(
                "Stores one potion, food, or flask and continuously applies its timed buff\n" +
                "The stored item is never consumed\n" +
                "Right-click to manage the stored item\n" +
                "5% chance not to consume potions");
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.value = Item.sellPrice(0, 0, 50, 0);
            Item.rare = ItemRarityID.Blue;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.Silk, 5)
                .AddIngredient(ItemID.Cobweb, 10)
                .AddIngredient(ItemID.Bottle)
                .AddIngredient(ItemID.FallenStar, 3)
                .AddTile(TileID.Loom)
                .Register();
        }
    }

    public sealed class AlchemistsBandolier : PotionAccessoryBase
    {
        public override PotionAccessoryTier Tier => PotionAccessoryTier.AlchemistsBandolier;
        public override int SlotCount => 1;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Alchemist's Bandolier");
            Tooltip.SetDefault(
                "Stores one potion, food, or flask and continuously applies its timed buff\n" +
                "The stored item is never consumed\n" +
                "Right-click to manage the stored item\n" +
                "+15% base movement speed\n" +
                "+2 defense\n" +
                "+15% duration to potion, food, and flask buffs\n" +
                "10% chance not to consume potions");
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.value = Item.sellPrice(0, 2, 50, 0);
            Item.rare = ItemRarityID.Orange;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<PotionPouch>())
                .AddIngredient(ItemID.Bone, 10)
                .AddIngredient(ItemID.SwiftnessPotion)
                .AddIngredient(ItemID.IronskinPotion)
                .AddIngredient(ItemID.Bottle, 5)
                .AddTile(TileID.AlchemyTable)
                .Register();
        }
    }

    public sealed class PhilosophersSatchel : PotionAccessoryBase
    {
        public override PotionAccessoryTier Tier => PotionAccessoryTier.PhilosophersSatchel;
        public override int SlotCount => 2;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Philosopher's Satchel");
            Tooltip.SetDefault(
                "Stores two potions, food, or flasks and continuously applies their timed buffs\n" +
                "The stored items are never consumed\n" +
                "Right-click to manage the stored items\n" +
                "+15% base movement speed\n" +
                "+2 defense\n" +
                "+15% duration to potion, food, and flask buffs\n" +
                "15% chance not to consume potions\n" +
                "25% reduced Potion Sickness");
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.value = Item.sellPrice(0, 8, 0, 0);
            Item.rare = ItemRarityID.LightRed;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<AlchemistsBandolier>())
                .AddIngredient(ModContent.ItemType<PotionPouch>())
                .AddIngredient(ItemID.PhilosophersStone)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }
    }

    internal static class PotionAccessoryRules
    {
        public static bool IsAir(Item item)
        {
            return item == null || item.type <= ItemID.None;
        }

        public static bool IsValidStoredItem(Item item)
        {
            if (IsAir(item))
                return false;

            if (item.healLife > 0 || item.healMana > 0 || item.buffType <= 0 || item.buffTime <= 0)
                return false;

            bool isFood = item.useStyle == ItemUseStyleID.EatFood
                || item.type < ItemID.Sets.IsFood.Length && ItemID.Sets.IsFood[item.type];
            bool isFlask = item.useStyle == ItemUseStyleID.DrinkLiquid;

            return item.potion || isFood || isFlask;
        }

        public static bool IsPotion(Item item)
        {
            return item != null && item.type > ItemID.None && item.potion;
        }

        public static bool IsTierAlreadyEquipped(
            Player player,
            PotionAccessoryTier tier,
            Item candidate,
            int targetSlot)
        {
            if (player?.armor == null)
                return false;

            for (int i = 0; i < player.armor.Length; i++)
            {
                if (i == targetSlot)
                    continue;

                Item equippedItem = player.armor[i];
                if (equippedItem == null || ReferenceEquals(equippedItem, candidate))
                    continue;

                if (equippedItem.ModItem is PotionAccessoryBase otherAccessory
                    && otherAccessory.Tier == tier)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public sealed class PotionAccessoryPlayer : ModPlayer
    {
        // This is a flat additive fraction of Terraria's baseline movement-speed stat.
        // Each accessory adds 0.15, so equipping both adds 0.30 total without compounding.
        private const float GeneralMovementSpeedBonus = 0.15f;
        private const float JumpSpeedBonus = 0.9f;

        private readonly Dictionary<int, PendingBuffDuration> pendingBuffDurations = new Dictionary<int, PendingBuffDuration>();

        public int PotionConservationPercent { get; private set; }
        public int PotionDurationPercent { get; private set; }

        public override void ResetEffects()
        {
            PotionConservationPercent = 0;
            PotionDurationPercent = 0;
        }

        public void RegisterAccessory(PotionAccessoryBase accessory)
        {
            switch (accessory.Tier)
            {
                case PotionAccessoryTier.PotionPouch:
                    PotionConservationPercent += 5;
                    break;
                case PotionAccessoryTier.AlchemistsBandolier:
                    PotionConservationPercent += 10;
                    PotionDurationPercent += 15;
                    Player.moveSpeed += GeneralMovementSpeedBonus;
                    Player.jumpSpeedBoost += JumpSpeedBonus;
                    Player.statDefense += 2;
                    break;
                case PotionAccessoryTier.PhilosophersSatchel:
                    PotionConservationPercent += 15;
                    PotionDurationPercent += 15;
                    Player.moveSpeed += GeneralMovementSpeedBonus;
                    Player.jumpSpeedBoost += JumpSpeedBonus;
                    Player.statDefense += 2;
                    Player.pStone = true;
                    break;
            }
        }

        public void MarkTimedBuffUse(Item item)
        {
            if (PotionDurationPercent <= 0 || !PotionAccessoryRules.IsValidStoredItem(item))
                return;

            int buffIndex = Player.FindBuffIndex(item.buffType);
            int previousTime = buffIndex >= 0 ? Player.buffTime[buffIndex] : 0;
            pendingBuffDurations[item.buffType] = new PendingBuffDuration(previousTime, 0);
        }

        public override void PostUpdateBuffs()
        {
            if (pendingBuffDurations.Count == 0)
                return;

            List<int> completedBuffs = new List<int>();
            List<int> expiredRequests = new List<int>();
            List<KeyValuePair<int, PendingBuffDuration>> updatedRequests = new List<KeyValuePair<int, PendingBuffDuration>>();

            foreach (KeyValuePair<int, PendingBuffDuration> pending in pendingBuffDurations)
            {
                int buffIndex = Player.FindBuffIndex(pending.Key);
                PendingBuffDuration request = pending.Value;
                request.Age++;

                if (buffIndex >= 0 && Player.buffTime[buffIndex] > request.PreviousTime)
                {
                    int currentTime = Player.buffTime[buffIndex];
                    int extendedTime = (int)Math.Ceiling(currentTime * (1f + PotionDurationPercent / 100f));
                    Player.buffTime[buffIndex] = Math.Max(currentTime, extendedTime);
                    completedBuffs.Add(pending.Key);
                }
                else if (request.Age > 3)
                {
                    expiredRequests.Add(pending.Key);
                }
                else
                {
                    updatedRequests.Add(new KeyValuePair<int, PendingBuffDuration>(pending.Key, request));
                }
            }

            foreach (KeyValuePair<int, PendingBuffDuration> updatedRequest in updatedRequests)
                pendingBuffDurations[updatedRequest.Key] = updatedRequest.Value;
            foreach (int buffType in completedBuffs)
                pendingBuffDurations.Remove(buffType);
            foreach (int buffType in expiredRequests)
                pendingBuffDurations.Remove(buffType);
        }

        private struct PendingBuffDuration
        {
            public PendingBuffDuration(int previousTime, int age)
            {
                PreviousTime = previousTime;
                Age = age;
            }

            public int PreviousTime;
            public int Age;
        }
    }

    public sealed class PotionAccessoryGlobalItem : GlobalItem
    {
        public override void UseAnimation(Item item, Player player)
        {
            player.GetModPlayer<PotionAccessoryPlayer>().MarkTimedBuffUse(item);
        }

        public override bool ConsumeItem(Item item, Player player)
        {
            if (!PotionAccessoryRules.IsPotion(item))
                return true;

            int conservationChance = player.GetModPlayer<PotionAccessoryPlayer>().PotionConservationPercent;
            return conservationChance <= 0 || Main.rand.Next(100) >= conservationChance;
        }
    }
}
