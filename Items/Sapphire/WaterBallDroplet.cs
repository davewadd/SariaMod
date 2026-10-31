using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallDropletVisual
    {
        private const int FallingLifetimeTicks = 90;
        private const int SurfaceRollTicks = 42;
        private const int EarlyReleaseTicks = 36;
        private const float FieldSurfaceTravelSpeed = 1.45f;
        private const float FieldSurfaceBrakeDistance = 28f;
        private const float FieldSurfaceStopSpeed = 0.06f;
        private const float FieldSurfaceStopDistance = 0.15f;
        private const float FieldSurfaceDownwardClearance = 32f;
        private const int FieldSurfaceHangTicks = 7;
        private const int FieldSurfaceMaxAgeTicks = 900;
        private const float FieldSurfaceDroopPixels = 3f;
        private const float FieldSurfaceDroopWidthScale = 0.9f;
        private const float FieldSurfaceDroopHeightScale = 1.45f;
        private const float FieldSurfaceRimOuterRadius = 0.35f;
        private const float FieldSurfaceRimInnerRadius = 0.14f;
        private const float FieldSurfaceHangOuterRadius = 1.45f;
        private const float FieldSurfaceHangInnerRadius = 0.58f;
        private const int FieldSurfaceReleaseGrowthTicks = 12;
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
        private bool buoyant;
        private bool fieldSurface;
        private float fieldAngle;
        private float fieldReleaseAngle;
        private float fieldSurfaceSpeed;
        private float fieldDroopProgress;
        private int fieldHangAge;
        private bool fieldDrooping;
        private Projectile releasedFromField;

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
            var droplet = new WaterBallDropletVisual(
                center,
                velocity,
                startAngle,
                releaseFraction,
                surfaceRollTicks);
            if (WaterBallLiquidSystem.TryGetSummonField(center, out _, out float depth) && depth > 5f)
            {
                droplet.released = true;
                droplet.buoyant = true;
                droplet.velocity = new Vector2((float)Math.Cos(startAngle) * 0.3f, -0.2f);
            }
            return droplet;
        }

        internal static WaterBallDropletVisual CreateFieldSurface(Projectile parent, int sequence)
        {
            float seed = parent.identity * 0.7548777f + sequence * 2.3999632f;
            float angle = MathHelper.Lerp(0.12f, MathHelper.Pi - 0.12f, HashToUnit(seed));
            float radius = Math.Max(0f, WaterBall.HitboxRadius * parent.scale - 5f);
            Vector2 point = parent.Center + angle.ToRotationVector2() * radius;
            if (!CanUseFieldSurface(parent, point)) return null;
            float towardBottom = MathHelper.Lerp(0.1f, 0.3f, HashToUnit(seed + 5.83f));
            if (HashToUnit(seed + 9.17f) < 0.5f)
                towardBottom = MathHelper.Lerp(0.7f, 0.95f, HashToUnit(seed + 5.83f));
            return new WaterBallDropletVisual(point, Vector2.Zero, angle, 1f, SurfaceRollTicks) {
                fieldSurface = true, fieldAngle = angle,
                fieldReleaseAngle = angle
                    + MathHelper.WrapAngle(MathHelper.PiOver2 - angle) * towardBottom,
                fieldSurfaceSpeed = FieldSurfaceTravelSpeed
            };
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
                if (fieldSurface)
                {
                    UpdateFieldSurface(parent);
                    return;
                }
                if (TryRollAlongWaterBallSurface(parent))
                {
                    age++;
                    if (age >= FallingLifetimeTicks)
                        Active = false;
                    return;
                }

                released = true;
            }

            bool submerged = WaterBallLiquidSystem.TryGetSummonFieldExcept(center, releasedFromField, out _, out float depth);
            if (submerged && !buoyant) buoyant = true;
            if (buoyant)
            {
                if (!submerged || depth < 5f || fallAge >= 900)
                {
                    BeginSurfaceSplash(-Vector2.UnitY, false);
                    return;
                }
                velocity.X *= 0.97f;
                velocity.Y = Math.Max(-0.75f, Math.Min(0f, velocity.Y) - 0.025f);
            }
            else
            {
                velocity.Y = Math.Min(5f, velocity.Y + Gravity);
            }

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
                BeginSurfaceSplash(velocity, !buoyant);
                return;
            }

            age++;
            fallAge++;
            if (!buoyant && fallAge >= FallingLifetimeTicks)
                Active = false;

            Lighting.AddLight(center, FoamInnerColor.ToVector3() * 0.35f);
        }

        private void UpdateFieldSurface(Projectile parent)
        {
            float radius = Math.Max(1f, WaterBall.HitboxRadius * parent.scale - 5f);
            float remaining = MathHelper.WrapAngle(fieldReleaseAngle - fieldAngle);
            Vector2 currentSurfaceAnchor = parent.Center + fieldAngle.ToRotationVector2() * radius;
            if (!CanUseFieldSurface(parent, currentSurfaceAnchor))
            {
                BeginSurfaceSplash(Vector2.UnitY, false);
                return;
            }

            if (fieldDrooping)
            {
                // Hold the droplet against the field surface for a few frames
                // after braking. The draw pass uses fieldDroopProgress to show
                // the small hanging stretch during this pause.
                fieldDroopProgress = Math.Min(1f, fieldDroopProgress + 0.2f);
                Vector2 surfaceAnchor = parent.Center + fieldAngle.ToRotationVector2() * radius;
                Vector2 hangingTarget = surfaceAnchor + Vector2.UnitY * (FieldSurfaceDroopPixels * fieldDroopProgress);
                Vector2 hangingTravel = hangingTarget - center;
                Vector2 hangingAllowed = Collision.TileCollision(center - new Vector2(5f), hangingTravel, 10, 10);
                if (hangingAllowed != hangingTravel || Collision.SolidCollision(hangingTarget - new Vector2(4f), 8, 8))
                {
                    if (hangingAllowed != hangingTravel) center += hangingAllowed;
                    BeginSurfaceSplash(hangingTravel, false);
                    return;
                }
                center = hangingTarget;
                age++;
                fieldHangAge++;
                if (fieldHangAge < FieldSurfaceHangTicks)
                    return;

                released = true;
                fieldSurface = false;
                fieldDrooping = false;
                fieldDroopProgress = 0f;
                releasedFromField = parent;
                Vector2 outletNormal = fieldAngle.ToRotationVector2();
                velocity = outletNormal * 0.9f
                    + Vector2.UnitY * 0.45f;
                WaterSummonDropletDiagnostics.RecordRelease(parent, center, velocity, fieldAngle);
                return;
            }

            float distanceToRelease = Math.Abs(remaining) * radius;
            if (distanceToRelease <= FieldSurfaceBrakeDistance)
            {
                float brakeFraction = MathHelper.Clamp(
                    distanceToRelease / FieldSurfaceBrakeDistance,
                    0f,
                    1f);
                float desiredSpeed = MathHelper.Lerp(
                    FieldSurfaceStopSpeed,
                    FieldSurfaceTravelSpeed,
                    brakeFraction);
                fieldSurfaceSpeed = MathHelper.Lerp(fieldSurfaceSpeed, desiredSpeed, 0.5f);
            }
            else
            {
                fieldSurfaceSpeed = MathHelper.Lerp(
                    fieldSurfaceSpeed,
                    FieldSurfaceTravelSpeed,
                    0.2f);
            }

            float stepDistance = Math.Min(distanceToRelease, fieldSurfaceSpeed);
            float step = Math.Sign(remaining) * stepDistance / radius;
            float nextAngle = fieldAngle + step;
            float remainingAfterStep = Math.Abs(MathHelper.WrapAngle(fieldReleaseAngle - nextAngle));
            float nextDroopProgress = remainingAfterStep * radius <= FieldSurfaceBrakeDistance
                ? MathHelper.SmoothStep(
                    1f,
                    0f,
                    MathHelper.Clamp(
                        remainingAfterStep * radius / FieldSurfaceBrakeDistance,
                        0f,
                        1f))
                : 0f;
            nextDroopProgress = Math.Min(nextDroopProgress, fieldDroopProgress + 0.1f);
            Vector2 surfaceTarget = parent.Center + nextAngle.ToRotationVector2() * radius;
            Vector2 target = surfaceTarget + Vector2.UnitY * (FieldSurfaceDroopPixels * nextDroopProgress);
            Vector2 travel = target - center;
            Vector2 allowed = Collision.TileCollision(center - new Vector2(5f), travel, 10, 10);
            if (allowed != travel || Collision.SolidCollision(target - new Vector2(4f), 8, 8))
            {
                if (allowed != travel) center += allowed;
                BeginSurfaceSplash(travel, false);
                return;
            }
            if (!CanUseFieldSurface(parent, surfaceTarget))
            {
                BeginSurfaceSplash(travel, false);
                return;
            }
            center = target;
            fieldAngle = nextAngle;
            fieldDroopProgress = nextDroopProgress;
            age++;
            if (remainingAfterStep * radius <= FieldSurfaceStopDistance || age >= FieldSurfaceMaxAgeTicks)
            {
                fieldDrooping = true;
                fieldHangAge = 0;
            }
        }

        private static bool CanUseFieldSurface(Projectile parent, Vector2 surfaceAnchor)
        {
            return WaterBallLiquidSystem.IsExposedFieldSurface(parent, surfaceAnchor)
                && HasClearDownwardSpace(surfaceAnchor);
        }

        private static bool HasClearDownwardSpace(Vector2 surfaceAnchor)
        {
            Vector2 topLeft = surfaceAnchor
                - new Vector2(DropletWidth, DropletHeight) * 0.5f;
            Vector2 allowed = Collision.TileCollision(
                topLeft,
                Vector2.UnitY * FieldSurfaceDownwardClearance,
                DropletWidth,
                DropletHeight,
                fallThrough: false,
                fall2: false,
                gravDir: 1);
            return allowed.Y >= FieldSurfaceDownwardClearance - 0.001f;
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

        private void BeginSurfaceSplash(Vector2 impactVelocity, bool inset = true)
        {
            splashing = true;
            splashAge = 0;
            velocity = Vector2.Zero;

            Vector2 surfaceNormal = Math.Abs(impactVelocity.Y) >= Math.Abs(impactVelocity.X)
                ? new Vector2(0f, impactVelocity.Y > 0f ? -1f : 1f)
                : new Vector2(impactVelocity.X > 0f ? -1f : 1f, 0f);
            if (inset) center -= surfaceNormal * SurfaceSplashInset;
        }

        private void GetVisualShape(out float outerRadius, out float innerRadius, out float formation)
        {
            if (fieldSurface)
            {
                float hangProgress = fieldDrooping
                    ? MathHelper.Clamp(fieldHangAge / (float)FieldSurfaceHangTicks, 0f, 1f)
                    : 0f;
                formation = hangProgress;
                outerRadius = MathHelper.Lerp(
                    FieldSurfaceRimOuterRadius,
                    FieldSurfaceHangOuterRadius,
                    hangProgress);
                innerRadius = MathHelper.Lerp(
                    FieldSurfaceRimInnerRadius,
                    FieldSurfaceHangInnerRadius,
                    hangProgress);
                return;
            }

            if (releasedFromField != null)
            {
                float releaseProgress = MathHelper.SmoothStep(
                    0f,
                    1f,
                    MathHelper.Clamp(
                        fallAge / (float)FieldSurfaceReleaseGrowthTicks,
                        0f,
                        1f));
                formation = 1f;
                outerRadius = MathHelper.Lerp(
                    FieldSurfaceHangOuterRadius,
                    3.5f,
                    releaseProgress);
                innerRadius = MathHelper.Lerp(
                    FieldSurfaceHangInnerRadius,
                    1.45f,
                    releaseProgress);
                return;
            }

            float rollProgress = buoyant ? MathHelper.Clamp(age / 14f, 0f, 1f) : released
                ? 1f
                : MathHelper.Clamp(
                    surfaceRollProgress / (float)surfaceRollTicks,
                    0f,
                    1f);
            formation = MathHelper.SmoothStep(0f, 1f, rollProgress);
            outerRadius = MathHelper.Lerp(0.6f, 3.5f, formation);
            innerRadius = MathHelper.Lerp(0.25f, 1.45f, formation);
        }

        internal void Draw(
            Color lightColor,
            Color attachedPulseColor,
            Color waterBallTint,
            float opacity = 1f)
        {
            if (splashing)
            {
                DrawSurfaceSplash(lightColor, waterBallTint, opacity);
                return;
            }

            Vector2 drawPosition = center - Main.screenPosition;
            float droop = fieldSurface ? fieldDroopProgress : 0f;
            int timeLeft = fieldSurface || buoyant ? 30 : released
                ? FallingLifetimeTicks - fallAge
                : FallingLifetimeTicks - age;
            float fade = timeLeft < 15
                ? MathHelper.Clamp(timeLeft / 15f, 0f, 1f)
                : 1f;
            fade *= opacity;
            Texture2D pixel = TextureAssets.MagicPixel.Value;

            GetVisualShape(out float outerRadius, out float innerRadius, out float formation);
            Color innerBaseColor = Color.Lerp(
                FoamOuterColor,
                FoamInnerColor,
                formation);
            Color outerColor = released
                ? WaterBall.ApplyWaterBallTint(
                    WaterBall.ApplyWaterBallLighting(
                        FoamOuterColor,
                        lightColor),
                    waterBallTint)
                : MultiplyColor(FoamOuterColor, attachedPulseColor);
            Color innerColor = released
                ? WaterBall.ApplyWaterBallTint(
                    WaterBall.ApplyWaterBallLighting(
                        innerBaseColor,
                        lightColor),
                    waterBallTint)
                : MultiplyColor(innerBaseColor, attachedPulseColor);

            if (droop > 0f)
            {
                DrawSoftEllipse(
                    pixel,
                    drawPosition,
                    outerRadius * MathHelper.Lerp(1f, FieldSurfaceDroopWidthScale, droop),
                    outerRadius * MathHelper.Lerp(1f, FieldSurfaceDroopHeightScale, droop),
                    outerColor * fade);
                DrawSoftEllipse(
                    pixel,
                    drawPosition,
                    innerRadius * MathHelper.Lerp(1f, FieldSurfaceDroopWidthScale, droop),
                    innerRadius * MathHelper.Lerp(1f, FieldSurfaceDroopHeightScale, droop),
                    innerColor * fade);
            }
            else
            {
                DrawSoftCircle(pixel, drawPosition, outerRadius, outerColor * fade);
                DrawSoftCircle(pixel, drawPosition, innerRadius, innerColor * fade);
            }
        }

        private void DrawSurfaceSplash(
            Color lightColor,
            Color waterBallTint,
            float opacity)
        {
            float progress = MathHelper.Clamp(
                splashAge / (float)SplashLifetimeTicks,
                0f,
                1f);
            float spread = MathHelper.SmoothStep(0f, 1f, progress);
            float fade = (1f - MathHelper.SmoothStep(0f, 1f, progress)) * opacity;
            Vector2 drawPosition = center - Main.screenPosition;
            float splashScale = 1f;
            if (fieldSurface && !released)
            {
                GetVisualShape(out float dropletOuterRadius, out _, out _);
                splashScale = MathHelper.Clamp(dropletOuterRadius / 3.5f, 0.05f, 1f);
            }
            Color splashOuterColor = WaterBall.ApplyWaterBallTint(
                WaterBall.ApplyWaterBallLighting(
                    FoamOuterColor,
                    lightColor),
                waterBallTint);
            Color splashInnerColor = WaterBall.ApplyWaterBallTint(
                WaterBall.ApplyWaterBallLighting(
                    FoamInnerColor,
                    lightColor),
                waterBallTint);

            DrawSoftEllipse(
                TextureAssets.MagicPixel.Value,
                drawPosition,
                MathHelper.Lerp(3.5f, 8.5f, spread) * splashScale,
                MathHelper.Lerp(3.5f, 5.5f, spread) * splashScale,
                splashOuterColor * fade);
            DrawSoftEllipse(
                TextureAssets.MagicPixel.Value,
                drawPosition,
                MathHelper.Lerp(1.45f, 4.5f, spread) * splashScale,
                MathHelper.Lerp(1.45f, 3f, spread) * splashScale,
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
