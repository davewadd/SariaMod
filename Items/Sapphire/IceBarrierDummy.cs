using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod;
using SariaMod.Gores;
using SariaMod.Netcode;

namespace SariaMod.Items.Sapphire
{
    public class IceBarrierDummy : CircularHitboxProjectile
    {
        private readonly IceBarrierBurstVisuals burstVisuals = new IceBarrierBurstVisuals();

        private static readonly SoundStyle IceBarrierBreakSound =
            new SoundStyle("SariaMod/Sounds/Water2")
            {
                PitchVariance = 0.08f
            };

        public override string Texture => "SariaMod/Items/Sapphire/IceBarrier";

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 8;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            Main.projFrames[base.Projectile.type] = 1;
        }

        public override bool? CanCutTiles()
        {
            return false;
        }

        public override bool? CanDamage()
        {
            return false;
        }

        public override void SetDefaults()
        {
            base.Projectile.width = 250;
            base.Projectile.height = 250;
            base.Projectile.alpha = 300;
            base.Projectile.friendly = false;
            base.Projectile.tileCollide = false;
            base.Projectile.penetrate = -1;
            base.Projectile.timeLeft = 4;
            base.Projectile.ignoreWater = true;
            Projectile.timeLeft = 24;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 160;
        }

        public override void AI()
        {
            Player player = Main.player[base.Projectile.owner];
            Player player2 = Main.LocalPlayer;
            FairyPlayer modPlayer = player.Fairy();
            burstVisuals.Update(Projectile, GetCircularHitboxRadius());
            int Yesh = ((player2.statManaMax2) / 8);
            int Yesh2 = ((player2.statManaMax2) / 5);
            int sariaLevel = modPlayer.Sarialevel;
            if (Projectile.timeLeft == 24)
            {
                SoundEngine.PlaySound(IceBarrierBreakSound, Projectile.Center);
            }
            Projectile.SariaBaseDamage();
            Projectile.damage = 0;
            SapphireBarrierHealing.HealIceFriendlyNPCs(Projectile.Hitbox, sariaLevel);
            {
                if (SapphireBarrierHealing.IntersectsBarrierCircle(Projectile.Hitbox, player2.Hitbox, SapphireBarrierHealing.HealingRadius)
                    && player2.active
                    && (player2.team == player.team)
                    && !player2.HasBuff(ModContent.BuffType<Healed2>()))
                {
                    {
                        int lifeDewDuration = player2 == player
                            ? SapphireBarrierHealing.IceOwnerLifeDewDurationTicks
                            : SapphireBarrierHealing.IceTeamLifeDewDurationTicks;
                        LifeDewBuff.ApplyToPlayer(player2, sariaLevel, lifeDewDuration);
                        SapphireBarrierHealing.ApplyIceBarrierSnowFrostburn(player2);
                        player2.AddBuff(ModContent.BuffType<Healed2>(), 30);
                        for (int i = 0; i < 50 && VisualDustLimiter.TryReserveHalfCapacitySlot(); i++)
                        {
                            Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                            Dust d = Dust.NewDustPerfect(player2.Center, ModContent.DustType<Healdust3>(), speed * 2, Scale: 2.1f);
                            d.noGravity = true;
                        }
                        SoundEngine.PlaySound(SoundID.DD2_DarkMageHealImpact, base.Projectile.Center);
                        if ((player2.statLife < player2.statLifeMax2) || (player2.statMana < player2.statManaMax2))
                        {
                            player2.statMana += Yesh;
                            player2.ManaEffect(Yesh);
                            int playerHealAmount = player2 == player
                                ? SapphireBarrierHealing.GetIceOwnerPlayerHealAmount(player2, sariaLevel)
                                : SapphireBarrierHealing.GetIceTeamPlayerHealAmount(player2, sariaLevel);
                            player2.Heal(playerHealAmount);
                        }
                    }
                }
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            return false;
        }

        protected override float GetCircularHitboxDiameter()
        {
            return SapphireBarrierHealing.ProjectileCollisionRadius * 2f;
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            damage = 0;
            knockback = 0f;
        }
    }
}
