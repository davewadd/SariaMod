using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Buffs
{
    /// <summary>
    /// Cooldown of Saria's electric dash. It starts when the dash has ended, in whatever way.
    /// </summary>
    public class ElectricDashDeBuff : ModBuff
    {
        public override string Texture => "SariaMod/Buffs/DashDeBuff2";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Electric Dash Cooldown");
            Description.SetDefault("Saria's electric dash is recharging");
            Main.debuff[Type] = true;
            Main.pvpBuff[Type] = false;
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = false;
        }
    }
}
