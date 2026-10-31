using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using Terraria;
using Terraria.GameContent;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallSplashDropletVisual
    {
        private const int LifetimeTicks = 36;
        private const int FormationTicks = 5;
        private const int SplashLifetimeTicks = 8;
        private const int ExpirationMotionLeadTicks = 3;
        private const int DropletWidth = 6;
        private const int DropletHeight = 6;
        private const float Gravity = 0.1f;
        private const float BurstSpeed = 1.8f;
        private const float HorizontalSpread = 0.42f;
        private static readonly Color OuterColor = new Color(247, 252, 251, 220);
        private static readonly Color InnerColor = new Color(169, 252, 253, 230);

        private Vector2 center;
        private Vector2 velocity;
        private int age;
        private int motionLeadTicks;
        private bool splashing;
        private int splashAge;

        internal bool Active { get; private set; } = true;

        private WaterBallSplashDropletVisual(
            Vector2 center,
            Vector2 velocity,
            int motionLeadTicks)
        {
            this.center = center;
            this.velocity = velocity;
            this.motionLeadTicks = motionLeadTicks;
        }

        internal static WaterBallSplashDropletVisual Create(
            Projectile parent,
            int sequence)
        {
            float seed = parent.identity * 0.7548777f
                + sequence * 2.3999632f;
            float horizontal = MathHelper.Lerp(
                -HorizontalSpread,
                HorizontalSpread,
                HashToUnit(seed + 1.17f));
            Vector2 direction = new Vector2(horizontal, -1f);
            direction.Normalize();
            float speed = MathHelper.Lerp(
                BurstSpeed * 0.8f,
                BurstSpeed * 1.2f,
                HashToUnit(seed + 2.31f));
            return new WaterBallSplashDropletVisual(
                parent.Center,
                direction * speed,
                motionLeadTicks: 0);
        }

        internal static WaterBallSplashDropletVisual CreateForExpiration(
            Projectile parent,
            int sequence)
        {
            float seed = parent.identity * 0.7548777f
                + sequence * 2.3999632f;
            float horizontal = MathHelper.Lerp(
                -HorizontalSpread,
                HorizontalSpread,
                HashToUnit(seed + 1.17f));
            Vector2 direction = new Vector2(horizontal, -1f);
            direction.Normalize();
            float speed = MathHelper.Lerp(
                BurstSpeed * 0.8f,
                BurstSpeed * 1.2f,
                HashToUnit(seed + 2.31f));
            return new WaterBallSplashDropletVisual(
                parent.Center,
                direction * speed,
                ExpirationMotionLeadTicks);
        }

        internal static WaterBallSplashDropletVisual CreateForSurface(Vector2 position, Vector2 normal, int sequence)
        {
            float spread = (sequence % 5 - 2) * 0.23f;
            Vector2 direction = normal.RotatedBy(spread);
            return new WaterBallSplashDropletVisual(position,
                direction * (1.6f + sequence % 3 * 0.35f) - new Vector2(0f, 0.6f), 0);
        }

        internal void Update()
        {
            if (splashing)
            {
                splashAge++;
                if (splashAge >= SplashLifetimeTicks)
                    Active = false;
                return;
            }

            velocity.Y += Gravity;
            Vector2 topLeft = center
                - new Vector2(DropletWidth, DropletHeight) * 0.5f;
            Vector2 resolvedVelocity = Collision.TileCollision(
                topLeft,
                velocity,
                DropletWidth,
                DropletHeight,
                fallThrough: false,
                fall2: false,
                gravDir: 1);
            center = topLeft
                + new Vector2(DropletWidth, DropletHeight) * 0.5f
                + resolvedVelocity;
            if (resolvedVelocity != velocity)
            {
                splashing = true;
                splashAge = 0;
                velocity = Vector2.Zero;
                motionLeadTicks = 0;
                return;
            }

            if (motionLeadTicks > 0)
            {
                motionLeadTicks--;
                return;
            }

            age++;
            if (age >= LifetimeTicks)
                Active = false;
        }

        internal void Draw(Color lightColor)
        {
            Draw(
                lightColor,
                waterBallBrightness: -1f,
                waterBallTint: Color.White);
        }

        internal void Draw(Color lightColor, Color waterBallTint)
        {
            Draw(
                lightColor,
                waterBallBrightness: -1f,
                waterBallTint: waterBallTint);
        }

        internal void Draw(Color lightColor, float waterBallBrightness)
        {
            Draw(
                lightColor,
                waterBallBrightness,
                waterBallTint: Color.White);
        }

        internal void Draw(
            Color lightColor,
            float waterBallBrightness,
            Color waterBallTint)
        {
            if (motionLeadTicks > 0)
                return;

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float formation = MathHelper.SmoothStep(
                0f,
                1f,
                MathHelper.Clamp(
                    age / (float)FormationTicks,
                    0f,
                    1f));
            float fade = splashing
                ? 1f - splashAge / (float)SplashLifetimeTicks
                : age > LifetimeTicks - 8
                    ? (LifetimeTicks - age) / 8f
                    : 1f;
            Vector2 drawPosition = center - Main.screenPosition;
            Color outer = waterBallBrightness >= 0f
                ? OuterColor * MathHelper.Clamp(waterBallBrightness * fade, 0f, 1f)
                : WaterBall.ApplyWaterBallLighting(
                    OuterColor,
                    lightColor) * fade;
            Color inner = waterBallBrightness >= 0f
                ? InnerColor * MathHelper.Clamp(waterBallBrightness * fade, 0f, 1f)
                : WaterBall.ApplyWaterBallLighting(
                    InnerColor,
                    lightColor) * fade;
            outer = WaterBall.ApplyWaterBallTint(outer, waterBallTint);
            inner = WaterBall.ApplyWaterBallTint(inner, waterBallTint);
            DrawSoftEllipse(
                pixel,
                drawPosition,
                MathHelper.Lerp(0.6f, 2.7f, formation),
                MathHelper.Lerp(0.6f, 2.7f, formation),
                outer);
            DrawSoftEllipse(
                pixel,
                drawPosition,
                MathHelper.Lerp(0.25f, 1.15f, formation),
                MathHelper.Lerp(0.25f, 1.15f, formation),
                inner);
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
