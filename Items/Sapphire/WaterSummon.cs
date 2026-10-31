using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
namespace SariaMod.Items.Sapphire
{
    [SariaSentry("Water summon", MarkerColor = SariaSentryMarkerColor.Water)]
    public partial class WaterSummon : WaterBall
    {
        private int visualAge;
        private bool fieldCreated;
        private uint pulseSequence;

        internal float WaterFieldScale => WaterSummonPulseVisuals.NormalRadius / HitboxRadius;

        internal Vector2 PulseCenter => Projectile.Center + new Vector2(5f, -2f);

        public override string Texture => "SariaMod/Items/Sapphire/WaterBall";

        protected override int ActiveLifetimeTicks => 1600;

        protected override bool UsesStationaryFormation => true;

        protected override int VisualAgeTicks => visualAge;

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            base.DisplayName.SetDefault("Saria");
            ProjectileID.Sets.MinionShot[base.Projectile.type] = true;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 2;
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 30;
        }
        public override void SetDefaults()
        {
            base.SetDefaults();
            base.Projectile.width = 30;
            base.Projectile.height = 30;
            base.Projectile.netImportant = true;
            base.Projectile.friendly = false;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 7;
            base.Projectile.minionSlots = 0f;
            base.Projectile.extraUpdates = 1;
            base.Projectile.penetrate = -1;
            base.Projectile.tileCollide = false;
            base.Projectile.timeLeft = 1600;
            base.Projectile.minion = true;
            Projectile.scale = 1f;
        }

        public override void OnSpawn(IEntitySource source)
        {
            base.OnSpawn(source);
            UpdateSnowBiome();
            WaterSummonDiagnostics.RecordCore(Projectile);
        }

        private void OnPulseCreated(int pulseSlot)
        {
            if (pulseSlot < 0 || pulseSlot >= Main.maxProjectiles || !Main.projectile[pulseSlot].active)
                return;

            pulseSequence++;
            ReactToPulse();
            Projectile.netUpdate = true;
            WaterSummonDiagnostics.RecordPulse(Projectile, pulseSlot, PulseCenter);
            CreateFieldAfterPulse(pulseSlot);
        }

        private void ReactToPulse()
        {
            if (!Main.dedServ && !IsStarting && !IsExpiring)
                AddVisualDisturbance(1f);
        }

        private void CreateFieldAfterPulse(int pulseSlot)
        {
            if (fieldCreated || pulseSlot < 0 || pulseSlot >= Main.maxProjectiles
                || !Main.projectile[pulseSlot].active)
                return;
            if (this is TestingStaffWaterSummon && TestingStaffUISystem.GetAvailableSpawnCount(1) == 0)
                return;
            int slot = Projectile.NewProjectile(Projectile.GetSource_FromThis(), PulseCenter, Vector2.Zero,
                ModContent.ProjectileType<WaterSummonField>(), 0, 0f, Projectile.owner,
                Projectile.identity, WaterFieldScale);
            fieldCreated = slot >= 0 && slot < Main.maxProjectiles && Main.projectile[slot].active;
            Projectile.netUpdate = true;
        }

        internal void BeginUnsummon()
        {
            if (IsExpiring)
                return;
            Projectile.minion = false;
            Projectile.extraUpdates = 0;
            Projectile.velocity = Vector2.Zero;
            BeginExpiration("Unsummon");
            RetireFields();
            WaterSummonNetworking.PublishUnsummon(Projectile);
            WaterSummonDiagnostics.RecordUnsummon(Projectile);
        }

