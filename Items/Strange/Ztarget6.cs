using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Topaz;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Sapphire;
namespace SariaMod.Items.Strange
{
    public class Ztarget6 : ModProjectile
    {
        public override Color? GetAlpha(Color lightColor)
            => Color.White * MathHelper.Clamp(Projectile.Opacity, 0f, 1f);

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 7;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            Main.projFrames[base.Projectile.type] = 1;
        }
        public int ChannelTimer;
        private int SoundTimer;
        private int SoundTimer2;
        public int Stage;
        internal WaterSummonChargeCore ChargeCore { get; } = new WaterSummonChargeCore();
        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(ChannelTimer);
            writer.Write(SoundTimer);
            writer.Write(SoundTimer2);
            writer.Write(Stage);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            ChannelTimer = (int)reader.ReadInt32();
            SoundTimer = (int)reader.ReadInt32();
            SoundTimer2 = (int)reader.ReadInt32();
            Stage = (int)reader.ReadInt32();
        }
        private const int sphereRadius = 100;
        public override void SetDefaults()
        {
            base.Projectile.width = 86;
            base.Projectile.height = 86;
            base.Projectile.netImportant = true;
            base.Projectile.alpha = 0;
            base.Projectile.friendly = true;
            base.Projectile.tileCollide = false;
            base.Projectile.penetrate = -1;
            base.Projectile.timeLeft = 401;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 4;
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override bool? CanHitNPC(NPC target)
        {
            return false;
        }
        public override bool MinionContactDamage()
        {
            return false;
        }
        public override void AI()
        {
            Player player = Main.player[base.Projectile.owner];
            Projectile mother = Main.projectile[(int)base.Projectile.ai[1]];
            base.Projectile.rotation += (float)0.07;
            if (Projectile.timeLeft == 2)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/ZtargetCancel"), Projectile.Center);
            }
            if (Projectile.timeLeft == 401)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/ZtargetDeep"), Projectile.Center);
            }
            if (SoundTimer < 101)
            {
                SoundTimer++;
            }
            int owner = player.whoAmI;
            for (int i = 0; i < 1000; i++)
            {
                if (Main.projectile[i].active && Main.projectile[i].ModProjectile is Saria modProjectile && modProjectile.IsCharging >= 1 && modProjectile.Transform == 1 && i != base.Projectile.whoAmI && ((Main.projectile[i].owner == owner)))
                {
                    Projectile.timeLeft = 300;
                    if (ChannelTimer <= 133 && Stage <= 0)
                    {
                        ChannelTimer++;
                        // Begin the original water loop with the first stage, then keep its normal repeat interval.
                        if (ChannelTimer == 134) SoundTimer2 = 200;
                    }
                    if (ChannelTimer <= 366 && Stage == 1)
                    {
                        ChannelTimer++;
                    }
                    if (ChannelTimer <= 599 && Stage == 2)
                    {
                        ChannelTimer++;
                    }
                    if (Stage == 3)
                    {
                        ChannelTimer = 601;
                    }
                }
            }
            if (player.ownedProjectileCounts[ModContent.ProjectileType<WaterSummon>()] > 0f && ChannelTimer < 599)
            {
                ChannelTimer = 599;
                Stage = 2;
                SoundTimer2 = 200;
            }
            SoundTimer2++;
            if (SoundTimer2 > 200 && ChannelTimer > 133)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/WaterFormLoop"), Projectile.Center);
                SoundTimer2 = 0;
            }
            if (ChannelTimer == 134)
            {
                if (player.statMana >= player.statManaMax2 / 8)
                {
                    player.statMana -= player.statManaMax2 / 8;
                    player.manaRegenDelay = 350;
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Switch1"), Projectile.Center);
                    Stage = 1;
                }
            }
            if (ChannelTimer == 367)
            {
                if (player.statMana >= player.statManaMax2 / 4)
                {
                    player.statMana -= player.statManaMax2 / 4;
                    player.manaRegenDelay = 350;
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Switch2"), Projectile.Center);
                    Stage = 2;
                }
            }
            if (ChannelTimer == 600)
            {
                if (player.statMana >= player.statManaMax2 / 2)
                {
                    player.statMana -= player.statManaMax2 / 2;
                    player.manaRegenDelay = 350;
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Switch3"), Projectile.Center);
                    Stage = 3;
                }
            }
            if (ChannelTimer > 133)
            {
                if (Main.rand.NextBool(8))
                {
                    float radius = (float)Math.Sqrt(Main.rand.Next(34 * 34));
                    double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
                    {
                        Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), Projectile.Center.Y + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<BubbleDust3>(), 0f, 0f, 0, default(Color), 1.5f);
                    }
                }
            }
            if (ChannelTimer > 400)
            {
                if (Main.rand.NextBool(8))
                {
                    float radius = (float)Math.Sqrt(Main.rand.Next(100 * 100));
                    double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
                    {
                        Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), Projectile.Center.Y + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<BubbleDust3>(), 0f, 0f, 0, default(Color), 1.5f);
                    }
                }
            }
            if (ChannelTimer > 133 && ChannelTimer <= 366 && SoundTimer >= 62)
            {
                WaterSummonChargeRing.Emit(Projectile, 1);
                SoundTimer = 0;
            }
            if (ChannelTimer > 366 && ChannelTimer <= 600 && SoundTimer >= 28)
            {
                WaterSummonChargeRing.Emit(Projectile, 2);
                SoundTimer = 0;
            }
            if (Stage >= 3)
            {
                if (SoundTimer >= 18)
                {
                    WaterSummonChargeRing.Emit(Projectile, 3);
                    SoundTimer = 0;
                }
                int VeilBubble = ModContent.ProjectileType<WaterCheck>();
                for (int b = 0; b < 1000; b++)
                {
                    if (Main.projectile[b].active && b != base.Projectile.whoAmI && ((Main.projectile[b].type == VeilBubble && Main.projectile[b].owner == owner)))
                    {
                        {
                            if (Main.myPlayer == Projectile.owner)
                            {
                                for (int l = 0; l < Main.maxProjectiles; l++)
                                {
                                    Projectile oldSummon = Main.projectile[l];
                                    if (oldSummon.active && oldSummon.owner == owner
                                        && oldSummon.ModProjectile is WaterSummon waterSummon && waterSummon is not TestingStaffWaterSummon && !waterSummon.IsExpiring)
                                        oldSummon.Kill();
                                }
                                Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 40, Projectile.position.Y + 40, 0, 0, ModContent.ProjectileType<WaterSummon>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, base.Projectile.whoAmI);
                            }
                            ChargeCore.Release();
                            Main.projectile[b].Kill();
                            Projectile.netUpdate = true;
                        }
                    }
                }
            }
            ChargeCore.Update(Stage);
            FairyProjectile.HomeInOnNPC(base.Projectile, ignoreTiles: true, 600f, 25f, 20f);
            {
                float distanceFromTarget = 10f;
                Vector2 targetCenter = Projectile.position;
                bool foundTarget = false;
                Projectile.friendly = foundTarget;
                if (Projectile.alpha == 0)
                {
                    Lighting.AddLight(Projectile.Center, Color.LightBlue.ToVector3() * 1f);
                }
                float inertia = 13f;
                Vector2 idlePosition = player.Center;
                float minionPositionOffsetX = ((60 + Projectile.minionPos / 80) * player.direction) - 15;
                idlePosition.Y -= 70f;
                idlePosition.X += minionPositionOffsetX;
                Vector2 vectorToIdlePosition = idlePosition - Projectile.Center;
                float distanceToIdlePosition = vectorToIdlePosition.Length();
            }
        }
        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            Player player = Main.player[base.Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            damage /= damage / 4;
        }
    }
}
