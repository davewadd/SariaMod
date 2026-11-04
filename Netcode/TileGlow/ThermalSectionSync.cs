using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // A live attack may cross terrain that the client has not received yet.
    // Remember section IDs, not attack histories, and fetch their current state
    // once the terrain arrives. This also preserves effects of expired attacks.
    public sealed class ThermalSectionSync : ModSystem
    {
        internal const byte Request = 4, Begin = 5, End = 6;
        private const int SectionWidth = 200, SectionHeight = 150;
        private static readonly HashSet<Point> dirty = new();
        private static readonly List<HeatSnapshotEntry> stagedHeat = new();
        private static readonly List<FrostSnapshotEntry> stagedFrost = new();
        private static Point? requested, staging;
        private static bool rejected;
        private static int requestTick, nextRequestTick;

        private static bool Valid(Point section) => section.X >= 0 && section.Y >= 0
            && section.X * SectionWidth < Main.maxTilesX && section.Y * SectionHeight < Main.maxTilesY;
        private static Rectangle Bounds(Point section) => new(section.X * SectionWidth,
            section.Y * SectionHeight, SectionWidth, SectionHeight);
        private static Point Section(int x, int y) => new(Netplay.GetSectionX(x), Netplay.GetSectionY(y));
        internal static bool IsReady(int x, int y) => !dirty.Contains(Section(x, y));

        internal static Rectangle WorldBounds(Vector2 first, Vector2 last, float margin)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || Main.sectionManager == null
                || Main.maxTilesX <= 0 || Main.maxTilesY <= 0 || !float.IsFinite(margin) || margin < 0f
                || !float.IsFinite(first.X) || !float.IsFinite(first.Y) || !float.IsFinite(last.X) || !float.IsFinite(last.Y))
                return Rectangle.Empty;
            int x = (int)Math.Clamp((Math.Min(first.X, last.X) - margin) / 16f, 0f, Main.maxTilesX - 1);
            int y = (int)Math.Clamp((Math.Min(first.Y, last.Y) - margin) / 16f, 0f, Main.maxTilesY - 1);
            int right = (int)Math.Clamp((Math.Max(first.X, last.X) + margin) / 16f + 1, 0f, Main.maxTilesX);
            int bottom = (int)Math.Clamp((Math.Max(first.Y, last.Y) + margin) / 16f + 1, 0f, Main.maxTilesY);
            return new Rectangle(x, y, Math.Max(1, right - x), Math.Max(1, bottom - y));
        }

        internal static void MarkAffected(Rectangle tiles)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || Main.sectionManager == null) return;
            tiles = Rectangle.Intersect(tiles, new Rectangle(0, 0, Main.maxTilesX, Main.maxTilesY));
            if (tiles.Width <= 0 || tiles.Height <= 0) return;
            Point first = Section(tiles.Left, tiles.Top), last = Section(tiles.Right - 1, tiles.Bottom - 1);
            bool missing = false;
            for (int x = first.X; x <= last.X; x++)
            for (int y = first.Y; y <= last.Y; y++)
                missing |= !Main.sectionManager.TileLoaded(x * SectionWidth, y * SectionHeight);
            if (!missing) return;
            // Neighbor-dependent beam spreading and depth tests can also miss
            // the already loaded side of a section boundary.
            for (int x = first.X; x <= last.X; x++)
            for (int y = first.Y; y <= last.Y; y++) dirty.Add(new Point(x, y));
        }

        public override void PostUpdateEverything()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || Main.gameMenu || Main.sectionManager == null
                || Main.LocalPlayer == null || !Main.LocalPlayer.active) return;
            int tick = (int)Main.GameUpdateCount;
            ExpireRequest(tick);
            if (requested.HasValue || staging.HasValue || dirty.Count == 0 || tick < nextRequestTick || tick % 6 != 0) return;
            Point? nearest = null; float best = float.MaxValue;
            foreach (Point section in dirty)
            {
                if (!Main.sectionManager.TileLoaded(section.X * SectionWidth, section.Y * SectionHeight)) continue;
                float distance = Vector2.DistanceSquared(Main.LocalPlayer.Center,
                    new Vector2((section.X + 0.5f) * SectionWidth * 16f, (section.Y + 0.5f) * SectionHeight * 16f));
                if (distance < best) { best = distance; nearest = section; }
            }
            if (!nearest.HasValue) return;
            requested = nearest; requestTick = tick; nextRequestTick = tick + 30;
            SendControl(Request, nearest.Value);
        }

        private static void SendControl(byte kind, Point section, int toWho = -1)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(TileGlowNetworking.PacketId); packet.Write(kind);
            packet.Write((ushort)section.X); packet.Write((ushort)section.Y);
            NetworkProfiler.RecordSend(TileGlowNetworking.PacketId, packet);
            packet.Send(toWho);
        }

        internal static void Handle(byte kind, BinaryReader reader, int sender)
        {
            try
            {
                Point section = new(reader.ReadUInt16(), reader.ReadUInt16());
                if (!Valid(section)) return;
                if (Main.netMode == NetmodeID.Server && kind == Request)
                {
                    if (sender < 0 || sender >= Main.maxPlayers || Main.player[sender] == null
                        || !Main.player[sender].active
                        || !Main.player[sender].GetModPlayer<IceFrostSyncPlayer>().TryBeginSectionSnapshot()) return;
                    TileHeatManager.FlushHeatBeforeFrost();
                    SendControl(Begin, section, sender);
                    TileHeatNetworking.SendSnapshotToClient(sender, Bounds(section));
                    TileGlowNetworking.SendSnapshotToClient(sender, Bounds(section));
                    SendControl(End, section, sender);
                    // Artwork records do not depend on loaded tile geometry.
                    // Their own validated transaction follows the field commit.
                    ThermalArtworkSync.SendSnapshotToClient(sender, Bounds(section));
                }
                else if (Main.netMode == NetmodeID.MultiplayerClient && kind == Begin)
                {
                    // A delayed response to an expired request still frames a
                    // transaction. Discard it through End, never import its
                    // individual batches as ordinary join snapshots.
                    staging = section; rejected = requested != section;
                    stagedHeat.Clear(); stagedFrost.Clear();
                }
                else if (Main.netMode == NetmodeID.MultiplayerClient && kind == End && staging == section)
                {
                    if (!rejected)
                    {
                        Rectangle area = Bounds(section);
                        TileHeatManager.ReplaceHeatSection(area, stagedHeat);
                        TileGlowManager.ReplaceFrostSection(area, stagedFrost);
                        dirty.Remove(section);
                        SariaDebug.LogSilent("TileHeatSync", $"Restored section {section.X},{section.Y}: {stagedHeat.Count} heat, {stagedFrost.Count} frost entries.");
                    }
                    ResetTransfer();
                }
            }
            catch (IOException) { RejectTransfer(); }
        }

        internal static bool StageHeat(HeatSnapshotEntry[] entries)
        {
            if (!staging.HasValue) return false;
            Rectangle area = Bounds(staging.Value);
            foreach (var entry in entries)
                if (!area.Contains(entry.X, entry.Y)) rejected = true;
            if (stagedHeat.Count + entries.Length > SectionWidth * SectionHeight) rejected = true;
            if (!rejected) stagedHeat.AddRange(entries);
            return true;
        }

        internal static bool StageFrost(FrostSnapshotEntry[] entries)
        {
            if (!staging.HasValue) return false;
            Rectangle area = Bounds(staging.Value);
            foreach (var entry in entries)
                if (!area.Contains(entry.X, entry.Y)) rejected = true;
            // A section holds at most one frost tile and one frost wall per cell.
            if (stagedFrost.Count + entries.Length > 2 * SectionWidth * SectionHeight) rejected = true;
            if (!rejected) stagedFrost.AddRange(entries);
            return true;
        }

        internal static void RejectTransfer() { if (staging.HasValue) rejected = true; }
        private static void ExpireRequest(int tick)
        {
            if (!requested.HasValue || tick - requestTick <= 180) return;
            requested = null;
            if (staging.HasValue)
            {
                rejected = true;
                stagedHeat.Clear(); stagedFrost.Clear();
            }
        }
        private static void ResetTransfer()
        {
            requested = staging = null; stagedHeat.Clear(); stagedFrost.Clear(); rejected = false;
        }
        internal static void Clear() { dirty.Clear(); ResetTransfer(); requestTick = nextRequestTick = 0; }
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
    }
}