        private void RetireFields()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile field = Main.projectile[i];
                if (field.active && field.ModProjectile is WaterSummonField waterField
                    && field.owner == Projectile.owner && field.ai[0] == Projectile.identity)
                    waterField.BeginUnsummon();
            }
        }

        public override bool? CanDamage() => false;

        private int ChannelTimer;
        private int ChannelTimer2;
        private int ChannelTimer3;
        public override void SendExtraAI(BinaryWriter writer)
        {
            base.SendExtraAI(writer);
            writer.Write(ChannelTimer);
            writer.Write(ChannelTimer2);
            writer.Write(ChannelTimer3);
            writer.Write(fieldCreated);
            writer.Write(pulseSequence);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            base.ReceiveExtraAI(reader);
            ChannelTimer = (int)reader.ReadInt32();
            ChannelTimer2 = (int)reader.ReadInt32();
            ChannelTimer3 = (int)reader.ReadInt32();
            fieldCreated = reader.ReadBoolean();
            uint remotePulseSequence = reader.ReadUInt32();
            if (remotePulseSequence != pulseSequence)
            {
                pulseSequence = remotePulseSequence;
                ReactToPulse();
            }
            if (IsExpiring)
            {
                Projectile.minion = false;
                Projectile.extraUpdates = 0;
            }
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override bool MinionContactDamage()
        {
            return false;
        }
        public override void AI()
        {
            Player player = Main.player[Projectile.owner];
            if (!player.active || player.dead)
                BeginUnsummon();
            if (!IsExpiring)
                UpdateSnowBiome();
            if (IsStarting || IsExpiring)
            {
                if (Projectile.numUpdates == -1)
                {
                    base.AI();
                    if (IsExpiring)
                        WaterSummonDiagnostics.RecordExpirationTick(this);
                }
                return;
            }
            if (player.ownedProjectileCounts[ModContent.ProjectileType<Saria>()] > 0)
                Projectile.timeLeft = 1500;
            else if (Projectile.timeLeft <= 2)
            {
                BeginUnsummon();
                return;
            }
            if (Projectile.numUpdates == -1)
            {
                visualAge++;
                base.AI();
            }
            Projectile.knockBack = 10;
            Projectile.SariaBaseDamage();
            if (Main.rand.NextBool(18))
            {
                float radius = (float)Math.Sqrt(Main.rand.Next(50 * 50));
                double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
                {
                    Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), Projectile.Center.Y + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<BubbleDust>(), 0f, 0f, 0, default(Color), 1.5f);
                }
            }
            if (Main.rand.NextBool(50))
            {
                float radius = (float)Math.Sqrt(Main.rand.Next(100 * 100));
                double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
                {
                    Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), Projectile.Center.Y + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<BubbleDust3>(), 0f, 0f, 0, default(Color), 1.5f);
                }
            }
            ChannelTimer++;
            ChannelTimer2++;
            ChannelTimer3++;
            if (ChannelTimer >= 200)
            {
                for (int i = 0; i < 50; i++)
                {
                    Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                    Dust d = Dust.NewDustPerfect(Projectile.Center, ModContent.DustType<BubbleDust2>(), speed * -7, Scale: 2.7f);
                    WaterSummonBubbleLight.TryAttach(d, Projectile);
                    d.noGravity = true;
                }
                WaterSummonReefColors.EmitCoreLight(Projectile, 6f);
                ChannelTimer = 0;
            }
            if (ChannelTimer2 >= 400)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/WaterLoop"), Projectile.Center);
                ChannelTimer2 = 0;
            }
            if ((player.ownedProjectileCounts[ModContent.ProjectileType<Saria>()] > 0f))
            {
                Projectile.timeLeft = 1500;
            }
            if (Main.rand.Next(1500) == 0)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Water3"), Projectile.Center);
            }
            else if (Main.rand.Next(1500) == 1)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Water1"), Projectile.Center);
            }
            if (ChannelTimer3 >= 300)
            {
                if ((this is TestingStaffWaterSummon || player.ownedProjectileCounts[ModContent.ProjectileType<WaterBarrier>()] <= 0f)
                    && Main.myPlayer == Projectile.owner
                    && (this is not TestingStaffWaterSummon
                        || TestingStaffUISystem.GetAvailableSpawnCount(fieldCreated ? 1 : 2) >= (fieldCreated ? 1 : 2)))
                {
                    int pulseType = this is TestingStaffWaterSummon ? ModContent.ProjectileType<TestingStaffWaterBarrier>() : ModContent.ProjectileType<WaterBarrier>();
                    int pulse = Projectile.NewProjectile(Projectile.GetSource_FromThis(), PulseCenter.X, PulseCenter.Y, 0, 0, pulseType, (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.identity + 1);
                    OnPulseCreated(pulse);
                    ChannelTimer3 = 0;
                }
            }
            WaterSummonReefColors.EmitCoreLight(Projectile, 3f);
            if (Projectile.timeLeft == 1600)
            {
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen, base.Projectile.Center);
            }
        }
        public override void Kill(int timeLeft)
        {
            base.Kill(timeLeft);
            RetireFields();
        }
    }
}
