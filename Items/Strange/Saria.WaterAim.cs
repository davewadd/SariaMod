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

        // With DEBUG on, moving 48 px replans at most every 8 ticks instead of
        // every tick while she follows the player; the plan made again at
        // release (SariaResources) still starts from the ball's real position.
        internal const int WaterReplanMinimumTicks = 8;

        private bool TrySelectWaterShot(out Vector2 destination)
        {
            Vector2 hand = WaterBall.GetHandPosition(Projectile);
            ulong sincePlan = Main.GameUpdateCount - waterPlanTick;
            if (waterPlanTick == ulong.MaxValue || sincePlan >= 18
                || Vector2.DistanceSquared(waterPlanOrigin, hand) > 48f * 48f
                    && (!global::SariaMod.Diagnostics.PsychicPelletFastMode.Enabled || sincePlan >= WaterReplanMinimumTicks))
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
