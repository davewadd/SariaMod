using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.WorldBuilding;

namespace SariaMod.Items.Sapphire
{
    public partial class WaterSummon
    {
        internal const uint SnowBiomeCheckInterval = 30 * 60;
        private bool snowBiomeChecked;
        private uint snowBiomeCheckTick;

        internal bool IsInSnowBiome { get; private set; }

        private void UpdateSnowBiome()
        {
            uint tick = Main.GameUpdateCount;
            if (snowBiomeChecked && unchecked(tick - snowBiomeCheckTick) < SnowBiomeCheckInterval)
                return;

            IsInSnowBiome = HasSnowBiomeAt(Projectile.Center);
            snowBiomeCheckTick = tick;
            snowBiomeChecked = true;
        }

        internal static bool HasSnowBiomeAt(Vector2 center)
        {
            // Match vanilla's snow tile set, scan area and threshold without
            // exporting scene metrics or changing anyone else's biome state.
            Point tileCenter = center.ToTileCoordinates();
            Rectangle area = WorldUtils.ClampToWorld(new Rectangle(
                tileCenter.X - Main.buffScanAreaWidth / 2, tileCenter.Y - Main.buffScanAreaHeight / 2,
                Main.buffScanAreaWidth, Main.buffScanAreaHeight));
            int remaining = SceneMetrics.SnowTileThreshold;
            if (remaining <= 0) return true;
            for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile && (tile.TileType is TileID.SnowBlock or TileID.SnowBrick
                    or TileID.IceBlock or TileID.BreakableIce or TileID.HallowedIce
                    or TileID.CorruptIce or TileID.FleshIce) && --remaining <= 0)
                    return true;
            }
            return false;
        }
    }
}
