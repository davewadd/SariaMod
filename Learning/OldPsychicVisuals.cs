using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Performance;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    internal sealed class OldPsychicVisuals
    {
        private readonly LocatorShimmerVisuals core = new() { DrawTail = false, DrawRings = false };
        private readonly PsychicShimmerDust.PatternHandle orbit = PsychicShimmerDust.CreatePatternHandle();
        private readonly PsychicShimmerDust.PatternHandle diamond = PsychicShimmerDust.CreatePatternHandle();

        internal static float Envelope(int age)
        {
            if (age < OldPsychic.FormationTicks) return MathHelper.SmoothStep(0.05f, 1f, age / (float)OldPsychic.FormationTicks);
            if (age < OldPsychic.FormationTicks + OldPsychic.HoldTicks) return 1f;
            if (age < OldPsychic.BurstTick)
                return MathHelper.SmoothStep(1f, 0.04f, (age - OldPsychic.FormationTicks - OldPsychic.HoldTicks) / (float)OldPsychic.ImplosionTicks);
            return MathHelper.Lerp(0.12f, 1.3f, MathHelper.Clamp((age - OldPsychic.BurstTick) / 20f, 0f, 1f));
        }

        internal void Update(Projectile projectile, int age, Vector2 size)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorRingUpdate);
            float envelope = GetEnvelope(projectile, age);
            float opacity = GetOpacity(projectile, age);
            projectile.scale = MathHelper.Clamp(Math.Min(size.X, size.Y) / 48f, 0.65f, 2f) * envelope;
            projectile.alpha = (int)(255f * (1f - opacity));
            core.Update(projectile);
            Vector2 radii = (size * 0.5f + new Vector2(18f)) * envelope;
            PsychicShimmerDust.UpdatePsychicOrbit(orbit, projectile, radii, age, opacity);
            if (age < OldPsychic.BurstTick || projectile.ModProjectile is OldPsychic { IsEmptyCast: true })
                PsychicShimmerDust.UpdateLocatorRing(diamond, projectile,
                    Math.Max(12f, Math.Min(size.X, size.Y) * 0.25f + 9f) * envelope, -age * 0.025f,
                    age % PsychicShimmerDust.Lifetime, Color.HotPink * (0.6f * opacity));
            else PsychicShimmerDust.RetirePattern(diamond);
        }

        internal void Draw(Projectile projectile, int age, Vector2 size)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            DrawVisuals(projectile, age, size, TextureAssets.MagicPixel.Value,
                ModContent.Request<Texture2D>("SariaMod/Dusts/PsychicShimmerDust").Value);
        }

        internal void DrawVisuals(Projectile projectile, int age, Vector2 size, Texture2D pixel, Texture2D shimmer)
        {
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorRingDraw);
            float opacity = GetOpacity(projectile, age);
            float pulse = 0.97f + 0.03f * MathF.Sin(age * MathHelper.TwoPi / 72f);
            Vector2 radii = (size * 0.5f + new Vector2(18f)) * GetEnvelope(projectile, age) * pulse;
            Vector2 center = projectile.Center - Main.screenPosition;
            for (int layer = 0; layer < 3; layer++)
            {
                float expansion = (age + layer * 24) % 72 / 72f;
                float scale = layer == 0 ? 0.56f : layer == 1 ? 0.8f : 1f + expansion * 0.16f;
                float angle = age * (layer == 0 ? -0.018f : 0.025f) + layer * MathHelper.Pi / 6f;
                Color color = layer == 0 ? Color.DarkMagenta : layer == 1 ? Color.DeepPink : Color.HotPink;
                DrawHexagon(pixel, center, radii * scale, angle, color * opacity,
                    layer == 0 ? 1.5f : 2f, layer == 2 ? 1f - expansion * 0.4f : 1f);
            }
            core.DrawVisuals(projectile, pixel, shimmer);
        }

        private static void DrawHexagon(Texture2D pixel, Vector2 center, Vector2 radii, float angle, Color tint, float width, float strength)
        {
            for (int i = 0; i < 6; i++)
            {
                Vector2 a = center + (angle + MathHelper.TwoPi * i / 6f).ToRotationVector2() * radii;
                Vector2 b = center + (angle + MathHelper.TwoPi * (i + 1) / 6f).ToRotationVector2() * radii;
                Vector2 delta = b - a;
                Color glow = tint * (0.22f * strength); glow.A = 0;
                Main.spriteBatch.Draw(pixel, a, new Rectangle(0, 0, 1, 1), glow, delta.ToRotation(), new Vector2(0f, 0.5f),
                    new Vector2(delta.Length(), width * 4f), SpriteEffects.None, 0f);
                Main.spriteBatch.Draw(pixel, a, new Rectangle(0, 0, 1, 1), tint * strength, delta.ToRotation(), new Vector2(0f, 0.5f),
                    new Vector2(delta.Length(), width), SpriteEffects.None, 0f);
            }
        }
        private static float GetEnvelope(Projectile projectile, int age)
            => projectile.ModProjectile is OldPsychic { IsEmptyCast: true }
                ? MathHelper.SmoothStep(0.05f, 1f, MathHelper.Clamp(age / (float)OldPsychic.FormationTicks, 0f, 1f))
                : Envelope(age);

        private static float GetOpacity(Projectile projectile, int age)
        {
            int fadeStart = projectile.ModProjectile is OldPsychic { IsEmptyCast: true } psychic
                ? psychic.FadeStart : OldPsychic.BurstTick;
            return fadeStart < 0 ? 1f : MathHelper.Clamp(1f - (age - fadeStart) / (float)OldPsychic.FadeTicks, 0f, 1f);
        }
        internal void Clear()
        {
            core.Clear(); PsychicShimmerDust.RetirePattern(orbit); PsychicShimmerDust.RetirePattern(diamond);
        }
    }
}
