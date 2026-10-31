using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal static class TestingStaffBarrierNetworking
    {
        public const byte PacketId = 26;

        internal static void SendSpawnRequest(Player player, Vector2 position, Vector2 velocity,
            int damage, float knockback, bool reflectedPreview, int spawnCount = 1)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || player.whoAmI != Main.myPlayer)
                return;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write((byte)(reflectedPreview ? 1 : 0));
            packet.Write(position.X);
            packet.Write(position.Y);
            packet.Write(velocity.X);
            packet.Write(velocity.Y);
            packet.Write(damage);
            packet.Write(knockback);
            packet.Write((ushort)System.Math.Clamp(spawnCount, 1, TestingStaffUISystem.MaximumSpawnCount));
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            if (Main.netMode != NetmodeID.Server || whoAmI < 0 || whoAmI >= Main.maxPlayers)
                return;

            try
            {
                byte mode = reader.ReadByte();
                Vector2 position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                Vector2 velocity = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                int damage = reader.ReadInt32();
                float knockback = reader.ReadSingle();
                int spawnCount = reader.ReadUInt16();
                Player player = Main.player[whoAmI];
                if (player == null || !player.active || player.dead
                    || player.HeldItem.type != ModContent.ItemType<TestingStaff>()
                    || mode > 1 || spawnCount < 1 || spawnCount > TestingStaffUISystem.MaximumSpawnCount
                    || !IsFinite(position) || !IsFinite(velocity)
                    || position.X < -2048f || position.Y < -2048f
                    || position.X > Main.maxTilesX * 16f + 2048f
                    || position.Y > Main.maxTilesY * 16f + 2048f
                    || velocity.LengthSquared() > 10001f
                    || damage < 0 || damage > SariaCombatExtensions.MaximumNetworkSariaDamageScale / 4
                    || !float.IsFinite(knockback) || knockback < 0f || knockback > 1000f)
                    return;

                // Terraria rejects client SyncProjectile packets for hostile types.
                // Spawn the incoming enemy shot on the server, like a native NPC shot.
                spawnCount = TestingStaffUISystem.GetAvailableSpawnCount(spawnCount);
                for (int shot = 0; shot < spawnCount; shot++)
                {
                    int index = Projectile.NewProjectile(new EntitySource_ItemUse(player, player.HeldItem),
                        position, velocity, ModContent.ProjectileType<BarrierTestBolt>(), damage, knockback,
                        mode == 0 ? Main.maxPlayers : whoAmI, mode, 0f);
                    if (index < 0 || index >= Main.maxProjectiles || !Main.projectile[index].active) return;
                    Projectile projectile = Main.projectile[index];
                    projectile.originalDamage = damage;
                    projectile.netUpdate = true;
                    NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, index);
                }
            }
            catch (EndOfStreamException)
            {
                // Ignore incomplete requests without changing the world.
            }
        }

        private static bool IsFinite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
    }
}
