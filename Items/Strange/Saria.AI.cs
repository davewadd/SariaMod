using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Generic;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Amber;
using SariaMod.Items.Amethyst;
using SariaMod.Items.Bands;
using SariaMod.Items.Emerald;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Topaz;
using SariaMod.Items.zPearls;
using SariaMod.Items.zTalking;
using SariaMod.Items.Strange;
using Terraria.Localization;
using System;
using Terraria.Map;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ModLoader;
using System.Linq;
using SariaMod.Diagnostics;
using SariaMod.Netcode.SariaSoundSync;
using ReLogic.Utilities;
using SariaMod.TileGlow;
using SariaMod.Performance;
namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        public override void AI()
        {
            // Test Sarias (Saria.TestSpawn.cs) use the same movement pause as the
            // Training Dimension: no steering, teleports, probes or manual control.
            // So does the ball of her electric dash, which carries her along.
            bool trainingMovementPaused = IsPinnedTestSaria || IsInElectricBall || SubWorlds.TrainingDimensionSession.PauseActor(this);
            _nativeWallBlockedDirection = 0;
            using var entityTiming = PerformanceProfiler.Measure(PerformanceCategory.SariaAI);
            {
                BeginFollowDiagnosticTick();
                Player player = Main.player[Projectile.owner];
                Player followPlayer = GetFollowTargetPlayer(player);
                Player player2 = Main.LocalPlayer;
                FairyPlayer modPlayer = player.Fairy();
                FairyProjectile modprojectile = Projectile.Fairy();
                float walkingStartupPreviousVelocityX = Projectile.velocity.X;
                bool isOwnerAuthority = Main.netMode == NetmodeID.SinglePlayer
                    || (Main.netMode == NetmodeID.MultiplayerClient
                        && Main.myPlayer == Projectile.owner);
                TickUniversalDirectionFlipCooldown();
                UpdateSummonCapacity(player, isOwnerAuthority);
                UpdateOwnerMovementHealthBand(player, isOwnerAuthority);
                UpdateRemoteFollowSimulation();

                Rectangle movehitbox = Projectile.Hitbox;
                int owner = player.whoAmI;
                ///recharge effect
                if (CantAttack && CantAttackTimer <= 0 && !IsTransforming)
                {
                    Vector2 dustPosition = (Projectile.spriteDirection == 1) ? Projectile.Right : Projectile.Center;
                    for (int i = 0; i < 50; i++)
                    {
                        Vector2 dustspeed5 = Main.rand.NextVector2CircularEdge(1f, 1f) * -5;
                        Dust d = Dust.NewDustPerfect(dustPosition, ModContent.DustType<AbsorbPsychic>(), dustspeed5, Scale: 1.5f);
                        d.noGravity = true;
                    }
                    SoundEngine.PlaySound(SoundID.MaxMana, Projectile.Center);
                    CantAttack = false;
                }
                ///
                //////////////Transformation Timer
                ///
                bool transformFinishedThisTick = false;
                if (TransformTimer > 0)
                {
                    TransformTimer--;
                    transformFinishedThisTick = TransformTimer == 0;

                    // All clients play the loop — each manages their own SlotId instance
                    if (Main.netMode != NetmodeID.Server)
                    {
                        bool isFirstTick = TransformTimer == TransformDuration - 1;
                        bool isLoopTick  = !isFirstTick && (TransformTimer % 181 == 0);
                        if (isFirstTick)
                        {
                            SoundEngine.PlaySound(SoundID.Item4, Projectile.Center);
                            if (SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound old))
                                old.Stop();
                            _transformLoopSlot = SoundEngine.PlaySound(
                                new SoundStyle("SariaMod/Sounds/TransformLoop") { MaxInstances = 1, Volume = 0.7f },
                                Projectile.Center);
                            _transformLoopAge = 0;
                        }
                        else if (isLoopTick)
                        {
                            if (SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound prev))
                                prev.Stop();
                            _transformLoopSlot = SoundEngine.PlaySound(
                                new SoundStyle("SariaMod/Sounds/TransformLoop") { MaxInstances = 1, Volume = 0.7f },
                                Projectile.Center);
                        }

                        // Track Saria's position every tick so the sound follows her
                        if (SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound active))
                        {
                            active.Position = Projectile.Center;
                            // Ramp from 0.5 → 1.0 over TransformDuration; stays at 1.0 after that
                            if (_transformLoopAge >= 0)
                            {
                                active.Volume = 0.5f + 0.5f * Math.Clamp(_transformLoopAge / (float)TransformDuration, 0f, 1f);
                                _transformLoopAge++;
                            }
                        }
                    }

                    if (transformFinishedThisTick
                        && PendingTransform >= 0
                        && isOwnerAuthority)
                    {
                        Transform = PendingTransform;
                        PendingTransform = -1;
                        BiomeTime = 100;
                        Projectile.netUpdate = true;
                    }

                    // Presentation can finish from the locally interpolated
                    // countdown, but only the owner commits gameplay state.
                    if (transformFinishedThisTick
                        && Main.netMode != NetmodeID.Server)
                    {
                        if (SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound done))
                            done.Stop();
                        SoundEngine.PlaySound(SoundID.Item4, Projectile.Center);
                        _transformLoopAge = -1;
                    }
                }
                ///
                if (Main.netMode == NetmodeID.SinglePlayer
                    || (Main.netMode == NetmodeID.MultiplayerClient
                        && Main.myPlayer == Projectile.owner))
                {
                    // Saria's owner has the authoritative level/XP and buff
                    // state. The contact body intentionally deals half of the
                    // shared base damage; remote peers keep this synchronized
                    // value instead of recomputing from stale player data.
                    int ownerDamageScale = Math.Clamp(
                        SariaCombatExtensions.GetSariaDamage(player),
                        1,
                        SariaCombatExtensions.MaximumNetworkSariaDamageScale);
                    int ownerContactDamage = Math.Max(1, ownerDamageScale / 2);
                    if (CurrentDamageScale != ownerDamageScale
                        || Projectile.damage != ownerContactDamage)
                    {
                        CurrentDamageScale = ownerDamageScale;
                        Projectile.damage = ownerContactDamage;
                        Projectile.netUpdate = true;
                    }
                }
                else
                {
                    // Native Projectile.Update recalculates minion damage from
                    // originalDamage before every AI tick. The owner restores
                    // contact damage above; remote peers must also restore the
                    // synchronized value, not keep the native zero/stale result.
                    Projectile.damage = Math.Max(1, CurrentDamageScaleValue / 2);
                }
                using (PerformanceProfiler.Measure(PerformanceCategory.SariaBiomeEffects))
                    Projectile.SariaBiomeEffectivness((int)BiomeTime, (int)Transform);
                UpdateForm2PassiveHealingGlow();

                // Extinguished visuals/audio — runs on all clients since Extinguished buff is synced.
                // Mood is also set here so all clients see the sad face reaction.
                if (Transform == 2 && player.HasBuff(ModContent.BuffType<Buffs.Extinguished>()) && Main.netMode != NetmodeID.Server)
                {
                    Projectile.SneezeDust(ModContent.DustType<Dusts.SmokeDust3>(), 20, 6, -10, 3, -12);
                    if (SoundTimer2 <= 0)
                    {
                        SariaExtinguishSoundSystem.TryPlayImpact(Projectile.Center);
                        SoundTimer2 += 200;
                    }
                }
                using (PerformanceProfiler.Measure(PerformanceCategory.SariaBiomeEffects))
                    Projectile.SariaBubbleFaceSpawner((bool)Sleep, (int)CanMove, (bool)Cursed, (int)Mood);
                Projectile.knockBack = 10;
                ///Channeling
                if (isOwnerAuthority && modPlayer.HealBallMouseInputBlocked)
                    CancelHealBallUseForUI();
                bool NotActive = Eating <= 0 && !IsPlayerAsleep && !Sleep;
                bool HoldingHealBall = player.HeldItem.type == ModContent.ItemType<HealBall>();
                bool HoldingHealBallInInventory = player.HasItem(ModContent.ItemType<HealBall>());
                bool notActive = Eating <= 0 && !IsPlayerAsleep && !Sleep && !SariaTalking;
                bool holdingHealBall = player.HeldItem.type == ModContent.ItemType<HealBall>();
                bool canChanneltoBeginWith = !IsSummonWeakened && ChannelTime > ShortChannelThreshold && notActive;
                // Test Sarias ignore the owner's HealBall clicks: no charging,
                // form wheel or charge markers alongside the owner's real Saria.
                bool sariaLeftControlDown =
                    isOwnerAuthority && !IsTestSaria && !InCursedForm && modPlayer.SariaLeftControlDown;
                bool ownerRightMouseDown =
                    isOwnerAuthority && !IsTestSaria && !InCursedForm && modPlayer.SariaRightControlDown;
                bool rightMouseBlocksCharge = ownerRightMouseDown
                    && Transform != 0 && Transform != 1;

                // A left click made while the form wheel is open belongs to
                // that UI. Keep it from becoming a fresh short HealBall
                // channel after the wheel closes, then release the latch only
                // after both the item channel and physical click have ended.
                if (isOwnerAuthority && FormOverlayHealBallUseConsumed)
                {
                    ChannelTime = 0;
                    ChannelState = 0;
                    IsCharging = 0;
                    if (!sariaLeftControlDown && !Main.mouseLeft)
                        FormOverlayHealBallUseConsumed = false;
                }

                bool playerIsChanneling = isOwnerAuthority
                    && !FormOverlayHealBallUseConsumed
                    && sariaLeftControlDown
                    && holdingHealBall
                    && ChangeForm <= 0
                    && !SariaTalking
                    && !rightMouseBlocksCharge
                    && (!player.noItems || modPlayer.LinkCableControlActive);
                // 1. Handle Channeling and Time Progression
                if (playerIsChanneling)
                {
                    UpdateChannelTime(player, modPlayer);
                }
                // 2. Spawn the Transform UI
                if (playerIsChanneling && player.ownedProjectileCounts[ModContent.ProjectileType<Transform>()] <= 0f && canChanneltoBeginWith)
                {
                    SpawnTransformUI(player);
                }
                // 3. Handle Channel Release and Actions
                if (isOwnerAuthority
                    && ChannelTime > 0
                    && !sariaLeftControlDown)
                {
                    HandleChannelRelease(player, NotActive);
                }

                // --- CUTSCENE TRIGGERS ---
                if (Main.myPlayer == Projectile.owner)
                {
                    var tracker = player.GetModPlayer<SariaInteractionTrackerPlayer>();

                    // Hallow Cutscene Trigger
                    if (player.ZoneHallow)
                    {
                        // Add pending cutscene: ID="HallowIntro", Target="cutscene_hallow_intro", Button="Talk", Duration=5min, Condition="InHallow"
                        tracker.AddPendingCutscene("HallowIntro", "cutscene_hallow_intro", "Talk", 5.0, "InHallow");
                    }

                    // Zora Form (Transform 1) Trigger
                    // Trigger when entering Transform 1
                    if (Transform == 1)
                    {
                        // Add pending cutscene: ID="ZoraIntro", Target="cutscene_zora_intro", Button="Talk", Duration=5min, Condition="NotForm_1"
                        // Note: Condition is NotForm_1, so it won't be available while in Transform 1.
                        tracker.AddPendingCutscene("ZoraIntro", "cutscene_zora_intro", "Talk", 5.0, "NotForm_1");
                    }

                    // Example of Dependent Cutscene (Commented out)
                    // This would only trigger if "ZoraIntro" has been completed.
                    /*
                    if (Transform == 2)
                    {
                         tracker.AddPendingCutscene("FireIntro", "cutscene_fire_intro", "Talk", 5.0, "Completed_ZoraIntro");
                    }
                    */

                    }

                // Owner-side scans — run once per second (every 60 ticks)
                if (Main.myPlayer == Projectile.owner && Main.GameUpdateCount % 60 == 0)
                {
                    UpdateSariaZones();
                    InteractionManager.UpdateProximityChecks(Projectile);
                }

                // ChangeForm >= 1 opens the form change wheel. It is drawn and
                // driven on the owner's game by UI/SariaFormChangeUISystem.
                if (!modPlayer.LinkCable && player.HeldItem.type != ModContent.ItemType<HealBall>()
                    && Transform != 1
                    && CantAttackTimer < 100
                    && !TestSariaAttacksFreely && !AttacksOnHerOwn)
                {
                    CantAttackTimer = 100;
                }
                // Charging is allowed while the normal CantAttackTimer is active.
                // That timer still governs other attack/cooldown behavior below.
                if (isOwnerAuthority)
                {
                    int previousChannelState = ChannelState;
                    int previousIsCharging = IsCharging;
                    if (!IsSummonWeakened && ChannelTime > 20
                        && NotActive
                        && sariaLeftControlDown
                        && HoldingHealBall
                        && !player.HasBuff(
                            ModContent.BuffType<HealpulseBuff>())
                        && !rightMouseBlocksCharge
                        && !IsTransforming)
                    {
                        ChannelState++;
                    }

                    IsCharging = ChannelState > 20 && NotActive ? 1 : 0;
                    bool channelStarted = previousChannelState <= 0
                        && ChannelState > 0;
                    if (channelStarted
                        || previousIsCharging != IsCharging)
                        Projectile.netUpdate = true;
                }
                if (IsTransforming)
                {
                    CantAttackTimer = 120;
                }
                else if (transformFinishedThisTick)
                {
                    CantAttackTimer = 1;
                }
                else if (CantAttackTimer > 0)
                {
                    CantAttackTimer--;
                }
                if (BiomeTime > 0)
                {
                    BiomeTime--;
                }
                if (StatRaiseVisualTimer > 0)
                    StatRaiseVisualTimer--;
                if (StatLowerVisualTimer > 0)
                    StatLowerVisualTimer--;
                // --- Period timer + natural SicknessBar decay ---
                // Every 360 ticks: base -4; ×3 in bad biome; ×2 if Drained; +10 if Soothing (additive); +15 if Overcharged (additive).
                if (Main.myPlayer == Projectile.owner)
                {
                    bool isBadBiome   = player.HasBuff(ModContent.BuffType<StatLower>());
                    bool hasSoothing  = player.HasBuff(ModContent.BuffType<Soothing>());
                    bool hasOvercharged = player.HasBuff(ModContent.BuffType<Overcharged>());
                    bool hasDrained   = player.HasBuff(ModContent.BuffType<Drained>());

                    // ---- STEP 1: multiplicative modifiers (apply to loss only, never to gains) ----
                    int baseLoss = isBadBiome ? 12 : 4;
                    if (hasDrained) baseLoss *= 2;
                    // Add future *N loss debuffs here: baseLoss *= N;

                    // ---- STEP 2: start from the raw loss ----
                    int change = -baseLoss;

                    // ---- STEP 3: additive bonuses (always last — never doubled by step 1) ----
                    if (hasSoothing)    change += 10; // e.g. -12 + 10 = -2; -4 + 10 = +6
                    if (hasOvercharged) change += 15;
                    // Add future +N recovery bonuses here: change += N;

                    SicknessDecayChange = change;

                    _sicknessDecayTimer++;
                    if (_sicknessDecayTimer >= 360)
                    {
                        _sicknessDecayTimer = 0;
                        ChangeSickness(SicknessDecayChange);
                        Projectile.netUpdate = true;
                    }

                    // Period timer: pure countdown only. All mood triggers are in SariaBubbleFaceSpawner.
                    if (_periodTimer > 0)
                    {
                        _periodTimer--;
                        if (_periodTimer == 0)
                            Projectile.netUpdate = true;
                    }
                    if (_statRaiseSoundCooldown > 0) _statRaiseSoundCooldown--;
                    if (_statLowerSoundCooldown > 0) _statLowerSoundCooldown--;
                }
                // --- End Period timer ---
                if (isOwnerAuthority && FlashCooldownTimer > 0)
                {
                    FlashCooldownTimer--;
                    if (FlashCooldownTimer == 0)
                        Projectile.netUpdate = true;
                }
                if (isOwnerAuthority && _moodOverrideTimer > 0)
                {
                    _moodOverrideTimer--;
                    Mood = _moodOverrideTarget;
                    if (_moodOverrideTimer == 0)
                    {
                        Mood = 0;
                        _moodPriority = 0;
                        Projectile.netUpdate = true;
                    }
                }
                TakeHits(player, isOwnerAuthority);
                UpdateCondition(player, isOwnerAuthority);
                if (SicknessBar <= WoundedAt && !InCursedForm)
                {
                    if (!player.HasBuff(ModContent.BuffType<Soothing>()) && !player.HasBuff(ModContent.BuffType<Sickness>()))
                    {
                        if (Main.myPlayer == Projectile.owner) player.AddBuff(ModContent.BuffType<Sickness>(), 30000);
                    }
                }
                if (isOwnerAuthority
                    && ((!(HoldingHealBall) && SariaTalking)
                        || (!SariaUISystem.IsDialogueActive)))
                {
                    SariaTalking = false;
                }
                if (SoundTimer2 > 0)
                {
                    SoundTimer2--;
                }
                if (isOwnerAuthority && ChangeForm <= 0)
                {
                    SelectSound = false;
                }
                bool newCursed = player.HasBuff(ModContent.BuffType<BloodmoonBuff>())
                    || player.HasBuff(ModContent.BuffType<EclipseBuff>())
                    || Mood == (int)MoodState.Cursed || InCursedForm;
                if (Cursed != newCursed)
                {
                    Cursed = newCursed;
                    Projectile.netUpdate = true;
                }
                UpdateStroll(player, modPlayer, isOwnerAuthority);
                Follow = FollowsByRoute;
                if (!trainingMovementPaused) UpdateLinkCableManualControl(modPlayer, isOwnerAuthority);
                if (MovesByKeys && isOwnerAuthority)
                    SetFollowPlatformDrop(-1);

                UpdateLinkCableFollowTarget(modPlayer, isOwnerAuthority);

                // Follow trail: track the player's path when they are out of Saria's sight.
                Follow = FollowsByRoute;
                UpdateFollowTrail(IsPinnedTestSaria ? testAnchor : followPlayer.Center);
                if (player.HasBuff(ModContent.BuffType<Soothing>()) && player.HasBuff(ModContent.BuffType<Sickness>()))
                {
                    player.ClearBuff(ModContent.BuffType<Sickness>());
                }
                /////////////// End of Transformation Timer
                ///
                int dustspeed = 40;
                if ((EatingAwareFrame >= 36 && EatingAwareFrame <= 42))
                {
                    dustspeed = 5;
                }
                if (Transform == 2)
                {
                    Projectile.SneezeDust(ModContent.DustType<FlameDustSaria>(), 30, 100, -10, 3, -12);
                }
                // Emit MediumXpPearl-like light while form 2's passive-healing glow is active.
                if (Transform == 1)
                {
                    if (Main.netMode != NetmodeID.Server
                        && Form2PassiveHealingGlowStrength > 0f)
                    {
                        Lighting.AddLight(
                            Projectile.Center,
                            Color.Blue.ToVector3()
                                * (1.2f * Form2PassiveHealingGlowStrength));
                    }

                    if (Projectile.IsMostlyInNonLavaLiquid())
                    {
                        if (Main.myPlayer == Projectile.owner)
                        {
                            Main.player[Projectile.owner].AddBuff(BuffID.Gills, 2);
                        }
                    }
                }

                // Emit air bubbles only while Saria's head is underwater.
                if (Main.netMode != NetmodeID.Server)
                {
                    Vector2 headPosition = new Vector2(
                        Projectile.position.X + Projectile.width * 0.5f,
                        Projectile.position.Y + 6f);
                    bool headInTileWater = Collision.WetCollision(
                        headPosition,
                        2,
                        2)
                        && !Collision.LavaCollision(
                            headPosition,
                            2,
                            2);
                    bool headInWaterBall =
                        WaterBall.IsProjectileHeadInsideAnyWaterBall(Projectile);
                    if ((headInTileWater || headInWaterBall)
                        && Main.rand.NextBool(25)
                        && VisualDustLimiter.TryReserveColdDustSlot())
                    {
                        float sneezespot = (Projectile.spriteDirection > 0) ? 3f : -12f;
                        Vector2 spawnPos = new Vector2(
                            Projectile.Center.X + sneezespot + Main.rand.NextFloat(-2f, 2f),
                            Projectile.Center.Y - 10f + Main.rand.NextFloat(-3f, 3f)
                        );

                        Vector2 vel = new Vector2(Main.rand.NextFloat(-0.1f, 0.1f), Main.rand.NextFloat(-0.4f, -0.15f));
                        Dust bubble = Dust.NewDustPerfect(
                            spawnPos,
                            ModContent.DustType<WaterBallAirBubbleDust>(),
                            vel);
                        bubble.noGravity = true;
                    }
                }
                if (Transform == 6)
                {
                    Projectile.SneezeDust(ModContent.DustType<ShadowFlameDust>(), 30, 100, -10, 3, -12);
                }
                // Dark shadow aura when mood is Cursed
                if ((Mood == (int)MoodState.Cursed || InCursedForm) && Main.netMode != NetmodeID.Server)
                    Projectile.SneezeDust(ModContent.DustType<ShadowFlameDust>(), 60, 2, -10, 3, -12);
                if (Mood == (int)MoodState.Cursed && Main.netMode != NetmodeID.Server)
                {
                    Lighting.AddLight(Projectile.Center, new Vector3(0.25f, 0f, 0.3f));
                }
                UpdateNormalSneezeVisuals(Projectile.frame == 22 && (Eating % 5 == 0) && (!Sleep) && !BloodSneeze && (!player.HasBuff(ModContent.BuffType<StatLower>()) && !player.HasBuff(ModContent.BuffType<Sickness>()) && !player.HasBuff(ModContent.BuffType<BloodmoonBuff>()) && !player.HasBuff(ModContent.BuffType<EclipseBuff>())));
                if (Projectile.frame == 22 && (Eating % 5 == 0) && (!Sleep) && (BloodSneeze || player.HasBuff(ModContent.BuffType<StatLower>()) || player.HasBuff(ModContent.BuffType<Sickness>()) || player.HasBuff(ModContent.BuffType<BloodmoonBuff>()) || player.HasBuff(ModContent.BuffType<EclipseBuff>())))
                {
                    Projectile.SneezeDust(ModContent.DustType<Blood>(), 1, 1, -10, 3, -12);
                    Projectile.SneezeDust(ModContent.DustType<Blood>(), 30, 1, -10, 3, -12);
                }
                if ((player.active && Main.bloodMoon) && ((!player.HasBuff(ModContent.BuffType<Soothing>()))))
                {
                    player.AddBuff(ModContent.BuffType<BloodmoonBuff>(), 20);
                    Projectile.SneezeDust(ModContent.DustType<Blood>(), 30, 1, -10, 3, -12);
                    Projectile.SneezeDust(ModContent.DustType<BlackSmoke>(), 20, 6, -10, 3, -12);
                }
                if (FlashCooldownTimer > 0)
                    Projectile.SneezeDust(ModContent.DustType<Psychic2>(), (int)dustspeed, 3, -14, 3, -12);

                // Fog breath uses Saria's own position in frost and her synced natural zones.
                bool isUnderwater = Projectile.IsTopHalfMostlyInNonLavaLiquid();
                if (!isUnderwater && (TileGlowManager.HasNearbyFrost(Projectile.Center) || (((SariaZoneSnow) && !(SariaExtensions1.IsLineSegmentPartiallyWalled(new Vector2(Projectile.Center.X, Projectile.position.Y), Projectile.Center, 0.75f) && SariaHasCampfire)) || (SariaZoneSpace) && !(SariaExtensions1.IsLineSegmentPartiallyWalled(new Vector2(Projectile.Center.X, Projectile.position.Y), Projectile.Center, 0.75f) && SariaHasCampfire) || (SariaZoneDesert && !Main.dayTime) && !(SariaExtensions1.IsLineSegmentPartiallyWalled(new Vector2(Projectile.Center.X, Projectile.position.Y), Projectile.Center, 0.75f) && SariaHasCampfire) || (SariaZoneRain && !SariaZoneJungle && !(SariaZoneDesert && Main.dayTime)) && !(SariaExtensions1.IsLineSegmentPartiallyWalled(new Vector2(Projectile.Center.X, Projectile.position.Y), Projectile.Center, 0.75f) && SariaHasCampfire))))
                {
                    if (Math.Abs(Projectile.velocity.X) <= 1)
                    {
                        Projectile.SneezeDust(ModContent.DustType<Fog>(), 50, 1, -10, 10, -17, coldVisual: true);
                    }
                    else if (Math.Abs(Projectile.velocity.X) > 1)
                    {
                        Projectile.SneezeDust(ModContent.DustType<Fog>(), 5, 1, -10, 10, -17, coldVisual: true);
                    }
                }//end of dust stuff
                if (Projectile.localAI[0] == 0f && Main.myPlayer == Projectile.owner)
                {
                    Projectile.Fairy().spawnedPlayerMinionProjectileDamageValue = Projectile.damage;
                    modPlayer.smallTalkingTime = Main.rand.Next(30 * 60, 40 * 60 + 1);
                    for (int j = 0; j < 1; j++) //set to 2
                    {
                        if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<PowerUp>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                        if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<Ztarget>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                        if (Main.myPlayer == Projectile.owner && !IsTestSaria) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<HealCursor>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                        CantAttackTimer = 120;
                    }
                    Projectile.localAI[0] = 1f;
                }
                ////Ztargets
                if (player.ownedProjectileCounts[ModContent.ProjectileType<HealCursor>()] <= 0f)
                {
                    if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<HealCursor>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                }
                using (PerformanceProfiler.Measure(PerformanceCategory.SariaZtargets))
                    Projectile.Ztargets((int)ChannelState, (int)Transform);
                ///
                // In her cursed form she stays while her owner is dead, so this would go on until nothing is left.
                if (player.dead && !InCursedForm && modPlayer.HasLocalSariaProgressionAuthority)
                {
                    modPlayer.SariaXp /= 2;
                }
                // Test Sarias live until "Remove all" or the owner leaves.
                bool hasSariaBuff = IsTestSaria || InCursedForm || player.HasBuff(ModContent.BuffType<SariaBuff>());
                bool lifetimeAuthority = Main.netMode == NetmodeID.SinglePlayer
                    || (Main.netMode == NetmodeID.MultiplayerClient
                        && Main.myPlayer == Projectile.owner);
                if (lifetimeAuthority)
                {
                    // Single-player and the owning client have authoritative
                    // buff state. Give buff/projectile sync a
                    // short grace period, then let that authority unsummon.
                    if (!hasSariaBuff)
                    {
                        if (NaturalUnsummonMissingTimer++ >= NaturalUnsummonGraceTicks)
                        {
                            Projectile.Kill();
                            return;
                        }

                        Projectile.timeLeft = 2;
                    }
                    else
                    {
                        NaturalUnsummonMissingTimer = 0;
                        Projectile.timeLeft = 10;
                    }
                }
                else
                {
                    // The owner alone decides natural lifetime. Observers and
                    // the server keep their replica alive until the owner's
                    // normal kill packet arrives, so projectile and buff
                    // packet order cannot despawn a valid Saria.
                    NaturalUnsummonMissingTimer = 0;
                    Projectile.timeLeft = 10;
                }
                /// AiStuff
                Vector2 targetCenter = Projectile.position;
                bool foundTarget = false;
                bool CanSee = false;
                bool hasZtargetReal = false;
                AutomaticWaterAim = false;

                // --- PRIORITY: ZtargetReal projectile (owned by same player) ---
                int ztargetRealType = ModContent.ProjectileType<ZtargetReal>();
                float bestZtargetDist = 2000f;

                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile p = Main.projectile[i];
                    if (!p.active)
                        continue;

                    if (p.type != ztargetRealType)
                        continue;

                    // only consider the one(s) owned by the same player as this Saria projectile
                    if (p.owner != Projectile.owner)
                        continue;

                    float between = Vector2.Distance(p.Center, Projectile.Center);
                    if (between >= bestZtargetDist)
                        continue;

                    bool canSeeIt = Collision.CanHitLine(Projectile.Center, 1, 1, p.position, p.width, p.height);

                    bestZtargetDist = between;
                    targetCenter = p.Center;
                    foundTarget = true;
                    hasZtargetReal = true;
                    CanSee = true;
                }

                // --- FALLBACK: your existing NPC targeting logic ---
                if (!foundTarget
                    && !modPlayer.LinkCable
                    && player.HasMinionAttackTargetNPC
                    && player.HeldItem.type == ModContent.ItemType<HealBall>())
                {
                    NPC npc = Main.npc[player.MinionAttackTargetNPC];
                    bool CanSeeit = Collision.CanHitLine(Projectile.Center, 1, 1, npc.position, npc.width, npc.height);
                    float between = Vector2.Distance(npc.Center, Projectile.Center);

                    if (between < 2000f)
                    {
                        targetCenter = npc.Center;
                        foundTarget = true;
                        if (CanSeeit)
                            CanSee = true;
                    }
                }

                var targetingTiming = PerformanceProfiler.Measure(PerformanceCategory.SariaTargeting);
                if (!foundTarget && Main.myPlayer == Projectile.owner)
                {
                    if (Transform == 1)
                    {
                        AutomaticWaterAim = true;
                        foundTarget = TrySelectWaterShot(out targetCenter);
                        CanSee = foundTarget;
                    }
                    else if (Transform != 2)
                    {
                        for (int i = 0; i < Main.maxNPCs; i++)
                        {
                            NPC npc = Main.npc[i];
                            if (!npc.CanBeChasedBy())
                                continue;

                            float between = AimsFromHerself
                                ? Vector2.Distance(npc.Center, Projectile.Center)
                                : Vector2.Distance(npc.Center, followPlayer.Center);
                            if (between >= 800f)
                                continue;
                            bool closest = Vector2.Distance(AimsFromHerself ? Projectile.Center : followPlayer.Center, targetCenter) > between;
                            if (closest || !foundTarget)
                            {
                                targetCenter = npc.Center;
                                foundTarget = true;
                                CanSee = Collision.CanHitLine(Projectile.Center, 1, 1, npc.position, npc.width, npc.height);
                            }
                        }
                    }
                }
                SelectFireSeekerTarget(hasZtargetReal, ref foundTarget, ref targetCenter, ref CanSee);
                SelectPsychicBaseTarget(hasZtargetReal, ref foundTarget, ref targetCenter, ref CanSee);
                SelectLightningTarget(hasZtargetReal, ref foundTarget, ref targetCenter, ref CanSee);
                // Biome weakness forced sneeze — suppress targeting so she can't
                // start new attacks while the sneeze is pending or playing.
                // Current attacks finish naturally, but no new ones begin.
                if ((player.HasBuff(ModContent.BuffType<StatLower>()) || Cursed) && (IdleAnimator.IsSneezeQueued || Sneezing))
                {
                    foundTarget = false;
                }
                // Transformation in progress — suppress targeting so she can't enter
                // a new attack state while changing forms. Current attacks finish naturally.
                if (IsTransforming)
                {
                    foundTarget = false;
                }
                // Her cursed form only has its whips.
                if (IsTestSaria && TestMode == TestSariaMode.Stand || InCursedForm)
                    foundTarget = false;
                HasEnemyAttackTarget = foundTarget && !hasZtargetReal;
                if (foundTarget && hasZtargetReal)
                    foreach (NPC npc in Main.npc)
                        if (npc.active && npc.CanBeChasedBy() && npc.Hitbox.Contains(targetCenter.ToPoint()))
                        { HasEnemyAttackTarget = true; break; }
                targetingTiming.Dispose();
                // Sentry-mode test Sarias start attacks as if the owner held HealBall.
                bool attackHeldBall = TestSariaAttacksFreely || AttacksOnHerOwn ? !modPlayer.LinkCable : HoldingHealBall;
                using (PerformanceProfiler.Measure(PerformanceCategory.SariaCombat))
                    Projectile.SariaAI((int)Transform, (int)ChannelTime, (bool)NotActive, (bool)foundTarget, (bool)Sleep, attackHeldBall, (int)CantAttackTimer, (int)ChannelState, (int)Eating, (bool)CanSee, hasZtargetReal);

                if (isOwnerAuthority)
                {
                    if (Main.rand.NextBool(550)
                        && SpecialAnimate <= 0)
                    {
                        SpecialAnimate = 60;
                        RaiseElectricCharge();
                        Projectile.netUpdate = true;
                    }
                    if (SpecialAnimate > 0)
                    {
                        SpecialAnimate--;
                        if (SpecialAnimate == 0)
                            Projectile.netUpdate = true;
                    }
                }
                /////end
                bool playerThreatNearby = false;
                bool playerIsStationary = followPlayer.velocity.Length() < 1f;
                NPC closestThreatNpc = null;
                float closestThreatNpcDistance = float.MaxValue;
                var threatTiming = PerformanceProfiler.Measure(PerformanceCategory.SariaThreatScan);
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile nearbyProjectile = Main.projectile[i];
                    if (!nearbyProjectile.active || i == Projectile.whoAmI)
                        continue;

                    bool isHarmfulProjectile = FlashBarrier.IsThreat(nearbyProjectile)
                        && nearbyProjectile.damage > 0;
                    if (isHarmfulProjectile
                        && Vector2.Distance(nearbyProjectile.Center, followPlayer.Center) <= PlayerThreatRadius)
                    {
                        playerThreatNearby = true;
                        break;
                    }
                }

                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC nearbyNpc = Main.npc[i];
                    if (!nearbyNpc.active
                        || nearbyNpc.friendly
                        || nearbyNpc.damage <= 0
                        || !nearbyNpc.CanBeChasedBy())
                    {
                        continue;
                    }

                    float nearbyNpcDistance = Vector2.Distance(nearbyNpc.Center, followPlayer.Center);
                    if (nearbyNpcDistance <= PlayerThreatRadius)
                    {
                        playerThreatNearby = true;
                        if (playerIsStationary && nearbyNpcDistance < closestThreatNpcDistance)
                        {
                            closestThreatNpc = nearbyNpc;
                            closestThreatNpcDistance = nearbyNpcDistance;
                        }
                    }
                }
                threatTiming.Dispose();

                //Flashupdate stuff
                UpdateInitialFlashBarrier(player, modPlayer, isOwnerAuthority);
                if (CantAttackTimer > 0)
                {
                    CantAttack = true;
                }
                if (Projectile.frame >= 44 && Projectile.frame <= 55 && Transform == 1)
                {
                    Projectile.AttackDust(ModContent.DustType<BubbleDust>(), 8, 34, coldVisual: true);
                }
                if (Projectile.frame >= 44 && Projectile.frame <= 55 && Transform == 2)
                {
                    Projectile.AttackDust(ModContent.DustType<FlameDust>(), 8, 34);
                }
                if (Projectile.frame >= 44 && Projectile.frame <= 55 && Transform == 3)
                {
                    Projectile.AttackDust2();
                }
                if (Projectile.frame >= 44 && Projectile.frame <= 55 && Transform == 6)
                {
                    Projectile.AttackDust(ModContent.DustType<ShadowFlameDust>(), 1, 34);
                }
                Vector2 idlePosition = followPlayer.Center;
                float speed = 2;
                float Close = 60;
                if (Eating <= 0 && !Sleep)
                {
                    if (player.HeldItem.type == ModContent.ItemType<FrozenYogurt>() || player.HeldItem.type == ModContent.ItemType<SariasConfect>())
                    {
                        Close = 20;
                        if ((player.ownedProjectileCounts[ModContent.ProjectileType<Notice>()] <= 0f) && !Holding)
                        {
                            if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<Notice>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                            Holding = true;
                            MoveTimer = 0;
                             }
                        }
                        if (HoldingHealBall)
                    {
                        Close = 60;
                        if (Holding)
                        {
                            Holding = false;
                        }
                    }
                    if (player.HeldItem.type != ModContent.ItemType<FrozenYogurt>() && player.HeldItem.type != ModContent.ItemType<SariasConfect>() && player.HeldItem.type != ModContent.ItemType<HealBall>())
                    {
                        Close = SariaMovementHealthPolicy.GetIdleCloseDistance(
                            _ownerMovementHealthBand);
                        if (Holding)
                        {
                            Holding = false;
                        }
                    }
                    // Emeraldspike force: push physical close to 0 while spikes are active.
                    bool spikeActive = player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike>()] > 0f
                        || player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike2>()] > 0f
                        || player.ownedProjectileCounts[ModContent.ProjectileType<Emeraldspike3>()] > 0f;

                    _closeTracker.Update(Projectile, followPlayer, Close, spikeActive);
                }
                float SariaOffsetX = _closeTracker.GetOffsetX(Projectile, followPlayer, Close);
                idlePosition.Y -= 15f;
                idlePosition.X += SariaOffsetX;
                _debugIdlePosition = idlePosition;
                Vector2 vectorToIdlePosition = idlePosition - Projectile.Center;
                float distanceToIdlePosition = vectorToIdlePosition.Length();
                bool _oneWallGreen = _detectorResults[2].Green ^ _detectorResults[3].Green;
                if (!MovesByKeys && _oneWallGreen && Vector2.Distance(Projectile.Center, followPlayer.Center) <= 19f && followPlayer.velocity.Length() < 1f && !Sleep && Eating <= 0)
                {
                    if (!_followSight)
                        _lockedIdlePosition = idlePosition; // snapshot position on rising edge
                    _followSight = true;
                }
                else if (MovesByKeys || Vector2.Distance(Projectile.Center, followPlayer.Center) > 20 || Sleep || Eating > 0)
                {
                    _followSight = false;
                }
                // While FollowSight is active, freeze the idle position so Saria
                // stops drifting and the direction vector stays at zero.
                // Also mirror the player's facing direction continuously while latched.
                if (_followSight)
                {
                    TrySetSariaDirection(followPlayer.direction);
                    idlePosition = _lockedIdlePosition;
                    vectorToIdlePosition = idlePosition - Projectile.Center;
                    distanceToIdlePosition = vectorToIdlePosition.Length();
                    _debugIdlePosition = idlePosition;
                }
                bool movingToThreatSide = false;
                if (closestThreatNpc != null
                    && playerIsStationary
                    && !Sleep
                    && !IsPlayerAsleep
                    && !Sneezing
                    && Eating <= 0
                    && ChannelState <= 0
                    && !IsTransforming
                    && !_followSight
                    && !Follow
                    && !_linkCableFollow)
                {
                    float idleSideOffset = Math.Abs(SariaOffsetX);
                    float enemySide = closestThreatNpc.Center.X - followPlayer.Center.X;
                    if (idleSideOffset > 0f && Math.Abs(enemySide) > 0.01f)
                    {
                        movingToThreatSide = true;
                        idlePosition.X = followPlayer.Center.X + Math.Sign(enemySide) * idleSideOffset;
                        vectorToIdlePosition = idlePosition - Projectile.Center;
                        distanceToIdlePosition = vectorToIdlePosition.Length();
                        _debugIdlePosition = idlePosition;
                    }
                }
                if (player.HasBuff(ModContent.BuffType<Veil>()) && Transform == 1)
                {
                    player.AddBuff(ModContent.BuffType<Veil>(), 8800);
                }

                if (IsPinnedTestSaria)
                {
                    // A pinned test Saria is always home at her anchor: idle animations,
                    // no far teleport toward the owner.
                    idlePosition = testAnchor;
                    vectorToIdlePosition = Vector2.Zero;
                    distanceToIdlePosition = 0f;
                    _debugIdlePosition = idlePosition;
                }
                else if (IsTestSaria)
                {
                    // Follow test Saria: the normal idle spot, moved back along the
                    // owner's line by her place in it.
                    idlePosition.X -= followPlayer.direction * TestFollowSpacing * (testFollowSlot + 1);
                    vectorToIdlePosition = idlePosition - Projectile.Center;
                    distanceToIdlePosition = vectorToIdlePosition.Length();
                    _debugIdlePosition = idlePosition;
                }
                Vector2 direction = idlePosition - Projectile.Center;

                if (MovesByKeys)
                {
                    // Manual hover has no idle target or automatic return route, and free roam finds its own way.
                    direction = Vector2.Zero;
                }
                else if (Follow || _linkCableFollow)
                {
                    // LinkCable mode: redirect idle position to the placed marker so all
                    // subsequent checks (LoS, direction, distance) operate on the cable target.
                    if (_linkCableFollow && _followMarkedPosition != Vector2.Zero)
                    {
                        idlePosition = _followMarkedPosition;
                        vectorToIdlePosition = idlePosition - Projectile.Center;
                        distanceToIdlePosition = vectorToIdlePosition.Length();
                    }

                    bool canSeeIdle = Collision.CanHitLine(Projectile.Center, 1, 1, idlePosition, 1, 1);
                    // Cursed Follow: player must be within FollowMarkerRange AND visible to skip A*.
                    // LinkCable: always use A* — never take the direct-steer shortcut.
                    bool playerDirectVisible = !_linkCableFollow && canSeeIdle &&
                        distanceToIdlePosition <= FollowMarkerRange;

                    if (playerDirectVisible)
                    {
                        // Direct line-of-sight — go straight, no A* needed.
                        if (_followPath.Count > 0)
                        {
                            _followPath.Clear();
                            _followPathLastGoal = Vector2.Zero;
                        }
                        direction = idlePosition - Projectile.Center;
                        _cursedSpeedScale = Math.Min(_cursedSpeedScale + 0.04f, 1f);
                        _cursedSeparated  = false;
                    }
                    else if (_followPath.Count > 0)
                    {
                        direction = GetFollowPathDirection();
                    }
                    else
                    {
                        if (Follow)
                        {
                            // No path — original separation logic unchanged.
                            // Enter separated when distance > CursedSeparationRadius.
                            // Exit only when distance <= CursedSeparationRadius AND clear LOS.
                            bool wasSeparated = _cursedSeparated;
                            if (!_cursedSeparated)
                            {
                                if (distanceToIdlePosition > CursedSeparationRadius)
                                    _cursedSeparated = true;
                            }
                            else
                            {
                                if (distanceToIdlePosition <= CursedSeparationRadius && canSeeIdle)
                                    _cursedSeparated = false;
                            }
                            // Transition: separated → reunited — reset MoveTimer so she can move immediately.
                            if (wasSeparated && !_cursedSeparated)
                            {
                                MoveTimer = 0;
                            }

                            if (_cursedSeparated)
                            {
                                // Too far away — let momentum bleed off naturally; scale decays to 0.
                                direction = Vector2.Zero;
                                _cursedSpeedScale = Math.Max(_cursedSpeedScale - 0.025f, 0f);
                            }
                            else
                            {
                                // Close enough — follow idle position; ramp speed back up.
                                direction = idlePosition - Projectile.Center;
                                _cursedSpeedScale = Math.Min(_cursedSpeedScale + 0.04f, 1f);
                            }
                        }
                        else
                        {
                            // LinkCable mode: no path yet — hold position.
                            direction = Vector2.Zero;
                            _cursedSpeedScale = Math.Min(_cursedSpeedScale + 0.04f, 1f);
                        }
                    }
                }
                else
                {
                    _cursedSeparated  = false;
                    _cursedSpeedScale = 1f;

                    // Far-teleport: when neither Follow nor Cursed is active and the idle
                    // position is beyond IdleTeleportThreshold, teleport instead of flying.
                    if (Main.myPlayer == Projectile.owner
                        && distanceToIdlePosition > IdleTeleportThreshold
                        && _idleTeleportTimer  <= 0
                        && _inWallTeleportTimer <= 0
                        && _pathTeleportTimer  <= 0
                        && CanMove > 0)
                    {
                        // Lock the target and start the 2-second wind-up.
                        _idleTeleportTarget = idlePosition;
                        _idleTeleportTimer  = IdleTeleportDuration;
                        StartTeleportWindUp(idlePosition, IdleTeleportDuration);
                    }

                    // Suppress normal flying movement while the idle teleport wind-up is active.
                    if (_idleTeleportTimer > 0)
                        direction = Vector2.Zero;
                }
                if (foundTarget && !MovesByKeys)
                {
                {
                        speed = 2;
                        // GreenPause: if the inner Green line of a wall detector is solid,
                        // suppress direction.X toward that wall so the movement formula
                        // cannot drift Saria into the tile. Priority is unaffected.
                        Vector2 gatedDirection = direction;
                        if (_wallPausedLeft  && gatedDirection.X < 0f) gatedDirection.X = 0f;
                        if (_wallPausedRight && gatedDirection.X > 0f) gatedDirection.X = 0f;
                        // Owner-authoritative while following: see note on the main integration below.
                        if (isOwnerAuthority || !OwnerDrivenMovement)
                            Projectile.velocity = (((Projectile.velocity * (13 - speed) + gatedDirection) / 20) * CanMove);
                    }
                }
                UpdateFreeRoam(player, followPlayer, modPlayer, isOwnerAuthority, trainingMovementPaused, foundTarget && attackHeldBall, targetCenter);
                PaceWoundedAttacks(isOwnerAuthority);
                int newCanMove;
                if (MovesByKeys ? IsKeyMovementBlocked()
                    : Sleep || Eating == 3 || Eating == 4 || Eating == 5 || Sneezing
                        || (ChannelState > 0 && (IsCharging <= 0 || Projectile.frame <= 8)))
                {
                    newCanMove = 0;
                }
                else if ((MoveTimer >= 275 && ((Projectile.frame >= 0) && (Projectile.frame <= 36)) && distanceToIdlePosition <= 180 && (Math.Abs(Projectile.velocity.X) <= .5) && SariaMovementHealthPolicy.IsFullForIdleStop(_ownerMovementHealthBand) && !playerThreatNearby))
                {
                    newCanMove = 0;
                }
                else
                {
                    newCanMove = 1;
                }
                // Override: keep CanMove = 1 when a food signal is active, the player is
                // holding the food item, and Saria is in idle frames so she walks to the player.
                bool foodSignalActive = Eating <= 0 && !Sleep && !Sneezing && Projectile.frame <= SariaIdleAnimator.IdleFrameMax && (player.ownedProjectileCounts[ModContent.ProjectileType<FrozenYogurtSignal>()] > 0f || player.ownedProjectileCounts[ModContent.ProjectileType<Competitivetime>()] > 0f);
                if (foodSignalActive)
                {
                    newCanMove = 1;
                }
                // Override: keep CanMove = 1 while actively following the A* path so the
                // idle-stop timer does not freeze her mid-walk.
                // Covers both intermediate nodes and the final approach (> 16px away).
                // Eating > 0 takes priority: she must not move while consuming food.
                if ((Follow || _linkCableFollow) && !Sneezing && Eating <= 0 && _followPath.Count > 0 &&
                    Vector2.Distance(SariaNavRef, _followPath[_followPath.Count - 1]) > 16f)
                {
                    newCanMove = 1;
                }
                // Override: stop Saria in place while the player is holding the FeelingRod.
                if (player.HeldItem.type == ModContent.ItemType<FeelingRod>())
                {
                    newCanMove = 0;
                }
                if (CanMove != newCanMove)
                {
                    CanMove = newCanMove;
                }
                // Told to stay, or left behind, she sleeps without her owner.
                if (Sleep && (distanceToIdlePosition > 280) && !StaysApart)
                {
                    MoveTimer = 0;
                }
                if (ChannelState > 0)
                {
                    MoveTimer = 0;
                }
                if (trainingMovementPaused)
                {
                    Projectile.velocity = IsInElectricBall ? player.velocity : Vector2.Zero;
                    _pathTeleportTimer = _idleTeleportTimer = _inWallTeleportTimer = 0;
                }
                else if (!MovesByKeys)
                {
                    Vector2 gatedDir = direction;
                    if (_followPath.Count == 0)
                    {
                        if (_wallPausedLeft  && gatedDir.X < 0f) gatedDir.X = 0f;
                        if (_wallPausedRight && gatedDir.X > 0f) gatedDir.X = 0f;
                    }
                    // Owner-authoritative movement: only the owner integrates velocity while in
                    // Follow/LinkCable mode. A non-owner sits ~100px behind the synced position,
                    // so re-running this formula makes it compute full speed toward the marker
                    // while the owner decelerates — then netUpdate snaps it back, causing jitter.
                    // Non-owners coast on the synced velocity and let position updates land.
                    if (isOwnerAuthority || !OwnerDrivenMovement)
                        Projectile.velocity = ((Projectile.velocity * (13 - speed) + gatedDir) / 20) * CanMove;
                }
                else if (_linkCableManual)
                {
                    ApplyLinkCableManualMovement(player, modPlayer, isOwnerAuthority);
                }
                else
                {
                    ApplyFreeRoamMovement(player, modPlayer, isOwnerAuthority);
                }
                // Follow / LinkCable mode: cap speed on both axes, scaled by _cursedSpeedScale.
                // Decays to 0 when separated (natural halt), ramps up when rejoining player.
                if (!trainingMovementPaused && !MovesByKeys && (Follow || _linkCableFollow))
                {
                    float maxSpeedX = (2.25f + 0.30f * MathF.Sin(Main.GameUpdateCount * (MathF.PI * 2f / 300f))) * _cursedSpeedScale;
                    float maxSpeedY = 4.5f * _cursedSpeedScale;
                    Projectile.velocity.X = Math.Clamp(Projectile.velocity.X, -maxSpeedX, maxSpeedX);
                    Projectile.velocity.Y = Math.Clamp(Projectile.velocity.Y, -maxSpeedY, maxSpeedY);
                    // Gentle bob: sine wave on Y so she floats rather than walking rigidly.
                    // Suppressed when a solid tile is within 1 tile above her head so she
                    // doesn't clip into ceilings in doorways or 3-tile-high hallways.
                    // Owner-only: GameUpdateCount is not synced, so a non-owner would bob at a
                    // different sine phase and fight the owner's netUpdate, causing jitter.
                    if (Main.myPlayer == Projectile.owner && Math.Abs(Projectile.velocity.X) > 0.1f)
                    {
                        bool lowCeiling = Collision.SolidCollision(
                            new Vector2(Projectile.position.X, Projectile.position.Y - 16f),
                            Projectile.width, 16);
                        // Walking a path on the ground: ground probes are disabled during
                        // path-follow and tileCollide is off, so the bob pumps her INTO the
                        // floor — then waypoint steering pulls her back up to the path line
                        // next ticks. That push-down/pull-up cycle reads as a small vertical
                        // stutter while she walks. Ground within 1.5 tiles (24px) underfoot
                        // (platforms/slopes included, same reach as the settle scan probe)
                        // → she is WALKING, not floating: skip the bob.
                        bool walkingOnGround = _followPath.Count > 0 && Collision.SolidCollision(
                            new Vector2(Projectile.position.X, Projectile.position.Y + Projectile.height),
                            Projectile.width, 24, true);
                        if (!lowCeiling && !walkingOnGround)
                            Projectile.velocity.Y += 0.35f * MathF.Sin(Main.GameUpdateCount * (MathF.PI * 2f / 100f));
                    }
                    // Force a denser sync while following so the client's velocity refreshes every
                    // ~2 ticks instead of every 3-4, keeping vertical motion smooth on remotes.
                    if (Main.myPlayer == Projectile.owner && _followPath.Count > 0 && Main.GameUpdateCount % 2 == 0)
                        Projectile.netUpdate = true;
                }
                // Ground-riding correction: nudge Saria's Y position so she rides just
                // above tile surfaces without clipping into them.
                // Probe 1 (hitbox): is her body overlapping a solid tile? → push up.
                // Probe 2 (ground line): 20px wide line directly under her feet — is it
                //   touching a tile? → she is properly grounded, do nothing.
                // Scan probe: 1.5 tiles (24px) tall below feet — is there a tile nearby?
                //   If ground line is clear but tile is close, and she's not sleeping → settle down.
                // Platforms, half-tiles, and slopes are included via acceptTopSurfaces=true.
                // X velocity is never touched. Settle-down is skipped while sleeping.
                if (!trainingMovementPaused && !MovesByKeys)
                {
                    // Ground-probe corrections only apply when Saria is within TileCollisionRadius
                    // of the player (non-Follow modes). Outside that range she floats freely.
                    // Hysteresis: probe activates at TileCollisionRadius, deactivates only at
                    // TileCollisionRadius + TileProbeHysteresis to prevent boundary jitter.
                    if (!Follow && !_cursedSeparated && !(_linkCableFollow && _followPath.Count > 0))
                    {
                        float distToPlayer = Vector2.Distance(Projectile.Center, followPlayer.Center);
                        // Fix 3: out-of-bounds recovery — disable probes immediately if Saria leaves the
                        // playable world, and only re-enable them once she has returned AND reached her
                        // idle position. This prevents her from re-entering the world still clipped into tiles.
                        bool outOfBounds = Projectile.Center.Y > (Main.maxTilesY - 10) * 16f
                                        || Projectile.Center.Y < 0f
                                        || Projectile.Center.X > (Main.maxTilesX - 10) * 16f
                                        || Projectile.Center.X < 0f;
                        _dbgOutOfBounds = outOfBounds;
                        bool nearIdle = distanceToIdlePosition <= 1f && !outOfBounds;
                        // Both wall probes fired last frame → Saria is wedged between two walls.
                        // Disable all detector corrections so she can phase through to idle position,
                        // mirroring the "too far from player" bypass. Re-enables naturally via nearIdle.
                        bool bothWallsWedged = _detectorResults[2].Pink && _detectorResults[3].Pink;
                        if ((outOfBounds && CanMove > 0) || bothWallsWedged)
                        {
                            ProbesActive = false;
                        }
                        else if (!ProbesActive)
                        {
                            // Re-enable only when within range AND at most one detector is active.
                            // Two or more active means she's still in cramped/solid geometry — stay off.
                            // LinkCable arrived: skip the player-distance gate entirely.
                            bool withinRange = _linkCableFollow
                                ? !outOfBounds
                                : distToPlayer <= TileCollisionRadius && !outOfBounds;
                            int activeCount =
                                (_detectorResults[0].IsActive ? 1 : 0) +
                                (_detectorResults[1].IsActive ? 1 : 0) +
                                (_detectorResults[2].Pink     ? 1 : 0) +
                                (_detectorResults[3].Pink     ? 1 : 0);
                            if (withinRange && activeCount <= 1 && !_inWall)
                                ProbesActive = true;
                        }
                        else if (ProbesActive && !_linkCableFollow && distToPlayer > TileCollisionRadius + TileProbeHysteresis && CanMove > 0)
                            ProbesActive = false;
                    }
                    else
                    {
                        // Following A* path: disable probes so detectors don't fight path movement.
                        if (_followPath.Count > 0)
                            ProbesActive = false;
                        else
                            // Cursed mode keeps probes on while not separated.
                            ProbesActive = !_cursedSeparated;
                    }
                    bool applyProbes = ProbesActive;

                    UpdateFollowRecovery(followPlayer);

                    Vector2 detectorVelocityBefore = Projectile.velocity;
                    int platformDropRow = UpdateFollowPlatformDrop(idlePosition, applyProbes, isOwnerAuthority, movingToThreatSide);
                    StopDescendingFollowWallApproach(idlePosition, applyProbes, platformDropRow);
                    SariaDetector.ApplyFollowing(_detectorConfigs, _detectorResults, Projectile.position,
                        applyProbes, Sleep, ref Projectile.position, ref Projectile.velocity,
                        Projectile.width, Projectile.spriteDirection,
                        out _lastProbeApplyDiagnostics, platformDropRow);
                    if (applyProbes)
                    {
                        StopWetFollowWallContact();
                        RecordNativeWallCorrection(detectorVelocityBefore, Projectile.velocity);
                        if (Projectile.velocity.X == 0f
                            && ((walkingStartupPreviousVelocityX < 0f && _detectorResults[2].GreenPaused)
                                || (walkingStartupPreviousVelocityX > 0f && _detectorResults[3].GreenPaused)))
                            RecordNativeWallCorrection(new Vector2(walkingStartupPreviousVelocityX, 0f), Projectile.velocity);
                    }

                    // Cache results for debug draw.
                    _dbgHitboxInTile   = _detectorResults[0].Pink;
                    _dbgGroundTouching = _detectorResults[0].Green;
                    _dbgTileBelow      = _detectorResults[0].Yellow;
                    _dbgWallLeft       = _detectorResults[2].Pink;
                    _dbgWallRight      = _detectorResults[3].Pink;
                    _wallPausedLeft    = _detectorResults[2].GreenPaused;
                    _wallPausedRight   = _detectorResults[3].GreenPaused;

                    _wasGroundedLastFrame = _dbgGroundTouching;

                    // Fix 2: if the physics detector confirms a wall on Saria's idle side,
                    // reinforce the hold timer so CachedClose doesn't ease outward into the tile.
                    float _distToPlayerForWall = Vector2.Distance(Projectile.Center, followPlayer.Center);
                    _closeTracker.ReinforceFromWall(_dbgWallLeft, _dbgWallRight, followPlayer.direction, _distToPlayerForWall);

                    // Fix 3: zero out X velocity toward the wall so Saria waits instead of jittering.
                    // Skipped while following A* path so walls on the route don't block her.
                    bool wallOnIdleSide = (followPlayer.direction > 0 && _dbgWallRight) || (followPlayer.direction < 0 && _dbgWallLeft);
                    if (wallOnIdleSide && _followPath.Count == 0)
                    {
                        float towardWall = followPlayer.direction; // +1 right, -1 left
                        if (Math.Sign(Projectile.velocity.X) == (int)towardWall)
                        {
                            Projectile.velocity.X = 0f;
                            _nativeWallBlockedDirection = (int)towardWall;
                        }
                    }
                }


                if (MovesByKeys)
                {
                    RefreshLinkCableProbeContacts();
                }

                // Pressure plate trigger — owner only.
                // Scans the bottom pixel row of Saria's hitbox for any tile that
                // vanilla marks as a player pressure plate. Fires HitSwitch once on
                // the rising edge (first tick she overlaps it) and resets when she
                // fully leaves, matching how vanilla handles player stepping on plates.
                if (Main.myPlayer == Projectile.owner)
                {
                    int ppTileY     = (int)((Projectile.position.Y + Projectile.height + -16) / 16f);
                    int ppTileXLeft = (int)(Projectile.position.X / 16f);
                    int ppTileXRight= (int)((Projectile.position.X + Projectile.width - 1) / 16f);

                    bool onPlateNow = false;
                    for (int tx = ppTileXLeft; tx <= ppTileXRight; tx++)
                    {
                        if (tx < 0 || ppTileY < 0 || tx >= Main.maxTilesX || ppTileY >= Main.maxTilesY)
                            continue;
                        Tile t = Main.tile[tx, ppTileY];
                        if (!t.HasTile) continue;
                        // All player-triggerable pressure plate tile types (vanilla IDs).
                        int tt = t.TileType;
                        bool isPlayerPlate = tt == 135  // Red
                                          || tt == 137  // Green
                                          || tt == 138  // Gray
                                          || tt == 262  // Lihzahrd
                                          || tt == 420; // Brown
                        if (!isPlayerPlate) continue;

                        onPlateNow = true;
                            if (!_wasOnPressurePlateLastFrame)
                            {
                                if (Main.netMode == NetmodeID.MultiplayerClient)
                                    NetMessage.SendData(MessageID.HitSwitch, -1, -1, null, tx, ppTileY);
                                else
                                    Wiring.HitSwitch(tx, ppTileY);
                            }
                    }
                    _wasOnPressurePlateLastFrame = onPlateNow;
                }

                UpdateTraversalDoors();
                if (isOwnerAuthority && !IsTestSaria && !InCursedForm && Eating <= 0 && !Sneezing && !Sleep && player.ownedProjectileCounts[ModContent.ProjectileType<FrozenYogurtSignal>()] > 0f && distanceToIdlePosition <= 20 && Projectile.frame < 36)
                {
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Healpulse"), player.Center);
                    player.AddBuff(ModContent.BuffType<Soothing>(), 18000);
                    SetMoodFor(MoodState.Happy, 600, priority: 1);
                    Eating = 3;
                    Projectile.frame = 0;
                    EatingFrame = 1;
                }
                if (isOwnerAuthority && !IsTestSaria && !InCursedForm && Eating <= 0 && !Sneezing && !Sleep && player.ownedProjectileCounts[ModContent.ProjectileType<Competitivetime>()] > 0f && distanceToIdlePosition <= 20 && Projectile.frame < 36)
                {
                    player.AddBuff(ModContent.BuffType<Overcharged>(), 45000);
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/StatRaise"), Projectile.Center);
                    if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<PowerUp>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                    SetMoodFor(MoodState.Happy, 800, priority: 1);
                    Eating = 4;
                    Projectile.frame = 0;
                    EatingFrame = 1;
                }
                if (Eating == 3 || Eating == 4 || Eating ==5)
                {
                    Projectile.spriteDirection = 1;
                }
                if (isOwnerAuthority && !InCursedForm && !SariaZoneSnow && player.statLife < (player.statLifeMax2) / 4 && !player.HasBuff(ModContent.BuffType<HealpulseBuff>()) && !player.HasBuff(ModContent.BuffType<Sickness>()) && !player.HasBuff(ModContent.BuffType<BloodmoonBuff>()) && !player.HasBuff(ModContent.BuffType<EclipseBuff>()))
                {
                    SetMoodFor(MoodState.Sad, 420, priority: 1);
                    player.statLife += 500;
                    player.AddBuff(ModContent.BuffType<HealpulseBuff>(), 3000);
                    for (int j = 0; j < 1; j++) //set to 2
                    {
                        if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<Heal>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                    }
                }
                if (Projectile.NewIdlePosition(51))
                {
                    if (Projectile.velocity.X >= 0.25)
                    {
                        TrySetSariaDirection(1);
                    }
                    if (Projectile.velocity.X <= -0.25)
                    {
                        TrySetSariaDirection(-1);
                    }
                }
                else if (!Projectile.NewIdlePosition(51))
                {
                    if (Projectile.velocity.X >= 1.25)
                    {
                        TrySetSariaDirection(1);
                    }
                    if (Projectile.velocity.X <= -1.25)
                    {
                        TrySetSariaDirection(-1);
                    }
                }

                if (Projectile.frame == 25 && Sleep && MoveTimer >= 550)
                {
                    Projectile.SneezeDust(ModContent.DustType<Z>(), 40, 1, -10, 3, -12);
                }
                ///Sleep Ai
                bool preventUnderwaterSleep = !Sleep && !CanFallAsleepInCurrentLiquid();
                if ((Math.Abs(Projectile.velocity.X) >= 0.5f) || (Math.Abs(Projectile.velocity.Y) >= 0.5f))
                {
                    MoveTimer = 0;
                }
                if ((Math.Abs(Projectile.velocity.X) < 0.5f) && (Math.Abs(Projectile.velocity.Y) < 0.5f))
                {
                    int moveTimerRate = HoldingHealBall ? 1 : 2;
                    if (MoveTimer < 10000 && Sleep)
                    {
                        MoveTimer += 1;
                    }
                    else if (MoveTimer < 5000 && !Sleep)
                    {
                        MoveTimer += moveTimerRate;
                    }
                }
                if (SariaTalking && !Sleep)
                {
                    if (MoveTimer >= 277)
                    {
                        MoveTimer = 276;
                    }
                }
                if (preventUnderwaterSleep && MoveTimer >= 5000)
                {
                    MoveTimer = 4999;
                }
                if (MoveTimer == 0)
                {
                    Sleep = false;
                    SleepHeal = 0;
                    Projectile.netUpdate = true;
                }
                if (Sleep && MoveTimer >= 8000 && SleepHeal <= 0 && (Main.myPlayer == Projectile.owner))
                {
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Healpulse"), player.Center);
                    player.AddBuff(ModContent.BuffType<Soothing>(), 44000);
                    SetMoodFor(MoodState.Normal, 180, priority: 0);
                    SleepHeal = 1;
                    if (player.HasBuff(ModContent.BuffType<Drained>()))
                    {
                        player.ClearBuff(ModContent.BuffType<Drained>());
                    }
                }
                if (Sleep && MoveTimer >= 10000 && (Main.myPlayer == Projectile.owner))
                {
                    if (player.HasBuff(ModContent.BuffType<Drained>()))
                    {
                        player.ClearBuff(ModContent.BuffType<Drained>());
                    }
                    if (MoveTimer >= 10000)
                    {
                        player.AddBuff(ModContent.BuffType<Overcharged>(), 30000);
                        ChangeSickness(SicknessBarMax);
                        if (SoundTimer <= 0)
                        {
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/StatRaise"), Projectile.Center);
                            for (int j = 0; j < 1; j++) //set to 2
                            {
                                if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<PowerUp>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                            }
                            SoundTimer = 1;
                        }
                        SetMoodFor(MoodState.Happy, 180, priority: 5);
                        MoveTimer = 0;
                        SoundTimer = 0;
                        Projectile.netUpdate = true;
                    }
                }
                if (player.sleeping.isSleeping && Eating <= 0 && !_linkCableManual && !_linkCableWakeRequested && !preventUnderwaterSleep)
                {
                    if (MoveTimer <= 6000)
                    {
                        MoveTimer = 6000;
                    }
                    if (IsPlayerAsleep && !Sleep)
                    {
                        if (Projectile.frame < 14)
                        {
                            Projectile.frame = 14;
                        }
                    }
                    else if (!IsPlayerAsleep && !Sleep && ChannelState <= 0)
                    {
                        if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<Notice>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                        IsPlayerAsleep = true;
                    }
                }
                if (!player.sleeping.isSleeping || _linkCableManual || _linkCableWakeRequested || preventUnderwaterSleep)
                {
                    IsPlayerAsleep = false;
                }
                if (MoveTimer >= (5000) && Projectile.frame == 19 && !foundTarget && Eating <= 0 && Mood != (int)MoodState.Cursed)
                {
                    Sleep = true;
                    Projectile.netUpdate = true;
                }
                ///eatingAI
                if (IsEatingFogFrame)
                {
                    Projectile.SneezeDust(ModContent.DustType<Fog>(), 1, 1, -10, 10, -17, coldVisual: true);
                }
                if (isOwnerAuthority && IsEatingEndFrame)
                {
                    Eating = 5;
                    Projectile.frame = 22;
                    EatingFrame = 0;
                    Vector2 Throw = Projectile.Center;
                    Throw.Y += 0f;
                    Throw.X += 40f;
                    Vector2 ThrowToo = Projectile.DirectionTo(Main.MouseWorld).SafeNormalize(Vector2.Zero);
                    Projectile.NewProjectile(Projectile.GetSource_FromThis(), Throw, ThrowToo * 10, ModContent.ProjectileType<EmptyCup>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                    Projectile.netUpdate = true;
                }

                ///end of sleep ai
                // Keep the existing psychic eyes throughout recharge as well as
                // the brief core/expanded-barrier setup visual.
                bool flashBarrierSetupActive = FlashCooldownTimer > 0 || FlashBarrier.IsSettingUpFor(Projectile);
                SariaPsychicEyes.UpdateOpacity(Projectile, ChannelState, Transform, flashBarrierSetupActive);
                // Visual-only eye-tracking tick — runs on EVERY client so remote
                // observers see Saria's eyes follow her owner just like the owner does.
                // Reads only synced state (_eyeFreeMode, _eyeLookingBack, projectile.owner)
                // so it cannot desync gameplay.
                IdleAnimator.UpdateEyeOffsetVisual(Projectile, (int)Transform);

                // Non-owner clients: force states directly from synced bools every tick
                // so the transition animations never flicker between packets.
                if (Projectile.owner != Main.myPlayer)
                {
                    //IdleAnimator.ApplySyncedLegState(LegsIsCasual, LegsGoingToCasual, LegsIsProper, LegsGoingToProper); // commented out to verify eye fix independently
                    IdleAnimator.ApplySyncedLegState(LegsIsCasual, LegsGoingToCasual, LegsIsProper, LegsGoingToProper);
                    IdleAnimator.ApplySyncedArmState(ArmsIsDown, ArmsGoingUp, ArmsIsUp, ArmsGoingDown);
                    IdleAnimator.ApplySyncedEyeState(EyesLooking, EyesBlinking, EyesOpening);
                    IdleAnimator.DisplayedMood = DisplayedMoodSync;

                    // Detect transform start/end from synced TransformTimer for non-owner sound playback
                    if (Main.netMode != NetmodeID.Server)
                    {
                        bool remoteJustStarted = _prevTransformTimerRemote <= 0 && TransformTimer > 0;
                        bool remoteJustEnded   = _prevTransformTimerRemote > 0  && TransformTimer == 0;
                        if (remoteJustStarted)
                        {
                            SoundEngine.PlaySound(SoundID.Item4, Projectile.Center);
                            if (SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound old))
                                old.Stop();
                            _transformLoopSlot = SoundEngine.PlaySound(
                                new SoundStyle("SariaMod/Sounds/TransformLoop") { MaxInstances = 1, Volume = 0.7f },
                                Projectile.Center);
                        }
                        else if (remoteJustEnded)
                        {
                            if (SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound done))
                                done.Stop();
                            SoundEngine.PlaySound(SoundID.Item4, Projectile.Center);
                        }

                        // Keep loop position tracking Saria every tick
                        if (TransformTimer > 0 && SoundEngine.TryGetActiveSound(_transformLoopSlot, out ActiveSound active))
                            active.Position = Projectile.Center;

                        _prevTransformTimerRemote = TransformTimer;
                    }
                }

                // Shared teleport presentation runs for the owner and observers alike.
                if (Main.netMode != NetmodeID.Server)
                {
                    bool tpJustStarted = _prevTeleportTimerPresentation <= 0 && _inWallTeleportTimer > 0;
                    bool tpJustEnded   = _prevTeleportTimerPresentation > 0  && _inWallTeleportTimer == 0;

                    if (tpJustStarted)
                    {
                        // Cache both positions now — by the time tpJustEnded fires the
                        // netUpdate will have snapped Projectile.Center and zeroed _inWallEscapeTarget.
                        _tpCachedSrc  = Projectile.Center;
                        _tpCachedDest = _inWallEscapeTarget;

                        SoundEngine.PlaySound(SoundID.Item4, Projectile.Center);
                        if (SoundEngine.TryGetActiveSound(_tpLoopSlot, out ActiveSound tpOld))
                            tpOld.Stop();
                        _tpLoopSlot = SoundEngine.PlaySound(
                            new SoundStyle("SariaMod/Sounds/TransformLoop") { MaxInstances = 1, Volume = 0.7f },
                            Projectile.Center);
                        for (int _i = 0; _i < 20; _i++)
                        {
                            Vector2 _vel = Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(1.5f, 4f);
                            Dust _d = Dust.NewDustPerfect(Projectile.Center, ModContent.DustType<AbsorbPsychic>(), _vel, Scale: 1.4f);
                            _d.noGravity = true;
                        }
                    }
                    else if (tpJustEnded)
                    {
                        if (SoundEngine.TryGetActiveSound(_tpLoopSlot,     out ActiveSound src)) src.Stop();
                        if (SoundEngine.TryGetActiveSound(_tpDestLoopSlot, out ActiveSound dst)) dst.Stop();
                        SoundEngine.PlaySound(SoundID.Item4, _tpCachedSrc != Vector2.Zero ? _tpCachedSrc : Projectile.Center);
                        SoundEngine.PlaySound(SoundID.Item4);
                        // Source burst — at Saria's position before the teleport.
                        SpawnTeleportBurst(_tpCachedSrc != Vector2.Zero ? _tpCachedSrc : Projectile.Center);
                        // Destination burst — at the locked teleport target.
                        if (_tpCachedDest != Vector2.Zero)
                        {
                            SpawnTeleportBurst(_tpCachedDest);
                        }
                        _tpCachedSrc  = Vector2.Zero;
                        _tpCachedDest = Vector2.Zero;
                    }

                    // Snapshot BEFORE the decrement so that on the tick after the countdown
                    // reaches 0, the previous presentation timer is still positive and tpJustEnded fires.
                    _prevTeleportTimerPresentation = _inWallTeleportTimer;

                    if (Projectile.owner != Main.myPlayer && _inWallTeleportTimer > 0)
                    {
                        _inWallTeleportTimer--;
                        if (SoundEngine.TryGetActiveSound(_tpLoopSlot, out ActiveSound tpActive))
                            tpActive.Position = Projectile.Center;
                    }
                }
                if (Projectile.owner == Main.myPlayer)
                {
                    bool newLegsIsCasual      = IdleAnimator.CurrentLegState == SariaIdleAnimator.LegState.Casual;
                    bool newLegsGoingToCasual  = IdleAnimator.CurrentLegState == SariaIdleAnimator.LegState.GoingToCasual;
                    bool newLegsIsProper       = IdleAnimator.CurrentLegState == SariaIdleAnimator.LegState.Proper;
                    bool newLegsGoingToProper  = IdleAnimator.CurrentLegState == SariaIdleAnimator.LegState.GoingToProper;
                    bool newArmsIsDown         = IdleAnimator.CurrentArmState == SariaIdleAnimator.ArmState.Down;
                    bool newArmsGoingUp        = IdleAnimator.CurrentArmState == SariaIdleAnimator.ArmState.GoingUp;
                    bool newArmsIsUp           = IdleAnimator.CurrentArmState == SariaIdleAnimator.ArmState.Up;
                    bool newArmsGoingDown      = IdleAnimator.CurrentArmState == SariaIdleAnimator.ArmState.GoingDown;
                    bool newEyesLooking        = IdleAnimator.CurrentEyeState == SariaIdleAnimator.EyeState.Looking;
                    bool newEyesBlinking       = IdleAnimator.CurrentEyeState == SariaIdleAnimator.EyeState.Blinking;
                    bool newEyesOpening        = IdleAnimator.CurrentEyeState == SariaIdleAnimator.EyeState.Opening;
                    int newDisplayedMoodSync   = IdleAnimator.DisplayedMood;
                    if (Projectile.frame != frameToSync || Projectile.spriteDirection != directionToSync
                        || newLegsIsCasual != LegsIsCasual || newLegsGoingToCasual != LegsGoingToCasual
                        || newLegsIsProper != LegsIsProper || newLegsGoingToProper != LegsGoingToProper
                        || newArmsIsDown != ArmsIsDown || newArmsGoingUp != ArmsGoingUp
                        || newArmsIsUp != ArmsIsUp || newArmsGoingDown != ArmsGoingDown
                        || newEyesLooking != EyesLooking || newEyesBlinking != EyesBlinking
                        || newEyesOpening != EyesOpening || newDisplayedMoodSync != DisplayedMoodSync
                        || EatingFrame != eatingFrameToSync)
                    {
                        frameToSync = Projectile.frame;
                        eatingFrameToSync = EatingFrame;
                        syncedFrameCounter = Projectile.frameCounter;
                        directionToSync = Projectile.spriteDirection;
                        LegsIsCasual     = newLegsIsCasual;
                        LegsGoingToCasual = newLegsGoingToCasual;
                        LegsIsProper     = newLegsIsProper;
                        LegsGoingToProper = newLegsGoingToProper;
                        ArmsIsDown    = newArmsIsDown;
                        ArmsGoingUp   = newArmsGoingUp;
                        ArmsIsUp      = newArmsIsUp;
                        ArmsGoingDown = newArmsGoingDown;
                        EyesLooking  = newEyesLooking;
                        EyesBlinking = newEyesBlinking;
                        EyesOpening  = newEyesOpening;
                        DisplayedMoodSync = newDisplayedMoodSync;
                        Projectile.netUpdate = true;
                    }
                    int frameSpeed = 30; //reduced by half due to framecounter speedup
                    Projectile.frameCounter += 2;
                    if (Projectile.frameCounter >= frameSpeed)
                    {
                        psychicAnimationFrameStep++;
                        Projectile.frameCounter = 0;
                        AdvanceMovementHoverSound((Projectile.ai[0] == 0 || Projectile.ai[0] == 3 || Projectile.ai[0] == 4)
                            && (Projectile.velocity.Y < -1f
                                || Projectile.velocity.Y < 4f && Math.Abs(Projectile.velocity.X) >= 4f));
                        if (Projectile.frame >= Main.projFrames[ModContent.ProjectileType<Saria>()]) //error here! you had the wrong projectile id, so the animation did not use the right frames
                        {
                            Projectile.frame = 0;
                        }
                        // Eating 3/4: the eating counter steps here and sets the body frame.
                        bool eatingFrameStepped = AdvanceEatingFrame();

                        if (Projectile.ai[0] == 0 || Projectile.ai[0] == 3 || Projectile.ai[0] == 4)
                        {
                            if ((Projectile.velocity.Y) > -1f && (Projectile.velocity.Y) < 1f && Math.Abs(Projectile.velocity.X) <= .25) //Idle animation, notice how I have (
                                                                                                                                         //
                                                                                                                                         //.Y greater than -3f and less than 4f. this DID conflict with the rising and Falling animations but this is how i fixed it.
                            { ////however you set up the attack animation, make sure that none of these other animations override it.
                              //that's easy legit just
                                if (!eatingFrameStepped)
                                    Projectile.frame++;
                                if (IdleAnimator.IsActive && Projectile.frame > SariaIdleAnimator.IdleFrameMax && !IsPlayerAsleep)
                                {
                                    Projectile.frame = 0;
                                }
                                if (Projectile.frameCounter <= 36)
                                {
                                    Projectile.frameCounter = 0;
                                }
                                if (Sleep && MoveTimer > 250)
                                {
                                    if (Projectile.frame == 20)
                                    {
                                        Projectile.frame = 22;
                                        PlaySyncedSariaSound(SariaSoundId.Hover);
                                    }
                                    if (Projectile.frame >= 26 && MoveTimer >= 550)
                                    {
                                        Projectile.frame = 22;
                                        PlaySyncedSariaSound(SariaSoundId.Hover);
                                }
                                }
                                ///Charging animation
                                if (NotActive && ChannelState > 0)
                                {
                                    if (Projectile.frame >= 36 || Projectile.frame < 4)
                                    {
                                        if (IsCharging <= 0)
                                        {
                                            Projectile.frame = 4;
                                        }
                                        else
                                        {
                                            Projectile.frame = 8;
                                        }
                                    }
                                    if (Projectile.frame >= 4 && Projectile.frame < 36 && IsCharging <= 0)
                                    {
                                        Projectile.frame = 4;
                                    }
                                    if (Projectile.frame >= 12 && Projectile.frame < 36)
                                    {
                                        Projectile.frame = 8;
                                    }
                                }
                                ////end of charging animation
                                // Timer doubling at frame 22 during sneeze animation
                                if (Projectile.frame == 22 && Sneezing)
                                {
                                    IdleAnimator.OnSneezeDust();
                                }
                                if (Projectile.frame == 26 && (player.ownedProjectileCounts[ModContent.ProjectileType<Notice>()] <= 0f) && Sleep)
                                {
                                    if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<Notice>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                                }
                                if (Projectile.frame == 23 && !Sleep)
                                {
                                    PlaySyncedSariaSound(SariaSoundId.Step2);
                                }
                                if (Projectile.frame >= 36 && Eating % 5 == 0)
                                {
                                    Projectile.frame = 0;
                                    Eating = 0;
                                    if (Sleep)
                                    {
                                        Sleep = false;
                                    }
                                    PlaySyncedSariaSound(SariaSoundId.Step1);
                                }
                                // Sneeze animation completion — frame 35 displays for one tick, wraps at 36
                                if (Sneezing && Projectile.frame > 36)
                                {
                                    Projectile.frame = 0;
                                    Sneezing = false;
                                    BloodSneeze = false;
                                }
                                ////this is the random heal timer for when player is standng still. this one will need to be reworked to be on a seperate timer during idle animation.
                                // Test Sarias idle far from their owner, so they skip this idle heal.
                                if (!SariaZoneSnow && !IsTestSaria && !InCursedForm && Projectile.frame == 18 && player.statLife < ((player.statLifeMax2) - (player.statLifeMax2 / 4)) && !player.HasBuff(ModContent.BuffType<Healpulse2Buff>()))
                                                {
                                                    SetMoodFor(MoodState.Sad, 420, priority: 1);
                                                    player.statLife += 500;
                                                    if (!player.HasBuff(ModContent.BuffType<Healpulse2Buff>()))
                                                    {
                                                        for (int j = 0; j < 1; j++) //set to 2
                                                        {
                                                                    if (Main.myPlayer == Projectile.owner) Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.position.X + 0, Projectile.position.Y + -24, 0, 0, ModContent.ProjectileType<Heal>(), (int)(Projectile.damage), 0f, Projectile.owner, player.whoAmI, Projectile.whoAmI);
                                                                }
                                            }
                                            player.AddBuff(ModContent.BuffType<Healpulse2Buff>(), 3000);
                                }
                            }

                            if ((Projectile.velocity.Y) < 4f && Math.Abs(Projectile.velocity.X) > 0.25f && Math.Abs(Projectile.velocity.X) < 4f && Projectile.velocity.Y >= -1f) //walking animation and such (not while rising; rising uses the flying frames below)
                            {
                                int previousWalkingFrame = Projectile.frame;
                                Projectile.frame++;
                                Projectile.frameCounter += 3;
                                if (Projectile.frame <= 40)
                                {
                                    Projectile.frameCounter = 0;
                                }
                                if (Projectile.frame >= 40)
                                {
                                    Projectile.frame = 36;
                                }
                                if (Projectile.frame < 36)
                                {
                                    Projectile.frame = 36;
                                }
                                ApplySubmergedWalkingFrame(previousWalkingFrame);
                            }
                            // One chain: when running and rising overlap (rising while moving
                            // sideways fast), running wins; walking stops once she rises faster
                            // than 1. Separate ifs let both step the frame each update and froze her on frame 40.
                            else if ((Projectile.velocity.Y) < 4f && Math.Abs(Projectile.velocity.X) >= 4f)//running or (floating) animation
                            {
                                Projectile.frame++;
                                if (Projectile.frameCounter < 43)
                                {
                                    Projectile.frameCounter = 0;
                                }
                                if (Projectile.frame >= 43)
                                {
                                    Projectile.frame = 40;
                                }
                                if (Projectile.frame < 40)
                                {
                                    Projectile.frame = 40;
                                }
                            }
                            else if ((Projectile.velocity.Y) < -1f) //rising animation
                            {
                                Projectile.frame++;
                                if (Projectile.frameCounter < 43)
                                {
                                    Projectile.frameCounter = 0;
                                }
                                if (Projectile.frame >= 43)
                                {
                                    Projectile.frame = 40;
                                }
                                if (Projectile.frame < 40)
                                {
                                    Projectile.frame = 40;
                                    PlaySyncedSariaSound(SariaSoundId.Fly);
                                }
                            }
                            if ((Projectile.velocity.Y > 4f && Math.Abs(Projectile.velocity.X) > 0.25f) || (Projectile.velocity.Y > 1f && Math.Abs(Projectile.velocity.X) < 0.25f)) //falling while nearly still
                            {
                                Projectile.frame++;
                                if (Projectile.frameCounter < 99)
                                {
                                    Projectile.frameCounter = 0;
                                }
                                if (Projectile.frame >= 99)
                                {
                                    Projectile.frame = 97;
                                }
                                if (Projectile.frame < 97)
                                {
                                    Projectile.frame = 97;
                                }
                            }
                        }
                        Projectile.SariaAttacks((int)Transform, (int)CantAttackTimer, (int)ChannelAttack, (bool)foundTarget, (Vector2)targetCenter);
                        // Pinned test Sarias are always stationary; Sentry mode faces targets without HealBall.
                        UpdateAttackFacing(modPlayer, playerIsStationary || IsPinnedTestSaria || FreeRoaming,
                            IsTestSaria || AttacksOnHerOwn ? attackHeldBall : HoldingHealBall, foundTarget, targetCenter);
                    }
                    // --- Sneeze Timer (ticks constantly, not just during idle) ---
                    // Biome rates with indoor/outdoor distinction
                    if (player.behindBackWall && player.HasBuff(BuffID.Campfire))
                    {
                        IdleAnimator.SneezeBiomeRate = 0.05f;
                    }
                    else
                    {
                        bool isIndoors = player.behindBackWall;
                        if (player.ZoneSnow)
                            IdleAnimator.SneezeBiomeRate = isIndoors ? 1.3f : 3.0f;
                        else if (player.ZoneJungle)
                            IdleAnimator.SneezeBiomeRate = isIndoors ? 1.0f : 3.0f;
                        else if (player.ZoneForest)
                            IdleAnimator.SneezeBiomeRate = isIndoors ? 1.0f : 2.0f;
                        else if (player.ZoneSkyHeight)
                            IdleAnimator.SneezeBiomeRate = 1.5f;
                        else if (player.ZoneDesert && !Main.dayTime)
                            IdleAnimator.SneezeBiomeRate = 1.5f;
                        else if (player.ZoneHallow)
                            IdleAnimator.SneezeBiomeRate = 0.2f;
                        else
                            IdleAnimator.SneezeBiomeRate = 1.0f;

                        // Rain bonus (outdoor only, not in Zora/water form)
                        if (player.ZoneRain && !isIndoors && Transform != 1)
                            IdleAnimator.SneezeBiomeRate = Math.Max(IdleAnimator.SneezeBiomeRate, 2.0f);

                        // Biome weakness bonus — StatLower means she's struggling,
                        // stacks +3 on top of whatever the biome already gives
                        if (player.HasBuff(ModContent.BuffType<StatLower>()))
                            IdleAnimator.SneezeBiomeRate += 3.0f;
                    }

                    // Cursed — flat addition like StatLower, stacks aggressively
                    if (Cursed)
                        IdleAnimator.SneezeBiomeRate += 4.0f;

                    // Standing still long enough to sleep — sneeze builds faster
                    // (outside the campfire if/else so it stacks even indoors)
                    if (MoveTimer >= 5000)
                        IdleAnimator.SneezeBiomeRate += HoldingHealBall ? 1.0f : 1.5f;

                    // Boss alive → suppress sneezing entirely (timer stays at max)
                    bool bossAlive = false;
                    for (int b = 0; b < Main.maxNPCs; b++)
                    {
                        if (Main.npc[b].active && Main.npc[b].boss) { bossAlive = true; break; }
                    }

                    if (bossAlive)
                        IdleAnimator.ResetSneezeTimer();
                    else if (!Sneezing)
                        IdleAnimator.TickSneezeTimer();

                    // --- Idle Animator (runs AFTER frame advance so Update sees the same
                    //     Projectile.frame that Draw will see — eliminates 1-tick desync
                    //     that caused flicker/jitter on state transitions) ---
                    bool isIdleForAnimator =
                        (Projectile.ai[0] == 0 || Projectile.ai[0] == 3 || Projectile.ai[0] == 4)
                        && Projectile.velocity.Y > -1f && Projectile.velocity.Y < 1f
                        && Math.Abs(Projectile.velocity.X) <= 0.25f
                        && !Sleep && !IsPlayerAsleep && Eating <= 0 && ChannelState <= 0;

                    if (isIdleForAnimator)
                    {
                        if (!IdleAnimator.IsActive)
                        {
                            // Failsafe: if idle conditions are met but frame is stuck
                            // between idle range and walking range (4-35), reset to 0.
                            // Skip if Sneezing — the sneeze animation uses frames 12-35.
                            if (Projectile.frame > SariaIdleAnimator.IdleFrameMax && Projectile.frame < 36 && !Sneezing)
                            {
                                Projectile.frame = 0;
                            }

                            // DON'T activate until frame naturally enters idle range (0-3).
                            if (Projectile.frame <= SariaIdleAnimator.IdleFrameMax)
                            {
                                IdleAnimator.IsActive = true;
                                Projectile.frameCounter = 0; // clean timing on entry
                                Sneezing = false; // Clear sneeze flag when returning to normal idle
                                BloodSneeze = false;
                            }
                        }

                        // Only run idle logic once actually active
                        if (IdleAnimator.IsActive)
                        {
                            // Safety clamp — should rarely fire now that activation is delayed
                            if (Projectile.frame > SariaIdleAnimator.IdleFrameMax)
                            {
                                Projectile.frame = 0;
                            }

                            IdleAnimator.Update(Projectile, (int)Transform);

                            // Sneeze trigger — overlays aligned + warmup complete, start sneeze animation
                            if (IdleAnimator.IsSneezeReady)
                            {
                                Projectile.frame = 12;
                                IdleAnimator.OnSneezeStart();
                                IdleAnimator.Deactivate();
                                Sneezing = true;
                                BloodSneeze = player.HasBuff(ModContent.BuffType<StatLower>()) || Cursed;
                            }
                        }
                    }
                    else if (IdleAnimator.IsActive)
                    {
                        // Normal idle interrupted (movement, etc.) — timer keeps ticking naturally
                        IdleAnimator.Interrupt(this);
                    }
                    // Note: Sneezing is protected by CanMove=0, so isIdleForAnimator stays true
                    // and we never reach this branch during frames 12-35.
                    // --- End Idle Animator ---

                    // --- Forced Sneeze (biome weakness / StatLower debuff / Cursed) ---
                    // When weakened by biome disadvantage OR cursed, the sneeze fires as soon as
                    // the timer reaches 0 regardless of animation state (walking, flying, etc.).
                    // Only charging and active attack animations are excluded.
                    // CanMove is forced to 0 so she stops even if enemies are nearby.
                    if ((player.HasBuff(ModContent.BuffType<StatLower>()) || Cursed) && IdleAnimator.IsSneezeQueued
                        && !Sneezing && !Sleep && Eating <= 0 && ChannelState <= 0
                        && !(Projectile.frame >= 44 && Projectile.frame <= 55)
                        && Projectile.ai[0] != 1 && Projectile.ai[0] != 2)
                    {
                        Projectile.frame = 12;
                        Projectile.frameCounter = 0;
                        Sneezing = true;
                        BloodSneeze = true;
                        CanMove = 0;
                        IdleAnimator.OnSneezeStart();
                        if (IdleAnimator.IsActive)
                            IdleAnimator.Deactivate();
                    }
                    // --- End Forced Sneeze ---
                    UpdateWalkingStartupVisual(walkingStartupPreviousVelocityX, direction.X);
                    UpdateJumpPeakVisual();
                    ClearSneezeStateOutsideAnimation();
                }

            }
            UpdateLinkCableDestinationMarker();
            using (PerformanceProfiler.Measure(PerformanceCategory.SariaPsychicBodyVisuals))
            {
                UpdateChargingArmVisual();
                UpdatePsychicMovementWaves();
                UpdatePsychicHandVisual();
                UpdatePsychicArmVisual();
                UpdatePsychicLegVisual();
                UpdatePsychicPelletOrbitVisuals();
                UpdatePsychicHeadVisual();
            }
            // Tick teleport phase every AI tick so it advances even when Saria is off-screen.
            if (Main.netMode != NetmodeID.Server)
                TickTeleportPhase();
            FinalizeRemoteFollowSimulation();
            SariaNativeMovementDiagnostics.RecordAiEnd(
                this,
                Projectile.position,
                Projectile.velocity,
                _followSight,
                _inWall,
                _debugIdlePosition,
                _inWallEscapeTarget,
                _inWallTeleportTimer,
                _pathTeleportTimer,
                _idleTeleportTimer,
                _nativeWallBlockedDirection,
                _lastProbeApplyDiagnostics);
            RecordFollowDiagnosticTick(
                Main.player[Projectile.owner],
                Main.netMode == NetmodeID.SinglePlayer
                    || (Main.netMode == NetmodeID.MultiplayerClient
                        && Main.myPlayer == Projectile.owner));
            LogRemoteFollowSimulationSample(
                Main.player[Projectile.owner],
                Main.netMode == NetmodeID.SinglePlayer
                    || (Main.netMode == NetmodeID.MultiplayerClient
                        && Main.myPlayer == Projectile.owner));
        }
    }
}
