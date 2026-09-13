using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Items.Sapphire;

namespace SariaMod.Dusts
{
    internal sealed class WaterBallAirBubbleDust : ModDust
    {
        public override string Texture => "SariaMod/Dusts/BubbleDust";

        public override void OnSpawn(Dust dust)
        {
            dust.velocity *= 0.2f;
            dust.noGravity = true;
            dust.noLight = false;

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

            float lightStrength = dust.scale * 0.15f;
            Lighting.AddLight(
                dust.position,
                0.1f * lightStrength,
                0.2f * lightStrength,
                0.4f * lightStrength);

            float radius = 4f * dust.scale;
            Vector2 topEdge = dust.position - new Vector2(0f, radius);
            Rectangle bubbleHitbox = new Rectangle(
                (int)(topEdge.X - 1f),
                (int)(topEdge.Y - 1f),
                2,
                2);
            bool inWaterBall = WaterBall.IsInsideAnyWaterBall(bubbleHitbox);
            bool inTileLiquid = Collision.WetCollision(topEdge, 1, 1);
            if (!inWaterBall && !inTileLiquid)
            {
                dust.active = false;
                return false;
            }

            dust.scale *= 0.997f;
            if (dust.scale < 0.3f)
                dust.active = false;

            return false;
        }
    }
}
