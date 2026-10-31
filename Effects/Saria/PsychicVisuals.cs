using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using SariaMod.Performance;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    internal sealed class PsychicVisuals
    {
        internal const float Duration = 9.6f, BurstTime = 5.05f;
        private Projectile owner;
        private int age;
        private Vector2 visualSize = new(48f);
        private bool backDrawn;
        private float previousDustTime;
        private readonly record struct Ring(float Birth, Vector2 Center, float Size, float Phase, float Depth, float FadeStart, float FadeEnd);
        private readonly record struct Incoming(float Birth, Vector2 Start, Vector2 End, float Radius, float Life, float Depth);
        private static readonly Ring[] rings =
        {
            new(1.05f, new(-21, -6), 15, 0.2f, -0.7f, 2.85f, 4f),
            new(1.36f, new(18, -18), 9, 2.1f, 0.4f, 3.25f, 4.45f),
            new(1.7f, new(10, 14), 7, 4.4f, 0.8f, 3.65f, 4.85f),
            new(2.05f, new(-29, -3), 25, 3.2f, -0.4f, 6.45f, 9.05f),
            new(2.3f, new(18, -28), 13, 5.3f, -0.5f, 6.23f, 8.83f),
            new(2.58f, new(29, 10), 20, 1.6f, 0.6f, 6.36f, 8.96f),
            new(2.86f, new(-9, 24), 11, 0.7f, 0.7f, 6.2f, 8.8f),
            new(3.12f, new(-29, 22), 8, 3.8f, -0.6f, 6.14f, 8.74f),
            new(3.42f, new(35, -11), 6, 5.8f, 0.5f, 6.11f, 8.71f)
        };
        private static readonly Incoming[] incoming =
        {
            new(1.35f, new(-100, -29), new(-13, -6), 43, 2.65f, -0.6f),
            new(1.64f, new(96, 26), new(14, 5), 37, 2.75f, 0.5f),
            new(1.93f, new(-86, 43), new(-7, 13), 36, 2.65f, 0.6f),
            new(2.22f, new(78, -48), new(10, -16), 40, 2.6f, -0.5f)
        };
        internal static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
        internal static float Ramp(float t, float a, float b) => Smooth((t - a) / (b - a));
        internal static Vector2 ShortTrailMotion(Vector2 prior, Vector2 movement, float scale)
        {
            float limit = Math.Max(0.001f, scale);
            if (movement.LengthSquared() > 48f * 48f * limit * limit) return Vector2.Zero;
            Vector2 motion = Vector2.Lerp(prior, movement, 0.5f);
            float speed = motion.Length();
            return speed > 1.5f * limit ? motion * (1.5f * limit / speed) : motion;
        }
        private static float Window(float t, float start, float attack, float release, float end)
            => Ramp(t, start, attack) * (1f - Ramp(t, release, end));
        private static Vector2 Polar(float a, float r, float flatten = 1f) => new(MathF.Cos(a) * r, MathF.Sin(a) * r * flatten);
        private static float Depth(float d, bool front) { float w = Smooth((d + 0.23f) / 0.46f); return front ? w : 1f - w; }
        private static Color C(int r, int g, int b) => new(r, g, b);
        internal static float AnimationTime(float age)
        {
            if (age <= Psychic.BurstTick) return age / Psychic.BurstTick * BurstTime;
            float progress = (age - Psychic.BurstTick) / Psychic.FadeTicks;
            // Spend more of the existing ending on the burst's traveling pulse.
            // The damage cue and final fade still land on the same game ticks.
            return BurstTime + progress * (.5f + .5f * progress) * (Duration - BurstTime);
        }
        internal static float Envelope(int age)
        {
            if (age < Psychic.FormationTicks) return MathHelper.SmoothStep(0.05f, 1f, age / (float)Psychic.FormationTicks);
            if (age < Psychic.FormationTicks + Psychic.HoldTicks) return 1f;
            if (age < Psychic.BurstTick) return MathHelper.SmoothStep(1f, 0.04f,
                (age - Psychic.FormationTicks - Psychic.HoldTicks) / (float)Psychic.ImplosionTicks);
            return MathHelper.Lerp(0.12f, 1.3f, Math.Clamp((age - Psychic.BurstTick) / Psychic.FadeTicks, 0f, 1f));
        }
        internal float Time => owner?.ModProjectile is SlowedPsychic ? age / 60f
            : owner?.ModProjectile is Psychic { IsEmptyCast: true } ? Math.Min(4.8f, AnimationTime(age)) : AnimationTime(age);
        internal static float GetScale(Vector2 size) => Math.Clamp(Math.Max(size.X / 40f, size.Y / 50f), 0.65f, 8f);
        private float Opacity => owner?.ModProjectile is Psychic { IsEmptyCast: true } psychic && psychic.FadeStart >= 0
            ? 1f - Ramp(age, psychic.FadeStart, psychic.FadeStart + Psychic.FadeTicks) : 1f;
        internal bool IsActive => owner != null && owner.active;

        internal void Update(Projectile projectile, int nextAge, Vector2 size)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorRingUpdate);
            owner = projectile;
            age = nextAge;
            if (projectile.ModProjectile is not Psychic { IsEmptyCast: true, FadeStart: >= 0 } || age <= 1)
                visualSize = size;
            projectile.alpha = (int)(255f * (1f - Opacity));
            // Retain the existing gameplay projectile metadata; the sprite animation
            // has its own size and clock and never changes the hitbox or damage tick.
            projectile.scale = Math.Clamp(Math.Min(size.X, size.Y) / 48f, 0.65f, 2f)
                * (projectile.ModProjectile is Psychic { IsEmptyCast: true } ? Ramp(age, 0, Psychic.FormationTicks) : Envelope(age));
            PsychicVisualSystem.Register(this, projectile, (int)projectile.ai[0] - 1);
            RegisterForStacks();
            PsychicDustVisuals.Emit(projectile, previousDustTime, Time, GetScale(visualSize), Opacity,
                projectile.ModProjectile is not Psychic { IsEmptyCast: true });
            previousDustTime = Time;
        }

        internal Color TargetTint(out float amount)
        {
            float t = Time;
            amount = Window(t, 1.05f, 1.8f, 5.7f, 7f) * 0.58f * Opacity;
            return Color.Lerp(C(255, 40, 50), C(255, 75, 220), Ramp(t, 2.3f, 4.3f));
        }

        // Stacks (2026-10-31): 100 Psychics cast on one spot from the Testing Staff
        // drew 100 full sets of ring artwork, twice (back and front): 181 ms a frame
        // on the graphics card. Psychics of the same kind at nearly the same spot,
        // size, fade and moment in their animation look identical, so only the
        // first StackKeep of such a stack draw, each standing for its share of the
        // rest (PsychicSpriteBatch.StackWeight), and the stack looks the same.
        private const int StackKeep = 3;
        private const float StackDistance = 16f, StackTime = .05f, StackScale = .05f, StackOpacity = .05f;
        private static readonly PsychicVisuals[] tickVisuals = new PsychicVisuals[Main.maxProjectiles];
        private static readonly int[] leaders = new int[Main.maxProjectiles];
        private static readonly int[] leaderKept = new int[Main.maxProjectiles];
        private static readonly int[] leaderHidden = new int[Main.maxProjectiles];
        private static int tickCount;
        private static uint registryTick = uint.MaxValue, groupedTick = uint.MaxValue;
        private float stackWeight = 1f;
        private int stackLeader;
        private uint stackTick = uint.MaxValue;

        private void RegisterForStacks()
        {
            if (registryTick != Main.GameUpdateCount) { registryTick = Main.GameUpdateCount; tickCount = 0; }
            if (tickCount < tickVisuals.Length) tickVisuals[tickCount++] = this;
        }

        private static bool SameLook(PsychicVisuals a, PsychicVisuals b)
            => a.owner.ModProjectile.GetType() == b.owner.ModProjectile.GetType()
                && Vector2.DistanceSquared(a.owner.Center, b.owner.Center) < StackDistance * StackDistance
                && Math.Abs(a.Time - b.Time) < StackTime
                && Math.Abs(GetScale(a.visualSize) - GetScale(b.visualSize)) < StackScale
                && Math.Abs(a.Opacity - b.Opacity) < StackOpacity
                && (a.owner.ModProjectile is Psychic { IsEmptyCast: true }) == (b.owner.ModProjectile is Psychic { IsEmptyCast: true });

        private static void GroupStacks()
        {
            if (groupedTick == registryTick) return;
            groupedTick = registryTick;
            int leaderCount = 0;
            for (int i = 0; i < tickCount; i++)
            {
                PsychicVisuals visual = tickVisuals[i];
                visual.stackTick = groupedTick;
                visual.stackWeight = 1f;
                visual.stackLeader = -1;
                if (!visual.IsActive) continue;
                for (int l = 0; l < leaderCount; l++)
                {
                    if (!SameLook(visual, tickVisuals[leaders[l]])) continue;
                    visual.stackLeader = l;
                    if (leaderKept[l] < StackKeep) leaderKept[l]++;
                    else { leaderHidden[l]++; visual.stackWeight = 0f; }
                    break;
                }
                if (visual.stackLeader >= 0) continue;
                visual.stackLeader = leaderCount;
                leaders[leaderCount] = i; leaderKept[leaderCount] = 1; leaderHidden[leaderCount] = 0;
                leaderCount++;
            }
            for (int i = 0; i < tickCount; i++)
            {
                PsychicVisuals visual = tickVisuals[i];
                if (visual.stackLeader >= 0 && visual.stackWeight > 0f)
                    visual.stackWeight = 1f + leaderHidden[visual.stackLeader] / (float)leaderKept[visual.stackLeader];
            }
        }

        private void DrawStacked(Vector2 center, bool back, bool front)
        {
            GroupStacks();
            float weight = stackTick == groupedTick ? stackWeight : 1f;
            if (weight <= 0f) return;
            PsychicSpriteBatch.StackWeight = weight;
            try { DrawAt(center, Time, GetScale(visualSize), Opacity, back, front, owner.ModProjectile is not Psychic { IsEmptyCast: true }); }
            finally { PsychicSpriteBatch.StackWeight = 1f; }
        }

        internal void DrawBack(Vector2 screenPosition)
        {
            if (!IsActive) return;
            DrawStacked(owner.Center - screenPosition, true, false);
            backDrawn = true;
        }

        internal void Draw(Projectile projectile, int nextAge, Vector2 size)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            owner = projectile; age = nextAge;
            if (projectile.ModProjectile is not Psychic { IsEmptyCast: true, FadeStart: >= 0 }) visualSize = size;
            bool deferredFront = PsychicVisualSystem.QueueFront(this, projectile);
            if (!backDrawn || !deferredFront)
                DrawStacked(projectile.Center - Main.screenPosition, !backDrawn, !deferredFront);
            backDrawn = false;
        }

        internal void DrawFront(Vector2 screenPosition)
        {
            if (!IsActive) return;
            DrawStacked(owner.Center - screenPosition, false, true);
        }

        internal static void DrawAt(Vector2 center, float time, float scale, float opacity = 1f,
            bool back = true, bool front = true, bool erupt = true)
        {
            if (opacity <= 0f || time <= 0f || time >= Duration) return;
            float extent = scale * 180f;
            if (center.X + extent < 0 || center.Y + extent < 0 || center.X - extent > Main.screenWidth
                || center.Y - extent > Main.screenHeight) return;
            using var timing = LocatorVisualDiagnostics.Measure(PerformanceCategory.LocatorRingDraw);
            PsychicSpriteBatch.Prepare();
            var previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch);
            Main.spriteBatch.End();
            try
            {
                PsychicSpriteBatch.Begin(center, scale, opacity);
                PsychicSpriteBatch.SetTransform(previous.Transform);
                if (back)
                {
                    Background(time);
                    if (erupt) Ribbons(time);
                    Shell(time, false); Flares(time, false);
                    IncomingCircles(time, false); Circles(time, false);
                }
                if (front)
                {
                    Shell(time, true); Flares(time, true); IncomingCircles(time, true);
                    Circles(time, true);
                    if (erupt) Eruption(time);
                }
                PsychicSpriteBatch.Flush();
            }
            finally { previous.Restore(Main.spriteBatch); }
        }

        internal static void DrawHeadFlash(Vector2 center, float progress, float scale, float opacity,
            float rotation, bool front)
        {
            if (progress <= 0f || progress >= 1f || opacity <= 0f || scale <= 0f) return;
            float extent = scale * 72f;
            if (center.X + extent < 0 || center.Y + extent < 0 || center.X - extent > Main.screenWidth
                || center.Y - extent > Main.screenHeight) return;
            float fade = Window(progress, 0f, 0.16f, 0.42f, 1f);
            float swell = HeadSwell(progress);
            float rearExpansion = 1f + 0.35f * Smooth((progress - 0.28f) / 0.72f);
            PsychicSpriteBatch.Prepare();
            var previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch);
            Main.spriteBatch.End();
            try
            {
                PsychicSpriteBatch.Begin(center, scale * 1.28f, fade * opacity * (front ? 0.34f : 0.64f));
                PsychicSpriteBatch.SetTransform(previous.Transform);
                if (!front)
                    Sprite(4, Vector2.Zero, 0.7f * swell, C(109, 28, 154), 0.3f);
                else
                    Sprite(4, new Vector2(0f, 6f), 0.66f * swell, C(224, 87, 221), 0.95f);
                float pulse = Window(progress, .25f, .32f, .52f, .78f);
                if (pulse > 0f)
                    Sprite(6, Vector2.Zero, .62f * swell * rearExpansion, Color.White, pulse * .65f,
                        rotation, mask: 4, parameter: Math.Clamp((progress - .25f) / .53f, 0f, 1f));
                for (int echo = 2; echo >= 1; echo--)
                {
                    float earlier = Math.Max(0f, progress - echo / 18f);
                    float strength = (echo == 1 ? 0.11f : 0.045f) * Ramp(earlier, 0f, 0.18f);
                    float earlierSwell = HeadSwell(earlier);
                    float earlierExpansion = front ? 1f : 1f + 0.35f * Smooth((earlier - 0.28f) / 0.72f);
                    Sprite(2, Vector2.Zero, 0.52f * earlierSwell * earlierExpansion, Color.White, strength,
                        rotation + earlier * MathHelper.Pi, light: 0.8f, halo: 0.5f, mask: 2, parameter: earlier * 3f);
                    for (int i = 0; i < 2; i++)
                    {
                        float angle = rotation + i * MathHelper.Pi + earlier * 0.8f;
                        Sprite(11, Polar(angle, 7f, 0.8f), (0.11f + i * 0.025f) * earlierSwell,
                            Color.Lerp(C(240, 117, 227), C(137, 99, 255), earlier), strength * 0.5f,
                            -angle, light: 0.8f, halo: 0.4f);
                    }
                }
                Sprite(2, Vector2.Zero, 0.52f * swell * (front ? 1f : rearExpansion), Color.White, 0.8f,
                    rotation + progress * MathHelper.Pi, light: 0.8f, mask: 2, parameter: progress * 3f);
                for (int i = 0; i < 2; i++)
                {
                    float angle = rotation + i * MathHelper.Pi + progress * 0.8f;
                    Vector2 point = Polar(angle, 7f, 0.8f);
                    Sprite(11, point, (0.11f + i * 0.025f) * swell,
                        Color.Lerp(C(240, 117, 227), C(137, 99, 255), progress), front ? 0.3f : 0.45f,
                        -angle, light: 0.8f);
                }
                if (front) Sprite(1, Vector2.Zero, 0.5f * swell, C(220, 206, 255), 0.2f, rotation, light: 0.8f);
                PsychicSpriteBatch.Flush();
            }
            finally { previous.Restore(Main.spriteBatch); }
        }

        private static float HeadSwell(float progress)
            => 1f + .16f * (1f - Smooth(progress / .18f))
                + .1f * Smooth((progress - .18f) / .27f) + .4f * Smooth((progress - .45f) / .55f);

        private static void Sprite(int texture, Vector2 position, float scale, Color color, float alpha = 1f,
            float rotation = 0f, float aspect = 1f, float light = 0f, float halo = 0f,
            int mask = 0, float parameter = 0f, bool originalColor = false)
            => PsychicSpriteBatch.Sprite(texture, position, scale, color, alpha, rotation, aspect, light, halo, mask, parameter, originalColor);
        private static int Half(int texture, int side) => texture == 9
            ? side < 0 ? PsychicSpriteBatch.Left9 : PsychicSpriteBatch.Right9
            : side < 0 ? PsychicSpriteBatch.Left10 : PsychicSpriteBatch.Right10;

        private static void Background(float t)
        {
            float build = Ramp(t, 0.7f, 1.65f), fade = 1f - Ramp(t, 6.5f, 8.9f);
            float red = Window(t, 1.1f, 1.6f, 3.4f, 4.7f);
            Color color = Color.Lerp(Color.Lerp(C(65, 7, 75), C(93, 0, 23), red), C(83, 13, 137), Ramp(t, 2.45f, 3.65f));
            Sprite(4, new(0, -7), 3.2f * MathHelper.Lerp(0.9f, 1, build), color, 0.44f * build * fade);
            Sprite(7, new(-16, -14), 2.55f, C(72, 4, 52), 0.25f * build * fade);
            Sprite(3, new(0, -7), 2.38f, C(98, 8, 103), 0.18f * build * fade);
        }

        private static void Ribbons(float t)
        {
            Span<Vector2> points = stackalloc Vector2[25];
            for (int ribbon = 0; ribbon < 5; ribbon++)
            {
                float age = t - (BurstTime - 0.18f + ribbon * 0.13f);
                float opacity = Window(age, 0f, 0.16f, 0.46f, 1.3f);
                if (opacity <= 0f) continue;
                float reach = Ramp(age, 0f, 0.8f);
                float angle = ribbon * 2.39996f + 0.35f;
                float bend = (ribbon % 2 == 0 ? 1f : -1f) * 0.8f;
                for (int i = 0; i < points.Length; i++)
                {
                    float p = i / (float)(points.Length - 1);
                    float radius = MathHelper.Lerp(45f + reach * 20f, 80f + reach * 90f, p);
                    points[i] = Polar(angle + bend * p * p + age * 0.22f, radius, 0.9f);
                }
                PsychicSpriteBatch.Ribbon(points, 0.48f, opacity * 0.85f);
            }
        }

        private static void Shell(float t, bool front)
        {
            float build = Ramp(t, 0, 0.9f), expansion = Ramp(t, BurstTime, 7.5f), fade = 1 - Ramp(t, 6.2f, 9.3f);
            float scale = MathHelper.Lerp(0.87f, 1, build) * (1 + expansion * 0.18f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * MathHelper.TwoPi / 8 + t * (0.29f + i % 3 * 0.045f);
                float weight = Depth(MathF.Sin(a), front);
                Vector2 p = Polar(a, 9 + 7 * expansion, 0.7f) + new Vector2(0, -7);
                Color color = Color.Lerp(C(91, 45, 255), C(235, 54, 232), (MathF.Sin(a + 1) + 1) / 2);
                float alpha = (0.19f + 0.045f * MathF.Sin(t * 1.1f + i)) * Ramp(t, 0.45f, 1.3f) * fade * weight;
                Sprite(Half(i % 3 == 0 ? 9 : 10, i % 2 == 0 ? -1 : 1), p, (2.25f + 0.12f * i) * scale,
                    color, alpha, a * 0.7f, 0.78f + 0.16f * MathF.Sin(a + 0.8f), 0.8f, 0.3f);
            }
            Sprite(2, new(0, -7), 2.48f * scale, Color.White,
                0.72f * build * fade * (front ? 0.48f : 0.52f), light: 0.8f, halo: 0.2f, mask: 2, parameter: t);
            if (front) Sprite(1, new(0, -7), 2.65f * scale, C(209, 218, 255), 0.14f * build * fade, light: 0.8f);
        }

        private static void Flares(float t, bool front)
        {
            float fade = Window(t, 1.05f, 2.1f, 6.2f, 9.5f), release = Ramp(t, BurstTime, 8.8f);
            for (int i = 0; i < 7; i++)
            {
                float a = i * 2.39996f + t * 0.43f, weight = Depth(MathF.Sin(a), front);
                Vector2 p = Polar(a, 32 + 10 * MathF.Sin(i * 3.2f) + release * 25, 0.9f) + new Vector2(0, -8 - release * 8);
                float scale = (1.7f + 0.3f * MathF.Sin(i * 2.4f)) * (1 + release * 0.16f);
                Sprite(PsychicSpriteBatch.Curl8, p, scale, Color.Lerp(C(109, 13, 125), C(207, 80, 224), release),
                    fade * weight * 0.52f, a + 0.9f, 1.05f, 0.7f, 0.1f);
                Sprite(Half(10, i % 2 == 0 ? -1 : 1), p, scale * 0.95f,
                    Color.Lerp(C(169, 39, 213), C(232, 151, 250), release), fade * weight * 0.23f,
                    a + 1.2f, 1.12f, 0.8f);
            }
        }

        internal static void IncomingPose(int index, float t, out Vector2 center, out float radius,
            out float alpha, out float hollow, out Color color)
        {
            Incoming c = incoming[index];
            float u = (t - c.Birth) / c.Life, travel = Smooth(u);
            center = Vector2.Lerp(c.Start, c.End, travel);
            radius = c.Radius * (1 + 0.12f * travel);
            alpha = Smooth(u / 0.2f) * (1 - Ramp(u, 0.58f, 1));
            hollow = Ramp(u, 0.3f, 0.84f);
            color = Color.Lerp(Color.Lerp(C(255, 226, 82), C(255, 67, 76), Ramp(u, 0.12f, 0.48f)),
                C(207, 37, 206), Ramp(u, 0.35f, 0.78f));
        }

        private static void IncomingCircles(float t, bool front)
        {
            for (int i = 0; i < incoming.Length; i++)
            {
                IncomingPose(i, t, out Vector2 p, out float radius, out float alpha, out float hollow, out Color color);
                alpha *= Depth(incoming[i].Depth, front);
                Sprite(6, p, radius / 27, color, alpha * 0.62f, light: 1, halo: 0.48f, mask: 1, parameter: hollow);
                Sprite(11, p, radius / 31, color, alpha * hollow * 0.4f, light: 0.8f, halo: 0.3f);
            }
        }

        internal static void RingPose(int index, float t, out Vector2 center, out float radius,
            out float alpha, out Color color, out float release, out float depth)
        {
            Ring r = rings[index];
            float onset = Ramp(t, r.Birth, r.Birth + 0.44f);
            float warm = Window(t, r.Birth + 0.22f, r.Birth + 0.5f, r.Birth + 1, r.Birth + 1.65f);
            float mature = Ramp(t, r.Birth + 0.85f, r.Birth + 1.65f);
            float orbit = MathF.Pow(Math.Clamp(t - 4.25f, 0, 0.85f), 2) * 0.85f;
            center = r.Center.RotatedBy(orbit) + new Vector2(3.4f * MathF.Sin(t * 0.75f + r.Phase), 2.2f * MathF.Cos(t * 0.6f + r.Phase));
            release = Ramp(t, BurstTime + 0.13f, 7.85f);
            center += Polar(center.ToRotation() + release * 0.23f, release * (27 + r.Size * 0.4f));
            radius = r.Size * (1 + 0.7f * Ramp(t, r.Birth, r.Birth + 3.4f)) * (1 + 0.16f * release);
            alpha = onset * (1 - Ramp(t, r.FadeStart, r.FadeEnd));
            color = Color.Lerp(Color.Lerp(C(239, 238, 255), C(245, 108, 111), warm),
                C((int)(181 + 24 * MathF.Sin(index)), 64, 211), mature);
            depth = r.Depth + 0.14f * MathF.Sin(t * 0.65f + r.Phase);
        }

        private static void Circles(float t, bool front)
        {
            for (int i = 0; i < rings.Length; i++)
            {
                RingPose(i, t, out Vector2 p, out float radius, out float alpha, out Color color, out float release, out float depth);
                alpha *= Depth(depth, front);
                float full = 1 - Ramp(release, 0.32f, 0.88f);
                Sprite(11, p, radius / 31, color, alpha * 0.66f * full, light: 0.8f, halo: 0.55f);
                for (int side = -1; side <= 1; side += 2)
                {
                    float a = rings[i].Phase + release * 0.75f;
                    Vector2 offset = Polar(a + (side == 1 ? 0 : MathHelper.Pi), release * radius * 0.32f);
                    Sprite(Half(side == -1 ? 9 : 10, side), p + offset, radius / 27 * (1 + release * 0.15f),
                        color, alpha * (1 - full) * 0.7f, a, light: 0.8f, halo: 0.35f);
                }
            }
        }

        internal static void Eruption(float t)
        {
            float flash = Window(t, 4.85f, 5.17f, 5.42f, 6.23f), progress = Ramp(t, 4.85f, 6.7f);
            float sphere = Window(t, 5.05f, 5.5f, 6.1f, 7.55f), radius = MathHelper.Lerp(9, 77, progress);
            Sprite(6, new(0, -1), radius / 27, Color.Lerp(C(255, 244, 226), C(245, 153, 255), progress), flash * 0.95f, light: 1, halo: 1.4f);
            Sprite(4, new(0, -1), radius / 20, C(172, 69, 245), sphere * 0.42f, light: 0.9f, halo: 0.7f);
            Sprite(11, new(0, -1), radius / 31, C(232, 144, 255), sphere * 0.38f, light: 1, halo: 0.65f);
            float sparkle = Window(t, 4.9f, 5.16f, 5.48f, 6.42f);
            Sprite(PsychicSpriteBatch.Shimmer, new(0, -1), MathHelper.Lerp(0.3f, 3.6f, Ramp(t, 4.9f, 5.46f)),
                C(255, 245, 235), sparkle, t * 0.2f, light: 1, halo: 0.9f);
            EruptionRipple(t);
        }

        internal static void EruptionRipple(float t)
        {
            float opacity = Window(t, 5.2f, 5.45f, 6.05f, 6.45f) * 0.82f;
            if (opacity <= 0f) return;
            float radius = MathHelper.Lerp(9f, 77f, Ramp(t, 4.85f, 6.7f));
            Sprite(6, new(0f, -1f), radius / 27f, Color.White, opacity,
                mask: 4, parameter: Math.Clamp((t - 5.2f) / 1.25f, 0f, 1f));
        }

        internal void Clear() { owner = null; backDrawn = false; previousDustTime = 0f; }
    }
}
