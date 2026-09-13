using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Bands
{
    /// <summary>
    /// A non-damaging laser projectile that traces from the player toward the cursor
    /// and snaps to the closest tile (including platforms). Modeled after the ZZBeam
    /// (Last Prism) pattern.
    /// Does NO damage and cannot hit anything.
    /// </summary>
    public class HookshotLaser : ModProjectile
    {
        private const float BeamLengthChangeFactor = 0.75f;
        private const bool EnableCollisionDiagnostics = false;
        private const bool EnablePassThroughDiagnostics = true;
        private const float HookshotCollisionWidth = 12f;
        private const float SolidScanStep = 4f;
        private const float SolidScanStartDistance = 20f;
        private const float PassThroughWarningThreshold = 8f;
        private const float PassThroughWarningFlickerSpeed = 0.12f;

        private static ulong _lastCollisionDiagnosticFrame = ulong.MaxValue;
        private static ulong _lastPassThroughDiagnosticFrame = ulong.MaxValue;

        public override string Texture => "SariaMod/Items/Bands/HookshotDot";

        private float BeamLength
        {
            get => Projectile.localAI[1];
            set => Projectile.localAI[1] = value;
        }

        public float CurrentBeamLength => BeamLength;

        // BeamLength is smoothed for drawing. Firing uses the latest raw
        // hitscan result so a shot cannot inherit a partially extended beam.
        private float _resolvedBeamLength;
        private float _resolvedLeftClickBeamLength;
        private float _resolvedRightClickBeamLength;
        private bool _beamPassThroughWarning;
        private bool _hasResolvedBeam;

        public bool HasResolvedBeam => _hasResolvedBeam;
        public float CurrentResolvedBeamLength => _resolvedBeamLength;
        public float CurrentLeftClickBeamLength => _resolvedLeftClickBeamLength;
        public float CurrentRightClickBeamLength => _resolvedRightClickBeamLength;
        public bool HasBeamPassThroughWarning => _beamPassThroughWarning;
        public Vector2 CurrentResolvedBeamEndpoint =>
            Projectile.Center + Projectile.velocity.SafeNormalize(Vector2.UnitX) * _resolvedBeamLength;

        public static bool TryGetCurrentCameraBeam(
            Player player,
            out float rightClickBeamLength,
            out float leftClickBeamLength,
            out Vector2 origin,
            out Vector2 direction,
            out bool passThroughWarning)
        {
            rightClickBeamLength = 0f;
            leftClickBeamLength = 0f;
            origin = Vector2.Zero;
            direction = Vector2.UnitX;
            passThroughWarning = false;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile laserProjectile = Main.projectile[i];
                if (!laserProjectile.active
                    || laserProjectile.owner != player.whoAmI
                    || laserProjectile.ModProjectile is not HookshotLaser laser
                    || !laser._hasResolvedBeam)
                {
                    continue;
                }

                rightClickBeamLength = laser._resolvedRightClickBeamLength;
                leftClickBeamLength = laser._resolvedLeftClickBeamLength;
                origin = laserProjectile.Center;
                direction = laserProjectile.velocity.SafeNormalize(Vector2.UnitX);
                passThroughWarning = laser._beamPassThroughWarning;
                return true;
            }

            return false;
        }

        public static float ResolveCurrentBeamLength(Player player)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile laserProjectile = Main.projectile[i];
                if (laserProjectile.active
                    && laserProjectile.owner == player.whoAmI
                    && laserProjectile.ModProjectile is HookshotLaser laser)
                {
                    return laser.ResolveBeamLengthForShot(player);
                }
            }

            return 0f;
        }

        public static Vector2 ResolveCurrentBeamEndpoint(
            Player player,
            Vector2 fallbackOrigin,
            Vector2 fallbackDirection,
            float fallbackRange,
            out float resolvedLength,
            out bool usedFallback,
            bool useRightClickLength = false)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile laserProjectile = Main.projectile[i];
                if (!laserProjectile.active
                    || laserProjectile.owner != player.whoAmI
                    || laserProjectile.ModProjectile is not HookshotLaser laser)
                    continue;

                // Re-resolve using the exact origin and direction supplied by
                // the firing path. The live laser can be one frame behind the
                // arm pose when the shot is created, so recalculating from its
                // cached aim can store an endpoint on a different path.
                laser.ResolveBeamLengthForShot(
                    player,
                    fallbackOrigin,
                    fallbackDirection,
                    useRightClickLength);
                if (laser.HasResolvedBeam)
                {
                    resolvedLength = laser.CurrentResolvedBeamLength;
                    usedFallback = false;
                    return laser.CurrentResolvedBeamEndpoint;
                }

                break;
            }

            Vector2 fallbackDirectionNormalized = fallbackDirection.SafeNormalize(Vector2.UnitX);
            Vector2 physicalHookEndpoint = player.Center
                + fallbackDirectionNormalized * Math.Max(0f, fallbackRange);
            resolvedLength = Math.Max(
                0f,
                Vector2.Dot(
                    physicalHookEndpoint - fallbackOrigin,
                    fallbackDirectionNormalized));
            usedFallback = true;
            return fallbackOrigin
                + fallbackDirectionNormalized * resolvedLength;
        }

        private bool _hitNPC;
        private bool _hitAnything;
        private bool _leftClickIndicatorHitNPC;
        private bool _leftClickIndicatorHitAnything;
        private float _lastPlatformDistance = float.PositiveInfinity;
        private int _lastPlatformTileX = -1;
        private int _lastPlatformTileY = -1;
        private Vector2 _lastIndicatorScreenPosition;
        private bool _hasLastIndicatorScreenPosition;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Hookshot Laser");
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = 4800;
        }

        public override void SetDefaults()
        {
            Projectile.width = 4;
            Projectile.height = 4;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.damage = 0;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = 2;
            Projectile.netImportant = true;
        }

        public override bool? CanCutTiles() => false;
        public override bool? CanHitNPC(NPC target) => false;
        public override bool CanHitPvp(Player target) => false;
        public override bool MinionContactDamage() => false;

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(BeamLength);
            writer.Write(_resolvedBeamLength);
            writer.Write(_resolvedLeftClickBeamLength);
            writer.Write(_resolvedRightClickBeamLength);
            writer.Write(_beamPassThroughWarning);
            writer.Write(_hasResolvedBeam);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            BeamLength = reader.ReadSingle();
            _resolvedBeamLength = reader.ReadSingle();
            _resolvedLeftClickBeamLength = reader.ReadSingle();
            _resolvedRightClickBeamLength = reader.ReadSingle();
            _beamPassThroughWarning = reader.ReadBoolean();
            _hasResolvedBeam = reader.ReadBoolean();
        }

        public override void OnSpawn(IEntitySource source)
        {
            _resolvedBeamLength = 0f;
            _resolvedLeftClickBeamLength = 0f;
            _resolvedRightClickBeamLength = 0f;
            _beamPassThroughWarning = false;
            _hasResolvedBeam = false;
        }

        public override void AI()
        {
            Player player = Main.player[Projectile.owner];

            if (HookshotPlayer.IsSinglePlayerSettingsPaused)
            {
                // Keep the laser alive without refreshing its aim or hitscan.
                // Drawing continues during the Settings pause, so the cached
                // cursor indicator remains visible at its last position.
                Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
                return;
            }

            // Determine which shared hookshot item the player is holding.
            HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
            BaseHookshotItem heldHookshot = player.HeldItem?.ModItem as BaseHookshotItem;

            if (heldHookshot == null)
            {
                Projectile.Kill();
                return;
            }

            // Kill if an actual hook projectile is deployed
            bool hasActiveHook = HookshotHelper.HasActiveHookshotProjectile(player);
            if (hasActiveHook)
            {
                Projectile.Kill();
                return;
            }

            // Keep alive while conditions are met
            Projectile.timeLeft = 2;

            // Perform hitscan using the same muzzle, aim, and 12x12 footprint
            // used by the fired hook projectile.
            float leftClickLength = ResolveBeamHitscan(
                player,
                heldHookshot,
                hookshotPlayer,
                ignorePlatforms: false);
            // The second pass intentionally ignores platforms for the
            // middle-click beam. Preserve the first pass for the normal
            // cursor indicator so an overhead platform detected by left click
            // is not erased by the pass-through scan.
            _leftClickIndicatorHitNPC = _hitNPC;
            _leftClickIndicatorHitAnything = _hitAnything;
            float rightClickLength = ResolveBeamHitscan(
                player,
                heldHookshot,
                hookshotPlayer,
                ignorePlatforms: true);
            StoreResolvedBeamLengths(leftClickLength, rightClickLength, useRightClickLengthForDisplay: true);
            _hasResolvedBeam = true;
            // Never let smoothing draw the beam beyond a newly detected tile.
            // It still eases outward when the path becomes clear.
            BeamLength = rightClickLength < BeamLength
                ? rightClickLength
                : MathHelper.Lerp(BeamLength, rightClickLength, BeamLengthChangeFactor);
        }

        private float ResolveBeamLengthForShot(
            Player player,
            Vector2? firingOrigin = null,
            Vector2? firingDirection = null,
            bool useRightClickLength = false)
        {
            HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
            BaseHookshotItem heldHookshot = player.HeldItem?.ModItem as BaseHookshotItem;
            if (heldHookshot == null)
                return BeamLength;

            float leftClickLength = ResolveBeamHitscan(
                player,
                heldHookshot,
                hookshotPlayer,
                firingOrigin,
                firingDirection,
                ignorePlatforms: false);
            float rightClickLength = ResolveBeamHitscan(
                player,
                heldHookshot,
                hookshotPlayer,
                firingOrigin,
                firingDirection,
                ignorePlatforms: true);
            StoreResolvedBeamLengths(
                leftClickLength,
                rightClickLength,
                useRightClickLengthForDisplay: useRightClickLength);
            _hasResolvedBeam = true;
            BeamLength = useRightClickLength ? rightClickLength : leftClickLength;
            return useRightClickLength ? rightClickLength : leftClickLength;
        }

        private void StoreResolvedBeamLengths(
            float leftClickLength,
            float rightClickLength,
            bool useRightClickLengthForDisplay)
        {
            _resolvedLeftClickBeamLength = Math.Max(0f, leftClickLength);
            _resolvedRightClickBeamLength = Math.Max(
                _resolvedLeftClickBeamLength,
                rightClickLength);
            _beamPassThroughWarning = _resolvedRightClickBeamLength
                > _resolvedLeftClickBeamLength + PassThroughWarningThreshold;
            _resolvedBeamLength = useRightClickLengthForDisplay
                ? _resolvedRightClickBeamLength
                : _resolvedLeftClickBeamLength;

            if (EnablePassThroughDiagnostics
                && Main.GameUpdateCount % 30 == 0
                && _lastPassThroughDiagnosticFrame != Main.GameUpdateCount)
            {
                _lastPassThroughDiagnosticFrame = Main.GameUpdateCount;
                string platformDistance = float.IsPositiveInfinity(_lastPlatformDistance)
                    ? "none"
                    : _lastPlatformDistance.ToString("F1");
                SariaDebug.LogSilent(
                    "HookshotLaserPassThrough",
                    $"leftLength={_resolvedLeftClickBeamLength:F1} " +
                    $"rightLength={_resolvedRightClickBeamLength:F1} " +
                    $"warning={_beamPassThroughWarning} " +
                    $"platformDistance={platformDistance} " +
                    $"platformTile=({_lastPlatformTileX},{_lastPlatformTileY})");
            }
        }

        private float ResolveBeamHitscan(
            Player player,
            BaseHookshotItem heldHookshot,
            HookshotPlayer hookshotPlayer,
            Vector2? firingOrigin = null,
            Vector2? firingDirection = null,
            bool ignorePlatforms = false)
        {
            // Keep the aiming light at the same muzzle position used by the
            // arm-mounted body and the fired hook projectile.
            Projectile.Center = firingOrigin ?? HookshotArmLayer.GetVisualMuzzlePosition(
                player,
                hookshotPlayer.syncedArmRotation,
                HookshotArmLayer.DefaultBodyHalfLength);

            // Aim toward mouse (only owner knows mouse position).
            if (firingDirection.HasValue)
            {
                Projectile.velocity = firingDirection.Value.SafeNormalize(Vector2.UnitX);
            }
            else if (Projectile.owner == Main.myPlayer)
            {
                Vector2 aimWorld = hookshotPlayer.IsHookshotCameraPanActive
                    ? hookshotPlayer.GetClampedHookshotAimWorld()
                    : Main.MouseWorld;
                Vector2 aim = (aimWorld - Projectile.Center).SafeNormalize(Vector2.UnitX);
                if (aim.HasNaNs() || aim == Vector2.Zero)
                    aim = Vector2.UnitX * player.direction;

                if (aim != Projectile.velocity)
                {
                    Projectile.velocity = aim;
                    Projectile.netUpdate = true;
                }
            }

            if (Projectile.velocity == Vector2.Zero)
                Projectile.velocity = Vector2.UnitX * player.direction;

            Projectile.velocity = Vector2.Normalize(Projectile.velocity);
            Projectile.rotation = Projectile.velocity.ToRotation();
            return PerformBeamHitscan(
                player,
                GetMaxBeamDistanceFromMuzzle(player, heldHookshot),
                ignorePlatforms);
        }

        private float GetMaxBeamDistanceFromMuzzle(
            Player player,
            BaseHookshotItem heldHookshot)
        {
            Vector2 direction = Projectile.velocity.SafeNormalize(Vector2.UnitX);

            // The hook's range is measured from its player-centered firing
            // origin, while the laser is rendered from the visual muzzle.
            // Project the physical maximum endpoint onto the laser direction
            // so both visuals reach the same point.
            Vector2 physicalHookEndpoint = player.Center
                + direction * Math.Max(0f, heldHookshot.CameraRange);
            return Math.Max(
                0f,
                Vector2.Dot(
                    physicalHookEndpoint - Projectile.Center,
                    direction));
        }

        private float PerformBeamHitscan(Player player, float maxRange, bool ignorePlatforms)
        {
            Vector2 origin = Projectile.Center;
            Vector2 dir = Projectile.velocity;

            // 1. Solid tile detection via a swept hitbox scan.
            // LaserScan returns distances from sample rays. Filtering those
            // distances afterward can discard a real hit when an angled ray
            // lands on a tile boundary. Walking the actual projectile-sized
            // footprint honors slopes and half-blocks through Terraria's
            // collision code and ignores liquid-only cells.
            float tileHitDist = ScanForSolidTiles(origin, dir, maxRange);

            if (EnableCollisionDiagnostics && Main.GameUpdateCount % 30 == 0
                && _lastCollisionDiagnosticFrame != Main.GameUpdateCount)
            {
                _lastCollisionDiagnosticFrame = Main.GameUpdateCount;
                Vector2 diagnosticPoint = origin + dir * Math.Max(0f, tileHitDist - 6f);
                int tileX = (int)(diagnosticPoint.X / 16f);
                int tileY = (int)(diagnosticPoint.Y / 16f);
                SariaDebug.LogSilent(
                    "HookshotLaser",
                    $"solidScan hit={tileHitDist < maxRange - 1f} distance={tileHitDist:F1} max={maxRange:F1} tile=({tileX},{tileY}) direction=({dir.X:F3},{dir.Y:F3})");
            }

            // Forgiveness: the hookshot is a fast 12×12 projectile with extraUpdates=2,
            // so it can clip past tile edges the precise ray detects. Push the hit
            // point forward slightly to match actual hookshot behavior.
            tileHitDist = Math.Min(tileHitDist + 6f, maxRange);

            float bestDist = tileHitDist;
            _hitNPC = false;
            _hitAnything = tileHitDist < maxRange - 1f;

            // 2. Platform detection via a swept hook-sized footprint.
            float platformDist = bestDist;
            int platformTileX = -1;
            int platformTileY = -1;
            if (!ignorePlatforms)
            {
                platformDist = ScanForPlatforms(
                    origin,
                    dir,
                    bestDist,
                    out platformTileX,
                    out platformTileY);
                _lastPlatformDistance = platformDist < bestDist
                    ? platformDist
                    : float.PositiveInfinity;
                _lastPlatformTileX = platformDist < bestDist ? platformTileX : -1;
                _lastPlatformTileY = platformDist < bestDist ? platformTileY : -1;
            }
            if (!ignorePlatforms && platformDist < bestDist)
            {
                bestDist = platformDist;
                _hitAnything = true;
            }

            // 3. NPC hitbox detection via ray-AABB
            float npcDist = ScanForNPCs(origin, dir, bestDist);
            if (npcDist < bestDist)
            {
                bestDist = npcDist;
                _hitNPC = true;
                _hitAnything = true;
            }

            return bestDist;
        }

        private static float ScanForSolidTiles(Vector2 origin, Vector2 dir, float maxRange)
        {
            Vector2 halfSize = new Vector2(HookshotCollisionWidth / 2f);

            // The 4px step is smaller than the hook's 12px footprint, so
            // consecutive checks overlap instead of leaving diagonal gaps.
            for (float distance = SolidScanStartDistance;
                distance <= maxRange;
                distance += SolidScanStep)
            {
                Vector2 hitboxTopLeft = origin + dir * distance - halfSize;
                if (Collision.SolidCollision(
                    hitboxTopLeft,
                    (int)HookshotCollisionWidth,
                    (int)HookshotCollisionWidth,
                    false))
                {
                    // Return just before the first overlapping sample. The
                    // existing six-pixel forgiveness below then places the
                    // visual endpoint near the actual hook collision point.
                    return Math.Max(SolidScanStartDistance, distance - SolidScanStep);
                }
            }

            return maxRange;
        }

        private static float ScanForPlatforms(
            Vector2 origin,
            Vector2 dir,
            float maxDist,
            out int hitTileX,
            out int hitTileY)
        {
            hitTileX = -1;
            hitTileY = -1;

            // The hookshot grabs platforms from any direction. Sample the
            // swept 12x12 footprint at the same 4px interval as the solid
            // scan, then test the actual occupied pixels of each platform.
            for (float distance = SolidScanStartDistance;
                distance <= maxDist;
                distance += SolidScanStep)
            {
                Vector2 probeCenter = origin + dir * distance;
                if (TryFindOverlappingPlatform(
                    probeCenter,
                    out hitTileX,
                    out hitTileY))
                {
                    return Math.Max(
                        SolidScanStartDistance,
                        distance - SolidScanStep);
                }
            }

            return maxDist;
        }

        private static bool TryFindOverlappingPlatform(
            Vector2 hookCenter,
            out int hitTileX,
            out int hitTileY)
        {
            hitTileX = -1;
            hitTileY = -1;

            float halfWidth = HookshotCollisionWidth / 2f;
            int minTileX = (int)Math.Floor((hookCenter.X - halfWidth) / 16f);
            int maxTileX = (int)Math.Floor((hookCenter.X + halfWidth - 0.001f) / 16f);
            int minTileY = (int)Math.Floor((hookCenter.Y - halfWidth) / 16f);
            int maxTileY = (int)Math.Floor((hookCenter.Y + halfWidth - 0.001f) / 16f);

            for (int tileX = minTileX; tileX <= maxTileX; tileX++)
            {
                for (int tileY = minTileY; tileY <= maxTileY; tileY++)
                {
                    if (tileX < 0 || tileX >= Main.maxTilesX
                        || tileY < 0 || tileY >= Main.maxTilesY)
                    {
                        continue;
                    }

                    Tile tile = Main.tile[tileX, tileY];
                    if (!IsPlatformTile(tile)
                        || !DoesHookshotOverlapTilePixels(tile, tileX, tileY, hookCenter))
                    {
                        continue;
                    }

                    hitTileX = tileX;
                    hitTileY = tileY;
                    return true;
                }
            }

            return false;
        }

        private static bool IsPlatformTile(Tile tile)
        {
            return tile.HasTile
                && !tile.IsActuated
                && (TileID.Sets.Platforms[tile.TileType]
                    || Main.tileSolidTop[tile.TileType]);
        }

        private static bool DoesHookshotOverlapTilePixels(
            Tile tile,
            int tileX,
            int tileY,
            Vector2 hookCenter)
        {
            float hookLeft = hookCenter.X - HookshotCollisionWidth / 2f;
            float hookRight = hookCenter.X + HookshotCollisionWidth / 2f;
            float hookTop = hookCenter.Y - HookshotCollisionWidth / 2f;
            float hookBottom = hookCenter.Y + HookshotCollisionWidth / 2f;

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

        private static float ScanForNPCs(Vector2 origin, Vector2 dir, float maxDist)
        {
            float closest = maxDist;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || npc.friendly || npc.dontTakeDamage || npc.immortal)
                    continue;

                float roughDist = Vector2.Distance(origin, npc.Center);
                if (roughDist > maxDist + 200f)
                    continue;

                float hitDist = RayAABBIntersect(origin, dir, npc.Hitbox);
                if (hitDist >= 0f && hitDist < closest)
                    closest = hitDist;
            }

            return closest;
        }

        private static float RayAABBIntersect(Vector2 origin, Vector2 dir, Rectangle aabb)
        {
            float tMin = float.NegativeInfinity;
            float tMax = float.PositiveInfinity;

            if (Math.Abs(dir.X) < 1e-8f)
            {
                if (origin.X < aabb.Left || origin.X > aabb.Right)
                    return -1f;
            }
            else
            {
                float invD = 1f / dir.X;
                float t1 = (aabb.Left - origin.X) * invD;
                float t2 = (aabb.Right - origin.X) * invD;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                tMin = Math.Max(tMin, t1);
                tMax = Math.Min(tMax, t2);
                if (tMin > tMax) return -1f;
            }

            if (Math.Abs(dir.Y) < 1e-8f)
            {
                if (origin.Y < aabb.Top || origin.Y > aabb.Bottom)
                    return -1f;
            }
            else
            {
                float invD = 1f / dir.Y;
                float t1 = (aabb.Top - origin.Y) * invD;
                float t2 = (aabb.Bottom - origin.Y) * invD;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                tMin = Math.Max(tMin, t1);
                tMax = Math.Min(tMax, t2);
                if (tMin > tMax) return -1f;
            }

            if (tMax < 0f) return -1f;
            return tMin >= 0f ? tMin : 0f;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            // Only the owner sees the cursor indicator
            if (Main.myPlayer != Projectile.owner)
                return false;

            // Draw at the live cursor during normal play. The Settings menu pauses
            // projectile AI but still runs drawing, so retain the last position while
            // the single-player world is paused. Inventory and multiplayer remain live.
            Player player = Main.player[Projectile.owner];
            HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
            bool showHookshotBeam = hookshotPlayer.IsHookshotCameraPanActive;
            bool indicatorHitAnything = showHookshotBeam
                ? _hitAnything
                : _leftClickIndicatorHitAnything;
            bool indicatorHitNPC = showHookshotBeam
                ? _hitNPC
                : _leftClickIndicatorHitNPC;
            float displayBeamLength = _hasResolvedBeam
                ? _resolvedRightClickBeamLength
                : BeamLength;
            float leftClickBeamLength = _hasResolvedBeam
                ? Math.Min(_resolvedLeftClickBeamLength, displayBeamLength)
                : displayBeamLength;
            bool showPassThroughWarning = _hasResolvedBeam
                && _beamPassThroughWarning
                && displayBeamLength > leftClickBeamLength + PassThroughWarningThreshold;
            Vector2 beamEndScreen = Projectile.Center - Main.screenPosition;

            if (!indicatorHitAnything && !showHookshotBeam)
                return false;

            if (showHookshotBeam && displayBeamLength > 0.1f)
            {
                Vector2 beamStart = Projectile.Center - Main.screenPosition;
                beamEndScreen = beamStart + Projectile.velocity * displayBeamLength;
                Vector2 normalBeamEnd = beamStart
                    + Projectile.velocity * Math.Min(leftClickBeamLength, displayBeamLength);
                float warningFlicker = showPassThroughWarning
                    ? 0.5f + 0.5f * (float)Math.Sin(
                        (float)Main.GameUpdateCount * PassThroughWarningFlickerSpeed)
                    : 0f;
                Color outerBeamColor = new Color(255, 35, 35, 190);
                Color innerBeamColor = new Color(255, 180, 180, 235);
                if (showPassThroughWarning)
                {
                    outerBeamColor = new Color(
                        255,
                        (byte)(35f + 40f * warningFlicker),
                        (byte)(115f + 55f * warningFlicker),
                        (byte)(175f + 55f * warningFlicker));
                    innerBeamColor = new Color(
                        255,
                        (byte)(140f + 50f * warningFlicker),
                        (byte)(195f + 35f * warningFlicker),
                        (byte)(220f + 30f * warningFlicker));
                }
                DrawLine(
                    TextureAssets.MagicPixel.Value,
                    beamStart,
                    beamEndScreen,
                    outerBeamColor,
                    6f);
                DrawLine(
                    TextureAssets.MagicPixel.Value,
                    beamStart,
                    beamEndScreen,
                    innerBeamColor,
                    2f);

                if (showPassThroughWarning)
                {
                    Color tailOuterColor = new Color(
                        255,
                        (byte)(65f + 50f * warningFlicker),
                        (byte)(155f + 50f * warningFlicker),
                        (byte)(195f + 45f * warningFlicker));
                    Color tailInnerColor = new Color(
                        255,
                        (byte)(180f + 40f * warningFlicker),
                        (byte)(215f + 20f * warningFlicker),
                        (byte)(235f + 20f * warningFlicker));
                    DrawLine(
                        TextureAssets.MagicPixel.Value,
                        normalBeamEnd,
                        beamEndScreen,
                        tailOuterColor,
                        6f);
                    DrawLine(
                        TextureAssets.MagicPixel.Value,
                        normalBeamEnd,
                        beamEndScreen,
                        tailInnerColor,
                        2f);
                }

                Texture2D endpointTexture = ModContent.Request<Texture2D>(
                    "SariaMod/Items/Bands/HookshotDot").Value;
                Color endpointColor = Color.White;
                if (showPassThroughWarning)
                {
                    endpointColor = new Color(
                        255,
                        (byte)(140f + 50f * warningFlicker),
                        (byte)(195f + 35f * warningFlicker),
                        (byte)(220f + 30f * warningFlicker));
                }
                Main.spriteBatch.Draw(
                    endpointTexture,
                    beamEndScreen,
                    null,
                    endpointColor,
                    0f,
                    new Vector2(endpointTexture.Width / 2f, endpointTexture.Height / 2f),
                    0.55f,
                    SpriteEffects.None,
                    0f);
            }

            if (!HookshotPlayer.IsSinglePlayerSettingsPaused || !_hasLastIndicatorScreenPosition)
            {
                if (showHookshotBeam)
                {
                    if (displayBeamLength > 0.1f)
                    {
                        Vector2 beamDirection = Projectile.velocity.SafeNormalize(Vector2.UnitX);
                        Texture2D markerTexture = ModContent.Request<Texture2D>(
                            "SariaMod/Items/Bands/HookshotDot").Value;
                        float markerRadius = Math.Max(markerTexture.Width, markerTexture.Height) * 0.5f;
                        float endpointRadius = markerRadius * 0.55f;
                        Vector2 aimWorld = hookshotPlayer.GetClampedHookshotAimWorld();
                        float aimDistance = Vector2.Dot(
                            aimWorld - player.Center,
                            beamDirection);
                        float markerDistance = MathHelper.Clamp(
                            aimDistance,
                            0f,
                            displayBeamLength);
                        float markerCenterDistance = Math.Min(
                            markerDistance,
                            Math.Max(
                                0f,
                                displayBeamLength + endpointRadius - markerRadius));
                        Vector2 markerCenter = Projectile.Center
                            + beamDirection * markerCenterDistance;
                        _lastIndicatorScreenPosition = markerCenter - Main.screenPosition;
                    }
                    else
                    {
                        _lastIndicatorScreenPosition = hookshotPlayer.GetClampedHookshotAimWorld()
                            - Main.screenPosition;
                    }
                }
                else
                {
                    _lastIndicatorScreenPosition = Main.MouseScreen;
                }
                _hasLastIndicatorScreenPosition = true;
            }

            // HookshotMark for NPCs, HookshotDot for tiles/platforms.
            Vector2 drawScreen = _lastIndicatorScreenPosition;
            string path = indicatorHitNPC ? "SariaMod/Items/Bands/HookshotMark" : "SariaMod/Items/Bands/HookshotDot";
            Texture2D tex = ModContent.Request<Texture2D>(path).Value;
            if (tex != null)
            {
                Vector2 origin = new Vector2(tex.Width / 2f, tex.Height / 2f);
                Main.spriteBatch.Draw(tex, drawScreen, null, Color.White, 0f, origin, 1f, SpriteEffects.None, 0f);
            }

            return false;
        }

        private static void DrawLine(Texture2D pixel, Vector2 start, Vector2 end, Color color, float width)
        {
            Vector2 segment = end - start;
            if (segment.LengthSquared() <= 0.01f)
                return;

            Main.spriteBatch.Draw(
                pixel,
                start,
                new Rectangle(0, 0, 1, 1),
                color,
                segment.ToRotation(),
                new Vector2(0f, 0.5f),
                new Vector2(segment.Length(), width),
                SpriteEffects.None,
                0f);
        }
    }
}
