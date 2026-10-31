using System;
using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    public sealed class LocatorVisualDiagnostics : ModSystem
    {
        // Fixed storage and value scopes keep measurements allocation-free.
        private static readonly object[] shimmerOwners = new object[Main.maxDust];
        private static readonly bool[] ringShimmers = new bool[Main.maxDust];
        private static readonly object[] shapeOwners = new object[Main.maxDust];
        private static readonly bool[] lightningShapes = new bool[Main.maxDust];
        internal static PerformanceScope Measure(PerformanceCategory category) => PerformanceProfiler.Measure(category);

        internal static PerformanceScope BeginDraw()
        {
            Count(PerformanceCounter.LocatorDraws);
            return Measure(PerformanceCategory.LocatorVisualDraw);
        }

        internal static void Count(PerformanceCounter counter, long amount = 1)
        {
            if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(counter, amount);
        }

        internal static void RecordTrail(int samples, int passes)
        {
            Count(PerformanceCounter.LocatorTrailVertices, samples * 9L * passes);
            Count(PerformanceCounter.LocatorTrailPrimitives, (samples - 1L) * 16L * passes);
        }

        internal static void RecordShimmer(bool spawned) => Count(spawned
            ? PerformanceCounter.LocatorShimmersSpawned : PerformanceCounter.LocatorShimmersRejected);

        internal static void RecordOriginalDust(Dust dust) => Count(dust is { active: true }
            && (dust.type == 267 || dust.type == ModContent.DustType<Dusts.LocatorLightShapeDust>())
            ? PerformanceCounter.LocatorOriginalDustSpawned : PerformanceCounter.LocatorOriginalDustRejected);

        internal static void RecordShapeDust(Dust dust, bool lightning)
        {
            RecordOriginalDust(dust);
            if (dust is not { active: true } || (uint)dust.dustIndex >= shapeOwners.Length) return;
            shapeOwners[dust.dustIndex] = dust.customData;
            lightningShapes[dust.dustIndex] = lightning;
        }

        internal static void RecordShapeUpdate(int points, int lights)
        {
            Count(PerformanceCounter.LocatorShapePointsUpdated, points);
            Count(PerformanceCounter.LocatorShapeLights, lights);
        }

        internal static void RecordPelletShapeSuppressed(bool lightning) => Count(lightning
            ? PerformanceCounter.LocatorPelletLightningSuppressed : PerformanceCounter.LocatorPelletTrianglesSuppressed);

        internal static bool IsLightning(Dust dust) => (uint)dust.dustIndex < shapeOwners.Length
            && ReferenceEquals(shapeOwners[dust.dustIndex], dust.customData) && lightningShapes[dust.dustIndex];

        // customData identity prevents dust-slot reuse or another psychic emitter
        // from being charged to a locator. Native dust remains in All dust time.
        internal static void TrackShimmer(Dust dust)
        {
            if ((uint)dust.dustIndex < (uint)shimmerOwners.Length)
            {
                shimmerOwners[dust.dustIndex] = dust.customData;
                ringShimmers[dust.dustIndex] = false;
            }
        }

        internal static void TrackRingShimmer(Dust dust)
        {
            TrackShimmer(dust);
            if ((uint)dust.dustIndex < (uint)ringShimmers.Length) ringShimmers[dust.dustIndex] = true;
        }

        internal static bool IsRingShimmer(Dust dust) => IsLocatorShimmer(dust) && ringShimmers[dust.dustIndex];

        internal static bool IsLocatorShimmer(Dust dust) => dust != null && dust.active
            && dust.customData != null && (uint)dust.dustIndex < (uint)shimmerOwners.Length
            && ReferenceEquals(shimmerOwners[dust.dustIndex], dust.customData);

        internal static PerformanceScope MeasureShimmer(Dust dust) => IsLocatorShimmer(dust)
            ? Measure(PerformanceCategory.LocatorShimmerUpdate) : default;

        internal static LocatorPerformanceState CaptureState()
        {
            LocatorPerformanceTotals totals = default;
            if (Main.projectile != null)
                foreach (Projectile projectile in Main.projectile) totals.Observe(projectile);
            if (Main.dust != null)
                foreach (Dust dust in Main.dust) totals.Observe(dust);
            return totals.State;
        }

        private static void Clear()
        {
            Array.Clear(shimmerOwners, 0, shimmerOwners.Length);
            Array.Clear(ringShimmers, 0, ringShimmers.Length);
            Array.Clear(shapeOwners, 0, shapeOwners.Length);
            Array.Clear(lightningShapes, 0, lightningShapes.Length);
        }
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
    }

    internal readonly record struct LocatorPerformanceState(int Manual, int Saria, int Loop, int LooseShimmers,
        int RingShimmers, int PsychicBodies = 0, int PelletGroups = 0, int Pellets = 0, long StoredPellets = 0,
        int ShapeDust = 0, int ShapePoints = 0, int Lightning = 0, int TriangleShapes = 0,
        int FlightPellets = 0, int OrbitPellets = 0, int HitVisuals = 0, int VisiblePellets = 0,
        int ImpactCarriers = 0, int ImpactAnimations = 0, int SmallProjectiles = 0);

    internal struct LocatorPerformanceTotals
    {
        private int manual, saria, loop, shimmers, rings, bodies, groups, pellets;
        private long stored;
        private int shapes, points, lightning, triangles, flight, orbit, hits;
        private int impactCarriers, impactAnimations, smallProjectiles;
        private ulong storedOwners0, storedOwners1, storedOwners2, storedOwners3;
        // Swarm pellets (Items/Strange/PsychicPelletSwarm.cs) are pellets in
        // flight that are not projectiles, so they are added here.
        internal LocatorPerformanceState State => new(manual, saria, loop, shimmers, rings, bodies, groups,
            pellets + PsychicPelletSwarm.Count, stored, shapes, points, lightning, triangles,
            flight + PsychicPelletSwarm.Count, orbit, hits, LocatorPelletVisualBudget.VisiblePellets,
            impactCarriers, impactAnimations, smallProjectiles);
        internal void Observe(Projectile projectile)
        {
            if (projectile == null || !projectile.active) return;
            switch (projectile.ModProjectile)
            {
                case Locator: manual++; break;
                case Locator2: saria++; break;
                case LocatorLoop: loop++; break;
                case Psychic: bodies++; break;
                case PsychicPelletGroup: groups++; break;
                case LocatorPellet pellet:
                    pellets++;
                    if (pellet.HasOrbitVisual) orbit++; else flight++;
                    break;
                case LocatorHitVisual impact:
                    hits++; impactCarriers++;
                    if (impact.HasVisual) impactAnimations++;
                    break;
                case LocatorSmall: hits++; smallProjectiles++; break;
                case Saria companion:
                    if (ObserveStoredOwner(projectile.owner)) stored += companion.PsychicStoredPellets;
                    break;
            }
        }
        private bool ObserveStoredOwner(int owner)
        {
            if ((uint)owner >= 256) return false;
            ref ulong owners = ref storedOwners0;
            if (owner >= 192) owners = ref storedOwners3;
            else if (owner >= 128) owners = ref storedOwners2;
            else if (owner >= 64) owners = ref storedOwners1;
            ulong mask = 1UL << (owner & 63);
            if ((owners & mask) != 0) return false;
            owners |= mask;
            return true;
        }
        internal void Observe(Dust dust)
        {
            int activePoints = Dusts.LocatorLightShapeDust.CapturePointCount(dust);
            if (activePoints > 0)
            {
                shapes++;
                points += activePoints;
                if (LocatorVisualDiagnostics.IsLightning(dust)) lightning++; else triangles++;
            }
            if (LocatorVisualDiagnostics.IsRingShimmer(dust)) rings++;
            else if (LocatorVisualDiagnostics.IsLocatorShimmer(dust)) shimmers++;
        }
        internal void Publish()
        {
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorManualActive, manual);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorSariaActive, saria);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorLoopActive, loop);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorShimmersActive, shimmers);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorRingShimmersActive, rings);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicBodiesActive, bodies);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicGroupsActive, groups);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicPelletsActive, pellets + PsychicPelletSwarm.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicStoredPellets, stored);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorShapeDustActive, shapes);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorShapePointsActive, points);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorLightningActive, lightning);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorTriangleShapesActive, triangles);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicFlightPelletsActive, flight + PsychicPelletSwarm.Count);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicOrbitPelletsActive, orbit);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicHitVisualsActive, hits);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicImpactCarriers, impactCarriers);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicImpactAnimations, impactAnimations);
            PerformanceProfiler.SetCounter(PerformanceCounter.PsychicSmallProjectiles, smallProjectiles);
            PerformanceProfiler.SetCounter(PerformanceCounter.LocatorVisiblePellets, LocatorPelletVisualBudget.VisiblePellets);
            PerformanceProfiler.SetCounter(PerformanceCounter.SwarmPellets, PsychicPelletSwarm.Count);
        }
    }
}
