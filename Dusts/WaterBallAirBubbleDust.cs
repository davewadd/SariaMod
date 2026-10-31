using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Dusts
{
    internal class WaterBallAirBubbleDust : ModDust
    {
        public override string Texture => "SariaMod/Dusts/BubbleDust";
        protected virtual float LiquidScaleDecay => 0.997f;

        public override void OnSpawn(Dust dust)
        {
            dust.velocity *= 0.2f;
            dust.noGravity = true;
            dust.noLight = true;

            float sizeRoll = Main.rand.NextFloat();
            if (sizeRoll < 0.6f)
                dust.scale = Main.rand.NextFloat(0.5f, 0.8f);
            else if (sizeRoll < 0.9f)
                dust.scale = Main.rand.NextFloat(0.8f, 1.2f);
            else
                dust.scale = Main.rand.NextFloat(1.2f, 1.6f);

            dust.alpha = 70;
        }

        public override bool Update(Dust dust)
        {
            dust.position += dust.velocity;
            dust.rotation += dust.velocity.X * 0.1f;

            float radius = 4f * dust.scale;
            Vector2 topEdge = dust.position - new Vector2(0f, radius);
            if (!Collision.WetCollision(topEdge, 1, 1))
            {
                dust.active = false;
                return false;
            }

            dust.scale *= LiquidScaleDecay;
            if (dust.scale < 0.3f)
                dust.active = false;

            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor)
        {
            int brightest = System.Math.Max(lightColor.R, System.Math.Max(lightColor.G, lightColor.B));
            // A faint blue-gray floor keeps the bubble itself readable in
            // darkness without adding light to the surrounding world.
            float lift = 1f + 0.18f * (1f - brightest / 255f);
            Color tint = new Color(
                System.Math.Clamp((int)(lightColor.R * lift), 55, 255),
                System.Math.Clamp((int)(lightColor.G * lift), 70, 255),
                System.Math.Clamp((int)(lightColor.B * lift), 85, 255),
                255);
            return tint * MathHelper.Clamp(1f - dust.alpha / 255f, 0f, 1f);
        }
    }
}
