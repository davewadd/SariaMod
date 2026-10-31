using System;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod
{
    public class FairyHealShardPlayer : ModPlayer
    {
        public bool HealShardEquipped;

        public override void ResetEffects()
        {
            HealShardEquipped = false;
        }

        public override void UpdateDead()
        {
            HealShardEquipped = false;
        }

        public override bool PreKill(double damage, int hitDirection, bool pvp,
            ref bool playSound, ref bool genGore, ref PlayerDeathReason damageSource)
        {
            if (!HealShardEquipped || Player.dead)
                return true;

            // PreKill runs after damage is applied, preserving the full hit and its normal effects.
            Player.statLife = Math.Max(1, Player.statLifeMax2 / 2 + 1);
            playSound = false;
            genGore = false;

            if (!Main.dedServ)
                SoundEngine.PlaySound(new SoundStyle("SariaMod/Sounds/Healpulse"), Player.Center);

            return false;
        }
    }
}
