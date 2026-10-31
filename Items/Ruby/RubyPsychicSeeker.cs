using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using System;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Strange;

namespace SariaMod.Items.Ruby
{
    public partial class RubyPsychicSeeker : ModProjectile
    {
        private bool spawnedExplosion;

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 8;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            Main.projFrames[base.Projectile.type] = 8;
        }
        public override void SetDefaults()
        {
            base.Projectile.width = BodySize;
            base.Projectile.height = BodySize;
            base.Projectile.alpha = 100;
            base.Projectile.friendly = true;
            base.Projectile.tileCollide = true;
            Projectile.penetrate = 1;
            base.Projectile.timeLeft = LifetimeTicks;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 4;
        }
        public override Color? GetAlpha(Color lightColor)
        {
            if (base.Projectile.timeLeft < 85)
            {
                byte b2 = (byte)(base.Projectile.timeLeft * 3);
                byte a2 = (byte)(100f * ((float)(int)b2 / 255f));
                return new Color(b2, b2, b2, a2);
            }
            return new Color(255, 255, 255, 100);
        }
        private const int sphereRadius = 2;
        public override void AI()
        {
            Player player = Main.player[base.Projectile.owner];
            Lighting.AddLight(base.Projectile.Center, 0f, 0.5f, 0f);



            if (Main.rand.NextBool())
            {
                float radius = (float)Math.Sqrt(Main.rand.Next(sphereRadius * sphereRadius));
                double angle = Main.rand.NextDouble() * 2.0 * Math.PI;
                Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), Projectile.Center.Y + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<FlameDust>(), 0f, 0f, 0, default(Color), 1.5f);
                Dust.NewDust(new Vector2(Projectile.Center.X + radius * (float)Math.Cos(angle), Projectile.Center.Y + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<SmokeDust>(), 0f, 0f, 0, default(Color), 1.5f);
            }
            Projectile.damage = 1;


            UpdateDirectedMovement(player);
            if (!Projectile.active) return;
            Lighting.AddLight(Projectile.Center, Color.DarkRed.ToVector3() * 0.78f);
            base.Projectile.frameCounter++;
            if (base.Projectile.frameCounter > 6)
            {
                base.Projectile.frame++;
                base.Projectile.frameCounter = 0;
            }
            if (base.Projectile.frame >= Main.projFrames[base.Projectile.type])
            {
                base.Projectile.frame = 0;
            }
            if (Projectile.timeLeft >= 200)
            {
                SoundEngine.PlaySound(SoundID.Item69, base.Projectile.Center);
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
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;
            target.AddBuff(ModContent.BuffType<Burning2>(), 200);
            modPlayer.AwardSariaXp(1);
            SpawnExplosionOnce(player, modPlayer);
            SoundEngine.PlaySound(SoundID.Item116, base.Projectile.Center);
        }
        public override void Kill(int timeLeft)
        {
            Player player = Main.player[base.Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            SpawnExplosionOnce(player, modPlayer);
        }

        private void SpawnExplosionOnce(Player player, FairyPlayer modPlayer)
        {
            if (spawnedExplosion || Main.myPlayer != Projectile.owner)
            {
                return;
            }

            spawnedExplosion = true;
            int explosionType = ModContent.ProjectileType<Explosion>();
            if (!EruptionProjectileLimitGlobal.CanSpawn(Projectile.owner, explosionType))
            {
                return;
            }

            int index = Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                Vector2.Zero,
                explosionType,
                Projectile.damage,
                0f,
                Projectile.owner,
                player.whoAmI,
                modPlayer.HasEruptionClusterUpgrade ? 1f : 0f);
            if (index >= 0 && index < Main.maxProjectiles && Main.projectile[index].ModProjectile is Explosion explosion)
            {
                explosion.StationarySeekerBlast = true;
                Main.projectile[index].netUpdate = true;
            }
        }
    }
}
