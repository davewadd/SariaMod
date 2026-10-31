using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        internal const int MaximumFringeTiles = 256;
        private static readonly Dictionary<(int x, int y), FrostDrawTile> fringeHistory = new(MaximumFringeTiles);
        private static int fringeCount;

        private static void SaveFringeHistory(int previousTick, int tick)
        {
            fringeHistory.Clear();
            if (previousTick == int.MinValue || tick - previousTick > VisualUpdateInterval * 2) return;
            foreach (FrostDrawTile tile in visibleTiles)
                if (tile.Fringe) fringeHistory[(tile.X, tile.Y)] = tile;
        }

        private static void CacheFringe(int tick, int previousTick)
        {
            fringeCount = 0;
            int directCount = visibleTiles.Count;
            GetViewBounds(128, out int minX, out int minY, out int maxX, out int maxY);
            foreach (var entry in fringeHistory)
            {
                FrostDrawTile prior = entry.Value;
                int x = prior.X, y = prior.Y;
                if (prior.Current.W <= 1f / 255f || !EligibleTile(x, y) || glowingTiles.ContainsKey(entry.Key)
                    || x < minX || y < minY || x > maxX || y > maxY
                    || fringeCount >= MaximumFringeTiles || visibleTiles.Count >= MaximumVisibleTiles) continue;
                Tile terrain = Main.tile[x, y];
                prior.Depth = tick % GeometryUpdateInterval >= VisualUpdateInterval ? prior.Depth : GetBuriedDepth(x, y);
                prior.MaterialShape = IsTerrainSurface(x, y, 0) ? terrain.IsHalfBlock ? 5 : (int)terrain.Slope : -1;
                prior.Previous = prior.Current;
                prior.Current = Vector4.Zero;
                prior.PreviousCrest = prior.CurrentCrest;
                prior.CurrentCrest = FrostWave.Crest(x, y, tick);
                visibleTileIndices[entry.Key] = visibleTiles.Count;
                visibleTiles.Add(prior);
                fringeCount++;
            }
            // Only the original list seeds this ring. No lifetime ownership,
            // particle candidates, secondary spread or per-draw neighbor searches.
            for (int i = 0; i < directCount; i++)
            {
                FrostDrawTile source = visibleTiles[i];
                for (int side = 0; side < 4; side++)
                {
                    int x = source.X + (side == 0 ? -1 : side == 1 ? 1 : 0);
                    int y = source.Y + (side == 2 ? -1 : side == 3 ? 1 : 0);
                    if (!EligibleTile(x, y) || glowingTiles.ContainsKey((x, y))) continue;
                    Vector4 target = source.Current * 0.24f;
                    if (glowingTiles.TryGetValue((source.X, source.Y), out TileGlowData sourceData))
                        target *= FrostFringeVisibilityFromSource(x, y, source.X, source.Y, sourceData);
                    if (target.W <= 1f / 255f) continue;
                    if (visibleTileIndices.TryGetValue((x, y), out int existing))
                    {
                        FrostDrawTile prior = visibleTiles[existing];
                        if (prior.Fringe && prior.Depth < 3 && target.W > prior.Current.W)
                        {
                            prior.Current = target;
                            visibleTiles[existing] = prior;
                        }
                        continue;
                    }
                    if (fringeCount >= MaximumFringeTiles || visibleTiles.Count >= MaximumVisibleTiles) continue;
                    bool hasHistory = fringeHistory.TryGetValue((x, y), out FrostDrawTile history);
                    int depth = hasHistory && tick % GeometryUpdateInterval >= VisualUpdateInterval
                        ? history.Depth : GetBuriedDepth(x, y);
                    if (depth >= 3) continue;
                    Tile terrain = Main.tile[x, y];
                    int shape = IsTerrainSurface(x, y, 0) ? terrain.IsHalfBlock ? 5 : (int)terrain.Slope : -1;
                    visibleTileIndices[(x, y)] = visibleTiles.Count;
                    visibleTiles.Add(new FrostDrawTile {
                        X = x, Y = y, Depth = depth, Fringe = true, MaterialShape = shape,
                        Previous = hasHistory ? history.Current : Vector4.Zero, Current = target,
                        PreviousCrest = FrostWave.Crest(x, y, tick - VisualUpdateInterval),
                        CurrentCrest = FrostWave.Crest(x, y, tick)
                    });
                    fringeCount++;
                }
            }
        }

        private static void SeedFromFringe(int x, int y, int tick, ref TileGlowData data)
        {
            if (!visibleTileIndices.TryGetValue((x, y), out int index)) return;
            FrostDrawTile tile = visibleTiles[index];
            if (!tile.Fringe || tick - lastVisualTick > VisualUpdateInterval * 2) return;
            data.SeedVisual(Vector4.Lerp(tile.Previous, tile.Current, VisualFrameBlend), tick);
            data.DrawState = tile.Current;
            data.DrawTick = lastVisualTick;
            data.MaterialDrawState = tile.CurrentMaterial;
            data.MaterialDrawTick = lastVisualTick;
        }

        private static void ClearFringe() { fringeHistory.Clear(); fringeCount = 0; }
    }
}
