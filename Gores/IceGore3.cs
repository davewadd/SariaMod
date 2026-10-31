using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Microsoft.Xna.Framework;
using System;
using Terraria.Utilities;
namespace SariaMod.Gores
{
    public class IceGore3 : ModGore
    {
        internal const int SetupLifetimeTicks = 300;
        internal const int MaxSetupProtectionTicks = 600;
        internal const int DescentFadeInTicks = 20;

        public override Color? GetAlpha(Gore gore, Color lightColor)
        {
            // Engine alpha also controls retirement. Hide only the rendered color,
            // including the draw before the first Update and the custom draw hook.
            float opacity = FrozenGoreSystem.GetIceGore3VisualOpacity(gore);
            if (opacity <= 0f || gore.alpha >= 255)
                return Color.Transparent;

            if (opacity >= 1f)
                return null;

            return lightColor * (opacity * (1f - gore.alpha / 255f));
        }

        public override bool Update(Gore gore)
        {
            if (gore.numFrames == 0)
            {
                gore.scale = 2f;
            }

            FrozenGoreSystem.ApplyIceGore3SetupLifetime(gore);
            float visualOpacity = FrozenGoreSystem.UpdateIceGore3VisualOpacity(gore);
            FrozenGoreSystem.RecordIceGore3Update(gore, visualOpacity);

            // --- Deterministic Randomization for Sway Amount ---
            if (gore.timeLeft <= 550)
            {
                int seed = (int)(gore.position.X * 1000) + (int)gore.position.Y;
                var seededRandom = new UnifiedRandom(seed);
                // INCREASE THIS RANGE for more side-to-side movement.
                float swayAmount = seededRandom.NextFloat(0.5f, 1.0f);
                // --- End of Deterministic Randomization ---
                if (gore.velocity.Y >= .9f)
                {
                    gore.velocity.Y = .5f;
                }
                float swaySpeed = 0.05f;
                float positionOffset = (float)Math.Sin(gore.position.X / 100f);
                gore.velocity.X = (float)Math.Sin(Main.timeForVisualEffects * swaySpeed + positionOffset) * swayAmount;
                gore.rotation += gore.velocity.X * 0.1f;
            }
                gore.scale -= 1f / 300f;
                float light = gore.scale * 0.5f * visualOpacity;
                if (light > 0f)
                {
                    FrozenGoreSystem.AddIceGoreLight(gore, gore.position, light);
                }
                return true;
        }
    }
}
