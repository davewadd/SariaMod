using System;
using Terraria;

namespace SariaMod.Dusts
{
    internal sealed class SariaSneezeBubbleDust : WaterBallAirBubbleDust
    {
        // These bubbles finish at the surface rather than shrinking away
        // before a sneeze from deeper water can reach it.
        protected override float LiquidScaleDecay => 1f;

        public override bool Update(Dust dust)
        {
            dust.velocity.X *= 0.94f;
            dust.velocity.Y = Math.Max(-1.2f, dust.velocity.Y - 0.075f);
            return base.Update(dust);
        }
    }
}
