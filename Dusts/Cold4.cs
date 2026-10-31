using System;
using Terraria;
using Terraria.ModLoader;
namespace SariaMod.Dusts
{
    public class Cold4 : ModDust
    {
        public override void OnSpawn(Dust dust)
        {
            dust.velocity *= 0.2f;
            dust.noGravity = true;
            dust.noLight = false; // Allow light emission
            dust.scale *= 1f;
            dust.alpha = 0;
        }
        public override bool Update(Dust dust)
        {
            dust.position += dust.velocity;
            dust.rotation += dust.velocity.X * 0.15f;
            dust.scale *= 1.01f;
            dust.alpha++;
            
            // Dampen Y velocity to prevent drifting too far vertically
            dust.velocity.Y *= 0.95f;
            // Also slightly dampen X for more stationary feel
            dust.velocity.X *= 0.98f;
            
            if (dust.alpha >= 300)
            {
                dust.active = false;
            }
            
            if (dust.scale < 0.5f)
            {
                dust.active = false;
            }

            if (dust.active && !dust.noLight)
            {
                // Visual size keeps growing, but the light stays subtle and
                // smoothly approaches zero before the 300-tick retirement.
                float remaining = Math.Clamp((300f - dust.alpha) / 300f, 0f, 1f);
                float fade = remaining * remaining * (3f - 2f * remaining);
                float lightScale = Math.Min(dust.scale, 1f);
                float whiteHint = 0.06f * lightScale;
                Lighting.AddLight(dust.position, whiteHint * fade,
                    (whiteHint + 0.01f) * fade, 0.08f * lightScale * fade);
            }
            return false;
        }
    }
}
