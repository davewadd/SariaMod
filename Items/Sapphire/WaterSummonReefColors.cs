using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Sapphire
{
    internal static class WaterSummonReefColors
    {
        internal static readonly Vector3[] RareColors = {
            new Vector3(0.50f, 1f, 0.65f),
            new Vector3(1f, 0.90f, 0.45f),
            new Vector3(1f, 0.50f, 0.45f)
        };

        internal static Color FoamColor(Color original, Vector2 local, float strength)
        {
            float time = (float)(Main.GameUpdateCount % 21600) / 60f;
            float angle = MathF.Atan2(local.Y, local.X);
            float edge = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((local.Length() - 17f) / 12f, 0f, 1f));
            float pinkArc = MathF.Pow(Math.Max(0f, MathF.Cos(angle - time * 0.37f)), 6f);
            float rareArc = MathF.Pow(Math.Max(0f, MathF.Cos(angle + time * 0.29f + 2.1f)), 10f);
            float rarePulse = MathF.Pow(0.5f + 0.5f * MathF.Sin(time * 0.55f), 4f);
            float palette = (time / 7f) % RareColors.Length;
            int index = (int)palette;
            Vector3 rare = Vector3.Lerp(RareColors[index], RareColors[(index + 1) % RareColors.Length],
                MathHelper.SmoothStep(0f, 1f, palette - index));
            Vector3 tint = Vector3.Lerp(Vector3.One, WaterSummonFieldLights.CalmColor, pinkArc * edge * strength);
            tint = Vector3.Lerp(tint, rare, rareArc * rarePulse * edge * strength * 0.85f);
            return new Color(original.R / 255f * tint.X, original.G / 255f * tint.Y,
                original.B / 255f * tint.Z, original.A / 255f);
        }

        internal static void EmitCoreLight(Projectile core, float blueStrength)
        {
            Vector3 blue = Color.DarkBlue.ToVector3() * blueStrength;
            if (WaterBallLiquidSystem.TryGetSummonField(core.Center, out WaterSummonField field, out _))
            {
                float pulse = field.AccentLights.CenterIntensity;
                blue *= 1f - MathHelper.Clamp(pulse * 1.35f, 0f, 0.9f);
            }
            Lighting.AddLight(core.Center, blue);
        }
    }
}
