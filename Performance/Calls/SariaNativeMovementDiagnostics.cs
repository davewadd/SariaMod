using Microsoft.Xna.Framework;
using System.Runtime.CompilerServices;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;

namespace SariaMod.Performance
{
    /// <summary>
    /// Records the narrow boundary between Saria's AI pass and Terraria's native
    /// projectile displacement. The native pass receives the velocity captured
    /// before AI, so this trace makes stale wet movement and direct AI corrections
    /// visible without changing the movement solver.
    /// </summary>
    public sealed class SariaNativeMovementDiagnostics : ModSystem
    {
        private const uint LogCooldownTicks = 30;
        private static readonly ConditionalWeakTable<Saria, MovementSample> Samples = new();

        public override void Load()
        {
            On.Terraria.Projectile.Update += ObserveProjectileUpdate;
        }

        public override void Unload()
        {
            On.Terraria.Projectile.Update -= ObserveProjectileUpdate;
            Samples.Clear();
        }

        internal static void RecordAiEnd(
            Saria saria,
            Vector2 position,
            Vector2 velocity,
            bool followSight,
            bool inWall,
            Vector2 idleTarget,
            Vector2 escapeTarget,
            int inWallTeleportTimer,
            int pathTeleportTimer,
            int idleTeleportTimer,
            int wallBlockedDirection,
            SariaDetectorApplyDiagnostics probeDiagnostics)
        {
            if (!Samples.TryGetValue(saria, out MovementSample sample))
                return;

            sample.HasAiEnd = true;
            sample.AiEndPosition = position;
            sample.AiEndVelocity = velocity;
            sample.FollowSight = followSight;
            sample.InWall = inWall;
            sample.IdleTarget = idleTarget;
            sample.EscapeTarget = escapeTarget;
            sample.InWallTeleportTimer = inWallTeleportTimer;
            sample.PathTeleportTimer = pathTeleportTimer;
            sample.IdleTeleportTimer = idleTeleportTimer;
            sample.WallBlockedDirection = wallBlockedDirection;
            sample.ProbesEnabled = probeDiagnostics.Enabled;
            sample.ProbePinkMask = probeDiagnostics.PinkMask;
            sample.ProbeGreenPausedMask = probeDiagnostics.GreenPausedMask;
        }

        internal static void RecordPositionGate(Saria saria, bool shouldUpdate)
        {
            if (!Samples.TryGetValue(saria, out MovementSample sample))
                return;

            sample.HasGate = true;
            sample.ShouldUpdatePosition = shouldUpdate;
        }

        private static void ObserveProjectileUpdate(
            On.Terraria.Projectile.orig_Update orig,
            Projectile projectile,
            int index)
        {
            if (!(projectile.ModProjectile is Saria saria))
            {
                orig(projectile, index);
                return;
            }

            MovementSample sample = Samples.GetOrCreateValue(saria);
            sample.Begin(projectile);
            try
            {
                orig(projectile, index);
            }
            finally
            {
                sample.RecordNativeEnd(projectile);
                LogSuspiciousBoundary(sample, projectile);
                sample.ClearFrame();
            }
        }

        internal static void RecordNativeInput(Saria saria, Vector2 before, Vector2 after)
        {
            if (Samples.TryGetValue(saria, out MovementSample sample))
                sample.RecordNativeInput(before, after);
        }

