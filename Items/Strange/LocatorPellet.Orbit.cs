using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class LocatorPellet
    {
        internal const float OrbitStep = MathHelper.TwoPi / 288f;
        private const int OrbitHistoryCapacity = 31;
        private const float StartupTailArc = MathHelper.TwoPi * .20f;
        internal const float WaitingTailMaximumLength = 54f;
        private const float StartupTailSampleArc = StartupTailArc / (OrbitHistoryCapacity - 1);
        private bool orbitAssigned, orbitWaiting, orbitIncoming, resetOrbitSample;
        private bool orbitMotionInitialized, orbitMotionCursor;
        private int orbitPlane, orbitEntrance, orbitExitUpdates, orbitHistoryCount;
        private float orbitOffset, orbitPhase, orbitDepth = 1f;
        private Vector2 orbitStartOffset, orbitCenter;
        private Vector2 orbitMotionCenter, orbitMotionPreviousMove, orbitMotionOffset, orbitMotionVelocity;
        private Vector3[] orbitHistory;
        private Vector3 previousOrbitSample;
        private float previousOrbitPhase, orbitSampleRemainder;
        private Saria orbitOwner;
        private ulong nextOrbitDustTick;
        private LocatorTrailRenderer.DepthTrailCache orbitMesh;
        internal LocatorTrailRenderer.DepthTrailCache OrbitMesh => orbitMesh ??= new();
        internal int OrbitTrailRevision { get; private set; }
        internal bool HasOrbitVisual => !Main.dedServ && OrbitOwner != null && orbitHistoryCount > 0;
        // Native projectile slots can be reused before Saria's next visual update.
        internal Saria OrbitOwner => Projectile.active && ReferenceEquals(Projectile.ModProjectile, this)
            && orbitOwner?.Projectile is { active: true } owner && ReferenceEquals(owner.ModProjectile, orbitOwner)
            ? orbitOwner : null;
        internal bool CursorOrbit { get; set; }
        internal Vector3[] OrbitHistory => orbitHistory;
        internal int OrbitHistoryCount => orbitHistoryCount;
        internal float OrbitDepth => orbitDepth;
        internal int OrbitPlane => orbitPlane;
        internal float OrbitPhase => orbitPhase;
        internal Vector2 OrbitCenter => orbitCenter;
        internal float TailRetraction => PsychicVisuals.Smooth((Projectile.timeLeft - 4f) / 56f)
            * (1f - PsychicVisuals.Smooth(recallFade / 10f));
        internal float TailFlightGrowth => psychicPhase == 2 ? PsychicVisuals.Smooth(flightAge / 30f) : 0f;

        // The atom grows with the group (the user, 2026-11-01: up to 10 attack
        // pellets plus 16 barrier pellets). Up to 9 keep the original 3 rings
        // (planes 0-2); 10-16 use 4 rings (planes 3-6) and 17-26 use 6 rings
        // (planes 7-12), slightly wider, tilts spread evenly over half a turn.
        internal const int MaximumOrbitPlane = 12;
        internal static int OrbitRingCount(int total) => total <= 9 ? 3 : total <= 16 ? 4 : 6;
        private static int FirstPlane(int rings) => rings == 3 ? 0 : rings == 4 ? 3 : 7;

        internal static Vector3 OrbitPosition(Vector2 center, int plane, float phase)
        {
            float radius, tilt;
            if (plane <= 2)
            {
                radius = plane == 0 ? 58f : plane == 1 ? 61f : 56f;
                tilt = plane == 0 ? 0f : plane == 1 ? -MathHelper.Pi / 3f : MathHelper.Pi / 3f;
            }
            else
            {
                int rings = plane <= 6 ? 4 : 6, ring = plane - FirstPlane(rings);
                radius = (rings == 4 ? 62f : 68f) + (ring % 2) * 3f;
                tilt = ring * MathHelper.Pi / rings;
            }
            Vector2 offset = new Vector2(MathF.Cos(phase) * radius, MathF.Sin(phase) * 18f).RotatedBy(tilt);
            return new Vector3(center + offset, MathF.Sin(phase));
        }

        private int orbitAssignedTotal;

        private void AssignOrbit(int slot, int total)
        {
            int rings = OrbitRingCount(total), ring = slot % rings;
            orbitPlane = FirstPlane(rings) + ring;
            int countInPlane = Math.Max(1, (total + rings - 1 - ring) / rings);
            float ringOffset = rings == 3 ? (ring == 0 ? 0f : ring == 1 ? .8f : 1.7f) : ring * .85f;
            orbitOffset = ringOffset + (slot / rings) * MathHelper.TwoPi / countInPlane;
            orbitAssignedTotal = total;
            orbitAssigned = true;
            if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
        }

        internal void SetWaitingOrbit(Saria saria, Vector2 center, int slot, int total, float phase)
        {
            if (!orbitAssigned) AssignOrbit(slot, total);
            // Past 9 pellets the layout is redone as the group grows or changes
            // ring count, so the rings stay evenly filled; a waiting pellet
            // glides to its new place over the usual 12-tick entrance.
            else if (OrbitRingCount(total) != OrbitRingCount(orbitAssignedTotal)
                || total > orbitAssignedTotal && OrbitRingCount(total) > 3)
            {
                AssignOrbit(slot, total);
                if (orbitWaiting) { orbitStartOffset = Projectile.Center - center; orbitEntrance = 0; }
            }
            if (!orbitWaiting)
            {
                orbitStartOffset = Projectile.Center - center;
                orbitEntrance = 0;
                orbitMotionInitialized = false;
                resetOrbitSample = true;
                nextOrbitDustTick = Main.GameUpdateCount + (ulong)(Projectile.identity % 24);
            }
            orbitWaiting = true;
            orbitIncoming = false;
            orbitExitUpdates = 0;
            orbitCenter = center;
            orbitPhase = phase + orbitOffset;
            Vector3 pose = OrbitPosition(center, orbitPlane, orbitPhase);
            Vector2 motion = UpdateWaitingMotion(center);
            float blend = MathHelper.SmoothStep(0f, 1f, Math.Min(1f, ++orbitEntrance / 12f));
            Projectile.Center = Vector2.Lerp(center + orbitStartOffset, new Vector2(pose.X, pose.Y) + motion, blend);
            orbitDepth = MathHelper.Lerp(1f, pose.Z, blend);
            if (!Main.dedServ && saria.RegisterPsychicOrbit(this)) orbitOwner = saria;
        }

        private Vector2 UpdateWaitingMotion(Vector2 center)
        {
            Vector2 movement = center - orbitMotionCenter;
            if (!orbitMotionInitialized || orbitMotionCursor != CursorOrbit || movement.LengthSquared() > 160f * 160f)
            {
                orbitMotionInitialized = true;
                orbitMotionCursor = CursorOrbit;
                orbitMotionPreviousMove = orbitMotionOffset = orbitMotionVelocity = Vector2.Zero;
            }
            else
            {
                // React to starts and stops, then settle back onto the atom path.
                // Keep fast cursor movement from stretching the waiting formation.
                Vector2 acceleration = movement - orbitMotionPreviousMove;
                orbitMotionVelocity = (orbitMotionVelocity - orbitMotionOffset * .09f
                    - acceleration * (.24f + orbitPlane * .025f)) * .82f;
                orbitMotionOffset += orbitMotionVelocity;
                float lengthSquared = orbitMotionOffset.LengthSquared();
                if (lengthSquared > 36f)
                {
                    orbitMotionOffset *= 6f / MathF.Sqrt(lengthSquared);
                    orbitMotionVelocity *= .5f;
                }
                orbitMotionPreviousMove = movement;
            }
            orbitMotionCenter = center;
            // Whole harmonics keep the bob continuous when the group phase wraps.
            Vector2 bob = new(.65f * MathF.Sin(orbitPhase * 2f + orbitPlane * .6f),
                1.5f * MathF.Sin(orbitPhase * 3f + orbitPlane * 1.1f));
            return orbitMotionOffset + bob;
        }

        internal void SetIncomingOrbit(Saria saria, Vector2 center, float phase)
        {
            if (!orbitIncoming) resetOrbitSample = true;
            orbitIncoming = true;
            orbitWaiting = orbitAssigned = false;
            orbitExitUpdates = 0;
            orbitCenter = center;
            orbitPhase = phase;
            // The formation circle already draws in front. Preserve that plane
            // until the existing atom-orbit entrance moves each head into depth.
            orbitDepth = 1f;
            if (!Main.dedServ && saria.RegisterPsychicOrbit(this)) orbitOwner = saria;
        }

        internal void EndWaitingOrbit()
        {
            orbitWaiting = orbitIncoming = false;
            orbitAssigned = false;
            orbitMotionInitialized = false;
        }

        private void ClearOrbitTrail()
        {
            EndWaitingOrbit();
            orbitOwner = null;
            orbitHistoryCount = 0;
        }

        private void UpdateOrbitTrail()
        {
            if (Main.dedServ || orbitOwner == null) return;
            if (OrbitOwner == null) { ClearOrbitTrail(); return; }
            if (!IsPsychicWaiting) EndWaitingOrbit();
            if (!orbitWaiting && !orbitIncoming)
            {
                orbitDepth = Math.Min(1f, orbitDepth + .14f);
                if (++orbitExitUpdates > 42) { orbitOwner = null; orbitHistoryCount = 0; return; }
            }
            orbitHistory ??= new Vector3[OrbitHistoryCapacity];
            if (!orbitWaiting && !orbitIncoming && orbitHistoryCount > 0 && Vector2.DistanceSquared(Projectile.Center,
                new Vector2(orbitHistory[0].X, orbitHistory[0].Y)) > 160f * 160f)
                orbitHistoryCount = 0;
            Vector3 sample = new Vector3(Projectile.Center, orbitDepth);
            if (orbitWaiting || orbitIncoming) CaptureStartupTail(sample);
            else
            {
                // Keep the existing flight handoff: old rear sections drain
                // individually as new forward flight positions replace them.
                Array.Copy(orbitHistory, 0, orbitHistory, 1, Math.Min(orbitHistory.Length - 1, orbitHistoryCount));
                orbitHistory[0] = sample;
                orbitHistoryCount = Math.Min(orbitHistory.Length, orbitHistoryCount + 1);
                OrbitTrailRevision++;
            }
            if (orbitWaiting && orbitEntrance >= 12 && Projectile.numUpdates == 0 && Main.GameUpdateCount >= nextOrbitDustTick)
            {
                nextOrbitDustTick = Main.GameUpdateCount + 24;
                orbitOwner.EmitPsychicOrbitDust(this);
            }
        }

        private void CaptureStartupTail(Vector3 sample)
        {
            if (orbitHistoryCount == 0 || resetOrbitSample)
            {
                orbitSampleRemainder = 0f;
                previousOrbitPhase = orbitPhase;
                previousOrbitSample = sample;
                resetOrbitSample = false;
                if (orbitHistoryCount == 0)
                {
                    orbitHistory[1] = sample;
                    orbitHistoryCount = 2;
                }
            }
            else if (sample == previousOrbitSample && orbitPhase == previousOrbitPhase) return;

            float advance = Math.Abs(MathHelper.WrapAngle(orbitPhase - previousOrbitPhase));
            float next = StartupTailSampleArc - orbitSampleRemainder;
            // Resample by angle, not extraUpdates. The same 31 slots cover
            // 19-20% of either startup orbit and retain each point's own depth.
            // Stored positions stay in world space as the orbit center moves.
            while (advance >= next)
            {
                Array.Copy(orbitHistory, 1, orbitHistory, 2, Math.Min(orbitHistory.Length - 2, orbitHistoryCount - 1));
                orbitHistory[1] = Vector3.Lerp(previousOrbitSample, sample, next / advance);
                orbitHistoryCount = Math.Min(orbitHistory.Length, orbitHistoryCount + 1);
                next += StartupTailSampleArc;
            }
            orbitSampleRemainder = advance - next + StartupTailSampleArc;
            orbitHistory[0] = sample;
            previousOrbitSample = sample;
            previousOrbitPhase = orbitPhase;
            OrbitTrailRevision++;
        }

        internal void DrawOrbitHead() => DrawHexagonHeadWithSparks();
    }
}
