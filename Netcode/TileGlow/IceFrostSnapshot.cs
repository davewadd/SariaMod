using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // A snapshot carries ages, not machine-local ticks or a replayed attack.
    // WallType zero denotes a foreground tile. Visual caches stay client-local.
    internal readonly struct FrostSnapshotEntry
    {
        internal const int WireSize = 32;
        internal readonly ushort X, Y, WallType;
        internal readonly TileGlowData Glow;

        internal FrostSnapshotEntry(int x, int y, ushort wallType, TileGlowData glow)
        {
            X = (ushort)x;
            Y = (ushort)y;
            WallType = wallType;
            Glow = glow;
        }

        internal void Write(BinaryWriter writer, int tick)
        {
            writer.Write(X);
            writer.Write(Y);
            writer.Write(WallType);
            writer.Write(Math.Max(0, tick - Glow.StartTick));
            writer.Write(Glow.Duration);
            writer.Write(Glow.DistanceFromCenter);
            writer.Write(Glow.MaxRadius);
            writer.Write((short)(Glow.PressureFading ? Math.Clamp(tick - Glow.PressureFadeStartTick,
                0, TileGlowData.PressureFadeTicks + TileGlowData.PressureFadeTailTicks) : -1));
            writer.Write(Glow.Intensity);
            writer.Write(Glow.ArtworkStamp);
        }

        internal static FrostSnapshotEntry Read(BinaryReader reader, int tick)
        {
            int x = reader.ReadUInt16(), y = reader.ReadUInt16();
            ushort wallType = reader.ReadUInt16();
            int age = reader.ReadInt32(), duration = reader.ReadInt32();
            float distance = reader.ReadSingle(), radius = reader.ReadSingle();
            int pressureAge = reader.ReadInt16();
            float intensity = reader.ReadSingle();
            int artworkStamp = reader.ReadInt32();
            if (x >= Main.maxTilesX || y >= Main.maxTilesY || duration <= 0 || age < 0 || age > duration
                || !float.IsFinite(distance) || distance < 0f || !float.IsFinite(radius) || radius < 0f
                || radius > TileGlowManager.MaximumApplicationRadius
                || pressureAge < -1 || pressureAge > TileGlowData.PressureFadeTicks + TileGlowData.PressureFadeTailTicks
                || !float.IsFinite(intensity) || intensity < 0f || intensity > 1f)
                throw new InvalidDataException("Invalid frost snapshot entry.");
            var glow = new TileGlowData(unchecked(tick - age), duration, distance, radius)
                { Intensity = intensity, ArtworkStamp = artworkStamp };
            if (pressureAge >= 0) glow.BeginPressureFade(unchecked(tick - pressureAge));
            return new FrostSnapshotEntry(x, y, wallType, glow);
        }
    }

    public partial class TileGlowManager
    {
        private static int lastServerFrostTick = int.MinValue;

        private static bool IsFrostSectionLoaded(int x, int y) =>
            Main.netMode != NetmodeID.MultiplayerClient || Main.sectionManager == null
                || (Main.sectionManager.TileLoaded(x, y) && ThermalSectionSync.IsReady(x, y));

        // Only the existing capped state and retirement clocks run on the server.
        // No viewport work, draw caches, particles, fog, lighting or breath scans.
        internal static void UpdateServerFrostState(bool force = false)
        {
            if (Main.netMode != NetmodeID.Server) return;
            int tick = (int)Main.GameUpdateCount;
            if (!force && lastServerFrostTick != int.MinValue
                && (long)tick - lastServerFrostTick >= 0 && (long)tick - lastServerFrostTick < 30) return;
            lastServerFrostTick = tick;
            tilesToRemove.Clear();
            foreach (var entry in glowingTiles)
                if (entry.Value.IsExpired(tick) || !EligibleTile(entry.Key.x, entry.Key.y))
                    tilesToRemove.Add(entry.Key);
            foreach (var key in tilesToRemove) glowingTiles.Remove(key);
            wallsToRemove.Clear();
            foreach (var entry in wallGlows)
                if (entry.Value.Glow.IsExpired(tick)
                    || !EligibleWall(entry.Key.x, entry.Key.y, out ushort type) || type != entry.Value.WallType)
                    wallsToRemove.Add(entry.Key);
            foreach (var key in wallsToRemove) wallGlows.Remove(key);
            ApplyTileCapacityPressure(tick);
            ApplyWallCapacityPressure(tick);
        }

        internal static List<FrostSnapshotEntry> CaptureFrostSnapshot()
            => CaptureFrostSection(null);

        internal static List<FrostSnapshotEntry> CaptureFrostSection(Microsoft.Xna.Framework.Rectangle? area)
        {
            var entries = new List<FrostSnapshotEntry>();
            if (Main.netMode != NetmodeID.Server) return entries;
            UpdateServerFrostState(force: true);
            entries.Capacity = glowingTiles.Count + wallGlows.Count;
            foreach (var entry in glowingTiles)
                if ((!area.HasValue || area.Value.Contains(entry.Key.x, entry.Key.y)) && GetBuriedDepth(entry.Key.x, entry.Key.y) < 3)
                    entries.Add(new FrostSnapshotEntry(entry.Key.x, entry.Key.y, 0, entry.Value));
            foreach (var entry in wallGlows)
                if (!area.HasValue || area.Value.Contains(entry.Key.x, entry.Key.y))
                    entries.Add(new FrostSnapshotEntry(entry.Key.x, entry.Key.y, entry.Value.WallType, entry.Value.Glow));
            return entries;
        }

        internal static void ImportFrostSnapshot(FrostSnapshotEntry entry)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || !InWorld(entry.X, entry.Y)) return;
            int tick = (int)Main.GameUpdateCount;
            if (entry.Glow.IsExpired(tick)) return;
            var key = ((int)entry.X, (int)entry.Y);
            bool loaded = IsFrostSectionLoaded(entry.X, entry.Y);
            // The server sends this state in order with live thermal attacks.
            // Restore its already reduced strength, without replaying opposition
            // against heat (soft heat and chill can legitimately coexist).
            if (entry.WallType == 0)
            {
                // Do not overwrite a live attack received while the player joined.
                bool exists = glowingTiles.TryGetValue(key, out TileGlowData existing);
                if (exists && !existing.IsExpired(tick)) return;
                if ((!exists && glowingTiles.Count >= MaximumActiveTiles) || (loaded && !EligibleTile(entry.X, entry.Y))) return;
                TileGlowData restored = entry.Glow;
                RememberArtworkFrost(entry.X, entry.Y, false, ref restored, restoring: true);
                glowingTiles[key] = restored;
            }
            else
            {
                bool exists = wallGlows.TryGetValue(key, out WallGlowState existing);
                if (exists && !existing.Glow.IsExpired(tick)) return;
                if ((!exists && wallGlows.Count >= MaximumActiveWalls) || (loaded
                    && (!EligibleWall(entry.X, entry.Y, out ushort type) || type != entry.WallType))) return;
                TileGlowData restored = entry.Glow;
                RememberArtworkFrost(entry.X, entry.Y, true, ref restored, restoring: true);
                wallGlows[key] = new WallGlowState { WallType = entry.WallType, Glow = restored };
            }
        }

        internal static void ReplaceFrostSection(Microsoft.Xna.Framework.Rectangle area, List<FrostSnapshotEntry> entries)
        {
            tilesToRemove.Clear(); wallsToRemove.Clear();
            foreach (var entry in glowingTiles)
                if (area.Contains(entry.Key.x, entry.Key.y)) tilesToRemove.Add(entry.Key);
            foreach (var key in tilesToRemove) glowingTiles.Remove(key);
            foreach (var entry in wallGlows)
                if (area.Contains(entry.Key.x, entry.Key.y)) wallsToRemove.Add(entry.Key);
            foreach (var key in wallsToRemove) wallGlows.Remove(key);
            foreach (var entry in entries) ImportFrostSnapshot(entry);
        }
    }
}
