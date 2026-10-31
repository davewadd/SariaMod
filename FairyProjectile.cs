using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Strange;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Buffs;
using SariaMod.Dusts;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ModLoader.IO;
using SariaMod.Items.zDinner;
using SariaMod.Items;
using SariaMod.Gores;
using SariaMod.Performance;
namespace SariaMod
{
    public class FairyProjectile : GlobalProjectile
    {
        public float spawnedPlayerMinionDamageValue = 1f;
        public int spawnedPlayerMinionProjectileDamageValue;
        public int TestingStaffDamageOverride = -1;
        internal int FlashBarrierTrailTicks;
        internal PsychicShimmerDust.TrailHandle FlashBarrierTrail;
        internal bool FlashBarrierReflected;
        public bool overridesMinionDamagePrevention;
        public bool SariaisThinking;
        public int UITextCounter;
        public override bool InstancePerEntity => true;
        public override bool? CanHitNPC(Projectile projectile, NPC target)
        {
            if (projectile?.ModProjectile is LocatorPellet && projectile.type >= ProjectileID.Count) return null;
            return NpcFrozenController.IsCorpse(target) && SapphireColdStatus.PreservesFrozenRemains(projectile) ? false : null;
        }

        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            TestingStaffDamageOverride = -1;
            FlashBarrierTrailTicks = 0;
            FlashBarrierTrail = null;
            FlashBarrierReflected = false;

            if (source is EntitySource_ItemUse itemUseSource
                && itemUseSource.Item.ModItem is TestingStaff)
            {
                TestingStaffDamageOverride = projectile.damage;
            }
            else if (source is EntitySource_Parent parentSource
                && parentSource.Entity is Projectile parentProjectile
                && SupportsTestingStaffDamage(projectile.type))
            {
                int parentDamageOverride = parentProjectile.Fairy().TestingStaffDamageOverride;
                if (parentDamageOverride >= 0)
                {
                    TestingStaffDamageOverride = InheritsFullTestingStaffDamage(
                        parentProjectile.type,
                        projectile.type)
                            ? parentDamageOverride
                            : projectile.damage;
                }
            }

            if (TestingStaffDamageOverride >= 0)
                projectile.damage = TestingStaffDamageOverride;
        }

        public override void PostAI(Projectile projectile)
        {
            if (FlashBarrierReflected)
            {
                projectile.friendly = true;
                projectile.hostile = false;
            }
            if (TestingStaffDamageOverride >= 0)
                projectile.damage = TestingStaffDamageOverride;

            SariaFireWarmth.ApplyAroundProjectile(projectile);
            if (projectile.ModProjectile is RovaBeam rovaBeam)
                rovaBeam.ApplyFireWarmth();
        }

        public override void SendExtraAI(
            Projectile projectile,
            BitWriter bitWriter,
            BinaryWriter binaryWriter)
        {
            bool hasTestingStaffDamage = TestingStaffDamageOverride >= 0;
            bitWriter.WriteBit(hasTestingStaffDamage);
            if (hasTestingStaffDamage)
                binaryWriter.Write(TestingStaffDamageOverride);
            bitWriter.WriteBit(FlashBarrierTrailTicks > 0);
            if (FlashBarrierTrailTicks > 0) binaryWriter.Write((byte)FlashBarrierTrailTicks);
            bitWriter.WriteBit(FlashBarrierReflected);
            if (FlashBarrierReflected)
            {
                binaryWriter.Write(projectile.tileCollide);
                binaryWriter.Write(projectile.timeLeft);
            }
        }

        public override void ReceiveExtraAI(
            Projectile projectile,
            BitReader bitReader,
            BinaryReader binaryReader)
        {
            TestingStaffDamageOverride = bitReader.ReadBit()
                ? binaryReader.ReadInt32()
                : -1;
            FlashBarrierTrailTicks = bitReader.ReadBit() ? binaryReader.ReadByte() : 0;
            FlashBarrierReflected = bitReader.ReadBit();
            if (FlashBarrierReflected)
            {
                projectile.friendly = true;
                projectile.hostile = false;
                projectile.tileCollide = binaryReader.ReadBoolean();
                projectile.timeLeft = Math.Clamp(binaryReader.ReadInt32(), 1, 36000);
            }
        }

