using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterSummonChargeCore
    {
        private const float GrowthDroplets = 24f;
        private const int ApproachTicks = 20;
        private const int CenterTicks = 44;
        private const int DropletTicks = 64;
        private const int EdgeCount = 24;
        private readonly IncomingDroplet[] droplets = new IncomingDroplet[18];
        private readonly Vector2[] edgeCenters = new Vector2[EdgeCount];
        private readonly float[] edgeRadii = new float[EdgeCount];
        private readonly float[] edgePulses = new float[EdgeCount];
        private readonly Vector2[] rowSpans = new Vector2[EdgeCount + 1];
        private int nextEdge;
        private int age;
        private int stage;
        private float gatheredWater;
        private int releaseAge;
        private float startScale;
        private float scale;

        internal bool IsReleased { get; private set; }
        internal bool Visible => (stage > 0 || scale > 0.001f) && releaseAge < 12;

        internal static WaterSummonChargeCore For(Projectile projectile) => projectile.ModProjectile switch
        {
            Ztarget3 water => water.ChargeCore,
            Ztarget6 alternate => alternate.ChargeCore,
            _ => null
        };

        internal static Vector2 Center(Projectile charge) => charge.Center;
        internal void Release() => IsReleased = true;
        private float ReleaseOpacity => 1f - releaseAge / 12f;
        private float Opacity => Math.Min(scale / 0.4f, 1f) * ReleaseOpacity;
        private float DropletScale => Math.Max(scale, 0.12f);

        private static float Absorption(int dropletAge) => MathHelper.SmoothStep(0f, 1f,
            MathHelper.Clamp((dropletAge - CenterTicks) / (float)(DropletTicks - CenterTicks), 0f, 1f));

        internal void Update(int chargeStage)
        {
            if (Main.dedServ) return;
            if (IsReleased)
            {
                releaseAge = Math.Min(releaseAge + 1, 12);
                return;
            }
            chargeStage = Math.Clamp(chargeStage, 0, 3);
            if (chargeStage != stage)
            {
                startScale = scale;
                gatheredWater = 0f;
                stage = chargeStage;
            }
            age++;
            for (int i = 0; i < EdgeCount; i++) edgePulses[i] = Math.Max(0f, edgePulses[i] - 0.04f);
            for (int i = 0; i < droplets.Length; i++)
            {
                if (!droplets[i].Active) continue;
                float absorbed = Absorption(droplets[i].Age);
                droplets[i].Age++;
                gatheredWater = Math.Min(GrowthDroplets,
                    gatheredWater + Absorption(droplets[i].Age) - absorbed);
                if (droplets[i].Age == ApproachTicks) edgePulses[droplets[i].Target] = 1f;
                if (droplets[i].Age >= DropletTicks) droplets[i].Active = false;
            }
            float targetScale = stage == 0 ? 0f : 0.4f + (stage - 1) * 0.3f;
            scale = stage == 0 ? Math.Max(0f, scale - 1f / 24f)
                : MathHelper.SmoothStep(startScale, targetScale, gatheredWater / GrowthDroplets);
            UpdateEdgeShape();
            if (stage == 0 || age % 4 != 0) return;
            for (int i = 0; i < droplets.Length; i++)
            {
                if (droplets[i].Active) continue;
                droplets[i] = new IncomingDroplet
                {
                    Active = true,
                    Direction = edgeCenters[nextEdge].SafeNormalize(Vector2.UnitY).RotatedBy(Main.rand.NextFloat(-0.18f, 0.18f)),
                    Distance = Main.rand.NextFloat(42f, 64f),
                    Radius = Main.rand.NextFloat(1.8f, 3.4f),
                    Target = nextEdge
                };
                nextEdge = (nextEdge + 7) % EdgeCount;
                break;
            }
        }

        private void UpdateEdgeShape()
        {
            for (int i = 0; i < EdgeCount; i++)
            {
                float angle = i * MathHelper.TwoPi / EdgeCount + age * 0.003f;
                float distance = 21.8f + 0.8f * MathF.Sin(age * 0.037f + i * 1.7f);
                edgeCenters[i] = angle.ToRotationVector2() * distance;
                edgeRadii[i] = 4.8f + 0.7f * MathF.Sin(i * 2.71f + age * 0.043f) + edgePulses[i] * 0.35f;
            }
        }

        internal void DrawBase(Projectile charge, SpriteBatch batch)
            => DrawBody(charge, batch, 1f);

        private void DrawBody(Projectile charge, SpriteBatch batch, float layerOpacity)
        {
            if (!Visible || scale <= 0.001f) return;
            Texture2D texture = TextureAssets.Projectile[ModContent.ProjectileType<WaterBall>()].Value;
            Rectangle frame = texture.Frame(1, 4, 0, age / 15 % 4);
            Vector2 center = Center(charge) - Main.screenPosition;
            Color color = WaterBall.GetFullyLitWaterBallColor(charge, 0.8f) * Opacity * layerOpacity;
            // Fill the union once, so the PNG has no internal seams and its original circular edge cannot show.
            for (int y = -30; y < 30; y++)
            {
                float row = y + 0.5f;
                int count = 0;
                AddRowSpan(row, Vector2.Zero, 19.5f, ref count);
                for (int i = 0; i < EdgeCount; i++) AddRowSpan(row, edgeCenters[i], edgeRadii[i], ref count);
                if (count == 0) continue;
                for (int i = 1; i < count; i++)
                {
                    Vector2 span = rowSpans[i];
                    int j = i - 1;
                    while (j >= 0 && rowSpans[j].X > span.X)
                    {
                        rowSpans[j + 1] = rowSpans[j];
                        j--;
                    }
                    rowSpans[j + 1] = span;
                }
                Vector2 merged = rowSpans[0];
                for (int i = 1; i <= count; i++)
                {
                    if (i < count && rowSpans[i].X <= merged.Y)
                    {
                        merged.Y = Math.Max(merged.Y, rowSpans[i].Y);
                        continue;
                    }
                    // Sample the opaque interior of the existing frame; the droplets supply its silhouette.
                    int sourceLeft = frame.Center.X + (int)MathF.Floor(merged.X * 0.8f);
                    int sourceRight = frame.Center.X + (int)MathF.Ceiling(merged.Y * 0.8f);
                    Rectangle source = new Rectangle(sourceLeft, frame.Center.Y + (int)MathF.Floor(row * 0.8f),
                        Math.Max(1, sourceRight - sourceLeft), 1);
                    batch.Draw(texture, center + new Vector2(merged.X, y) * scale, source, color, 0f, Vector2.Zero,
                        new Vector2((merged.Y - merged.X) * scale / source.Width, scale), SpriteEffects.None, 0f);
                    if (i < count) merged = rowSpans[i];
                }
            }
        }

        private void AddRowSpan(float y, Vector2 center, float radius, ref int count)
        {
            float dy = y - center.Y;
            if (Math.Abs(dy) >= radius) return;
            float halfWidth = MathF.Sqrt(radius * radius - dy * dy);
            rowSpans[count++] = new Vector2(center.X - halfWidth, center.X + halfWidth);
        }

        private Vector2 DropletOffset(IncomingDroplet droplet)
        {
            Vector2 edge = edgeCenters[droplet.Target] * DropletScale;
            if (droplet.Age < ApproachTicks)
            {
                float approach = MathHelper.SmoothStep(0f, 1f, droplet.Age / (float)ApproachTicks);
                return Vector2.Lerp(droplet.Direction * droplet.Distance, edge, approach);
            }
            float inward = MathHelper.SmoothStep(0f, 1f,
                MathHelper.Clamp((droplet.Age - ApproachTicks) / (float)(CenterTicks - ApproachTicks), 0f, 1f));
            return edge * (1f - inward);
        }

        internal void DrawForeground(Projectile charge, SpriteBatch batch)
        {
            if (!Visible) return;
            DrawBody(charge, batch, 0.5f);
            float brightness = WaterBall.GetWaterBallPulseBrightness(charge, 0.8f) * ReleaseOpacity;
            Vector2 center = Center(charge) - Main.screenPosition;
            foreach (IncomingDroplet droplet in droplets)
            {
                if (!droplet.Active) continue;
                float approach = Math.Min(droplet.Age / (float)ApproachTicks, 1f);
                float dissolve = Absorption(droplet.Age);
                float radius = MathHelper.Lerp(droplet.Radius, edgeRadii[droplet.Target] * DropletScale, approach)
                    * MathHelper.Lerp(1f, 0.35f, dissolve);
                float opacity = brightness * 0.75f * Math.Min(droplet.Age / 6f, 1f) * (1f - dissolve);
                DrawDroplet(center + DropletOffset(droplet), radius, opacity);
            }
        }

        private static void DrawDroplet(Vector2 point, float radius, float opacity)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            WaterBallStartupVisual.DrawSoftEllipse(pixel, point, radius, radius, new Color(247, 252, 251, 235) * opacity);
            WaterBallStartupVisual.DrawSoftEllipse(pixel, point, radius * 0.68f, radius * 0.68f,
                new Color(169, 252, 253, 240) * opacity);
            WaterBallStartupVisual.DrawSoftEllipse(pixel, point, radius * 0.32f, radius * 0.32f,
                new Color(32, 188, 224, 220) * (opacity * 0.8f));
        }

        private struct IncomingDroplet
        {
            internal bool Active;
            internal int Age;
            internal Vector2 Direction;
            internal float Distance;
            internal float Radius;
            internal int Target;
        }
    }
}
