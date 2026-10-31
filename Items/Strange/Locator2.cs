using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public class Locator2 : ModProjectile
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
            writer.WriteVector2(new Vector2(Projectile.localAI[0], Projectile.localAI[1]));
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            HitCount = (int)reader.ReadInt32();
            Vector2 cachedCursor = reader.ReadVector2();
            Projectile.localAI[0] = cachedCursor.X;
            Projectile.localAI[1] = cachedCursor.Y;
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
                for (int j = 0; j < 3; j++)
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

            // Find Saria (mother) by type and owner instead of cached index
            Projectile mother = null;
            int ownerID = player.whoAmI;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (Main.projectile[i].active && Main.projectile[i].ModProjectile is Saria && Main.projectile[i].owner == ownerID)
                {
                    mother = Main.projectile[i];
                    break;
                }
            }

            // Kill safely if mother disappeared
            if (mother == null || !mother.active)
            {
                Projectile.Kill();
                return;
            }

            Projectile.knockBack = 10;

            shimmerVisuals.Update(Projectile);

            if (Projectile.timeLeft == 500)
            {
                SoundEngine.PlaySound(SoundID.DD2_SkyDragonsFuryShot, base.Projectile.Center);
            }
            Projectile.SariaBaseDamage();
            Projectile.damage /= 3;

            float baseSpeed = 70f;
            float inertia = 20f;

            // Orbit parameters
            float tOrbit = Main.GlobalTimeWrappedHourly;
            Vector2 orbitAnchor = mother.Center + new Vector2(0f, -80f);

            // index among Locator2 for spacing
            int myIndex = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                if (p.active && p.owner == Projectile.owner && p.type == Projectile.type && i < Projectile.whoAmI)
                    myIndex++;
            }

            Vector2 separation = Vector2.Zero;
            const float sepRange = 64f;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile p = Main.projectile[i];
                if (!p.active || p.owner != Projectile.owner || p.type != Projectile.type || p.whoAmI == Projectile.whoAmI)
                    continue;

                float dist = Vector2.Distance(Projectile.Center, p.Center);
                if (dist > 0.01f && dist < sepRange)
                    separation += (Projectile.Center - p.Center) * (0.8f / dist);
            }

            float phase = tOrbit * 2.2f + myIndex * 0.9f;
            Vector2 orbitOffset = new Vector2((float)Math.Cos(phase) * 70f, (float)Math.Sin(phase * 1.6f) * 26f);
            Vector2 desiredOrbitPos = orbitAnchor + orbitOffset;

            // Phase 1 (timeLeft > 400): circle above Saria instead of going to mouse
            if (Projectile.timeLeft > 400)
            {
                Vector2 to = (desiredOrbitPos + separation) - Projectile.Center;
                Vector2 desiredVel = to.SafeNormalize(Vector2.Zero) * 18f;
                Projectile.velocity = (Projectile.velocity * (14f - 1f) + desiredVel) / 14f;

                Projectile.rotation += 0.095f;
                return;
            }

            // On the frame we switch into the attack phase, dip to center then start straight shot
            if (Projectile.timeLeft == 400)
            {
                Projectile.Center = mother.Center;
                Projectile.velocity = Vector2.Zero;

                // Only the owner caches the aim target
                if (Main.myPlayer == Projectile.owner)
                {
                    Vector2 aimTarget = Main.MouseWorld;

                    // In LinkCable mode with no ZtargetReal, aim at the closest enemy to Saria
                    if (mother.ModProjectile is Saria sariaMP && sariaMP.LinkCableFollowActive)
                    {
                        bool hasZtarget = false;
                        int ztargetType = ModContent.ProjectileType<ZtargetReal>();
                        for (int i = 0; i < Main.maxProjectiles; i++)
                        {
                            if (Main.projectile[i].active && Main.projectile[i].owner == Projectile.owner && Main.projectile[i].type == ztargetType)
                            {
                                hasZtarget = true;
                                break;
                            }
                        }
                        if (!hasZtarget)
                        {
                            float closestDist = float.MaxValue;
                            for (int i = 0; i < Main.maxNPCs; i++)
                            {
                                NPC npc = Main.npc[i];
                                if (!npc.CanBeChasedBy()) continue;
                                float dist = Vector2.Distance(npc.Center, mother.Center);
                                if (dist < closestDist)
                                {
                                    closestDist = dist;
                                    aimTarget = npc.Center;
                                }
                            }
                        }
                    }

                    Projectile.localAI[0] = aimTarget.X;
                    Projectile.localAI[1] = aimTarget.Y;
                    Projectile.netUpdate = true;
                }
            }

            // Phase 2 (400..?): fire straight from Saria center toward cached cursor
            if (Projectile.timeLeft <= 400 && Projectile.timeLeft > 300)
            {
                Vector2 target = new Vector2(Projectile.localAI[0], Projectile.localAI[1]);
                Vector2 dir = (target - mother.Center).SafeNormalize(Vector2.UnitX);

                // Accelerate like normal locator
                float lerp = (400f - Projectile.timeLeft) / 100f;
                float s = MathHelper.Lerp(18f, baseSpeed, MathHelper.Clamp(lerp, 0f, 1f));
                Projectile.velocity = dir * s;
                Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
                return;
            }

            // Phase 3 (after the "fall" time): orbit above Saria again with separation
            {
                Vector2 to = (desiredOrbitPos + separation) - Projectile.Center;
                Vector2 desiredVel = to.SafeNormalize(Vector2.Zero) * 18f;
                Projectile.velocity = (Projectile.velocity * (14f - 1f) + desiredVel) / 14f;
                Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;

                // still allow hitting only when in the normal attack window
                if (Projectile.timeLeft < 400)
                    Projectile.aiStyle = 1;
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            shimmerVisuals.Draw(Projectile);
            return false;
        }
    }
}
