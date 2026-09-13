using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Utilities;
using System;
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

namespace SariaMod.Items.Bands
{
    /// <summary>
    /// Base class for Hookshot and Longshot items
    /// Override the abstract properties to define differences
    /// </summary>
    public abstract class BaseHookshotItem : ModItem
    {
        // ===== ABSTRACT PROPERTIES - Override these in derived classes =====
        protected abstract string DisplayNameText { get; }
        protected abstract string TooltipText { get; }
        protected abstract int ProjectileType { get; }
        protected abstract int BaseDamage { get; }
        protected abstract int SellPriceGold { get; }
        protected abstract int Rarity { get; }
        protected abstract float MaxRange { get; }

        public float CameraRange => MaxRange;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault(DisplayNameText);
            Tooltip.SetDefault(TooltipText);
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.useTime = 10;
            Item.useAnimation = 10;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.shootSpeed = 28f;
            Item.shoot = ProjectileType;
            Item.value = Item.sellPrice(0, SellPriceGold, 0, 0);
            Item.rare = Rarity;
            Item.damage = BaseDamage;
            Item.DamageType = DamageClass.Melee;
            Item.knockBack = 4f;
            Item.noMelee = true;
            Item.noUseGraphic = true;
            Item.autoReuse = false;
        }


        public override bool AltFunctionUse(Player player) => true;

        public override bool CanUseItem(Player player)
        {
            // Can't use if player is incapacitated
            if (player.dead || player.frozen || player.stoned || player.webbed || player.noItems || player.CCed)
                return false;

            return player.ownedProjectileCounts[ProjectileType] < 1;
        }

        public override void HoldItem(Player player)
        {
            HookshotPlayer modPlayer = player.GetModPlayer<HookshotPlayer>();

            // Check if player is incapacitated - can't use items at all
            // This covers frozen, stoned, webbed, cursed, and any mod that sets these flags
            bool isIncapacitated = player.dead || player.frozen || player.stoned ||
                                   player.webbed || player.noItems || player.CCed;

            if (isIncapacitated)
            {
                // ACTIVELY disable the composite arm - just skipping SetCompositeArmFront doesn't reset it
                player.SetCompositeArmFront(false, Player.CompositeArmStretchAmount.Full, 0f);

                // LOCK the player direction - don't let them flip to cursor while incapacitated
                // Use the synced direction to maintain the direction they were facing
                player.direction = modPlayer.syncedDirection;

                // If we were holding before, send sync to notify other clients we stopped
                if (modPlayer.isHoldingHookshot && Main.myPlayer == player.whoAmI && Main.netMode != NetmodeID.SinglePlayer)
                {
                    modPlayer.isHoldingHookshot = false;
                    modPlayer.hasActiveHookForArm = false;
                    modPlayer.SendArmSync(); // Tell other clients to stop showing the arm
                }
                modPlayer.isHoldingHookshot = false;
                return;
            }

            modPlayer.isHoldingHookshot = true;

            if (Main.myPlayer != player.whoAmI)
                return;

            if (!modPlayer.wasHoldingHookshot)
            {
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Hookshotset") with { Volume = 0.8f }, player.Center);
                HookshotSyncMessage.SendSound(HookshotSoundType.Set, player.Center, player.whoAmI);
            }

            // Once a hook is deployed, the projectile controls the player's
            // facing direction. Do not publish a new mouse-derived direction
            // while the player is being pulled or the hook is retracting.
            // Otherwise observers can receive a direction that conflicts with
            // the forced hookshot direction.
            if (HookshotHelper.HasActiveHookshotProjectile(player))
                return;

            if (Main.MouseWorld.X > player.Center.X)
                player.direction = 1;
            else
                player.direction = -1;

            // Store the direction for syncing and for locking when incapacitated
            modPlayer.syncedDirection = player.direction;

            Vector2 toMouse = Main.MouseWorld - player.MountedCenter;
            float rotation = toMouse.ToRotation();

            modPlayer.syncedArmRotation = rotation;
            player.SetCompositeArmFront(true, Player.CompositeArmStretchAmount.Full, rotation - MathHelper.PiOver2);

            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                modPlayer.SendArmSync();
            }
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            bool isCombatMode = player.altFunctionUse == 2;

            HookshotPlayer hookshotPlayer = player.GetModPlayer<HookshotPlayer>();
            float armRotation = hookshotPlayer.syncedArmRotation;
            Vector2 firingPosition = HookshotArmLayer.GetVisualMuzzlePosition(
                player,
                armRotation,
                HookshotArmLayer.DefaultBodyHalfLength);

            if (hookshotPlayer.IsHookshotCameraPanActive)
            {
                Vector2 aimWorld = hookshotPlayer.GetClampedHookshotAimWorld();
                velocity = (aimWorld - firingPosition).SafeNormalize(Vector2.UnitX) * velocity.Length();
            }
            else if (Main.myPlayer == player.whoAmI)
            {
                velocity = (Main.MouseWorld - firingPosition).SafeNormalize(Vector2.UnitX) * velocity.Length();
            }

            // Resolve the same current laser endpoint for both click modes.
            // The resolver refreshes the raw hitscan result before the projectile
            // is created, so a smoothed preview value is never captured.
            Vector2 firedLaserEndpoint = HookshotLaser.ResolveCurrentBeamEndpoint(
                player,
                firingPosition,
                velocity.SafeNormalize(Vector2.UnitX),
                MaxRange,
                out float firedLaserLength,
                out bool usedLaserFallback,
                useRightClickLength: isCombatMode);
            int proj = Projectile.NewProjectile(source, player.Center, velocity, type, damage, knockback, player.whoAmI);
            if (proj >= 0 && proj < Main.maxProjectiles)
            {
                Main.projectile[proj].localAI[1] = isCombatMode ? 1f : 0f;

                if (Main.projectile[proj].ModProjectile is BaseHookshotProjectile hookProjectile)
                {
                    hookProjectile.SetVisualLaunchOffset(firingPosition - player.Center);
                    hookProjectile.SetFiredLaserEndpoint(firedLaserEndpoint, firedLaserLength);
                }
            }

            if (HookshotConfig.EnableTileSnapDiagnostics)
            {
                Vector2 firingDirection = velocity.SafeNormalize(Vector2.UnitX);
                Vector2 physicalMaxEndpoint = player.Center + firingDirection * MaxRange;
                float endpointDelta = Vector2.Dot(
                    firedLaserEndpoint - physicalMaxEndpoint,
                    firingDirection);
                SariaDebug.LogSilent(
                    "HookshotEndpoint",
                    $"path=Item mode={(isCombatMode ? "Combat" : "Grapple")} " +
                    $"origin=({firingPosition.X:F1},{firingPosition.Y:F1}) " +
                    $"direction=({firingDirection.X:F3},{firingDirection.Y:F3}) " +
                    $"configuredRange={MaxRange:F1} resolvedRange={firedLaserLength:F1} " +
                    $"hookSpawn=({player.Center.X:F1},{player.Center.Y:F1}) " +
                    $"physicalMax=({physicalMaxEndpoint.X:F1},{physicalMaxEndpoint.Y:F1}) " +
                    $"endpointDelta={endpointDelta:F1} " +
                    $"endpoint=({firedLaserEndpoint.X:F1},{firedLaserEndpoint.Y:F1}) " +
                    $"fallback={usedLaserFallback}");
            }

            return false;
        }

    }
}
