using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public class TestingStaff : ModItem
    {
        public override string Texture => "SariaMod/Items/Staffs/TestingStaff";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Testing Staff");
            Tooltip.SetDefault(MiscUtilities.ColorMessage(
                "Left-click to fire the selected test projectile\nRight-click to open or close the projectile menu",
                new Color(0, 200, 250, 200)));
            ItemID.Sets.GamepadWholeScreenUseRange[Item.type] = true; // This lets the player target anywhere on the whole screen while using a controller.
            ItemID.Sets.LockOnIgnoresCollision[Item.type] = true;
        }

        public override void SetDefaults()
        {
            Item.knockBack = 13f;
            Item.mana = 0;
            Item.width = 32;
            Item.height = 32;
            base.Item.useTime = (base.Item.useAnimation = 10);
            Item.useStyle = 1;
            Item.value = Item.sellPrice(0, 30, 0, 0);
            Item.rare = ItemRarityID.Cyan;
            Item.autoReuse = true;
            // These below are needed for a minion weapon
            Item.noMelee = true;
            Item.damage = 80;
            Item.DamageType = DamageClass.Summon;
            Item.shootSpeed = TestingStaffUISystem.SelectedShootSpeed;
            Item.shoot = TestingStaffUISystem.SelectedProjectileType;
            Item.buffTime = 20;
        }

        public override void Update(ref float gravity, ref float maxFallSpeed)
        {
            Lighting.AddLight(Item.Center, Color.SeaShell.ToVector3() * 2f);
        }

        public override bool AltFunctionUse(Player player) => true;

        public override void ModifyWeaponDamage(Player player, ref StatModifier damage)
        {
            int selectedDamage = TestingStaffUISystem.GetDamage(player.Fairy());
            damage.Base += selectedDamage - Item.damage;
        }

        public override bool CanUseItem(Player player)
        {
            bool openingMenu = player.altFunctionUse == 2;
            Item.autoReuse = !openingMenu
                && TestingStaffUISystem.SelectedProjectileIndex != 19
                && TestingStaffUISystem.SelectedProjectileIndex != 20
                && TestingStaffUISystem.SelectedProjectileIndex != TestingStaffUISystem.TestSariaIndex
                && TestingStaffUISystem.SelectedProjectileIndex != TestingStaffUISystem.TileAreaIndex
                && TestingStaffUISystem.GetProjectileName(TestingStaffUISystem.SelectedProjectileIndex) != nameof(LocatorLoop);
            Item.mana = 0;

            // Right-click is a real item use so UseItem reliably receives the toggle.
            // Auto-reuse is disabled for this mode to produce one toggle per press.
            if (openingMenu)
            {
                Item.shoot = ProjectileID.None;
                return base.CanUseItem(player);
            }

            Item.shoot = TestingStaffUISystem.SelectedProjectileType;
            Item.shootSpeed = TestingStaffUISystem.SelectedShootSpeed;

            // Clicking any part of the testing menu should operate the menu, not fire
            // the staff underneath it.
            if (Main.myPlayer == player.whoAmI && TestingStaffUISystem.IsMouseOverPanel())
                return false;

            return base.CanUseItem(player);
        }

        public override bool? UseItem(Player player)
        {
            if (Main.dedServ || Main.myPlayer != player.whoAmI)
                return true;

            if (player.altFunctionUse == 2)
                TestingStaffUISystem.ToggleUI();

            return true;
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position,
                                   Vector2 velocity, int type, int damage, float knockback)
        {
            if (player.altFunctionUse == 2 || Main.myPlayer != player.whoAmI)
                return false;

            int projectileType = TestingStaffUISystem.SelectedProjectileType;
            if (TestingStaffSceneOptions.Visible)
            {
                PsychicFieldNetworking.RequestStaffScene(Main.MouseWorld, TestingStaffSceneOptions.Water,
                    TestingStaffSceneOptions.Fields, TestingStaffSceneOptions.Rova, TestingStaffFieldOptions.Spirits,
                    TestingStaffFieldOptions.Team, TestingStaffFieldOptions.Spacing, TestingStaffUISystem.SelectedDamage);
                return false;
            }
            if (TestingStaffUISystem.SelectedProjectileIndex == TestingStaffUISystem.TestSariaIndex)
            {
                // One test Saria per click, owned by the player chosen in the options panel.
                TestSariaNetworking.RequestSpawn(Main.MouseWorld, TestingStaffSariaOptions.Mode,
                    TestingStaffSariaOptions.AttachedPlayer);
                return false;
            }
            if (TestingStaffUISystem.SelectedProjectileIndex == TestingStaffUISystem.TileAreaIndex)
            {
                // Not a projectile: each use turns the area around the player on or off.
                TestingStaffTileArea.Toggle(TestingStaffUISystem.SelectedDamage);
                return false;
            }
            if (TestingStaffUISystem.SelectedProjectileIndex == 19)
            {
                PsychicFieldNetworking.RequestStaffFields(Main.MouseWorld, TestingStaffUISystem.SelectedSpawnCount,
                    TestingStaffFieldOptions.Spirits, TestingStaffFieldOptions.Team, TestingStaffFieldOptions.Spacing,
                    TestingStaffUISystem.SelectedDamage);
                return false;
            }
            float shootSpeed = TestingStaffUISystem.SelectedShootSpeed;
            if (!EruptionProjectileLimitGlobal.CanSpawn(player.whoAmI, projectileType))
                return false;

            Vector2 spawnPosition;
            Vector2 shotVelocity;
            if (shootSpeed <= 0f || projectileType == ModContent.ProjectileType<Psychic>()
                || projectileType == ModContent.ProjectileType<SlowedPsychic>()
                || projectileType == ModContent.ProjectileType<OldPsychic>())
            {
                spawnPosition = Main.MouseWorld;
                shotVelocity = Vector2.Zero;
            }
            else
            {
                spawnPosition = position;
                Vector2 direction = Main.MouseWorld - spawnPosition;
                if (direction.LengthSquared() <= 0.0001f)
                    direction = new Vector2(player.direction, 0f);
                else
                    direction.Normalize();

                shotVelocity = direction * shootSpeed;
            }

            TestingStaffUISystem.GetSpawnAI(player, projectileType, out float ai0, out float ai1);
            bool loopPreview = TestingStaffUISystem.GetProjectileName(TestingStaffUISystem.SelectedProjectileIndex) == nameof(LocatorLoop);
            if (loopPreview)
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile previous = Main.projectile[i];
                    if (previous.active && previous.owner == player.whoAmI && previous.type == projectileType)
                        previous.Kill();
                }
                Vector2 orbitCenter = Main.MouseWorld;
                spawnPosition = orbitCenter + Vector2.UnitX * LocatorLoop.OrbitRadius;
                shotVelocity = Vector2.Zero;
                ai0 = orbitCenter.X;
                ai1 = orbitCenter.Y;
            }
            if (projectileType == ModContent.ProjectileType<BarrierTestBolt>())
                TestingStaffUISystem.GetBarrierTestShotMotion(player, TestingStaffUISystem.SelectedProjectileIndex,
                    shootSpeed, Main.MouseWorld, position, out spawnPosition, out shotVelocity);
            int projectileDamage = loopPreview || projectileType == ModContent.ProjectileType<SlowedPsychic>()
                || projectileType == ModContent.ProjectileType<OldPsychic>()
                ? 0 : projectileType == ModContent.ProjectileType<IceBurst>()
                ? IceBurst.FixedDamage
                : damage;
            int spawnCount = TestingStaffUISystem.GetSpawnCount(player.Fairy());
            if (projectileType == ModContent.ProjectileType<LocatorPellet>())
            {
                PsychicPelletAuthority.RequestStaff(player, spawnPosition, shotVelocity, projectileDamage, knockback, spawnCount);
                return false;
            }
            if (Main.netMode == NetmodeID.MultiplayerClient
                && projectileType == ModContent.ProjectileType<BarrierTestBolt>())
            {
                TestingStaffBarrierNetworking.SendSpawnRequest(player, spawnPosition, shotVelocity,
                    projectileDamage, knockback, ai0 == 1f, spawnCount);
                return false;
            }
            spawnCount = TestingStaffUISystem.GetAvailableSpawnCount(spawnCount);
            for (int shot = 0; shot < spawnCount; shot++)
            {
                if (!EruptionProjectileLimitGlobal.CanSpawn(player.whoAmI, projectileType)) break;
                int projectileIndex = Projectile.NewProjectile(source, spawnPosition, shotVelocity, projectileType,
                    projectileDamage, knockback, player.whoAmI, ai0, ai1);
                if (projectileIndex < 0 || projectileIndex >= Main.maxProjectiles || !Main.projectile[projectileIndex].active)
                    break;
                Main.projectile[projectileIndex].originalDamage = projectileDamage;
            }

            return false;
        }
    }
}
