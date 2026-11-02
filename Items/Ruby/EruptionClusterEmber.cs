using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Dusts;
using SariaMod.Netcode;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public sealed partial class EruptionClusterEmber : ModProjectile
    {
        internal const int EmberCount = 5;
        internal const int MaximumFlightTicks = 420;
        private const float LaneSpacing = 180f;
        private readonly Vector2[] tailHistory = new Vector2[RovaMeteorTail.HistoryLength];
        private int tailCount;
        private int age;
        private int returnTicks;
        private float gravity;
        private float rightwardAcceleration;
        private bool flightConfigured;
        private bool descentRetimed;
        private Vector2 previousCenter;
        private bool hasPreviousCenter;
        private bool deathHandled;
        private bool extinguished;

        public override string Texture => "SariaMod/Items/Ruby/Flame";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Eruption Ember");
            Main.projFrames[Type] = 6;
            ProjectileID.Sets.MinionShot[Type] = true;
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 160;
        }

        public override void SetDefaults()
        {
            age = 0;
            deathHandled = false;
            extinguished = false;
            flightConfigured = false;
            descentRetimed = false;
            hasPreviousCenter = false;
            skyFall = false;
            skyFallFadeChecked = false;
            skyFallFadeStartAge = -1;
            tailCount = 0;
            Projectile.width = Projectile.height = 14;
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.netImportant = true;
            Projectile.penetrate = -1;
            Projectile.aiStyle = -1;
            Projectile.timeLeft = MaximumFlightTicks;
        }

        internal void ConfigureFlight(int timingSlot)
        {
            if (flightConfigured || Main.myPlayer != Projectile.owner) return;
            returnTicks = (int)MathF.Round((150 + Math.Clamp(timingSlot, 0, EmberCount - 1) * 24 + Main.rand.Next(18)) * 0.9f);
            float height = Math.Min(Main.rand.NextFloat(1200f, 1900f), Math.Max(1f, Projectile.Center.Y - 96f));
            float landingX = MathHelper.Clamp(Projectile.Center.X
                + (Math.Clamp((int)Projectile.ai[1], 0, EmberCount - 1) - 2) * LaneSpacing
                + Main.rand.NextFloat(-65f, 65f), 96f, Main.maxTilesX * 16f - 96f);
            float offset = landingX - Projectile.Center.X;
            float finalSpeedX = Main.rand.NextFloat(4.5f, 7.5f);
            // Discrete ballistic integration returns to the eruption's height at
            // this ember's own time. Its final horizontal velocity points right.
            gravity = 8f * height / (returnTicks * returnTicks);
            rightwardAcceleration = 2f * (finalSpeedX - offset / returnTicks) / (returnTicks - 1);
            Projectile.velocity = new Vector2(offset / returnTicks
                - rightwardAcceleration * (returnTicks + 1) * 0.5f,
                -gravity * (returnTicks + 1) * 0.5f);
            flightConfigured = true;
            Projectile.netUpdate = true;
        }

        // Contact triggers the blast below. Only that blast deals damage, so a
        // direct collision does not double the old multibomb damage share.
        public override bool? CanDamage() => false;
        public override bool? CanCutTiles() => false;

        private void UpdateFlight()
        {
            age++;
            if (skyFall && !Main.dedServ) RovaMeteorTail.Record(tailHistory, ref tailCount, Projectile.Center);
            if (!descentRetimed)
                descentRetimed = FlameMeteorMotion.TryRetimeDescent(Projectile,
                    ref rightwardAcceleration, ref gravity, 1.08f);
            Projectile.velocity.X = Math.Min(12f, Projectile.velocity.X + rightwardAcceleration);
            Projectile.velocity.Y = Math.Min(64f, Projectile.velocity.Y + gravity);
            Vector2 center = Projectile.Center;
            float growth = MathHelper.Clamp((age - returnTicks * 0.5f) / 24f, 0f, 1f);
            Projectile.scale = 1f + growth * 0.9f;
            Projectile.width = Projectile.height = (int)MathF.Ceiling(14f * Projectile.scale);
            Projectile.Center = center;
            Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
            Projectile.frame = (age / 6 + (int)Projectile.ai[1]) % 6;

            Vector2 next = center + Projectile.velocity;
            next.X = MathHelper.Clamp(next.X, 32f, Main.maxTilesX * 16f - 32f);
            next.Y = Math.Max(32f, next.Y);
            Projectile.velocity = next - center;

            bool descending = Projectile.velocity.Y > 0f;
            float armHeight = skyFall ? SkyFallArmHeight : 56f;
            if (!Projectile.tileCollide && descending && center.Y >= Projectile.ai[0] - armHeight
                && !Collision.SolidCollision(Projectile.position, Projectile.width, Projectile.height))
            {
                Projectile.tileCollide = true;
                if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
            }
            if (age == returnTicks / 2 && Main.myPlayer == Projectile.owner)
                Projectile.netUpdate = true;
        }

        private bool TouchesEnemy()
        {
            if (!FlameMeteorMotion.TryEnemyContact(Projectile,
                hasPreviousCenter ? previousCenter : Projectile.Center, out Vector2 contact)) return false;
            Projectile.Center = contact;
            return true;
        }

        public override void AI()
        {
            if (FlameMeteorMotion.TryWaterContact(Projectile,
                hasPreviousCenter ? previousCenter : Projectile.Center, out Vector2 waterContact))
            {
                extinguished = true;
                Projectile.Center = waterContact;
                Erupt();
                return;
            }
            if (!flightConfigured)
            {
                if (Main.myPlayer == Projectile.owner) ConfigureFlight((int)Projectile.ai[1]);
                else return;
            }
            UpdateFlight();
            UpdateSkyFallFade();
            if (Main.myPlayer == Projectile.owner && (TouchesEnemy() || age >= MaximumFlightTicks || SkyFallOverdue
                || Projectile.Center.Y + Projectile.velocity.Y >= Main.maxTilesY * 16f - 32f))
            {
                Erupt();
                return;
            }
            previousCenter = Projectile.Center;
            hasPreviousCenter = true;
            if (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer != Projectile.owner && Projectile.timeLeft <= 1)
            {
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                return;
            }
            if (Main.dedServ) return;
            Lighting.AddLight(Projectile.Center, new Color(255, 100, 20).ToVector3() * (Projectile.scale * Projectile.Opacity));
            // A fading-in meteor leaves no dust trail until it is fully visible.
            if (age % 4 == 0 && Projectile.Opacity >= 1f)
            {
                Dust dust = Dust.NewDustPerfect(Projectile.Center, ModContent.DustType<FlameDust2>(),
                    -Projectile.velocity * 0.12f, Scale: Projectile.scale * 0.7f);
                dust.noGravity = true;
            }
        }

        private void Erupt()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer != Projectile.owner)
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
            else Projectile.Kill();
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            Erupt();
            return false;
        }

        public override void Kill(int timeLeft)
        {
            if (deathHandled) return;
            deathHandled = true;
            if (extinguished || FlameMeteorMotion.TryWaterContact(Projectile,
                hasPreviousCenter ? previousCenter : Projectile.Center, out _))
            {
                Flame.PlayExtinguishEffects(Projectile.Center);
                return;
            }
            if (Main.netMode != NetmodeID.SinglePlayer
                && (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != Projectile.owner)) return;
            Flame.LeaveMeteorRemnant(Projectile);
            Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Vector2.Zero,
                ModContent.ProjectileType<Explosion3>(), Projectile.damage, Projectile.knockBack,
                Projectile.owner, Explosion3.EmberEruptionMarker, CreateExplosionPitchOffset());
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(age);
            writer.Write(Projectile.tileCollide);
            writer.Write(flightConfigured);
            writer.Write(returnTicks);
            writer.Write(gravity);
            writer.Write(rightwardAcceleration);
            writer.Write(descentRetimed);
            writer.Write(skyFall);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            age = Math.Clamp(reader.ReadInt32(), 0, MaximumFlightTicks);
            Projectile.tileCollide = reader.ReadBoolean();
            flightConfigured = reader.ReadBoolean();
            int receivedReturnTicks = reader.ReadInt32();
            gravity = MathHelper.Clamp(reader.ReadSingle(), 0f, 1f);
            rightwardAcceleration = MathHelper.Clamp(reader.ReadSingle(), -1f, 1f);
            descentRetimed = reader.ReadBoolean();
            skyFall = reader.ReadBoolean();
            returnTicks = skyFall
                ? Math.Clamp(receivedReturnTicks, SkyFallMinimumTicks, SkyFallLongestTicks)
                : Math.Clamp(receivedReturnTicks, 135, 237);
            hasPreviousCenter = false;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (skyFall) RovaMeteorTail.Draw(Projectile, tailHistory, tailCount);
            bool drawLayers = EruptionVisualBudget.TryReserveFlameTextureDraws(Flame.MovingFlameTextureDraws);
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            Rectangle frame = texture.Frame(verticalFrames: 6, frameY: Projectile.frame);
            Main.EntitySpriteDraw(texture, Projectile.Center - Main.screenPosition, frame, Projectile.GetAlpha(lightColor),
                Projectile.rotation, frame.Size() * 0.5f, Projectile.scale, SpriteEffects.None, 0);
            if (drawLayers) Flame.DrawMovingFlameLayers(Projectile, lightColor);
            return false;
        }

        public override Color? GetAlpha(Color lightColor) => new Color(255, 255, 255, 100) * Projectile.Opacity;
    }
}
