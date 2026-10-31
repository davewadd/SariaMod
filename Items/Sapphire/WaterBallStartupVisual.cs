using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallStartupVisual
    {
        private const int FormationTicks = 12;
        private const int GlobCount = 31;
        private const float FormationEasePower = 1.25f;
        private const float StartingGlobRadius = 1.35f;
        private const float EndingGlobRadius = 0.2f;
        private static readonly Color OuterColor = new Color(247, 252, 251, 235);
        private static readonly Color InnerColor = new Color(169, 252, 253, 240);
        private static readonly Color DeepColor = new Color(32, 188, 224, 220);

        private readonly List<Glob> globs = new List<Glob>(GlobCount);
        private int age;

        internal float FormationProgress
        {
            get
            {
                float rawProgress = MathHelper.Clamp(
                    (age - 1) / (float)Math.Max(1, FormationTicks - 1),
                    0f,
                    1f);
                return MathHelper.Clamp(
                    (float)Math.Pow(rawProgress, FormationEasePower),
                    0f,
                    1f);
            }
        }

        private WaterBallStartupVisual()
        {
        }

        internal static WaterBallStartupVisual Create(Projectile parent)
        {
            WaterBallStartupVisual visual = new WaterBallStartupVisual();
            int[] ringCounts = { 1, 8, 12, 10 };
            float[] ringRadii = { 0f, 7f, 15f, 22f };
            float angleOffset = HashToUnit(parent.identity * 0.37f)
                * MathHelper.TwoPi;
            int globIndex = 0;
            for (int ring = 0; ring < ringCounts.Length; ring++)
            {
                int count = ringCounts[ring];
                for (int i = 0; i < count; i++)
                {
                    float angle = ring == 0
                        ? angleOffset
                        : angleOffset + MathHelper.TwoPi * i / count;
                    float radiusRoll = HashToUnit(
                        parent.identity * 1.13f + globIndex * 2.71f);
                    float startRadius = MathHelper.Lerp(
                        WaterBall.ImageRadius * 0.72f,
                        WaterBall.ImageRadius * 0.98f,
                        radiusRoll);
                    Vector2 direction = angle.ToRotationVector2();
                    float tangentJitter = MathHelper.Lerp(
                        -5f,
                        5f,
                        HashToUnit(parent.identity * 1.71f + globIndex * 1.37f));
                    Vector2 startingOffset = direction * startRadius
                        + direction.RotatedBy(MathHelper.PiOver2) * tangentJitter;
                    float sizeRoll = HashToUnit(
                        parent.identity * 2.41f + globIndex * 1.73f);
                    float globRadius = MathHelper.Lerp(2.8f, 5.5f, sizeRoll);
                    visual.globs.Add(new Glob(
                        startingOffset,
                        globRadius));
                    globIndex++;
                }
            }

            return visual;
        }

        internal void Update(Vector2 parentCenter, float parentScale)
        {
            age = Math.Min(age + 1, FormationTicks);
            float progress = MathHelper.SmoothStep(
                0f,
                1f,
                FormationProgress);
            for (int i = 0; i < globs.Count; i++)
                globs[i].Update(parentCenter, parentScale, progress);
        }

        internal void DrawGlobs(
            Projectile pulseSource,
            float visualScale,
            float visualOpacity,
            Color waterBallTint)
        {
            if (Main.dedServ)
                return;

            float progress = MathHelper.SmoothStep(
                0f,
                1f,
                FormationProgress);
            float waterBallBrightness = WaterBall.GetWaterBallPulseBrightness(
                pulseSource,
                inversePulseMinimum: 0.8f);
            for (int i = 0; i < globs.Count; i++)
                globs[i].Draw(
                    progress,
                    visualScale,
                    visualOpacity,
                    waterBallBrightness,
                    waterBallTint);
        }

        private sealed class Glob
        {
            private readonly Vector2 startingOffset;
            private readonly float baseRadius;
            private Vector2 center;
            private float radius;

            internal Glob(Vector2 startingOffset, float baseRadius)
            {
                this.startingOffset = startingOffset;
                this.baseRadius = baseRadius;
            }

            internal void Update(
                Vector2 parentCenter,
                float parentScale,
                float progress)
            {
                center = parentCenter
                    + startingOffset
                    * parentScale
                    * (1f - progress);
                radius = baseRadius * MathHelper.Lerp(
                    StartingGlobRadius,
                    EndingGlobRadius,
                    progress);
            }

            internal void Draw(
                float progress,
                float visualScale,
                float visualOpacity,
                float waterBallBrightness,
                Color waterBallTint)
            {
                float fadeIn = MathHelper.SmoothStep(
                    0f,
                    1f,
                    MathHelper.Clamp(progress / 0.2f, 0f, 1f));
                float fadeOut = 1f - MathHelper.SmoothStep(
                    0f,
                    1f,
                    MathHelper.Clamp((progress - 0.55f) / 0.45f, 0f, 1f));
                float opacity = MathHelper.Lerp(0.25f, 0.85f, fadeIn)
                    * fadeOut
                    * visualOpacity;
                if (opacity <= 0.001f || radius <= 0f)
                    return;

                Vector2 drawPosition = center - Main.screenPosition;
                float brightness = MathHelper.Clamp(
                    waterBallBrightness * opacity * visualScale,
                    0f,
                    1f);
                Texture2D pixel = TextureAssets.MagicPixel.Value;
                DrawSoftEllipse(
                    pixel,
                    drawPosition,
                    radius,
                    radius,
                    WaterBall.ApplyWaterBallTint(
                        OuterColor * brightness,
                        waterBallTint));
                DrawSoftEllipse(
                    pixel,
                    drawPosition,
                    radius * 0.68f,
                    radius * 0.68f,
                    WaterBall.ApplyWaterBallTint(
                        InnerColor * brightness,
                        waterBallTint));
                DrawSoftEllipse(
                    pixel,
                    drawPosition,
                    radius * 0.32f,
                    radius * 0.32f,
                    WaterBall.ApplyWaterBallTint(
                        DeepColor * (brightness * 0.8f),
                        waterBallTint));
            }
        }

        internal static void DrawSoftEllipse(
            Texture2D pixel,
            Vector2 position,
            float radiusX,
            float radiusY,
            Color color)
        {
            if (radiusX <= 0f || radiusY <= 0f || color.A <= 1)
                return;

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
                float leftEdge = position.X - halfWidth;
                float rightEdge = position.X + halfWidth;
                int firstPixel = (int)Math.Floor(leftEdge);
                int lastPixel = (int)Math.Floor(rightEdge);
                if (firstPixel == lastPixel)
                {
                    DrawSoftCirclePixel(
                        pixel,
                        firstPixel,
                        y,
                        (rightEdge - leftEdge) * verticalAlpha,
                        color);
                    continue;
                }

                float leftFraction = firstPixel + 1f - leftEdge;
                if (leftFraction < 0.999f)
                {
                    DrawSoftCirclePixel(
                        pixel,
                        firstPixel,
                        y,
                        leftFraction * verticalAlpha,
                        color);
                }

                int interiorStart = (int)Math.Ceiling(leftEdge);
                int interiorEnd = lastPixel - 1;
                if (interiorEnd >= interiorStart)
                {
                    DrawSoftCircleSpan(
                        pixel,
                        interiorStart,
                        y,
                        interiorEnd - interiorStart + 1,
                        verticalAlpha,
                        color);
                }

                float rightFraction = rightEdge - lastPixel;
                if (rightFraction > 0.001f)
                {
                    DrawSoftCirclePixel(
                        pixel,
                        lastPixel,
                        y,
                        rightFraction * verticalAlpha,
                        color);
                }
            }
        }

        private static void DrawSoftCircleSpan(
            Texture2D pixel,
            int left,
            int top,
            int width,
            float alpha,
            Color color)
        {
            if (width <= 0 || alpha <= 0f)
                return;

            Main.spriteBatch.Draw(
                pixel,
                new Rectangle(left, top, width, 1),
                color * MathHelper.Clamp(alpha, 0f, 1f));
        }

        private static void DrawSoftCirclePixel(
            Texture2D pixel,
            int left,
            int top,
            float alpha,
            Color color)
        {
            if (alpha <= 0f)
                return;

            Main.spriteBatch.Draw(
                pixel,
                new Rectangle(left, top, 1, 1),
                color * MathHelper.Clamp(alpha, 0f, 1f));
        }

        private static float HashToUnit(float value)
        {
            double hashed = Math.Sin(value * 12.9898) * 43758.5453;
            return (float)(hashed - Math.Floor(hashed));
        }
    }
}
