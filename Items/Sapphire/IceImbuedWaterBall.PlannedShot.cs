using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class IceImbuedWaterBall
    {
        // With DEBUG on, a planned ball eases into its stop point instead of
        // stopping dead (the user, 2026-11-02): from 36 px out its speed is
        // sqrt(2 * 0.5 * distance), at least 0.75 px per tick, about 11 ticks
        // for the last 36 px instead of 6. SariaWaterShotPlanner models the same motion.
        internal const float ArrivalDeceleration = 0.5f;
        internal const float ArrivalMinimumSpeed = 0.75f;
        internal bool AutomaticPlacementPending;
        internal Vector2 AutomaticPlacementFallback;
        private bool hasPlannedDestination;
        private bool reachedPlannedDestination;
        private bool plannedEase;
        private Vector2 plannedDestination;

        internal void SetPlannedDestination(Vector2 destination)
        {
            if (releaseCommitted || !IsFinite(destination)) return;
            plannedDestination = destination;
            hasPlannedDestination = true;
            reachedPlannedDestination = false;
            // Chosen by the owner at release and synced, so every client flies it the same way.
            plannedEase = PsychicPelletFastMode.Enabled;
            fixedPointShot = true;
            Projectile.netUpdate = true;
        }

        // One tick of planned travel toward the stop point, shared with the planner.
        internal static Vector2 GetPlannedVelocity(Vector2 remaining, bool ease)
        {
            if (!ease)
                return remaining.LengthSquared() <= ReleaseSpeed * ReleaseSpeed
                    ? remaining : Vector2.Normalize(remaining) * ReleaseSpeed;
            float distance = remaining.Length();
            float speed = System.Math.Min(ReleaseSpeed,
                System.Math.Max(ArrivalMinimumSpeed, (float)System.Math.Sqrt(2f * ArrivalDeceleration * distance)));
            return distance <= speed ? remaining : remaining / distance * speed;
        }

        private void UpdatePlannedDestination()
        {
            if (!hasPlannedDestination || !IsReleased) return;
            Vector2 remaining = plannedDestination - Projectile.Center;
            if (remaining.LengthSquared() <= 0.01f)
            {
                if (Projectile.velocity != Vector2.Zero)
                    SetVelocity(Vector2.Zero, "PlannedArrival");
                if (!reachedPlannedDestination)
                {
                    reachedPlannedDestination = true;
                    if (IsCourseCorrectionAuthority) Projectile.netUpdate = true;
                    SariaDebug.LogSilent("IceWaterBallPlan", $"Arrived projectile={Projectile.whoAmI} center={Projectile.Center} remainingLifetime={Projectile.timeLeft}; burst clock unchanged.");
                }
            }
            else
            {
                Vector2 velocity = GetPlannedVelocity(remaining, plannedEase);
                if (Vector2.DistanceSquared(Projectile.velocity, velocity) > 0.000001f)
                    SetVelocity(velocity, "PlannedTravel");
            }
        }

        private void SendPlannedShot(BinaryWriter writer)
        {
            writer.Write(hasPlannedDestination);
            writer.Write(plannedDestination.X);
            writer.Write(plannedDestination.Y);
            writer.Write(reachedPlannedDestination);
            writer.Write(plannedEase);
        }

        private void ReceivePlannedShot(BinaryReader reader)
        {
            bool planned = reader.ReadBoolean();
            Vector2 destination = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            bool arrived = reader.ReadBoolean();
            bool ease = reader.ReadBoolean();
            hasPlannedDestination = planned && IsFinite(destination);
            plannedDestination = hasPlannedDestination ? destination : Vector2.Zero;
            reachedPlannedDestination = hasPlannedDestination && arrived;
            plannedEase = hasPlannedDestination && ease;
        }
    }
}
