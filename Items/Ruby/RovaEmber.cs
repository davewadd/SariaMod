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
    public class RovaEmber : ModProjectile
    {
        // With the eruption upgrade, one in this many ceiling drips that land
        // without having hit an enemy leaves a short Flame behind.
        internal const int CeilingDripFlameChance = 10;
        private int Timedown;
        private int sourceOwner = -1;
        private RovaEmberSourceKind sourceKind;
        private bool upgradedCeilingDrip;
        private bool struckEnemy;
        private bool landed;
        private bool deathHandled;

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
        internal bool IsUpgradedCeilingDrip => upgradedCeilingDrip;

        internal static bool HasCeilingDripUpgrade(int owner)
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
            // Only the owner spawns ceiling drips and rolls their Flame, so the
            // flag does not need to reach other clients.
            if (source is EntitySource_Parent parent && parent.Entity is Projectile projectile
                && projectile.ModProjectile is RovaBeamEndpoint && HasCeilingDripUpgrade(Projectile.owner))
                upgradedCeilingDrip = true;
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
        }

        public override void SetDefaults()
        {
            upgradedCeilingDrip = false;
            struckEnemy = false;
            landed = false;
            deathHandled = false;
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
            if (oldVelocity.Y > 0f && Projectile.velocity.Y != oldVelocity.Y)
                TryLeaveCeilingDripFlame();

            // Stop horizontal movement on tile collision
            Projectile.velocity.X = 0;
            return false;
        }

        private void TryLeaveCeilingDripFlame()
        {
            if (landed) return;
            landed = true;
            if (!upgradedCeilingDrip || struckEnemy || Main.myPlayer != Projectile.owner || TouchesWater()
                || !Main.rand.NextBool(CeilingDripFlameChance)) return;
            Flame.LeaveMeteorRemnant(Projectile);
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            struckEnemy = true;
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
            return TouchesWater() ? false : null;
        }

        public override bool PreDraw(ref Color lightColor)
        {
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
            if (TouchesWater())
            {
                Flame.PlayExtinguishEffects(Projectile.Center);
                return;
            }

            // Small fire burst on death
            for (int i = 0; i < 5; i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                Dust.NewDustPerfect(Projectile.Center, ModContent.DustType<FlameDust2>(), speed * 3, Scale: 1.25f);
            }

            SoundEngine.PlaySound(SoundID.Item10, Projectile.Center);
        }
    }
}
