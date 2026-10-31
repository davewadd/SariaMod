using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod;
namespace SariaMod.Items.Sapphire
{
    public class WaterBarrier : CircularHitboxProjectile
    {
        internal const int Diameter = 500;
        private Projectile sourceCore;
        private bool sourceLookupPerformed;
        private uint sourceLookupTick;

        internal bool FreezesEnemies
        {
            get
            {
                if (Projectile.ai[1] <= 0f) return false;
                int identity = (int)Projectile.ai[1] - 1;
                bool Matches(Projectile candidate) => candidate?.active == true
                    && candidate.owner == Projectile.owner && candidate.identity == identity
                    && candidate.ModProjectile is WaterSummon
                    && (uint)candidate.whoAmI < Main.maxProjectiles
                    && ReferenceEquals(Main.projectile[candidate.whoAmI], candidate);
                if (!Matches(sourceCore))
                {
                    if (sourceLookupPerformed && sourceLookupTick == Main.GameUpdateCount) return false;
                    sourceLookupPerformed = true;
                    sourceLookupTick = Main.GameUpdateCount;
                    sourceCore = null;
                    for (int i = 0; i < Main.maxProjectiles; i++)
                        if (Matches(Main.projectile[i])) { sourceCore = Main.projectile[i]; break; }
                }
                return sourceCore?.ModProjectile is WaterSummon summon && summon.IsInSnowBiome;
            }
        }

        public override void OnSpawn(IEntitySource source)
        {
            if (source is EntitySource_Parent { Entity: Projectile parent }
                && parent.ModProjectile is WaterSummon && parent.owner == Projectile.owner)
            {
                sourceCore = parent;
                Projectile.ai[1] = parent.identity + 1;
            }
        }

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
        public override void SetDefaults()
        {
            base.Projectile.width = Diameter;
            base.Projectile.height = Diameter;
            base.Projectile.alpha = 300;
            base.Projectile.friendly = true;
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
            Lighting.AddLight(base.Projectile.Center, 0f, 0.5f, 0f);
            int Yesh = ((player2.statManaMax2) / 8);
            int Yesh2 = ((player2.statManaMax2) / 5);
            int sariaLevel = modPlayer.Sarialevel;
            if (Projectile.timeLeft == 24)
            {
                WaterSummonPulseRipples.Start(Projectile);
                for (int i = 0; i < 50; i++)
                {
                    Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                    Dust d = Dust.NewDustPerfect(Projectile.Center, ModContent.DustType<BubbleDust2>(), speed * -WaterSummonPulseVisuals.NormalSpeed, Scale: WaterSummonPulseVisuals.NormalScale);
                    d.noGravity = true;
                    WaterSummonBubbleLight.TryAttach(d, Projectile);
                }
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Water2"), Projectile.Center);
            }
            Projectile.SariaBaseDamage();
            Projectile.damage -= (Projectile.damage) / 4;
            SapphireBarrierHealing.HealWaterFriendlyNPCs(Projectile.Hitbox, sariaLevel, WaterSummonPulseVisuals.NormalRadius);
            {
                if (SapphireBarrierHealing.IntersectsBarrierCircle(Projectile.Hitbox, player2.Hitbox, Projectile.width * 0.5f) && player2.active && (player2.team == player.team) && !player2.HasBuff(ModContent.BuffType<Healed>()))
                {
                    {
                        if (player.frozen == false)
                        {
                            player2.AddBuff(ModContent.BuffType<Veil>(), 10800);
                        }
                        if (player.frozen == true)
                        {
                            player2.AddBuff(ModContent.BuffType<Veil>(), 10780);
                        }
                        LifeDewBuff.ApplyToPlayer(player2, sariaLevel, SapphireBarrierHealing.WaterLifeDewDurationTicks);
                        player2.AddBuff(ModContent.BuffType<Healed>(), 30);
                        for (int i = 0; i < 50; i++)
                        {
                            Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                            Dust d = Dust.NewDustPerfect(player2.Center, ModContent.DustType<Healdust3>(), speed * 2, Scale: 2.1f);
                            d.noGravity = true;
                        }
                        SoundEngine.PlaySound(SoundID.DD2_DarkMageHealImpact, base.Projectile.Center);
                        if ((player2.statLife < player2.statLifeMax2) || (player2.statMana < player2.statManaMax2))
                        {
                            int healAmount = SapphireBarrierHealing.GetWaterPlayerHealAmount(player2, sariaLevel);
                            player2.statMana += Yesh;
                            player2.ManaEffect(Yesh);
                            player2.Heal(healAmount);
                        }
                    }
                }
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
            modPlayer.AwardSariaXp(1);
            knockback = 1f;
            int myPlayer = Main.myPlayer;
            if (Main.player[myPlayer].position.X + (float)(Main.player[myPlayer].width / 2) < Projectile.position.X + (float)(Projectile.width / 2))
            {
                hitDirection = 1;
            }
            else
            {
                hitDirection = -1;
            }
        }
    }
}
