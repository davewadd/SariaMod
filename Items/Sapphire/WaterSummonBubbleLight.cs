using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterSummonBubbleLight
    {
        private static readonly Vector3[] colors = WaterSummonReefColors.RareColors;
        private readonly Vector3 color;
        private int age;
        private float intensity;

        private WaterSummonBubbleLight(Vector3 color) => this.color = color;

        internal static void TryAttach(Dust dust, Projectile source)
        {
            bool summon = source.ModProjectile is WaterSummon;
            if (!summon && Main.projectile.IndexInRange((int)source.ai[1]))
                summon = Main.projectile[(int)source.ai[1]]?.ModProjectile is WaterSummon;
            if (summon && dust.active && Main.rand.NextBool(24))
                dust.customData = new WaterSummonBubbleLight(colors[Main.rand.Next(colors.Length)]);
        }

        internal void Update(Dust dust)
        {
            age++;
            intensity = 0f;
            if (Main.dedServ || !WaterBallLiquidSystem.TryGetSummonField(dust.position, out _, out float depth)) return;
            float edgeFade = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((depth - 8f) / 72f, 0f, 1f));
            float fade = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(age / 16f, 0f, 1f))
                * MathHelper.Clamp(dust.scale / 1.4f, 0f, 1f);
            intensity = fade * edgeFade;
            Lighting.AddLight(dust.position, color * (0.65f * intensity));
        }

        internal Color GetColor(Color lightColor)
        {
            Vector3 lit = lightColor.ToVector3();
            float brightness = Math.Max(lit.X, Math.Max(lit.Y, lit.Z));
            return new Color(Vector3.Lerp(lit, color * Math.Max(0.65f, brightness), intensity * 0.8f)) { A = 2 };
        }
    }
}
