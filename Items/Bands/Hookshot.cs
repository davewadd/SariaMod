using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Content;
using ReLogic.Utilities;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SariaMod.Netcode.HookshotNetworking;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Bands
{
    /// <summary>
    /// HOOKSHOT - Precision Grappling Hook
    /// 60-block range, 50 combat damage
    /// </summary>
    public class HookShot : BaseHookshotItem
    {
        protected override string DisplayNameText => "Hookshot";
        protected override string TooltipText => 
            "[c/87CEEB:=== GRAPPLE MODE (Left Click) ===]\n" +
            "Fire hook at tiles to pull yourself toward them\n" +
            "Right click to disconnect early with momentum boost\n" +
            "[c/FFD700:Pierce enemies while grappling for a ramming dash!]\n" +
            "Grants brief invulnerability during the dash\n" +
            "\n" +
            "[c/FF6B6B:=== COMBAT MODE (Right Click) ===]\n" +
            "Hook an enemy to tether them for up to 3.3 seconds\n" +
            "[c/FFD700:Press Right Click when orbs turn red for the Sweet Spot!]\n" +
            "[c/90EE90:Sweetspot Hit: Double damage dash!]\n" +
            "Normal dash triggers automatically after waiting\n" +
            "Try to use other weapons while you wait!\n" +
            "Press right click early to retract the hook instead\n" +
            "[c/FF69B4:5 second cooldown between combat dashes]\n" +
            "\n" +
            "[c/AAAAAA:60 block range | Restores flight time on enemy hook]";
        protected override int ProjectileType => ModContent.ProjectileType<HookshotProjectile>();
        protected override float MaxRange => HookshotConfig.HookshotRange;
        protected override int BaseDamage => 50; // Item damage (HookDamager does 25 = this/2)
        protected override int SellPriceGold => 1;
        protected override int Rarity => ItemRarityID.Green;


        public override void AddRecipes()
        {
        }

    }

    /// <summary>
    /// Global item to prevent prefixes on hookshot
    /// </summary>
    public class HookshotGlobalItem : GlobalItem
    {
        public override bool? PrefixChance(Item item, int pre, UnifiedRandom rand)
        {
            if (item.ModItem is BaseHookshotItem)
                return false;
            return base.PrefixChance(item, pre, rand);
        }
    }

    /// <summary>
    /// Player data for Hookshot functionality
    /// </summary>
    public class HookshotPlayer : ModPlayer
    {
        public bool isHoldingHookshot = false;
        public bool wasHoldingHookshot = false;
        public bool hasHookshotEquipped = false;
        public bool hasLongshotEquipped = false;
        private int equippedHookshotItemType = -1;
        private int equippedHookshotProjectileType = -1;
        public Vector2 slingshotVelocity = Vector2.Zero;
        public bool shouldApplySlingshot = false;
        public int bodyAnimFrame = 0;
        public int bodyAnimTimer = 0;
        public bool isAnimatingForward = true;
        public int slingshotCooldown = 0;
        public SlotId loopingSoundSlot = SlotId.Invalid;
        public int loopSoundTimer = 0;
        private const float HookshotChainSoundVolume = 0.5f;
        private const float HookshotChainSoundMaxDistance = 1200f;
        private SoundEffectInstance hookshotChainSoundInstance;
        private int hookshotChainSoundCreationCount;
        private int hookshotChainSoundShutdownCount;
        private int hookshotChainSoundDiagnosticCooldown;
        public bool isForceHoldingHookshot = false;
        public Item previousHeldItem = null;
        public int previousSelectedItem = -1;
        public int forceHoldItemType = -1;
        public float syncedArmRotation = 0f;
        public bool hasActiveHookForArm = false;
        public int syncedDirection = 1;
        public static bool IsSinglePlayerSettingsPaused =>
            Main.netMode == NetmodeID.SinglePlayer && Main.gamePaused;
        private bool hookshotCameraToggleConsumed;
        private bool hookshotCameraPanEnabled;
        private bool hookshotCameraLockActive;
        private bool hookshotCameraLatchActive;
        private Vector2 hookshotCameraLockedCenter = Vector2.Zero;
        private Vector2 hookshotCameraSmoothedCenter = Vector2.Zero;
        private Vector2 hookshotCameraLastViewCenter = Vector2.Zero;
        private Vector2 hookshotCameraLastPlayerCenter = Vector2.Zero;
        private bool hookshotCameraLastViewInitialized;
        private bool hookshotCameraSmoothedCenterInitialized;
        private const float HookshotCameraSmoothing = 0.15f;
        private const float HookshotCameraPanSmoothing = 0.05f;
        private const float HookshotCameraLargePanSmoothing = 0.025f;
        private const float HookshotCameraLargePanDistance = 400f;
        public bool needsPostPullSync = false;
        public int postPullSyncTimer = 0;
        private const int PostPullSyncInterval = 5;
        public int fallDamageProtectionTimer = 0;
        private const int FallDamageProtectionDuration = 60;
        public bool isFrozenByOwnHookshot = false;
        public Vector2 frozenPosition = Vector2.Zero;
        public int playerFreezeTimer = 0;
        public const int MaxPlayerFreezeDuration = 3600;
        public int hookedNPCIndex = -1;
        
        // Flag to indicate player is being pulled to an enemy (combat mode dash)
        // When true, player should pass through platforms but not solid tiles
        public bool isPullingToEnemy = false;
        public Vector2 pullTargetPosition = Vector2.Zero;
        // Desired pull velocity used to apply normal step-up behavior if the pull
        // is blocked by a solid tile, including when the player is airborne.
        public Vector2 pullVelocity = Vector2.Zero;
        private Vector2 resolvedPullVelocity = Vector2.Zero;
        private bool pullMovementResolvedThisFrame = false;
        
        // Direction lock for when player becomes incapacitated
        private int lockedDirection = 1;
        private bool wasIncapacitated = false;

        public override void ResetEffects()
        {
            wasHoldingHookshot = isHoldingHookshot;
            isHoldingHookshot = false;
            hasHookshotEquipped = false;
            hasLongshotEquipped = false;
            equippedHookshotItemType = -1;
            equippedHookshotProjectileType = -1;
        }
        
        public override void PreUpdate()
        {
            pullMovementResolvedThisFrame = false;
            resolvedPullVelocity = Vector2.Zero;

            // Middle-click camera mode belongs to the currently held
            // hookshot item. End it as soon as the player changes to another
            // item so the mode cannot remain armed and reactivate later.
            if (!IsHookshotHeldForCamera())
                DisableHookshotCameraPan();

            // Check if player is holding any shared hookshot item or shot variant.
            bool isHoldingHookshotItem = Player.HeldItem?.ModItem is BaseHookshotItem ||
                                         isForceHoldingHookshot;
            
            if (!isHoldingHookshotItem)
                return;
            
            bool isIncapacitated = Player.dead || Player.frozen || Player.stoned || 
                                   Player.webbed || Player.noItems || Player.CCed;
            
            // If we just became incapacitated, lock the current direction
            if (isIncapacitated && !wasIncapacitated)
            {
                lockedDirection = Player.direction;
            }
            // If incapacitated, store direction at start of frame (before Terraria changes it)
            else if (!isIncapacitated)
            {
                lockedDirection = Player.direction;
            }
            
            wasIncapacitated = isIncapacitated;
        }

        public override void SetControls()
        {
            if (Main.myPlayer != Player.whoAmI)
                return;

            bool middleMouseDown = Mouse.GetState().MiddleButton == ButtonState.Pressed;
            if (middleMouseDown)
            {
                if (!hookshotCameraToggleConsumed)
                {
                    hookshotCameraToggleConsumed = true;

                    bool canToggle = !Main.gameMenu && !Main.playerInventory &&
                                     !Player.dead && !IsSinglePlayerSettingsPaused;
                    if (canToggle && IsHookshotHeldForCamera())
                    {
                        hookshotCameraPanEnabled = !hookshotCameraPanEnabled;
                        if (hookshotCameraPanEnabled)
                        {
                            hookshotCameraSmoothedCenter = Main.screenPosition +
                                                           new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
                            hookshotCameraSmoothedCenterInitialized = true;
                        }
                        else
                        {
                            DisableHookshotCameraPan();
                        }
                    }
                }
            }
            else
            {
                hookshotCameraToggleConsumed = false;
            }
        }

        public bool IsHookshotCameraPanActive =>
            hookshotCameraPanEnabled &&
            IsHookshotHeldForCamera() &&
            !Player.dead &&
            !Main.gameMenu &&
            !Main.playerInventory &&
            !IsSinglePlayerSettingsPaused;

        private bool IsHookshotHeldForCamera()
        {
            return Player.HeldItem?.ModItem is BaseHookshotItem;
        }

        private void DisableHookshotCameraPan()
        {
            hookshotCameraPanEnabled = false;
            hookshotCameraLatchActive = false;
            ClearHookshotCameraLock();
        }

        private float GetActiveHookshotRange()
        {
            return (Player.HeldItem?.ModItem as BaseHookshotItem)?.CameraRange ?? HookshotConfig.HookshotRange;
        }

        private bool HasActiveHookshotProjectile()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.owner == Player.whoAmI &&
                    projectile.ModProjectile is BaseHookshotProjectile)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryGetHookshotSoundCenter(out Vector2 hookCenter)
        {
            hookCenter = Player.Center;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == Player.whoAmI
                    && projectile.ModProjectile is BaseHookshotProjectile hookProjectile)
                {
                    hookCenter = hookProjectile.GetVisualHookCenter(Player);
                    return !hookCenter.HasNaNs();
                }
            }

            return false;
        }

        private void UpdateHookshotChainSound(bool hasActiveHook)
        {
            if (Main.dedServ || Main.gameMenu || !Main.hasFocus || !hasActiveHook || !TryGetHookshotSoundCenter(out Vector2 hookCenter))
            {
                StopHookshotChainSound();
                return;
            }

            if (hookshotChainSoundInstance != null &&
                hookshotChainSoundInstance.State == SoundState.Stopped)
            {
                hookshotChainSoundInstance.Dispose();
                hookshotChainSoundInstance = null;
                hookshotChainSoundShutdownCount++;
            }

            Vector2 playerCenter = Player.Center;
            Vector2 listenerCenter = Main.screenPosition +
                new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 chain = hookCenter - playerCenter;
            float chainLengthSquared = chain.LengthSquared();
            float chainProgress = chainLengthSquared > 0.01f
                ? MathHelper.Clamp(
                    Vector2.Dot(listenerCenter - playerCenter, chain) / chainLengthSquared,
                    0f,
                    1f)
                : 0f;
            Vector2 closestPoint = playerCenter + chain * chainProgress;
            float distanceToChain = Vector2.Distance(listenerCenter, closestPoint);
            float spatialGain = 1f - MathHelper.Clamp(
                distanceToChain / HookshotChainSoundMaxDistance,
                0f,
                1f);
            float halfScreenWidth = Math.Max(1f, Main.screenWidth * 0.5f);
            float pan = MathHelper.Clamp(
                (closestPoint.X - listenerCenter.X) / halfScreenWidth,
                -1f,
                1f);
            float volume = HookshotChainSoundVolume * spatialGain * Main.ambientVolume;

            if (hookshotChainSoundInstance == null)
            {
                var soundAsset = ModContent.Request<SoundEffect>(
                    "SariaMod/Sounds/HookshotLoop",
                    AssetRequestMode.ImmediateLoad);
                hookshotChainSoundInstance = soundAsset.Value.CreateInstance();
                hookshotChainSoundInstance.IsLooped = true;
                hookshotChainSoundInstance.Volume = volume;
                hookshotChainSoundInstance.Pan = pan;
                hookshotChainSoundInstance.Play();
                hookshotChainSoundCreationCount++;
            }
            else
            {
                hookshotChainSoundInstance.Volume = volume;
                hookshotChainSoundInstance.Pan = pan;
            }

            if (hookshotChainSoundDiagnosticCooldown <= 0)
            {
                SariaDebug.LogSilent(
                    "HookshotSound",
                    "source=chain-segment emitters=1 " +
                    $"created={hookshotChainSoundCreationCount} " +
                    $"shutdown={hookshotChainSoundShutdownCount} " +
                    $"player=({playerCenter.X:F1},{playerCenter.Y:F1}) " +
                    $"hook=({hookCenter.X:F1},{hookCenter.Y:F1}) " +
                    $"closest=({closestPoint.X:F1},{closestPoint.Y:F1}) " +
                    $"distance={distanceToChain:F1} " +
                    $"volume={volume:F3}");
                hookshotChainSoundDiagnosticCooldown = 60;
            }
            else
            {
                hookshotChainSoundDiagnosticCooldown--;
            }
        }

        private void StopHookshotChainSound()
        {
            if (hookshotChainSoundInstance != null)
            {
                hookshotChainSoundInstance.Stop();
                hookshotChainSoundInstance.Dispose();
                hookshotChainSoundInstance = null;
                hookshotChainSoundShutdownCount++;
            }

            hookshotChainSoundDiagnosticCooldown = 0;
        }

        internal static void StopAllHookshotChainSounds()
        {
            Player[] players = Main.player;
            if (players == null)
                return;

            for (int i = 0; i < players.Length; i++)
            {
                Player player = players[i];
                if (player != null && player.TryGetModPlayer(out HookshotPlayer hookshotPlayer))
                    hookshotPlayer.StopHookshotChainSound();
            }
        }

        private bool HasActiveHookshotDashHitbox()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.owner == Player.whoAmI &&
                    projectile.ModProjectile is BaseHookshotDashHitbox)
                {
                    return true;
                }
            }

            return false;
        }

        private void ClearHookshotCameraLock()
        {
            hookshotCameraLockActive = false;
            hookshotCameraLastViewInitialized = false;
            hookshotCameraSmoothedCenterInitialized = false;
        }

        private Vector2 SmoothHookshotCameraCenter(
            Vector2 targetCenter,
            float smoothing = HookshotCameraSmoothing)
        {
            if (!hookshotCameraSmoothedCenterInitialized)
            {
                hookshotCameraSmoothedCenter = targetCenter;
                hookshotCameraSmoothedCenterInitialized = true;
            }
            else
            {
                hookshotCameraSmoothedCenter = Vector2.Lerp(
                    hookshotCameraSmoothedCenter,
                    targetCenter,
                    smoothing);
            }

            return hookshotCameraSmoothedCenter;
        }

        private Vector2 ConstrainHookshotCameraTargetToLaser(Vector2 targetCenter)
        {
            Vector2 targetDirection = (targetCenter - Player.Center).SafeNormalize(Vector2.Zero);
            if (targetDirection == Vector2.Zero
                || !HookshotLaser.TryGetCurrentCameraBeam(
                    Player,
                    out float rightClickBeamLength,
                    out _,
                    out Vector2 beamOrigin,
                    out Vector2 beamDirection,
                    out _))
            {
                return targetCenter;
            }

            // The cached beam is produced from the same cursor aim. Ignore a
            // stale beam from a different direction rather than moving the
            // camera sideways while the player changes aim.
            if (Vector2.Dot(targetDirection, beamDirection) < 0.85f)
                return targetCenter;

            Vector2 laserEndpoint = beamOrigin + beamDirection * rightClickBeamLength;
            float targetDistance = Vector2.Dot(
                targetCenter - Player.Center,
                beamDirection);
            float allowedDistance = Vector2.Dot(
                laserEndpoint - Player.Center,
                beamDirection)
                + HookshotConfig.CameraStopPadding;

            if (targetDistance <= allowedDistance)
                return targetCenter;

            return targetCenter - beamDirection * (targetDistance - allowedDistance);
        }

        public void NotifyHookshotLatched()
        {
            if (Main.myPlayer == Player.whoAmI && hookshotCameraPanEnabled)
                hookshotCameraLatchActive = true;
        }

        public void NotifyHookshotLatchReleased()
        {
            if (Main.myPlayer != Player.whoAmI || !hookshotCameraLatchActive)
                return;

            hookshotCameraLatchActive = false;
            hookshotCameraPanEnabled = false;
            ClearHookshotCameraLock();
        }

        private void UpdateHookshotCameraFollow()
        {
            Vector2 playerDelta = Player.Center - hookshotCameraLastPlayerCenter;
            Vector2 awayFromCamera = (Player.Center - hookshotCameraLockedCenter).SafeNormalize(Vector2.Zero);
            float movementAwayFromCamera = Vector2.Dot(playerDelta, awayFromCamera);

            if (movementAwayFromCamera > 0f)
                hookshotCameraLockedCenter += awayFromCamera * movementAwayFromCamera;

            hookshotCameraLastPlayerCenter = Player.Center;
        }

        public Vector2 GetHookshotCameraOffset()
        {
            if (!IsHookshotCameraPanActive)
                return Vector2.Zero;

            Vector2 screenCenter = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;

            if (HasActiveHookshotProjectile())
            {
                if (!hookshotCameraLockActive)
                {
                    hookshotCameraLockedCenter = hookshotCameraLastViewInitialized
                        ? hookshotCameraLastViewCenter
                        : Main.screenPosition + screenCenter;
                    hookshotCameraLastPlayerCenter = Player.Center;
                    hookshotCameraLockActive = true;
                }
                else
                {
                    UpdateHookshotCameraFollow();
                }

                Vector2 smoothedCenter = SmoothHookshotCameraCenter(hookshotCameraLockedCenter);
                return smoothedCenter - screenCenter - Main.screenPosition;
            }

            hookshotCameraLockActive = false;
            Vector2 cursorOffset = Main.MouseScreen - screenCenter;
            float inputRadius = Math.Max(1f, Math.Min(Main.screenWidth, Main.screenHeight) * 0.5f);
            float inputProgress = MathHelper.Clamp(cursorOffset.Length() / inputRadius, 0f, 1f);
            float cameraDistance = inputProgress *
                                   (GetActiveHookshotRange() + HookshotConfig.CameraStopPadding);

            Vector2 cameraOffset = cursorOffset.SafeNormalize(Vector2.Zero) * cameraDistance;
            Vector2 unconstrainedTargetCenter = Main.screenPosition + cameraOffset + screenCenter;
            Vector2 targetCenter = unconstrainedTargetCenter;
            targetCenter = ConstrainHookshotCameraTargetToLaser(targetCenter);
            float cameraMovementDistance = Vector2.Distance(
                hookshotCameraSmoothedCenter,
                targetCenter);
            float cameraMovementProgress = MathHelper.Clamp(
                cameraMovementDistance / HookshotCameraLargePanDistance,
                0f,
                1f);
            float cameraSmoothing = MathHelper.Lerp(
                HookshotCameraPanSmoothing,
                HookshotCameraLargePanSmoothing,
                cameraMovementProgress);
            hookshotCameraLastViewCenter = SmoothHookshotCameraCenter(
                targetCenter,
                cameraSmoothing);
            hookshotCameraLastViewInitialized = true;
            return hookshotCameraLastViewCenter - screenCenter - Main.screenPosition;
        }

        public Vector2 GetClampedHookshotAimWorld()
        {
            Vector2 mouseWorld = Main.MouseWorld;
            if (!IsHookshotCameraPanActive)
                return mouseWorld;

            Vector2 toMouse = mouseWorld - Player.Center;
            float activeRange = GetActiveHookshotRange();
            if (toMouse.LengthSquared() <= activeRange * activeRange)
                return mouseWorld;

            return Player.Center + toMouse.SafeNormalize(Vector2.UnitX) * activeRange;
        }

        public override void PreUpdateMovement()
        {
            // Resolve active pulls before vanilla movement so the ground-step
            // candidate and the final tile collision use the same position.
            bool isIncapacitated = Player.dead || Player.frozen || Player.stoned ||
                                   Player.webbed || Player.noItems || Player.CCed;

            if (!isIncapacitated && pullVelocity != Vector2.Zero && pullTargetPosition != Vector2.Zero)
            {
                pullMovementResolvedThisFrame = ResolvePullMovementDuringPull();
                if (pullMovementResolvedThisFrame)
                    Player.velocity = Vector2.Zero;
                else
                    Player.velocity = pullVelocity;
            }
        }

        public override void SyncPlayer(int toWho, int fromWho, bool newPlayer)
        {
            if (isHoldingHookshot)
                HookshotSyncMessage.SendArmSync(Player, syncedArmRotation, hasActiveHookForArm, isHoldingHookshot, Player.direction);
        }

        public override void PostUpdate()
        {
            // Handle platform and liquid pass-through during combat pull
            if (isPullingToEnemy && pullTargetPosition != Vector2.Zero && !pullMovementResolvedThisFrame)
            {
                Vector2 toTarget = pullTargetPosition - Player.Center;
                float distance = toTarget.Length();
                
                // If player velocity was reduced (hit something), check if it was a platform or liquid surface
                if (distance > 48f && Player.velocity.Length() < HookshotConfig.CombatPullSpeed * 0.5f)
                {
                    // Check tiles at player's position for platforms or liquids
                    bool onlyPassableBlocking = true;  // Only platforms or liquid surfaces blocking
                    bool somethingBlocking = false;
                    
                    Vector2 pullDir = toTarget.SafeNormalize(Vector2.Zero);
                    Vector2 checkPos = Player.position + pullDir * 16f;
                    
                    int startX = (int)(checkPos.X / 16f);
                    int endX = (int)((checkPos.X + Player.width) / 16f);
                    int startY = (int)(checkPos.Y / 16f);
                    int endY = (int)((checkPos.Y + Player.height) / 16f);
                    
                    bool hasWaterWalking = Player.waterWalk || Player.waterWalk2;
                    
                    for (int x = startX; x <= endX; x++)
                    {
                        for (int y = startY; y <= endY; y++)
                        {
                            if (x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
                                continue;
                            
                            Tile tile = Main.tile[x, y];
                            
                            // Check for liquid surface (water walking makes this solid)
                            if (hasWaterWalking && tile.LiquidAmount > 0)
                            {
                                // Check if this is the surface of the liquid (tile above has less/no liquid)
                                if (y > 0)
                                {
                                    Tile tileAbove = Main.tile[x, y - 1];
                                    if (tileAbove.LiquidAmount < tile.LiquidAmount)
                                    {
                                        somethingBlocking = true;
                                        continue; // Liquid surface is passable during pull
                                    }
                                }
                            }
                            
                            if (!tile.HasTile)
                                continue;
                            
                            bool isSolidBlock = Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
                            bool isPlatform = Main.tileSolidTop[tile.TileType];
                            
                            if (isSolidBlock)
                            {
                                onlyPassableBlocking = false;
                                somethingBlocking = true;
                                break;
                            }
                            else if (isPlatform)
                            {
                                somethingBlocking = true;
                            }
                        }
                        if (!onlyPassableBlocking) break;
                    }
                    
                    // If only platforms/liquid surfaces are blocking, push the player through
                    if (somethingBlocking && onlyPassableBlocking)
                    {
                        Player.position += pullDir * HookshotConfig.CombatPullSpeed;
                        Player.velocity = pullDir * HookshotConfig.CombatPullSpeed;
                    }
                }
            }

            if (pullMovementResolvedThisFrame)
            {
                Player.velocity = resolvedPullVelocity;
                pullMovementResolvedThisFrame = false;
            }

            
            bool hasDashHitbox = HasActiveHookshotDashHitbox();
            bool hasActiveHookProj = HasActiveHookshotProjectile();

            if (hasDashHitbox)
                fallDamageProtectionTimer = FallDamageProtectionDuration;

            if (fallDamageProtectionTimer > 0)
            {
                fallDamageProtectionTimer--;
                Player.fallStart = (int)(Player.position.Y / 16f);
            }

            if (hasActiveHookProj)
                Player.fallStart = (int)(Player.position.Y / 16f);

            // Hookshot Laser — spawn a non-damaging aiming laser when holding hookshot/longshot with no active hook
            if (Main.myPlayer == Player.whoAmI)
            {
                bool holdingHookshotItem = Player.HeldItem?.ModItem is BaseHookshotItem
                    || isForceHoldingHookshot;

                bool wantsLaser = holdingHookshotItem && !hasActiveHookProj && !Player.dead;
                bool hasLaser = Player.ownedProjectileCounts[ModContent.ProjectileType<HookshotLaser>()] > 0;

                if (wantsLaser && !hasLaser)
                {
                    Projectile.NewProjectile(
                        Player.GetSource_FromThis(),
                        Player.Center,
                        Vector2.UnitX * Player.direction,
                        ModContent.ProjectileType<HookshotLaser>(),
                        0, 0f, Player.whoAmI
                    );
                }
            }

            if (isFrozenByOwnHookshot)
            {
                playerFreezeTimer++;
                if (playerFreezeTimer > MaxPlayerFreezeDuration)
                {
                    ClearPlayerFreeze();
                }
                else
                {
                    Player.velocity *= 0.1f;
                    Player.fallStart = (int)(Player.position.Y / 16f);
                    if (frozenPosition != Vector2.Zero)
                    {
                        float drift = Vector2.Distance(Player.Center, frozenPosition);
                        if (drift > 4f)
                            Player.Center = frozenPosition;
                    }
                }
            }

            Item equippedHook = Player.miscEquips[4];
            if (equippedHook.ModItem is BaseHookshotItem)
            {
                equippedHookshotItemType = equippedHook.type;
                equippedHookshotProjectileType = equippedHook.shoot;
            }

            if (equippedHook.type == ModContent.ItemType<HookShot>())
                hasHookshotEquipped = true;
            else if (equippedHook.type == ModContent.ItemType<Longshot>())
                hasLongshotEquipped = true;

            if (isForceHoldingHookshot)
            {
                if (!HasActiveHookshotProjectile())
                    ReleaseForceHold();
            }

            if (slingshotCooldown > 0)
                slingshotCooldown--;

            if (shouldApplySlingshot && slingshotCooldown <= 0)
            {
                // Cap the slingshot velocity to prevent exploits
                if (slingshotVelocity.Length() > 15f)
                    slingshotVelocity = slingshotVelocity.SafeNormalize(Vector2.Zero) * 15f;
                
                Player.velocity += slingshotVelocity;
                slingshotCooldown = 30; // Half second cooldown
            }
            shouldApplySlingshot = false;
            slingshotVelocity = Vector2.Zero;

            // Handle post-pull position sync (only for local player in multiplayer)
            if (Main.myPlayer == Player.whoAmI && Main.netMode == NetmodeID.MultiplayerClient && needsPostPullSync)
            {
                // Check if player is providing any input or has landed
                bool hasInput = Player.controlLeft || Player.controlRight || Player.controlJump || 
                               Player.controlUp || Player.controlDown || Player.controlUseItem;
                bool isGrounded = Player.velocity.Y == 0 && Player.oldVelocity.Y == 0;
                
                if (hasInput || isGrounded)
                {
                    // Stop syncing - player has input or landed
                    needsPostPullSync = false;
                    postPullSyncTimer = 0;
                }
                else
                {
                    // Continue syncing position every 5 frames
                    postPullSyncTimer++;
                    if (postPullSyncTimer >= PostPullSyncInterval)
                    {
                        postPullSyncTimer = 0;
                        HookshotSyncMessage.SendPlayerPullComplete(Player.position, Player.velocity, Player.whoAmI, Player.whoAmI);
                    }
                }
            }

            bool hasActiveHook = hasActiveHookProj;
            hasActiveHookForArm = hasActiveHook;
            
            // Check if player is incapacitated - don't show arm visuals
            bool isIncapacitated = Player.dead || Player.frozen || Player.stoned || 
                                   Player.webbed || Player.noItems || Player.CCed;

            UpdateHookshotChainSound(hasActiveHook && !isIncapacitated);
            
            // Check if player is holding any shared hookshot item or shot variant.
            bool isHoldingHookshotItem = Player.HeldItem?.ModItem is BaseHookshotItem ||
                                         isForceHoldingHookshot;
            
            // If incapacitated, ACTIVELY disable the composite arm and LOCK direction
            if (isIncapacitated)
            {
                Player.SetCompositeArmFront(false, Player.CompositeArmStretchAmount.Full, 0f);
                bodyAnimFrame = 0;
                bodyAnimTimer = 0;
                isAnimatingForward = true;
                
                // LOCK direction when incapacitated and holding hookshot/longshot
                // Use lockedDirection which was captured in PreUpdate before Terraria changed it
                if (isHoldingHookshotItem)
                {
                    Player.direction = lockedDirection;
                }
                
                return;
            }
            
            // LOCAL PLAYER: Calculate everything and sync to others
            if (Main.myPlayer == Player.whoAmI)
            {
                if (hasActiveHook)
                {
                    // Animate only when hook is deployed
                    bodyAnimTimer++;
                    if (bodyAnimTimer >= 5)
                    {
                        bodyAnimTimer = 0;
                        if (isAnimatingForward)
                        {
                            bodyAnimFrame++;
                            if (bodyAnimFrame >= 2)
                            {
                                bodyAnimFrame = 2;
                                isAnimatingForward = false;
                            }
                        }
                        else
                        {
                            bodyAnimFrame--;
                            if (bodyAnimFrame <= 0)
                            {
                                bodyAnimFrame = 0;
                                isAnimatingForward = true;
                            }
                        }
                    }
                    
                    // Find hook position and calculate arm rotation
                    Vector2 hookPos = Player.Center;
                    for (int i = 0; i < Main.maxProjectiles; i++)
                    {
                        Projectile proj = Main.projectile[i];
                        if (proj.owner == Player.whoAmI &&
                            HookshotHelper.IsHookshotProjectile(proj))
                        {
                            hookPos = proj.ModProjectile is BaseHookshotProjectile hookProjectile
                                ? hookProjectile.GetVisualHookCenter(Player)
                                : proj.Center;
                            break;
                        }
                    }
                    
                    // Calculate and store arm rotation
                    Vector2 toHook = hookPos - Player.MountedCenter;
                    syncedArmRotation = toHook.ToRotation();
                    
                    // Resolve facing from the deployed hook rather than from
                    // the cursor. This is the authoritative direction for a
                    // player whose movement is controlled by the hookshot and
                    // is the value sent to observing clients below.
                    Player.direction = hookPos.X > Player.Center.X ? 1 : -1;
                    syncedDirection = Player.direction;
                    
                    // Apply arm rotation locally
                    Player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, syncedArmRotation - MathHelper.PiOver2);
                    
                    // Sync arm rotation to other clients EVERY FRAME
                    if (Main.netMode != NetmodeID.SinglePlayer)
                    {
                        SendArmSync();
                    }
                }
                else if (isHoldingHookshot)
                {
                    // Holding but no hook - arm rotation is set in HoldItem, just apply it
                    Player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, syncedArmRotation - MathHelper.PiOver2);
                    
                    // Store the current direction for locking when incapacitated
                    syncedDirection = Player.direction;
                }
                else
                {
                    // Reset animation state when hook is not out and not holding (or incapacitated)
                    bodyAnimFrame = 0;
                    bodyAnimTimer = 0;
                    isAnimatingForward = true;
                }
                
            }
            // REMOTE PLAYER: Just apply synced values, no calculations
            else
            {
                if (hasActiveHookForArm || isHoldingHookshot)
                {
                    // FORCE the synced direction - this overrides any movement-based direction changes
                    Player.direction = syncedDirection;
                    
                    // Apply synced arm rotation - don't calculate anything
                    Player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, syncedArmRotation - MathHelper.PiOver2);
                    
                    // Animation for remote players
                    if (hasActiveHookForArm)
                    {
                        bodyAnimTimer++;
                        if (bodyAnimTimer >= 5)
                        {
                            bodyAnimTimer = 0;
                            if (isAnimatingForward)
                            {
                                bodyAnimFrame++;
                                if (bodyAnimFrame >= 2)
                                {
                                    bodyAnimFrame = 2;
                                    isAnimatingForward = false;
                                }
                            }
                            else
                            {
                                bodyAnimFrame--;
                                if (bodyAnimFrame <= 0)
                                {
                                    bodyAnimFrame = 0;
                                    isAnimatingForward = true;
                                }
                            }
                        }
                    }
                }
                else
                {
                    // Reset animation state
                    bodyAnimFrame = 0;
                    bodyAnimTimer = 0;
                    isAnimatingForward = true;
                }
            }
        }

        private bool ResolvePullMovementDuringPull()
        {
            float pullLength = pullVelocity.Length();
            if (pullLength <= 0.01f)
                return false;

            Vector2 startingPosition = Player.position;
            Vector2 resolvedPosition = startingPosition;
            int substepCount = Math.Max(1, (int)Math.Ceiling(pullLength / 16f));
            Vector2 substepVelocity = pullVelocity / substepCount;
            float stepSpeed = Player.stepSpeed;
            float gfxOffY = Player.gfxOffY;
            bool fallThroughPlatforms = Player.GoingDownWithGrapple || Player.controlDown;
            bool acceptedGrappleStep = false;

            for (int substep = 0; substep < substepCount; substep++)
            {
                float stepSpeedBeforeProbe = stepSpeed;
                float gfxOffYBeforeProbe = gfxOffY;

                if (Math.Abs(substepVelocity.X) > 0.01f)
                {
                    Vector2 horizontalProbe = new Vector2(substepVelocity.X, 0f);
                    Vector2 horizontalMovement = Collision.TileCollision(
                        resolvedPosition,
                        horizontalProbe,
                        Player.width,
                        Player.height,
                        fallThroughPlatforms,
                        fallThroughPlatforms,
                        (int)Player.gravDir);

                    bool horizontalBlocked = Math.Abs(horizontalMovement.X) + 0.01f < Math.Abs(substepVelocity.X);
                    if (!horizontalBlocked)
                    {
                        resolvedPosition += horizontalMovement;
                    }
                    else
                    {
                        bool stepped = false;

                        if (!acceptedGrappleStep)
                        {
                            // Try vanilla's step candidate first, but only after
                            // the ordinary horizontal movement was actually blocked.
                            Vector2 vanillaStepPosition = resolvedPosition;
                            Vector2 vanillaStepProbe = horizontalProbe;
                            float vanillaStepSpeed = stepSpeed;
                            float vanillaGfxOffY = gfxOffY;

                            Collision.StepUp(
                                ref vanillaStepPosition,
                                ref vanillaStepProbe,
                                Player.width,
                                Player.height,
                                ref vanillaStepSpeed,
                                ref vanillaGfxOffY,
                                (int)Player.gravDir,
                                holdsMatching: false,
                                specialChecksMode: 0);

                            float upwardStep = (resolvedPosition.Y - vanillaStepPosition.Y) * Player.gravDir;
                            Vector2 vanillaHorizontalMovement = Collision.TileCollision(
                                vanillaStepPosition,
                                horizontalProbe,
                                Player.width,
                                Player.height,
                                fallThroughPlatforms,
                                fallThroughPlatforms,
                                (int)Player.gravDir);

                            bool vanillaStepIsClear = upwardStep > 0.01f && upwardStep <= 16.1f &&
                                                      Math.Abs(vanillaHorizontalMovement.X) > 0.01f;
                            if (vanillaStepIsClear)
                            {
                                resolvedPosition = vanillaStepPosition + vanillaHorizontalMovement;
                                stepSpeed = vanillaStepSpeed;
                                gfxOffY = vanillaGfxOffY;
                                stepped = true;
                            }
                        }

                        if (!stepped && !acceptedGrappleStep &&
                            TryGetAirborneStepPosition(
                                resolvedPosition,
                                horizontalProbe,
                                horizontalMovement,
                                fallThroughPlatforms,
                                out Vector2 airborneStepPosition))
                        {
                            // Collision.StepUp can require grounded movement context.
                            // This fallback applies the same small upward correction
                            // while the grapple is pulling through open space.
                            resolvedPosition = airborneStepPosition;
                            stepped = true;
                        }

                        if (stepped)
                        {
                            acceptedGrappleStep = true;
                        }
                        else
                        {
                            // A full-height wall or blocked ceiling remains solid.
                            // Preserve any partial horizontal movement returned by
                            // TileCollision instead of teleporting around it.
                            stepSpeed = stepSpeedBeforeProbe;
                            gfxOffY = gfxOffYBeforeProbe;
                            resolvedPosition += horizontalMovement;
                        }
                    }
                }

                if (Math.Abs(substepVelocity.Y) > 0.01f)
                {
                    Vector2 verticalMovement = Collision.TileCollision(
                        resolvedPosition,
                        new Vector2(0f, substepVelocity.Y),
                        Player.width,
                        Player.height,
                        fallThroughPlatforms,
                        fallThroughPlatforms,
                        (int)Player.gravDir);

                    resolvedPosition += verticalMovement;
                }
            }

            Player.position = resolvedPosition;
            Player.stepSpeed = stepSpeed;
            Player.gfxOffY = gfxOffY;
            resolvedPullVelocity = resolvedPosition - startingPosition;
            return resolvedPullVelocity.LengthSquared() > 0.0001f;
        }

        private bool TryGetAirborneStepPosition(
            Vector2 startingPosition,
            Vector2 horizontalRequest,
            Vector2 blockedHorizontalMovement,
            bool fallThroughPlatforms,
            out Vector2 steppedPosition)
        {
            steppedPosition = startingPosition;

            // Test from the lowest correction upward so a one-pixel lip does not
            // become an unnecessarily large vertical jump. The 16-pixel limit is
            // Terraria's normal full-tile step height, and includes half tiles.
            for (int stepPixels = 2; stepPixels <= 16; stepPixels += 2)
            {
                Vector2 requestedUpwardMovement = new Vector2(0f, -stepPixels * Player.gravDir);
                Vector2 upwardMovement = Collision.TileCollision(
                    startingPosition,
                    requestedUpwardMovement,
                    Player.width,
                    Player.height,
                    fallThroughPlatforms,
                    fallThroughPlatforms,
                    (int)Player.gravDir);

                // This rejects ceilings or other tiles that block the complete
                // upward correction. TileCollision checks the entire hitbox.
                if (Math.Abs(upwardMovement.Y - requestedUpwardMovement.Y) > 0.01f)
                    continue;

                Vector2 candidatePosition = startingPosition + upwardMovement;
                Vector2 candidateHorizontalMovement = Collision.TileCollision(
                    candidatePosition,
                    horizontalRequest,
                    Player.width,
                    Player.height,
                    fallThroughPlatforms,
                    fallThroughPlatforms,
                    (int)Player.gravDir);

                bool movesForward = Math.Abs(candidateHorizontalMovement.X) >
                                    Math.Abs(blockedHorizontalMovement.X) + 0.01f;
                if (!movesForward)
                    continue;

                steppedPosition = candidatePosition + candidateHorizontalMovement;
                return true;
            }

            return false;
        }

        public void SendArmSync()
        {
            HookshotSyncMessage.SendArmSync(Player, syncedArmRotation, hasActiveHookForArm, isHoldingHookshot, Player.direction);
        }

        public static void HandleArmSync(BinaryReader reader)
        {
            int playerIndex = reader.ReadByte();
            float rotation = reader.ReadSingle();
            bool hasHook = reader.ReadBoolean();
            bool isHolding = reader.ReadBoolean();
            
            if (playerIndex >= 0 && playerIndex < Main.maxPlayers)
            {
                Player player = Main.player[playerIndex];
                if (player.active)
                {
                    HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();
                    modPlayer.syncedArmRotation = rotation;
                    modPlayer.hasActiveHookForArm = hasHook;
                    modPlayer.isHoldingHookshot = isHolding;
                    
                    // Check if player is incapacitated
                    bool isIncapacitated = player.dead || player.frozen || player.stoned || 
                                           player.webbed || player.noItems || player.CCed;
                    
                    if (isIncapacitated)
                    {
                        // ACTIVELY disable the arm when incapacitated
                        player.SetCompositeArmFront(false, Player.CompositeArmStretchAmount.Full, 0f);
                    }
                    else if (hasHook || isHolding)
                    {
                        player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, rotation - MathHelper.PiOver2);
                    }
                }
            }
        }

        public override void ProcessTriggers(Terraria.GameInput.TriggersSet triggersSet)
        {
            if (triggersSet.Grapple)
            {
                bool hasActiveHook = HasActiveHookshotProjectile();
                
                if (!hasActiveHook)
                {
                    if (equippedHookshotItemType >= 0 && equippedHookshotProjectileType >= 0)
                        FireFromGrappleSlot(equippedHookshotItemType, equippedHookshotProjectileType);
                }
            }
        }

        public void StartForceHold(int itemType)
        {
            if (isForceHoldingHookshot) return;
            
            previousSelectedItem = Player.selectedItem;
            previousHeldItem = Player.inventory[Player.selectedItem].Clone();
            forceHoldItemType = itemType;
            isForceHoldingHookshot = true;
            
            Item tempItem = new Item();
            tempItem.SetDefaults(itemType);
            Player.inventory[Player.selectedItem] = tempItem;
            isHoldingHookshot = true;
        }

        public void ReleaseForceHold()
        {
            if (!isForceHoldingHookshot) return;
            
            if (previousHeldItem != null && previousSelectedItem >= 0 && previousSelectedItem < Player.inventory.Length)
                Player.inventory[previousSelectedItem] = previousHeldItem.Clone();
            
            isForceHoldingHookshot = false;
            previousHeldItem = null;
            previousSelectedItem = -1;
            forceHoldItemType = -1;
        }

        private void FireFromGrappleSlot(int itemType, int projectileType)
        {
            StartForceHold(itemType);
            
            Vector2 aimWorld = IsHookshotCameraPanActive
                ? GetClampedHookshotAimWorld()
                : Main.MouseWorld;
            float armRotation = (aimWorld - Player.Center).ToRotation();
            Vector2 firingPosition = HookshotArmLayer.GetVisualMuzzlePosition(
                Player,
                armRotation,
                HookshotArmLayer.DefaultBodyHalfLength);
            Vector2 direction = (aimWorld - firingPosition).SafeNormalize(Vector2.UnitX);
            armRotation = direction.ToRotation();
            firingPosition = HookshotArmLayer.GetVisualMuzzlePosition(
                Player,
                armRotation,
                HookshotArmLayer.DefaultBodyHalfLength);
            direction = (aimWorld - firingPosition).SafeNormalize(Vector2.UnitX);
            armRotation = direction.ToRotation();
            firingPosition = HookshotArmLayer.GetVisualMuzzlePosition(
                Player,
                armRotation,
                HookshotArmLayer.DefaultBodyHalfLength);
            syncedArmRotation = armRotation;
            Player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, armRotation - MathHelper.PiOver2);
            Vector2 velocity = direction * 28f;
            
            if (direction.X > 0)
                Player.direction = 1;
            else
                Player.direction = -1;
            
            int damage = Player.HeldItem.damage;
            float knockback = Player.HeldItem.knockBack;
            Vector2 firedLaserEndpoint = HookshotLaser.ResolveCurrentBeamEndpoint(
                Player,
                firingPosition,
                direction,
                GetActiveHookshotRange(),
                out float firedLaserLength,
                out bool usedLaserFallback);
            
            int hookProjectileIndex = Projectile.NewProjectile(
                Player.GetSource_ItemUse(Player.miscEquips[4]),
                Player.Center,
                velocity,
                projectileType,
                damage,
                knockback,
                Player.whoAmI
            );

            if (hookProjectileIndex >= 0 && hookProjectileIndex < Main.maxProjectiles
                && Main.projectile[hookProjectileIndex].ModProjectile is BaseHookshotProjectile hookProjectile)
            {
                hookProjectile.SetVisualLaunchOffset(firingPosition - Player.Center);
                hookProjectile.SetFiredLaserEndpoint(firedLaserEndpoint, firedLaserLength);
            }

            if (HookshotConfig.EnableTileSnapDiagnostics)
            {
                Vector2 physicalMaxEndpoint = Player.Center + direction * GetActiveHookshotRange();
                float endpointDelta = Vector2.Dot(
                    firedLaserEndpoint - physicalMaxEndpoint,
                    direction);
                SariaDebug.LogSilent(
                    "HookshotEndpoint",
                    $"path=GrappleSlot mode=Grapple origin=({firingPosition.X:F1},{firingPosition.Y:F1}) " +
                    $"direction=({direction.X:F3},{direction.Y:F3}) " +
                    $"configuredRange={GetActiveHookshotRange():F1} resolvedRange={firedLaserLength:F1} " +
                    $"hookSpawn=({Player.Center.X:F1},{Player.Center.Y:F1}) " +
                    $"physicalMax=({physicalMaxEndpoint.X:F1},{physicalMaxEndpoint.Y:F1}) " +
                    $"endpointDelta={endpointDelta:F1} " +
                    $"endpoint=({firedLaserEndpoint.X:F1},{firedLaserEndpoint.Y:F1}) " +
                    $"fallback={usedLaserFallback}");
            }
            
            SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/HookshotStart") { Volume = 0.7f }, Player.Center);
            HookshotSyncMessage.SendSound(HookshotSoundType.Start, Player.Center, Player.whoAmI);
        }

        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource)
        {
            StopHookshotChainSound();
            ReleaseForceHold();
        }

        public override void Initialize()
        {
            hookshotChainSoundInstance = null;
            hookshotChainSoundCreationCount = 0;
            hookshotChainSoundShutdownCount = 0;
            hookshotChainSoundDiagnosticCooldown = 0;
            isForceHoldingHookshot = false;
            previousHeldItem = null;
            previousSelectedItem = -1;
            forceHoldItemType = -1;
        }

        public void ClearPlayerFreeze()
        {
            isFrozenByOwnHookshot = false;
            frozenPosition = Vector2.Zero;
            playerFreezeTimer = 0;
        }
        
        public void FreezePlayer()
        {
            isFrozenByOwnHookshot = true;
            frozenPosition = Player.Center;
            playerFreezeTimer = 0;
        }
    }

    /// <summary>
    /// Draw layer for hookshot body on player's front arm
    /// </summary>
    public class HookshotArmLayer : PlayerDrawLayer
    {
        internal const float DefaultBodyHalfLength = 13f;
        internal const float RestingHookBackset = 2f;
        internal const float ChainStartBackset = 3f;
        private const float VisualArmDownOffset = 2f;
        private static readonly Vector2 VisualMuzzleOffset = new Vector2(1f, -1f);

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.ArmOverItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();
            
            // Don't show hookshot on arm if player is incapacitated
            bool isIncapacitated = player.dead || player.frozen || player.stoned || 
                                   player.webbed || player.noItems || player.CCed;
            if (isIncapacitated)
                return false;
            
            bool hasActiveLongshotHook = player.ownedProjectileCounts[ModContent.ProjectileType<LongshotProjectile>()] > 0;
            bool isHoldingLongshotItem = player.HeldItem.type == ModContent.ItemType<Longshot>();
            bool isForceHoldingLongshot = modPlayer.isForceHoldingHookshot && modPlayer.forceHoldItemType == ModContent.ItemType<Longshot>();
            bool hasActiveMaxShotHook = player.ownedProjectileCounts[ModContent.ProjectileType<MaxShotProjectile>()] > 0;
            bool isHoldingMaxShotItem = player.HeldItem.type == ModContent.ItemType<MaxShot>();
            bool isForceHoldingMaxShot = modPlayer.isForceHoldingHookshot && modPlayer.forceHoldItemType == ModContent.ItemType<MaxShot>();
            
            if (hasActiveLongshotHook || isHoldingLongshotItem || isForceHoldingLongshot ||
                hasActiveMaxShotHook || isHoldingMaxShotItem || isForceHoldingMaxShot)
                return false;
            
            bool hasActiveHook = player.ownedProjectileCounts[ModContent.ProjectileType<HookshotProjectile>()] > 0;
            bool isHoldingHookshotItem = player.HeldItem.type == ModContent.ItemType<HookShot>();
            bool isForceHoldingHookshot = modPlayer.isForceHoldingHookshot && modPlayer.forceHoldItemType == ModContent.ItemType<HookShot>();
            bool otherPlayerHasHook = modPlayer.hasActiveHookForArm &&
                                      !hasActiveLongshotHook && !hasActiveMaxShotHook;
            
            return isHoldingHookshotItem || isForceHoldingHookshot || hasActiveHook || otherPlayerHasHook;
        }

        /// <summary>
        /// Calculate the hookshot body position for chain attachment - at the front tip of the gauntlet
        /// </summary>
        public static (Vector2 position, float rotation) GetChainAttachPoint(Player player, Vector2 targetPos)
        {
            // Calculate arm rotation toward target
            Vector2 toTarget = targetPos - player.MountedCenter;
            float armRotation = toTarget.ToRotation();
            
            // Get the hand position based on arm rotation (matching vanilla arm positioning)
            Vector2 handPos = GetHandPosition(player, armRotation);
            
            // Chain attaches at front of gauntlet
            float bodyHalfLength = 12f;
            Vector2 chainAttach = handPos + armRotation.ToRotationVector2() * bodyHalfLength;
            
            return (chainAttach, armRotation);
        }

        /// <summary>
        /// Calculate the player's hand/forearm position based on arm rotation
        /// This matches how vanilla composite arms work
        /// </summary>
        private static Vector2 GetHandPosition(Player player, float armRotation)
        {
            // Use arm rotation to determine which side the arm should be on
            // This prevents flicking when player direction changes
            bool pointingLeft = Math.Abs(armRotation) > MathHelper.PiOver2;
            int armSide = pointingLeft ? -1 : 1;
            
            // The arm pivot is at the shoulder, which is offset from MountedCenter
            Vector2 shoulderOffset = new Vector2(
                -5 * armSide, // Shoulder position based on arm direction, not player direction
                -2 // Shoulder is slightly above center
            );
            Vector2 shoulderPos = player.MountedCenter + shoulderOffset;
            
            // Arm length from shoulder to hand (vanilla uses about 10-12 pixels for the forearm)
            float armLength = 10f;
            
            // Hand position extends from shoulder in the direction of arm rotation
            Vector2 handPos = shoulderPos + armRotation.ToRotationVector2() * armLength;
            
            return handPos;
        }

        internal static float GetVisualArmYOffset(Player player)
        {
            float visualOffsetY = player.bodyPosition.Y;
            int bodyFrameHeight = player.bodyFrame.Height;

            if (bodyFrameHeight <= 0 || Main.OffsetsPlayerHeadgear == null)
                return visualOffsetY;

            int bodyFrameIndex = player.bodyFrame.Y / bodyFrameHeight;
            if (bodyFrameIndex < 0 || bodyFrameIndex >= Main.OffsetsPlayerHeadgear.Length)
                return visualOffsetY;

            // Composite arms use this frame offset to stay attached to the torso.
            // Jump and vertical-movement frames are two pixels higher than the
            // normal frame, and the offset reverses with inverted gravity.
            float gravityDirection = player.gravDir < 0f ? -1f : 1f;
            return visualOffsetY + (Main.OffsetsPlayerHeadgear[bodyFrameIndex].Y - 2f) * gravityDirection;
        }

        /// <summary>
        /// Get the arm rotation that Terraria is actually rendering for this player.
        /// The composite arm rotation is stored ninety degrees counter-clockwise from
        /// the world-facing direction used by the hookshot sprites.
        /// </summary>
        internal static float GetVisualArmRotation(PlayerDrawSet drawInfo)
        {
            if (TryGetVanillaFrontArmData(drawInfo, out DrawData armData))
                return armData.rotation + MathHelper.PiOver2;

            Player player = drawInfo.drawPlayer;
            return player.bodyRotation + drawInfo.compositeFrontArmRotation + MathHelper.PiOver2;
        }

        private static bool TryGetVanillaFrontArmData(PlayerDrawSet drawInfo, out DrawData armData)
        {
            Rectangle armFrame = drawInfo.compFrontArmFrame;

            for (int i = drawInfo.DrawDataCache.Count - 1; i >= 0; i--)
            {
                DrawData candidate = drawInfo.DrawDataCache[i];
                if (!candidate.sourceRect.HasValue)
                    continue;

                Rectangle source = candidate.sourceRect.Value;
                if (source.X == armFrame.X && source.Y == armFrame.Y
                    && source.Width == armFrame.Width && source.Height == armFrame.Height)
                {
                    armData = candidate;
                    return true;
                }
            }

            armData = default;
            return false;
        }

        /// <summary>
        /// Get the player's rendered front-arm shoulder position from the same draw
        /// data used by Terraria's composite arm layer.
        /// </summary>
        private static Vector2 GetVisualShoulderPosition(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            Vector2 shoulderPos = drawInfo.Position + new Vector2(
                player.width / 2f,
                player.height - player.bodyFrame.Height / 2f + 4f
            );

            shoulderPos.Y += GetVisualArmYOffset(player);
            shoulderPos += drawInfo.frontShoulderOffset;

            bool flippedHorizontally = drawInfo.playerEffect.HasFlag(SpriteEffects.FlipHorizontally);
            shoulderPos.X += flippedHorizontally ? 5f : -5f;
            return shoulderPos;
        }

        /// <summary>
        /// Get the rendered hand/forearm position for the arm-mounted weapon body.
        /// </summary>
        internal static Vector2 GetVisualHandPosition(PlayerDrawSet drawInfo, float armRotation)
        {
            if (TryGetVanillaFrontArmData(drawInfo, out DrawData armData))
            {
                Vector2 armDirection = (armData.rotation + MathHelper.PiOver2).ToRotationVector2();
                return armData.position + Main.screenPosition + armDirection * 10f + Vector2.UnitY * VisualArmDownOffset;
            }

            return GetVisualShoulderPosition(drawInfo) + armRotation.ToRotationVector2() * 10f + Vector2.UnitY * VisualArmDownOffset;
        }

        /// <summary>
        /// Get the equivalent arm-mounted hand position for projectile rendering,
        /// where PlayerDrawSet is not available.
        /// </summary>
        internal static Vector2 GetVisualHandPosition(Player player, float armRotation)
        {
            Vector2 shoulderPos = player.position + new Vector2(
                player.width / 2f - 5f * player.direction,
                player.height - player.bodyFrame.Height / 2f + 4f
            );
            shoulderPos.Y += player.gfxOffY + GetVisualArmYOffset(player);
            return shoulderPos + armRotation.ToRotationVector2() * 10f + Vector2.UnitY * VisualArmDownOffset;
        }

        internal static Vector2 GetVisualMuzzlePosition(PlayerDrawSet drawInfo, float armRotation, float bodyHalfLength)
        {
            return GetVisualHandPosition(drawInfo, armRotation)
                + armRotation.ToRotationVector2() * bodyHalfLength
                + VisualMuzzleOffset;
        }

        internal static Vector2 GetVisualMuzzlePosition(Player player, float armRotation, float bodyHalfLength)
        {
            return GetVisualHandPosition(player, armRotation)
                + armRotation.ToRotationVector2() * bodyHalfLength
                + VisualMuzzleOffset;
        }

        internal static void DrawActiveHookChain(
            ref PlayerDrawSet drawInfo,
            Player player,
            int projectileType,
            Vector2 chainStart,
            float armRotation)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active || projectile.owner != player.whoAmI || projectile.type != projectileType)
                    continue;

                if (projectile.ModProjectile is BaseHookshotProjectile hookProjectile)
                {
                    Vector2 hookCenter = hookProjectile.GetVisualHookCenter(player);
                    Vector2 chainDirection = (hookCenter - chainStart)
                        .SafeNormalize(armRotation.ToRotationVector2());
                    Vector2 chainEnd = hookCenter
                        - chainDirection * BaseHookshotProjectile.HookHeadForwardRadius;
                    DrawChainOverlay(ref drawInfo, chainStart, chainEnd);
                }

                return;
            }
        }

        private static void DrawChainOverlay(ref PlayerDrawSet drawInfo, Vector2 start, Vector2 end)
        {
            Texture2D chainTexture = ModContent.Request<Texture2D>(
                "SariaMod/Items/Bands/HookShotChain").Value;
            if (chainTexture == null)
                return;

            Vector2 direction = end - start;
            float distance = direction.Length();
            if (distance < 1f)
                return;

            direction.Normalize();
            float rotation = direction.ToRotation();
            const float scale = 1f;
            float chainWidth = Math.Max(1f, chainTexture.Width * scale);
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
                Color chainColor = Lighting.GetColor((int)(chainPos.X / 16), (int)(chainPos.Y / 16));

                drawInfo.DrawDataCache.Add(new DrawData(
                    chainTexture,
                    chainPos - Main.screenPosition,
                    sourceRectangle,
                    chainColor,
                    rotation,
                    new Vector2(sourceWidth / 2f, chainTexture.Height / 2f),
                    scale,
                    SpriteEffects.None,
                    0));
            }
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            
            // Double-check incapacitation - don't draw anything if player can't use items
            bool isIncapacitated = player.dead || player.frozen || player.stoned || 
                                   player.webbed || player.noItems || player.CCed;
            if (isIncapacitated)
                return;
            
            HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();

            Texture2D bodyTexture = ModContent.Request<Texture2D>("SariaMod/Items/Bands/HookShotBody").Value;
            Texture2D hookTexture = ModContent.Request<Texture2D>("SariaMod/Items/Bands/HookshotHook").Value;
            
            if (bodyTexture == null) return;

            bool hasActiveHook = player.ownedProjectileCounts[ModContent.ProjectileType<HookshotProjectile>()] > 0;
            float armRotation = GetVisualArmRotation(drawInfo);

            // Use the exact shoulder and arm transform from the player draw pass so
            // the weapon body remains attached while the player moves or steps.
            Vector2 handPos = GetVisualHandPosition(drawInfo, armRotation);

            // Determine sprite effects - flip vertically when pointing left so texture stays upright
            bool pointingLeft = Math.Abs(armRotation) > MathHelper.PiOver2;
            SpriteEffects effects = pointingLeft ? SpriteEffects.FlipVertically : SpriteEffects.None;

            // Body frame animation (only animates when hook is out)
            int frameCount = 3;
            int frameHeight = bodyTexture.Height / frameCount;
            int currentFrame = Math.Clamp(modPlayer.bodyAnimFrame, 0, frameCount - 1);
            Rectangle bodySourceRect = new Rectangle(0, currentFrame * frameHeight, bodyTexture.Width, frameHeight);

            float scale = 1f;
            float bodyHalfLength = (bodyTexture.Width / 2f) * scale;
            Vector2 muzzlePos = GetVisualMuzzlePosition(drawInfo, armRotation, bodyHalfLength);
            Vector2 bodyOrigin = new Vector2(bodyTexture.Width / 2f, frameHeight / 2f);
            Color color = Lighting.GetColor((int)(player.Center.X / 16), (int)(player.Center.Y / 16));

            // Draw body centered on the hand/forearm position
            DrawData bodyData = new DrawData(
                bodyTexture,
                handPos - Main.screenPosition,
                bodySourceRect,
                color,
                armRotation,
                bodyOrigin,
                scale,
                effects,
                0
            );
            drawInfo.DrawDataCache.Add(bodyData);

            // Draw hook at front of gauntlet (only when not fired)
            if (!hasActiveHook && hookTexture != null)
            {
                // Center the resting hook on the body's muzzle so it shares the
                // same firing point as the chain and the aiming laser.
                Vector2 hookPos = muzzlePos
                    - armRotation.ToRotationVector2() * RestingHookBackset
                    - Main.screenPosition;
                Vector2 hookOrigin = new Vector2(0f, hookTexture.Height / 2f);

                DrawData hookData = new DrawData(
                    hookTexture,
                    hookPos,
                    null,
                    color,
                    armRotation,
                    hookOrigin,
                    scale,
                    effects,
                    0
                );
                drawInfo.DrawDataCache.Add(hookData);
            }

            if (hasActiveHook)
            {
                DrawActiveHookChain(
                    ref drawInfo,
                    player,
                    ModContent.ProjectileType<HookshotProjectile>(),
                    muzzlePos - armRotation.ToRotationVector2() * ChainStartBackset,
                    armRotation);
            }
        }
    }

    /// <summary>
    /// Hookshot projectile - 60-block range, no enemy launch
    /// </summary>
    public class HookshotProjectile : BaseHookshotProjectile
    {
        protected override float MaxRange => HookshotConfig.HookshotRange; // 60 blocks
        protected override int TimeoutFrames => 360; // 6 seconds
        protected override int CombatDamage => 50; // Item damage for dash hitbox
        protected override int DashHitboxType => ModContent.ProjectileType<HookshotDashHitbox>();
        protected override String BodyTexturePath => "SariaMod/Items/Bands/HookShotBody";
        protected override bool LaunchEnemyOnSuccess => false;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Hookshot");
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = 2400;
        }
    }

    /// <summary>
    /// Hookshot dash hitbox
    /// </summary>
    public class HookshotDashHitbox : BaseHookshotDashHitbox
    {
        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Hookshot Dash");
        }
    }
}
