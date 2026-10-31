using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool CanFallAsleepInCurrentLiquid()
        {
            Vector2 headPosition = new Vector2(Projectile.Center.X, Projectile.position.Y + 6f);
            if (!WaterBallLiquidSystem.TryGetLiquidAtPoint(headPosition, out int liquidType))
                return true;

            bool safeLiquid = liquidType == LiquidID.Water || liquidType == LiquidID.Honey;
            bool coldEnvironment = SariaZoneSnow || SariaZoneSpace
                || (SariaZoneDesert && !Main.dayTime);
            return Transform == 1 && safeLiquid && !coldEnvironment;
        }
    }
}
