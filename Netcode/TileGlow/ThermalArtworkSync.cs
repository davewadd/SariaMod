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
    // These records contain presentation history only. Their dates are server
    // artwork dates, never locally rebased gameplay ages or new attacks.
    internal readonly struct HeatArtworkSnapshotEntry
    {
        internal const int WireSize = 20;
        internal readonly int X, Y, Tick, NewestTick;
        internal readonly float Strength, NewestStrength;

        internal HeatArtworkSnapshotEntry(int x, int y, int tick, float strength, int newestTick, float newestStrength)
        {
            X = x; Y = y; Tick = tick; Strength = strength;
            NewestTick = newestTick; NewestStrength = newestStrength;
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write((ushort)X); writer.Write((ushort)Y);
            writer.Write(Tick); writer.Write(Strength);
            writer.Write(NewestTick); writer.Write(NewestStrength);
        }

        internal static HeatArtworkSnapshotEntry Read(BinaryReader reader, int anchor)
        {
            var entry = new HeatArtworkSnapshotEntry(reader.ReadUInt16(), reader.ReadUInt16(),
                reader.ReadInt32(), reader.ReadSingle(), reader.ReadInt32(), reader.ReadSingle());
            // Coarse cells are two tiles wide. The strongest contribution may
            // already be fading out while the weaker newest one remains alive.
            int newestAge = unchecked(anchor - entry.NewestTick);
            if (entry.X >= (Main.maxTilesX + 1) / 2 || entry.Y >= (Main.maxTilesY + 1) / 2
                || !ThermalArtworkSync.ValidStrength(entry.Strength)
                || !ThermalArtworkSync.ValidStrength(entry.NewestStrength)
                || !ThermalArtworkSync.ValidPastTick(entry.Tick, anchor)
                || newestAge < 0 || newestAge >= TileHeatManager.DefaultHeatDuration
                || unchecked(entry.NewestTick - entry.Tick) < 0)
                throw new InvalidDataException("Invalid heat artwork record.");
            return entry;
        }
    }

    internal readonly struct FrostArtworkSnapshotEntry
    {
        internal const int WireSize = 17;
        internal readonly int X, Y, Tick, Expiry;
        internal readonly bool Wall;
        internal readonly float Suppression;

        internal FrostArtworkSnapshotEntry(int x, int y, bool wall, int tick, int expiry, float suppression)
        { X = x; Y = y; Wall = wall; Tick = tick; Expiry = expiry; Suppression = suppression; }

        internal void Write(BinaryWriter writer)
        {
            writer.Write((ushort)X); writer.Write((ushort)Y); writer.Write(Wall);
            writer.Write(Tick); writer.Write(Expiry); writer.Write(Suppression);
        }

        internal static FrostArtworkSnapshotEntry Read(BinaryReader reader, int anchor)
        {
            int x = reader.ReadUInt16(), y = reader.ReadUInt16();
            byte layer = reader.ReadByte();
            var entry = new FrostArtworkSnapshotEntry(x, y, layer == 1,
                reader.ReadInt32(), reader.ReadInt32(), reader.ReadSingle());
            int lifetime = unchecked(entry.Expiry - entry.Tick);
            if (x >= Main.maxTilesX || y >= Main.maxTilesY || layer > 1
                || !ThermalArtworkSync.ValidStrength(entry.Suppression)
                || !ThermalArtworkSync.ValidPastTick(entry.Tick, anchor)
                || lifetime <= 0
                || unchecked(entry.Expiry - anchor) < 0)
                throw new InvalidDataException("Invalid frost artwork record.");
            return entry;
        }
    }

    internal static class ThermalArtworkSync
    {
        internal const byte SubType = 6;
        internal const byte Begin = 0, HeatBatch = 1, ColdBatch = 2, End = 3, DeltaHeat = 4, DeltaCold = 5;
        internal const int MaximumHeatRecords = 8192, MaximumFrostRecords = 16384, BatchSize = 128;
        internal const int MaximumDeltaBatches = 8;
        internal const int SnapshotTimeoutTicks = 600;

        // After packet 255/subtype 6, every message starts with kind (byte),
        // revision (UInt64), server anchor (Int32). Begin adds two UInt16 counts;
        // batches add a UInt16 count followed by fixed-size records; End adds
        // nothing. Snapshot batches share the Begin revision and anchor.
        private static ulong serverRevision, greatestSnapshotStarted;
        private static readonly HashSet<(int x, int y)> dirtyHeat = new();
        private static readonly HashSet<(int x, int y, bool wall)> dirtyFrost = new();
        private static readonly Queue<(int x, int y)> heatQueue = new();
        private static readonly Queue<(int x, int y, bool wall)> frostQueue = new();
        private static bool heatOverflow, frostOverflow;
        private static bool sendHeatNext = true;
        private static readonly List<HeatArtworkSnapshotEntry> deltaHeat = new();
        private static readonly List<FrostArtworkSnapshotEntry> deltaFrost = new();

        private readonly struct ReceivedRevision
        {
            internal readonly ulong Revision;
            internal readonly int Expiry;
            internal ReceivedRevision(ulong revision, int expiry) { Revision = revision; Expiry = expiry; }
        }

        // Revision retention is bounded by the same caps and canonical expiry
        // as the records themselves. No dictionary grows with world/session age.
        private static readonly Dictionary<(int x, int y), ReceivedRevision> heatRevisions = new();
        private static readonly Dictionary<(int x, int y, bool wall), ReceivedRevision> frostRevisions = new();
        private static readonly List<(int x, int y)> expiredHeatRevisions = new();
        private static readonly List<(int x, int y, bool wall)> expiredFrostRevisions = new();

        private sealed class SnapshotTransfer
        {
            internal readonly ulong Revision;
            internal readonly int Anchor, Started, ExpectedHeat, ExpectedFrost;
            internal readonly Dictionary<(int x, int y), HeatArtworkSnapshotEntry> Heat = new();
            internal readonly Dictionary<(int x, int y, bool wall), FrostArtworkSnapshotEntry> Frost = new();

            internal SnapshotTransfer(ulong revision, int anchor, int heat, int frost)
            {
                Revision = revision; Anchor = anchor; ExpectedHeat = heat; ExpectedFrost = frost;
                Started = (int)Main.GameUpdateCount;
            }
        }

        private static SnapshotTransfer staging;

        internal static bool ValidStrength(float value) => float.IsFinite(value) && value >= 0f && value <= 1f;
        internal static bool ValidPastTick(int tick, int anchor)
        {
            // Preserve custom positive durations instead of imposing a new
            // visual lifetime limit. Signed differences reject future dates and
            // spans outside the existing 32-bit clock's unambiguous range.
            int age = unchecked(anchor - tick);
            return age >= 0;
        }

        internal static void MarkHeatDirty(int x, int y)
        {
            if (Main.netMode != NetmodeID.Server) return;
            if (dirtyHeat.Contains((x, y))) return;
            if (dirtyHeat.Count < MaximumHeatRecords) { dirtyHeat.Add((x, y)); heatQueue.Enqueue((x, y)); }
            else heatOverflow = true;
        }

        internal static void MarkFrostDirty(int x, int y, bool wall)
        {
            if (Main.netMode != NetmodeID.Server) return;
            if (dirtyFrost.Contains((x, y, wall))) return;
            if (dirtyFrost.Count < MaximumFrostRecords) { dirtyFrost.Add((x, y, wall)); frostQueue.Enqueue((x, y, wall)); }
            else frostOverflow = true;
        }

        internal static void SendSnapshotToClient(int who, Rectangle? area = null)
        {
            if (Main.netMode != NetmodeID.Server) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            List<HeatArtworkSnapshotEntry> heat = TileHeatManager.CaptureArtworkHistory(area);
            List<FrostArtworkSnapshotEntry> frost = TileGlowManager.CaptureArtworkFrost(area);
            if (heat.Count > MaximumHeatRecords || frost.Count > MaximumFrostRecords)
            {
                SariaDebug.LogSilent("TileHeatSync", "Skipped artwork snapshot exceeding the presentation history caps.");
                return;
            }
            ulong revision = ++serverRevision;
            int anchor = ThermalArtworkClock.Now;
            ModPacket begin = Packet(Begin, revision, anchor);
            begin.Write((ushort)heat.Count); begin.Write((ushort)frost.Count); Send(begin, who);
            SendHeatBatches(heat, HeatBatch, revision, anchor, who);
            SendFrostBatches(frost, ColdBatch, revision, anchor, who);
            Send(Packet(End, revision, anchor), who);
            SariaDebug.LogSilent("TileHeatSync", $"Sent artwork snapshot {revision}: {heat.Count} heat, {frost.Count} frost records to player {who}.");
        }

        // Call on the existing twelve-tick maintenance cadence, including on
        // clients so an abandoned transfer is released without further traffic.
        internal static void FlushDeltas()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) { ExpireTransfer(); return; }
            if (Main.netMode != NetmodeID.Server || (dirtyHeat.Count == 0 && dirtyFrost.Count == 0
                && !heatOverflow && !frostOverflow)) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            ReconcileOverflow();
            // Expiry needs no remove packet: every client owns the exact same
            // expiration date, including for unloaded terrain and off-camera art.
            ulong revision = ++serverRevision;
            int anchor = ThermalArtworkClock.Now;
            for (int batch = 0; batch < MaximumDeltaBatches && CollectNextDeltaBatch(out bool heat); batch++)
            {
                if (heat) SendHeatBatches(deltaHeat, DeltaHeat, revision, anchor, -1);
                else SendFrostBatches(deltaFrost, DeltaCold, revision, anchor, -1);
            }
            deltaHeat.Clear(); deltaFrost.Clear();
        }

        private static void ReconcileOverflow()
        {
            // An expired queued key can briefly occupy a slot needed by a new
            // canonical record. Rebuild keys only on that rare overflow, never
            // send a complete snapshot as a recurring live update. All remaining
            // records still drain through the normal bounded, fair queue.
            if (heatOverflow)
            {
                heatQueue.Clear(); dirtyHeat.Clear(); heatOverflow = false;
                foreach (var entry in TileHeatManager.CaptureArtworkHistory()) MarkHeatDirty(entry.X, entry.Y);
            }
            if (frostOverflow)
            {
                frostQueue.Clear(); dirtyFrost.Clear(); frostOverflow = false;
                foreach (var entry in TileGlowManager.CaptureArtworkFrost()) MarkFrostDirty(entry.X, entry.Y, entry.Wall);
            }
        }

        private static bool CollectNextDeltaBatch(out bool heat)
        {
            deltaHeat.Clear(); deltaFrost.Clear();
            heat = heatQueue.Count > 0 && (sendHeatNext || frostQueue.Count == 0);
            if (heatQueue.Count == 0 && frostQueue.Count == 0) return false;
            sendHeatNext = !heat;
            // Bound examined keys too, so a backlog of expired records cannot
            // create an unbounded cleanup spike in one update.
            for (int i = 0; i < BatchSize; i++)
            {
                if (heat)
                {
                    if (heatQueue.Count == 0) break;
                    var key = heatQueue.Dequeue(); dirtyHeat.Remove(key);
                    if (TileHeatManager.TryGetArtworkHistory(key.x, key.y, out var entry)) deltaHeat.Add(entry);
                }
                else
                {
                    if (frostQueue.Count == 0) break;
                    var key = frostQueue.Dequeue(); dirtyFrost.Remove(key);
                    if (TileGlowManager.TryGetArtworkFrost(key.x, key.y, key.wall, out var entry)) deltaFrost.Add(entry);
                }
            }
            return true;
        }

        private static ModPacket Packet(byte kind, ulong revision, int anchor)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(TileHeatNetworking.PacketId); packet.Write(SubType);
            WriteHeader(packet, kind, revision, anchor);
            return packet;
        }

        internal static void WriteHeader(BinaryWriter writer, byte kind, ulong revision, int anchor)
        { writer.Write(kind); writer.Write(revision); writer.Write(anchor); }

        private static void Send(ModPacket packet, int who)
        { NetworkProfiler.RecordSend(TileHeatNetworking.PacketId, packet); packet.Send(who); }

        private static void SendHeatBatches(List<HeatArtworkSnapshotEntry> entries, byte kind, ulong revision, int anchor, int who)
        {
            for (int offset = 0; offset < entries.Count; offset += BatchSize)
            {
                ModPacket packet = Packet(kind, revision, anchor);
                int count = Math.Min(BatchSize, entries.Count - offset); packet.Write((ushort)count);
                for (int i = 0; i < count; i++) entries[offset + i].Write(packet);
                Send(packet, who);
            }
        }

        private static void SendFrostBatches(List<FrostArtworkSnapshotEntry> entries, byte kind, ulong revision, int anchor, int who)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            for (int offset = 0; offset < entries.Count; offset += BatchSize)
            {
                ModPacket packet = Packet(kind, revision, anchor);
                int count = Math.Min(BatchSize, entries.Count - offset); packet.Write((ushort)count);
                for (int i = 0; i < count; i++) entries[offset + i].Write(packet);
                Send(packet, who);
            }
        }

        internal static void Handle(BinaryReader reader)
        {
            // This guard must precede even the first read. No client may write
            // appearance records into the server or relay them to other players.
            if (Main.netMode != NetmodeID.MultiplayerClient) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatArtworkPersistence);
            ExpireTransfer();
            byte kind = byte.MaxValue; ulong revision = 0;
            try
            {
                kind = reader.ReadByte(); revision = reader.ReadUInt64(); int anchor = reader.ReadInt32();
                if (kind > DeltaCold || revision == 0) throw new InvalidDataException("Invalid artwork header.");
                switch (kind)
                {
                    case Begin:
                        int heatCount = reader.ReadUInt16(), frostCount = reader.ReadUInt16();
                        if (heatCount > MaximumHeatRecords || frostCount > MaximumFrostRecords)
                            throw new InvalidDataException("Artwork snapshot exceeds history caps.");
                        if (revision <= greatestSnapshotStarted) return;
                        greatestSnapshotStarted = revision;
                        staging = new SnapshotTransfer(revision, anchor, heatCount, frostCount);
                        break;
                    case HeatBatch:
                    case DeltaHeat:
                        HeatArtworkSnapshotEntry[] heat = ReadHeatBatch(reader, anchor);
                        if (kind == DeltaHeat) ApplyHeatDelta(heat, revision, anchor);
                        else StageHeat(heat, revision, anchor);
                        break;
                    case ColdBatch:
                    case DeltaCold:
                        FrostArtworkSnapshotEntry[] frost = ReadFrostBatch(reader, anchor);
                        if (kind == DeltaCold) ApplyFrostDelta(frost, revision, anchor);
                        else StageFrost(frost, revision, anchor);
                        break;
                    case End:
                        CommitSnapshot(revision, anchor);
                        break;
                }
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                if (kind != DeltaHeat && kind != DeltaCold && (revision == 0 || staging?.Revision == revision)) staging = null;
                SariaDebug.LogSilent("TileHeatSync", $"Rejected artwork message {kind}/{revision}: {exception.Message}");
            }
        }

        private static int ReadCount(BinaryReader reader, int size)
        {
            int count = reader.ReadUInt16();
            if (count > BatchSize || (reader.BaseStream.CanSeek && reader.BaseStream.Length - reader.BaseStream.Position < (long)count * size))
                throw new InvalidDataException("Invalid artwork batch length.");
            return count;
        }

        private static HeatArtworkSnapshotEntry[] ReadHeatBatch(BinaryReader reader, int anchor)
        {
            var entries = new HeatArtworkSnapshotEntry[ReadCount(reader, HeatArtworkSnapshotEntry.WireSize)];
            var keys = new HashSet<(int, int)>();
            for (int i = 0; i < entries.Length; i++)
            {
                entries[i] = HeatArtworkSnapshotEntry.Read(reader, anchor);
                if (!keys.Add((entries[i].X, entries[i].Y))) throw new InvalidDataException("Duplicate heat artwork record.");
            }
            return entries;
        }

        private static FrostArtworkSnapshotEntry[] ReadFrostBatch(BinaryReader reader, int anchor)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            var entries = new FrostArtworkSnapshotEntry[ReadCount(reader, FrostArtworkSnapshotEntry.WireSize)];
            var keys = new HashSet<(int, int, bool)>();
            for (int i = 0; i < entries.Length; i++)
            {
                entries[i] = FrostArtworkSnapshotEntry.Read(reader, anchor);
                if (!keys.Add((entries[i].X, entries[i].Y, entries[i].Wall))) throw new InvalidDataException("Duplicate frost artwork record.");
            }
            return entries;
        }

        private static bool IsStaging(ulong revision, int anchor)
        {
            if (staging == null || staging.Revision != revision) return false;
            if (staging.Anchor != anchor) throw new InvalidDataException("Artwork snapshot anchor changed during transfer.");
            return true;
        }

        private static void StageHeat(HeatArtworkSnapshotEntry[] entries, ulong revision, int anchor)
        {
            if (!IsStaging(revision, anchor)) return;
            if (staging.Heat.Count + entries.Length > staging.ExpectedHeat)
                throw new InvalidDataException("Unexpected heat artwork record count.");
            foreach (var entry in entries)
                if (staging.Heat.ContainsKey((entry.X, entry.Y))) throw new InvalidDataException("Duplicate staged heat artwork.");
            foreach (var entry in entries) staging.Heat.Add((entry.X, entry.Y), entry);
        }

        private static void StageFrost(FrostArtworkSnapshotEntry[] entries, ulong revision, int anchor)
        {
            if (!IsStaging(revision, anchor)) return;
            if (staging.Frost.Count + entries.Length > staging.ExpectedFrost)
                throw new InvalidDataException("Unexpected frost artwork record count.");
            foreach (var entry in entries)
                if (staging.Frost.ContainsKey((entry.X, entry.Y, entry.Wall))) throw new InvalidDataException("Duplicate staged frost artwork.");
            foreach (var entry in entries) staging.Frost.Add((entry.X, entry.Y, entry.Wall), entry);
        }

        private static void CommitSnapshot(ulong revision, int anchor)
        {
            if (!IsStaging(revision, anchor)) return;
            if (staging.Heat.Count != staging.ExpectedHeat || staging.Frost.Count != staging.ExpectedFrost)
                throw new InvalidDataException("Incomplete artwork snapshot.");
            ThermalArtworkClock.Synchronize(anchor);
            PruneRevisions();
            var heat = SelectHeat(staging.Heat.Values, revision);
            var frost = SelectFrost(staging.Frost.Values, revision);
            EnsureCapacity(heat, frost);
            // All counts, duplicate checks, dates, and capacities are validated
            // before either layer is published. Newer deltas are selected out.
            ImportHeat(heat, revision);
            ImportFrost(frost, revision);
            staging = null;
            SariaDebug.LogSilent("TileHeatSync", $"Restored artwork snapshot {revision}: {heat.Count} heat, {frost.Count} frost records.");
        }

        private static List<HeatArtworkSnapshotEntry> SelectHeat(IEnumerable<HeatArtworkSnapshotEntry> entries, ulong revision)
        {
            var selected = new List<HeatArtworkSnapshotEntry>(); int now = ThermalArtworkClock.Now;
            foreach (var entry in entries)
                if (unchecked(now - entry.NewestTick) < TileHeatManager.DefaultHeatDuration
                    && (!heatRevisions.TryGetValue((entry.X, entry.Y), out var applied) || revision > applied.Revision)) selected.Add(entry);
            return selected;
        }

        private static List<FrostArtworkSnapshotEntry> SelectFrost(IEnumerable<FrostArtworkSnapshotEntry> entries, ulong revision)
        {
            var selected = new List<FrostArtworkSnapshotEntry>(); int now = ThermalArtworkClock.Now;
            foreach (var entry in entries)
                if (unchecked(entry.Expiry - now) >= 0
                    && (!frostRevisions.TryGetValue((entry.X, entry.Y, entry.Wall), out var applied) || revision > applied.Revision)) selected.Add(entry);
            return selected;
        }

        private static void EnsureCapacity(List<HeatArtworkSnapshotEntry> heat, List<FrostArtworkSnapshotEntry> frost)
        {
            int heatCount = heatRevisions.Count, frostCount = frostRevisions.Count;
            if (heat != null) foreach (var entry in heat) if (!heatRevisions.ContainsKey((entry.X, entry.Y))) heatCount++;
            if (frost != null) foreach (var entry in frost) if (!frostRevisions.ContainsKey((entry.X, entry.Y, entry.Wall))) frostCount++;
            if (heatCount > MaximumHeatRecords || frostCount > MaximumFrostRecords)
                throw new InvalidDataException("Artwork revision history exceeds its bounded capacity.");
        }

        private static void ApplyHeatDelta(HeatArtworkSnapshotEntry[] entries, ulong revision, int anchor)
        {
            ThermalArtworkClock.Synchronize(anchor); PruneRevisions();
            var selected = SelectHeat(entries, revision); EnsureCapacity(selected, null); ImportHeat(selected, revision);
        }

        private static void ApplyFrostDelta(FrostArtworkSnapshotEntry[] entries, ulong revision, int anchor)
        {
            ThermalArtworkClock.Synchronize(anchor); PruneRevisions();
            var selected = SelectFrost(entries, revision); EnsureCapacity(null, selected); ImportFrost(selected, revision);
        }

        private static void ImportHeat(List<HeatArtworkSnapshotEntry> entries, ulong revision)
        {
            TileHeatManager.ImportArtworkHistory(entries);
            foreach (var entry in entries)
                if (TileHeatManager.TryGetArtworkHistory(entry.X, entry.Y, out var accepted)
                    && accepted.Tick == entry.Tick && accepted.Strength == entry.Strength
                    && accepted.NewestTick == entry.NewestTick && accepted.NewestStrength == entry.NewestStrength)
                    heatRevisions[(entry.X, entry.Y)] = new ReceivedRevision(revision,
                        unchecked(entry.NewestTick + TileHeatManager.DefaultHeatDuration));
        }

        private static void ImportFrost(List<FrostArtworkSnapshotEntry> entries, ulong revision)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVisualCache);
            TileGlowManager.ImportArtworkFrost(entries);
            // A newer mechanical frost application can precede its visual
            // delta. Import may correctly decline older metadata or a full
            // canonical cache may decline a key. Neither is an acknowledgement.
            foreach (var entry in entries)
                if (TileGlowManager.TryGetArtworkFrost(entry.X, entry.Y, entry.Wall, out var accepted)
                    && accepted.Tick == entry.Tick && accepted.Expiry == entry.Expiry && accepted.Suppression == entry.Suppression)
                    frostRevisions[(entry.X, entry.Y, entry.Wall)] = new ReceivedRevision(revision, entry.Expiry);
        }

        private static void PruneRevisions()
        {
            int now = ThermalArtworkClock.Now;
            expiredHeatRevisions.Clear(); expiredFrostRevisions.Clear();
            foreach (var entry in heatRevisions) if (unchecked(now - entry.Value.Expiry) >= 0) expiredHeatRevisions.Add(entry.Key);
            foreach (var entry in frostRevisions) if (unchecked(now - entry.Value.Expiry) > 0) expiredFrostRevisions.Add(entry.Key);
            foreach (var key in expiredHeatRevisions) heatRevisions.Remove(key);
            foreach (var key in expiredFrostRevisions) frostRevisions.Remove(key);
        }

        private static void ExpireTransfer()
        {
            if (staging == null || unchecked((int)Main.GameUpdateCount - staging.Started) <= SnapshotTimeoutTicks) return;
            SariaDebug.LogSilent("TileHeatSync", $"Discarded timed-out artwork snapshot {staging.Revision}.");
            staging = null;
        }

        internal static void Clear()
        {
            staging = null; serverRevision = greatestSnapshotStarted = 0;
            dirtyHeat.Clear(); dirtyFrost.Clear(); heatOverflow = frostOverflow = false;
            heatQueue.Clear(); frostQueue.Clear(); sendHeatNext = true;
            deltaHeat.Clear(); deltaFrost.Clear(); heatRevisions.Clear(); frostRevisions.Clear();
            expiredHeatRevisions.Clear(); expiredFrostRevisions.Clear();
        }
    }
}
