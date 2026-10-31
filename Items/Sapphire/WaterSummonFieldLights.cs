using System;
using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterSummonFieldLights
    {
        internal const int Capacity = 4;
        internal static readonly Vector3 CalmColor = new(1f, 0.55f, 1f);
        internal static readonly Vector3 DeepColor = new(0.10f, 0.23f, 1f);
        internal readonly Vector4[] Positions = new Vector4[Capacity];
        internal readonly Vector4[] Colors = new Vector4[Capacity];
        private readonly Accent[] accents = new Accent[Capacity];

        internal sealed class Accent
        {
            internal WaterSummonField Field;
            internal Vector2 Anchor;
            internal Vector2 Offset;
            internal float Radius;
            internal bool Calm;
            internal Vector3 ReefColor;
            internal bool Persistent;
            internal int Age;
            internal int Lifetime;
            internal float Period;
            internal float Phase;
            internal float Release = 1f;
            internal bool Active => (Persistent || Age < Lifetime) && Release > 0f;
            internal float Intensity => Persistent
                ? MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(Age / 75f, 0f, 1f))
                    * (0.70f + 0.40f * Pulse(Age, Period, Phase)) * Release
                : Envelope(Age, Lifetime) * Pulse(Age, Period, Phase) * Release;
            internal Vector3 Color => Calm ? CalmColor : ReefColor != Vector3.Zero ? ReefColor : DeepColor;
        }

        internal static float Envelope(int age, int lifetime)
            => MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(age / 75f, 0f, 1f))
                * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((lifetime - age) / 210f, 0f, 1f));

        internal static float Pulse(int age, float period, float phase)
            => MathHelper.SmoothStep(0f, 1f, (1f - MathF.Cos(age * MathHelper.TwoPi / period + phase)) * 0.5f);

        internal void Update(WaterSummonField field, bool formed)
        {
            Projectile source = field.Projectile;
            float fieldRadius = WaterBall.HitboxRadius * source.scale;
            if (!Main.dedServ && field.IsWaterActive && fieldRadius > 24f && accents[0] == null)
            {
                accents[0] = new Accent {
                    Field = field, Calm = true, Persistent = true, Period = 300f
                };
            }
            for (int i = 0; i < Capacity; i++)
            {
                Accent accent = accents[i];
                if (accent == null) continue;
                accent.Age++;
                if (!field.IsWaterActive) accent.Release = Math.Max(0f, accent.Release - 1f / 24f);
                if (accent.Persistent) accent.Radius = Math.Min(136f, Math.Max(0f, fieldRadius - 24f) * 0.46f);
                accent.Offset = accent.Persistent ? Vector2.Zero : accent.Anchor + new Vector2(
                    MathF.Sin(accent.Age * 0.012f + accent.Phase), MathF.Cos(accent.Age * 0.009f + accent.Phase)) * 5f;
                float limit = Math.Max(0f, fieldRadius - accent.Radius * 0.65f - 24f);
                if (accent.Offset.LengthSquared() > limit * limit)
                    accent.Offset = accent.Offset.SafeNormalize(Vector2.Zero) * limit;
                if (!accent.Active) accents[i] = null;
                else EmitNativeLight(field, accent);
            }
            if (Main.dedServ || !formed || !field.IsWaterActive || fieldRadius < 100f || !Main.rand.NextBool(150)) return;
            int slot = Array.FindIndex(accents, 1, accent => accent == null);
            if (slot < 0) return;

            float radius = Main.rand.NextFloat(96f, 120f);
            float inner = ((accents[0]?.Radius ?? 0f) + radius) * 0.45f + 24f;
            float outer = fieldRadius - radius * 0.65f - 32f;
            if (outer < inner) return;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Vector2 anchor = Main.rand.NextFloat(MathHelper.TwoPi).ToRotationVector2()
                    * Main.rand.NextFloat(inner, outer);
                if (!HasRoom(source.Center + anchor, radius)) continue;
                var accent = new Accent {
                    Field = field, Anchor = anchor, Offset = anchor, Radius = radius,
                    ReefColor = Main.rand.NextBool(8) ? WaterSummonReefColors.RareColors[Main.rand.Next(3)] : Vector3.Zero,
                    Lifetime = Main.rand.Next(660, 841),
                    Period = Main.rand.NextFloat(240f, 320f), Phase = Main.rand.NextFloat(MathHelper.TwoPi)
                };
                accents[slot] = accent;
                // Most patches are just color in the water. Occasional bubbles
                // share the patch's position, pulse and lifetime.
                if (Main.rand.NextBool(4))
                {
                    Dust dust = Dust.NewDustPerfect(source.Center + anchor, ModContent.DustType<WaterSummonDeepBubbleDust>(),
                        Vector2.Zero, 255, default, Main.rand.NextFloat(0.8f, 1.2f));
                    dust.customData = accent;
                }
                break;
            }
        }

        internal float CenterIntensity => accents[0]?.Persistent == true ? accents[0].Intensity : 0f;

        private static void EmitNativeLight(WaterSummonField field, Accent accent)
        {
            if (Main.dedServ || !field.Projectile.active) return;
            float fade = field.IsExpiring ? field.ExpirationVisualOpacity : 1f;
            float intensity = accent.Intensity * fade;
            Vector2 position = field.Projectile.Center + accent.Offset;
            float depth = WaterBall.HitboxRadius * field.Projectile.scale - accent.Offset.Length();
            float containment = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((depth - 24f) / 176f, 0f, 1f));
            float strength = intensity * (accent.Persistent ? 1.5f : 0.6f) * containment;
            if (strength <= 0f) return;
            Vector3 color = accent.Color * strength;
            Lighting.AddLight(position, color);
            if (accent.Persistent) WaterSummonLightDiagnostics.Record(field.Projectile, color, accent.Age);
        }

        private static bool HasRoom(Vector2 position, float radius)
        {
            foreach (Projectile other in Main.projectile)
            {
                if (other?.active != true || other.ModProjectile is not WaterSummonField otherField) continue;
                foreach (Accent accent in otherField.AccentLights.accents)
                    if (accent?.Active == true && Vector2.DistanceSquared(position, other.Center + accent.Offset)
                        < MathF.Pow((radius + accent.Radius) * 0.45f + 24f, 2f)) return false;
            }
            foreach (Dust dust in Main.dust)
                if (dust.active && DustLoader.GetDust(dust.type) is WaterBallAirBubbleDust
                    && Vector2.DistanceSquared(position, dust.position) < 36f * 36f) return false;
            return true;
        }

        internal void Prepare(WaterSummonField field)
        {
            Projectile source = field.Projectile;
            bool valid = source.active && ReferenceEquals(source.ModProjectile, field)
                && Main.projectile.IndexInRange(source.whoAmI) && ReferenceEquals(Main.projectile[source.whoAmI], source);
            for (int i = 0; i < Capacity; i++)
            {
                Accent accent = accents[i];
                float intensity = valid && accent?.Active == true ? accent.Intensity : 0f;
                Positions[i] = intensity > 0f ? new Vector4(accent.Offset, accent.Radius, intensity) : Vector4.Zero;
                Colors[i] = intensity > 0f ? new Vector4(accent.Color * (accent.Persistent ? 1f : 1.12f), 0f) : Vector4.Zero;
            }
        }
    }
}
