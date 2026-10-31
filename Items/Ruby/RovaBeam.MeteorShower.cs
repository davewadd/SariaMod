using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RovaBeam
    {
        private const int MeteorWarmupTicks = 30;
        private const int MaximumShowerEmbersPerOwner = 16;
        private int meteorUpTicks;
        private int meteorSpawnTimer;
        private int meteorPairSequence;
        private int lastMeteorUpdate = -1;
        private int meteorWarningTicks;
        private const int MeteorWarningDelayTicks = 60;

        internal float MeteorWarningIntensity(Vector2 observer)
        {
            if (meteorWarningTicks < MeteorWarningDelayTicks || BeamEnding || !IsMeteorAim(GetBeamDirection())
                || !HasFullOpenAirReach()) return 0f;
            // The falling arcs land roughly 200 to 660 pixels to either side of the core.
            Vector2 offset = observer - Projectile.Center;
            float horizontal = 1f - MathHelper.Clamp((Math.Abs(offset.X) - 660f) / 240f, 0f, 1f);
            float vertical = 1f - MathHelper.Clamp((Math.Abs(offset.Y) - 600f) / 400f, 0f, 1f);
            return horizontal * vertical * GetBeamEndpointAlpha();
        }

        internal static bool IsMeteorAim(Vector2 direction)
            => direction.Y <= -MathF.Cos(MathHelper.ToRadians(10f));

        // The shower and its warning need the beam's full reach in open air.
        // A ceiling, liquid, or a beam still extending cannot rain meteors.
        private bool HasFullOpenAirReach()
            => BeamTravelLength >= MaxBeamLength && !SurfaceContactReached;

        private void UpdateMeteorShower(Player owner)
        {
            if (lastMeteorUpdate == BeamActiveTimer) return;
            lastMeteorUpdate = BeamActiveTimer;
            Vector2 direction = GetBeamDirection();
            if (BeamEnding || !owner.Fairy().HasEruptionClusterUpgrade || !IsMeteorAim(direction)
                || !HasFullOpenAirReach())
            {
                meteorUpTicks = meteorSpawnTimer = 0;
                meteorWarningTicks = 0;
                return;
            }
            // Every client tracks the warning, while only the owner creates meteors.
            meteorWarningTicks = Math.Min(MeteorWarningDelayTicks, meteorWarningTicks + 1);
            if (Main.netMode != NetmodeID.SinglePlayer
                && (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != Projectile.owner)) return;
            meteorUpTicks = Math.Min(MeteorWarmupTicks, meteorUpTicks + 1);
            if (meteorUpTicks < MeteorWarmupTicks || meteorSpawnTimer-- > 0) return;
            // Showers only run in open air, independently of traveling impacts.
            meteorSpawnTimer = 29;
            int active = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate.active && candidate.owner == Projectile.owner
                    && candidate.ModProjectile is RovaEmber ember && ember.IsMeteorShowerEmber) active++;
            }
            if (active > MaximumShowerEmbersPerOwner - 2) return;

            Vector2 position = Projectile.Center;
            if (Collision.SolidCollision(position - new Vector2(7f), 14, 14)
                || Sapphire.WaterBallLiquidSystem.IntersectsExtinguishingLiquid(position - new Vector2(7f), position + new Vector2(7f))) return;
            float spread = MathHelper.Lerp(3.2f, 9.2f, (meteorPairSequence++ * 3 % 7) / 6f);
            // OnSpawn captures each fan offset, then carries the meteor from the
            // core along this beam before releasing its individual falling arc.
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 velocity = new Vector2(side * (spread + Main.rand.NextFloat(-0.2f, 0.2f)),
                    -Main.rand.NextFloat(1.5f, 3f));
                Projectile.NewProjectile(Projectile.GetSource_FromThis(), position, velocity,
                    ModContent.ProjectileType<RovaEmber>(), Math.Max(1, Projectile.damage / 4), 0f,
                    Projectile.owner, 0f, RovaEmber.MeteorShowerMarker);
            }
        }

        private void ResetMeteorShower()
        {
            meteorUpTicks = meteorSpawnTimer = meteorPairSequence = 0;
            meteorWarningTicks = 0;
            lastMeteorUpdate = -1;
        }
    }
}
