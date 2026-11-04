using Microsoft.Xna.Framework;

namespace SariaMod.Items.Sapphire
{
    // A bounded forecast, evaluated at attack selection and again at release.
    // It predicts the existing ball physics; it never controls the burst clock.
    // The planner is in SariaWaterShotPlanner.Fast.cs. The original planner it
    // was proved against, shot for shot, was retired on 2026-11-04.
    internal static partial class SariaWaterShotPlanner
    {
        internal readonly struct Shot
        {
            internal readonly Vector2 Destination, BurstCenter;
            internal readonly int UsefulHits, DirectHits, BurstTick;
            internal readonly bool TileImpact;
            internal bool Valid => UsefulHits > 0;

            internal Shot(Vector2 destination, Vector2 burstCenter, int useful, int direct, int burstTick, bool tile)
            {
                Destination = destination;
                BurstCenter = burstCenter;
                UsefulHits = useful;
                DirectHits = direct;
                BurstTick = burstTick;
                TileImpact = tile;
            }
        }

        internal static bool TryPlan(Vector2 origin, Vector2 rangeOrigin, int lifetime, float scale, out Shot shot)
            => TryPlanFast(origin, rangeOrigin, lifetime, scale, true, true, out shot);
    }
}
