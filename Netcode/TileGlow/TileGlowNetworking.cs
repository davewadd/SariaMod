using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.TileGlow
{
    public static class TileGlowNetworking
    {
        public const byte PacketId = 247;
        
        // Sub-packet types
        private const byte SubType_RadiusGlow = 0;
        private const byte SubType_SingleTile = 1;
        internal const byte SubType_SnapshotRequest = 2;
        internal const byte SubType_SnapshotBatch = 3;
        internal const int SnapshotBatchSize = 256;
        
        /// <summary>
        /// Send a radius glow packet and retain state for later joining clients.
        /// </summary>
        public static void SendRadiusGlowPacket(Vector2 worldCenter, float radius, int duration)
        {
            if (Main.netMode == NetmodeID.Server)
            {
                TileGlowManager.ApplyGlowInRadius(worldCenter, radius, duration);
                ModPacket packet = SariaMod.Instance.GetPacket();
                packet.Write(PacketId);
                packet.Write(SubType_RadiusGlow);
                packet.Write(worldCenter.X);
                packet.Write(worldCenter.Y);
                packet.Write(radius);
                packet.Write(duration);
                packet.Write(ThermalArtworkClock.Now);
                NetworkProfiler.RecordSend(PacketId, packet);
                packet.Send();
            }
        }
        
        /// <summary>
        /// Handle incoming tile glow packets
        /// </summary>
        public static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            byte subType = reader.ReadByte();
            // Frost can now neutralize damaging terrain. Only the server may
            // author applications; clients may request their join snapshot.
            if (Main.netMode == NetmodeID.Server && subType != SubType_SnapshotRequest
                && subType != ThermalSectionSync.Request) return;
            
            switch (subType)
            {
                case ThermalSectionSync.Request:
                case ThermalSectionSync.Begin:
                case ThermalSectionSync.End:
                    ThermalSectionSync.Handle(subType, reader, whoAmI);
                    break;
                case SubType_RadiusGlow:
                    HandleRadiusGlowPacket(reader, whoAmI);
                    break;
                case SubType_SingleTile:
                    HandleSingleTilePacket(reader);
                    break;
                case SubType_SnapshotRequest:
                    if (Main.netMode == NetmodeID.Server && whoAmI >= 0 && whoAmI < Main.maxPlayers
                        && Main.player[whoAmI].active
                        && Main.player[whoAmI].GetModPlayer<IceFrostSyncPlayer>().TryBeginSnapshot())
                    {
                        // One deferred, rate-limited join request restores both
                        // fields, in the same ordered stream as live attacks.
                        TileHeatManager.FlushHeatBeforeFrost();
                        TileHeatNetworking.SendSnapshotToClient(whoAmI);
                        SendSnapshotToClient(whoAmI);
                        ThermalArtworkSync.SendSnapshotToClient(whoAmI);
                    }
                    break;
                case SubType_SnapshotBatch:
                    // A client may request a snapshot, never write the server's field.
                    if (Main.netMode == NetmodeID.MultiplayerClient) ReceiveSnapshotBatch(reader);
                    break;
            }
        }
        
        private static void HandleRadiusGlowPacket(BinaryReader reader, int whoAmI)
        {
            if (!HasRemainingArtworkBytes(reader, sizeof(float) * 3 + sizeof(int) * 2)) return;
            float centerX = reader.ReadSingle();
            float centerY = reader.ReadSingle();
            float radius = reader.ReadSingle();
            int duration = reader.ReadInt32();
            int artworkStamp = reader.ReadInt32();
            
            Vector2 center = new Vector2(centerX, centerY);
            
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                // Client received from server, apply the glow locally
                using var application = ThermalArtworkClock.UseApplicationTick(artworkStamp);
                TileGlowManager.ApplyGlowInRadius(center, radius, duration);
            }
        }
        
        private static void HandleSingleTilePacket(BinaryReader reader)
        {
            if (!HasRemainingArtworkBytes(reader, sizeof(int) * 4 + sizeof(float) * 2)) return;
            int x = reader.ReadInt32();
            int y = reader.ReadInt32();
            float distFromCenter = reader.ReadSingle();
            float maxRadius = reader.ReadSingle();
            int duration = reader.ReadInt32();
            int artworkStamp = reader.ReadInt32();
            
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                using var application = ThermalArtworkClock.UseApplicationTick(artworkStamp);
                TileGlowManager.ApplyGlowToTile(x, y, distFromCenter, maxRadius, duration);
            }
        }

        private static bool HasRemainingArtworkBytes(BinaryReader reader, long requiredByteCount)
        {
            Stream stream = reader?.BaseStream;
            return stream != null && stream.CanSeek && stream.Length - stream.Position >= requiredByteCount;
        }

        internal static void RequestSnapshot()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            packet.Write(SubType_SnapshotRequest);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void SendSnapshotToClient(int toWho, Rectangle? area = null)
        {
            List<FrostSnapshotEntry> entries = TileGlowManager.CaptureFrostSection(area);
            int tick = (int)Main.GameUpdateCount;
            // At most 8192 entry bytes per packet, on join or a dirty-section refresh.
            // Empty fields still get one response for diagnostics.
            for (int offset = 0; offset < Math.Max(1, entries.Count); offset += SnapshotBatchSize)
            {
                int count = Math.Min(SnapshotBatchSize, entries.Count - offset);
                ModPacket packet = SariaMod.Instance.GetPacket();
                packet.Write(PacketId);
                packet.Write(SubType_SnapshotBatch);
                packet.Write((ushort)count);
                for (int i = 0; i < count; i++) entries[offset + i].Write(packet, tick);
                NetworkProfiler.RecordSend(PacketId, packet);
                packet.Send(toWho);
            }
            SariaDebug.LogSilent("IceFrostSync", $"Sent {entries.Count} current tile/wall entries to player {toWho}.");
        }

        internal static void ReceiveSnapshotBatch(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            try
            {
                int count = reader.ReadUInt16();
                // Terraria passes its receive buffer, whose Length can extend
                // beyond this packet. Consume exactly count entries, not the tail.
                if (count > SnapshotBatchSize
                    || reader.BaseStream.Length - reader.BaseStream.Position < count * FrostSnapshotEntry.WireSize)
                    throw new InvalidDataException("Invalid frost snapshot batch length.");
                int tick = (int)Main.GameUpdateCount;
                var entries = new FrostSnapshotEntry[count];
                // Validate the whole small batch before changing any state.
                for (int i = 0; i < count; i++) entries[i] = FrostSnapshotEntry.Read(reader, tick);
                if (!ThermalSectionSync.StageFrost(entries))
                    foreach (FrostSnapshotEntry entry in entries) TileGlowManager.ImportFrostSnapshot(entry);
                SariaDebug.LogSilent("IceFrostSync", $"Received {count} current tile/wall entries.");
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                ThermalSectionSync.RejectTransfer();
                SariaDebug.LogSilent("IceFrostSync", $"Rejected snapshot batch: {exception.Message}");
            }
        }
    }
}
