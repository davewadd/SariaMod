using Microsoft.Xna.Framework;

namespace SariaMod.Performance
{
    internal enum HookshotCollisionPath : byte
    {
        None,
        PlatformSweep,
        TileCollision,
        TrailRecovery
    }

    internal readonly struct HookshotCollisionDiagnostic
    {
        public static readonly HookshotCollisionDiagnostic Empty = new HookshotCollisionDiagnostic(
            false,
            HookshotCollisionPath.None,
            0UL,
            -1,
            Vector2.Zero,
            Vector2.Zero,
            Vector2.Zero,
            false,
            false,
            false,
            false,
            false,
            false,
            0f,
            0);

        public HookshotCollisionDiagnostic(
            bool hasSample,
            HookshotCollisionPath path,
            ulong updateTick,
            int projectileIdentity,
            Vector2 contactCenter,
            Vector2 snapCenter,
            Vector2 oldVelocity,
            bool foundTileSnap,
            bool usedCollisionContactFallback,
            bool isAttached,
            bool isRetracting,
            bool trailRecoveryAttempted,
            bool trailRecoverySucceeded,
            float trailRecoveryDistance,
            int trailRecoverySamples)
        {
            HasSample = hasSample;
            Path = path;
            UpdateTick = updateTick;
            ProjectileIdentity = projectileIdentity;
            ContactCenter = contactCenter;
            SnapCenter = snapCenter;
            OldVelocity = oldVelocity;
            FoundTileSnap = foundTileSnap;
            UsedCollisionContactFallback = usedCollisionContactFallback;
            IsAttached = isAttached;
            IsRetracting = isRetracting;
            TrailRecoveryAttempted = trailRecoveryAttempted;
            TrailRecoverySucceeded = trailRecoverySucceeded;
            TrailRecoveryDistance = trailRecoveryDistance;
            TrailRecoverySamples = trailRecoverySamples;
        }

        public bool HasSample { get; }
        public HookshotCollisionPath Path { get; }
        public ulong UpdateTick { get; }
        public int ProjectileIdentity { get; }
        public Vector2 ContactCenter { get; }
        public Vector2 SnapCenter { get; }
        public Vector2 OldVelocity { get; }
        public bool FoundTileSnap { get; }
        public bool UsedCollisionContactFallback { get; }
        public bool IsAttached { get; }
        public bool IsRetracting { get; }
        public bool TrailRecoveryAttempted { get; }
        public bool TrailRecoverySucceeded { get; }
        public float TrailRecoveryDistance { get; }
        public int TrailRecoverySamples { get; }
        public float ContactToSnapDistance => Vector2.Distance(ContactCenter, SnapCenter);
    }

    internal readonly struct HookshotMotionDiagnostic
    {
        public static readonly HookshotMotionDiagnostic Empty = new HookshotMotionDiagnostic(
            false,
            false,
            0UL,
            -1,
            Vector2.Zero,
            Vector2.Zero,
            Vector2.Zero,
            0f,
            0f,
            false,
            false,
            false,
            false,
            false,
            true,
            0,
            0UL);

        public HookshotMotionDiagnostic(
            bool hasSample,
            bool hasPreviousSample,
            ulong updateTick,
            int projectileIdentity,
            Vector2 actualCenter,
            Vector2 visualCenter,
            Vector2 velocity,
            float actualStepDistance,
            float visualStepDistance,
            bool actualMoved,
            bool visualMoved,
            bool visualClampedToLaserEndpoint,
            bool isAttached,
            bool isRetracting,
            bool tileCollideEnabled,
            int tileCollisionCount,
            ulong lastTileCollisionTick)
        {
            HasSample = hasSample;
            HasPreviousSample = hasPreviousSample;
            UpdateTick = updateTick;
            ProjectileIdentity = projectileIdentity;
            ActualCenter = actualCenter;
            VisualCenter = visualCenter;
            Velocity = velocity;
            ActualStepDistance = actualStepDistance;
            VisualStepDistance = visualStepDistance;
            ActualMoved = actualMoved;
            VisualMoved = visualMoved;
            VisualClampedToLaserEndpoint = visualClampedToLaserEndpoint;
            IsAttached = isAttached;
            IsRetracting = isRetracting;
            TileCollideEnabled = tileCollideEnabled;
            TileCollisionCount = tileCollisionCount;
            LastTileCollisionTick = lastTileCollisionTick;
        }

        public bool HasSample { get; }
        public bool HasPreviousSample { get; }
        public ulong UpdateTick { get; }
        public int ProjectileIdentity { get; }
        public Vector2 ActualCenter { get; }
        public Vector2 VisualCenter { get; }
        public Vector2 Velocity { get; }
        public float ActualStepDistance { get; }
        public float VisualStepDistance { get; }
        public bool ActualMoved { get; }
        public bool VisualMoved { get; }
        public bool VisualClampedToLaserEndpoint { get; }
        public bool IsAttached { get; }
        public bool IsRetracting { get; }
        public bool TileCollideEnabled { get; }
        public int TileCollisionCount { get; }
        public ulong LastTileCollisionTick { get; }

        public bool VisualOnlyStall =>
            HasPreviousSample
            && !IsAttached
            && !IsRetracting
            && ActualMoved
            && !VisualMoved;

        public bool ActualStall =>
            HasPreviousSample
            && !IsAttached
            && !IsRetracting
            && !ActualMoved;
    }

