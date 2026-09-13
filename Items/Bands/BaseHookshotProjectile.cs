using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Netcode.HookshotNetworking;
using SariaMod.Buffs;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Bands
{
    /// <summary>
    /// Base class for Hookshot and Longshot projectiles
    /// Contains all shared logic - override abstract properties for differences
    /// </summary>
    public abstract class BaseHookshotProjectile : ModProjectile
    {
        // ===== ABSTRACT PROPERTIES - Override these in derived classes =====
        protected abstract float MaxRange { get; }
        protected abstract int TimeoutFrames { get; }
        protected abstract int CombatDamage { get; }
        protected abstract int DashHitboxType { get; }
        protected abstract string BodyTexturePath { get; }
        protected abstract bool LaunchEnemyOnSuccess { get; }

        // ===== SHARED CONSTANTS =====
        protected const float ArrivalDistance = 48f;
        protected const float MinPullDistanceForSuccess = 48f;
        protected const int EnemyHoldTime = HookshotConfig.EnemyHoldTime;
        protected const int SweetspotWindowStart = HookshotConfig.SweetspotWindowStart;
        protected const int SweetspotWindowEnd = HookshotConfig.SweetspotWindowEnd;
        protected const int SweetspotCueFrame = HookshotConfig.SweetspotCueFrame;
        protected const float CombatPullSpeed = 48f;
        internal const float HookHeadForwardRadius = 6.5f;

        // ===== STATE FLAGS =====
        protected bool IsAttached
        {
            get => Projectile.ai[0] == 1f;
            set => Projectile.ai[0] = value ? 1f : 0f;
        }

        protected bool IsRetracting
        {
            get => Projectile.ai[1] == 1f;
            set => Projectile.ai[1] = value ? 1f : 0f;
        }

        protected int AttachedTimer
        {
            get => (int)Projectile.localAI[0];
            set => Projectile.localAI[0] = value;
        }

        protected bool IsCombatMode
        {
            get => Projectile.localAI[1] == 1f;
            set => Projectile.localAI[1] = value ? 1f : 0f;
        }

        // ===== COMBAT MODE STATE =====
        protected bool _isAttachedToEnemy = false;
        protected int _attachedNPCIndex = -1;
        protected Vector2 _enemyAttachOffset = Vector2.Zero;
        protected bool _isPullingThroughEnemy = false;
        protected bool _wasRightClickPressed = false;
        protected bool _earlyClickDamageMode = false;
        protected bool _dashHitboxSpawned = false;
        protected bool _hasAppliedFirstHitKnockback = false;
        protected bool _hasRestoredWingTime = false;
        protected bool _hitSweetspot = false;
        protected bool _sweetspotCuePlayed = false;
        protected int _pullTimer = 0;
        private float _combatInitialPullDistance = 0f;
        private bool _itemPickupCuePlayed = false;

        // ===== GRAPPLE MODE STATE =====
        protected bool _hasPiercedEnemyInGrappleMode = false;
        protected bool _grappleDashHitboxSpawned = false;
        protected bool _grapplePierceGrantsImmunity = false;

        // ===== GENERAL STATE =====
        protected Vector2 _playerVelocityOnFire = Vector2.Zero;
        protected Vector2 _spawnPosition = Vector2.Zero;
        protected Vector2 _playerPosOnAttach = Vector2.Zero;
        protected bool _didAttach = false;
        protected int _lastTileCollisionFrame = -1;
        protected float _initialRotation = 0f;
        protected bool _hasInitialRotation = false;
        protected float _firedLaserLength = 0f;
        protected Vector2 _firedLaserEndpoint = Vector2.Zero;
        protected bool _hasFiredLaserEndpoint;
        protected Vector2 _previousCenter = Vector2.Zero;
        protected Vector2 _firedDirection = Vector2.UnitX;
        protected Vector2 _visualLaunchOffset = Vector2.Zero;
        private bool _tileRecoveryActive;
        private Vector2 _previousMotionDiagnosticActualCenter = Vector2.Zero;
        private Vector2 _previousMotionDiagnosticVisualCenter = Vector2.Zero;
        private bool _hasMotionDiagnosticSample;
        private int _motionDiagnosticTileCollisionCount;
        private ulong _motionDiagnosticLastTileCollisionTick;
        private readonly HashSet<int> _attachedItemIndices = new HashSet<int>();

        public override string Texture => "SariaMod/Items/Bands/HookshotHook";

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 12;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = true;
            Projectile.timeLeft = 9999;
            Projectile.aiStyle = -1;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = 10;
            Projectile.extraUpdates = 2;
            Projectile.netImportant = true;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(_isAttachedToEnemy);
            writer.Write(_attachedNPCIndex);
            writer.Write(_enemyAttachOffset.X);
            writer.Write(_enemyAttachOffset.Y);
            writer.Write(_isPullingThroughEnemy);
            writer.Write(_earlyClickDamageMode);
            writer.Write(_hasAppliedFirstHitKnockback);
            writer.Write(AttachedTimer);
            writer.Write(_hitSweetspot);
            writer.Write(_sweetspotCuePlayed);
            writer.Write(IsCombatMode);
            writer.Write(_pullTimer);
            writer.Write(_firedLaserLength);
            writer.Write(_hasFiredLaserEndpoint);
            writer.Write(_firedLaserEndpoint.X);
            writer.Write(_firedLaserEndpoint.Y);
            writer.Write(_visualLaunchOffset.X);
            writer.Write(_visualLaunchOffset.Y);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _isAttachedToEnemy = reader.ReadBoolean();
            _attachedNPCIndex = reader.ReadInt32();
            _enemyAttachOffset.X = reader.ReadSingle();
            _enemyAttachOffset.Y = reader.ReadSingle();
            _isPullingThroughEnemy = reader.ReadBoolean();
            _earlyClickDamageMode = reader.ReadBoolean();
            _hasAppliedFirstHitKnockback = reader.ReadBoolean();
            AttachedTimer = reader.ReadInt32();
            _hitSweetspot = reader.ReadBoolean();
            _sweetspotCuePlayed = reader.ReadBoolean();
            IsCombatMode = reader.ReadBoolean();
            _pullTimer = reader.ReadInt32();
            _firedLaserLength = reader.ReadSingle();
            _hasFiredLaserEndpoint = reader.ReadBoolean();
            _firedLaserEndpoint.X = reader.ReadSingle();
            _firedLaserEndpoint.Y = reader.ReadSingle();
            _visualLaunchOffset.X = reader.ReadSingle();
            _visualLaunchOffset.Y = reader.ReadSingle();
        }

        public void SetFiredLaserLength(float laserLength)
        {
            _firedLaserLength = Math.Max(0f, laserLength);
            Projectile.netUpdate = true;
        }

        public void SetFiredLaserEndpoint(Vector2 endpoint, float laserLength)
        {
            if (endpoint.HasNaNs())
                return;

            _firedLaserEndpoint = endpoint;
            _firedLaserLength = Math.Max(0f, laserLength);
            _hasFiredLaserEndpoint = true;
            Projectile.netUpdate = true;
        }

        public void SetVisualLaunchOffset(Vector2 visualLaunchOffset)
        {
            _visualLaunchOffset = visualLaunchOffset;
            Projectile.netUpdate = true;
        }

        public override void OnSpawn(IEntitySource source)
        {
            Player player = Main.player[Projectile.owner];
            _playerVelocityOnFire = player.velocity;
            _spawnPosition = Projectile.Center;
            _previousCenter = Projectile.Center;
            _firedDirection = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            _visualLaunchOffset = HookshotArmLayer.GetVisualMuzzlePosition(
                player,
                _firedDirection.ToRotation(),
                HookshotArmLayer.DefaultBodyHalfLength) - player.Center;
            _tileRecoveryActive = false;
            _playerPosOnAttach = Vector2.Zero;
            _didAttach = false;
            _isAttachedToEnemy = false;
            _attachedNPCIndex = -1;
            _isPullingThroughEnemy = false;
            _wasRightClickPressed = true;
            _earlyClickDamageMode = false;
            _dashHitboxSpawned = false;
            _hasAppliedFirstHitKnockback = false;
            _hasRestoredWingTime = false;
            _hasPiercedEnemyInGrappleMode = false;
            _grappleDashHitboxSpawned = false;
            _grapplePierceGrantsImmunity = false;
            _lastTileCollisionFrame = -1;
            _hitSweetspot = false;
            _sweetspotCuePlayed = false;
            _pullTimer = 0;
            _combatInitialPullDistance = 0f;
            _itemPickupCuePlayed = false;
            _firedLaserLength = 0f;
            _firedLaserEndpoint = Vector2.Zero;
            _hasFiredLaserEndpoint = false;
            _previousMotionDiagnosticActualCenter = Projectile.Center;
            _previousMotionDiagnosticVisualCenter = Projectile.Center;
            _hasMotionDiagnosticSample = false;
            _motionDiagnosticTileCollisionCount = 0;
            _motionDiagnosticLastTileCollisionTick = 0UL;
            _attachedItemIndices.Clear();

            if (Main.myPlayer == Projectile.owner)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotStart") { Volume = 0.7f }, player.Center);
                HookshotSyncMessage.SendSound(HookshotSoundType.Start, player.Center, Projectile.owner);

                HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
                hookshotPlayer.loopSoundTimer = 0;
            }
        }

        public override void AI()
        {
            Player player = Main.player[Projectile.owner];
            _previousCenter = Projectile.Center;

            if (HookshotPlayer.IsSinglePlayerSettingsPaused)
            {
                // Settings pauses the world, but retain the last hook position
                // and prevent timeLeft from retracting or killing the projectile.
                Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
                return;
            }

            // Kill hook if player is dead or incapacitated
            if (!player.active || player.dead || player.frozen || player.stoned || player.webbed)
            {
                Projectile.Kill();
                return;
            }

            if (Main.myPlayer == Projectile.owner)
            {
                HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
                if (SoundEngine.TryGetActiveSound(hookshotPlayer.loopingSoundSlot, out var sound))
                {
                    sound.Position = Projectile.Center;
                }

                if (Projectile.Center.X > player.Center.X)
                    player.direction = 1;
                else
                    player.direction = -1;
            }

            if (IsCombatMode)
            {
                CombatModeAI(player);
                if (Projectile.active)
                    UpdateCombatItemPickup();
            }
            else
            {
                GrappleModeAI(player);
            }

            if (IsAttached || _isAttachedToEnemy)
            {
                Vector2 fromPlayer = Projectile.Center - player.Center;
                Projectile.rotation = fromPlayer.ToRotation();
            }
            else if (Projectile.velocity != Vector2.Zero)
            {
                Projectile.rotation = Projectile.velocity.ToRotation();
            }
        }

        protected virtual void GrappleModeAI(Player player)
        {
            if (Main.myPlayer != Projectile.owner)
            {
                if (IsRetracting)
                {
                    Vector2 toPlayer = player.Center - Projectile.Center;
                    float distance = toPlayer.Length();

                    if (distance < 32f)
                    {
                        Projectile.Kill();
                        return;
                    }

                    Projectile.velocity = toPlayer.SafeNormalize(Vector2.Zero) * GetRetractSpeed();
                    Projectile.tileCollide = false;
                }
                else if (IsAttached)
                {
                    Projectile.velocity = Vector2.Zero;
                    Projectile.tileCollide = false;
                }
                return;
            }

            if (IsAttached)
            {
                Projectile.tileCollide = false;
                Projectile.velocity = Vector2.Zero;

                AttachedTimer++;
                if (AttachedTimer >= TimeoutFrames)
                {
                    DisconnectWithSlingshot(player);
                    return;
                }

                Vector2 toHook = Projectile.Center - player.Center;
                float distance = toHook.Length();

                if (distance > ArrivalDistance)
                {
                    Vector2 pullDirection = toHook.SafeNormalize(Vector2.Zero);
                    float pullSpeed = Math.Max(distance * 0.2f, 12f);
                    pullSpeed = Math.Min(pullSpeed, 24f);
                    HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();
                    modPlayer.pullTargetPosition = Projectile.Center;
                    modPlayer.pullVelocity = pullDirection * pullSpeed;
                    player.velocity = modPlayer.pullVelocity;
                    player.fallStart = (int)(player.position.Y / 16f);

                    player.grappling[0] = Projectile.whoAmI;
                    player.grapCount = 1;

                    if (_grapplePierceGrantsImmunity)
                    {
                        player.immune = true;
                        player.immuneTime = 10;
                        player.immuneNoBlink = true;
                    }

                    if (Main.netMode == NetmodeID.MultiplayerClient)
                    {
                        NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, player.whoAmI);
                    }
                }
                else
                {
                    DisconnectWithSlingshot(player);
                    return;
                }

                if (Main.mouseRight)
                {
                    DisconnectWithSlingshot(player);
                    return;
                }
            }
            else if (IsRetracting)
            {
                Vector2 toPlayer = player.Center - Projectile.Center;
                float distance = toPlayer.Length();

                if (distance < 32f)
                {
                    Projectile.Kill();
                    return;
                }

                Projectile.velocity = toPlayer.SafeNormalize(Vector2.Zero) * GetRetractSpeed();
                Projectile.tileCollide = false;

                if (_grapplePierceGrantsImmunity)
                {
                    player.immune = true;
                    player.immuneTime = 10;
                    player.immuneNoBlink = true;
                }
            }
            else
            {
                // Platforms and other top-surface tiles do not reliably invoke
                // OnTileCollide from every approach direction, so retain a
                // strict hitbox-overlap latch for those tiles only.
                if (CheckForGrabbableTile(out Vector2 tileSnapPosition))
                {
                    Vector2 contactCenter = Projectile.Center;
                    Vector2 collisionVelocity = Projectile.velocity;
                    AttachToTile(player, tileSnapPosition);
                    RecordHookshotCollisionDiagnostic(
                        HookshotCollisionPath.PlatformSweep,
                        contactCenter,
                        tileSnapPosition,
                        collisionVelocity,
                        foundTileSnap: true,
                        usedCollisionContactFallback: false);
                }

                float distanceFromPlayer = Vector2.Distance(Projectile.Center, player.Center);

                if (!IsAttached && distanceFromPlayer > MaxRange)
                {
                    ClampToMaxRangeAndRetract(player);
                }
            }
        }

        protected virtual void CombatModeAI(Player player)
        {
            if (Main.myPlayer != Projectile.owner)
            {
                // Remote client - sync visuals based on state
                if (IsRetracting)
                {
                    Vector2 toPlayer = player.Center - Projectile.Center;
                    float distance = toPlayer.Length();

                    if (distance < 32f)
                    {
                        Projectile.Kill();
                        return;
                    }

                    Projectile.velocity = toPlayer.SafeNormalize(Vector2.Zero) * GetRetractSpeed();
                    Projectile.tileCollide = false;
                }
                else if (_isAttachedToEnemy && _attachedNPCIndex >= 0 && _attachedNPCIndex < Main.maxNPCs)
                {
                    NPC target = Main.npc[_attachedNPCIndex];
                    if (target.active)
                    {
                        Projectile.Center = target.Center;
                    }
                    Projectile.velocity = Vector2.Zero;
                    Projectile.tileCollide = false;

                    // Increment timer locally for visual sync (charge ring)
                    if (!_isPullingThroughEnemy)
                    {
                        AttachedTimer++;
                    }

                    // Handle pulling state for remote clients (mirage effect)
                    if (_isPullingThroughEnemy && _hitSweetspot)
                    {
                        player.armorEffectDrawShadow = true;
                        player.armorEffectDrawOutlines = true;
                    }
                }
                return;
            }

            bool rightClickNow = Main.mouseRight;
            bool rightClickJustPressed = rightClickNow && !_wasRightClickPressed;
            _wasRightClickPressed = rightClickNow;


            if (_isAttachedToEnemy)
            {
                NPC target = null;
                if (_attachedNPCIndex >= 0 && _attachedNPCIndex < Main.maxNPCs)
                {
                    target = Main.npc[_attachedNPCIndex];
                }





                bool npcDead = target == null || !target.active || target.life <= 0;

                if (npcDead)
                {
                    StartRetract(player);
                    return;
                }

                // Keep hook attached to enemy (follows them locally)
                Projectile.Center = target.Center;
                Projectile.velocity = Vector2.Zero;
                Projectile.tileCollide = false;

                AttachedTimer++;

                // Sync state frequently while attached so remote clients stay updated
                if (Main.netMode == NetmodeID.MultiplayerClient && AttachedTimer % 5 == 1)
                {
                    Projectile.netUpdate = true;
                }

                // NO FREEZING - both player and enemy move freely

                if (!_isPullingThroughEnemy)
                {
                    // Light ring is drawn in PostDraw - just add light here
                    const int transitionStart = 80;
                    float transitionProgress = 0f;

                    if (AttachedTimer >= SweetspotCueFrame)
                    {
                        transitionProgress = 1f;
                    }
                    else if (AttachedTimer > transitionStart)
                    {
                        transitionProgress = (float)(AttachedTimer - transitionStart) / (SweetspotCueFrame - transitionStart);
                    }


                    float ringRadius = MathHelper.Lerp(30f, 40f, transitionProgress);

                    // Add actual light to the world at each orb position
                    Color blueLight = new Color(0.2f, 0.5f, 1f);
                    Color redLight = new Color(1f, 0.4f, 0.2f);
                    Vector3 lightColor = Vector3.Lerp(blueLight.ToVector3(), redLight.ToVector3(), transitionProgress);
                    float lightIntensity = MathHelper.Lerp(0.4f, 0.8f, transitionProgress);

                    for (int i = 0; i < 8; i++)
                    {
                        float angle = MathHelper.TwoPi * i / 8f + (AttachedTimer * 0.05f);
                        Vector2 offset = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * ringRadius;
                        Vector2 lightPos = player.Center + offset;
                        Lighting.AddLight(lightPos, lightColor * lightIntensity);
                    }

                    // Play sweetspot timing cue sound at frame 160 with dramatic "POP" burst
                    if (AttachedTimer == SweetspotCueFrame && !_sweetspotCuePlayed)
                    {
                        _sweetspotCuePlayed = true;
                        SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshotset") { Volume = 0.8f }, player.Center);
                        HookshotSyncMessage.SendSound(HookshotSoundType.Set, player.Center, Projectile.owner);

                        // DRAMATIC POP BURST - expanding ring of red particles
                        Color burstColor = new Color(255, 100, 50);
                        for (int i = 0; i < 16; i++)
                        {
                            float angle = MathHelper.TwoPi * i / 16f;
                            Vector2 dustVel = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * 5f;
                            Dust burst = Dust.NewDustPerfect(player.Center, DustID.FireworksRGB, dustVel, 0, burstColor, 2f);
                            burst.noGravity = true;
                        }
                        // Secondary inner burst for more impact
                        for (int i = 0; i < 8; i++)
                        {
                            float angle = MathHelper.TwoPi * i / 8f + MathHelper.PiOver4;
                            Vector2 dustVel = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * 3f;
                            Dust innerBurst = Dust.NewDustPerfect(player.Center, DustID.FireworksRGB, dustVel, 0, Color.White, 1.5f);
                            innerBurst.noGravity = true;
                        }
                        // Add a bright center flash
                        Lighting.AddLight(player.Center, 1f, 0.5f, 0.2f);
                    }

                    bool inSweetspotWindow = AttachedTimer >= SweetspotWindowStart && AttachedTimer <= SweetspotWindowEnd;
                    int combatHoldTime = GetCombatHoldTime();
                    bool holdTimeExpired = AttachedTimer > combatHoldTime;
                    bool hasDashCooldown = player.HasBuff(ModContent.BuffType<DashDeBuff>());

                    if (rightClickJustPressed)
                    {
                        if (inSweetspotWindow)
                        {
                            // SWEETSPOT HIT! Double damage, invulnerability dash
                            // Works regardless of cooldown debuff
                            _hitSweetspot = true;
                            _isPullingThroughEnemy = true;
                            _playerPosOnAttach = player.Center;

                            // Set flag to allow passing through platforms during pull
                            player.GetModPlayer<HookshotPlayer>().isPullingToEnemy = true;

                            // Apply dash cooldown debuff (5 seconds)
                            player.AddBuff(ModContent.BuffType<DashDeBuff>(), HookshotConfig.DashCooldownDuration);

                            // Spawn sweetspot dash hitbox - ai[0]=1 for combat mode, ai[1]=1 for sweetspot
                            int dashDamage = CombatDamage * 2; // Double damage for sweetspot
                            Projectile.NewProjectile(
                                Projectile.GetSource_FromThis(),
                                player.Center,
                                Vector2.Zero,
                                DashHitboxType,
                                dashDamage,
                                0f,
                                Projectile.owner,
                                ai0: 1f, // Combat mode flag
                                ai1: 1f  // Sweetspot flag - triggers orange + blue dust
                            );

                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshothit") { Volume = 0.8f }, Projectile.Center);
                            HookshotSyncMessage.SendSound(HookshotSoundType.Hit, Projectile.Center, Projectile.owner);

                            Projectile.netUpdate = true;
                        }
                        else
                        {
                            // Early release - just disengage
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotStun") { Volume = 0.8f }, target.Center);
                            HookshotSyncMessage.SendSound(HookshotSoundType.Stun, target.Center, Projectile.owner);

                            StartRetract(player);
                            return;
                        }
                    }

                    if (holdTimeExpired)
                    {
                        if (hasDashCooldown)
                        {
                            // Player has dash cooldown - treat as early release (no auto-dash)
                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotStun") { Volume = 0.8f }, target.Center);
                            HookshotSyncMessage.SendSound(HookshotSoundType.Stun, target.Center, Projectile.owner);

                            StartRetract(player);
                            return;
                        }
                        else
                        {
                            // No cooldown - auto-pull with normal damage
                            _hitSweetspot = false;
                            _isPullingThroughEnemy = true;
                            _playerPosOnAttach = player.Center;

                            // Set flag to allow passing through platforms during pull
                            player.GetModPlayer<HookshotPlayer>().isPullingToEnemy = true;

                            // Apply dash cooldown debuff for auto-dash too
                            player.AddBuff(ModContent.BuffType<DashDeBuff>(), HookshotConfig.DashCooldownDuration);

                            // Spawn normal dash hitbox - ai[0]=1 for combat mode, ai[1]=0 for normal
                            Projectile.NewProjectile(
                                Projectile.GetSource_FromThis(),
                                player.Center,
                                Vector2.Zero,
                                DashHitboxType,
                                CombatDamage,
                                0f,
                                Projectile.owner,
                                ai0: 1f, // Combat mode flag
                                ai1: 0f  // Normal (not sweetspot)
                            );

                            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshothit") { Volume = 0.8f }, Projectile.Center);
                            HookshotSyncMessage.SendSound(HookshotSoundType.Hit, Projectile.Center, Projectile.owner);

                            Projectile.netUpdate = true;
                        }
                    }
                }
                else
                {
                    // Pulling through enemy - dash to target
                    _pullTimer++;

                    // Timeout check - disconnect if pull takes too long (8 seconds)
                    if (_pullTimer >= HookshotConfig.PullTimeoutFrames)
                    {
                        StartRetract(player);
                        return;
                    }

                    Vector2 toHook = Projectile.Center - player.Center;
                    float distance = toHook.Length();

                    // Invulnerability during dash for both normal and sweetspot
                    player.immune = true;
                    player.immuneTime = 10;
                    player.immuneNoBlink = true;

                    // Allow player to fall through platforms during pull
                    player.GoingDownWithGrapple = true;

                    // If player has water walking, they treat liquid surfaces as solid
                    // We need to bypass this so they can be pulled through liquids
                    if (player.waterWalk || player.waterWalk2)
                    {
                        player.ignoreWater = true;
                    }

                    // Sweetspot mirage/afterimage effect (similar to slimy saddle)
                    if (_hitSweetspot)
                    {
                        player.armorEffectDrawShadow = true;
                        player.armorEffectDrawOutlines = true;

                        // Extra trailing dust for sweetspot
                        if (Main.rand.NextBool(2))
                        {
                            Dust trail = Dust.NewDustPerfect(player.Center + Main.rand.NextVector2Circular(10f, 10f),
                                DustID.Torch, -player.velocity * 0.2f, 100, default, 1.2f);
                            trail.noGravity = true;

                            Dust trailBlue = Dust.NewDustPerfect(player.Center + Main.rand.NextVector2Circular(10f, 10f),
                                DustID.Electric, -player.velocity * 0.2f, 100, default, 0.8f);
                            trailBlue.noGravity = true;
                        }
                    }

                    if (distance > 32f)
                    {
                        Vector2 pullDirection = toHook.SafeNormalize(Vector2.Zero);

                        // Set pull target for platform pass-through handling in HookshotPlayer.PostUpdate
                        HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();
                        modPlayer.pullTargetPosition = Projectile.Center;

                        modPlayer.pullVelocity = pullDirection * CombatPullSpeed;
                        player.velocity = modPlayer.pullVelocity;
                        player.gravity = 0f;
                        player.fallStart = (int)(player.position.Y / 16f);
                        player.runAcceleration = 0f;
                        player.maxRunSpeed = 0f;

                        if (Main.netMode == NetmodeID.MultiplayerClient)
                        {
                            NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, player.whoAmI);
                        }
                    }
                    else
                    {
                        // SUCCESS! Player reached the hook - launch enemy upward
                        LaunchEnemyUpward(target, player);

                        if (_playerPosOnAttach != Vector2.Zero)
                        {
                            Vector2 throughDirection = (target.Center - _playerPosOnAttach).SafeNormalize(Vector2.UnitX * player.direction);
                            player.velocity = throughDirection * 20f;
                        }

                        if (Main.netMode == NetmodeID.MultiplayerClient)
                        {
                            HookshotSyncMessage.SendPlayerPullComplete(player.position, player.velocity, player.whoAmI, player.whoAmI);
                        }



                        StartRetract(player);
                        return;
                    }
                }
            }
            else if (IsRetracting)
            {
                Vector2 toPlayer = player.Center - Projectile.Center;
                float distance = toPlayer.Length();

                if (distance < 32f)
                {
                    Projectile.Kill();
                    return;
                }

                Projectile.velocity = toPlayer.SafeNormalize(Vector2.Zero) * GetRetractSpeed();
                Projectile.tileCollide = false;
            }
            else
            {
                int hitNPC = FindEnemyToHook();
                if (hitNPC >= 0)
                {
                    NPC target = Main.npc[hitNPC];

                    _isAttachedToEnemy = true;
                    _attachedNPCIndex = hitNPC;
                    _enemyAttachOffset = Vector2.Zero;
                    Projectile.Center = target.Center;
                    AttachedTimer = 0;
                    Projectile.velocity = Vector2.Zero;
                    _didAttach = true;
                    NotifyHookshotLatched(player);
                    _playerPosOnAttach = player.Center;
                    _combatInitialPullDistance = Vector2.Distance(Projectile.Center, player.Center);
                    _hitSweetspot = false;
                    _sweetspotCuePlayed = false;

                    Projectile.netUpdate = true;

                    if (!_hasAppliedFirstHitKnockback)
                    {
                        _hasAppliedFirstHitKnockback = true;

                        // Chip damage - only 1/10th of combat damage
                        int damage = CombatDamage / 10;

                        // Spawn HookDamager to handle initial hit damage
                        Projectile.NewProjectile(
                            Projectile.GetSource_FromThis(),
                            Projectile.Center,
                            Vector2.Zero,
                            ModContent.ProjectileType<HookDamager>(),
                            damage,
                            0f,
                            Projectile.owner,
                            ai0: hitNPC,
                            ai1: LaunchEnemyOnSuccess ? 1f : 0f
                        );

                        // NO FREEZING - enemy continues to move

                        if (!_hasRestoredWingTime)
                        {
                            _hasRestoredWingTime = true;
                            player.wingTime = player.wingTimeMax;
                            player.rocketTime = player.rocketTimeMax;
                        }

                        for (int i = 0; i < 10; i++)
                        {
                            Vector2 dustVel = Main.rand.NextVector2CircularEdge(2f, 2f);
                            Dust.NewDust(target.Center, 0, 0, DustID.Electric, dustVel.X, dustVel.Y, 100, default, 1f);
                        }

                        Projectile.netUpdate = true;
                    }

                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotStun") { Volume = 0.8f }, target.Center);
                    HookshotSyncMessage.SendSound(HookshotSoundType.Stun, target.Center, Projectile.owner);

                    Projectile.netUpdate = true;
                    return;
                }

                float distanceFromPlayer = Vector2.Distance(Projectile.Center, player.Center);
                if (distanceFromPlayer > MaxRange)
                {
                    ClampToMaxRangeAndRetract(player);
                }
            }
        }

        protected void LaunchEnemyUpward(NPC target, Player player)
        {
            if (Main.myPlayer != Projectile.owner) return;

            float horizontalDir = target.Center.X > player.Center.X ? 1f : -1f;
            Vector2 launchVelocity = new Vector2(horizontalDir * 3f, -8f);

            target.velocity = launchVelocity;

            HookshotSyncMessage.SendLaunchEnemy(target.whoAmI, launchVelocity);

            for (int i = 0; i < 10; i++)
            {
                Vector2 dustVel = Main.rand.NextVector2CircularEdge(2f, 2f);
                Dust.NewDust(target.Center, 0, 0, DustID.Electric, dustVel.X, dustVel.Y, 100, default, 1.2f);
            }
        }

        protected int FindEnemyToHook()
        {
            float checkRadius = 24f;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || npc.friendly || npc.dontTakeDamage || npc.immortal)
                    continue;

                float dist = Vector2.Distance(Projectile.Center, npc.Center);
                if (dist < checkRadius + Math.Max(npc.width, npc.height) / 2f)
                {
                    return i;
                }
            }

            return -1;
        }

        protected bool CheckForGrabbableTile()
        {
            return CheckForGrabbableTile(out _);
        }

        protected bool CheckForGrabbableTile(out Vector2 snapPosition)
        {
            Vector2 travelDirection = Projectile.velocity.SafeNormalize(Vector2.Zero);
            float movementDistance = Math.Min(Projectile.velocity.Length(), 16f);

            // Only use this early path for top-surface tiles. Sweep the current
            // movement segment so diagonal platform approaches cannot miss the
            // thin occupied portion or select a tile beyond the contact point.
            for (float distance = 0f; distance <= movementDistance; distance += 1f)
            {
                Vector2 probeCenter = Projectile.Center + travelDirection * distance;
                if (TryGetGrabbableTileSnapPosition(
                    out snapPosition,
                    16f,
                    probeCenter,
                    requireProjectileOverlap: true,
                    platformsOnly: true))
                {
                    return true;
                }
            }

            snapPosition = Projectile.Center;
            return false;
        }

        private bool TryGetGrabbableTileSnapPosition(
            out Vector2 snapPosition,
            float maxDistance,
            Vector2 referencePoint,
            bool requireProjectileOverlap,
            bool platformsOnly = false)
        {
            const int checkRadius = 1;
            int hookTileX = (int)(referencePoint.X / 16);
            int hookTileY = (int)(referencePoint.Y / 16);
            float bestDistanceSquared = maxDistance * maxDistance;
            bool foundTile = false;
            snapPosition = referencePoint;

            for (int x = hookTileX - checkRadius; x <= hookTileX + checkRadius; x++)
            {
                for (int y = hookTileY - checkRadius; y <= hookTileY + checkRadius; y++)
                {
                    if (x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
                        continue;

                    Tile tile = Main.tile[x, y];

                    if (!IsGrabbableTile(tile)
                        || (platformsOnly && !IsPlatformGrabbableTile(tile)))
                        continue;

                    if (requireProjectileOverlap
                        && !DoesProjectileOverlapTilePixels(tile, x, y, referencePoint))
                    {
                        continue;
                    }

                    if (!TryGetTilePixelCenter(
                        tile,
                        x,
                        y,
                        referencePoint,
                        out Vector2 tilePixelCenter,
                        out float distanceToPixelsSquared))
                    {
                        continue;
                    }

                    if (distanceToPixelsSquared < bestDistanceSquared)
                    {
                        bestDistanceSquared = distanceToPixelsSquared;
                        snapPosition = tilePixelCenter;
                        foundTile = true;
                    }
                }
            }

            return foundTile;
        }

        private static bool IsGrabbableTile(Tile tile)
        {
            if (!tile.HasTile || tile.IsActuated)
                return false;

            return (Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
                || TileID.Sets.Platforms[tile.TileType]
                || Main.tileSolidTop[tile.TileType];
        }

        private static bool IsPlatformGrabbableTile(Tile tile)
        {
            return tile.HasTile
                && !tile.IsActuated
                && (TileID.Sets.Platforms[tile.TileType] || Main.tileSolidTop[tile.TileType]);
        }

        private bool HasGrabbableTilePixelOverlap(Vector2 referencePoint)
        {
            const int checkRadius = 1;
            int hookTileX = (int)(referencePoint.X / 16f);
            int hookTileY = (int)(referencePoint.Y / 16f);

            for (int x = hookTileX - checkRadius; x <= hookTileX + checkRadius; x++)
            {
                for (int y = hookTileY - checkRadius; y <= hookTileY + checkRadius; y++)
                {
                    if (x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
                        continue;

                    Tile tile = Main.tile[x, y];
                    if (IsGrabbableTile(tile)
                        && DoesProjectileOverlapTilePixels(tile, x, y, referencePoint))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private bool TryGetFirstCollisionTileSnapPosition(
            Vector2 previousCenter,
            Vector2 currentCenter,
            Vector2 travelVelocity,
            out Vector2 snapPosition)
        {
            Vector2 movement = currentCenter - previousCenter;
            float movementDistance = movement.Length();
            Vector2 travelDirection = movement.SafeNormalize(travelVelocity.SafeNormalize(Vector2.Zero));
            if (travelDirection == Vector2.Zero)
            {
                snapPosition = currentCenter;
                return false;
            }

            float scanEnd = Math.Min(movementDistance, 64f);
            Vector2 halfSize = new Vector2(Projectile.width / 2f, Projectile.height / 2f);

            // Find a small coarse interval first, then refine only that interval.
            // This scans only the actual movement segment that ended in the
            // engine-reported collision. It never probes beyond contact.
            const float coarseStep = 2f;
            for (float distance = 0f; distance <= scanEnd; distance += coarseStep)
            {
                Vector2 sampleCenter = previousCenter + travelDirection * distance;
                Vector2 sampleTopLeft = sampleCenter - halfSize;

                if (!Collision.SolidCollision(
                    sampleTopLeft,
                    Projectile.width,
                    Projectile.height,
                    true))
                {
                    continue;
                }

                float refineStart = Math.Max(0f, distance - coarseStep);
                for (float refineDistance = refineStart;
                    refineDistance <= distance;
                    refineDistance += 1f)
                {
                    Vector2 refineCenter = previousCenter + travelDirection * refineDistance;
                    Vector2 refinePreviousCenter = previousCenter
                        + travelDirection * Math.Max(0f, refineDistance - 1f);

                    if (TryGetFirstOverlappingTileSnapPosition(
                        refinePreviousCenter,
                        refineCenter,
                        out snapPosition))
                    {
                        return true;
                    }
                }

                // Collision.SolidCollision can see geometry that the local
                // pixel model intentionally excludes. Do not search forward or
                // choose a neighboring tile here. The caller will preserve the
                // engine contact if no exact pixel transition was identified.
                break;
            }

            snapPosition = currentCenter;
            return false;
        }

        private bool TryGetTrailRecoverySnapPosition(
            Player player,
            Vector2 collisionContact,
            Vector2 travelDirection,
            bool resolveTileSnapForGrapple,
            out Vector2 snapPosition,
            out Vector2 impactPosition,
            out float recoveryDistance,
            out int samplesScanned)
        {
            const float maxRecoveryDistance = 64f;
            const float sampleStep = 1f;
            const float maxSnapDistance = 16f;
            const int maxRecoverySamples = 64;

            snapPosition = collisionContact;
            impactPosition = collisionContact;
            recoveryDistance = 0f;
            samplesScanned = 0;

            if (travelDirection == Vector2.Zero)
                return false;

            Vector2 normalizedDirection = travelDirection.SafeNormalize(Vector2.UnitX);
            float collisionTrailDistance = Vector2.Dot(
                collisionContact - _spawnPosition,
                normalizedDirection);
            float lastSafeDistance = 0f;

            for (float distance = sampleStep;
                distance <= maxRecoveryDistance && samplesScanned < maxRecoverySamples;
                distance += sampleStep)
            {
                Vector2 candidateCenter = collisionContact + normalizedDirection * distance;
                float candidateTrailDistance = Vector2.Dot(
                    candidateCenter - _spawnPosition,
                    normalizedDirection);

                if (candidateTrailDistance <= collisionTrailDistance
                    || candidateTrailDistance > MaxRange
                    || Vector2.Distance(player.Center, candidateCenter) > MaxRange)
                {
                    break;
                }

                samplesScanned++;
                if (!HasGrabbableTilePixelOverlap(candidateCenter))
                {
                    lastSafeDistance = distance;
                    continue;
                }

                Vector2 candidateSnapPosition = candidateCenter;
                if (resolveTileSnapForGrapple)
                {
                    if (!TryGetGrabbableTileSnapPosition(
                        out candidateSnapPosition,
                        maxSnapDistance,
                        candidateCenter,
                        requireProjectileOverlap: true))
                    {
                        continue;
                    }

                    float snapForwardDistance = Vector2.Dot(
                        candidateSnapPosition - collisionContact,
                        normalizedDirection);
                    if (snapForwardDistance <= 0f)
                        continue;
                }

                // The first one-pixel sample that overlaps a tile is still
                // slightly past the actual collision boundary. Refine back
                // toward the last clear sample so the combat hook, chain,
                // dust, and impact sound all terminate at the same point.
                float hitStart = lastSafeDistance;
                float hitEnd = distance;
                for (int refinement = 0; refinement < 4; refinement++)
                {
                    float midpoint = (hitStart + hitEnd) * 0.5f;
                    Vector2 midpointCenter = collisionContact + normalizedDirection * midpoint;
                    if (HasGrabbableTilePixelOverlap(midpointCenter))
                    {
                        hitEnd = midpoint;
                    }
                    else
                    {
                        hitStart = midpoint;
                    }
                }

                snapPosition = resolveTileSnapForGrapple
                    ? candidateSnapPosition
                    : collisionContact + normalizedDirection * hitEnd;
                impactPosition = collisionContact + normalizedDirection * hitEnd;
                recoveryDistance = hitEnd;
                return true;
            }

            return false;
        }

        private bool TryGetFirstOverlappingTileSnapPosition(
            Vector2 previousCenter,
            Vector2 currentCenter,
            out Vector2 snapPosition)
        {
            const int checkRadius = 1;
            int centerTileX = (int)(currentCenter.X / 16f);
            int centerTileY = (int)(currentCenter.Y / 16f);
            float bestDistanceSquared = float.MaxValue;
            bool foundTile = false;
            snapPosition = currentCenter;

            for (int x = centerTileX - checkRadius; x <= centerTileX + checkRadius; x++)
            {
                for (int y = centerTileY - checkRadius; y <= centerTileY + checkRadius; y++)
                {
                    if (x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
                        continue;

                    Tile tile = Main.tile[x, y];
                    if (!IsGrabbableTile(tile)
                        || !DoesProjectileOverlapTilePixels(tile, x, y, currentCenter)
                        || DoesProjectileOverlapTilePixels(tile, x, y, previousCenter))
                    {
                        continue;
                    }

                    if (!TryGetTilePixelCenter(
                        tile,
                        x,
                        y,
                        currentCenter,
                        out Vector2 tilePixelCenter,
                        out float distanceToPixelsSquared))
                    {
                        continue;
                    }

                    if (distanceToPixelsSquared < bestDistanceSquared)
                    {
                        bestDistanceSquared = distanceToPixelsSquared;
                        snapPosition = tilePixelCenter;
                        foundTile = true;
                    }
                }
            }

            return foundTile;
        }

        private bool TryGetTilePixelCenter(
            Tile tile,
            int tileX,
            int tileY,
            Vector2 referencePoint,
            out Vector2 tilePixelCenter,
            out float distanceToPixelsSquared)
        {
            Vector2 pixelSum = Vector2.Zero;
            distanceToPixelsSquared = float.MaxValue;
            int pixelCount = 0;

            for (int localY = 0; localY < 16; localY++)
            {
                for (int localX = 0; localX < 16; localX++)
                {
                    if (!IsTilePixelOccupied(tile, localX, localY))
                        continue;

                    Vector2 pixelCenter = new Vector2(
                        tileX * 16 + localX + 0.5f,
                        tileY * 16 + localY + 0.5f);
                    pixelSum += pixelCenter;
                    pixelCount++;

                    float distanceSquared = Vector2.DistanceSquared(referencePoint, pixelCenter);
                    if (distanceSquared < distanceToPixelsSquared)
                        distanceToPixelsSquared = distanceSquared;
                }
            }

            if (pixelCount == 0)
            {
                tilePixelCenter = Vector2.Zero;
                return false;
            }

            tilePixelCenter = pixelSum / pixelCount;
            return true;
        }

        private bool DoesProjectileOverlapTilePixels(Tile tile, int tileX, int tileY, Vector2 hookCenter)
        {
            float hookLeft = hookCenter.X - Projectile.width / 2f;
            float hookRight = hookCenter.X + Projectile.width / 2f;
            float hookTop = hookCenter.Y - Projectile.height / 2f;
            float hookBottom = hookCenter.Y + Projectile.height / 2f;

            for (int localY = 0; localY < 16; localY++)
            {
                for (int localX = 0; localX < 16; localX++)
                {
                    if (!IsTilePixelOccupied(tile, localX, localY))
                        continue;

                    float pixelLeft = tileX * 16 + localX;
                    float pixelRight = pixelLeft + 1f;
                    float pixelTop = tileY * 16 + localY;
                    float pixelBottom = pixelTop + 1f;

                    if (hookLeft < pixelRight && hookRight > pixelLeft
                        && hookTop < pixelBottom && hookBottom > pixelTop)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsTilePixelOccupied(Tile tile, int localX, int localY)
        {
            if (TileID.Sets.Platforms[tile.TileType])
            {
                int left;
                int right;

                switch (tile.Slope)
                {
                    case SlopeType.SlopeDownRight:
                        left = Math.Max(0, 15 - localY);
                        right = Math.Min(15, 22 - localY);
                        break;
                    case SlopeType.SlopeDownLeft:
                        left = Math.Max(0, localY - 7);
                        right = Math.Min(15, localY);
                        break;
                    case SlopeType.SlopeUpRight:
                        left = Math.Max(0, localY);
                        right = Math.Min(15, localY + 7);
                        break;
                    case SlopeType.SlopeUpLeft:
                        left = Math.Max(0, 8 - localY);
                        right = Math.Min(15, 15 - localY);
                        break;
                    default:
                        return localY < 8;
                }

                return localX >= left && localX <= right;
            }

            if (tile.IsHalfBlock && tile.Slope == SlopeType.Solid)
                return localY >= 8;

            switch (tile.Slope)
            {
                case SlopeType.SlopeDownRight:
                    return localY >= 15 - localX;
                case SlopeType.SlopeDownLeft:
                    return localY >= localX;
                case SlopeType.SlopeUpRight:
                    return localY <= localX;
                case SlopeType.SlopeUpLeft:
                    return localY <= 15 - localX;
                default:
                    return true;
            }
        }

        private void UpdateCombatItemPickup()
        {
            float pickupRadius = HookshotConfig.CombatItemPickupRadius;

            for (int i = 0; i < Main.maxItems; i++)
            {
                Item item = Main.item[i];
                if (!item.active || item.stack <= 0)
                {
                    _attachedItemIndices.Remove(i);
                    continue;
                }

                bool isAttached = _attachedItemIndices.Contains(i);
                if (!isAttached)
                {
                    Vector2 itemOffset = item.Center - Projectile.Center;
                    float itemRadius = Math.Max(item.width, item.height) * 0.5f;
                    float touchRadius = pickupRadius + itemRadius;
                    if (itemOffset.LengthSquared() > touchRadius * touchRadius)
                        continue;

                    _attachedItemIndices.Add(i);

                    if (!_itemPickupCuePlayed)
                    {
                        _itemPickupCuePlayed = true;
                        if (Main.myPlayer == Projectile.owner)
                        {
                            SoundEngine.PlaySound(
                                new SoundStyle("SariaMod/Sounds/HookshotStun") { Volume = 0.8f },
                                Projectile.Center);
                            HookshotSyncMessage.SendSound(
                                HookshotSoundType.Stun,
                                Projectile.Center,
                                Projectile.owner);
                        }
                    }
                }

                Vector2 targetPosition = Projectile.Center
                    - new Vector2(item.width, item.height) * 0.5f;
                bool positionChanged = Vector2.DistanceSquared(item.position, targetPosition) > 0.25f;
                item.position = targetPosition;
                item.velocity = Vector2.Zero;

                if (positionChanged && Main.netMode == NetmodeID.Server)
                {
                    NetMessage.SendData(
                        MessageID.SyncItem,
                        -1,
                        -1,
                        null,
                        i,
                        1f);
                }
            }
        }

        private int GetCombatHoldTime()
        {
            float compensationDistance = HookshotConfig.LongRangeCompensationDistance;
            if (_combatInitialPullDistance <= compensationDistance)
                return EnemyHoldTime;

            float compensationMultiplier = _combatInitialPullDistance / compensationDistance;
            return Math.Max(
                EnemyHoldTime,
                (int)Math.Ceiling(EnemyHoldTime * compensationMultiplier));
        }

        private float GetRetractSpeed()
        {
            float compensationDistance = HookshotConfig.LongRangeCompensationDistance;
            if (MaxRange <= compensationDistance)
                return 32f;

            float compensationMultiplier = MaxRange / compensationDistance;
            return 32f * compensationMultiplier;
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            if (!IsCombatMode && !IsAttached && !IsRetracting)
            {
                _hasPiercedEnemyInGrappleMode = true;
                Projectile.netUpdate = true;
            }
        }

        public override bool? CanHitNPC(NPC target)
        {
            if (IsCombatMode && _isAttachedToEnemy)
            {
                if (target.whoAmI == _attachedNPCIndex)
                {
                    return false;
                }
            }

            if (_isAttachedToEnemy)
            {
                return false;
            }

            return null;
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            _motionDiagnosticTileCollisionCount++;
            _motionDiagnosticLastTileCollisionTick = Main.GameUpdateCount;

            if (_tileRecoveryActive)
                return false;

            if (_lastTileCollisionFrame == Main.GameUpdateCount)
            {
                Projectile.velocity = Vector2.Zero;
                return false;
            }
            _lastTileCollisionFrame = (int)Main.GameUpdateCount;

            if (Main.myPlayer != Projectile.owner)
            {
                if (!IsAttached && !IsRetracting && !_isAttachedToEnemy)
                {
                    Projectile.velocity = Vector2.Zero;
                }
                return false;
            }

            if (!IsAttached && !IsRetracting && !_isAttachedToEnemy)
            {
                Player player = Main.player[Projectile.owner];

                Projectile.velocity = Vector2.Zero;

                if (IsCombatMode)
                {
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotClang") { Volume = 0.8f }, Projectile.Center);
                    HookshotSyncMessage.SendSound(HookshotSoundType.Clang, Projectile.Center, Projectile.owner);

                    for (int i = 0; i < 8; i++)
                    {
                        Vector2 dustVel = Main.rand.NextVector2CircularEdge(2f, 2f);
                        Dust.NewDust(Projectile.Center, 0, 0, DustID.Electric, dustVel.X, dustVel.Y, 100, default, 1f);
                    }

                    HookshotSyncMessage.SendTileImpact(Projectile.Center, Projectile.Center, Projectile.owner);
                    StartRetract(player);
                }
                else
                {
                    Projectile.velocity = Vector2.Zero;
                    Vector2 collisionContact = Projectile.Center;
                    bool foundTileSnap = TryGetFirstCollisionTileSnapPosition(
                        _previousCenter,
                        collisionContact,
                        oldVelocity,
                        out Vector2 tileSnapPosition);

                    bool usedCollisionContactFallback = false;
                    bool trailRecoveryAttempted = false;
                    bool trailRecoverySucceeded = false;
                    float trailRecoveryDistance = 0f;
                    int trailRecoverySamples = 0;
                    if (!foundTileSnap)
                    {
                        trailRecoveryAttempted = true;
                        _tileRecoveryActive = true;
                        Projectile.tileCollide = false;

                        Vector2 recoveryDirection = _firedDirection;
                        if (recoveryDirection == Vector2.Zero)
                            recoveryDirection = oldVelocity.SafeNormalize(Vector2.UnitX);

                        try
                        {
                            trailRecoverySucceeded = TryGetTrailRecoverySnapPosition(
                                player,
                                collisionContact,
                                recoveryDirection,
                                resolveTileSnapForGrapple: true,
                                out tileSnapPosition,
                                out _,
                                out trailRecoveryDistance,
                                out trailRecoverySamples);
                        }
                        finally
                        {
                            _tileRecoveryActive = false;
                        }

                        if (!trailRecoverySucceeded)
                        {
                            // Keep the engine contact as the terminal fallback.
                            // Recovery never retracts the hook just because the
                            // pixel resolver could not identify a later tile.
                            tileSnapPosition = Projectile.Center;
                            usedCollisionContactFallback = true;
                        }
                    }

                    bool hasSnapPosition = foundTileSnap || trailRecoverySucceeded;
                    AttachToTile(player, tileSnapPosition, hasSnapPosition);
                    RecordHookshotCollisionDiagnostic(
                        trailRecoverySucceeded
                            ? HookshotCollisionPath.TrailRecovery
                            : HookshotCollisionPath.TileCollision,
                        collisionContact,
                        Projectile.Center,
                        oldVelocity,
                        foundTileSnap,
                        usedCollisionContactFallback,
                        trailRecoveryAttempted,
                        trailRecoverySucceeded,
                        trailRecoveryDistance,
                        trailRecoverySamples);
                }
            }

            return false;
        }

        private void RecordHookshotCollisionDiagnostic(
            HookshotCollisionPath path,
            Vector2 contactCenter,
            Vector2 snapCenter,
            Vector2 oldVelocity,
            bool foundTileSnap,
            bool usedCollisionContactFallback,
            bool trailRecoveryAttempted = false,
            bool trailRecoverySucceeded = false,
            float trailRecoveryDistance = 0f,
            int trailRecoverySamples = 0,
            bool countAttachment = true)
        {
            if (countAttachment)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotCollisionAttachments);

            if (trailRecoveryAttempted)
            {
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotTrailRecoveryAttempts);
                PerformanceProfiler.IncrementCounter(
                    trailRecoverySucceeded
                        ? PerformanceCounter.HookshotTrailRecoverySuccesses
                        : PerformanceCounter.HookshotTrailRecoveryFailures);
                PerformanceProfiler.IncrementCounter(
                    PerformanceCounter.HookshotTrailRecoverySamples,
                    trailRecoverySamples);
            }

            int resolverCode;
            if (path == HookshotCollisionPath.PlatformSweep)
            {
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotPlatformLatches);
                resolverCode = 1;
            }
            else if (path == HookshotCollisionPath.TrailRecovery)
            {
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotCollisionAttempts);
                resolverCode = 4;
            }
            else
            {
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotCollisionAttempts);
                if (foundTileSnap)
                {
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotCollisionPixelSnaps);
                    resolverCode = 2;
                }
                else if (usedCollisionContactFallback)
                {
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotCollisionContactFallbacks);
                    resolverCode = trailRecoveryAttempted ? 5 : 3;
                }
                else
                {
                    resolverCode = 0;
                }
            }

            PerformanceProfiler.SetCounter(
                PerformanceCounter.HookshotLastCollisionResolver,
                resolverCode);

            HookshotCollisionDiagnostics.Record(
                path,
                Main.GameUpdateCount,
                Projectile.whoAmI,
                contactCenter,
                snapCenter,
                oldVelocity,
                foundTileSnap,
                usedCollisionContactFallback,
                IsAttached,
                IsRetracting,
                trailRecoveryAttempted,
                trailRecoverySucceeded,
                trailRecoveryDistance,
                trailRecoverySamples);

            if (HookshotConfig.EnableTileSnapDiagnostics)
            {
                SariaDebug.LogSilent(
                    "HookshotSnap",
                    $"path={path} tick={Main.GameUpdateCount} projectile={Projectile.whoAmI} previous={_previousCenter} contact={contactCenter} snap={snapCenter} found={foundTileSnap} fallbackContact={usedCollisionContactFallback} recoveryAttempted={trailRecoveryAttempted} recoverySucceeded={trailRecoverySucceeded} recoveryDistance={trailRecoveryDistance:0.0} recoverySamples={trailRecoverySamples} attached={IsAttached} retracting={IsRetracting} oldVelocity={oldVelocity}");
            }
        }

        private void AttachToTile(Player player, Vector2 tileSnapPosition, bool hasSnapPosition = true)
        {
            _tileRecoveryActive = false;

            if (hasSnapPosition)
                Projectile.Center = tileSnapPosition;

            Projectile.velocity = Vector2.Zero;
            Projectile.tileCollide = false;
            IsAttached = true;
            _didAttach = true;
            NotifyHookshotLatched(player);
            _playerPosOnAttach = player.Center;
            AttachedTimer = 0;

            if (_hasPiercedEnemyInGrappleMode && !_grappleDashHitboxSpawned)
            {
                _grappleDashHitboxSpawned = true;
                _grapplePierceGrantsImmunity = !player.HasBuff(ModContent.BuffType<DashDeBuff2>());

                if (_grapplePierceGrantsImmunity)
                {
                    player.AddBuff(
                        ModContent.BuffType<DashDeBuff2>(),
                        HookshotConfig.GrapplePierceImmunityCooldownDuration);
                }

                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshothit") { Volume = 0.8f }, Projectile.Center);
                HookshotSyncMessage.SendSound(HookshotSoundType.Hit, Projectile.Center, Projectile.owner);

                Projectile.NewProjectile(
                    Projectile.GetSource_FromThis(),
                    player.Center,
                    Vector2.Zero,
                    DashHitboxType,
                    CombatDamage,
                    0f,
                    Projectile.owner,
                    ai0: 0f,
                    ai1: _grapplePierceGrantsImmunity ? 0f : 1f
                );
            }
            else
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshothit") {
                    Volume = 0.8f }, Projectile.Center);
                HookshotSyncMessage.SendSound(HookshotSoundType.Hit, Projectile.Center, Projectile.owner);
            }

            Projectile.netUpdate = true;
        }

        protected void StartRetract(Player player)
        {
            _tileRecoveryActive = false;

            bool wasHookshotLatched = _didAttach || IsAttached || _isAttachedToEnemy;
            if (!IsRetracting)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotRetracts);

            // Reset sweetspot state
            _hitSweetspot = false;
            _sweetspotCuePlayed = false;

            IsRetracting = true;
            IsAttached = false;
            _isAttachedToEnemy = false;
            _isPullingThroughEnemy = false;
            _hasAppliedFirstHitKnockback = false;

            // Clear platform pass-through flags
            HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();
            modPlayer.isPullingToEnemy = false;
            modPlayer.pullTargetPosition = Vector2.Zero;
            modPlayer.pullVelocity = Vector2.Zero;

            if (wasHookshotLatched)
                modPlayer.NotifyHookshotLatchReleased();

            Projectile.netUpdate = true;

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, Projectile.whoAmI);
            }

            player.grapCount = 0;

            if (Main.myPlayer == Projectile.owner && !IsCombatMode)
            {
                bool shouldClang = false;
                float distanceFromSpawn = Vector2.Distance(Projectile.Center, _spawnPosition);

                if (!_didAttach)
                {
                    if (distanceFromSpawn < 160f)
                    {
                        shouldClang = true;
                    }
                }
                else if (_playerPosOnAttach != Vector2.Zero)
                {
                    float pullDistance = Vector2.Distance(player.Center, _playerPosOnAttach);
                    if (pullDistance < MinPullDistanceForSuccess && distanceFromSpawn < 160f)
                    {
                        shouldClang = true;
                    }
                }

                if (shouldClang)
                {
                    SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotClang") { Volume = 0.8f }, Projectile.Center);
                    HookshotSyncMessage.SendSound(HookshotSoundType.Clang, Projectile.Center, Projectile.owner);

                    for (int i = 0; i < 8; i++)
                    {
                        Vector2 dustVel = Main.rand.NextVector2CircularEdge(2f, 2f);
                        Dust.NewDust(Projectile.Center, 0, 0, DustID.Electric, dustVel.X, dustVel.Y, 100, default, 1f);
                    }

                    HookshotSyncMessage.SendTileImpact(Projectile.Center, Projectile.Center, Projectile.owner);
                }
            }
        }

        private void ClampToMaxRangeAndRetract(Player player)
        {
            Vector2 fromPlayer = Projectile.Center - player.Center;
            Vector2 direction = fromPlayer.SafeNormalize(
                Projectile.velocity.SafeNormalize(Vector2.UnitX));
            Projectile.Center = player.Center + direction * MaxRange;
            Projectile.velocity = Vector2.Zero;
            StartRetract(player);
        }

        private void NotifyHookshotLatched(Player player)
        {
            player.GetModPlayer<HookshotPlayer>().NotifyHookshotLatched();
        }

        internal Vector2 GetVisualHookCenter(Player player)
        {
            return GetVisualHookCenter(player, out _);
        }

        internal Vector2 GetVisualHookCenter(Player player, out bool visualClampedToLaserEndpoint)
        {
            visualClampedToLaserEndpoint = false;
            Vector2 visualHookCenter = Projectile.Center;
            bool isInFlight = !IsAttached && !IsRetracting && !_isAttachedToEnemy;

            if (isInFlight)
            {
                visualHookCenter += _visualLaunchOffset;

                // Only clamp the rendered hook to the laser tip when that tip
                // represents the configured maximum range. Short endpoints
                // are collision results, so the projectile must be allowed to
                // resolve those normally instead of treating every laser hit
                // as a maximum-range visual boundary.
                if (_hasFiredLaserEndpoint && IsFiredLaserAtMaximumRange(player))
                {
                    Vector2 visualLaunchPosition = player.Center + _visualLaunchOffset;
                    Vector2 endpointDirection = (_firedLaserEndpoint - visualLaunchPosition)
                        .SafeNormalize(_firedDirection);
                    float endpointDistance = Vector2.Dot(
                        _firedLaserEndpoint - visualLaunchPosition,
                        endpointDirection);
                    float hookDistance = Vector2.Dot(
                        visualHookCenter - visualLaunchPosition,
                        endpointDirection);

                    // Compare the hook and the stored endpoint from the same
                    // visual muzzle and along the exact fired direction. This
                    // prevents a perpendicular muzzle offset or a shallow
                    // angle from letting the rendered hook pass the beam end.
                    if (endpointDistance > 0f && hookDistance >= endpointDistance)
                    {
                        visualClampedToLaserEndpoint = true;
                        return _firedLaserEndpoint - endpointDirection * HookHeadForwardRadius;
                    }
                }
            }

            return visualHookCenter;
        }

        private bool IsFiredLaserAtMaximumRange(Player player)
        {
            Vector2 visualLaunchPosition = player.Center + _visualLaunchOffset;
            Vector2 direction = _firedDirection.SafeNormalize(Vector2.UnitX);
            Vector2 physicalMaximumEndpoint = player.Center + direction * MaxRange;
            float maximumLaserDistance = Vector2.Dot(
                physicalMaximumEndpoint - visualLaunchPosition,
                direction);

            return maximumLaserDistance > 0f
                && _firedLaserLength >= maximumLaserDistance - 2f;
        }

        protected void DisconnectWithSlingshot(Player player)
        {
            HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();

            modPlayer.fallDamageProtectionTimer = 60;

            if (modPlayer.slingshotCooldown <= 0)
            {
                Vector2 slingshot = player.velocity * 0.5f;
                modPlayer.slingshotVelocity = slingshot;
                modPlayer.shouldApplySlingshot = true;
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                modPlayer.needsPostPullSync = true;
                modPlayer.postPullSyncTimer = 0;
                HookshotSyncMessage.SendPlayerPullComplete(player.position, player.velocity, player.whoAmI, player.whoAmI);
            }

            StartRetract(player);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Player player = Main.player[Projectile.owner];
            Vector2 hookCenter = GetVisualHookCenter(player, out bool visualClampedToLaserEndpoint);

            if (IsCombatMode && Main.myPlayer == Projectile.owner)
            {
                float actualStepDistance = _hasMotionDiagnosticSample
                    ? Vector2.Distance(Projectile.Center, _previousMotionDiagnosticActualCenter)
                    : 0f;
                float visualStepDistance = _hasMotionDiagnosticSample
                    ? Vector2.Distance(hookCenter, _previousMotionDiagnosticVisualCenter)
                    : 0f;

                HookshotCollisionDiagnostics.RecordMotion(
                    Main.GameUpdateCount,
                    Projectile.whoAmI,
                    Projectile.Center,
                    hookCenter,
                    Projectile.velocity,
                    actualStepDistance,
                    visualStepDistance,
                    _hasMotionDiagnosticSample,
                    visualClampedToLaserEndpoint,
                    IsAttached || _isAttachedToEnemy,
                    IsRetracting,
                    Projectile.tileCollide,
                    _motionDiagnosticTileCollisionCount,
                    _motionDiagnosticLastTileCollisionTick,
                    Main.mouseRight,
                    Main.mouseX,
                    Main.mouseY);

                _previousMotionDiagnosticActualCenter = Projectile.Center;
                _previousMotionDiagnosticVisualCenter = hookCenter;
                _hasMotionDiagnosticSample = true;
            }

            DrawHookHead(lightColor, hookCenter);

            return false;
        }

        protected void DrawChain(Vector2 start, Vector2 end)
        {
            Texture2D chainTexture = ModContent.Request<Texture2D>("SariaMod/Items/Bands/HookShotChain").Value;
            if (chainTexture == null) return;

            Vector2 direction = end - start;
            float distance = direction.Length();

            if (distance < 1f) return;

            direction.Normalize();
            float rotation = direction.ToRotation();

            float scale = 1f;
            float chainWidth = chainTexture.Width * scale;
            if (chainWidth < 1f) chainWidth = 1f;

            int numChains = (int)Math.Ceiling(distance / chainWidth);

            for (int i = 0; i < numChains; i++)
            {
                float segmentStart = i * chainWidth;
                float segmentLength = Math.Min(chainWidth, distance - segmentStart);
                if (segmentLength <= 0f)
                    break;

                int sourceWidth = Math.Min(
                    (int)Math.Floor(segmentLength / scale),
                    chainTexture.Width);
                if (sourceWidth <= 0)
                    continue;

                Rectangle sourceRectangle = new Rectangle(0, 0, sourceWidth, chainTexture.Height);
                Vector2 chainPos = start + direction * (segmentStart + segmentLength / 2f);

                Vector2 screenPos = chainPos - Main.screenPosition;
                if (screenPos.X > -100 && screenPos.X < Main.screenWidth + 100 &&
                    screenPos.Y > -100 && screenPos.Y < Main.screenHeight + 100)
                {
                    Color chainColor = Lighting.GetColor((int)(chainPos.X / 16), (int)(chainPos.Y / 16));

                    Main.EntitySpriteDraw(
                        chainTexture,
                        screenPos,
                        sourceRectangle,
                        chainColor,
                        rotation,
                        new Vector2(sourceWidth / 2f, chainTexture.Height / 2f),
                        scale,
                        SpriteEffects.None,
                        0
                    );
                }
            }
        }

        protected void DrawHookHead(Color lightColor, Vector2 hookCenter)
        {
            Texture2D headTexture = ModContent.Request<Texture2D>("SariaMod/Items/Bands/HookshotHook").Value;
            if (headTexture == null) return;

            Vector2 origin = new Vector2(headTexture.Width / 2f, headTexture.Height / 2f);
            float scale = 1f;

            float drawRotation = Projectile.rotation;
            if (IsRetracting)
            {
                if (_hasInitialRotation)
                {
                    drawRotation = _initialRotation;
                }
            }
            else if (!_hasInitialRotation && Projectile.velocity != Vector2.Zero)
            {
                _initialRotation = Projectile.rotation;
                _hasInitialRotation = true;
            }

            Main.EntitySpriteDraw(
                headTexture,
                hookCenter - Main.screenPosition,
                null,
                lightColor,
                drawRotation,
                origin,
                scale,
                SpriteEffects.None,
                0
            );
        }

        public override void PostDraw(Color lightColor)
        {
            // Only draw the charge ring when attached to enemy in combat mode and not pulling yet
            if (!IsCombatMode || !_isAttachedToEnemy || _isPullingThroughEnemy)
                return;

            Player player = Main.player[Projectile.owner];

            // Calculate transition progress
            const int transitionStart = 80;
            float transitionProgress = 0f;

            if (AttachedTimer >= SweetspotCueFrame)
            {
                transitionProgress = 1f;
            }
            else if (AttachedTimer > transitionStart)
            {
                transitionProgress = (float)(AttachedTimer - transitionStart) / (SweetspotCueFrame - transitionStart);
            }

            // Interpolate values
            float orbScale = MathHelper.Lerp(0.15f, 0.3f, transitionProgress);
            float ringRadius = MathHelper.Lerp(30f, 40f, transitionProgress);

            // Color interpolation: Blue -> Red
            Color blueColor = new Color(50, 150, 255);
            Color redColor = new Color(255, 100, 50);
            Color currentColor = Color.Lerp(blueColor, redColor, transitionProgress);

            // Use the circular glow texture (Extra[91] is a soft circular glow)
            Texture2D glowTexture = TextureAssets.Extra[91].Value;
            Vector2 glowOrigin = glowTexture.Size() / 2f;

            // Draw 8 light orbs in a ring around player
            for (int i = 0; i < 8; i++)
            {
                float angle = MathHelper.TwoPi * i / 8f + (AttachedTimer * 0.05f);
                Vector2 offset = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * ringRadius;
                Vector2 orbPos = player.Center + offset - Main.screenPosition;

                // Draw outer glow (larger, more transparent)
                Color glowColor = currentColor * 0.5f;
                Main.spriteBatch.Draw(
                    glowTexture,
                    orbPos,
                    null,
                    glowColor,
                    0f,
                    glowOrigin,
                    orbScale * 1.5f,
                    SpriteEffects.None,
                    0f
                );

                // Draw inner core (smaller, brighter)
                Color coreColor = Color.Lerp(currentColor, Color.White, 0.6f);
                Main.spriteBatch.Draw(
                    glowTexture,
                    orbPos,
                    null,
                    coreColor,
                    0f,
                    glowOrigin,
                    orbScale * 0.6f,
                    SpriteEffects.None,
                    0f
                );
            }

            // DEBUG: Draw red rectangle during sweetspot window
            if (HookshotConfig.ShowSweetspotDebugRectangle)
            {
                bool inSweetspotWindow = AttachedTimer >= SweetspotWindowStart && AttachedTimer <= SweetspotWindowEnd;
                if (inSweetspotWindow)
                {
                    Texture2D pixelTexture = TextureAssets.MagicPixel.Value;
                    Vector2 rectPos = player.Center - Main.screenPosition;

                    // Draw a pulsing red rectangle around the player
                    float pulse = (float)Math.Sin(AttachedTimer * 0.3f) * 0.3f + 0.7f; // Pulse between 0.4 and 1.0
                    Color rectColor = new Color(255, 50, 50) * pulse * 0.6f;

                    int rectWidth = 80;
                    int rectHeight = 100;

                    // Draw rectangle outline (4 sides)
                    int thickness = 4;

                    // Top
                    Main.spriteBatch.Draw(pixelTexture, new Rectangle((int)(rectPos.X - rectWidth/2), (int)(rectPos.Y - rectHeight/2), rectWidth, thickness), rectColor);
                    // Bottom
                    Main.spriteBatch.Draw(pixelTexture, new Rectangle((int)(rectPos.X - rectWidth/2), (int)(rectPos.Y + rectHeight/2 - thickness), rectWidth, thickness), rectColor);
                    // Left
                    Main.spriteBatch.Draw(pixelTexture, new Rectangle((int)(rectPos.X - rectWidth/2), (int)(rectPos.Y - rectHeight/2), thickness, rectHeight), rectColor);
                    // Right
                    Main.spriteBatch.Draw(pixelTexture, new Rectangle((int)(rectPos.X + rectWidth/2 - thickness), (int)(rectPos.Y - rectHeight/2), thickness, rectHeight), rectColor);
                }
            }
        }

        public override void Kill(int timeLeft)
        {
            if (Main.myPlayer == Projectile.owner && IsCombatMode)
            {
                HookshotCollisionDiagnostics.EndRightClickCapture(
                    Projectile.whoAmI,
                    "projectile_killed",
                    Main.mouseRight,
                    Main.mouseX,
                    Main.mouseY);
            }

            _tileRecoveryActive = false;
            _attachedItemIndices.Clear();

            Player player = Main.player[Projectile.owner];
            player.grapCount = 0;

            // Clear platform pass-through flags
            HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();
            modPlayer.isPullingToEnemy = false;
            modPlayer.pullTargetPosition = Vector2.Zero;
            modPlayer.pullVelocity = Vector2.Zero;

            modPlayer.NotifyHookshotLatchReleased();

            if (Main.myPlayer == Projectile.owner)
            {
                HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
                if (SoundEngine.TryGetActiveSound(hookshotPlayer.loopingSoundSlot, out var sound))
                {
                    sound.Stop();
                    hookshotPlayer.loopingSoundSlot = SlotId.Invalid;
                }

                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshotset") { Volume = 0.7f }, player.Center);
                HookshotSyncMessage.SendSound(HookshotSoundType.Set, player.Center, Projectile.owner);
            }
        }
    }
}
