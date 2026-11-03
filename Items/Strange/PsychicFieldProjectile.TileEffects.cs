using Terraria;
using Terraria.ID;
using SariaMod.TileGlow;

namespace SariaMod.Items.Strange
{
    // Testing Staff barriers with chosen tile effects (TestingStaffFieldOptions).
    // Fire and ice are applied the way the attacks apply them: the Rova center
    // heats its ground every 15 ticks (RovaCenter.cs) and the ice burst frosts
    // its radius every 10 ticks (IceBurst.cs), both on the authority side only,
    // so the ground keeps the same look and the same fade after the barrier
    // closes. The psychic tint is the barrier's own, filtered in
    // PsychicFieldTileVisuals when it is turned off.
    public partial class PsychicFieldProjectile
    {
        private const int FireTileInterval = 15, IceTileInterval = 10;

        internal bool AppliesFireTiles => Test.IsTest && (Test.TileEffects & TestingStaffFieldOptions.FireTiles) != 0;
        internal bool AppliesIceTiles => Test.IsTest && (Test.TileEffects & TestingStaffFieldOptions.IceTiles) != 0;
        internal bool AppliesPsychicTiles => !Test.IsTest || (Test.TileEffects & TestingStaffFieldOptions.PsychicTiles) != 0;

        private void UpdateTileEffects()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || !Test.IsTest) return;
            int tick = (int)Main.GameUpdateCount;
            if (AppliesFireTiles && tick % FireTileInterval == 0)
                TileHeatNetworking.SendRadiusHeatPacket(Projectile.Center, PsychicFieldSystem.FieldRadius,
                    TileHeatManager.DefaultHeatDuration, Projectile.owner, Projectile.damage);
            if (AppliesIceTiles && tick % IceTileInterval == 0)
            {
                if (Main.netMode == NetmodeID.Server)
                    TileGlowNetworking.SendRadiusGlowPacket(Projectile.Center, PsychicFieldSystem.FieldRadius, TileGlowManager.DefaultGlowDuration);
                else
                    TileGlowManager.ApplyGlowInRadius(Projectile.Center, PsychicFieldSystem.FieldRadius, TileGlowManager.DefaultGlowDuration);
            }
        }
    }
}
