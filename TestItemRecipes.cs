using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Bands; 
using SariaMod.Items.zPearls; 
using SariaMod.Items.Amber; // Potentially needed
using SariaMod.Items.zBookcases; // For notes
using SariaMod.Items.zDinner; // For KingsDinner
using SariaMod.Items.Emerald; // For Shards
using SariaMod.Items.Strange;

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
                Recipe recipe = Recipe.Create(ModContent.ItemType<HealBall>(), 1);
                recipe.Register();
            }
            {
                Recipe recipe = Recipe.Create(ModContent.ItemType<CharmOfSummoning>(), 1);
                recipe.Register();
            }
        }
    }
}

namespace SariaMod.Items.Sapphire
{
    internal static partial class SapphireColdStatus
    {
        static partial void IncludeTestIceAttacks(Projectile projectile, ref bool isIceAttack)
        {
            // Temporary Chilled-only test source. Removing TestItemRecipes.cs removes
            // this partial implementation, so the vanilla Javelin returns to normal.
            if (projectile.type == ProjectileID.JavelinFriendly)
            {
                isIceAttack = true;
            }
        }
    }
}
