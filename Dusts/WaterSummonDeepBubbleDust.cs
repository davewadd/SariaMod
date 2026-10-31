using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Dusts
{
    internal sealed class WaterSummonDeepBubbleDust : ModDust
    {
        public override string Texture => "SariaMod/Dusts/BubbleDust";

        public override void OnSpawn(Dust dust)
        {
            dust.noGravity = true;
            dust.noLight = true;
            dust.alpha = 255;
        }

        public override bool Update(Dust dust)
        {
            if (dust.customData is not WaterSummonFieldLights.Accent accent || !accent.Active)
            { dust.active = false; return false; }
            WaterSummonField field = accent.Field;
            Projectile source = field.Projectile;
            float radius = WaterBall.HitboxRadius * source.scale;
            if (!source.active || !ReferenceEquals(source.ModProjectile, field)
                || !Main.projectile.IndexInRange(source.whoAmI) || !ReferenceEquals(Main.projectile[source.whoAmI], source)
                || radius <= 24f)
            { dust.active = false; return false; }

            dust.position = source.Center + accent.Offset;
            float extent = Math.Max(8f, new Vector2(dust.frame.Width, dust.frame.Height).Length() * 0.5f) * dust.scale;
            if (accent.Offset.Length() + extent > radius - 20f)
            { dust.active = false; return false; }
            float opacity = accent.Intensity * (field.IsExpiring ? field.ExpirationVisualOpacity : 1f);
            dust.alpha = (int)(255f * (1f - opacity));
            // The owning accent supplies native light and the clipped water
            // tint. The bubble shares its pulse without adding duplicate light.
            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor)
        {
            float opacity = 1f - dust.alpha / 255f;
            Color tint = dust.customData is WaterSummonFieldLights.Accent accent
                && (accent.Calm || accent.ReefColor != Vector3.Zero)
                ? new Color(accent.Color) : new Color(105, 165, 255);
            return Color.Lerp(new Color(160, 222, 255), tint, opacity) * (0.72f * opacity);
        }
    }
}