        private static void LogSuspiciousBoundary(MovementSample sample, Projectile projectile)
        {
            if (!sample.HasAiEnd || !sample.HasGate)
                return;

            Vector2 aiDelta = sample.AiEndPosition - sample.StartPosition;
            Vector2 nativeDelta = sample.NativeEndPosition - sample.AiEndPosition;
            bool wallInputCorrected = sample.HasNativeInput
                && sample.NativeInputBefore != sample.NativeInputAfter;
            bool staleNativeDisplacement = sample.ShouldUpdatePosition
                && sample.StartWet
                && sample.StartVelocity.LengthSquared() > 0.01f
                && sample.AiEndVelocity.LengthSquared() <= 0.01f
                && nativeDelta.LengthSquared() > 0.25f;
            bool wetWallContact = sample.ShouldUpdatePosition && sample.ProbesEnabled && projectile.wet
                && (sample.ProbeGreenPausedMask & 12) != 0
                && (sample.InWall || System.Math.Abs(sample.StartVelocity.X) > 0.0001f);

            if (!staleNativeDisplacement && !wallInputCorrected && !wetWallContact)
                return;
            if (sample.LastLogTick != uint.MaxValue
                && Main.GameUpdateCount - sample.LastLogTick < LogCooldownTicks)
            {
                return;
            }

            sample.LastLogTick = Main.GameUpdateCount;
            SariaDebug.LogSilent(
                "SariaNativeMovementBoundary",
                $"tick={Main.GameUpdateCount}|identity={projectile.identity}|owner={projectile.owner}|"
                + $"wetStart={sample.StartWet}|wetEnd={projectile.wet}|tileCollide={sample.StartTileCollide}|"
                + $"shouldUpdate={sample.ShouldUpdatePosition}|followSight={sample.FollowSight}|inWall={sample.InWall}|"
                + $"startPos={sample.StartPosition}|aiPos={sample.AiEndPosition}|finalPos={sample.NativeEndPosition}|"
                + $"startVel={sample.StartVelocity}|aiVel={sample.AiEndVelocity}|aiDelta={aiDelta}|nativeDelta={nativeDelta}|"
                + $"wallBlockedDirection={sample.WallBlockedDirection}|nativeInputBefore={sample.NativeInputBefore}|nativeInputAfter={sample.NativeInputAfter}|"
                + $"probePink={sample.ProbePinkMask}|probeGreenPaused={sample.ProbeGreenPausedMask}|"
                + $"idleTarget={sample.IdleTarget}|escapeTarget={sample.EscapeTarget}|"
                + $"inWallTeleport={sample.InWallTeleportTimer}|pathTeleport={sample.PathTeleportTimer}|"
                + $"idleTeleport={sample.IdleTeleportTimer}|event={(staleNativeDisplacement ? "stale" : wallInputCorrected ? "wall-input-corrected" : "wet-wall-contact")}");
        }

        private sealed class MovementSample
        {
            internal bool HasAiEnd;
            internal bool HasGate;
            internal bool ShouldUpdatePosition;
            internal bool StartWet;
            internal bool StartTileCollide;
            internal bool FollowSight;
            internal bool InWall;
            internal int WallBlockedDirection;
            internal bool ProbesEnabled;
            internal byte ProbePinkMask;
            internal byte ProbeGreenPausedMask;
            internal bool HasNativeInput;
            internal Vector2 StartPosition;
            internal Vector2 StartVelocity;
            internal Vector2 AiEndPosition;
            internal Vector2 AiEndVelocity;
            internal Vector2 NativeEndPosition;
            internal Vector2 NativeInputBefore;
            internal Vector2 NativeInputAfter;
            internal Vector2 IdleTarget;
            internal Vector2 EscapeTarget;
            internal int InWallTeleportTimer;
            internal int PathTeleportTimer;
            internal int IdleTeleportTimer;
            internal uint LastLogTick = uint.MaxValue;

            internal void Begin(Projectile projectile)
            {
                HasAiEnd = false;
                HasGate = false;
                ShouldUpdatePosition = true;
                StartWet = projectile.wet;
                StartTileCollide = projectile.tileCollide;
                StartPosition = projectile.position;
                StartVelocity = projectile.velocity;
                AiEndPosition = projectile.position;
                AiEndVelocity = projectile.velocity;
                NativeEndPosition = projectile.position;
                HasNativeInput = false;
                NativeInputBefore = Vector2.Zero;
                NativeInputAfter = Vector2.Zero;
                IdleTarget = Vector2.Zero;
                EscapeTarget = Vector2.Zero;
                InWallTeleportTimer = 0;
                PathTeleportTimer = 0;
                IdleTeleportTimer = 0;
            }

            internal void RecordNativeEnd(Projectile projectile)
            {
                NativeEndPosition = projectile.position;
            }

            internal void RecordNativeInput(Vector2 before, Vector2 after)
            {
                HasNativeInput = true;
                NativeInputBefore = before;
                NativeInputAfter = after;
            }

            internal void ClearFrame()
            {
                HasAiEnd = false;
                HasGate = false;
            }
        }
    }
}
