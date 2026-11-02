using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Dusts
{
    public class PsychicShimmerDust : ModDust
    {
        internal const int FrameSize = 22;
        internal const int FrameTicks = 12;
        internal const int Lifetime = FrameTicks * 6;
        internal const float PatternScale = 1.2f;
        internal const float GridStep = FrameSize * PatternScale * 0.5f;
        internal const float BarrierScale = PatternScale * 0.95f;
        internal const float BarrierGridStep = FrameSize * BarrierScale * 0.5f;
        internal const int FinishFillTicks = 24;
        internal const int FinishDuration = FinishFillTicks + FrameTicks * 3;

        private sealed class Shimmer
        {
            internal Dust Dust;
            internal Point Cell;
            internal Vector2 Center;
            internal int Age;
            internal int AnimationStepTicks = 1;
            internal int AnimationStepTick;
            internal bool Placed;
            internal float Scale = PatternScale;
            internal float Brightness = 1f;
            internal PatternHandle PatternOwner;
            internal int PatternIndex;
            internal bool HoldThirdFrame;
            internal bool FlickerOnExit;
            internal float SweepBrightness;
            internal bool Loose;
            internal Vector2 LooseVelocity;
            internal float SpinSpeed;
            internal float PatternRotation;
            internal Projectile FollowProjectile;
            internal int FollowIdentity;
            internal int FollowType;
            internal Vector2 FollowOffset;
            internal Color Tint = Color.White;
            internal bool PelletLight;
        }

        internal sealed class PatternHandle
        {
            internal List<Vector2> Offsets = new();
            internal BarrierGeometry Geometry;
            internal bool Initialized;
            internal int[] Emissions;
            internal float[] PendingImpacts;
            internal float[] ImpactOpacity;
            internal int[] ImpactDelays;
            internal Dust[] Particles;
            internal int ExitAge = -1;
            internal float[] FinishBaseOpacity;
            internal bool[] FinishDetached;
            internal bool FinishScattered;
            internal int AnimationAge = -1;
            internal float[] ParticleRotations;
        }

        internal sealed class BarrierGeometry
        {
            internal readonly float Radius;
            internal readonly List<Vector2> Offsets;
            internal readonly Vector2[] Directions;
            internal readonly float[] Distances, Opacities, Rims, FinishOpacities, Arrivals;
            internal readonly int[] Sectors, Bands;

            internal BarrierGeometry(float radius, List<Vector2> offsets)
            {
                Radius = radius;
                Offsets = offsets;
                int count = offsets.Count;
                Directions = new Vector2[count];
                Distances = new float[count];
                Opacities = new float[count];
                Rims = new float[count];
                FinishOpacities = new float[count];
                Arrivals = new float[count];
                Sectors = new int[count];
                Bands = new int[count];
                for (int i = 0; i < count; i++)
                {
                    Vector2 offset = offsets[i];
                    Distances[i] = offset.Length();
                    Directions[i] = offset.LengthSquared() < 1f ? Vector2.Zero : Vector2.Normalize(offset);
                    Opacities[i] = GetBarrierOpacity(offset, radius);
                    Rims[i] = MathHelper.Clamp(1f - Math.Abs(radius - Distances[i]) / (BarrierGridStep * 2.5f), 0f, 1f);
                    FinishOpacities[i] = GetFinishOpacity(offset, radius);
                    Arrivals[i] = Distances[i] / Math.Max(1f, radius + BarrierGridStep) * (FinishFillTicks - 4);
                    Sectors[i] = ((int)MathF.Floor(offset.ToRotation() * 8f / MathHelper.TwoPi) + 8) % 8;
                    Bands[i] = Math.Min(2, (int)(Distances[i] * 3f / Math.Max(1f, radius)));
                }
            }
        }

        private static readonly Dictionary<float, BarrierGeometry> barrierGeometry = new();
        private static readonly float[] startupRotations = CreateStartupRotations();
        private static readonly Vector2[] startupPivots = CreateStartupPivots();

        private static float[] CreateStartupRotations()
        {
            var rotations = new float[FrameTicks * 2 + 1];
            for (int age = 0; age < FrameTicks * 2; age++)
                rotations[age] = MathHelper.TwoPi * (1f - MathF.Pow(1f - age / (2f * FrameTicks), 3f));
            return rotations;
        }

        private static Vector2[] CreateStartupPivots()
        {
            var pivots = new Vector2[startupRotations.Length];
            for (int age = 0; age < pivots.Length; age++)
                pivots[age] = new Vector2(FrameSize * 0.5f - 4f).RotatedBy(startupRotations[age]);
            return pivots;
        }

        private static BarrierGeometry GetBarrierGeometry(float radius)
        {
            if (barrierGeometry.TryGetValue(radius, out BarrierGeometry geometry)) return geometry;
            geometry = new BarrierGeometry(radius, GetBarrierPatternOffsets(radius));
            // Bound shared geometry storage for scaled/custom previews.
            if (barrierGeometry.Count < 8) barrierGeometry.Add(radius, geometry);
            return geometry;
        }

        internal static void PrepareBarrierGeometry()
        {
            GetBarrierGeometry(Items.FlashBarrier.CoreDiameter * 0.5f);
            GetBarrierGeometry(Items.FlashBarrier.BarrierDiameter * 0.5f);
        }

        private static BarrierGeometry GeometryFor(PatternHandle pattern, float radius)
        {
            if (pattern.Geometry == null || pattern.Geometry.Radius != radius)
                pattern.Geometry = new BarrierGeometry(radius, pattern.Offsets);
            return pattern.Geometry;
        }

        internal sealed class TrailHandle
        {
            internal Projectile Projectile;
            internal int Identity;
            internal int Type;
            internal ulong NextEmissionTick;
        }

        private static readonly Dictionary<Point, Shimmer> occupied = new();
        private static readonly List<Point> expired = new();
        private static ulong lastPruneTick = ulong.MaxValue;

        internal static PatternHandle CreatePatternHandle() => new PatternHandle();

        internal static void UpdateLocatorRing(PatternHandle pattern, Projectile projectile, float radius,
            float rotation, int age, Color tint)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            const int cellsPerSide = 7;
            float baseRadius = GridStep * MathF.Sqrt(2f) * cellsPerSide * 3f / 5f;
            if (!pattern.Initialized)
            {
                // Each side is a rotated strip of the native lattice. Rotate
                // its particles with it so neighbors retain their shared edges.
                Vector2[] corners = { new(0f, -baseRadius * 4f / 3f), new(baseRadius, 0f),
                    new(0f, baseRadius * 4f / 3f), new(-baseRadius, 0f) };
                pattern.ParticleRotations = new float[cellsPerSide * 4];
                for (int side = 0; side < corners.Length; side++)
                {
                    Vector2 start = corners[side];
                    float sideRotation = (corners[(side + 1) % 4] - start).ToRotation() - MathHelper.PiOver4;
                    for (int cell = 0; cell < cellsPerSide; cell++)
                    {
                        pattern.ParticleRotations[pattern.Offsets.Count] = sideRotation;
                        pattern.Offsets.Add(start + GetCenter(new Point(cell, 0)).RotatedBy(sideRotation));
                    }
                }
                pattern.Particles = new Dust[pattern.Offsets.Count];
                pattern.Initialized = true;
            }
            if (age < pattern.AnimationAge) RetirePattern(pattern);
            pattern.AnimationAge = age;
            float scale = radius / baseRadius;
            for (int i = 0; i < pattern.Offsets.Count; i++)
            {
                Vector2 offset = (pattern.Offsets[i] * scale).RotatedBy(rotation);
                Vector2 target = projectile.Center + offset;
                Shimmer shimmer = pattern.Particles[i]?.customData as Shimmer;
                if (shimmer == null || !ReferenceEquals(shimmer.PatternOwner, pattern)
                    || shimmer.PatternIndex != i || !IsLive(shimmer))
                {
                    Dust dust = SpawnBound(target, PatternScale * scale, 1f, false);
                    Diagnostics.LocatorVisualDiagnostics.RecordShimmer(dust != null);
                    if (dust == null) continue;
                    shimmer = (Shimmer)dust.customData;
                    shimmer.PatternOwner = pattern;
                    shimmer.PatternIndex = i;
                    pattern.Particles[i] = dust;
                    Diagnostics.LocatorVisualDiagnostics.TrackRingShimmer(dust);
                }
                shimmer.Center = target;
                shimmer.FollowProjectile = projectile;
                shimmer.FollowIdentity = projectile.identity;
                shimmer.FollowType = projectile.type;
                shimmer.FollowOffset = offset;
                shimmer.Scale = PatternScale * scale;
                shimmer.PatternRotation = rotation + pattern.ParticleRotations[i];
                shimmer.Age = age;
                shimmer.Tint = tint;
                ApplyPose(shimmer.Dust, shimmer);
            }
        }

        // Ordinary stationary emitters share this world lattice. Barriers and
        // reflected projectile trails own separate layouts and never reserve it.
        // Its diagonal basis is half the largest frame's width and height.
        internal static Point GetCell(Vector2 center) => new Point(
            (int)MathF.Round((center.X + center.Y) / (2f * GridStep)),
            (int)MathF.Round((center.Y - center.X) / (2f * GridStep)));

        internal static Vector2 GetCenter(Point cell) => new Vector2(
            (cell.X - cell.Y) * GridStep, (cell.X + cell.Y) * GridStep);

        internal static List<Vector2> GetPatternCenters(Rectangle bounds)
        {
            var centers = new List<Vector2>();
            // Keep the entire largest upright diamond inside the area.
            float left = bounds.Left + GridStep;
            float right = bounds.Right - GridStep;
            float top = bounds.Top + GridStep;
            float bottom = bounds.Bottom - GridStep;
            for (int row = (int)MathF.Ceiling(top / GridStep); row * GridStep <= bottom; row++)
            {
                float offset = (row & 1) * GridStep;
                float pitch = GridStep * 2f;
                for (int col = (int)MathF.Ceiling((left - offset) / pitch); col * pitch + offset <= right; col++)
                    centers.Add(new Vector2(col * pitch + offset, row * GridStep));
            }
            return centers;
        }

        internal static List<Vector2> GetCircularPatternCenters(Vector2 circleCenter, float radius)
        {
            radius = Math.Max(0f, radius);
            // Include every lattice diamond that touches the circle, including
            // its boundary. Keeping whole sprite frames INSIDE an inset circle
            // left an empty rim, especially around the small core.
            float extent = radius + GridStep * 2f;
            int diameter = (int)MathF.Ceiling(extent * 2f) + 2;
            Rectangle bounds = new Rectangle(
                (int)MathF.Floor(circleCenter.X - extent),
                (int)MathF.Floor(circleCenter.Y - extent),
                diameter,
                diameter);
            var centers = GetPatternCenters(bounds);
            centers.RemoveAll(center => DistanceSquaredToDiamond(circleCenter - center) > radius * radius);
            return centers;
        }

        private static float DistanceSquaredToDiamond(Vector2 offset)
        {
            float x = Math.Abs(offset.X);
            float y = Math.Abs(offset.Y);
            if (x + y <= GridStep) return 0f;
            if (x - y >= GridStep) return (x - GridStep) * (x - GridStep) + y * y;
            if (y - x >= GridStep) return x * x + (y - GridStep) * (y - GridStep);
            float edgeDistance = (x + y - GridStep) * 0.5f;
            return 2f * edgeDistance * edgeDistance;
        }

        private static bool IsLive(Shimmer shimmer) => shimmer.Dust.active
            && ReferenceEquals(shimmer.Dust.customData, shimmer);

        private static void Prune()
        {
            if (lastPruneTick == Main.GameUpdateCount)
                return;
            lastPruneTick = Main.GameUpdateCount;
            expired.Clear();
            foreach (var pair in occupied)
                if (!IsLive(pair.Value)) expired.Add(pair.Key);
            foreach (Point cell in expired) occupied.Remove(cell);
        }

        private static bool TryPlace(Dust dust)
        {
            var shimmer = (Shimmer)dust.customData;
            if (shimmer.Placed)
                return dust.active;
            Prune();
            Point cell = GetCell(dust.position);
            if (occupied.TryGetValue(cell, out Shimmer other) && IsLive(other))
            {
                dust.active = false;
                return false;
            }
            shimmer.Cell = cell;
            shimmer.Center = GetCenter(cell);
            shimmer.Placed = true;
            occupied[cell] = shimmer;
            ApplyPose(dust, shimmer);
            return true;
        }

        public static bool TrySpawn(Vector2 requestedCenter)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu)
                return false;
            Prune();
            Point cell = GetCell(requestedCenter);
            if (occupied.TryGetValue(cell, out Shimmer other) && IsLive(other))
                return false;
            if (!VisualDustLimiter.TryReserveHalfCapacitySlot())
                return false;
            int type = ModContent.DustType<PsychicShimmerDust>();
            Dust dust = Dust.NewDustPerfect(GetCenter(cell), type, Vector2.Zero, Scale: PatternScale);
            if (!dust.active || dust.type != type || dust.customData is not Shimmer)
                return false;
            // NewDustPerfect overwrites position after OnSpawn. Place only once
            // it has returned; ordinary NewDust calls are placed in Update.
            return TryPlace(dust);
        }

        private static Dust SpawnBound(Vector2 center, float scale, float brightness, bool impact)
        {
            if (!VisualDustLimiter.TryReserveHalfCapacitySlot()) return null;
            int type = ModContent.DustType<PsychicShimmerDust>();
            Dust dust = Dust.NewDustPerfect(center, type, Vector2.Zero, Scale: scale);
            if (!dust.active || dust.type != type || dust.customData is not Shimmer shimmer) return null;
            shimmer.Placed = true;
            shimmer.Center = center;
            shimmer.Scale = scale;
            shimmer.Brightness = brightness;
            if (impact) shimmer.Age = 6;
            ApplyPose(dust, shimmer);
            return dust;
        }

        // Kept as a real call: the locator harnesses detour this method, and a
        // one-line forwarder would otherwise be inlined past the detour.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TrySpawnLoose(Vector2 center, Vector2 velocity, float scale, float brightness)
            => SpawnLoose(center, velocity, scale, brightness, false);

        // A swarm pellet's sparkle (LocatorShimmerVisuals.UpdateSwarm): the same
        // sparkle, lit through the per-tile pellet light table
        // (Items/Strange/LocatorPelletLights.cs) like the pellet itself.
        internal static bool TrySpawnSwarmLoose(Vector2 center, Vector2 velocity, float scale, float brightness)
            => SpawnLoose(center, velocity, scale, brightness, true);

        private static bool SpawnLoose(Vector2 center, Vector2 velocity, float scale, float brightness, bool pelletLight)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return false;
            Dust dust = SpawnBound(center, scale, brightness, false);
            if (dust?.customData is not Shimmer shimmer) return false;
            shimmer.PelletLight = pelletLight;
            shimmer.Loose = true;
            shimmer.LooseVelocity = velocity;
            shimmer.SpinSpeed = Main.rand.NextFloat(0.055f, 0.11f) * (Main.rand.NextBool() ? 1f : -1f);
            shimmer.Tint = new Color(240, 200, 255);
            shimmer.Age = FrameTicks * 3;
            shimmer.AnimationStepTicks = 2;
            dust.rotation = Main.rand.NextFloat(MathHelper.TwoPi);
            ApplyPose(dust, shimmer);
            Diagnostics.LocatorVisualDiagnostics.TrackShimmer(dust);
            return true;
        }

        internal static float GetBarrierOpacity(Vector2 offset, float radius)
        {
            float rim = MathHelper.Clamp((offset.Length() - radius + BarrierGridStep * 0.7f)
                / (BarrierGridStep * 1.15f), 0f, 1f);
            return 1f - MathHelper.SmoothStep(0f, 1f, rim);
        }

        internal static List<Vector2> GetBarrierPatternOffsets(float radius)
        {
            var offsets = new List<Vector2>();
            int extent = (int)MathF.Ceiling(radius / BarrierGridStep) + 1;
            for (int row = -extent; row <= extent; row++)
            for (int col = -extent; col <= extent; col++)
            {
                if (((row + col) & 1) != 0) continue;
                Vector2 offset = new Vector2(col, row) * BarrierGridStep;
                if (GetBarrierOpacity(offset, radius) > 0.005f) offsets.Add(offset);
            }
            offsets.Sort((a, b) => a.LengthSquared().CompareTo(b.LengthSquared()));
            return offsets;
        }

        internal static void InitializePattern(PatternHandle pattern, float radius)
        {
            if (pattern.Initialized) return;
            pattern.Initialized = true;
            pattern.Geometry = GetBarrierGeometry(Math.Max(0f, radius));
            pattern.Offsets = pattern.Geometry.Offsets;
            int count = pattern.Offsets.Count;
            pattern.Emissions = new int[count];
            pattern.PendingImpacts = new float[count];
            pattern.ImpactOpacity = new float[count];
            pattern.ImpactDelays = new int[count];
            pattern.Particles = new Dust[count];
        }

        internal static void RetirePattern(PatternHandle pattern)
        {
            if (pattern?.Particles == null) return;
            foreach (Dust dust in pattern.Particles)
                if (dust?.customData is Shimmer shimmer && ReferenceEquals(shimmer.PatternOwner, pattern) && IsLive(shimmer))
                    dust.active = false;
        }

        internal static void ReleaseImpacts(PatternHandle pattern, int remainingTicks)
        {
            if (pattern?.Particles == null || remainingTicks > FrameTicks * 3) return;
            // All impact cells share one exit clock, including late hits.
            pattern.ExitAge = Math.Clamp(Lifetime - remainingTicks, FrameTicks * 3, Lifetime - 1);
            foreach (Dust dust in pattern.Particles)
            {
                if (dust?.customData is not Shimmer shimmer || !ReferenceEquals(shimmer.PatternOwner, pattern) || !IsLive(shimmer)) continue;
                shimmer.HoldThirdFrame = false;
                shimmer.Age = pattern.ExitAge;
                ApplyPose(dust, shimmer);
            }
        }

        internal static float GetFinishOpacity(Vector2 offset, float radius)
        {
            float distance = offset.Length();
            float radial = MathHelper.Clamp(distance / Math.Max(1f, radius), 0f, 1f);
            // Brighten all the way to the actual circle, feathering only the
            // diamonds which extend beyond it. The center stays translucent.
            float edge = 1f - MathHelper.SmoothStep(0f, 1f,
                MathHelper.Clamp((distance - radius) / (BarrierGridStep * 0.45f), 0f, 1f));
            return (0.12f + 0.72f * radial * radial) * edge;
        }

        internal static void UpdateFinishPattern(PatternHandle pattern, Vector2 center, float radius, int tick)
        {
            if (pattern == null || Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            if (tick >= FinishDuration)
            {
                RetirePattern(pattern);
                return;
            }
            InitializePattern(pattern, radius);
            BarrierGeometry geometry = GeometryFor(pattern, radius);
            Vector2 sweepAxis = (-MathHelper.TwoPi * (Items.FlashBarrier.ExpandedTicks + tick) / 180f).ToRotationVector2();
            if (pattern.FinishBaseOpacity == null)
            {
                pattern.FinishBaseOpacity = new float[pattern.Offsets.Count];
                pattern.FinishDetached = new bool[pattern.Offsets.Count];
                for (int i = 0; i < pattern.Offsets.Count; i++)
                {
                    float brightness = Math.Max(pattern.ImpactOpacity[i], pattern.PendingImpacts[i]);
                    if (pattern.Particles[i]?.customData is Shimmer existing
                        && ReferenceEquals(existing.PatternOwner, pattern) && IsLive(existing))
                        brightness = Math.Max(brightness, existing.Brightness);
                    pattern.FinishBaseOpacity[i] = brightness;
                    pattern.PendingImpacts[i] = 0f;
                }
            }
            for (int i = 0; i < pattern.Offsets.Count; i++)
            {
                if (pattern.FinishDetached[i]) continue;
                Vector2 offset = pattern.Offsets[i];
                Shimmer shimmer = pattern.Particles[i]?.customData as Shimmer;
                bool live = shimmer != null && ReferenceEquals(shimmer.PatternOwner, pattern)
                    && shimmer.PatternIndex == i && IsLive(shimmer);
                // Each cell starts its exit when the outward wave reaches it.
                // Retained hits blend into the gradient while already fading.
                float arrival = geometry.Arrivals[i];
                bool revealed = tick + 1 >= arrival;
                int age = FrameTicks * 3 + tick - Math.Max(0, (int)MathF.Ceiling(arrival) - 1);
                if (revealed && age >= Lifetime)
                {
                    if (live) shimmer.Dust.active = false;
                    continue;
                }
                float blend = MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((tick + 1 - arrival) / 4f, 0f, 1f));
                float targetOpacity = geometry.FinishOpacities[i];
                float startOpacity = pattern.FinishBaseOpacity[i];
                if (!live && !revealed && startOpacity <= 0f) continue;
                if (!live)
                {
                    Dust dust = SpawnBound(center + offset, BarrierScale, targetOpacity, false);
                    if (dust == null) continue;
                    shimmer = (Shimmer)dust.customData;
                    shimmer.PatternOwner = pattern;
                    shimmer.PatternIndex = i;
                    shimmer.FlickerOnExit = true;
                    pattern.Particles[i] = dust;
                    pattern.Emissions[i] = 1;
                }
                shimmer.Brightness = startOpacity > 0f
                    ? MathHelper.Lerp(startOpacity, targetOpacity, blend)
                    : revealed ? targetOpacity : 0f;
                shimmer.Center = center + offset;
                float sweep = OrbitBrightness(geometry.Directions[i], sweepAxis) * geometry.Rims[i];
                shimmer.SweepBrightness = Math.Min(1f, shimmer.Brightness + sweep * 0.35f);
                shimmer.FlickerOnExit = true;
                pattern.Emissions[i] = 1;
                shimmer.HoldThirdFrame = !revealed;
                shimmer.Age = revealed ? age : FrameTicks * 2;
                ApplyPose(shimmer.Dust, shimmer);
            }
            if (tick >= FinishFillTicks) ReleaseFinishScatter(pattern, center, radius, tick - FinishFillTicks);
        }

        private static void ReleaseFinishScatter(PatternHandle pattern, Vector2 center, float radius, int elapsedTicks)
        {
            if (pattern.FinishScattered) return;
            pattern.FinishScattered = true;
            BarrierGeometry geometry = GeometryFor(pattern, radius);
            var available = new List<int>(pattern.Particles.Length);
            for (int i = 0; i < pattern.Particles.Length; i++)
                if (pattern.Offsets[i].LengthSquared() > BarrierGridStep * BarrierGridStep
                    && pattern.Particles[i]?.customData is Shimmer shimmer
                    && ReferenceEquals(shimmer.PatternOwner, pattern) && IsLive(shimmer))
                    available.Add(i);
            // Convert actual placements. Do not consume more dust slots, stack a
            // second sprite, or refill the cells after their particles detach.
            int count = Math.Min(28, available.Count / 4);
            var spread = new List<int>(available.Count);
            for (int n = 0; n < count; n++)
            {
                // Distribute the random choices through inner, middle and rim
                // cells around all eight sectors, rather than clustering them.
                int sector = n % 8;
                int band = n / 8 % 3;
                spread.Clear();
                for (int candidate = 0; candidate < available.Count; candidate++)
                {
                    int cellSector = geometry.Sectors[available[candidate]];
                    int cellBand = geometry.Bands[available[candidate]];
                    if (cellSector == sector && cellBand == band) spread.Add(candidate);
                }
                int selected = spread.Count > 0 ? spread[Main.rand.Next(spread.Count)] : Main.rand.Next(available.Count);
                int i = available[selected];
                available.RemoveAt(selected);
                Shimmer shimmer = (Shimmer)pattern.Particles[i].customData;
                pattern.FinishDetached[i] = true;
                shimmer.PatternOwner = null;
                shimmer.Loose = true;
                shimmer.HoldThirdFrame = false;
                shimmer.FlickerOnExit = false;
                shimmer.Age = FrameTicks * 3 + elapsedTicks;
                shimmer.Brightness = Main.rand.NextFloat(0.85f, 0.98f);
                shimmer.SweepBrightness = 0f;
                shimmer.LooseVelocity = (shimmer.Center - center).SafeNormalize(Vector2.UnitX)
                    .RotatedBy(Main.rand.NextFloat(-0.6f, 0.6f)) * Main.rand.NextFloat(1.2f, 3.6f);
                shimmer.SpinSpeed = Main.rand.NextFloat(0.07f, 0.15f) * (Main.rand.NextBool() ? 1f : -1f);
                shimmer.Tint = new Color(240, 200, 255);
                ApplyPose(shimmer.Dust, shimmer);
            }
        }

        internal static float GetOrbitBrightness(Vector2 offset, int elapsedTicks)
        {
            if (offset.LengthSquared() < 1f) return 0f;
            // Screen Y increases downward, so a negative angle moves CCW.
            Vector2 axis = (-MathHelper.TwoPi * elapsedTicks / 180f).ToRotationVector2();
            return OrbitBrightness(Vector2.Normalize(offset), axis);
        }

        private static float OrbitBrightness(Vector2 direction, Vector2 axis)
        {
            if (direction == Vector2.Zero) return 0f;
            float angle = MathF.Acos(MathHelper.Clamp(Math.Abs(Vector2.Dot(direction, axis)), 0f, 1f));
            return 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((angle - 0.1f) / 0.32f, 0f, 1f));
        }

        internal static void UpdateOrbitPattern(PatternHandle pattern, Vector2 center, float radius, int elapsedTicks)
        {
            if (pattern == null || Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            InitializePattern(pattern, radius);
            BarrierGeometry geometry = GeometryFor(pattern, radius);
            Vector2 sweepAxis = (-MathHelper.TwoPi * elapsedTicks / 180f).ToRotationVector2();
            for (int i = 0; i < pattern.Offsets.Count; i++)
            {
                Vector2 offset = pattern.Offsets[i];
                Shimmer shimmer = pattern.Particles[i]?.customData as Shimmer;
                bool live = shimmer != null && ReferenceEquals(shimmer.PatternOwner, pattern)
                    && shimmer.PatternIndex == i && IsLive(shimmer);
                // Reserve a hit's whole patch immediately, including cells whose
                // impact wave has not arrived yet. Orbit/setup particles never
                // brighten, replace or retire those cells.
                if (pattern.ImpactOpacity[i] > 0f || pattern.PendingImpacts[i] > 0f)
                {
                    if (live) shimmer.SweepBrightness = 0f;
                    continue;
                }
                bool impact = live && shimmer.Brightness > 0f;
                float rim = geometry.Opacities[i] * geometry.Rims[i];
                float sweep = OrbitBrightness(geometry.Directions[i], sweepAxis) * rim * 0.65f;
                if (!live && sweep > 0.01f)
                {
                    Dust dust = SpawnBound(center + offset, BarrierScale, 0f, false);
                    if (dust == null) continue;
                    shimmer = (Shimmer)dust.customData;
                    shimmer.PatternOwner = pattern;
                    shimmer.PatternIndex = i;
                    shimmer.HoldThirdFrame = true;
                    shimmer.Age = FrameTicks * 2;
                    pattern.Particles[i] = dust;
                    live = true;
                }
                if (!live) continue;
                if (!impact && sweep <= 0.01f) { shimmer.Dust.active = false; continue; }
                shimmer.Center = center + offset;
                shimmer.SweepBrightness = sweep;
                ApplyPose(shimmer.Dust, shimmer);
            }
        }

        internal static void ReleaseOrbitPattern(PatternHandle pattern)
        {
            if (pattern?.Particles == null) return;
            foreach (Dust dust in pattern.Particles)
            {
                if (dust?.customData is not Shimmer shimmer || !IsLive(shimmer)
                    || !ReferenceEquals(shimmer.PatternOwner, pattern)
                    || shimmer.Brightness > 0f || !shimmer.HoldThirdFrame) continue;
                shimmer.HoldThirdFrame = false;
                shimmer.Age = FrameTicks * 3;
            }
        }

        internal static void UpdatePsychicOrbit(PatternHandle pattern, Projectile projectile, Vector2 radii, int age, float opacity)
        {
            const float nativeRadius = 72f;
            UpdateOrbitPattern(pattern, projectile.Center, nativeRadius, age);
            if (pattern?.Particles == null) return;
            Vector2 stretch = radii / nativeRadius;
            for (int i = 0; i < pattern.Particles.Length; i++)
            {
                if (pattern.Particles[i]?.customData is not Shimmer shimmer || !IsLive(shimmer)
                    || !ReferenceEquals(shimmer.PatternOwner, pattern)) continue;
                shimmer.Center = projectile.Center + pattern.Offsets[i] * stretch;
                shimmer.Scale = BarrierScale * Math.Max(0.05f, Math.Min(stretch.X, stretch.Y));
                shimmer.Tint = Color.Lerp(Color.DeepPink, Color.LightPink, 0.35f);
                shimmer.SweepBrightness *= opacity;
                shimmer.FollowProjectile = projectile;
                shimmer.FollowIdentity = projectile.identity;
                shimmer.FollowType = projectile.type;
                shimmer.FollowOffset = pattern.Offsets[i] * stretch;
                global::SariaMod.Diagnostics.LocatorVisualDiagnostics.TrackRingShimmer(shimmer.Dust);
                ApplyPose(shimmer.Dust, shimmer);
            }
        }

        internal static void SpawnSetupFlash(Vector2 center, float radius, int scatterCount = 10)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            Dust flash = SpawnBound(center, BarrierScale * 1.2f, 0.95f, false);
            if (flash?.customData is Shimmer shimmer)
            {
                shimmer.Age = FrameTicks * 3;
                ApplyPose(flash, shimmer);
            }
            SpawnScatter(center, radius * 0.65f, scatterCount, null);
        }

        internal static void SpawnImpactScatter(Vector2 contact, Vector2 normal)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            int remaining = Math.Clamp(Main.maxDustToDraw, 0, Main.maxDust) / 2;
            if (remaining == 0) return;
            for (int i = 0; i < Main.maxDust; i++)
                if (Main.dust[i].active && --remaining == 0) return;
            // Count the actual local pool, including unrelated particles that
            // may have appeared since this tick's earlier visual reservations.
            VisualDustLimiter.RefreshCapacityCount();
            SpawnScatter(contact, 6f, Math.Min(6, remaining), normal.SafeNormalize(Vector2.UnitX));
        }

        private static void SpawnScatter(Vector2 center, float radius, int count, Vector2? normal)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            for (int i = 0; i < count; i++)
            {
                Vector2 direction = Main.rand.NextFloat(MathHelper.TwoPi).ToRotationVector2();
                Vector2 position = center + direction * radius * Main.rand.NextFloat(0.2f, 1f);
                bool accent = i % 3 == 0;
                Dust dust = SpawnBound(position, accent ? Main.rand.NextFloat(0.95f, 1.2f) : Main.rand.NextFloat(0.6f, 0.85f),
                    accent ? Main.rand.NextFloat(0.75f, 0.95f) : Main.rand.NextFloat(0.45f, 0.65f), false);
                if (dust?.customData is not Shimmer shimmer) break;
                shimmer.Loose = true;
                if (normal.HasValue) direction = normal.Value.RotatedBy(Main.rand.NextFloat(-1.15f, 1.15f));
                shimmer.LooseVelocity = direction.RotatedBy(Main.rand.NextFloat(-0.6f, 0.6f)) * Main.rand.NextFloat(0.8f, 2.8f);
                shimmer.SpinSpeed = Main.rand.NextFloat(-0.12f, 0.12f);
                shimmer.Tint = new Color(210, 165, 255);
                shimmer.Age = FrameTicks * 3;
                dust.rotation = Main.rand.NextFloat(MathHelper.TwoPi);
                ApplyPose(dust, shimmer);
            }
        }

        internal static void ResumeSetupPattern(PatternHandle pattern, Vector2 center, float radius, int tick, int sweepTicks)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            InitializePattern(pattern, radius);
            BarrierGeometry geometry = GeometryFor(pattern, radius);
            for (int i = 0; i < pattern.Offsets.Count; i++)
            {
                int age = tick - (int)MathF.Ceiling(geometry.Distances[i] / (radius + BarrierGridStep) * sweepTicks);
                if (age < 0) continue;
                pattern.Emissions[i] = Math.Min(2, age / Lifetime + 1);
                if (age >= Lifetime * 2) continue;
                Dust dust = SpawnBound(center + pattern.Offsets[i], BarrierScale, geometry.Opacities[i], false);
                if (dust == null) continue;
                var shimmer = (Shimmer)dust.customData;
                shimmer.PatternOwner = pattern;
                shimmer.PatternIndex = i;
                shimmer.Age = age % Lifetime;
                pattern.Particles[i] = dust;
                ApplyPose(dust, shimmer);
            }
        }

        internal static void UpdatePattern(PatternHandle pattern, Vector2 center, float radius, float progress, bool emitSetup = true)
        {
            if (pattern == null || Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu) return;
            InitializePattern(pattern, radius);
            BarrierGeometry geometry = GeometryFor(pattern, radius);
            float revealRadius = (radius + BarrierGridStep) * MathHelper.Clamp(progress, 0f, 1f);
            for (int i = 0; i < pattern.Offsets.Count; i++)
            {
                bool visible = emitSetup && pattern.Offsets[i].LengthSquared() <= revealRadius * revealRadius;
                Vector2 target = center + pattern.Offsets[i];
                bool arriving = pattern.PendingImpacts[i] > 0f && pattern.ImpactDelays[i]-- <= 0;
                if (arriving)
                {
                    pattern.ImpactOpacity[i] = Math.Max(pattern.ImpactOpacity[i], pattern.PendingImpacts[i]);
                    pattern.PendingImpacts[i] = 0f;
                }
                bool impact = pattern.ImpactOpacity[i] > 0f;
                bool reserved = impact || pattern.PendingImpacts[i] > 0f;
                if (pattern.Particles[i]?.customData is Shimmer shimmer && ReferenceEquals(shimmer.PatternOwner, pattern)
                    && shimmer.PatternIndex == i && IsLive(shimmer))
                {
                    shimmer.Center = target;
                    if (impact)
                    {
                        if (!shimmer.HoldThirdFrame) shimmer.Age = pattern.ExitAge >= 0 ? pattern.ExitAge : 6;
                        shimmer.HoldThirdFrame = pattern.ExitAge < 0;
                        shimmer.Brightness = pattern.ImpactOpacity[i];
                        shimmer.SweepBrightness = 0f;
                    }
                    else if (reserved)
                    {
                        shimmer.Brightness = 0f;
                        shimmer.SweepBrightness = 0f;
                    }
                    ApplyPose(shimmer.Dust, shimmer);
                }
                else if (impact || (!reserved && visible && pattern.Emissions[i] < 2))
                {
                    float brightness = impact ? pattern.ImpactOpacity[i] : geometry.Opacities[i];
                    Dust dust = SpawnBound(target, BarrierScale, brightness, impact);
                    if (dust != null)
                    {
                        pattern.Particles[i] = dust;
                        ((Shimmer)dust.customData).PatternOwner = pattern;
                        ((Shimmer)dust.customData).PatternIndex = i;
                        ((Shimmer)dust.customData).HoldThirdFrame = impact && pattern.ExitAge < 0;
                        if (impact && pattern.ExitAge >= 0)
                        {
                            ((Shimmer)dust.customData).Age = pattern.ExitAge;
                            ApplyPose(dust, (Shimmer)dust.customData);
                        }
                        if (!impact) pattern.Emissions[i]++;
                    }
                }
            }
        }

        internal static float GetImpactOpacity(Vector2 offset, float radius, Vector2 direction)
        {
            float distance = offset.Length();
            if (distance <= 0f) return 0f;
            float depth = radius - distance;
            float arc = MathF.Acos(MathHelper.Clamp(Vector2.Dot(offset / distance,
                direction.SafeNormalize(Vector2.UnitX)), -1f, 1f)) * radius;
            float lateral = arc / (BarrierGridStep * 3.6f);
            float inward = Math.Max(0f, depth) / (BarrierGridStep * 3f);
            float shape = lateral * lateral + inward * inward;
            if (shape >= 1f) return 0f;
            float edge = 1f - MathHelper.SmoothStep(0f, 1f,
                MathHelper.Clamp((-depth / BarrierGridStep - 0.15f) / 0.55f, 0f, 1f));
            // Continuous elliptical falloff: bright contact, readable adjacent
            // cells, then increasingly faint inward/side cells. The previous
            // narrow exponential made the second row almost disappear.
            float falloff = 1f - MathHelper.SmoothStep(0f, 1f, MathF.Sqrt(shape));
            return edge * falloff * falloff;
        }

        internal static void ReactivateSide(PatternHandle pattern, float radius, Vector2 direction)
        {
            if (pattern == null || !pattern.Initialized) return;
            for (int i = 0; i < pattern.Offsets.Count; i++)
            {
                float brightness = GetImpactOpacity(pattern.Offsets[i], radius, direction);
                if (brightness <= 0.001f) continue;
                int delay = (int)(Vector2.Distance(pattern.Offsets[i], direction.SafeNormalize(Vector2.UnitX) * radius)
                    / (BarrierGridStep * 0.65f));
                pattern.ImpactDelays[i] = pattern.PendingImpacts[i] > 0f ? Math.Min(pattern.ImpactDelays[i], delay) : delay;
                pattern.PendingImpacts[i] = Math.Max(pattern.PendingImpacts[i], brightness);
            }
        }

        internal static TrailHandle UpdateTrail(TrailHandle trail, Projectile projectile)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu || !projectile.active) return trail;
            bool firstEmission = trail == null || trail.Projectile != projectile
                || trail.Identity != projectile.identity || trail.Type != projectile.type;
            if (firstEmission)
                trail = new TrailHandle { Projectile = projectile, Identity = projectile.identity, Type = projectile.type };
            if (Main.GameUpdateCount < trail.NextEmissionTick) return trail;
            // The feedback call and projectile AI can both run on the same tick.
            // Vary the interval without letting extra updates multiply emissions.
            trail.NextEmissionTick = Main.GameUpdateCount + (ulong)Main.rand.Next(3, 6);
            Vector2 bodySize = new Vector2(projectile.width, projectile.height)
                * MathHelper.Clamp(projectile.scale, 0.1f, 4f);
            Vector2 envelope = bodySize * 0.5f + new Vector2(6f);
            float sizeScale = MathHelper.Clamp(MathF.Sqrt(Math.Max(bodySize.X, bodySize.Y) / 12f), 1f, 1.9f);
            int count = (firstEmission ? 6 : 2) + (int)MathF.Ceiling((sizeScale - 1f) * 2f);
            Vector2 direction = projectile.velocity.SafeNormalize(Vector2.UnitX);
            Vector2 carriedVelocity = direction * Math.Min(projectile.velocity.Length(), 20f);
            for (int i = 0; i < count; i++)
            {
                Vector2 outward = Vector2.UnitX.RotatedBy(Main.rand.NextFloat(MathHelper.TwoPi));
                Vector2 offset = outward * envelope * Main.rand.NextFloat(0.25f, 1f);
                if ((i & 1) != 0)
                    offset -= direction * Main.rand.NextFloat(8f, 22f) * sizeScale;
                Dust dust = SpawnBound(projectile.Center + offset,
                    Main.rand.NextFloat(0.65f, 0.95f) * sizeScale, Main.rand.NextFloat(0.82f, 1f), false);
                if (dust?.customData is not Shimmer shimmer) break;
                shimmer.Loose = true;
                shimmer.LooseVelocity = outward * Main.rand.NextFloat(0.8f, 2.6f)
                    + carriedVelocity * Main.rand.NextFloat(0.04f, 0.14f);
                shimmer.SpinSpeed = Main.rand.NextFloat(0.055f, 0.13f) * (Main.rand.NextBool() ? 1f : -1f);
                shimmer.Tint = new Color(240, 200, 255);
                shimmer.Age = FrameTicks * 3;
                shimmer.AnimationStepTicks = 6;
                dust.rotation = Main.rand.NextFloat(MathHelper.TwoPi);
                ApplyPose(dust, shimmer);
            }
            return trail;
        }

        public override void OnSpawn(Dust dust)
        {
            dust.noGravity = true;
            dust.noLight = true;
            dust.velocity = Vector2.Zero;
            dust.rotation = 0f;
            dust.scale = PatternScale;
            dust.alpha = 0;
            dust.color = Color.Transparent;
            dust.frame = new Rectangle(0, 0, FrameSize, FrameSize);
            dust.customData = new Shimmer { Dust = dust };
        }

        private static void ApplyPose(Dust dust, Shimmer shimmer)
        {
            int age = shimmer.Age;
            dust.frame = new Rectangle(0, (age / FrameTicks % 4) * FrameSize, FrameSize, FrameSize);
            int poseAge = Math.Clamp(age, 0, FrameTicks * 2);
            if (!shimmer.Loose)
                dust.rotation = shimmer.PatternRotation + startupRotations[poseAge];
            dust.scale = shimmer.Scale;
            dust.velocity = shimmer.Loose ? shimmer.LooseVelocity : Vector2.Zero;
            // This Terraria version draws ModDust around (4,4), not the frame
            // center (11,11). Compensate so the visible diamond spins in place.
            Vector2 pivot = !shimmer.Loose && shimmer.PatternRotation == 0f
                ? startupPivots[poseAge]
                : new Vector2(FrameSize * 0.5f - 4f).RotatedBy(dust.rotation);
            dust.position = shimmer.Center - pivot * shimmer.Scale;
        }

        private static float Opacity(float age)
        {
            if (age < 6) return age / 6f;
            return 1f - MathHelper.Clamp((age - 3 * FrameTicks) / (3f * FrameTicks), 0f, 1f);
        }

        private static float ParticleOpacity(Shimmer shimmer)
        {
            float flicker = shimmer.FlickerOnExit && shimmer.Age >= FrameTicks * 3
                && ((shimmer.Age - FrameTicks * 3) / 6 & 1) != 0 ? 0.25f : 1f;
            float age = shimmer.Age + shimmer.AnimationStepTick / (float)shimmer.AnimationStepTicks;
            return Opacity(age) * Math.Max(shimmer.Brightness, shimmer.SweepBrightness) * flicker;
        }

        public override bool Update(Dust dust)
        {
            using var measurement = Diagnostics.LocatorVisualDiagnostics.MeasureShimmer(dust);
            if (!TryPlace(dust)) return false;
            var shimmer = (Shimmer)dust.customData;
            if (shimmer.FollowProjectile is Projectile owner)
            {
                if (!owner.active || owner.identity != shimmer.FollowIdentity || owner.type != shimmer.FollowType)
                {
                    dust.active = false;
                    return false;
                }
                // Dust updates after projectile movement, including extra AI
                // steps. Follow the final head position instead of trailing it.
                shimmer.Center = owner.Center + shimmer.FollowOffset;
            }
            if (shimmer.Loose)
            {
                shimmer.Center += shimmer.LooseVelocity;
                shimmer.LooseVelocity *= 0.965f;
                dust.rotation += shimmer.SpinSpeed;
            }
            if (++shimmer.AnimationStepTick >= shimmer.AnimationStepTicks)
            {
                shimmer.AnimationStepTick = 0;
                shimmer.Age = shimmer.HoldThirdFrame ? Math.Min(shimmer.Age + 1, FrameTicks * 2) : shimmer.Age + 1;
            }
            if (shimmer.Age >= Lifetime)
            {
                dust.active = false;
                if (occupied.TryGetValue(shimmer.Cell, out Shimmer current) && ReferenceEquals(current, shimmer))
                    occupied.Remove(shimmer.Cell);
                return false;
            }
            ApplyPose(dust, shimmer);
            if (!Main.dedServ)
            {
                float light = 0.08f * ParticleOpacity(shimmer);
                if (shimmer.PelletLight)
                    global::SariaMod.Items.Strange.LocatorPelletLights.Add(shimmer.Center, new Vector3(light, light * 0.25f, light * 0.8f));
                else Lighting.AddLight(shimmer.Center, light, light * 0.25f, light * 0.8f);
            }
            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor) =>
            dust.customData is Shimmer shimmer && shimmer.Placed ? shimmer.Tint * ParticleOpacity(shimmer) : Color.Transparent;

        internal static void ClearPattern()
        {
            occupied.Clear();
            expired.Clear();
            lastPruneTick = ulong.MaxValue;
        }

        public override void Unload()
        {
            ClearPattern();
            barrierGeometry.Clear();
        }
    }

    public class PsychicShimmerWorldSystem : ModSystem
    {
        public override void PostSetupContent()
        {
            if (!Main.dedServ) PsychicShimmerDust.PrepareBarrierGeometry();
        }
        public override void OnWorldUnload() => PsychicShimmerDust.ClearPattern();
    }
}
