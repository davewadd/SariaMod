using Terraria;
using Terraria.ModLoader;

namespace SariaMod.NPCs
{
    public sealed class VeilNPC : GlobalNPC
    {
        public override bool InstancePerEntity => true;

        private int waterPulseCooldown;
        private bool appliedLavaImmunity;
        private bool previousLavaImmunity;

        public override void ResetEffects(NPC npc)
        {
            if (waterPulseCooldown > 0)
                waterPulseCooldown--;
            if (appliedLavaImmunity)
            {
                npc.lavaImmune = previousLavaImmunity;
                appliedLavaImmunity = false;
            }
        }

        internal bool TryReceiveWaterPulse()
        {
            if (waterPulseCooldown > 0) return false;
            waterPulseCooldown = 30;
            return true;
        }

        internal void ApplyLavaImmunity(NPC npc)
        {
            if (!appliedLavaImmunity)
                previousLavaImmunity = npc.lavaImmune;
            npc.lavaImmune = true;
            appliedLavaImmunity = true;
        }
    }
}
