using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal static class DerpyRodNetworking
    {
        public const byte PacketId = 22;

        private const float MaximumSpawnDistance = 2400f;
        private const float WorldBoundsMargin = 2048f;

        internal static void SendSpawnRequest(
            Player player,
            Vector2 spawnPosition,
            int npcIndex,
            DerpyRodAIMode aiMode,
            DerpyRodCondition condition,
            int durationSeconds,
            int healthPercent,
            int spawnCount = 1,
            bool dropLoot = true)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || player == null
                || player.whoAmI != Main.myPlayer
                || spawnCount < 1
                || spawnCount > DerpyRodUISystem.MaximumSpawnCount
                || !IsValidRequest(
                    player,
                    spawnPosition,
                    npcIndex,
                    aiMode,
                    condition,
                    durationSeconds,
                    healthPercent))
            {
                return;
            }

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)npcIndex);
            packet.Write((byte)aiMode);
            packet.Write((byte)condition);
            packet.Write((short)durationSeconds);
            packet.Write((byte)healthPercent);
            packet.Write(spawnPosition.X);
            packet.Write(spawnPosition.Y);
            packet.Write((short)spawnCount);
            packet.Write(dropLoot);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static int SpawnBatchOnServer(
            Player player,
            Vector2 spawnPosition,
            int npcIndex,
            DerpyRodAIMode aiMode,
            DerpyRodCondition condition,
            int durationSeconds,
            int healthPercent,
            int spawnCount,
            bool dropLoot = true)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient
                || spawnCount < 1
                || spawnCount > DerpyRodUISystem.MaximumSpawnCount
                || !IsValidRequest(player, spawnPosition, npcIndex, aiMode, condition, durationSeconds, healthPercent))
            {
                return 0;
            }

            int availableCount = 0;
            for (int i = 0; i < Main.maxNPCs && availableCount < spawnCount; i++)
            {
                if (!Main.npc[i].active)
                    availableCount++;
            }

            int spawnedCount = 0;
            for (int i = 0; i < availableCount; i++)
            {
                if (SpawnOnServer(player, spawnPosition, npcIndex, aiMode, condition, durationSeconds, healthPercent, dropLoot) < 0)
                    break;
                spawnedCount++;
            }

            return spawnedCount;
        }

        internal static int SpawnOnServer(
            Player player,
            Vector2 spawnPosition,
            int npcIndex,
            DerpyRodAIMode aiMode,
            DerpyRodCondition condition,
            int durationSeconds,
            int healthPercent,
            bool dropLoot = true)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient
                || player == null
                || !IsValidRequest(
                    player,
                    spawnPosition,
                    npcIndex,
                    aiMode,
                    condition,
                    durationSeconds,
                    healthPercent))
            {
                return -1;
            }

            int npcType = DerpyRodUISystem.GetNPCType(npcIndex);
            int npcIndexInWorld = NPC.NewNPC(
                new EntitySource_Misc("DerpyRod"),
                (int)spawnPosition.X,
                (int)spawnPosition.Y,
                npcType);
            if (npcIndexInWorld < 0 || npcIndexInWorld >= Main.maxNPCs)
                return -1;

            NPC npc = Main.npc[npcIndexInWorld];
            if (!npc.active)
                return -1;

            ApplyHealthPercentage(npc, healthPercent);
            npc.GetGlobalNPC<DerpyRodGlobalNPC>().Configure(
                npc,
                player.whoAmI,
                aiMode,
                condition,
                durationSeconds);
            npc.GetGlobalNPC<DerpyRodGlobalNPC>().SpawnHealthPercent = healthPercent;
            npc.GetGlobalNPC<DerpyRodGlobalNPC>().NoLoot = !dropLoot;
            ApplyCondition(npc, condition, durationSeconds);
            npc.netUpdate = true;

            if (Main.netMode == NetmodeID.Server)
            {
                NetMessage.SendData(
                    MessageID.SyncNPC,
                    -1,
                    -1,
                    null,
                    npcIndexInWorld);
            }

            return npcIndexInWorld;
        }

        internal static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            if (Main.netMode != NetmodeID.Server
                || whoAmI < 0
                || whoAmI >= Main.maxPlayers)
            {
                return;
            }

            try
            {
                int npcIndex = reader.ReadByte();
                DerpyRodAIMode aiMode = (DerpyRodAIMode)reader.ReadByte();
                DerpyRodCondition condition = (DerpyRodCondition)reader.ReadByte();
                int durationSeconds = reader.ReadInt16();
                int healthPercent = reader.ReadByte();
                Vector2 spawnPosition = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                int spawnCount = reader.ReadInt16();
                bool dropLoot = reader.ReadBoolean();

                Player player = Main.player[whoAmI];
                if (player == null
                    || !player.active
                    || player.dead
                    || player.HeldItem == null
                    || player.HeldItem.type != ModContent.ItemType<DerpyRod>()
                    || !IsValidRequest(
                        player,
                        spawnPosition,
                        npcIndex,
                        aiMode,
                        condition,
                        durationSeconds,
                        healthPercent))
                {
                    return;
                }

                SpawnBatchOnServer(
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
            catch (EndOfStreamException)
            {
                // Ignore malformed client payloads.
            }
        }

        private static bool IsValidRequest(
            Player player,
            Vector2 spawnPosition,
            int npcIndex,
            DerpyRodAIMode aiMode,
            DerpyRodCondition condition,
            int durationSeconds,
            int healthPercent)
        {
            if (player == null || !player.active || player.dead
                || !DerpyRodUISystem.IsValidNPCIndex(npcIndex)
                || !System.Enum.IsDefined(typeof(DerpyRodAIMode), aiMode)
                || !System.Enum.IsDefined(typeof(DerpyRodCondition), condition)
                || !DerpyRodUISystem.IsValidHealthPercent(healthPercent)
                || durationSeconds < DerpyRodUISystem.MinimumDurationSeconds
                || durationSeconds > DerpyRodUISystem.MaximumDurationSeconds
                || !float.IsFinite(spawnPosition.X)
                || !float.IsFinite(spawnPosition.Y))
            {
                return false;
            }

            if (Vector2.DistanceSquared(player.Center, spawnPosition) > MaximumSpawnDistance * MaximumSpawnDistance)
                return false;

            float maxWorldX = Main.maxTilesX * 16f + WorldBoundsMargin;
            float maxWorldY = Main.maxTilesY * 16f + WorldBoundsMargin;
            return spawnPosition.X >= -WorldBoundsMargin
                && spawnPosition.X <= maxWorldX
                && spawnPosition.Y >= -WorldBoundsMargin
                && spawnPosition.Y <= maxWorldY;
        }

        private static void ApplyHealthPercentage(NPC npc, int healthPercent)
        {
            if (npc.lifeMax <= 0)
                return;

            int health = (int)((long)npc.lifeMax * healthPercent / 100L);
            npc.life = System.Math.Clamp(health, 1, npc.lifeMax);
        }

        private static void ApplyCondition(NPC npc, DerpyRodCondition condition, int durationSeconds)
        {
            int durationTicks = durationSeconds * 60;
            switch (condition)
            {
                case DerpyRodCondition.Chilled:
                    npc.AddBuff(ModContent.BuffType<Frostburn2>(), durationTicks);
                    break;

                case DerpyRodCondition.Burned:
                    npc.AddBuff(ModContent.BuffType<Burning2>(), durationTicks);
                    break;

                case DerpyRodCondition.Frozen:
                    DerpyRodFrozenSpawns.Queue(npc, durationTicks);
                    break;
            }
        }
    }
}
