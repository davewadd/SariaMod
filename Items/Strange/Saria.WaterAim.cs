using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal bool AutomaticWaterAim;
        private SariaWaterShotPlanner.Shot waterShot;
        private ulong waterPlanTick = ulong.MaxValue;
        private Vector2 waterPlanOrigin;

        internal Vector2 WaterAimRangeOrigin => _linkCableFollow
            ? Projectile.Center : Main.player[Projectile.owner].Center;

        private bool TrySelectWaterShot(out Vector2 destination)
        {
            Vector2 hand = WaterBall.GetHandPosition(Projectile);
            if (waterPlanTick == ulong.MaxValue || Main.GameUpdateCount - waterPlanTick >= 18
                || Vector2.DistanceSquared(waterPlanOrigin, hand) > 48f * 48f)
            {
                waterPlanTick = Main.GameUpdateCount;
                waterPlanOrigin = hand;
                SariaWaterShotPlanner.TryPlan(hand, WaterAimRangeOrigin,
                    IceImbuedWaterBall.ChilledLifetimeTicks, 1f, out waterShot);
            }
            destination = waterShot.Destination;
            return waterShot.Valid;
        }
    }
}