        private static bool SupportsTestingStaffDamage(int projectileType)
        {
            return projectileType == ModContent.ProjectileType<ColdWaveCenter>()
                || projectileType == ModContent.ProjectileType<ColdWaveHitBox>()
                || projectileType == ModContent.ProjectileType<Flame>()
                || projectileType == ModContent.ProjectileType<Locator>()
                || projectileType == ModContent.ProjectileType<LocatorSmall>()
                || projectileType == ModContent.ProjectileType<LocatorPellet>()
                || projectileType == ModContent.ProjectileType<Explosion>()
                || projectileType == ModContent.ProjectileType<Explosion2>()
                || projectileType == ModContent.ProjectileType<Explosion3>();
        }

        private static bool InheritsFullTestingStaffDamage(int parentType, int projectileType)
        {
            return (parentType == ModContent.ProjectileType<ColdWaveCenter>()
                        && projectileType == ModContent.ProjectileType<ColdWaveHitBox>())
                || (parentType == ModContent.ProjectileType<Explosion>()
                        && (projectileType == ModContent.ProjectileType<Flame>()
                            || projectileType == ModContent.ProjectileType<Explosion3>()));
        }

        public override void AI(Projectile projectile)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.GlobalProjectileAI);

            // Projectile.Update decrements before calling AI, so the final
            // sub-update is -1, including shots with no extra updates.
            if (FlashBarrierTrailTicks > 0 && projectile.numUpdates < 0)
            {
                if (!Main.dedServ
                    && Main.netMode != NetmodeID.Server)
                {
                    FlashBarrier.SpawnReflectionTrail(projectile, this);
                }
                FlashBarrierTrailTicks--;
            }

            Player player = Main.player[projectile.owner];
            if (projectile.ModProjectile is Saria modProjectile)
            {
                if (modProjectile.Transform == 0)
                {
                    player.Fairy().PlayerisPsychic = true;
                    if (player.Fairy().SariaUnlockPsychic2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockPsychic2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 1)
                {
                    player.Fairy().PlayerisWater = true;
                    if (player.Fairy().SariaUnlockWater2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockWater2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 2)
                {
                    player.Fairy().PlayerisFire = true;
                    if (player.Fairy().SariaUnlockFire2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockFire2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 3)
                {
                    player.Fairy().PlayerisElectric = true;
                    if (player.Fairy().SariaUnlockElectric2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockElectric2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 4)
                {
                    player.Fairy().PlayerisRock = true;
                    if (player.Fairy().SariaUnlockRock2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockRock2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 5)
                {
                    player.Fairy().PlayerisBug = true;
                    if (player.Fairy().SariaUnlockBug2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockBug2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 6)
                {
                    player.Fairy().PlayerisGhost = true;
                    if (player.Fairy().SariaUnlockGhost2)
                    {
                        player.Fairy().PlayercanCharge = true;
                    }
                    if (!player.Fairy().SariaUnlockGhost2)
                    {
                        player.Fairy().PlayercanCharge = false;
                    }
                }
                if (modProjectile.Transform == 7)
                {
                    player.Fairy().PlayerisFairy = true;
                    player.Fairy().PlayercanCharge = true;
                }
            }
            if (projectile.ModProjectile is Saria modProjectile2 && modProjectile2.ChangeForm >= 1)
            {
                SariaisThinking = true;
            }
            else
            {
                SariaisThinking = false;
            }
            bool flashThreat = Main.netMode != NetmodeID.MultiplayerClient && FlashBarrier.IsThreat(projectile);
            bool dinnerThreat = projectile.active && !projectile.friendly && projectile.hostile;
            if ((!flashThreat && !dinnerThreat) || projectile.minion || projectile.sentry) return;
            int flashType = ModContent.ProjectileType<FlashBarrier>();
            int dinnerType = ModContent.ProjectileType<ReflectingProjectile>();
            // Only projectiles which a shield can reflect need a shield scan.
            int projectileSlotsScanned = 0;
            using (PerformanceProfiler.Measure(PerformanceCategory.ProjectileReflectionScan))
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    projectileSlotsScanned++;
                    Projectile shield = Main.projectile[i];
                    // Check if the projectile is a "HoveringArea" and is active
                    if (shield.active && (shield.type == dinnerType || shield.type == flashType))
                    {
                        // Check for collision between the shield and another projectile
                        bool isFlashBarrier = shield.type == flashType;
                        bool canReflect = isFlashBarrier ? flashThreat : dinnerThreat;
                        if (canReflect && i != projectile.whoAmI)
                        {
                            // Check if the other projectile is within the shield's hitbox
                            bool intersects = isFlashBarrier
                                ? FlashBarrier.Intersects(shield, projectile.Hitbox)
                                : shield.Hitbox.Intersects(projectile.Hitbox);
                            if (intersects)
                            {
                                int previousOwner = projectile.owner;
                                int previousIdentity = projectile.identity;
                                // Capture the incoming side before homing/reflection
                                // changes velocity, ownership or the barrier's size.
                                if (isFlashBarrier && shield.ModProjectile is FlashBarrier hitBarrier)
                                    hitBarrier.OnProjectileReflection(projectile.Center, projectile.velocity);
                                // A projectile has collided, so reflect it
                                Player shieldOwner = shield.owner >= 0 && shield.owner < Main.maxPlayers
                                    ? Main.player[shield.owner] : null;
                                NPC target = projectile.Center.MinionHoming(500f, isFlashBarrier ? shieldOwner : player);
                                if (target != null && isFlashBarrier)
                                {
                                    projectile.tileCollide = false;
                                    projectile.timeLeft = 200;
                                    projectile.velocity = projectile.DirectionTo(target.Center) * 20f;
                                }
                                else
                                {
                                    projectile.velocity *= -1f;
                                }
                                // Change ownership to the player to make it friendly
                                projectile.friendly = true;
                                projectile.hostile = false;
                                projectile.damage *= 2;
                                projectile.owner = shield.owner;
                                if (Main.netMode != NetmodeID.MultiplayerClient && (!isFlashBarrier || Main.netMode == NetmodeID.SinglePlayer))
                                    Netcode.PsychicPelletSources.Reassign(projectile);
                                // Prevent the same projectile from being reflected again immediately
                                projectile.netUpdate = true;
                                if (isFlashBarrier)
                                {
                                    FlashBarrierReflected = true;
                                    FlashBarrier.PlayReflectionFeedback(projectile, this);
                                    Netcode.FlashBarrierReflectionNetworking.Publish(projectile, previousOwner, previousIdentity);
                                }
                                // Reflection clears hostility, so later shields cannot act.
                                break;
                            }
                        }
                    }
                }
            }
            PerformanceProfiler.IncrementCounter(
                PerformanceCounter.ProjectileSlotsScanned,
                projectileSlotsScanned);
        }
        public override void ModifyHitNPC(Projectile projectile, NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            // Register the cold state before damage so lethal Sapphire ice hits
            // can use the same blue tint and ice-themed gore path.
            SapphireColdStatus.ApplyFromProjectileHit(projectile, target);
        }

        public override void OnHitNPC(Projectile projectile, NPC target, int damage, float knockback, bool crit)
        {
            PsychicFieldSystem.SpawnPelletsForProjectileHit(projectile, target);

            // Every damaging projectile implemented by the Ruby fire form can
            // authorize burned death gores. The marker only survives this
            // update, so nonlethal hits do not permanently tag the NPC.
            Type projectileType = projectile.ModProjectile?.GetType();
            bool isRubyFireProjectile = projectileType?.Namespace == "SariaMod.Items.Ruby";
            bool hasIceGoreEffect = target.HasBuff(ModContent.BuffType<EnemyFrozen>())
                || FrozenNPCVisualManager.HasChilledGoreEffect(target.whoAmI);
            if (isRubyFireProjectile && projectile.damage > 0 && !hasIceGoreEffect)
                target.GetGlobalNPC<FairyGlobalNPC>().RovaBurnedHit = true;
        }

        public static void DrawCenteredAndAfterimage(Projectile projectile, Color lightColor, int trailingMode, int typeOneDistanceMultiplier = 1, Texture2D texture = null, bool drawCentered = true)
        {
            if (texture == null)
            {
                texture = TextureAssets.Projectile[projectile.type].Value;
            }
            int frameHeight = texture.Height / Main.projFrames[projectile.type];
            int frameY = frameHeight * projectile.frame;
            float scale = projectile.scale;
            float rotation = projectile.rotation;
            Rectangle rectangle = new Rectangle(0, frameY, texture.Width, frameHeight);
            Vector2 origin = rectangle.Size() / 2f;
            SpriteEffects spriteEffects = SpriteEffects.None;
            if (projectile.spriteDirection == -1)
            {
                spriteEffects = SpriteEffects.FlipHorizontally;
            }
            if (FairyConfig.Instance.Afterimages)
            {
                Vector2 centerOffset = (drawCentered ? (projectile.Size / 2f) : Vector2.Zero);
                switch (trailingMode)
                {
                    case 0:
                        {
                            for (int i = 0; i < projectile.oldPos.Length; i++)
                            {
                                Vector2 drawPos = projectile.oldPos[i] + centerOffset - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
                                Color color = projectile.GetAlpha(lightColor) * ((float)(projectile.oldPos.Length - i) / (float)projectile.oldPos.Length);
                                Main.spriteBatch.Draw(texture, drawPos, rectangle, color, rotation, origin, scale, spriteEffects, 0f);
                            }
                            break;
                        }
                    case 1:
                        {
                            Color drawColor = projectile.GetAlpha(lightColor);
                            int afterimageCount = ProjectileID.Sets.TrailCacheLength[projectile.type];
                            for (int k = 0; k < afterimageCount; k += typeOneDistanceMultiplier)
                            {
                                Vector2 drawPos2 = projectile.oldPos[k] + centerOffset - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
                                if (k > 0)
                                {
                                    float colorMult = afterimageCount - k;
                                    drawColor *= colorMult / ((float)afterimageCount * 1.5f);
                                }
                                Main.spriteBatch.Draw(texture, drawPos2, rectangle, drawColor, rotation, origin, scale, spriteEffects, 0f);
                            }
                            break;
                        }
                    case 2:
                        {
                            for (int j = 0; j < projectile.oldPos.Length; j++)
                            {
                                float afterimageRot = projectile.oldRot[j];
                                SpriteEffects sfxForThisAfterimage = ((projectile.oldSpriteDirection[j] == -1) ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
                                Vector2 drawPos3 = projectile.oldPos[j] + centerOffset - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
                                Color color2 = projectile.GetAlpha(lightColor) * ((float)(projectile.oldPos.Length - j) / (float)projectile.oldPos.Length);
                                Main.spriteBatch.Draw(texture, drawPos3, rectangle, color2, afterimageRot, origin, scale, sfxForThisAfterimage, 0f);
                            }
                            break;
                        }
                }
            }
            if (!FairyConfig.Instance.Afterimages || ProjectileID.Sets.TrailCacheLength[projectile.type] <= 0)
            {
                Vector2 startPos = (drawCentered ? projectile.Center : projectile.position);
                Main.spriteBatch.Draw(texture, startPos - Main.screenPosition + new Vector2(0f, projectile.gfxOffY), rectangle, projectile.GetAlpha(lightColor), rotation, origin, scale, spriteEffects, 0f);
            }
        }
        public static void HomeInOnNPC(Projectile projectile, bool ignoreTiles, float distanceRequired, float homingVelocity, float N)
        {
            Vector2 center = projectile.Center;
            bool homeIn = false;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                if (Main.npc[i].CanBeChasedBy(projectile))
                {
                    float extraDistance = Main.npc[i].width / 2 + Main.npc[i].height / 2;
                    bool canHit = true;
                    if (extraDistance < distanceRequired && !ignoreTiles)
                    {
                        canHit = Collision.CanHit(projectile.Center, 1, 1, Main.npc[i].Center, 1, 1);
                    }
                    if (Vector2.Distance(Main.npc[i].Center, projectile.Center) < distanceRequired + extraDistance && canHit)
                    {
                        center = Main.npc[i].Center;
                        break;
                    }
                }
            }
            if (!projectile.friendly)
            {
                homeIn = false;
            }
            if (homeIn)
            {
                Vector2 homeInVector = projectile.DirectionTo(center);
                if (homeInVector.HasNaNs())
                {
                    homeInVector = Vector2.UnitY;
                }
                projectile.velocity = (projectile.velocity * N + homeInVector * homingVelocity) / (N + 1f);
            }
        }
    }
}
