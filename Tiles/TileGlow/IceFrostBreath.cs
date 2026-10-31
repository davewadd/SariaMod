using System;
using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        internal const float FrostProximityRadius = 240f;
        private const int BreathBinSize = 256;
        private struct BreathSource
        {
            public Vector2 Position;
            public int Next;
        }

        // Reuse the vignette's six-tick visual samples, including entries beyond
        // the drawing cap. Integer-linked bins avoid per-bin list allocations.
        private static readonly List<BreathSource> breathSources = new(MaximumActiveTiles);
        private static readonly Dictionary<(int x, int y), int> breathBins = new();

        private static void CacheBreathSource(int x, int y, float strength)
        {
            if (strength <= 0f || breathSources.Count >= MaximumActiveTiles) return;
            Vector2 position = new(x * 16f + 8f, y * 16f + 8f);
            var bin = ((int)(position.X / BreathBinSize), (int)(position.Y / BreathBinSize));
            int next = breathBins.TryGetValue(bin, out int head) ? head : -1;
            breathBins[bin] = breathSources.Count;
            breathSources.Add(new BreathSource { Position = position, Next = next });
        }

        internal static bool HasNearbyFrost(Vector2 position)
        {
            if (Main.dedServ || Main.gameMenu || breathSources.Count == 0
                || !float.IsFinite(position.X) || !float.IsFinite(position.Y)) return false;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostBreath);
            int bx = (int)MathF.Floor(position.X / BreathBinSize);
            int by = (int)MathF.Floor(position.Y / BreathBinSize);
            // A 240px neighborhood fits in these nine 256px bins. This checks
            // cached points only, never tiles, geometry, particles or lifetimes.
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (!breathBins.TryGetValue((bx + dx, by + dy), out int index)) continue;
                while (index >= 0)
                {
                    BreathSource source = breathSources[index];
                    if (Vector2.DistanceSquared(position, source.Position) < FrostProximityRadius * FrostProximityRadius)
                        return true;
                    index = source.Next;
                }
            }
            return false;
        }

        internal static bool HasFrostBreath(Player player) =>
            !Main.dedServ && !Main.gameMenu && player != null && player.active && !player.dead
            && (player.whoAmI == Main.myPlayer ? NearbyFrost > 0f : HasNearbyFrost(player.Center));

        private static void ClearBreathSources()
        {
            breathSources.Clear();
            breathBins.Clear();
        }
    }
}
