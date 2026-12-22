using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Buffs
{
    /// <summary>
    /// Cooldown for the immunity of Saria's electric dash. The dash itself still works
    /// while it is active, only without the protection at its start and in a crash.
    /// </summary>
    public class ElectricDashDeBuff : ModBuff
    {
        public override string Texture => "SariaMod/Buffs/DashDeBuff2";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Electric Dash Cooldown");
            Description.SetDefault("The immunity of Saria's electric dash is recharging");
            Main.debuff[Type] = true;
            Main.pvpBuff[Type] = false;
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = false;
        }
    }
}
