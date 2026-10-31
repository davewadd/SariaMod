using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Items;
using SariaMod.Items.Strange;
using SariaMod.Netcode.SariaSoundSync;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SariaMod.Items.zTalking;
using SariaMod.Items.Topaz;
using SariaMod.Items.Ruby;
using SariaMod.Items.Amethyst;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Amber;
using SariaMod.Items.Emerald;
namespace SariaMod
{
    public static class SariaResources
    {
        // Lookup table: Transform value (0-5) -> Ztarget projectile type
        private static readonly int?[] ZtargetTypes = new int?[6]
        {
            ModContent.ProjectileType<Ztarget2>(), // Transform 0
            ModContent.ProjectileType<Ztarget3>(), // Transform 1
            ModContent.ProjectileType<Ztarget4>(), // Transform 2
            ModContent.ProjectileType<Ztarget5>(), // Transform 3
            ModContent.ProjectileType<Ztarget6>(), // Transform 4
            null                                     // Transform 5 (unused)
        };

        public static void Ztargets(this Projectile projectile, int ChannelState, int Transform)
        {
            if (projectile.ModProjectile is Saria weakSaria && weakSaria.IsSummonWeakened) return;
            if (Main.netMode == NetmodeID.Server
                || Main.myPlayer != projectile.owner)
            {
                return;
            }

            Player player = Main.player[projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            if (Transform == 2
                && (!modPlayer.SariaLeftControlDown
                    || player.HeldItem.type != ModContent.ItemType<HealBall>()
                    || modPlayer.SariaRightControlDown))
            {
                return;
            }

            if (Transform >= 0 && Transform < ZtargetTypes.Length && ZtargetTypes[Transform].HasValue && ChannelState > 40)
            {
                int ztargetType = ZtargetTypes[Transform].Value;
                if (player.ownedProjectileCounts[ztargetType] <= 0f)
                {
                    Vector2 spawnPos = Main.MouseWorld;
                    Projectile.NewProjectile(projectile.GetSource_FromThis(), spawnPos.X, spawnPos.Y, 0, 0, ztargetType, (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                }
                else if ((Transform == 0 || Transform == 1)
                    && projectile.ModProjectile is Saria chargingSaria && chargingSaria.IsCharging > 0
                    && player.HeldItem.type == ModContent.ItemType<HealBall>()
                    && modPlayer.SariaLeftControlDown
                    && modPlayer.SariaRightControlDown
                    && modPlayer.HealBallRightHoldActive)
                {
                    // Only the owner moves the charge marker. Position sync also
                    // preserves its final placement when either hold is released.
                    Vector2 cursorPosition = Main.MouseWorld;
                    for (int i = 0; i < Main.maxProjectiles; i++)
                    {
                        Projectile target = Main.projectile[i];
                        if (!target.active || target.owner != projectile.owner || target.type != ztargetType)
                            continue;

                        if (target.Center != cursorPosition || target.velocity != Vector2.Zero)
                        {
                            target.Center = cursorPosition;
                            target.velocity = Vector2.Zero;
                            target.netUpdate = true;
                        }
                    }
                }
            }
        }
        public static void SariaAttacks(this Projectile projectile, int Transform, int CantAttackTimer, int ChannelAttack, bool foundTarget, Vector2 targetCenter)
        {
            if (projectile.ModProjectile is Saria weakSaria && weakSaria.IsSummonWeakened) return;
            Player player = Main.player[projectile.owner];
            Player player2 = Main.LocalPlayer;
            FairyPlayer modPlayer = player.Fairy();
            int owner = player.whoAmI;
            // Sentry-mode test Sarias (Saria.TestSpawn.cs) attack as if HealBall were held.
            bool holdingHealBall = player.HeldItem.type == ModContent.ItemType<HealBall>()
                || projectile.ModProjectile is Saria { TestSariaAttacksFreely: true };
            for (int U = 0; U < 1000; U++)
            {
                if (Main.projectile[U].active && Main.projectile[U].ModProjectile is Saria modProjectile && U == projectile.whoAmI && ((Main.projectile[U].owner == owner)))
                {
                    if (projectile.ai[0] == 4)
                    {
                        projectile.ai[1] -= 1; //reduce timer
                        if (projectile.ai[1] == 0)
                        {
                            projectile.ai[0] = 0; //once at 0, back to normal behavior
                        }
                    }
                    if (projectile.ai[0] == 3 && Transform != 3) //recovery setup
                    {
                        projectile.ai[1] = 4; //4 cycles recovery between shots, adjust this for how long she waits between swipes
                        projectile.ai[0] = 4;
                    }
                    if (projectile.ai[0] == 3 && Transform == 3)
                    {
                        projectile.ai[1] = 10; //4 cycles recovery between shots, adjust this for how long she waits between swipes
                        projectile.ai[0] = 4;
                    }
                    if (projectile.ai[0] == 2)
                    {
                        projectile.frame++; //increment attack frame
                        projectile.frameCounter += 20;
                        if (projectile.frame < 44)
                        {
                            projectile.frame = 44;
                        }
                        if (projectile.frame == 44)
                        {
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hover"), projectile.Center);
                        }
                        if (projectile.frame == 46)
                        {
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Step2"), projectile.Center);
                        }
                        if (projectile.frame == 45)
                        {
                            projectile.frameCounter = 8;
                        }
                        if (projectile.frame > 50 && projectile.frame < 54)
                        {
                            projectile.frameCounter = 18;
                        }
                        if (projectile.frame >= 54)
                        {
                            projectile.frameCounter = 15;
                        }
                        if (projectile.frame == 53)
                        {
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hover"), projectile.Center);
                        }
                        ///////////Transform Attacks
                        if (CantAttackTimer <= 0 && !player.HasBuff(ModContent.BuffType<HealpulseBuff>()))
                        {
                            if (Transform == 0)
                            {
                                if (ChannelAttack == 1 && (projectile.frame == 49))
                                {
                                    if (CantAttackTimer <= 0)
                                    {
                                        for (int i = 0; i < Main.maxProjectiles; i++)
                                        {
                                            if (Main.projectile[i].active
                                                && Main.projectile[i].owner == projectile.owner
                                                && Main.projectile[i].ModProjectile is Ztarget2 psychicCharge
                                                && psychicCharge.ChannelTimer >= PsychicFieldSystem.GetRequiredChargeTicks(player))
                                            {
                                                PsychicFieldSystem.TrySummonFieldFromCharge(projectile, Main.projectile[i]);
                                                break;
                                            }
                                        }
                                        modProjectile.CantAttackTimer = 200;
                                    }
                                }
                                if (ChannelAttack == 0)
                                {
                                    if (projectile.frame == 48) modProjectile.BeginPsychicAttack();
                                }
                            }
                            else if (Transform == 1)
                            {
                                if (ChannelAttack == 1 && (projectile.frame == 49))
                                {
                                    if (CantAttackTimer <= 0)
                                    {
                                        for (int i = 0; i < 1000; i++)
                                        {
                                            if (Main.projectile[i].active && Main.projectile[i].ModProjectile is Ztarget3 modprojectile && modprojectile.Stage >= 3 && i != projectile.whoAmI && ((Main.projectile[i].owner == owner)))
                                            {
                                                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/WaterForm"), projectile.Center);
                                                if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 40, projectile.position.Y + 20, 0, 0, ModContent.ProjectileType<WaterCheck>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                modProjectile.CantAttackTimer = 200;
                                            }
                                            else if (Main.projectile[i].active && Main.projectile[i].ModProjectile is Ztarget3 modprojectile2 && modprojectile2.Stage < 3 && i != projectile.whoAmI && ((Main.projectile[i].owner == owner)))
                                            {
                                                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Error"), projectile.Center);
                                                modProjectile.CantAttackTimer = 200;
                                            }
                                        }
                                    }
                                }
                                if (ChannelAttack == 0
                                    && projectile.frame == 45
                                    && player.ownedProjectileCounts[ModContent.ProjectileType<IceBarrier>()] <= 0f
                                    && player.ownedProjectileCounts[ModContent.ProjectileType<IceBarrierDummy>()] <= 0f)
                                {
                                    if (Main.netMode == NetmodeID.SinglePlayer)
                                    {
                                        SoundEngine.PlaySound(SoundID.Item20, projectile.Center);
                                        SoundEngine.PlaySound(SoundID.Item28, projectile.Center);
                                    }
                                    else if (Main.myPlayer == projectile.owner)
                                    {
                                        SoundEngine.PlaySound(SoundID.Item20, projectile.Center);
                                        SoundEngine.PlaySound(SoundID.Item28, projectile.Center);
                                        if (Main.netMode == NetmodeID.MultiplayerClient || Main.netMode == NetmodeID.Server)
                                        {
                                            ModPacket packet = SariaMod.Instance.GetPacket();
                                            SariaSoundSyncMessage.Write(packet, projectile, SariaSoundId.IceBarrier1);
                                            packet.Send();
                                            packet = SariaMod.Instance.GetPacket();
                                            SariaSoundSyncMessage.Write(packet, projectile, SariaSoundId.IceBarrier2);
                                            packet.Send();
                                        }
                                    }
                                    int barrierType = holdingHealBall
                                        ? ModContent.ProjectileType<IceBarrier>()
                                        : ModContent.ProjectileType<IceBarrierDummy>();
                                    if (Main.myPlayer == projectile.owner)
                                    {
                                        Vector2 barrierPosition = projectile.position + new Vector2(40f, 20f);
                                        if (SariaAttackMarkedSpot.TryGetMarkedProjectileSpawnPosition(
                                            projectile,
                                            out Vector2 markedBarrierPosition))
                                        {
                                            barrierPosition = markedBarrierPosition;
                                        }

                                        Projectile.NewProjectile(
                                            projectile.GetSource_FromThis(),
                                            barrierPosition,
                                            Vector2.Zero,
                                            barrierType,
                                            (int)(projectile.damage),
                                            0f,
                                            projectile.owner,
                                            player.whoAmI,
                                            projectile.whoAmI);
                                    }
                                }
                                if (ChannelAttack == 0 && projectile.frame == 45)
                                {
                                    if (foundTarget
                                        && (Main.myPlayer == projectile.owner)
                                        && (holdingHealBall || player.GetModPlayer<FairyPlayer>().LinkCable))
                                    {
                                        Vector2 handPosition =
                                            WaterBall.GetHandPosition(projectile);
                                        Vector2 startupPosition = handPosition;
                                        bool usedMarkedStartupPosition =
                                            SariaAttackMarkedSpot.TryGetMarkedProjectileSpawnPosition(
                                            projectile,
                                            out Vector2 markedStartupPosition);
                                        if (usedMarkedStartupPosition)
                                        {
                                            startupPosition = markedStartupPosition;
                                        }

                                        SariaDebug.LogSilent(
                                            "WaterBall",
                                            $"Saria startup spawn frame={projectile.frame} "
                                                + $"marked={usedMarkedStartupPosition} "
                                                + $"hand={handPosition} "
                                                + $"requestedCenter={startupPosition}.");

                                        int waterBallIndex =
                                            SariaAttackAttachment.SpawnFollowingProjectile(
                                            projectile,
                                            startupPosition,
                                            Vector2.Zero,
                                            ModContent.ProjectileType<IceImbuedWaterBall>(),
                                            projectile.damage,
                                            0f,
                                            projectile.owner,
                                            projectile.frame,
                                            51,
                                            projectile.whoAmI,
                                            1f);
                                        if (Main.projectile.IndexInRange(waterBallIndex))
                                        {
                                            Projectile waterBall = Main.projectile[waterBallIndex];
                                            if (waterBall.ModProjectile is IceImbuedWaterBall plannedBall && modProjectile.AutomaticWaterAim)
                                            {
                                                plannedBall.AutomaticPlacementPending = true;
                                                plannedBall.AutomaticPlacementFallback = targetCenter;
                                            }
                                            SariaDebug.LogSilent(
                                                "WaterBall",
                                                $"Saria startup WaterBall spawned index={waterBallIndex} "
                                                    + $"actualCenter={waterBall.Center} "
                                                    + $"centerDelta={waterBall.Center - startupPosition}.");
                                            if (waterBall.ModProjectile
                                                is IceImbuedWaterBall)
                                            {
                                                IceImbuedWaterBall iceWaterBall =
                                                    (IceImbuedWaterBall)waterBall.ModProjectile;

                                                IceWaterBallStuckDiagnostics.LogSpawn(
                                                    projectile,
                                                    waterBall,
                                                    projectile.frame,
                                                    51);
                                            }
                                        }
                                    }
                                }
                            }
                            else if (Transform == 2)
                            {
                                if (ChannelAttack == 1 && (projectile.frame == 49))
                                {
                                    if (CantAttackTimer <= 0)
                                    {
                                        modProjectile.CantAttackTimer = 200;
                                    }
                                }
                                if (ChannelAttack == 0 && projectile.frame == 48)
                                {
                                    SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                    if (modProjectile.TryFireRubySeeker() || Main.myPlayer != projectile.owner)
                                        modProjectile.CantAttackTimer = 400;
                                }
                            }
                            else if (Transform == 3)
                            {
                                float between3 = Vector2.Distance(projectile.Center, player2.Center);
                                if (ChannelAttack == 1 && (projectile.frame == 50))
                                {
                                    if (CantAttackTimer <= 0)
                                    {
                                        modProjectile.CantAttackTimer = 20;
                                    }
                                }
                                if (ChannelAttack == 0 && projectile.frame == 49)
                                {
                                    int head2 = -1;
                                    for (int i = 0; i < Main.maxProjectiles; i++)
                                    {
                                        if (Main.projectile[i].active && Main.projectile[i].owner == Main.myPlayer)
                                        {
                                            if (head2 == -1 && Main.projectile[i].type == ModContent.ProjectileType<LightningHeadSaria>())
                                            {
                                                head2 = i;
                                            }
                                            if (head2 != -1)
                                            {
                                                break;
                                            }
                                        }
                                    }
                                    if (head2 == -1)
                                    {
                                        int tailIndex2;
                                        {
                                            if (player.ownedProjectileCounts[ModContent.ProjectileType<LightningHeadSaria>()] <= 0f && player.ownedProjectileCounts[ModContent.ProjectileType<LightningBodySaria>()] <= 0f && player.ownedProjectileCounts[ModContent.ProjectileType<LightningBodySaria>()] <= 0f)
                                            {
                                                if (between3 < 2000)
                                                {
                                                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Lightning"));
                                                }
                                                tailIndex2 = -1;
                                                if (Main.myPlayer != player.whoAmI)
                                                    return;
                                                int curr = Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center, Vector2.One, ModContent.ProjectileType<LightningHeadSaria>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                if (Main.projectile.IndexInRange(curr))
                                                    for (int i = 0; i < 14; i++)
                                                        curr = Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center, Vector2.One, ModContent.ProjectileType<LightningBodySaria>(), (int)(projectile.damage), projectile.owner, player.whoAmI, Main.projectile[curr].identity, 0f);
                                                if (Main.projectile.IndexInRange(curr))
                                                    Main.projectile[curr].originalDamage = projectile.damage;
                                                int prev = curr;
                                                curr = Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center, Vector2.Zero, ModContent.ProjectileType<LightningTailSaria>(), (int)(projectile.damage), projectile.owner, player.whoAmI, Main.projectile[curr].identity, 0f);
                                                if (Main.projectile.IndexInRange(curr))
                                                    Main.projectile[curr].originalDamage = projectile.damage;
                                                Main.projectile[prev].localAI[1] = curr;
                                                tailIndex2 = curr;
                                            }
                                        }
                                    }
                                }
                            }
                            else if (Transform == 4)
                            {
                                if (ChannelAttack == 1 && (projectile.frame == 49))
                                {
                                    if (CantAttackTimer <= 0)
                                    {
                                        modProjectile.CantAttackTimer = 200;
                                    }
                                }
                                if (ChannelAttack == 0 && projectile.frame == 44)
                                {
                                    if (Main.rand.Next(101) <= 4)
                                    {
                                        SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                        if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 40, projectile.position.Y + 2000, 0, 0, ModContent.ProjectileType<RupeeXNeutral3>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                        player.AddBuff(ModContent.BuffType<EmeraldBuff>(), 2);
                                    }
                                    else if (Main.rand.Next(101) > 4 && Main.rand.Next(101) <= 20)
                                    {
                                        SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                        if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 40, projectile.position.Y + 2000, 0, 0, ModContent.ProjectileType<RupeeXNeutral2>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                        player.AddBuff(ModContent.BuffType<EmeraldBuff>(), 2);
                                    }
                                    else
                                    {
                                        SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                        if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 40, projectile.position.Y + 2000, 0, 0, ModContent.ProjectileType<RupeeXNeutral>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                        player.AddBuff(ModContent.BuffType<EmeraldBuff>(), 2);
                                    }
                                }
                            }
                            else if (Transform == 5)
                            {
                                if (projectile.frame == 50)
                                {
                                    if (player.ownedProjectileCounts[ModContent.ProjectileType<DuskBallProjectile>()] <= 0f && Main.myPlayer == projectile.owner)
                                    {
                                        if (((Main.rand.NextBool(60)) && (player.ownedProjectileCounts[ModContent.ProjectileType<GreenMoth>()] <= 0f) && (player.ownedProjectileCounts[ModContent.ProjectileType<GreenMothGoliath2>()] <= 0f) && (player.ownedProjectileCounts[ModContent.ProjectileType<AmberGreen>()] <= 0f) && (player.ownedProjectileCounts[ModContent.ProjectileType<GreenMothGiant>()] <= 0f) && (player.ownedProjectileCounts[ModContent.ProjectileType<GreenMothGoliath>()] <= 0f) && ((player.ownedProjectileCounts[ModContent.ProjectileType<RedMoth>()] == 1f) || (player.ownedProjectileCounts[ModContent.ProjectileType<RedMothGiant>()] == 1f)) && ((player.ownedProjectileCounts[ModContent.ProjectileType<PurpleMoth>()] == 1f) || (player.ownedProjectileCounts[ModContent.ProjectileType<PurpleMothGiant>()] == 1f))))
                                        {
                                            {
                                                modPlayer.AwardSariaXp(1);
                                                SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                                SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                                if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center + Utils.RandomVector2(Main.rand, -24f, 24f), Vector2.One.RotatedByRandom(6.2831854820251465) * 4f, ModContent.ProjectileType<AmberGreen>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                            }
                                        }
                                        else
                                        {
                                            if (Main.myPlayer == projectile.owner)
                                            {
                                                if (((player.ownedProjectileCounts[ModContent.ProjectileType<RedMoth>()] <= 0f) && (player.ownedProjectileCounts[ModContent.ProjectileType<RedMothGiant>()] <= 0f)))
                                                {
                                                    modPlayer.AwardSariaXp(1);
                                                    if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center + new Vector2(-250f, 370f), Vector2.One.RotatedByRandom(6.2831854820251465) * 4f, ModContent.ProjectileType<AmberRed>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                }
                                                if (((player.ownedProjectileCounts[ModContent.ProjectileType<PurpleMoth>()] <= 0f) && (player.ownedProjectileCounts[ModContent.ProjectileType<PurpleMothGiant>()] <= 0f)))
                                                {
                                                    modPlayer.AwardSariaXp(1);
                                                    if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center + new Vector2(250f, 370f), Vector2.One.RotatedByRandom(6.2831854820251465) * 4f, ModContent.ProjectileType<AmberPurple>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                }
                                                SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                                for (int j = 0; j < 1; j++) //set to 2
                                                {
                                                    modPlayer.AwardSariaXp(1);
                                                    if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center + new Vector2(-500f, 370f), Vector2.One.RotatedByRandom(6.2831854820251465) * 4f, ModContent.ProjectileType<AmberBlack1>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                    if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.Center + new Vector2(500f, 370f), Vector2.One.RotatedByRandom(6.2831854820251465) * 4f, ModContent.ProjectileType<AmberBlack2>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                }
                                            }
                                            projectile.netUpdate = true;
                                        }
                                    }
                                }
                            }
                            else if (Transform == 6)
                            {
                                if (projectile.frame == 50 && Main.myPlayer == projectile.owner)
                                {
                                    SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                    SoundEngine.PlaySound(SoundID.Item77, projectile.Center);
                                    for (int j = 0; j < 1; j++) //set to 2
                                    {
                                        if (Main.myPlayer == projectile.owner) Projectile.NewProjectile(projectile.GetSource_FromThis(), projectile.position.X + 60, projectile.position.Y + 40, 0, 0, ModContent.ProjectileType<Shadowmelt>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                    }
                                }
                            }
                        }
                        TryReleasePendingIceWaterBall(
                            projectile,
                            modProjectile,
                            Transform,
                            ChannelAttack,
                            foundTarget,
                            targetCenter);
                        if (projectile.frame == 48 && player.HasBuff(ModContent.BuffType<HealpulseBuff>()))
                        {
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Error"), projectile.Center);
                        }
                        //////////////////// End of Transform attacks
                        ///
                        if (projectile.frame > 56) //stop when done
                        {
                            projectile.frame = 0;
                            modProjectile.ChannelAttack = 0;
                            projectile.ai[0] = 3;
                        }
                    }
                    if (projectile.ai[0] == 1) //this is set when a target is found
                    {
                        if (Main.netMode != NetmodeID.MultiplayerClient
                            || Main.myPlayer == projectile.owner)
                        {
                            modProjectile.BeginAttackSequence();
                            projectile.netUpdate = true;
                        }

                        projectile.frame = 43; //animation setup
                        projectile.frameCounter += 16;
                        SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Step1"), projectile.Center);
                        projectile.ai[0] = 2; //next phase
                    }
                }
            }
        }

        private static void TryReleasePendingIceWaterBall(
            Projectile sariaProjectile,
            Saria saria,
            int transform,
            int channelAttack,
            bool foundTarget,
            Vector2 targetCenter)
        {
            if (transform != 1
                || channelAttack != 0
                || Main.myPlayer != sariaProjectile.owner)
            {
                return;
            }

            bool matchingChildFound = false;
            int scannedProjectiles = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                scannedProjectiles++;
                Projectile waterBallProjectile = Main.projectile[i];
                if (!waterBallProjectile.active
                    || waterBallProjectile.owner != sariaProjectile.owner
                    || waterBallProjectile.ModProjectile
                        is not IceImbuedWaterBall iceWaterBall
                    || (int)waterBallProjectile.ai[0]
                        != sariaProjectile.whoAmI)
                {
                    continue;
                }

                matchingChildFound = true;

                if (iceWaterBall.HasReleaseBeenCommitted)
                {
                    IceWaterBallStuckDiagnostics.LogHandoffCheckpoint(
                        sariaProjectile,
                        iceWaterBall,
                        attachmentFollowing:
                            SariaAttackAttachmentGlobalProjectile.IsFollowingHand(
                                waterBallProjectile),
                        "AlreadyCommitted");
                    continue;
                }

                bool releaseAtNormalFrame = sariaProjectile.frame == 51;
                bool attachmentFollowing =
                    SariaAttackAttachmentGlobalProjectile.IsFollowingHand(
                        waterBallProjectile);
                if (sariaProjectile.frame < 45
                    || (!releaseAtNormalFrame && attachmentFollowing))
                {
                    IceWaterBallStuckDiagnostics.LogHandoffCheckpoint(
                        sariaProjectile,
                        iceWaterBall,
                        attachmentFollowing,
                        sariaProjectile.frame < 45
                            ? "BeforeReleaseFrame"
                            : "StillFollowingHand");
                    break;
                }

                IceWaterBallStuckDiagnostics.LogHandoffCheckpoint(
                    sariaProjectile,
                    iceWaterBall,
                    attachmentFollowing,
                    "ReleaseEligible");

                if (iceWaterBall.AutomaticPlacementPending)
                {
                    Vector2 destination = iceWaterBall.AutomaticPlacementFallback;
                    if (SariaWaterShotPlanner.TryPlan(waterBallProjectile.Center, saria.WaterAimRangeOrigin,
                        waterBallProjectile.timeLeft, 1f, out var plan))
                        destination = plan.Destination;
                    iceWaterBall.SetPlannedDestination(destination);
                    targetCenter = destination;
                    foundTarget = true;
                    SariaDebug.LogSilent("IceWaterBallPlan", $"Release projectile={waterBallProjectile.whoAmI} destination={destination} useful={plan.UsefulHits} direct={plan.DirectHits} tile={plan.TileImpact} burstTick={plan.BurstTick}.");
                }
                bool hasValidTargetPoint = foundTarget
                    && !float.IsNaN(targetCenter.X)
                    && !float.IsNaN(targetCenter.Y)
                    && !float.IsInfinity(targetCenter.X)
                    && !float.IsInfinity(targetCenter.Y);
                Vector2 launchDirection = hasValidTargetPoint
                    ? targetCenter - waterBallProjectile.Center
                    : Vector2.Zero;
                if (launchDirection.LengthSquared() <= 0.0001f
                    || float.IsNaN(launchDirection.X)
                    || float.IsNaN(launchDirection.Y)
                    || float.IsInfinity(launchDirection.X)
                    || float.IsInfinity(launchDirection.Y))
                {
                    hasValidTargetPoint = false;
                    launchDirection = new Vector2(
                        sariaProjectile.spriteDirection < 0 ? -1f : 1f,
                        0f);
                }

                launchDirection.Normalize();
                Vector2 launchVelocity =
                    launchDirection * IceImbuedWaterBall.ReleaseSpeed;
                string releaseMode = hasValidTargetPoint
                    ? "CurrentTarget"
                    : "FacingFallback";
                Vector2 aimPoint = hasValidTargetPoint
                    ? targetCenter
                    : waterBallProjectile.Center + launchVelocity;
                iceWaterBall.ReleaseAtVelocity(launchVelocity);
                SariaDebug.LogSilent(
                    "IceWaterBallTargeting",
                    $"Committed Ice WaterBall release. projectile="
                        + $"{waterBallProjectile.whoAmI}, "
                        + $"saria={sariaProjectile.whoAmI}, "
                        + $"sequence={saria.AttackSequenceId}, "
                        + $"targetAvailable={foundTarget}, "
                        + $"targetCenter={targetCenter}, "
                        + $"mode={releaseMode}, "
                        + $"aimPoint={aimPoint}, "
                        + $"origin={waterBallProjectile.Center}, "
                        + $"velocity={launchVelocity}, "
                        + $"speed={launchVelocity.Length()}, "
                        + $"attached={attachmentFollowing}, "
                        + $"frame={sariaProjectile.frame}, "
                        + $"netMode={Main.netMode}.");
                IceWaterBallStuckDiagnostics.LogHandoffCheckpoint(
                    sariaProjectile,
                    iceWaterBall,
                    attachmentFollowing,
                    "ReleaseCommandIssued");
                break;
            }

            if (!matchingChildFound
                && sariaProjectile.frame >= 51
                && sariaProjectile.frame <= 56)
            {
                IceWaterBallStuckDiagnostics.LogNoMatchingChildAtRelease(
                    sariaProjectile,
                    transform,
                    channelAttack,
                    scannedProjectiles);
            }
        }

       public static void SariaAI(this Projectile projectile, int Transform, int ChannelTime, bool NotActive, bool foundTarget, bool Sleep, bool HoldingHealBall, int CantAttackTimer, int ChannelState, int Eating, bool CanActuallySee, bool allowLinkCableTarget = false)
        {
            if (projectile.ModProjectile is Saria weakSaria && weakSaria.IsSummonWeakened) return;
            Player player = Main.player[projectile.owner];
            bool sariaInSnowBiome = projectile.ModProjectile is Saria saria
                && saria.SariaZoneSnow;
            bool isOwnerAuthority = Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient
                    && Main.myPlayer == projectile.owner);
            if (isOwnerAuthority)
            {
                float previousAttackState = projectile.ai[0];
                ///Saria second form healing when a nearby ally is damaged
                if (Transform == 1
                    && !sariaInSnowBiome
                    && projectile.ai[0] == 0
                    && ChannelTime <= 10
                    && NotActive)
                {
                    List<Vector2> healingAllies = new List<Vector2>();

                    for (int i = 0; i < 100; i++)
                    {
                        Player ally = Main.player[i];
                        float between35 = Vector2.Distance(ally.Center, projectile.Center);
                        if (ally.statLife < ally.statLifeMax2
                            && ally.active
                            && ally != player
                            && ally.team == player.team
                            && between35 <= SapphireBarrierHealing.AllyDetectionRange)
                        {
                            healingAllies.Add(ally.Center);
                        }
                    }

                    float between33 = Vector2.Distance(player.Center, projectile.Center);
                    if (player.statLife < player.statLifeMax2
                        && player.active
                        && between33 <= 250)
                    {
                        healingAllies.Add(player.Center);
                    }

                    for (int i = 0; i < Main.maxNPCs; i++)
                    {
                        NPC ally = Main.npc[i];
                        float between35 = Vector2.Distance(ally.Center, projectile.Center);
                        if (ally.active
                            && (ally.townNPC || ally.friendly)
                            && ally.lifeMax > 0
                            && ally.life > 0
                            && ally.life < ally.lifeMax
                            && !ally.dontTakeDamage
                            && !ally.immortal
                            && between35 <= SapphireBarrierHealing.AllyDetectionRange)
                        {
                            healingAllies.Add(ally.Center);
                        }
                    }

                    if (CantAttackTimer <= 0 && healingAllies.Count > 0)
                    {
                        projectile.ai[0] = 1;
                    }
                }
                /// End of saria healing player code
                // Only gate entry into an enemy-triggered attack. Target detection,
                // support healing, contact damage and started/commanded attacks continue.
                bool linked = player.GetModPlayer<FairyPlayer>().LinkCable;
                bool mayStartEnemyAttack = linked
                    ? !HoldingHealBall || allowLinkCableTarget
                    : HoldingHealBall;
                if (CantAttackTimer <= 0 && !(player.sleeping.isSleeping) && ChannelTime <= 20 && ChannelState <= 0 && foundTarget && projectile.ai[0] == 0 && !Sleep && Eating <= 0 && mayStartEnemyAttack)
                {
                    if (Transform == 0 && projectile.ModProjectile is Saria psychicSaria)
                    {
                        if (psychicSaria.CanBeginPsychicAttack()) projectile.ai[0] = 1;
                    }
                    else if (Transform == 2)
                    {
                        if (player.ownedProjectileCounts[ModContent.ProjectileType<RubyPsychicSeeker>()] <= 0f
                            && projectile.ModProjectile is Saria fireSaria && fireSaria.PrepareFireSeekerAttack())
                        {
                            projectile.ai[0] = 1;
                        }
                    }
                    else if (Transform == 3)
                    {
                        if (CanActuallySee && player.ownedProjectileCounts[ModContent.ProjectileType<LightningHeadSaria>()] <= 0f && player.ownedProjectileCounts[ModContent.ProjectileType<LightningBodySaria>()] <= 0f)
                        {
                            projectile.ai[0] = 1;
                        }
                    }
                    else
                    {
                        projectile.ai[0] = 1;
                    }
                    if (projectile.ai[0] == 1 && projectile.ModProjectile is Saria attackingSaria
                        && attackingSaria.HasEnemyAttackTarget) attackingSaria.ExtendCombatWakeTime();
                }

                if (projectile.ai[0] != previousAttackState)
                {
                    projectile.netUpdate = true;
                }
            }

            bool isTransformSixAuthority = Main.netMode != NetmodeID.MultiplayerClient
                || Main.myPlayer == projectile.owner;
            if (isTransformSixAuthority && Transform == 6 && CantAttackTimer <= 0)
            {
                for (int b = 0; b < Main.maxNPCs; b++)
                {
                    NPC npc = Main.npc[b];
                    float between2 = Vector2.Distance(npc.Center, projectile.Center);
                    // Reasonable distance away so it doesn't target across multiple screens
                    if (between2 < 1200f && npc.friendly == false && foundTarget)
                    {
                        if (!npc.HasBuff(ModContent.BuffType<SariaCurse>()))
                        {
                            npc.buffImmune[ModContent.BuffType<SariaCurse>()] = false;
                            npc.AddBuff(ModContent.BuffType<SariaCurse>(), 2000);
                        }
                        if (between2 < 500f)
                        {
                            if ((player.HasBuff(ModContent.BuffType<Overcharged>())))
                            {
                                if (!npc.HasBuff(ModContent.BuffType<SariaCurse3>()))
                                {
                                    npc.buffImmune[ModContent.BuffType<SariaCurse3>()] = false;
                                    npc.AddBuff(ModContent.BuffType<SariaCurse3>(), 500);
                                    if (npc.HasBuff(ModContent.BuffType<SariaCurse3>()))
                                        if (!player.HasBuff(ModContent.BuffType<StatLower>()))
                                        {
                                            if (Main.myPlayer == projectile.owner)
                                            {
                                                Projectile.NewProjectile(projectile.GetSource_FromThis(), npc.position.X + 0, npc.position.Y + -24, 0, 0, ModContent.ProjectileType<ShadowClaw>(), (int)(projectile.damage), 0f, projectile.owner, player.whoAmI, projectile.whoAmI);
                                                projectile.netUpdate = true;
                                            }
                                        }
                                }
                            }
                        }
                    }
                }
            }
        }
        private static void SpawnLocator(Projectile projectile, Saria modProjectile)
        {
            SoundEngine.PlaySound(SoundID.Item77, projectile.Center);

            bool hasZtargetReal = false;
            int ztargetRealType = ModContent.ProjectileType<ZtargetReal>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (Main.projectile[i].active && Main.projectile[i].owner == projectile.owner && Main.projectile[i].type == ztargetRealType)
                {
                    hasZtargetReal = true;
                    break;
                }
            }

            int locatorType = (hasZtargetReal || modProjectile.LinkCableFollowActive) ? ModContent.ProjectileType<Locator2>() : ModContent.ProjectileType<Locator>();

            if (Main.myPlayer == projectile.owner)
            {
                Vector2 spawnPosition = projectile.spriteDirection == -1
                    ? projectile.position + new Vector2(40f, 20f)
                    : projectile.position + new Vector2(70f, 20f);
                if (SariaAttackMarkedSpot.TryGetMarkedProjectileSpawnPosition(
                    projectile,
                    out Vector2 markedSpawnPosition))
                {
                    spawnPosition = markedSpawnPosition;
                }

                Projectile.NewProjectile(
                    projectile.GetSource_FromThis(),
                    spawnPosition,
                    Vector2.Zero,
                    locatorType,
                    (int)(projectile.damage),
                    0f,
                    projectile.owner,
                    projectile.whoAmI,
                    0);
            }
        }
    }
}
