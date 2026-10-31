using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Netcode;
namespace SariaMod.Items.Strange
{
    public class Locator : ModProjectile
    {
        private readonly LocatorShimmerVisuals shimmerVisuals = new LocatorShimmerVisuals();
        public override void Kill(int timeLeft) => shimmerVisuals.Clear();

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            Main.projFrames[base.Projectile.type] = 1;
            ProjectileID.Sets.MinionShot[base.Projectile.type] = true;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 100;
        }
        public override void SetDefaults()
        {
            base.Projectile.width = 100;
            base.Projectile.height = 100;
            base.Projectile.netImportant = true;
            base.Projectile.friendly = true;
            base.Projectile.ignoreWater = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 100;
            base.Projectile.minionSlots = 0f;
            base.Projectile.extraUpdates = 1;
            base.Projectile.penetrate = -1;
            base.Projectile.tileCollide = false;
            base.Projectile.timeLeft = 500;
            base.Projectile.minion = true;
        }
        private int HitCount;
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(HitCount);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            HitCount = (int)reader.ReadInt32();
        }
        public override bool MinionContactDamage()
        {
            return true;
        }
        public override bool? CanHitNPC(NPC target)
        {
            return base.Projectile.timeLeft < 400 && target.CanBeChasedBy(base.Projectile);
        }
        private const int sphereRadius = 3;
        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            Player player = Main.player[Projectile.owner];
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
            target.AddBuff(BuffID.Slow, 300);
            target.AddBuff(ModContent.BuffType<SariaCurse2>(), 50);
            if (player.HasBuff(ModContent.BuffType<StatLower>()))
            {
                for (int j = 0; j < 3; j++) //set to 2
                {
                    if (Main.myPlayer == Projectile.owner)
                    {
                        global::SariaMod.Gores.LocatorShard.Spawn(
                            Projectile.GetSource_FromThis(),
                            base.Projectile.Center + Utils.RandomVector2(Main.rand, 0f, 0f),
                            Vector2.One.RotatedByRandom(MathHelper.TwoPi) * 4f,
                            Projectile.owner);
                    }
                }
                Projectile.Kill();
            }

            // Spawn hit VFX at target center
            if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), target.Center, Projectile.velocity, ModContent.ProjectileType<LocatorHitVisual>(), 0, 0f, Projectile.owner);

            if (HitCount <= 0)
            {
                SoundEngine.PlaySound(SoundID.DD2_WitherBeastDeath, base.Projectile.Center);
            }
            if (HitCount == 1)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/AttackHit"), Projectile.Center);
            }
            if (HitCount >= 2)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/CriticalHit"), Projectile.Center);
            }
            if (player.HasBuff(ModContent.BuffType<Overcharged>()) && player.statMana >= 3)
            {
                player.statMana -= 3;
                player.manaRegenDelay = 30;
                if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), base.Projectile.Center + Utils.RandomVector2(Main.rand, 0f, 0f), Vector2.One.RotatedByRandom(6.2831854820251465) * 4f, ModContent.ProjectileType<LocatorSmall>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, base.Projectile.whoAmI);
            }
            FairyPlayer modPlayer = player.Fairy();
            modPlayer.AwardSariaXp(1);
            HitCount++;
            knockback /= 4;
        }
        public override void AI()
        {
            Player player = Main.player[Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            Projectile mother = Main.projectile[(int)base.Projectile.ai[1]];
            Projectile.knockBack = 10;
            
            shimmerVisuals.Update(Projectile);

            Projectile.SariaBaseDamage();
            Projectile.damage /= 3;
            if (Projectile.timeLeft >= 400)
            {
                Projectile.rotation += 0.095f;
            }
            if (Projectile.timeLeft < 400)
            {
                Projectile.aiStyle = 1;
            }
            float speedValue = 70f;
            float inertia = 20f;
            SariaCursorNetworking.PublishLocalCursor(Projectile);
            bool hasCursor = SariaCursorNetworking.TryGetCursor(Projectile.owner, out Vector2 mouse);
            mouse.X += 10f;
            mouse.Y -= 5f;
            Vector2 idlePosition = player.Center;
            idlePosition.Y -= 48f;
            float minionPositionOffsetX = (10 + Projectile.minionPos * 40) * -player.direction;
            idlePosition.X += minionPositionOffsetX;
            if (Projectile.timeLeft > 400 && hasCursor)
            {
                Vector2 direction2 = mouse - Projectile.Center;
                direction2.Normalize();
                direction2 *= speedValue;
                Projectile.velocity = (Projectile.velocity * (19 - 2) + direction2) / 22;
            }
            Vector2 vectorToIdlePosition = idlePosition - Projectile.Center;
            float distanceToIdlePosition = vectorToIdlePosition.Length();
            if (Main.myPlayer == player.whoAmI && distanceToIdlePosition > 200000f)
            {
                Projectile.position = idlePosition;
                Projectile.velocity *= 0.1f;
                Projectile.netUpdate = true;
            }
            float distanceFromTarget = 10f;
            Vector2 targetCenter = Projectile.position;
            bool foundTarget = false;
            if (player.HasMinionAttackTargetNPC && HitCount <= 0 && player.HeldItem.type == ModContent.ItemType<HealBall>())
            {
                NPC npc = Main.npc[player.MinionAttackTargetNPC];
                float between = Vector2.Distance(npc.Center, Projectile.Center);
                if (between < 2000f)
                {
                    distanceFromTarget = between;
                    targetCenter = npc.Center;
                    foundTarget = true;
                }
            }
            if (!foundTarget && HitCount <= 0 && player.HeldItem.type == ModContent.ItemType<HealBall>())
            {
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc.CanBeChasedBy())
                    {
                        float between = Vector2.Distance(npc.Center, player.Center);
                        bool closest = Vector2.Distance(Projectile.Center, targetCenter) > between;
                        bool inRange = between < distanceFromTarget;
                        bool closeThroughWall = between < 1000f;
                        if (((closest && inRange) || !foundTarget) && (closeThroughWall))
                        {
                            distanceFromTarget = between;
                            targetCenter = npc.Center;
                            foundTarget = true;
                        }
                    }
                }
            }
            if (HitCount >= 1)
            {
                foundTarget = true;
            }
            if (Projectile.timeLeft == 500)
            {
                SoundEngine.PlaySound(SoundID.DD2_SkyDragonsFuryShot, base.Projectile.Center);
            }
            if (distanceFromTarget > 40f && Projectile.timeLeft <= 400)
            {
                Vector2 direction = targetCenter - Projectile.Center;
                direction.Normalize();
                direction *= speedValue;
                Projectile.velocity = (Projectile.velocity * (inertia - 2) + direction) / inertia;
            }
        }
        
        public override bool PreDraw(ref Color lightColor)
        {
            shimmerVisuals.Draw(Projectile);
            return false;
        }
    }
}
