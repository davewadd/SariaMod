using Microsoft.Xna.Framework;
using SariaMod.Items.zPearls;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod;
using SariaMod.Items.zTalking;
namespace SariaMod.Items.Strange
{
    public class HealBall : ModItem
    {
        public int RightClickTimer;
        public bool RightClickShort;
        public bool RightCharging;
        internal const int RightHoldThresholdTicks = 15;
        private bool wasRightClickShortLastFrame;
        private bool hasUntargetedThisHold; // Track if we've cleared targeting when crossing threshold

        internal void ResetRightClickState()
        {
            RightClickTimer = 0;
            RightClickShort = false;
            RightCharging = false;
            wasRightClickShortLastFrame = false;
            hasUntargetedThisHold = false;
        }

        // Using the HealBall only turns the player towards the cursor when it throws
        // the ball to summon Saria. Once she is out, the item still swings but the
        // player keeps facing the same way (on a rope, turning also changes sides).
        private static bool usingWithSariaOut;

        public override void Load()
        {
            On.Terraria.Player.ItemCheck_Shoot += ShootWithoutTurning;
            On.Terraria.Player.ChangeDir += ChangeDirUnlessSariaOut;
        }

        private static void ShootWithoutTurning(On.Terraria.Player.orig_ItemCheck_Shoot orig,
            Player self, int i, Item sItem, int weaponDamage)
        {
            usingWithSariaOut = sItem.ModItem is HealBall
                && self.GetModPlayer<FairyPlayer>().TryGetOwnedSaria(out _, out _);
            try
            {
                orig(self, i, sItem, weaponDamage);
            }
            finally
            {
                usingWithSariaOut = false;
            }
        }

        private static void ChangeDirUnlessSariaOut(On.Terraria.Player.orig_ChangeDir orig, Player self, int dir)
        {
            if (!usingWithSariaOut)
                orig(self, dir);
        }

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("HealBall");
            Tooltip.SetDefault(MiscUtilities.ColorMessage("Calls on Saria, the Champion of Foresight!", new Color(135, 206, 180)) + "\n" + MiscUtilities.ColorMessage("Uses 3 minion slots. With fewer slots, Saria stays in her first form and cannot attack.", new Color(50, 200, 250)) + "\n" + MiscUtilities.ColorMessage("Saria will level up as you battle with her!", new Color(0, 200, 250, 200)) + "\n " + MiscUtilities.ColorMessage("As she levels up, she learns new attacks and gives added buffs depending on what biome she is in", new Color(0, 200, 250, 200)) + "\n" + MiscUtilities.ColorMessage("Left Click to change available forms, Hold left to start a charged attack!", new Color(0, 20, 250, 200)) + "\n " + MiscUtilities.ColorMessage("You must hold the Pokeball for Saria to target enemies!", new Color(0, 20, 250, 200)));
            ItemID.Sets.GamepadWholeScreenUseRange[Item.type] = true;
            ItemID.Sets.LockOnIgnoresCollision[Item.type] = true;
        }
        public override void SetDefaults()
        {
            Item.knockBack = 13f;
            Item.width = 32;
            Item.height = 32;
            base.Item.useTime = (base.Item.useAnimation = 10);
            Item.useStyle = 1;
            Item.value = Item.sellPrice(0, 0, 0, 0);
            Item.rare = ItemRarityID.Master;
            Item.shootSpeed = 8;
            Item.noUseGraphic = true;
            Item.channel = true;
            // These below are needed for a minion weapon
            Item.noMelee = true;
            Item.DamageType = DamageClass.Summon;
            // No buffTime because otherwise the item tooltip would say something like "1 minute duration"
            Item.shoot = ModContent.ProjectileType<Transform>();
        }
        public override void HoldItem(Player player)
        {
            // LinkCable owns minion targeting on every simulation peer. Keep
            // the server's replicated target clear without letting it read
            // any observing client's mouse state below.
            FairyPlayer fairyPlayer = player.GetModPlayer<FairyPlayer>();
            if (fairyPlayer.LinkCable)
            {
                fairyPlayer.ClearMinionAttackTargetAndSync();
            }

            if (Main.myPlayer != player.whoAmI)
            {
                ResetRightClickState();
                return;
            }

            // Link Cable input is captured by FairyPlayer.SetControls, which still runs
            // while frozen, webbed, stoned, or otherwise blocked from using this item.
            if (fairyPlayer.HealBallMouseInputBlocked || fairyPlayer.LinkCable
                || (fairyPlayer.TryGetOwnedSaria(out Saria heldSaria, out _) && heldSaria.IsSummonWeakened))
            {
                ResetRightClickState();
                return;
            }

            // Link Cable returned above and uses FairyPlayer's CC-independent gesture
            // tracker. This state machine remains for normal minion targeting only.
            RightClickShort = false;
            RightCharging = false;

            // Track right mouse button
            if (Main.mouseRight)
            {
                RightClickTimer++;

                // Leave an existing target untouched while the input is undecided.
                // This preserves the same-enemy toggle when the button is released.

                // Z-Target begins once the press crosses the shared hold window.
                if (RightClickTimer > RightHoldThresholdTicks)
                {
                    RightCharging = true;

                    // Clear minion target exactly once when crossing the hold threshold.
                    if (!hasUntargetedThisHold)
                    {
                        fairyPlayer.ClearMinionAttackTargetAndSync();
                        hasUntargetedThisHold = true;
                    }
                }
                // While in the click window, do not set any target yet. Wait for release.
            }
            else
            {
                // Right mouse released - check if it was a short click (Targeting Window)
                if (RightClickTimer >= 1 && RightClickTimer <= RightHoldThresholdTicks)
                {
                    RightClickShort = true;
                }

                // Reset timer and flags on release
                RightClickTimer = 0;
                hasUntargetedThisHold = false;
            }

            // Update the flag for RightClickShort from the previous frame
            wasRightClickShortLastFrame = RightClickShort;
        }

