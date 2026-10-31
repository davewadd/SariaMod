using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // Supplemental dates for the existing queued platform application, not a
    // second heat attack or a replacement of any gameplay state.
    internal readonly struct TerrainArtworkIdentityEntry
    {
        internal const int WireSize = sizeof(ushort) * 2 + sizeof(int);
        internal readonly ushort X, Y;
        internal readonly int ArtworkStamp;

        internal TerrainArtworkIdentityEntry(int x, int y, int artworkStamp)
        { X = (ushort)x; Y = (ushort)y; ArtworkStamp = artworkStamp; }

        internal static bool ValidCoordinates(int x, int y) => x >= 0 && y >= 0
            && x < Main.maxTilesX && y < Main.maxTilesY && x <= ushort.MaxValue && y <= ushort.MaxValue;

        internal void Write(BinaryWriter writer)
        { writer.Write(X); writer.Write(Y); writer.Write(ArtworkStamp); }

        internal static TerrainArtworkIdentityEntry Read(BinaryReader reader, int expectedFlushStamp)
        {
            var entry = new TerrainArtworkIdentityEntry(reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadInt32());
            if (!ValidCoordinates(entry.X, entry.Y) || unchecked(expectedFlushStamp - entry.ArtworkStamp) < 0)
                throw new InvalidDataException("Invalid terrain artwork identity.");
            return entry;
        }
    }

    public partial class TileHeatManager
    {
        internal static IReadOnlyList<TerrainArtworkIdentityEntry> CapturePlatformArtworkIdentities(
            IReadOnlyList<Point> platformTiles, int expectedFlushStamp)
        {
            if (Main.netMode != NetmodeID.Server || heatedTiles == null || platformTiles == null)
                return Array.Empty<TerrainArtworkIdentityEntry>();
            List<TerrainArtworkIdentityEntry> entries = null;
            HashSet<(int x, int y)> seen = null;
            int count = Math.Min(platformTiles.Count, MaxBeamPlatformBatchTiles);
            // Match ordinary platform spread: at most 4096 * 13 * 7 probes.
            // Matching dates need neither a result record nor a deduplication key.
            for (int i = 0; i < count; i++)
            {
                Point center = platformTiles[i];
                if (!TerrainArtworkIdentityEntry.ValidCoordinates(center.X, center.Y)) continue;
                for (int dy = -3; dy <= 3; dy++)
                for (int dx = -6; dx <= 6; dx++)
                {
                    int x = center.X + dx, y = center.Y + dy;
                    if (!TerrainArtworkIdentityEntry.ValidCoordinates(x, y)
                        || !heatedTiles.TryGetValue((x, y), out TileHeatData heat)
                        || heat.ArtworkStamp == expectedFlushStamp) continue;
                    seen ??= new HashSet<(int x, int y)>();
                    if (!seen.Add((x, y))) continue;
                    entries ??= new List<TerrainArtworkIdentityEntry>();
                    entries.Add(new TerrainArtworkIdentityEntry(x, y, heat.ArtworkStamp));
                }
            }
            return (IReadOnlyList<TerrainArtworkIdentityEntry>)entries ?? Array.Empty<TerrainArtworkIdentityEntry>();
        }

        internal static void ApplyTerrainArtworkIdentity(TerrainArtworkIdentityEntry entry, int expectedFlushStamp)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || heatedTiles == null
                || !TerrainArtworkIdentityEntry.ValidCoordinates(entry.X, entry.Y)) return;
            var key = ((int)entry.X, (int)entry.Y);
            if (!heatedTiles.TryGetValue(key, out TileHeatData heat) || heat.ArtworkStamp != expectedFlushStamp) return;
            heat.ArtworkStamp = entry.ArtworkStamp;
            heatedTiles[key] = heat;
        }
    }

    public static partial class TileHeatNetworking
    {
        internal const byte SubType_TerrainArtworkIdentity = 7;
        internal const int TerrainArtworkIdentityBatchSize = 256;

        // Call only after the matching ordinary platform packet has been sent.
        // Both packets use the same expectedFlushStamp, preserving stream order.
        internal static void SendPlatformArtworkIdentities(IReadOnlyList<Point> platformTiles, int expectedFlushStamp)
        {
            if (Main.netMode != NetmodeID.Server) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            IReadOnlyList<TerrainArtworkIdentityEntry> entries =
                TileHeatManager.CapturePlatformArtworkIdentities(platformTiles, expectedFlushStamp);
            for (int offset = 0; offset < entries.Count; offset += TerrainArtworkIdentityBatchSize)
            {
                int count = Math.Min(TerrainArtworkIdentityBatchSize, entries.Count - offset);
                ModPacket packet = SariaMod.Instance.GetPacket();
                packet.Write(PacketId);
                packet.Write(SubType_TerrainArtworkIdentity);
                WriteTerrainArtworkIdentityBatch(packet, expectedFlushStamp, entries, offset, count);
                NetworkProfiler.RecordSend(PacketId, packet);
                packet.Send();
            }
        }

        internal static void WriteTerrainArtworkIdentityBatch(BinaryWriter writer, int expectedFlushStamp,
            IReadOnlyList<TerrainArtworkIdentityEntry> entries, int offset, int count)
        {
            if (entries == null || offset < 0 || count < 0 || count > TerrainArtworkIdentityBatchSize
                || offset > entries.Count - count) throw new ArgumentOutOfRangeException(nameof(count));
            writer.Write(expectedFlushStamp);
            writer.Write((ushort)count);
            for (int i = 0; i < count; i++) entries[offset + i].Write(writer);
        }

        internal static void ReceivePlatformArtworkIdentities(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            try
            {
                if (!HasRemainingBytes(reader, sizeof(int) + sizeof(ushort)))
                    throw new InvalidDataException("Truncated terrain artwork identity header.");
                int expectedFlushStamp = reader.ReadInt32();
                int count = reader.ReadUInt16();
                if (count > TerrainArtworkIdentityBatchSize
                    || !HasRemainingBytes(reader, count * TerrainArtworkIdentityEntry.WireSize))
                    throw new InvalidDataException("Invalid terrain artwork identity batch length.");
                // The complete small packet must validate before any date changes.
                Span<TerrainArtworkIdentityEntry> entries = stackalloc TerrainArtworkIdentityEntry[count];
                for (int i = 0; i < count; i++) entries[i] = TerrainArtworkIdentityEntry.Read(reader, expectedFlushStamp);
                for (int i = 0; i < count; i++) TileHeatManager.ApplyTerrainArtworkIdentity(entries[i], expectedFlushStamp);
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                SariaDebug.LogSilent("TileHeatSync", $"Rejected terrain artwork identity batch: {exception.Message}");
            }
        }
    }
}
