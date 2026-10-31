using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallExpirationVisual
    {
        internal const int FormationTicks = 14;
        internal const int FadeStartTick = FormationTicks;
        internal const int BurstStartTick = 28;
        internal const int LifetimeTicks = 62;

        private const int BurstLifetimeTicks = LifetimeTicks - BurstStartTick;
        private const int GlobCount = 31;
        private const int BurstSplashDropletCount = 8;
        private const float Gravity = 0.1f;
        private const float ParentVelocityMultiplier = 0.15f;
        private const float MinimumBurstSpeed = 1.7f;
        private const float MaximumBurstSpeed = 4.2f;
        private const float MinimumGlobRadius = 2.8f;
        private const float MaximumGlobRadius = 5.5f;
        private const int SplashLifetimeTicks = 10;
        private static readonly Color OuterColor = new Color(247, 252, 251, 235);
        private static readonly Color InnerColor = new Color(169, 252, 253, 240);
        private static readonly Color DeepColor = new Color(32, 188, 224, 220);

        private readonly List<Glob> globs = new List<Glob>(GlobCount);
        private readonly List<WaterBallSplashDropletVisual> burstSplashDroplets =
            new List<WaterBallSplashDropletVisual>(BurstSplashDropletCount);
        private int age;
        private bool burstStarted;
        private bool isSummonField;

        internal bool Active { get; private set; } = true;

        private WaterBallExpirationVisual()
        {
        }

        internal static WaterBallExpirationVisual Create(Projectile parent)
        {
            WaterBallExpirationVisual visual = new WaterBallExpirationVisual();
            visual.isSummonField = parent.ModProjectile is WaterSummonField;
            int[] ringCounts = visual.isSummonField ? new[] { 1, 12, 20, 32, 44 } : new[] { 1, 8, 12, 10 };
            float[] ringRadii = visual.isSummonField ? new[] { 0f, 7f, 14f, 21f, 26f } : new[] { 0f, 7f, 15f, 22f };
            float angleOffset = HashToUnit(parent.identity * 0.37f) * MathHelper.TwoPi;

            for (int ring = 0; ring < ringCounts.Length; ring++)
            {
                int count = ringCounts[ring];
                for (int i = 0; i < count; i++)
                {
                    float angle = ring == 0
                        ? 0f
                        : angleOffset + MathHelper.TwoPi * i / count;
                    float radius = ringRadii[ring];
                    if (ring > 0)
                    {
                        float jitter = HashToUnit(
                            parent.identity * 1.17f
                            + ring * 3.71f
                            + i * 2.13f);
                        radius += MathHelper.Lerp(-1.4f, 1.4f, jitter);
                    }

                    float sizeRoll = HashToUnit(
                        parent.identity * 2.41f
                        + ring * 4.19f
                        + i * 1.73f);
                    float globRadius = MathHelper.Lerp(
                        MinimumGlobRadius,
                        MaximumGlobRadius,
                        sizeRoll);
                    if (visual.isSummonField)
                        globRadius = MathHelper.Lerp(7f, 12f, sizeRoll) / Math.Max(1f, parent.scale);
                    visual.globs.Add(new Glob(
                        angle.ToRotationVector2() * radius,
                        globRadius,
                        visual.isSummonField));
                }
            }

            return visual;
        }

        internal void Update(Projectile parent, float visualScale)
        {
            if (!Active)
                return;

            age++;
            float formation = MathHelper.SmoothStep(
                0f,
                1f,
                MathHelper.Clamp(age / (float)FormationTicks, 0f, 1f));

            if (!burstStarted && age < FormationTicks)
            {
                for (int i = 0; i < globs.Count; i++)
                {
                    globs[i].UpdateFormation(
                        parent.Center,
                        parent.scale,
                        visualScale,
                        formation);
                }

                return;
            }

            if (!burstStarted)
            {
                if (age < BurstStartTick)
                {
                    for (int i = 0; i < globs.Count; i++)
                    {
                        globs[i].UpdateFormation(
                            parent.Center,
                            parent.scale,
                            visualScale,
                            1f);
                    }

                    return;
                }

                burstStarted = true;
                for (int i = 0; i < globs.Count; i++)
                {
                    globs[i].BeginBurst(
                        parent,
                        visualScale,
                        i,
                        globs.Count);
                }

                for (int i = 0; i < (isSummonField ? 0 : BurstSplashDropletCount); i++)
                {
                    burstSplashDroplets.Add(
                        WaterBallSplashDropletVisual.CreateForExpiration(
                            parent,
                            1000 + i));
                }
            }

            for (int i = 0; i < globs.Count; i++)
                globs[i].UpdateBurst();

            for (int i = burstSplashDroplets.Count - 1; i >= 0; i--)
            {
                WaterBallSplashDropletVisual droplet =
                    burstSplashDroplets[i];
                droplet.Update();
                if (!droplet.Active)
                    burstSplashDroplets.RemoveAt(i);
            }

            if (age >= LifetimeTicks)
                Active = false;
        }

        internal void Draw(
            Projectile parent,
            Color lightColor,
            float visualScale,
            float visualOpacity,
            float disturbanceStrength,
            float disturbancePhase)
        {
            if (!isSummonField)
                DrawComposite(
                parent,
                lightColor,
                visualScale,
                visualOpacity,
                disturbanceStrength,
                disturbancePhase);

            float waterBallBrightness = WaterBall.GetWaterBallPulseBrightness(
                parent,
                inversePulseMinimum: 0.8f);
            Color waterBallTint = WaterBall.GetWaterBallTint(parent);
            for (int i = 0; i < globs.Count; i++)
                globs[i].Draw(
                    lightColor,
                    age,
                    burstStarted,
                    waterBallBrightness,
                    waterBallTint);

            for (int i = 0; i < burstSplashDroplets.Count; i++)
                burstSplashDroplets[i].Draw(
                    lightColor,
                    waterBallBrightness,
                    waterBallTint);
        }

        private static void DrawComposite(
            Projectile parent,
            Color lightColor,
            float visualScale,
            float visualOpacity,
            float disturbanceStrength,
            float disturbancePhase)
        {
            if (visualOpacity <= 0.001f)
                return;

            Projectile underlay = WaterBall.FindVisualChild<WaterBallFoamUnderlay>(parent);
            Projectile frontOverlay = WaterBall.FindVisualChild<WaterBallFrontOverlay>(parent);
            Projectile foam = WaterBall.FindVisualChild<WaterBallFoam>(parent);

            DrawLayer(
                underlay,
                parent,
                lightColor,
                visualScale,
                visualOpacity,
                disturbanceStrength,
                disturbancePhase,
                inversePulseMinimum: 0.9f);
            DrawLayer(
                parent,
                parent,
                lightColor,
                visualScale,
                visualOpacity,
                disturbanceStrength,
                disturbancePhase,
                inversePulseMinimum: 0.8f);
            DrawLayer(
                frontOverlay,
                parent,
                lightColor,
                visualScale,
                visualOpacity,
                disturbanceStrength,
                disturbancePhase,
                inversePulseMinimum: 0.8f);
            DrawLayer(
                foam,
                parent,
                lightColor,
                visualScale,
                visualOpacity,
                disturbanceStrength,
                disturbancePhase,
                inversePulseMinimum: 0.9f);
        }

        private static void DrawLayer(
            Projectile visualProjectile,
            Projectile parent,
            Color lightColor,
            float visualScale,
            float visualOpacity,
            float disturbanceStrength,
            float disturbancePhase,
            float inversePulseMinimum)
        {
            if (visualProjectile == null || !visualProjectile.active)
                return;

            WaterBall.DrawStableFrame(
                visualProjectile,
                Main.spriteBatch,
                ref lightColor,
                reduceDarkLighting: true,
                pulseSource: parent,
                waveEdges: true,
                inversePulseMinimum: inversePulseMinimum,
                waveIdentity: parent.identity,
                disturbanceStrength: disturbanceStrength,
                disturbancePhase: disturbancePhase,
                projectileSpeedOverride: parent.velocity.Length(),
                visualScaleOverride: visualScale,
                visualOpacityOverride: visualOpacity);
        }

        private sealed class Glob
        {
            private readonly Vector2 formationOffset;
            private readonly float baseRadius;
            private Vector2 center;
            private Vector2 velocity;
            private float radius;
            private bool burst;
            private bool splashing;
            private int splashAge;
            private readonly Color outerColor;
            private readonly Color innerColor;
            private readonly Color deepColor;
            private readonly float burstSpeedMultiplier;

            internal Glob(Vector2 formationOffset, float baseRadius, bool isSummonField)
            {
                this.formationOffset = formationOffset;
                this.baseRadius = baseRadius;
                outerColor = isSummonField ? WaterSummonFieldTextures.LightWater : OuterColor;
                innerColor = isSummonField ? Color.Lerp(WaterSummonFieldTextures.LightWater, WaterSummonFieldTextures.DarkWater, 0.4f) : InnerColor;
                deepColor = isSummonField ? WaterSummonFieldTextures.DarkWater : DeepColor;
                burstSpeedMultiplier = isSummonField ? 2f : 1f;
            }

            internal void UpdateFormation(
                Vector2 parentCenter,
                float parentScale,
                float visualScale,
                float formation)
            {
                center = parentCenter + formationOffset * parentScale;
                radius = baseRadius * visualScale * formation;
            }

            internal void BeginBurst(
                Projectile parent,
                float visualScale,
                int index,
                int count)
            {
                burst = true;
                center = parent.Center + formationOffset * parent.scale;
                radius = baseRadius * visualScale;

                Vector2 direction = formationOffset.LengthSquared() > 0.01f
                    ? Vector2.Normalize(formationOffset)
                    : (MathHelper.TwoPi * index / count).ToRotationVector2();
                float speedRoll = HashToUnit(
                    parent.identity * 0.83f
                    + index * 2.17f);
                float speed = MathHelper.Lerp(
                    MinimumBurstSpeed,
                    MaximumBurstSpeed,
                    speedRoll);
                velocity = direction * speed * burstSpeedMultiplier
                    + parent.velocity * ParentVelocityMultiplier;
            }

            internal void UpdateBurst()
            {
                if (!burst || splashing)
                {
                    if (splashing)
                        splashAge++;
                    return;
                }

                velocity.Y += Gravity;
                int diameter = Math.Max(4, (int)Math.Ceiling(radius * 2f));
                Vector2 topLeft = center - new Vector2(radius);
                Vector2 resolvedVelocity = Collision.TileCollision(
                    topLeft,
                    velocity,
                    diameter,
                    diameter,
                    fallThrough: false,
                    fall2: false,
                    gravDir: 1);
                center = topLeft
                    + new Vector2(radius)
                    + resolvedVelocity;

                if (resolvedVelocity != velocity)
                {
                    splashing = true;
                    splashAge = 0;
                    velocity = Vector2.Zero;
                }
            }

            internal void Draw(
                Color lightColor,
                int age,
                bool burstStarted,
                float waterBallBrightness,
                Color waterBallTint)
            {
                if (radius <= 0f)
                    return;

                float fade = burstStarted
                    ? 1f - MathHelper.Clamp(
                        Math.Max(0, age - BurstStartTick)
                            / (float)BurstLifetimeTicks,
                        0f,
                        1f)
                    : 1f;
                Vector2 drawPosition = center - Main.screenPosition;

                if (splashing)
                {
                    float splashProgress = MathHelper.Clamp(
                        splashAge / (float)SplashLifetimeTicks,
                        0f,
                        1f);
                    float spread = MathHelper.SmoothStep(0f, 1f, splashProgress);
                    float splashFade = 1f - spread;
                    DrawSoftEllipse(
                        drawPosition,
                        radius * MathHelper.Lerp(1.1f, 2.6f, spread),
                        radius * MathHelper.Lerp(0.35f, 0.7f, spread),
                        WaterBall.ApplyWaterBallTint(
                            outerColor * MathHelper.Clamp(
                                waterBallBrightness * fade * splashFade,
                                0f,
                                1f),
                            waterBallTint));
                    DrawSoftEllipse(
                        drawPosition,
                        radius * MathHelper.Lerp(0.5f, 1.6f, spread),
                        radius * MathHelper.Lerp(0.2f, 0.4f, spread),
                        WaterBall.ApplyWaterBallTint(
                            innerColor * MathHelper.Clamp(
                                waterBallBrightness * fade * splashFade * 0.9f,
                                0f,
                                1f),
                            waterBallTint));
                    return;
                }

                DrawSoftEllipse(
                    drawPosition,
                    radius,
                    radius,
                    WaterBall.ApplyWaterBallTint(
                        outerColor * MathHelper.Clamp(
                            waterBallBrightness * fade,
                            0f,
                            1f),
                        waterBallTint));
                DrawSoftEllipse(
                    drawPosition,
                    radius * 0.68f,
                    radius * 0.68f,
                    WaterBall.ApplyWaterBallTint(
                        innerColor * MathHelper.Clamp(
                            waterBallBrightness * fade,
                            0f,
                            1f),
                        waterBallTint));
                DrawSoftEllipse(
                    drawPosition,
                    radius * 0.32f,
                    radius * 0.32f,
                    WaterBall.ApplyWaterBallTint(
                        deepColor * MathHelper.Clamp(
                            waterBallBrightness * fade * 0.8f,
                            0f,
                            1f),
                        waterBallTint));
            }

            private static void DrawSoftEllipse(
                Vector2 position,
                float radiusX,
                float radiusY,
                Color color)
            {
                if (radiusX <= 0f || radiusY <= 0f || color.A <= 1)
                    return;

                Texture2D pixel = TextureAssets.MagicPixel.Value;
                int minY = (int)Math.Floor(position.Y - radiusY - 1f);
                int maxY = (int)Math.Ceiling(position.Y + radiusY + 1f);
                for (int y = minY; y <= maxY; y++)
                {
                    float rowCenter = y + 0.5f;
                    float distanceY = rowCenter - position.Y;
                    float verticalAlpha = MathHelper.Clamp(
                        radiusY + 0.5f - Math.Abs(distanceY),
                        0f,
                        1f);
                    if (verticalAlpha <= 0f)
                        continue;

                    float normalizedY = distanceY / radiusY;
                    float halfWidth = (float)Math.Sqrt(
                        Math.Max(0f, 1f - normalizedY * normalizedY))
                        * radiusX;
                    int firstPixel = (int)Math.Floor(position.X - halfWidth);
                    int lastPixel = (int)Math.Floor(position.X + halfWidth);
                    if (firstPixel == lastPixel)
                    {
                        DrawPixel(
                            firstPixel,
                            y,
                            (halfWidth * 2f) * verticalAlpha,
                            color);
                        continue;
                    }

                    float leftEdge = position.X - halfWidth;
                    float rightEdge = position.X + halfWidth;
                    float leftFraction = firstPixel + 1f - leftEdge;
                    if (leftFraction < 0.999f)
                    {
                        DrawPixel(
                            firstPixel,
                            y,
                            leftFraction * verticalAlpha,
                            color);
                    }

                    int interiorStart = (int)Math.Ceiling(leftEdge);
                    int interiorEnd = lastPixel - 1;
                    if (interiorEnd >= interiorStart)
                    {
                        Main.spriteBatch.Draw(
                            pixel,
                            new Rectangle(
                                interiorStart,
                                y,
                                interiorEnd - interiorStart + 1,
                                1),
                            color * MathHelper.Clamp(verticalAlpha, 0f, 1f));
                    }

                    float rightFraction = rightEdge - lastPixel;
                    if (rightFraction > 0.001f)
                    {
                        DrawPixel(
                            lastPixel,
                            y,
                            rightFraction * verticalAlpha,
                            color);
                    }
                }
            }

            private static void DrawPixel(
                int left,
                int top,
                float alpha,
                Color color)
            {
                if (alpha <= 0f)
                    return;

                Main.spriteBatch.Draw(
                    TextureAssets.MagicPixel.Value,
                    new Rectangle(left, top, 1, 1),
                    color * MathHelper.Clamp(alpha, 0f, 1f));
            }
        }

        private static float HashToUnit(float value)
        {
            double hashed = Math.Sin(value * 12.9898) * 43758.5453;
            return (float)(hashed - Math.Floor(hashed));
        }
    }
}
