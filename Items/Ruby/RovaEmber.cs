using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    internal enum RovaEmberSourceKind : byte
    {
        Endpoint = 0,
        CenterOverheat = 1,
        FallingTile = 2
    }

    /// <summary>
    /// RovaEmber: small volcanic projectile dropped by heated tiles and
    /// upside-down Rova beam impacts.
    /// Applies Burning2 on contact.
    /// </summary>
    public partial class RovaEmber : ModProjectile
    {
        internal const int ImpactLifetimeTicks = 8 * 60;
        internal const float MeteorShowerMarker = -3f;
        private static readonly SoundStyle BeamEmberDeathSound = SoundID.Item10 with { MaxInstances = 0 };
        private int Timedown;
        private int sourceOwner = -1;
        private RovaEmberSourceKind sourceKind;
        private bool isBeamEmber;
        private bool isMeteorShowerEmber;
        private bool deathHandled;
        private bool extinguished;

        public override string Texture => "SariaMod/Items/Ruby/Flame";

        internal int SourceOwner
        {
            get
            {
                if (sourceOwner >= 0 && sourceOwner < Main.maxPlayers)
                    return sourceOwner;

                return Projectile.owner;
            }
        }

        internal RovaEmberSourceKind SourceKind => sourceKind;
        internal bool IsBeamEmber => isBeamEmber;
        internal bool IsMeteorShowerEmber => isMeteorShowerEmber;

        internal static bool HasBeamEmberUpgrade(int owner)
            => owner >= 0 && owner < Main.maxPlayers && Main.player[owner].active
                && Main.player[owner].Fairy().HasEruptionClusterUpgrade;

        internal void SetSourceOwner(int owner)
        {
            sourceOwner = owner >= 0 && owner < Main.maxPlayers ? owner : -1;
        }

        internal static int SpawnWithSourceMetadata(
            IEntitySource source,
            Vector2 position,
            Vector2 velocity,
            int damage,
            int owner,
            RovaEmberSourceKind sourceKind)
        {
            // NewProjectile can send SyncProjectile before returning on the
            // owning client. OnSpawn consumes these markers and resets both AI
            // slots before that first packet is built, while ExtraAI carries
            // the captured metadata in the same initial sync.
            return Projectile.NewProjectile(
                source,
                position,
                velocity,
                ModContent.ProjectileType<RovaEmber>(),
                damage,
                0f,
                owner,
                owner,
                (float)sourceKind);
        }

        internal static bool IsRequestedSourceKind(RovaEmberSourceKind candidate)
        {
            return candidate == RovaEmberSourceKind.CenterOverheat
                || candidate == RovaEmberSourceKind.FallingTile;
        }

        public override void OnSpawn(IEntitySource source)
        {
            if (source is EntitySource_Parent showerSource && showerSource.Entity is Projectile showerBeam
                && showerBeam.ModProjectile is RovaBeam && showerBeam.owner == Projectile.owner
                && Projectile.ai[1] == MeteorShowerMarker && HasBeamEmberUpgrade(Projectile.owner))
            {
                isMeteorShowerEmber = true;
                Projectile.ai[1] = 0f;
                BeginBeamRide(showerBeam);
            }
            if (source is EntitySource_Parent parent && parent.Entity is Projectile projectile
                && (isMeteorShowerEmber || projectile.ModProjectile is RovaBeamImpactPulse
                    || (projectile.ModProjectile is RovaBeamEndpoint && HasBeamEmberUpgrade(Projectile.owner))))
            {
                isBeamEmber = true;
                Projectile.timeLeft = ImpactLifetimeTicks * (Projectile.extraUpdates + 1);
                sourceOwner = Projectile.owner;
            }
            int markerOwner = (int)Projectile.ai[0];
            RovaEmberSourceKind markerKind = (RovaEmberSourceKind)(int)Projectile.ai[1];
            bool validMarker = Projectile.ai[0] == markerOwner
                && Projectile.ai[1] == (float)markerKind
                && markerOwner >= 0
                && markerOwner < Main.maxPlayers
                && markerOwner == Projectile.owner
                && IsRequestedSourceKind(markerKind);
            if (!validMarker)
                return;

            sourceOwner = markerOwner;
            sourceKind = markerKind;
            Projectile.ai[0] = 0f;
            Projectile.ai[1] = 0f;
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            Main.projFrames[base.Projectile.type] = 6;
            ProjectileID.Sets.MinionShot[base.Projectile.type] = true;
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 160;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(Timedown);
            writer.Write(Projectile.timeLeft);
            writer.Write(sourceOwner);
            writer.Write((byte)sourceKind);
            writer.Write(isBeamEmber);
            writer.Write(isMeteorShowerEmber);
            if (isBeamEmber) writer.Write(beamVisualGrowth);
            if (isMeteorShowerEmber) WriteMeteorFlight(writer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            Timedown = reader.ReadInt32();
            Projectile.timeLeft = reader.ReadInt32();
            int receivedSourceOwner = reader.ReadInt32();
            RovaEmberSourceKind receivedSourceKind =
                (RovaEmberSourceKind)reader.ReadByte();

            bool validReceivedOwner = receivedSourceOwner >= 0
                && receivedSourceOwner < Main.maxPlayers
                && receivedSourceOwner == Projectile.owner;
            sourceOwner = validReceivedOwner ? receivedSourceOwner : -1;
            sourceKind = validReceivedOwner
                && IsRequestedSourceKind(receivedSourceKind)
                    ? receivedSourceKind
                    : RovaEmberSourceKind.Endpoint;
            bool beamPayload = reader.ReadBoolean();
            bool meteorPayload = reader.ReadBoolean();
            isBeamEmber = beamPayload && validReceivedOwner && sourceKind == RovaEmberSourceKind.Endpoint;
            isMeteorShowerEmber = meteorPayload && isBeamEmber;
            if (beamPayload) beamVisualGrowth = MathHelper.Clamp(reader.ReadSingle(), 0f, 1f);
            if (meteorPayload) ReadMeteorFlight(reader);
            Projectile.aiStyle = isMeteorShowerEmber ? -1 : 1;
            if (isMeteorShowerEmber) Projectile.tileCollide = true;
        }

        public override void SetDefaults()
        {
            isBeamEmber = false;
            isMeteorShowerEmber = false;
            deathHandled = false;
            extinguished = false;
            ResetMeteorFlight();
            Projectile.width = 14;
            Projectile.height = 14;
            Projectile.netImportant = true;
            Projectile.friendly = true;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = 7;
            Projectile.minionSlots = 0f;
            Projectile.extraUpdates = 1;
            Projectile.aiStyle = 1;
            Projectile.alpha = 40;
            Projectile.penetrate = 2;
            Projectile.timeLeft = 90; // 1.5 seconds
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (isBeamEmber)
            {
                EruptOnContact();
                return false;
            }

            // Stop horizontal movement on tile collision
            Projectile.velocity.X = 0;
            return false;
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            if (isBeamEmber)
                EruptOnContact();
        }

        private void EruptOnContact()
        {
            if (deathHandled) return;
            Projectile.friendly = false;
            if (Main.netMode == NetmodeID.MultiplayerClient && Projectile.owner != Main.myPlayer)
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
            else
                Projectile.Kill();
        }

        public override bool? CanCutTiles()
        {
            return false;
        }

        private bool TouchesWater()
        {
            return WaterBallLiquidSystem.IntersectsExtinguishingLiquid(
                Projectile.position, Projectile.position + Projectile.Size);
        }

        public override bool? CanDamage()
        {
            return TouchesWater() || isBeamEmber && FlameMeteorMotion.TryWaterContact(Projectile,
                hasPreviousMeteorCenter ? previousMeteorCenter : Projectile.Center, out _) ? false : null;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (isBeamEmber)
            {
                DrawBeamFireball(lightColor);
                return false;
            }
            Texture2D flameTexture = TextureAssets.Projectile[Projectile.type].Value;
            int frameIndex = (int)Main.GameUpdateCount / 6 % Main.projFrames[Projectile.type];
            Rectangle sourceRectangle = flameTexture.Frame(
                verticalFrames: Main.projFrames[Projectile.type],
                frameY: frameIndex);
            Vector2 drawPosition = Projectile.Center - Main.screenPosition;
            float emberScale = 18f / Math.Max(sourceRectangle.Width, sourceRectangle.Height);
            Main.spriteBatch.Draw(
                flameTexture,
                drawPosition,
                sourceRectangle,
                Color.White,
                Projectile.rotation,
                sourceRectangle.Size() / 2f,
                emberScale,
                SpriteEffects.None,
                0f);
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            int sourceOwner = SourceOwner;
            FairyPlayer modPlayer = sourceOwner >= 0 && sourceOwner < Main.maxPlayers
                ? Main.player[sourceOwner].Fairy()
                : null;

            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;

            target.AddBuff(ModContent.BuffType<Burning2>(), 200);

            if (modPlayer != null) modPlayer.AwardSariaXp(1);

            knockback /= 2;
        }

        public override void AI()
        {
            if (isBeamEmber)
            {
                if (FlameMeteorMotion.TryWaterContact(Projectile,
                    hasPreviousMeteorCenter ? previousMeteorCenter : Projectile.Center, out Vector2 waterContact))
                {
                    extinguished = true;
                    Projectile.Center = waterContact;
                    EruptOnContact();
                    return;
                }
                // Physical contact must erupt even while an NPC's immunity would
                // prevent the usual OnHitNPC callback from running.
                if (Main.myPlayer == Projectile.owner && FlameMeteorMotion.TryEnemyContact(Projectile,
                    hasPreviousMeteorCenter ? previousMeteorCenter : Projectile.Center, out Vector2 enemyContact))
                {
                    Projectile.Center = enemyContact;
                    EruptOnContact();
                    return;
                }
                if (!isMeteorShowerEmber)
                {
                    previousMeteorCenter = Projectile.Center;
                    hasPreviousMeteorCenter = true;
                }
            }
            if (isMeteorShowerEmber) UpdateMeteorFlight();
            else ApplyBeamEmberDrift();
            if (isBeamEmber)
            {
                UpdateBeamFireball();
                if (!Projectile.active) return;
            }
            if (TouchesWater())
            {
                if (Main.netMode == NetmodeID.MultiplayerClient && Projectile.owner != Main.myPlayer)
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                else
                    Projectile.Kill();
                return;
            }

            if (Main.netMode == NetmodeID.MultiplayerClient
                && Projectile.owner != Main.myPlayer
                && Projectile.timeLeft <= 1)
            {
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                return;
            }

            // Fire dust visual
            if (Main.rand.NextBool(5))
            {
                float radius = 6f;
                double angle = Main.rand.NextDouble() * 2.0 * Math.PI;
                Dust.NewDust(new Vector2(
                    Projectile.Center.X + radius * (float)Math.Cos(angle),
                    Projectile.Center.Y + radius * (float)Math.Sin(angle)
                ), 0, 0, ModContent.DustType<FlameDust2>(), 0f, 0f, 0, default(Color), 1f);
            }

            // Fire light
            Lighting.AddLight(Projectile.Center, new Color(255, 100, 20).ToVector3() * 1.0f);
        }

        public override void Kill(int timeLeft)
        {
            if (deathHandled) return;
            deathHandled = true;
            bool touchesWater = extinguished || TouchesWater()
                || isBeamEmber && FlameMeteorMotion.TryWaterContact(Projectile,
                    hasPreviousMeteorCenter ? previousMeteorCenter : Projectile.Center, out _);
            if (touchesWater)
            {
                Flame.PlayExtinguishEffects(Projectile.Center);
                return;
            }
            if (isBeamEmber && (Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer == Projectile.owner)))
            {
                Flame.LeaveMeteorRemnant(Projectile);
                Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Vector2.Zero,
                    ModContent.ProjectileType<Explosion3>(), Projectile.damage, Projectile.knockBack,
                    Projectile.owner, Explosion3.BeamEmberEruptionMarker);
            }

            // Small fire burst on death
            for (int i = 0; i < 5; i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                Dust.NewDustPerfect(Projectile.Center, ModContent.DustType<FlameDust2>(), speed * 3, Scale: 1.25f);
            }

            SoundEngine.PlaySound(isBeamEmber ? BeamEmberDeathSound : SoundID.Item10, Projectile.Center);
        }

        private void ApplyBeamEmberDrift()
        {
            // Keep beam meteors near their launch column without changing vanilla gravity.
            if (isBeamEmber && !isMeteorShowerEmber) Projectile.velocity.X *= 0.985f;
        }

        public override Color? GetAlpha(Color lightColor)
            => isBeamEmber ? new Color(255, 255, 255, 100) : null;
    }
}
