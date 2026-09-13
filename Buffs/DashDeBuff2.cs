using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Buffs
{
    /// <summary>
    /// Two-second immunity cooldown for a successful grapple-mode pierce pull.
    /// The pull and its reward projectile still activate while this buff is present.
    /// </summary>
    public class DashDeBuff2 : ModBuff
    {
        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Dash Cooldown");
            Description.SetDefault("Left-click pull immunity is recharging");
            Main.debuff[Type] = true;
            Main.pvpBuff[Type] = false;
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = false;
        }

        public override void Update(Player player, ref int buffIndex)
        {
            // Visual indicator could be added here if desired
        }
    }
}
