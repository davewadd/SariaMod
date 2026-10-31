using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace SariaMod.Items.Ruby
{
    public partial class RovaEmber
    {
        private const float BeamFireballVisualScale = 0.35f;
        private int guidingBeamIndex = -1;
        private int guidingBeamIdentity = -1;
        private bool ridingBeam;
        private bool meteorFlightConfigured;
        private bool meteorDescentRetimed;
        private bool riseAfterBeam;
        private float rideDistance;
        private float rideSpeed;
        private float meteorLandingOffset;
        private Vector2 meteorLandingCenter;
        private float meteorGravity;
        private float meteorAccelerationX;
        private float beamVisualGrowth;
        private Vector2 previousMeteorCenter;
        private bool hasPreviousMeteorCenter;

        private void ResetMeteorFlight()
        {
            guidingBeamIndex = guidingBeamIdentity = -1;
            ridingBeam = meteorFlightConfigured = riseAfterBeam = false;
            meteorDescentRetimed = false;
            rideDistance = rideSpeed = meteorLandingOffset = 0f;
            meteorGravity = meteorAccelerationX = beamVisualGrowth = 0f;
            hasPreviousMeteorCenter = false;
        }

        private void BeginBeamRide(Projectile beam)
        {
            guidingBeamIndex = beam.whoAmI;
            guidingBeamIdentity = beam.identity;
            meteorLandingCenter = beam.Center;
            meteorLandingOffset = Projectile.velocity.X / 0.015f;
            rideSpeed = Main.myPlayer == Projectile.owner ? Main.rand.NextFloat(24f, 30f) : 27f;
            ridingBeam = true;
            Projectile.aiStyle = -1;
            Projectile.tileCollide = true;
            Projectile.velocity = Vector2.Zero;
        }

        private RovaBeam GetGuidingBeam()
        {
            if (Main.projectile.IndexInRange(guidingBeamIndex))
            {
                Projectile cached = Main.projectile[guidingBeamIndex];
                if (cached.active && cached.identity == guidingBeamIdentity && cached.owner == Projectile.owner
                    && cached.ModProjectile is RovaBeam beam) return beam;
            }
            // Identity is shared across clients; projectile array slots are local.
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate.active && candidate.identity == guidingBeamIdentity && candidate.owner == Projectile.owner
                    && candidate.ModProjectile is RovaBeam beam)
                {
                    guidingBeamIndex = i;
                    return beam;
                }
            }
            return null;
        }

        private void ReleaseFromBeam(bool mayRise)
        {
            ridingBeam = false;
            riseAfterBeam = mayRise;
            if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
        }

        private void ConfigureMeteorArc()
        {
            float drop = Math.Max(0f, meteorLandingCenter.Y - Projectile.Center.Y);
            float height = riseAfterBeam
                ? Math.Min(Main.rand.NextFloat(500f, 1000f), Math.Max(0f, Projectile.Center.Y - 96f)) : 0f;
            int updates = riseAfterBeam ? Main.rand.Next(240, 361)
                : (int)MathHelper.Clamp(MathF.Sqrt(2f * drop / 0.18f) + Main.rand.Next(-16, 17), 45f, 300f);
            float root = MathF.Sqrt(height) + MathF.Sqrt(height + Math.Max(1f, drop));
            meteorGravity = 2f * root * root / (updates * updates);
            float upwardSpeed = MathF.Sqrt(2f * meteorGravity * height);
            float landingX = MathHelper.Clamp(meteorLandingCenter.X + meteorLandingOffset
                + Main.rand.NextFloat(-35f, 35f), 96f, Main.maxTilesX * 16f - 96f);
            float offset = landingX - Projectile.Center.X;
            float endSpeedX = Main.rand.NextFloat(2f, 3.5f);
            meteorAccelerationX = 2f * (endSpeedX - offset / updates) / (updates - 1);
            Projectile.velocity = new Vector2(offset / updates - meteorAccelerationX * (updates + 1) * 0.5f,
                -upwardSpeed - meteorGravity * 0.5f);
            meteorFlightConfigured = true;
            Projectile.netUpdate = true;
        }

        private void UpdateMeteorFlight()
        {
            previousMeteorCenter = Projectile.Center;
            hasPreviousMeteorCenter = true;
            if (ridingBeam)
            {
                RovaBeam beam = GetGuidingBeam();
                if (beam == null || beam.IsBeamEnding || !RovaBeam.IsMeteorAim(beam.GetBeamDirection()))
                    ReleaseFromBeam(false);
                else
                {
                    meteorLandingCenter = beam.Projectile.Center;
                    float tipDistance = Math.Max(0f, beam.VisibleTravelLength);
                    // A suddenly shorter beam cannot pull a meteor backward.
                    if (rideDistance > tipDistance + rideSpeed)
                        ReleaseFromBeam(false);
                    else
                    {
                        rideDistance = Math.Min(rideDistance + rideSpeed, tipDistance);
                        Projectile.velocity = beam.Projectile.Center + beam.GetBeamDirection() * rideDistance - Projectile.Center;
                        if (rideDistance >= tipDistance) ReleaseFromBeam(true);
                        return;
                    }
                }
            }
            if (!meteorFlightConfigured)
            {
                if (Main.myPlayer != Projectile.owner)
                {
                    Projectile.velocity = Vector2.Zero;
                    return;
                }
                ConfigureMeteorArc();
            }
            if (!meteorDescentRetimed)
                meteorDescentRetimed = FlameMeteorMotion.TryRetimeDescent(Projectile,
                    ref meteorAccelerationX, ref meteorGravity, 0.92f);
            Projectile.velocity += new Vector2(meteorAccelerationX, meteorGravity);
        }

        private void UpdateBeamFireball()
        {
            Vector2 next = Projectile.Center + Projectile.velocity;
            if (next.Y >= Main.maxTilesY * 16f - 32f)
            {
                EruptOnContact();
                return;
            }
            next.X = MathHelper.Clamp(next.X, 32f, Main.maxTilesX * 16f - 32f);
            next.Y = Math.Max(32f, next.Y);
            Projectile.velocity = next - Projectile.Center;
            if (isMeteorShowerEmber && ridingBeam && next.Y <= 32f)
                ReleaseFromBeam(false);
            if (!ridingBeam && Projectile.velocity.Y > 0f)
                beamVisualGrowth = Math.Min(1f, beamVisualGrowth + 1f / 48f);
            Projectile.scale = isMeteorShowerEmber ? 1f + beamVisualGrowth * 0.65f : 0.75f + beamVisualGrowth * 0.5f;
            Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
            Projectile.frame = (int)(Main.GameUpdateCount / 6 + (ulong)Math.Abs(Projectile.identity % 6)) % 6;
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (!isMeteorShowerEmber || !hasPreviousMeteorCenter) return null;
            if (projHitbox.Intersects(targetHitbox)) return true;
            float distance = 0f;
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(),
                previousMeteorCenter, Projectile.Center, Projectile.width, ref distance);
        }

        private void DrawBeamFireball(Color lightColor)
        {
            bool layers = EruptionVisualBudget.TryReserveFlameTextureDraws(Flame.MovingFlameTextureDraws);
            Texture2D texture = TextureAssets.Projectile[Projectile.type].Value;
            Rectangle frame = texture.Frame(verticalFrames: 6, frameY: Projectile.frame);
            Main.EntitySpriteDraw(texture, Projectile.Center - Main.screenPosition, frame, Projectile.GetAlpha(lightColor),
                Projectile.rotation, frame.Size() * 0.5f, Projectile.scale * BeamFireballVisualScale, SpriteEffects.None, 0);
            if (layers) Flame.DrawMovingFlameLayers(Projectile, lightColor, BeamFireballVisualScale);
        }

        private void WriteMeteorFlight(BinaryWriter writer)
        {
            writer.Write(guidingBeamIdentity);
            writer.Write(ridingBeam);
            writer.Write(meteorFlightConfigured);
            writer.Write(riseAfterBeam);
            writer.Write(rideDistance);
            writer.Write(rideSpeed);
            writer.Write(meteorLandingOffset);
            writer.Write(meteorLandingCenter.X);
            writer.Write(meteorLandingCenter.Y);
            writer.Write(meteorGravity);
            writer.Write(meteorAccelerationX);
            writer.Write(meteorDescentRetimed);
        }

        private void ReadMeteorFlight(BinaryReader reader)
        {
            guidingBeamIndex = -1;
            guidingBeamIdentity = reader.ReadInt32();
            ridingBeam = reader.ReadBoolean();
            meteorFlightConfigured = reader.ReadBoolean();
            riseAfterBeam = reader.ReadBoolean();
            rideDistance = reader.ReadSingle();
            rideSpeed = reader.ReadSingle();
            meteorLandingOffset = reader.ReadSingle();
            meteorLandingCenter = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            meteorGravity = reader.ReadSingle();
            meteorAccelerationX = reader.ReadSingle();
            meteorDescentRetimed = reader.ReadBoolean();
            hasPreviousMeteorCenter = false;
        }
    }
}
