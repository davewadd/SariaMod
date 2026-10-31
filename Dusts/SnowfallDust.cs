using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Dusts
{
    /// <summary>
    /// Local snowfall with hidden, colliding ascent and independently drifting descent.
    /// Use TrySpawn instead of NewDust: each flake owns three real dust-pool slots.
    /// </summary>
    public sealed class SnowfallDust : ModDust
    {
        public const int SlotsPerFlake = 3;
        private const int MinimumCollisionSize = 4;
        internal const int FadeInTicks = 20;
        internal const int GroundFadeTicks = 90;
        internal const int MaximumSetupTicks = 180;
        internal const int MaximumLifetimeTicks = 1800;
        private const float Gravity = 0.2f;

        public override string Texture => "SariaMod/Gores/IceGore3";

        public static int EffectiveDustCapacity => Main.dust == null ? 0
            : Math.Max(0, Math.Min(Main.maxDustToDraw, Math.Min(Main.maxDust, Main.dust.Length)));

        public static int SpawnLimit => EffectiveDustCapacity * 2 / 3;

        /// <summary>
        /// Counts ordinary dust, flakes and their invisible reservation slots.
        /// Recount at admission because unrelated effects can spawn in the same tick.
        /// </summary>
        public static int CountActiveSlots()
        {
            int count = 0;
            int capacity = EffectiveDustCapacity;
            for (int i = 0; i < capacity; i++)
                if (Main.dust[i]?.active == true)
                    count++;
            return count;
        }

        public static bool TrySpawn(Vector2 origin, out Dust snow, float spreadRadius = 48f)
        {
            snow = null;
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu
                || Main.gamePaused || WorldGen.gen || !IsFinite(origin)
                || !float.IsFinite(spreadRadius))
                return false;

            int capacity = EffectiveDustCapacity;
            if (capacity < SlotsPerFlake || CountActiveSlots() + SlotsPerFlake > SpawnLimit)
                return false;

            // Most flakes stay small, with occasional larger flakes in the same wave.
            float scale = Main.rand.NextFloat() < 0.25f
                ? Main.rand.NextFloat(1f, 1.5f) : Main.rand.NextFloat(0.55f, 0.95f);
            int collisionSize = Math.Max(MinimumCollisionSize, (int)MathF.Ceiling(7f * scale));
            if (!TryFindSpawnPosition(origin, MathHelper.Clamp(spreadRadius, 0f, 160f),
                collisionSize, out Vector2 position))
                return false;

            var state = new SnowfallState
            {
                OwnerType = ModContent.DustType<SnowfallDust>(),
                ReservationType = ModContent.DustType<SnowfallReservationDust>(),
                CollisionSize = collisionSize,
                SpawnY = position.Y,
                HighestY = position.Y
            };
            try
            {
                state.Owner = Allocate(position, state.OwnerType, state, capacity);
                if (state.Owner == null)
                    return false;
                state.Reservation1 = Allocate(position, state.ReservationType, state, capacity);
                if (state.Reservation1 == null)
                    return false;
                state.Reservation2 = Allocate(position, state.ReservationType, state, capacity);
                if (state.Reservation2 == null || !state.IsIntact())
                    return false;

                state.SwayPhase = Main.rand.NextFloat(MathHelper.TwoPi);
                state.SwaySpeed = Main.rand.NextFloat(0.025f, 0.06f);
                state.SwayAmount = Main.rand.NextFloat(0.3f, 0.85f);
                state.Drift = Main.rand.NextFloat(-0.45f, 0.45f);
                state.FallSpeed = Main.rand.NextFloat(0.45f, 0.85f);
                state.VisibleLifetime = Main.rand.Next(360, 601);
                state.Owner.velocity = new Vector2(Main.rand.NextFloat(-2.5f, 2.5f), Main.rand.NextFloat(-14f, -8f));
                state.Owner.scale = scale;
                state.Owner.rotation = Main.rand.NextFloat(MathHelper.TwoPi);
                state.Committed = true;
                snow = state.Owner;
                // Existing half-capacity effects must see these physical reservations.
                VisualDustLimiter.RefreshCapacityCount();
                return true;
            }
            finally
            {
                if (!state.Committed)
                    state.Release();
            }
        }

        private static Dust Allocate(Vector2 position, int type, SnowfallState state, int capacity)
        {
            // Use the allocator's index, never mutate NewDustPerfect's failure sentinel.
            int index = Dust.NewDust(position, 0, 0, type, Alpha: 255, Scale: 1f);
            if (index < 0 || index >= capacity)
                return null;
            Dust dust = Main.dust[index];
            if (dust == null || !dust.active || dust.type != type)
                return null;
            dust.position = position;
            dust.velocity = Vector2.Zero;
            dust.customData = state; // Unique ownership token, including across slot reuse.
            return dust;
        }

        private static bool TryFindSpawnPosition(Vector2 origin, float radius, int collisionSize, out Vector2 position)
        {
            position = origin;
            if (!IsInsideWorld(origin, collisionSize) || Collision.SolidCollision(origin, collisionSize, collisionSize))
                return false;

            // A few local attempts, not a world/ceiling scan or a search of other flakes.
            // The clear path prevents a wider emitter placing snow across a room wall.
            for (int attempt = 0; attempt < 4 && radius > 0f; attempt++)
            {
                Vector2 candidate = origin + Main.rand.NextVector2Circular(radius, radius * 0.2f);
                if (IsInsideWorld(candidate, collisionSize)
                    && !Collision.SolidCollision(candidate, collisionSize, collisionSize)
                    && Collision.CanHitLine(origin, collisionSize, collisionSize,
                        candidate, collisionSize, collisionSize))
                {
                    position = candidate;
                    return true;
                }
            }
            return true; // In tight rooms, launch from the validated origin.
        }

        private static bool IsFinite(Vector2 position) => float.IsFinite(position.X) && float.IsFinite(position.Y);

        private static bool IsInsideWorld(Vector2 position, int collisionSize) => IsFinite(position)
            && position.X >= 32f && position.Y >= 32f
            && position.X + collisionSize < Main.maxTilesX * 16f - 32f
            && position.Y + collisionSize < Main.maxTilesY * 16f - 32f;

        public override void OnSpawn(Dust dust)
        {
            dust.noGravity = true;
            dust.noLight = true;
            dust.noLightEmittence = true;
            dust.alpha = 255;
            dust.frame = new Rectangle(0, 0, 7, 7);
        }

        public override bool Update(Dust dust)
        {
            if (dust.customData is not SnowfallState state || !ReferenceEquals(state.Owner, dust))
            {
                // Raw NewDust callers cannot create an unbudgeted visible flake.
                dust.active = false;
                return false;
            }
            if (!state.IsIntact() || !IsInsideWorld(dust.position, state.CollisionSize))
            {
                state.Release();
                return false;
            }

            state.Age++;
            if (state.Age >= MaximumLifetimeTicks
                || (!state.Descending && state.Age >= MaximumSetupTicks))
            {
                state.Release();
                return false;
            }

            if (state.GroundTicks == 0)
            {
                Vector2 desired = dust.velocity;
                if (state.Descending)
                {
                    desired.X = state.Drift + MathF.Sin(state.SwayPhase + state.Age * state.SwaySpeed) * state.SwayAmount;
                    desired.Y = Math.Min(state.FallSpeed, desired.Y + Gravity);
                }
                else
                {
                    desired.X *= 0.985f;
                    desired.Y += Gravity;
                }

                Vector2 previousPosition = dust.position;
                Vector2 clipped = Collision.TileCollision(dust.position, desired,
                    state.CollisionSize, state.CollisionSize, false, false);
                Vector4 slope = Collision.SlopeCollision(dust.position, clipped,
                    state.CollisionSize, state.CollisionSize, 0f, false);
                dust.velocity = new Vector2(slope.Z, slope.W);
                dust.position = new Vector2(slope.X, slope.Y) + dust.velocity;

                // A ceiling stops ascent, but only actual downward movement reveals it.
                if (!state.Descending)
                {
                    state.HighestY = Math.Min(state.HighestY, dust.position.Y);
                    if (dust.position.Y > previousPosition.Y + 0.001f)
                    {
                        state.Descending = true;
                        // Pay back actual ascent once, not the unobstructed launch height.
                        // High flakes can fall back through their source before aging out.
                        int returnTripTicks = (int)MathF.Ceiling(Math.Max(0f, state.SpawnY - state.HighestY) / state.FallSpeed);
                        state.VisibleLifetime = Math.Min(state.VisibleLifetime + returnTripTicks,
                            MaximumLifetimeTicks - state.Age);
                    }
                }
                if (state.Descending && desired.Y > 0f && dust.velocity.Y < desired.Y - 0.001f)
                {
                    state.GroundTicks = 1;
                    dust.velocity = Vector2.Zero;
                }
                dust.rotation += dust.velocity.X * 0.025f;
            }
            else
            {
                state.GroundTicks++;
            }

            if (state.Descending)
                state.DescentTicks++;
            float fadeIn = Math.Min(1f, state.DescentTicks / (float)FadeInTicks);
            float ageFade = MathHelper.Clamp((state.VisibleLifetime - state.DescentTicks) / 45f, 0f, 1f);
            float groundFade = 1f - state.GroundTicks / (float)GroundFadeTicks;
            state.Opacity = fadeIn * ageFade * Math.Max(0f, groundFade);
            dust.alpha = (int)(255f * (1f - state.Opacity));
            if (state.GroundTicks >= GroundFadeTicks || state.DescentTicks >= state.VisibleLifetime)
                state.Release();
            return false; // No vanilla gravity, shrink, lighting or extra physics pass.
        }

        public override Color? GetAlpha(Dust dust, Color lightColor)
        {
            if (dust.customData is not SnowfallState state || !ReferenceEquals(state.Owner, dust))
                return Color.Transparent;
            // Soft white/cool snow, one sprite and no dynamic light or additive pass.
            return new Color(215, 230, 245, 255) * state.Opacity;
        }

        internal static void ClearOwnedDust()
        {
            if (Main.dust == null)
                return;
            foreach (Dust dust in Main.dust)
                if (dust?.customData is SnowfallState state)
                    state.Release();
            VisualDustLimiter.RefreshCapacityCount();
        }
    }

    internal sealed class SnowfallState
    {
        internal int OwnerType;
        internal int ReservationType;
        internal Dust Owner;
        internal Dust Reservation1;
        internal Dust Reservation2;
        internal bool Committed;
        internal bool Descending;
        internal int Age;
        internal int DescentTicks;
        internal int GroundTicks;
        internal int VisibleLifetime;
        internal int CollisionSize;
        internal float SpawnY;
        internal float HighestY;
        internal float SwayPhase;
        internal float SwaySpeed;
        internal float SwayAmount;
        internal float Drift;
        internal float FallSpeed;
        internal float Opacity;

        internal bool IsIntact() => Owns(Owner, OwnerType)
            && Owns(Reservation1, ReservationType)
            && Owns(Reservation2, ReservationType)
            && !ReferenceEquals(Owner, Reservation1) && !ReferenceEquals(Owner, Reservation2)
            && !ReferenceEquals(Reservation1, Reservation2);

        private bool Owns(Dust dust, int expectedType) => dust != null && dust.active
            && dust.dustIndex >= 0 && dust.dustIndex < SnowfallDust.EffectiveDustCapacity
            && ReferenceEquals(Main.dust[dust.dustIndex], dust)
            && ReferenceEquals(dust.customData, this) && dust.type == expectedType;

        internal void Release()
        {
            ReleaseMember(Owner, OwnerType);
            ReleaseMember(Reservation1, ReservationType);
            ReleaseMember(Reservation2, ReservationType);
        }

        private void ReleaseMember(Dust dust, int expectedType)
        {
            // The object itself can be reused by vanilla. Never retire a new occupant.
            if (dust == null || dust.type != expectedType || !ReferenceEquals(dust.customData, this))
                return;
            dust.active = false;
            dust.customData = null;
        }
    }

    public sealed class SnowfallReservationDust : ModDust
    {
        public override string Texture => "SariaMod/Gores/IceGore3";

        public override void OnSpawn(Dust dust)
        {
            dust.noGravity = true;
            dust.noLight = true;
            dust.noLightEmittence = true;
            dust.alpha = 255;
            dust.scale = 0f;
            dust.frame = new Rectangle(0, 0, 7, 7);
        }

        public override bool Update(Dust dust)
        {
            if (dust.customData is not SnowfallState state)
                dust.active = false;
            else if (!state.IsIntact())
                state.Release();
            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor) => Color.Transparent;
    }

    public sealed class SnowfallDustSystem : ModSystem
    {
        public override void OnWorldLoad() => SnowfallDust.ClearOwnedDust();
        public override void OnWorldUnload() => SnowfallDust.ClearOwnedDust();
        public override void Unload() => SnowfallDust.ClearOwnedDust();
    }
}
