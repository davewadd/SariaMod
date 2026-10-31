using SariaMod.Items.Bands;
using SariaMod.Items.Emerald; // For Shards
using SariaMod.Items.Strange;
using SariaMod.Items.zBookcases; // For notes
using SariaMod.Items.zDinner; // For KingsDinner
using SariaMod.Items.zPearls;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SariaMod
{
    // This class contains recipes that are suspected to be for testing/debugging purposes.
    // The user intends to remove this class before publishing.
    public class TestItemRecipes : ModSystem
    {
        public override void AddRecipes()
        {
            // Hookshot
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<HookShot>());
                recipe.Register();
            }

            // Longshot
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<Longshot>());
                recipe.Register();
            }

            // MaxShot, free test recipe
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<MaxShot>());
                recipe.Register();
            }

            // Warden's Armor, free test recipe
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<WardensArmor>());
                recipe.Register();
            }

            // Placeable Shadow Orb, free test recipe
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<PlaceableShadowOrb>());
                recipe.Register();
            }

            // BirdieRattle
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<BirdieRattle>());
                recipe.AddIngredient(ItemID.Feather, 5);
                recipe.Register();
            }

            // CalmingCandle
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<CalmingCandle>(), 1);
                recipe.Register();
            }

            // ReajCandle
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<ReajCandle>(), 1);
                recipe.Register();
            }

            // RainOcarina
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<RainOcarina>());
                recipe.Register();
            }

            // PaperNote
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<PaperNote>(), 1);
                recipe.Register();
            }

            // XPStaffNote
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<XPStaffNote>(), 1);
                recipe.Register();
            }

            // KingsDinner
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<KingsDinner>());
                recipe.Register();
            }

            // TMForget
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<TMForget>(), 5);
                recipe.Register();
            }

            // TMEmpower
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<TMEmpower>());
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<OcarinaOfTime>());
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<OasisOcarina>());
                recipe.Register();
            }
            // FairyScarf
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<FairyScarf>());
                recipe.Register();
            }

            // HealShard
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<HealShard>());
                recipe.Register();
            }

            // DerpyRod
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<Items.Strange.DerpyRod>());
                recipe.Register();
            }

            // FeelingRod
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<Items.Strange.FeelingRod>());
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<Items.Strange.TestingStaff>());
                recipe.Register();
            }
            // PearlWood
            {
                Recipe recipe = Recipe.Create(ItemID.Pearlwood, 100);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.MagicConch, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.SandBlock, 100);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.ScarabBomb, 100);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.DrillContainmentUnit, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.LifeCrystal, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.LifeFruit, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.TargetDummy, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.TitaniumMask, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.TitaniumBreastplate, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.TitaniumLeggings, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.BetsyWings, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.WorldGlobe, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.TreeGlobe, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.YoyoBag, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<PotionPouch>(), 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<AlchemistsBandolier>(), 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<PhilosophersSatchel>(), 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<HealBall>(), 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<CharmOfSummoning>(), 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.GoldenFishingRod, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.MasterBait, 10);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.CellPhone, 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ItemID.BorealWoodBed, 1);
                recipe.Register();
            }
            // Free recipes for every playable Saria music box.
            Recipe.Create(ModContent.ItemType<Items.ForestMusicBox>()).Register();
            Recipe.Create(ModContent.ItemType<Items.OtherworldSpacMusicBox>()).Register();
            Recipe.Create(ModContent.ItemType<Items.ShipwreckMusicBox>()).Register();
            Recipe.Create(ModContent.ItemType<Items.WorldMapMusicBox>()).Register();
            AddPouchUnlockedPotionRecipes();
        }

        private static void AddPouchUnlockedPotionRecipes()
        {
            NetworkText requirement = NetworkText.FromLiteral(
                "Have a potion pouch, bandolier, or satchel in your inventory or equipped");

            foreach (Item sample in ContentSamples.ItemsByType.Values)
            {
                if (!IsPotionRecipeOutput(sample))
                    continue;

                Recipe recipe = Recipe.Create(sample.type, 1);
                recipe.AddCondition(requirement, _ => HasPotionAccessory(Main.LocalPlayer));
                recipe.Register();
            }
        }

        private static bool IsPotionRecipeOutput(Item item)
        {
            if (item == null || item.type <= ItemID.None)
                return false;

            bool isFood = item.useStyle == ItemUseStyleID.EatFood
                || item.type < ItemID.Sets.IsFood.Length && ItemID.Sets.IsFood[item.type];
            if (isFood)
                return false;

            bool isDrinkWithBuff = item.useStyle == ItemUseStyleID.DrinkLiquid
                && item.buffType > 0
                && item.buffTime > 0;

            return item.potion || isDrinkWithBuff;
        }

        private static bool HasPotionAccessory(Player player)
        {
            if (player == null || !player.active)
                return false;

            if (HasPotionAccessory(player.inventory) || HasPotionAccessory(player.armor))
                return true;

            return player.whoAmI == Main.myPlayer
                && Main.mouseItem != null
                && Main.mouseItem.ModItem is PotionAccessoryBase;
        }

        private static bool HasPotionAccessory(Item[] items)
        {
            if (items == null)
                return false;

            foreach (Item item in items)
            {
                if (item?.ModItem is PotionAccessoryBase)
                    return true;
            }

            return false;
        }
    }
}

namespace SariaMod.Items.Sapphire
{
    internal static partial class SapphireColdStatus
    {
        static partial void IncludeTestIceAttacks(Projectile projectile, ref bool isIceAttack)
        {
            // Temporary cold test source. Removing TestItemRecipes.cs removes
            // this partial implementation, so the vanilla Javelin returns to normal.
            if (projectile.type == ProjectileID.JavelinFriendly)
            {
                isIceAttack = true;
            }
        }

        static partial void IncludeTestHardFreezeAttacks(Projectile projectile, ref bool startsHardFreeze)
        {
            // Keep the test Javelin's hard freeze in this removable file too.
            // The shared caller still excludes bosses before invoking this hook.
            if (projectile.type == ProjectileID.JavelinFriendly)
                startsHardFreeze = true;
        }
    }
}
