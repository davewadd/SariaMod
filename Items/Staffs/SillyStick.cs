using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Testing tool: using it instantly kills the user in a burst of confetti.
    // Made for checking what happens when the player dies in the middle of
    // something (for example a pellet volley still in flight, see
    // Learning/Performance/PsychicPelletSwarmPieceA20261031.txt).
    // It is a real death under the character's normal rules, Hardcore and
    // Mediumcore included (the user's choice). Crafted from nothing, anywhere.
    // Dying while holding it plays the King's Dinner death lines
    // (FairyPlayers/FairyPlayer.cs, Kill).
    // SillyStick.png is TestingStaff.png with its colours hue-shifted by 240 degrees.
    public class SillyStick : ModItem
    {
        public override string Texture => "SariaMod/Items/Staffs/SillyStick";

        private const int ConfettiFan = 12, ConfettiRing = 16;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Silly Stick");
            Tooltip.SetDefault(MiscUtilities.ColorMessage(
                "Way too silly to survive\nUse it to instantly die in a burst of confetti",
                new Color(255, 105, 180, 200)));
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.useTime = Item.useAnimation = 20;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.UseSound = SoundID.Item11;
            Item.noMelee = true;
            Item.autoReuse = false;
            Item.shoot = ProjectileID.ConfettiGun;
            Item.shootSpeed = 8f;
            Item.rare = ItemRarityID.Pink;
            Item.value = 0;
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position,
                                   Vector2 velocity, int type, int damage, float knockback)
        {
            if (Main.myPlayer != player.whoAmI || player.dead)
                return false;

            // Vanilla confetti shots: harmless (no damage), synced, and they make
            // their own confetti bits on every player's screen.
            for (int i = 0; i < ConfettiFan; i++)
                Projectile.NewProjectile(source, position, velocity.RotatedByRandom(.45f) * Main.rand.NextFloat(.6f, 1.3f),
                    ProjectileID.ConfettiGun, 0, 0f, player.whoAmI);
            for (int i = 0; i < ConfettiRing; i++)
                Projectile.NewProjectile(source, player.Center,
                    (MathHelper.TwoPi * i / ConfettiRing).ToRotationVector2() * Main.rand.NextFloat(3f, 6f),
                    ProjectileID.ConfettiGun, 0, 0f, player.whoAmI);

            // KillMe on the owner's game sends the death to the server in multiplayer.
            player.KillMe(PlayerDeathReason.ByCustomReason(player.name + " got way too silly."), 9999.0, player.direction);
            return false;
        }

        // No ingredients and no crafting station: craftable anywhere.
        public override void AddRecipes() => CreateRecipe().Register();
    }
}