    internal static class HookshotCollisionDiagnostics
    {
        private static HookshotCollisionDiagnostic _latest = HookshotCollisionDiagnostic.Empty;
        private static HookshotMotionDiagnostic _latestMotion = HookshotMotionDiagnostic.Empty;

        public static HookshotCollisionDiagnostic Latest => _latest;
        public static HookshotMotionDiagnostic LatestMotion => _latestMotion;

        public static void Record(
            HookshotCollisionPath path,
            ulong updateTick,
            int projectileIdentity,
            Vector2 contactCenter,
            Vector2 snapCenter,
            Vector2 oldVelocity,
            bool foundTileSnap,
            bool usedCollisionContactFallback,
            bool isAttached,
            bool isRetracting,
            bool trailRecoveryAttempted,
            bool trailRecoverySucceeded,
            float trailRecoveryDistance,
            int trailRecoverySamples)
        {
            _latest = new HookshotCollisionDiagnostic(
                true,
                path,
                updateTick,
                projectileIdentity,
                contactCenter,
                snapCenter,
                oldVelocity,
                foundTileSnap,
                usedCollisionContactFallback,
                isAttached,
                isRetracting,
                trailRecoveryAttempted,
                trailRecoverySucceeded,
                trailRecoveryDistance,
                trailRecoverySamples);
        }

        public static void Reset()
        {
            _latest = HookshotCollisionDiagnostic.Empty;
            _latestMotion = HookshotMotionDiagnostic.Empty;
            HookshotRightClickCapture.Reset();
        }

        public static void RecordMotion(
            ulong updateTick,
            int projectileIdentity,
            Vector2 actualCenter,
            Vector2 visualCenter,
            Vector2 velocity,
            float actualStepDistance,
            float visualStepDistance,
            bool hasPreviousSample,
            bool visualClampedToLaserEndpoint,
            bool isAttached,
            bool isRetracting,
            bool tileCollideEnabled,
            int tileCollisionCount,
            ulong lastTileCollisionTick,
            bool rightClickHeld,
            int mouseX,
            int mouseY)
        {
            _latestMotion = new HookshotMotionDiagnostic(
                true,
                hasPreviousSample,
                updateTick,
                projectileIdentity,
                actualCenter,
                visualCenter,
                velocity,
                actualStepDistance,
                visualStepDistance,
                actualStepDistance > 0.5f,
                visualStepDistance > 0.5f,
                visualClampedToLaserEndpoint,
                isAttached,
                isRetracting,
                tileCollideEnabled,
                tileCollisionCount,
                lastTileCollisionTick);

            HookshotRightClickCapture.Record(
                projectileIdentity,
                _latestMotion,
                rightClickHeld,
                mouseX,
                mouseY);
        }

        public static HookshotCaptureStatus CaptureStatus => HookshotRightClickCapture.Status;

        public static void EndRightClickCapture(
            int projectileIdentity,
            string reason,
            bool rightClickHeld,
            int mouseX,
            int mouseY)
        {
            HookshotRightClickCapture.End(
                projectileIdentity,
                reason,
                rightClickHeld,
                mouseX,
                mouseY);
        }
    }
}