        public override void Update(ref float gravity, ref float maxFallSpeed)
        {
            Lighting.AddLight(Item.Center, Color.LightPink.ToVector3() * 2f);

            // Reset state when item is on the ground (not being held)
            ResetRightClickState();
        }
        public override bool CanUseItem(Player player)
        {
            if (player.Fairy().HealBallMouseInputBlocked || player.GetModPlayer<SariaElectricDashPlayer>().IsDashing)
                return false;
            // Left click still opens the shared form/dialogue menu when weak.
            if (player.altFunctionUse == 2
                && player.Fairy().TryGetOwnedSaria(out Saria saria, out _) && saria.IsSummonWeakened)
                return false;
            if (player.GetModPlayer<FairyPlayer>().LinkCableControlActive)
                return false;

            if (player.HasBuff(ModContent.BuffType<SariaBuff>()) && !SariaUISystem.IsDialogueActive)
            {
                return true;
            }
            if (player.ownedProjectileCounts[ModContent.ProjectileType<HealBallProjectile>()] > 0f || player.ownedProjectileCounts[ModContent.ProjectileType<HealBallProjectile2>()] > 0f || player.ownedProjectileCounts[ModContent.ProjectileType<ReturnBall>()] > 0f)
            {
                return false;
            }
            else if (!(player.HasBuff(ModContent.BuffType<SariaBuff>())))
            {
                return true;
            }
            return false;
        }
        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            if (player.Fairy().HealBallMouseInputBlocked)
                return false;
            // A weak left click is handled by Saria's menu timer, without a charge projectile.
            if (player.Fairy().TryGetOwnedSaria(out Saria saria, out _) && saria.IsSummonWeakened)
                return false;
            if (player.GetModPlayer<FairyPlayer>().LinkCableControlActive)
                return false;

            // This is needed so the buff that keeps your minion alive and allows you to despawn it properly applies
            int owner = player.whoAmI;
            // Saria.CountRealSarias: Testing Staff test Sarias do not count.
            int realSarias = Saria.CountRealSarias(player);
            if (player.altFunctionUse != 2 && realSarias <= 0)
            {
                if (player.direction == -1)
                {
                    Projectile.NewProjectile(Item.GetSource_FromThis(), position.X + 0, position.Y + 0, velocity.X, velocity.Y, ModContent.ProjectileType<HealBallProjectile>(), damage, 0f, player.whoAmI);
                }
                else if (player.direction == 1)
                {
                    Projectile.NewProjectile(Item.GetSource_FromThis(), position.X + 0, position.Y + 0, velocity.X, velocity.Y, ModContent.ProjectileType<HealBallProjectile>(), damage, 0f, player.whoAmI);
                }
            }
            else if (player.altFunctionUse != 2 && realSarias > 0)
            {
                for (int i = 0; i < 1000; i++)
                {
                    if (Main.projectile[i].active && Main.projectile[i].ModProjectile is Saria modProjectile && ((Main.projectile[i].owner == owner))
                        && !modProjectile.IsTestSaria)
                    {
                        if (modProjectile.ChangeForm <= 0)
                        {
                            Projectile.NewProjectile(Item.GetSource_FromThis(), position.X + 0, position.Y + 0, 0, 0, ModContent.ProjectileType<Transform>(), damage, 0f, player.whoAmI);
                        }
                    }
                }
            }
            return false;
        }
        public override bool AltFunctionUse(Player player)
        {
            if (player.Fairy().HealBallMouseInputBlocked)
                return false;
            // Disable NPC targeting entirely while LinkCable is active — right-click
            // is used for marker placement in that mode, not combat targeting.
            if (player.GetModPlayer<FairyPlayer>().LinkCable)
                return false;

            // Only allow right-click (alt function) targeting if RightClickShort is true
            if (!RightClickShort)
                return false;

            return true;
        }
        public override void AddRecipes()
        {
            {
                Recipe recipe = CreateRecipe();
                recipe.AddIngredient(ItemID.Glass, 3);
                recipe.AddRecipeGroup("IronBar", 3);
                recipe.AddIngredient(ItemID.ManaCrystal, 3);
                recipe.AddIngredient(ModContent.ItemType<XpPearl>(), 3);
                recipe.AddTile(ModContent.TileType<Tiles.StrangeBookcase>());
                recipe.Register();
            }
        }
    }
}
