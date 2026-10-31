using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod
{
    internal sealed class StoredPower : InfoDisplay
    {
        public override string Texture => "SariaMod/UI/SariaInfoDisplay";

        public override void SetStaticDefaults() => InfoName.SetDefault("StoredPower");

        public override bool Active()
            => Main.LocalPlayer.ownedProjectileCounts[ModContent.ProjectileType<Saria>()] > 0;

        public override string DisplayValue() => $"{GetStoredPower(Main.LocalPlayer)} StoredPower";

        internal static int GetStoredPower(Player player)
            => player.Fairy().StoredPower;
    }
}
