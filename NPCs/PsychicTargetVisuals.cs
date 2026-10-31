using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.NPCs
{
    public sealed class PsychicTargetVisuals : GlobalNPC
    {
        public override bool PreDraw(NPC npc, SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            PsychicVisualSystem.DrawBack(npc, screenPos);
            return true;
        }

        public override void DrawEffects(NPC npc, ref Color drawColor) => PsychicVisualSystem.Tint(npc, ref drawColor);
    }
}
