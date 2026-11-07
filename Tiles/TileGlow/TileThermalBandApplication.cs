using System;
using Microsoft.Xna.Framework;
using SariaMod.Performance;
using Terraria;

namespace SariaMod.TileGlow
{
    // One band of rows of the Testing Staff's tile effect area (TestingStaffTileArea).
    // The same per tile updates as the radius applications, over rows the caller
    // has already clamped to the world.
    public partial class TileHeatManager
    {
        internal static void ApplyHeatInBand(Vector2 center, float radius, Rectangle rows, int duration, int owner, int damage)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.TileHeatApply);
            ThermalSectionSync.MarkAffected(rows);
            if (heatedTiles == null) return;
            int tick = (int)Main.GameUpdateCount;
            bool coats = CoatsObjectsAndWalls;
            for (int y = rows.Top; y < rows.Bottom; y++)
            for (int x = rows.Left; x < rows.Right; x++)
            {
                Tile tile = Main.tile[x, y];
                bool surface = IsHeatSurfaceTile(tile);
                if (!surface && !coats) continue;
                float distance = Vector2.Distance(center, new Vector2(x * 16f + 8f, y * 16f + 8f));
                if (surface) ApplyHeatDataUpdate((x, y), tick, duration, distance, radius, owner, damage);
                if (coats) CoatObjectAndWall(x, y, tile, tick, duration, distance, radius);
            }
        }
    }

    public partial class TileGlowManager
    {
        // Frost only reads how far across its radius a tile sits, so the area's
        // radius scales down to the largest one a join snapshot accepts.
        internal static void ApplyGlowInBand(Vector2 center, float radius, Rectangle rows, int duration)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostApply);
            TileHeatManager.FlushHeatBeforeFrost();
            ThermalSectionSync.MarkAffected(rows);
            float scale = MaximumApplicationRadius / radius;
            int tick = (int)Main.GameUpdateCount;
            for (int y = rows.Top; y < rows.Bottom; y++)
            for (int x = rows.Left; x < rows.Right; x++)
            {
                bool tile = EligibleTile(x, y), wall = EligibleWall(x, y, out ushort wallType);
                if (!tile && !wall) continue;
                float distance = Math.Min(MaximumApplicationRadius, Vector2.Distance(center, new Vector2(x * 16f + 8f, y * 16f + 8f)) * scale);
                if (tile) RefreshTileGlow(x, y, tick, duration, distance, MaximumApplicationRadius);
                if (wall) RefreshWallGlow(x, y, wallType, tick, duration, distance, MaximumApplicationRadius);
            }
        }
    }
}
