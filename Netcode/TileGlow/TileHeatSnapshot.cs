using System;
using System.Collections.Generic;
using System.IO;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // Restore the current field, not an old attack. Age is relative to each
    // machine's clock, and Intensity retains cooling already caused by frost.
    internal readonly struct HeatSnapshotEntry
    {
        internal const int WireSize = 36;
        internal readonly ushort X, Y;
        internal readonly TileHeatData Heat;

        internal HeatSnapshotEntry(int x, int y, TileHeatData heat)
        {
            X = (ushort)x;
            Y = (ushort)y;
            Heat = heat;
        }

        internal void Write(BinaryWriter writer, int tick)
        {
            writer.Write(X);
            writer.Write(Y);
            writer.Write(Math.Max(0, tick - Heat.StartTick));
            writer.Write(Heat.Duration);
            writer.Write(Heat.DistanceFromCenter);
            writer.Write(Heat.MaxRadius);
            writer.Write(Heat.Intensity);
            writer.Write(Heat.Owner);
            writer.Write(Heat.Damage);
            writer.Write(Heat.ArtworkStamp);
        }

        internal static HeatSnapshotEntry Read(BinaryReader reader, int tick)
        {
            int x = reader.ReadUInt16(), y = reader.ReadUInt16();
            int age = reader.ReadInt32(), duration = reader.ReadInt32();
            float distance = reader.ReadSingle(), radius = reader.ReadSingle(), intensity = reader.ReadSingle();
            int owner = reader.ReadInt32(), damage = reader.ReadInt32();
            int artworkStamp = reader.ReadInt32();
            if (x >= Main.maxTilesX || y >= Main.maxTilesY || duration <= 0 || age < 0 || age > duration
                || !float.IsFinite(distance) || distance < 0f || !float.IsFinite(radius) || radius < 0f
                || !float.IsFinite(intensity) || intensity <= 0f || intensity > 1f
                || owner < -1 || owner > Main.maxPlayers || damage < 0)
                throw new InvalidDataException("Invalid heat snapshot entry.");
            var heat = new TileHeatData(unchecked(tick - age), duration, distance, radius, owner, damage)
                { Intensity = intensity, ArtworkStamp = artworkStamp };
            return new HeatSnapshotEntry(x, y, heat);
        }
    }

    public partial class TileHeatManager
    {
        private static bool IsHeatSectionLoaded(int x, int y) =>
            Main.netMode != NetmodeID.MultiplayerClient || Main.sectionManager == null
                || (Main.sectionManager.TileLoaded(x, y) && ThermalSectionSync.IsReady(x, y));

        private static bool IsValidHeatSnapshotTile(int x, int y) =>
            x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY
                && (IsHeatSurfaceTile(Main.tile[x, y]) || IsDoorHeatSurfaceTile(Main.tile[x, y]));

        internal static List<HeatSnapshotEntry> CaptureHeatSnapshot()
            => CaptureHeatSection(null);

        internal static List<HeatSnapshotEntry> CaptureHeatSection(Microsoft.Xna.Framework.Rectangle? area)
        {
            var entries = new List<HeatSnapshotEntry>();
            if (Main.netMode != NetmodeID.Server || heatedTiles == null) return entries;
            int tick = (int)Main.GameUpdateCount;
            foreach (var entry in heatedTiles)
                if ((!area.HasValue || area.Value.Contains(entry.Key.x, entry.Key.y))
                    && GetHeatIntensity(entry.Value, tick) > 0f && IsValidHeatSnapshotTile(entry.Key.x, entry.Key.y))
                    entries.Add(new HeatSnapshotEntry(entry.Key.x, entry.Key.y, entry.Value));
            return entries;
        }

        internal static void ImportHeatSnapshot(HeatSnapshotEntry entry)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || heatedTiles == null
                || entry.X >= Main.maxTilesX || entry.Y >= Main.maxTilesY) return;
            int tick = (int)Main.GameUpdateCount;
            if (GetHeatIntensity(entry.Heat, tick) <= 0f) return;
            var key = ((int)entry.X, (int)entry.Y);
            if (heatedTiles.TryGetValue(key, out TileHeatData existing) && !existing.IsExpired(tick)) return;
            if (IsHeatSectionLoaded(entry.X, entry.Y) && !IsValidHeatSnapshotTile(entry.X, entry.Y)) return;

            // No ApplyHeatDataUpdate: that would reset lifetime and attack the
            // imported frost a second time. Normal updates build the heat visuals.
            heatedTiles[key] = entry.Heat;
        }

        internal static void ReplaceHeatSection(Microsoft.Xna.Framework.Rectangle area, List<HeatSnapshotEntry> entries)
        {
            tilesToRemove.Clear();
            foreach (var entry in heatedTiles)
                if (area.Contains(entry.Key.x, entry.Key.y)) tilesToRemove.Add(entry.Key);
            foreach (var key in tilesToRemove) heatedTiles.Remove(key);
            foreach (var entry in entries) ImportHeatSnapshot(entry);
        }
    }

    public static partial class TileHeatNetworking
    {
        internal const byte SubType_SnapshotBatch = 5;
        internal const int SnapshotBatchSize = 256;

        internal static void SendSnapshotToClient(int toWho, Microsoft.Xna.Framework.Rectangle? area = null)
        {
            if (Main.netMode != NetmodeID.Server) return;
            List<HeatSnapshotEntry> entries = TileHeatManager.CaptureHeatSection(area);
            int tick = (int)Main.GameUpdateCount;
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
            SariaDebug.LogSilent("TileHeatSync", $"Sent {entries.Count} current heated tiles to player {toWho}.");
        }

        internal static void ReceiveSnapshotBatch(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            try
            {
                int count = reader.ReadUInt16();
                if (count > SnapshotBatchSize || !HasRemainingBytes(reader, count * HeatSnapshotEntry.WireSize))
                    throw new InvalidDataException("Invalid heat snapshot batch length.");
                int tick = (int)Main.GameUpdateCount;
                var entries = new HeatSnapshotEntry[count];
                for (int i = 0; i < count; i++) entries[i] = HeatSnapshotEntry.Read(reader, tick);
                if (!ThermalSectionSync.StageHeat(entries))
                    foreach (HeatSnapshotEntry entry in entries) TileHeatManager.ImportHeatSnapshot(entry);
                SariaDebug.LogSilent("TileHeatSync", $"Received {count} current heated tiles.");
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                ThermalSectionSync.RejectTransfer();
                SariaDebug.LogSilent("TileHeatSync", $"Rejected snapshot batch: {exception.Message}");
            }
        }
    }
}
