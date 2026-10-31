using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class IceImbuedWaterBall
    {
        internal bool AutomaticPlacementPending;
        internal Vector2 AutomaticPlacementFallback;
        private bool hasPlannedDestination;
        private bool reachedPlannedDestination;
        private Vector2 plannedDestination;

        internal void SetPlannedDestination(Vector2 destination)
        {
            if (releaseCommitted || !IsFinite(destination)) return;
            plannedDestination = destination;
            hasPlannedDestination = true;
            reachedPlannedDestination = false;
            fixedPointShot = true;
            Projectile.netUpdate = true;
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
                Vector2 velocity = remaining.LengthSquared() <= ReleaseSpeed * ReleaseSpeed
                    ? remaining : Vector2.Normalize(remaining) * ReleaseSpeed;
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
        }

        private void ReceivePlannedShot(BinaryReader reader)
        {
            bool planned = reader.ReadBoolean();
            Vector2 destination = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            bool arrived = reader.ReadBoolean();
            hasPlannedDestination = planned && IsFinite(destination);
            plannedDestination = hasPlannedDestination ? destination : Vector2.Zero;
            reachedPlannedDestination = hasPlannedDestination && arrived;
        }
    }
}
