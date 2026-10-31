using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        private static readonly float[] AutomaticLengths = BuildAutomaticSchedule(rotation: false);
        private static readonly float[] AutomaticLeads = BuildAutomaticSchedule(rotation: true);

        private static float[] BuildAutomaticSchedule(bool rotation)
        {
            var values = new float[MaximumActiveBeamTicks + 1];
            for (int tick = 1; tick < values.Length; tick++)
            {
                float step = rotation ? GetAutoTurnSpeedForTick(tick - 1) : GetExtensionSpeed(tick - 1);
                values[tick] = values[tick - 1] + step;
                if (!rotation) values[tick] = Math.Min(MaxBeamLength, values[tick]);
            }
            return values;
        }

        internal static float GetExtensionSpeed(int elapsedTicks)
        {
            float blend = MathHelper.Clamp((elapsedTicks - BeamStartupDurationTicks) / 60f, 0f, 1f);
            return MathHelper.Lerp(BeamStartupTravelSpeed, BeamEstablishedTravelSpeed, blend * blend * (3f - 2f * blend));
        }

        internal static float GetUnobstructedLengthAtTick(int tick)
            => AutomaticLengths[Math.Clamp(tick, 0, MaximumActiveBeamTicks)];

        internal static bool CanAutomaticallySweepTarget(Vector2 origin, NPC target)
        {
            FindAutomaticIntercept(origin, target.Center, target.velocity,
                Math.Max(target.width, target.height) * 0.5f, out Vector2 predicted, out int interceptTick, out float lead);
            float angle = (predicted - origin).ToRotation() - lead;
            float length = 0f;
            // Test the normal first pass before committing to a shot. Terrain can
            // shorten an extending beam even when the target itself is visible.
            for (int tick = 1; tick <= BeamStartupDurationTicks + 60; tick++)
            {
                angle += GetAutoTurnSpeedForTick(tick - 1);
                Vector2 direction = angle.ToRotationVector2();
                float available = Math.Min(MaxBeamLength, length + GetExtensionSpeed(tick - 1));
                if (TryScanForTileContact(origin, direction, available, out float tileDistance,
                    out _, out _, out _, out _)) available = tileDistance;
                bool liquid = Sapphire.WaterBallLiquidSystem.TryRaycastExtinguishingLiquid(origin,
                    direction, available, BeamCollisionWidth * 0.5f,
                    out float liquidDistance, out Vector2 liquidPoint, out Vector2 liquidNormal);
                length = liquid ? Math.Min(available, liquidDistance) : available;
                Rectangle hitbox = new Rectangle((int)(target.position.X + target.velocity.X * tick),
                    (int)(target.position.Y + target.velocity.Y * tick), target.width, target.height);
                Vector2 drySide = new Vector2(liquidNormal.X >= 0f ? hitbox.Right : hitbox.Left,
                    liquidNormal.Y >= 0f ? hitbox.Bottom : hitbox.Top);
                float collisionPoint = 0f;
                if (length > 0f && (!liquid || Vector2.Dot(drySide - liquidPoint, liquidNormal) > 0f)
                    && Collision.CheckAABBvLineCollision(hitbox.TopLeft(), hitbox.Size(), origin,
                        origin + direction * length, BeamCollisionWidth, ref collisionPoint)) return true;

                Vector2 offset = target.Center + target.velocity * tick - origin;
                float clearance = MathF.Atan2(target.Size.Length() * 0.5f + BeamCollisionWidth, offset.Length());
                if (tick >= interceptTick && MathHelper.WrapAngle(offset.ToRotation() - angle) < -clearance)
                    return false;
            }
            return false;
        }

        internal static void FindAutomaticIntercept(Vector2 origin, Vector2 target, Vector2 velocity,
            float targetRadius, out Vector2 predicted, out int interceptTick, out float lead)
        {
            // Search whole updates using the beam's actual extension schedule. Iterating
            // predicted distance twice can oscillate badly for an approaching enemy.
            int maximumTick = BeamStartupDurationTicks + 60;
            predicted = target;
            interceptTick = (int)GetTravelTicksToDistance(Vector2.Distance(origin, target));
            float clearance = Math.Max(BeamStartupTravelSpeed * 2f, Math.Min(targetRadius, 64f));
            for (int tick = 1; tick <= maximumTick; tick++)
            {
                float reach = AutomaticLengths[tick];
                Vector2 candidate = target + velocity * tick;
                float distance = Vector2.Distance(origin, candidate);
                if (distance > MaxBeamLength || distance <= 0.001f) continue;
                if (reach < Math.Min(MaxBeamLength, distance + clearance)) continue;
                predicted = candidate;
                interceptTick = tick;
                break;
            }
            lead = AutomaticLeads[interceptTick];
        }
    }
}
