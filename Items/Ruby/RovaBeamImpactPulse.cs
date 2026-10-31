using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using SariaMod.Netcode;
using System;
using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public sealed class RovaBeamImpactPulse : ModProjectile
    {
        internal const float TravelSpeed = 18f;
        internal const int HitboxDiameter = 26;
        private int parentEpoch;
        private int parentShot;
        private int age;
        private int missingParentTicks;
        private bool deathEffectsPlayed;
        private bool releaseEmbersOnDeath;
        private bool launchSplashPlayed;
        private Vector2 previousPosition;
        private bool hasPreviousPosition;
        private int cachedBeamIndex = -1;
        private FireBlastKnockback impactKnockback;

        public override string Texture => "SariaMod/Items/Ruby/RovaBeamImpact";
        private bool HasImpactAuthority => Main.netMode == NetmodeID.SinglePlayer
            || (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer == Projectile.owner);

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Saria");
            ProjectileID.Sets.MinionShot[Type] = true;
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 4800;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = HitboxDiameter;
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 180;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void OnSpawn(IEntitySource source)
        {
            if (source is EntitySource_Parent parent && parent.Entity is Projectile projectile
                && projectile.ModProjectile is RovaBeam beam)
            {
                parentEpoch = beam.CenterEpochValue;
                parentShot = beam.ShotSequence;
            }
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(parentEpoch);
            writer.Write(parentShot);
            writer.Write(age);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            parentEpoch = reader.ReadInt32();
            parentShot = reader.ReadInt32();
            age = reader.ReadInt32();
            hasPreviousPosition = false;
        }

        internal bool MatchesParent(RovaBeam beam)
            => Projectile.owner == beam.Projectile.owner
                && (int)Projectile.ai[0] == RovaProjectileLink.GetHandle(beam.Projectile)
                && parentEpoch == beam.CenterEpochValue && parentShot == beam.ShotSequence;

        private RovaBeam FindBeam()
        {
            Projectile parent = RovaProjectileLink.Find<RovaBeam>(Projectile.owner, (int)Projectile.ai[0], ref cachedBeamIndex);
            return parent?.ModProjectile is RovaBeam beam && MatchesParent(beam) && beam.ServerAccepted ? beam : null;
        }

        public override bool ShouldUpdatePosition() => false;
        public override bool? CanCutTiles() => false;
        public override bool PreDraw(ref Color lightColor) => false;
        public override bool? CanHitNPC(NPC target) => target.friendly ? false : null;
        public override bool CanHitPvp(Player target) => false;
        public override bool? CanDamage() => HasImpactAuthority && Projectile.ai[1] >= 0f
            && FindBeam() is RovaBeam beam && !beam.IsBeamEnding ? null : false;

        public override void AI()
        {
            RovaBeam beam = FindBeam();
            if (Projectile.ai[1] < 0f)
            {
                Projectile.friendly = false;
                return;
            }
            if (beam == null)
            {
                Projectile.friendly = false;
                if (++missingParentTicks > 15) EndImpact();
                return;
            }
            if (beam.IsBeamEnding)
            {
                EndImpact();
                return;
            }
            missingParentTicks = 0;
            Projectile.friendly = true;
            if (!launchSplashPlayed)
            {
                launchSplashPlayed = true;
                beam.SpawnPulseSplash(beam.Projectile.Center);
            }
            age++;
            previousPosition = hasPreviousPosition ? Projectile.Center : beam.Projectile.Center;
            hasPreviousPosition = true;
            float distance = Math.Min(beam.VisibleTravelLength, Projectile.ai[1] + TravelSpeed);
            Projectile.ai[1] = distance;
            Vector2 next = beam.Projectile.Center + beam.GetBeamDirection() * distance;
            Projectile.rotation = beam.GetBeamDirection().ToRotation();

            if (HasImpactAuthority)
            {
                Vector2 movement = next - previousPosition;
                Vector2 allowed = Collision.TileCollision(previousPosition - Projectile.Size * 0.5f,
                    movement, Projectile.width, Projectile.height, true, true);
                if (Vector2.DistanceSquared(movement, allowed) > 0.01f
                    || Collision.SolidCollision(next - Projectile.Size * 0.5f, Projectile.width, Projectile.height))
                {
                    Projectile.Center = previousPosition + allowed;
                    Vector2 contact = Projectile.Center;
                    if (Math.Abs(movement.X - allowed.X) > 0.01f)
                        contact.X += Math.Sign(movement.X) * Projectile.width * 0.5f;
                    if (Math.Abs(movement.Y - allowed.Y) > 0.01f)
                        contact.Y += Math.Sign(movement.Y) * Projectile.height * 0.5f;
                    Detonate(contact);
                    return;
                }
            }
            Projectile.Center = next;
            if (beam.HasLiquidContact && distance + HitboxDiameter * 0.5f >= beam.VisibleTravelLength)
            {
                Projectile.Center = beam.GetBeamEndpointPosition();
                EndImpact();
                return;
            }
            if (distance >= beam.VisibleTravelLength)
            {
                if (HasImpactAuthority && beam.HasSurfaceContact()) Detonate(beam.GetSurfaceContactPosition());
                else if (HasImpactAuthority) Detonate(Projectile.Center, releaseEmbers: true);
            }
            else
                SpawnRibbonFlames(beam.GetBeamDirection(), distance);
        }

        private void SpawnRibbonFlames(Vector2 direction, float distance)
        {
            float edgeOffset = 28f * RovaBeam.SpriteScale;
            if (Main.dedServ || distance < edgeOffset) return;
            Vector2 tangent = new Vector2(-direction.Y, direction.X);
            int samples = Math.Clamp((int)Math.Ceiling(Vector2.Distance(previousPosition, Projectile.Center) / 4f), 1, 12);
            for (int sample = 1; sample <= samples; sample++)
            {
                float progress = sample / (float)samples;
                Vector2 point = Vector2.Lerp(previousPosition, Projectile.Center, progress);
                float curl = (float)Math.Sin((age - 1f + progress) * 0.28f);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 position = point - direction * edgeOffset + tangent * (side * edgeOffset);
                    Vector2 velocity = -direction * 3f + tangent * (side * (1.8f + curl * 0.6f));
                    Dust flame = Dust.NewDustPerfect(position, ModContent.DustType<FlameDust2>(), velocity);
                    flame.velocity = velocity;
                    flame.scale = 2f * RovaBeam.SpriteScale;
                    flame.noGravity = true;
                }
            }
        }

        public override void ModifyDamageHitbox(ref Rectangle hitbox)
        {
            Vector2 start = hasPreviousPosition ? previousPosition : Projectile.Center;
            int radius = HitboxDiameter / 2;
            int left = (int)Math.Floor(Math.Min(start.X, Projectile.Center.X)) - radius;
            int top = (int)Math.Floor(Math.Min(start.Y, Projectile.Center.Y)) - radius;
            int right = (int)Math.Ceiling(Math.Max(start.X, Projectile.Center.X)) + radius;
            int bottom = (int)Math.Ceiling(Math.Max(start.Y, Projectile.Center.Y)) + radius;
            hitbox = new Rectangle(left, top, right - left, bottom - top);
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            Vector2 start = hasPreviousPosition ? previousPosition : Projectile.Center;
            float collisionPoint = 0f;
            return CircularHitboxUtility.Intersects(Projectile.Center, targetHitbox, HitboxDiameter * 0.5f)
                || Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), start,
                    Projectile.Center, HitboxDiameter * 0.5f, ref collisionPoint);
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
            => impactKnockback.Begin(target, Projectile.rotation.ToRotationVector2(), ref hitDirection);

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            impactKnockback.Complete(Projectile, target);
            Detonate(new Vector2(MathHelper.Clamp(Projectile.Center.X, target.Hitbox.Left, target.Hitbox.Right),
                MathHelper.Clamp(Projectile.Center.Y, target.Hitbox.Top, target.Hitbox.Bottom)));
        }

        private void Detonate(Vector2 contact, bool releaseEmbers = false)
        {
            if (!HasImpactAuthority || deathEffectsPlayed) return;
            Projectile.Center = contact;
            releaseEmbersOnDeath = releaseEmbers;
            EndImpact();
        }

        private void EndImpact()
        {
            if (HasImpactAuthority)
                Projectile.Kill();
            else
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
        }

        public override void Kill(int timeLeft)
        {
            if (deathEffectsPlayed) return;
            deathEffectsPlayed = true;
            Projectile.ai[1] = -1f;
            Projectile.friendly = false;
            FindBeam()?.SpawnPulseSplash(Projectile.Center);
            if (!HasImpactAuthority) return;
            int type = ModContent.ProjectileType<Explosion3>();
            EruptionProjectileLimitGlobal.MakeRoomForImpactExplosion(Projectile.owner);
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Vector2.Zero,
                type, Math.Max(1, Projectile.damage / 5), 2f, Projectile.owner,
                Explosion3.BeamImpactEruptionMarker, Projectile.rotation);
            if (releaseEmbersOnDeath)
            {
                int count = Main.rand.Next(2, 4);
                Vector2 direction = Projectile.rotation.ToRotationVector2();
                for (int i = 0; i < count; i++)
                {
                    float angle = MathHelper.Lerp(-0.12f, 0.12f, i / (float)(count - 1));
                    Vector2 velocity = direction.RotatedBy(angle) * Main.rand.NextFloat(3.2f, 5.2f) - Vector2.UnitY * 2f;
                    // The default Endpoint source is separate from FallingTile and CenterOverheat budgets.
                    Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, velocity,
                        ModContent.ProjectileType<RovaEmber>(), Math.Max(1, Projectile.damage / 4), 0f, Projectile.owner);
                }
            }
        }

        internal void DrawAlongBeam(RovaBeam beam)
        {
            if (Projectile.ai[1] < 0f || !hasPreviousPosition) return;
            // The beam may update after this projectile when a lower slot is reused.
            float distance = Math.Min(Projectile.ai[1], beam.VisibleTravelLength);
            Vector2 direction = beam.GetBeamDirection();
            RovaBeamSpriteVisual.DrawImpact(beam.Projectile.Center + direction * distance, direction.ToRotation(),
                RovaBeam.SpriteScale, beam.SpriteAlpha * RovaBeamSpriteVisual.FadeIn(age), age, distance, Projectile.identity);
        }
    }
}
