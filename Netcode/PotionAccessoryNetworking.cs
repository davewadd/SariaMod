using System;
using System.IO;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.Items.Bands
{
    public static class PotionAccessoryNetworking
    {
        public const byte PacketId = 24;

        private const byte RequestSlotUpdate = 0;
        private const byte AuthoritativeSlotUpdate = 1;
        private const byte InventoryContainer = 0;
        private const byte ArmorContainer = 1;

        public static void SendSlotUpdate(
            Player player,
            Item accessoryItem,
            PotionAccessoryBase accessory,
            int slot)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || player == null
                || accessoryItem == null
                || accessory == null
                || slot < 0
                || slot >= accessory.SlotCount
                || !TryFindContainer(player, accessoryItem, out byte container, out byte index))
            {
                return;
            }

            Item storedItem = accessory.StoredItems[slot];
            ModPacket packet = global::SariaMod.SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            WriteUpdateHeader(
                packet,
                RequestSlotUpdate,
                (byte)player.whoAmI,
                container,
                index,
                (byte)accessory.Tier,
                (byte)slot,
                PotionAccessoryRules.IsValidStoredItem(storedItem));

            if (PotionAccessoryRules.IsValidStoredItem(storedItem))
                ItemIO.Send(storedItem, packet, writeStack: true, writeFavorite: true);

            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        public static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            try
            {
                byte updateType = reader.ReadByte();
                byte playerIndex = reader.ReadByte();
                byte container = reader.ReadByte();
                byte index = reader.ReadByte();
                PotionAccessoryTier tier = (PotionAccessoryTier)reader.ReadByte();
                byte slot = reader.ReadByte();
                bool hasItem = reader.ReadBoolean();
                Item incomingItem = hasItem
                    ? ItemIO.Receive(reader, readStack: true, readFavorite: true)
                    : new Item();

                if (playerIndex >= Main.maxPlayers)
                    return;

                Player player = Main.player[playerIndex];
                if (player == null || !player.active)
                    return;

                if (Main.netMode == NetmodeID.Server)
                {
                    if (updateType != RequestSlotUpdate || whoAmI != playerIndex)
                        return;

                    if (!TryGetContainer(player, container, index, out Item accessoryItem)
                        || !(accessoryItem.ModItem is PotionAccessoryBase accessory)
                        || accessory.Tier != tier
                        || slot >= accessory.SlotCount
                        || (hasItem && !PotionAccessoryRules.IsValidStoredItem(incomingItem)))
                    {
                        return;
                    }

                    accessory.SetStoredItem(slot, incomingItem);
                    SendAuthoritativeUpdate(
                        playerIndex,
                        container,
                        index,
                        accessory,
                        slot,
                        toWho: -1,
                        ignoreClient: -1);
                    return;
                }

                if (Main.netMode != NetmodeID.MultiplayerClient
                    || updateType != AuthoritativeSlotUpdate
                    || !TryGetContainer(player, container, index, out Item clientAccessoryItem)
                    || !(clientAccessoryItem.ModItem is PotionAccessoryBase clientAccessory)
                    || clientAccessory.Tier != tier
                    || slot >= clientAccessory.SlotCount)
                {
                    return;
                }

                clientAccessory.SetStoredItem(slot, incomingItem);
            }
            catch
            {
                // Malformed or stale accessory state must never break the rest of the packet stream.
            }
        }

        private static void SendAuthoritativeUpdate(
            byte playerIndex,
            byte container,
            byte index,
            PotionAccessoryBase accessory,
            byte slot,
            int toWho,
            int ignoreClient)
        {
            Item storedItem = accessory.StoredItems[slot];
            bool hasItem = PotionAccessoryRules.IsValidStoredItem(storedItem);
            ModPacket packet = global::SariaMod.SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            WriteUpdateHeader(
                packet,
                AuthoritativeSlotUpdate,
                playerIndex,
                container,
                index,
                (byte)accessory.Tier,
                slot,
                hasItem);

            if (hasItem)
                ItemIO.Send(storedItem, packet, writeStack: true, writeFavorite: true);

            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(toWho, ignoreClient);
        }

        private static void WriteUpdateHeader(
            BinaryWriter writer,
            byte updateType,
            byte playerIndex,
            byte container,
            byte index,
            byte tier,
            byte slot,
            bool hasItem)
        {
            writer.Write(updateType);
            writer.Write(playerIndex);
            writer.Write(container);
            writer.Write(index);
            writer.Write(tier);
            writer.Write(slot);
            writer.Write(hasItem);
        }

        private static bool TryFindContainer(
            Player player,
            Item target,
            out byte container,
            out byte index)
        {
            if (player != null && target != null)
            {
                for (int i = 0; i < player.inventory.Length; i++)
                {
                    if (ReferenceEquals(player.inventory[i], target))
                    {
                        container = InventoryContainer;
                        index = (byte)i;
                        return true;
                    }
                }

                for (int i = 0; i < player.armor.Length; i++)
                {
                    if (ReferenceEquals(player.armor[i], target))
                    {
                        container = ArmorContainer;
                        index = (byte)i;
                        return true;
                    }
                }
            }

            container = 0;
            index = 0;
            return false;
        }

        private static bool TryGetContainer(
            Player player,
            byte container,
            byte index,
            out Item item)
        {
            item = null;
            if (player == null)
                return false;

            if (container == InventoryContainer && index < player.inventory.Length)
            {
                item = player.inventory[index];
                return item != null;
            }

            if (container == ArmorContainer && index < player.armor.Length)
            {
                item = player.armor[index];
                return item != null;
            }

            return false;
        }
    }
}
