using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    // Testing Staff test Sarias (Items/Strange/Saria.TestSpawn.cs).
    // The server makes a client-sent projectile belong to the sender, so a test
    // Saria for another player is spawned by that player's own game: the staff
    // user asks the server, the server passes the request to the attached player,
    // and that player's game spawns her as a normal owned projectile.
    internal static class TestSariaNetworking
    {
        public const byte PacketId = 29;

        internal const byte SpawnRequestMessage = 0;   // client to server
        internal const byte SpawnMessage = 1;          // server to the attached player's client
        internal const byte RemoveAllRequestMessage = 2; // client to server
        internal const byte RemoveAllMessage = 3;      // server to every other client

        internal static void RequestSpawn(Vector2 position, TestSariaMode mode, int attachedPlayer)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || attachedPlayer == Main.myPlayer)
            {
                Saria.SpawnLocalTestSaria(position, mode);
                return;
            }

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write(SpawnRequestMessage);
            packet.Write((byte)attachedPlayer);
            packet.Write((byte)mode);
            packet.Write(position.X);
            packet.Write(position.Y);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void RequestRemoveAll()
        {
            Saria.KillLocalTestSarias();
            if (Main.netMode != NetmodeID.MultiplayerClient) return;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write(RemoveAllRequestMessage);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            try
            {
                byte message = reader.ReadByte();
                if (Main.netMode == NetmodeID.Server)
                    HandleOnServer(reader, message, whoAmI);
                else if (Main.netMode == NetmodeID.MultiplayerClient)
                    HandleOnClient(reader, message);
            }
            catch (EndOfStreamException)
            {
                // Ignore incomplete requests without changing the world.
            }
        }

        private static void HandleOnServer(BinaryReader reader, byte message, int whoAmI)
        {
            if (whoAmI < 0 || whoAmI >= Main.maxPlayers || !Main.player[whoAmI].active) return;

            if (message == SpawnRequestMessage)
            {
                int target = reader.ReadByte();
                byte mode = reader.ReadByte();
                Vector2 position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                Player sender = Main.player[whoAmI];
                if (sender.dead || sender.HeldItem.type != ModContent.ItemType<TestingStaff>()
                    || target >= Main.maxPlayers || !Main.player[target].active
                    || !Saria.IsValidTestMode(mode)
                    || !float.IsFinite(position.X) || !float.IsFinite(position.Y)
                    || position.X < 0f || position.Y < 0f
                    || position.X > Main.maxTilesX * 16f || position.Y > Main.maxTilesY * 16f)
                    return;

                ModPacket packet = SariaMod.Instance.GetPacket();
                packet.Write(PacketId);
                packet.Write(SpawnMessage);
                packet.Write(mode);
                packet.Write(position.X);
                packet.Write(position.Y);
                NetworkProfiler.RecordSend(PacketId, packet);
                packet.Send(target);
                return;
            }

            if (message == RemoveAllRequestMessage)
            {
                // The sender already removed its own; each other client removes the ones it owns.
                ModPacket packet = SariaMod.Instance.GetPacket();
                packet.Write(PacketId);
                packet.Write(RemoveAllMessage);
                NetworkProfiler.RecordSend(PacketId, packet);
                packet.Send(-1, whoAmI);
            }
        }

        private static void HandleOnClient(BinaryReader reader, byte message)
        {
            if (message == SpawnMessage)
            {
                byte mode = reader.ReadByte();
                Vector2 position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                if (Saria.IsValidTestMode(mode))
                    Saria.SpawnLocalTestSaria(position, (TestSariaMode)mode);
                return;
            }

            if (message == RemoveAllMessage)
                Saria.KillLocalTestSarias();
        }
    }
}
