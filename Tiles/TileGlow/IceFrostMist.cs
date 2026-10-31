using System;
using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        internal const int MaximumFogSources = 512;
        internal static int FogDrawCount;
        internal struct FogSource
        {
            public int TileIndex;
            public int X, Y;
            public Vector2 Position;
            public float Weight, Rotation;
            public Vector4 Color;
        }
        private static List<FogSource> fogSources = new(MaximumFogSources);
        private static List<FogSource> previousFogSources = new(MaximumFogSources);
        private static readonly Dictionary<(int x, int y), int> fogBins = new(MaximumFogSources);
        internal static IReadOnlyList<FogSource> FogSources => fogSources;
        internal static IReadOnlyList<FogSource> PreviousFogSources => previousFogSources;

        private static Vector2 GetFogOffset(int x, int y)
        {
            Vector2 normal = Vector2.Zero, fallback = Vector2.Zero;
            for (int side = 0; side < 4; side++)
            {
                Vector2 direction = side == 0 ? -Vector2.UnitY : side == 1 ? -Vector2.UnitX
                    : side == 2 ? Vector2.UnitX : Vector2.UnitY;
                if (BlocksFrost(x + (int)direction.X, y + (int)direction.Y)) continue;
                normal += direction;
                if (fallback == Vector2.Zero) fallback = direction;
            }
            if (normal == Vector2.Zero) normal = fallback;
            return normal == Vector2.Zero ? Vector2.Zero : Vector2.Normalize(normal) * 12f;
        }

        private static void CacheFogSources(int previousSampleTick)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostMistCache);
            (previousFogSources, fogSources) = (fogSources, previousFogSources);
            if (previousSampleTick == int.MinValue || (int)Main.GameUpdateCount - previousSampleTick > VisualUpdateInterval * 2)
                previousFogSources.Clear();
            fogSources.Clear(); fogBins.Clear();
            for (int i = 0; i < visibleTiles.Count && fogSources.Count < MaximumFogSources; i++)
            {
                FrostDrawTile tile = visibleTiles[i];
                if (tile.Depth != 0 || tile.Fringe) continue;
                AddFogSource(tile.X, tile.Y, i, tile.FogOffset, tile.Current, tile.CurrentCrest);
            }
            foreach (var entry in visibleWallGlows)
            {
                if (fogSources.Count >= MaximumFogSources) break;
                WallDrawSample wall = entry.Value;
                AddFogSource(entry.Key.x, entry.Key.y, -1, Vector2.Zero,
                    new Vector4(wall.CurrentStrength), wall.CurrentCrest);
            }
            for (int i = 0; i < fogSources.Count; i++)
            {
                FogSource source = fogSources[i];
                int overlaps = 0, bx = source.X >> 2, by = source.Y >> 2;
                // Two 48px-radius puffs can share a pixel only within96px. Every
                // contributor counts all other contributors in its denominator,
                // so their summed weights at any pixel are <=1, even at corners.
                // 64px bins plus <=12px offsets: bins three apart cannot
                // overlap. Two independently normalized fields crossfade safely.
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (fogBins.TryGetValue((bx + dx, by + dy), out int other)
                        && Vector2.DistanceSquared(source.Position, fogSources[other].Position) <= 96f * 96f)
                        overlaps++;
                source.Weight = 1f / Math.Max(1, overlaps);
                source.Color *= source.Weight;
                fogSources[i] = source;
            }
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.SetCounter(PerformanceCounter.FrostMistSources, fogSources.Count);
        }

        private static void AddFogSource(int x, int y, int tileIndex, Vector2 offset, Vector4 visual, float crest)
        {
            var bin = (x >> 2, y >> 2);
            if (fogBins.ContainsKey(bin)) return;
            fogBins[bin] = fogSources.Count;
            fogSources.Add(new FogSource { X = x, Y = y, TileIndex = tileIndex,
                Position = new Vector2(x * 16f + 8f, y * 16f + 8f) + offset,
                Color = new Vector4(FrostWave.FrostColor(visual, crest), visual.W)
                    * (FrostWave.HazeStrength(crest) * FrostWave.HazeDensity(x, y)),
                Rotation = ((x * 17 + y * 31) & 3) * MathHelper.PiOver2 });
        }

        private static void ClearFogSources()
        {
            fogSources.Clear(); previousFogSources.Clear(); fogBins.Clear(); FogDrawCount = 0;
            PerformanceProfiler.SetCounter(PerformanceCounter.FrostMistSources, 0);
        }
    }
}
