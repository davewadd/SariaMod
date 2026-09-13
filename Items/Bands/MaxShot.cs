using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Bands
{
    /// <summary>
    /// MAXSHOT - Third-tier hookshot
    /// 180-block range, 200 combat damage, launches enemies upward
    /// </summary>
    public class MaxShot : BaseHookshotItem
    {
        protected override string DisplayNameText => "MaxShot";
        protected override string TooltipText =>
            "[c/FF4500:~~~ MAXIMUM HOOKSHOT ~~~]\n" +
            "\n" +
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
            "[c/FFA500:Launches enemies upward on successful dash!]\n" +
            "\n" +
            "[c/AAAAAA:300 block range | 200 damage | Restores flight time]";
        protected override int ProjectileType => ModContent.ProjectileType<MaxShotProjectile>();
        protected override float MaxRange => HookshotConfig.MaxShotRange;
        protected override int BaseDamage => 200;
        protected override int SellPriceGold => 3;
        protected override int Rarity => ItemRarityID.Red;

        public override void AddRecipes()
        {
        }
    }

    /// <summary>
    /// MaxShot projectile - 300-block range, launches enemies upward on success
    /// </summary>
    public class MaxShotProjectile : BaseHookshotProjectile
    {
        protected override float MaxRange => HookshotConfig.MaxShotRange;
        protected override int TimeoutFrames => 720;
        protected override int CombatDamage => 200;
        protected override int DashHitboxType => ModContent.ProjectileType<MaxShotDashHitbox>();
        protected override string BodyTexturePath => "SariaMod/Items/Bands/MaxShotBody";
        protected override bool LaunchEnemyOnSuccess => true;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("MaxShot");
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = 7200;
        }
    }

    /// <summary>
    /// MaxShot dash hitbox
    /// </summary>
    public class MaxShotDashHitbox : BaseHookshotDashHitbox
    {
        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("MaxShot Dash");
        }
    }
}
