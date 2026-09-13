using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallDropletVisual
    {
        private const int FallingLifetimeTicks = 90;
        private const int SurfaceRollTicks = 42;
        private const int EarlyReleaseTicks = 36;
        private const int SplashLifetimeTicks = 16;
        private const int DropletWidth = 10;
        private const int DropletHeight = 10;
        private const float Gravity = 0.08f;
        private const float MinimumDirectionalSpeed = 0.75f;
        private const float MaximumDirectionalSpeed = 4f;
        private const float MaximumReleaseSpeed = 14f;
        private const float SplashOutwardSpeed = 1.15f;
        private const float MaximumAdditionalDrop = 0.7f;
        private const float MaximumRearwardKick = 2.75f;
        private const float ParentVelocityMultiplier = 0.15f;
        private const float EarlyReleaseChance = 0.35f;
        private const float SurfaceSplashInset = 6f;
        private static readonly Color FoamOuterColor = new Color(247, 252, 251, 235);
        private static readonly Color FoamInnerColor = new Color(169, 252, 253, 235);

        private Vector2 center;
        private Vector2 velocity;
        private readonly float startAngle;
        private readonly float releaseFraction;
        private readonly int surfaceRollTicks;
        private int age;
        private int fallAge;
        private float surfaceRollProgress;
        private bool released;
        private bool splashing;
        private int splashAge;

        internal bool Active { get; private set; } = true;

        private WaterBallDropletVisual(
            Vector2 center,
            Vector2 velocity,
            float startAngle,
            float releaseFraction,
            int surfaceRollTicks)
        {
            this.center = center;
            this.velocity = velocity;
            this.startAngle = startAngle;
            this.releaseFraction = releaseFraction;
            this.surfaceRollTicks = surfaceRollTicks;
        }

        internal static WaterBallDropletVisual Create(Projectile parent, int sequence)
        {
            float seed = parent.identity * 0.7548777f + sequence * 2.3999632f;
            float startAngle = HashToUnit(seed) * MathHelper.TwoPi;
            float surfaceRadius = WaterBall.ImageRadius * parent.scale;
            Vector2 center = parent.Center
                + startAngle.ToRotationVector2() * surfaceRadius;
            Vector2 velocity = new Vector2(
                MathHelper.Lerp(-0.35f, 0.35f, HashToUnit(seed + 1.37f)),
                MathHelper.Lerp(0.3f, 1f, HashToUnit(seed + 2.71f)))
                + parent.velocity * ParentVelocityMultiplier;
            bool earlyRelease = HashToUnit(seed + 4.13f) < EarlyReleaseChance;
            float releaseFraction = 1f;
            int surfaceRollTicks = earlyRelease
                ? EarlyReleaseTicks
                : SurfaceRollTicks;
            return new WaterBallDropletVisual(
                center,
                velocity,
                startAngle,
                releaseFraction,
                surfaceRollTicks);
        }

        internal void Update(Projectile parent)
        {
            if (splashing)
            {
                splashAge++;
                age++;
                if (splashAge >= SplashLifetimeTicks)
                    Active = false;

                float splashFade = 1f - splashAge / (float)SplashLifetimeTicks;
                Lighting.AddLight(center, FoamInnerColor.ToVector3() * (0.2f * splashFade));
                return;
            }

            if (!released)
            {
                if (TryRollAlongWaterBallSurface(parent))
                {
                    age++;
                    if (age >= FallingLifetimeTicks)
                        Active = false;
                    return;
                }

                released = true;
            }

            velocity.Y += Gravity;
            if (velocity.Y > 5f)
                velocity.Y = 5f;

            Vector2 topLeft = center - new Vector2(DropletWidth, DropletHeight) * 0.5f;
            Vector2 resolvedVelocity = Collision.TileCollision(
                topLeft,
                velocity,
                DropletWidth,
                DropletHeight,
                fallThrough: false,
                fall2: false,
                gravDir: 1);
            center = topLeft + new Vector2(DropletWidth, DropletHeight) * 0.5f + resolvedVelocity;
            if (resolvedVelocity != velocity)
            {
                BeginSurfaceSplash(velocity);
                return;
            }

            age++;
            fallAge++;
            if (fallAge >= FallingLifetimeTicks)
                Active = false;

            Lighting.AddLight(center, FoamInnerColor.ToVector3() * 0.35f);
        }

        private bool TryRollAlongWaterBallSurface(Projectile parent)
        {
            if (!parent.active || !WaterBall.IsWaterBallProjectile(parent))
                return false;

            float progress = surfaceRollProgress / (float)surfaceRollTicks;
            float targetAngle = GetBottomOutletAngle(parent, startAngle);
            float releaseAngle = startAngle
                + MathHelper.WrapAngle(targetAngle - startAngle) * releaseFraction;
            float angle = startAngle
                + MathHelper.WrapAngle(releaseAngle - startAngle)
                    * MathHelper.SmoothStep(0f, 1f, progress);
            float surfaceRadius = WaterBall.ImageRadius * parent.scale;
            center = parent.Center + angle.ToRotationVector2() * surfaceRadius;
            velocity = Vector2.Zero;
            surfaceRollProgress++;

            if (surfaceRollProgress >= surfaceRollTicks)
            {
                Vector2 outletNormal = releaseAngle.ToRotationVector2();
                float releaseSpeedFactor = MathHelper.Clamp(
                    parent.velocity.Length() / MaximumReleaseSpeed,
                    0f,
                    1f);
                Vector2 parentDirection = parent.velocity.LengthSquared() > 0.0001f
                    ? Vector2.Normalize(parent.velocity)
                    : Vector2.Zero;
                float additionalDrop = MaximumAdditionalDrop * releaseSpeedFactor;
                float rearwardKick = MaximumRearwardKick * releaseSpeedFactor;
                center = parent.Center + outletNormal * (surfaceRadius + 2f);
                velocity = outletNormal * SplashOutwardSpeed
                    + parent.velocity * ParentVelocityMultiplier
                    + new Vector2(0f, 0.2f + additionalDrop)
                    - parentDirection * rearwardKick;
                released = true;
            }

            return true;
        }

        private static float GetBottomOutletAngle(Projectile parent, float startAngle)
        {
            float surfaceRadius = WaterBall.ImageRadius * parent.scale;
            float outletHalfWidth = MathHelper.Max(2.5f, surfaceRadius * 0.18f);
            float stableAreaRoll = 0.5f
                + 0.5f * (float)Math.Sin(startAngle * 17.31f);
            float outletX = MathHelper.Lerp(-outletHalfWidth, outletHalfWidth, stableAreaRoll);

            float horizontalSpeed = Math.Abs(parent.velocity.X);
            if (horizontalSpeed > MinimumDirectionalSpeed)
            {
                float speedFactor = MathHelper.Clamp(
                    (horizontalSpeed - MinimumDirectionalSpeed)
                        / (MaximumDirectionalSpeed - MinimumDirectionalSpeed),
                    0f,
                    1f);
                outletX -= Math.Sign(parent.velocity.X)
                    * surfaceRadius
                    * 0.22f
                    * speedFactor;
            }

            outletX = MathHelper.Clamp(
                outletX,
                -surfaceRadius * 0.32f,
                surfaceRadius * 0.32f);
            float outletY = (float)Math.Sqrt(
                Math.Max(0f, surfaceRadius * surfaceRadius - outletX * outletX));
            return (float)Math.Atan2(outletY, outletX);
        }

        private void BeginSurfaceSplash(Vector2 impactVelocity)
        {
            splashing = true;
            splashAge = 0;
            velocity = Vector2.Zero;

            Vector2 surfaceNormal = Math.Abs(impactVelocity.Y) >= Math.Abs(impactVelocity.X)
                ? new Vector2(0f, impactVelocity.Y > 0f ? -1f : 1f)
                : new Vector2(impactVelocity.X > 0f ? -1f : 1f, 0f);
            center -= surfaceNormal * SurfaceSplashInset;
        }

        internal void Draw(Color lightColor, Color attachedPulseColor)
        {
            if (splashing)
            {
                DrawSurfaceSplash(lightColor);
                return;
            }

            Vector2 drawPosition = center - Main.screenPosition;
            int timeLeft = released
                ? FallingLifetimeTicks - fallAge
                : FallingLifetimeTicks - age;
            float fade = timeLeft < 15
                ? MathHelper.Clamp(timeLeft / 15f, 0f, 1f)
                : 1f;
            Texture2D pixel = TextureAssets.MagicPixel.Value;

            float rollProgress = released
                ? 1f
                : MathHelper.Clamp(
                    surfaceRollProgress / (float)surfaceRollTicks,
                    0f,
                    1f);
            float formation = MathHelper.SmoothStep(0f, 1f, rollProgress);
            float outerRadius = MathHelper.Lerp(0.6f, 3.5f, formation);
            float innerRadius = MathHelper.Lerp(0.25f, 1.45f, formation);
            Color innerBaseColor = Color.Lerp(
                FoamOuterColor,
                FoamInnerColor,
                formation);
            Color outerColor = released
                ? WaterBall.ApplyWaterBallLighting(
                    FoamOuterColor,
                    lightColor)
                : MultiplyColor(FoamOuterColor, attachedPulseColor);
            Color innerColor = released
                ? WaterBall.ApplyWaterBallLighting(
                    innerBaseColor,
                    lightColor)
                : MultiplyColor(innerBaseColor, attachedPulseColor);

            DrawSoftCircle(pixel, drawPosition, outerRadius, outerColor * fade);
            DrawSoftCircle(pixel, drawPosition, innerRadius, innerColor * fade);
        }

        private void DrawSurfaceSplash(Color lightColor)
        {
            float progress = MathHelper.Clamp(
                splashAge / (float)SplashLifetimeTicks,
                0f,
                1f);
            float spread = MathHelper.SmoothStep(0f, 1f, progress);
            float fade = 1f - MathHelper.SmoothStep(0f, 1f, progress);
            Vector2 drawPosition = center - Main.screenPosition;
            Color splashOuterColor = WaterBall.ApplyWaterBallLighting(
                FoamOuterColor,
                lightColor);
            Color splashInnerColor = WaterBall.ApplyWaterBallLighting(
                FoamInnerColor,
                lightColor);

            DrawSoftEllipse(
                TextureAssets.MagicPixel.Value,
                drawPosition,
                MathHelper.Lerp(3.5f, 8.5f, spread),
                MathHelper.Lerp(3.5f, 5.5f, spread),
                splashOuterColor * fade);
            DrawSoftEllipse(
                TextureAssets.MagicPixel.Value,
                drawPosition,
                MathHelper.Lerp(1.45f, 4.5f, spread),
                MathHelper.Lerp(1.45f, 3f, spread),
                splashInnerColor * (fade * 0.9f));
        }

        private static void DrawSoftCircle(
            Texture2D pixel,
            Vector2 position,
            float radius,
            Color color)
        {
            DrawSoftEllipse(pixel, position, radius, radius, color);
        }

        private static Color MultiplyColor(Color color, Color multiplier)
        {
            return new Color(
                (byte)(color.R * multiplier.R / 255),
                (byte)(color.G * multiplier.G / 255),
                (byte)(color.B * multiplier.B / 255),
                color.A);
        }

        private static void DrawSoftEllipse(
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
                    Math.Max(0f, 1f - normalizedY * normalizedY)) * radiusX;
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
