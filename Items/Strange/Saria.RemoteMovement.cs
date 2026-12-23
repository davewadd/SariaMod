using Microsoft.Xna.Framework;
using System;
using System.Globalization;
using Terraria;
using Terraria.ID;
using SariaMod.Diagnostics;
using SariaMod.Performance;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const float RemoteFollowSnapDistance = 96f;
        private const int RemoteFollowInterpolationDelayTicks = 5;

        private Vector2 _remoteSimulationPosition;
        private Vector2 _remoteSimulationFramePosition;
        private Vector2 _remoteSimulationFrameVelocity;
        private Vector2 _remotePreviousSnapshotPosition;
        private Vector2 _remotePreviousSnapshotVelocity;
        private Vector2 _remoteSnapshotPosition;
        private Vector2 _remoteSnapshotVelocity;
        private ulong _remoteSnapshotReceivedTick;
        private ulong _remotePreviousSnapshotTick;
        private ulong _remoteSnapshotGap;
        private int _remoteSnapshotCount;
        private bool _remoteHasPreviousSnapshot;
        private bool _remoteSimulationInitialized;
        private bool _remoteSimulationActive;
        private float _remoteSnapshotDelta;
        private float _remotePredictionError;
        private ulong _remoteRenderTick;
        private float _remoteInterpolationAlpha;
        private bool _remoteBufferStarved;
        private bool _remoteBufferSnap;
        private Vector2 _remoteRenderedFrameDelta;
        private Vector2 _remoteReceiveBeforePosition;
        private Vector2 _remoteReceiveBeforeVelocity;
        private bool _remoteReceiveCaptureValid;
        private uint _followDiagnosticSendSequence;
        private uint _followDiagnosticReceivedSequence;

        private bool _followTraceStartFollow;
        private bool _followTraceStartCursed;
        private bool _followTraceStartLinkCable;
        private bool _followTraceStartManual;
        private bool _followTraceStartActive;
        private bool _followTraceStartProbesActive;
        private ulong _followTraceStartTick;
        private Vector2 _followTraceStartPosition;
        private Vector2 _followTraceStartVelocity;
        private int _followTraceStartPathCount;
        private int _followTraceStartPathIndex;
        private SariaDetectorApplyDiagnostics _lastProbeApplyDiagnostics;
        // Set only by an actual wall velocity correction in Saria.AI. The native
        // wet movement pass receives velocity captured before AI, so this one-frame
        // marker lets the boundary hook replace only the blocked X component.
        private int _nativeWallBlockedDirection;

        private bool IsRemoteClient =>
            Main.netMode == NetmodeID.MultiplayerClient
            && Main.myPlayer != Projectile.owner;

        private bool IsRemoteFollowClient =>
            IsRemoteClient && OwnerDrivenMovement;

        private string RemoteFollowMode =>
            GetFollowMode(Follow, _linkCableFollow, _linkCableManual);

        private static string GetFollowMode(bool follow, bool linkCable, bool manual)
        {
            if (manual)
                return "LINK_CABLE_MANUAL";

            return follow && linkCable
                ? "FOLLOW+LINK_CABLE"
                : follow
                    ? "FOLLOW"
                    : linkCable
                        ? "LINK_CABLE"
                        : "NONE";
        }

        private static string TraceVector(Vector2 value)
        {
            return value.X.ToString("0.000", CultureInfo.InvariantCulture)
                + ":"
                + value.Y.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static string TraceFloat(float value)
        {
            return value.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static byte GetPinkMask(SariaDetectorResult[] results)
        {
            byte mask = 0;
            for (int i = 0; i < results.Length && i < 8; i++)
                if (results[i].Pink) mask |= (byte)(1 << i);
            return mask;
        }

        private static byte GetGreenMask(SariaDetectorResult[] results)
        {
            byte mask = 0;
            for (int i = 0; i < results.Length && i < 8; i++)
                if (results[i].Green) mask |= (byte)(1 << i);
            return mask;
        }

        private static byte GetYellowMask(SariaDetectorResult[] results)
        {
            byte mask = 0;
            for (int i = 0; i < results.Length && i < 8; i++)
                if (results[i].Yellow) mask |= (byte)(1 << i);
            return mask;
        }

        private static byte GetSuppressedMask(SariaDetectorResult[] results)
        {
            byte mask = 0;
            for (int i = 0; i < results.Length && i < 8; i++)
                if (results[i].Suppressed) mask |= (byte)(1 << i);
            return mask;
        }

        private static byte GetYellowSuppressedMask(SariaDetectorResult[] results)
        {
            byte mask = 0;
            for (int i = 0; i < results.Length && i < 8; i++)
                if (results[i].YellowSuppressed) mask |= (byte)(1 << i);
            return mask;
        }

        private static byte GetGreenPausedMask(SariaDetectorResult[] results)
        {
            byte mask = 0;
            for (int i = 0; i < results.Length && i < 8; i++)
                if (results[i].GreenPaused) mask |= (byte)(1 << i);
            return mask;
        }

        internal void BeginFollowDiagnosticTick()
        {
            _followTraceStartTick = Main.GameUpdateCount;
            _followTraceStartFollow = Follow;
            _followTraceStartCursed = Cursed;
            _followTraceStartLinkCable = _linkCableFollow;
            _followTraceStartManual = _linkCableManual;
            _followTraceStartActive = OwnerDrivenMovement;
            _followTraceStartProbesActive = ProbesActive;
            _followTraceStartPosition = Projectile.position;
            _followTraceStartVelocity = Projectile.velocity;
            _followTraceStartPathCount = _followPath.Count;
            _followTraceStartPathIndex = _followPathIndex;
        }

        internal Vector2 CorrectNativeMovementInput(Vector2 savedVelocity, bool wet)
        {
            // A projectile can reach this boundary more than once in a native
            // update path. Consume the AI result on the first boundary call so a
            // later call cannot apply the same correction a second time.
            int blockedDirection = _nativeWallBlockedDirection;
            _nativeWallBlockedDirection = 0;

            if (wet
                && blockedDirection != 0
                && Math.Sign(savedVelocity.X) == blockedDirection)
            {
                savedVelocity.X = Projectile.velocity.X;
            }
            return savedVelocity;
        }

        internal void RecordNativeWallCorrection(Vector2 velocityBefore, Vector2 velocityAfter)
        {
            if (_followPath.Count != 0
                || Math.Abs(velocityBefore.X - velocityAfter.X) <= 0.0001f
                || Math.Abs(velocityAfter.X) > 0.0025f)
            {
                return;
            }

            int blockedDirection = Math.Sign(velocityBefore.X);
            if (blockedDirection != 0)
                _nativeWallBlockedDirection = blockedDirection;
        }

        internal uint PrepareFollowDiagnosticSendSequence()
        {
            bool ownerAuthority = Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient
                    && Main.myPlayer == Projectile.owner);
            if (ownerAuthority)
                _followDiagnosticSendSequence++;
            return _followDiagnosticSendSequence;
        }

        internal void SetFollowDiagnosticReceivedSequence(uint sequence)
        {
            _followDiagnosticReceivedSequence = sequence;
        }

        internal void LogFollowExtraAISendTrace(uint sequence)
        {
            if (Main.netMode == NetmodeID.Server
                || Main.myPlayer != Projectile.owner
                || !OwnerDrivenMovement)
            {
                return;
            }

            SariaDebug.LogFollowTrace(
                true,
                "TX_EXTRA_AI",
                $"tick={Main.GameUpdateCount}|seq={sequence}|projectile={Projectile.whoAmI}|"
                + $"identity={Projectile.identity}|owner={Projectile.owner}|mode={RemoteFollowMode}|"
                + $"follow={Follow}|cursed={Cursed}|linkCable={_linkCableFollow}|"
                + $"position={TraceVector(Projectile.position)}|velocity={TraceVector(Projectile.velocity)}|"
                + $"marked={TraceVector(_followMarkedPosition)}|pathCount={_followPath.Count}|"
                + $"pathIndex={_followPathIndex}|pathTimer={_followPathTimer}|"
                + $"inWallTeleport={_inWallTeleportTimer}|pathTeleport={_pathTeleportTimer}|"
                + $"idleTeleport={_idleTeleportTimer}|probesActive={ProbesActive}|"
                + $"probePink={_lastProbeApplyDiagnostics.PinkMask}|"
                + $"probeGreen={_lastProbeApplyDiagnostics.GreenMask}|"
                + $"probeYellow={_lastProbeApplyDiagnostics.YellowMask}|"
                + $"probeActive={_lastProbeApplyDiagnostics.ActiveMask}|"
                + $"probeSuppressed={_lastProbeApplyDiagnostics.SuppressedMask}|"
                + $"probeYellowSuppressed={_lastProbeApplyDiagnostics.YellowSuppressedMask}|"
                + $"probeGreenPaused={_lastProbeApplyDiagnostics.GreenPausedMask}|"
                + $"probeCorrection={_lastProbeApplyDiagnostics.PositionCorrectionMask}|"
                + $"probeYellowCorrection={_lastProbeApplyDiagnostics.YellowCorrectionMask}|"
                + $"probeVelocityCorrection={_lastProbeApplyDiagnostics.VelocityCorrectionMask}|"
                + $"probeSuppressedVelocityCorrection={_lastProbeApplyDiagnostics.SuppressedVelocityCorrectionMask}|"
                + $"coverage={TraceFloat(_dbgOverallCoverage)}|orangeCoverage={TraceFloat(_dbgOrangeCoverage)}|"
                + $"inWall={_inWall}|cursedSeparated={_cursedSeparated}|netUpdate={Projectile.netUpdate}");
        }

        internal void RecordFollowDiagnosticTick(Player ownerPlayer, bool isOwnerAuthority)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            bool active = OwnerDrivenMovement;
            if (!_followTraceStartActive && !active)
                return;

            bool ownerSide = isOwnerAuthority;
            Vector2 ownerCenter = ownerPlayer?.Center ?? Vector2.Zero;
            Vector2 localPlayerCenter = Main.LocalPlayer?.Center ?? Vector2.Zero;
            Vector2 currentWaypoint = _followPath.Count > 0
                && _followPathIndex >= 0
                && _followPathIndex < _followPath.Count
                ? _followPath[_followPathIndex]
                : Vector2.Zero;
            ulong snapshotAge = IsRemoteClient && Main.GameUpdateCount >= _remoteSnapshotReceivedTick
                ? Main.GameUpdateCount - _remoteSnapshotReceivedTick
                : 0;
            byte syncedPink = GetPinkMask(_syncedDiagnosticDetectorResults);
            byte syncedGreen = GetGreenMask(_syncedDiagnosticDetectorResults);
            byte syncedYellow = GetYellowMask(_syncedDiagnosticDetectorResults);
            byte syncedSuppressed = GetSuppressedMask(_syncedDiagnosticDetectorResults);
            byte syncedYellowSuppressed = GetYellowSuppressedMask(_syncedDiagnosticDetectorResults);
            byte syncedGreenPaused = GetGreenPausedMask(_syncedDiagnosticDetectorResults);

            SariaDebug.LogFollowTrace(
                ownerSide,
                "AI_TICK",
                $"tick={Main.GameUpdateCount}|startTick={_followTraceStartTick}|projectile={Projectile.whoAmI}|"
                + $"identity={Projectile.identity}|owner={Projectile.owner}|"
                + $"startMode={GetFollowMode(_followTraceStartFollow, _followTraceStartLinkCable, _followTraceStartManual)}|"
                + $"mode={RemoteFollowMode}|startFollow={_followTraceStartFollow}|follow={Follow}|"
                + $"startCursed={_followTraceStartCursed}|cursed={Cursed}|"
                + $"startLinkCable={_followTraceStartLinkCable}|linkCable={_linkCableFollow}|"
                + $"startPosition={TraceVector(_followTraceStartPosition)}|"
                + $"position={TraceVector(Projectile.position)}|"
                + $"positionDelta={TraceVector(Projectile.position - _followTraceStartPosition)}|"
                + $"startVelocity={TraceVector(_followTraceStartVelocity)}|"
                + $"velocity={TraceVector(Projectile.velocity)}|"
                + $"velocityDelta={TraceVector(Projectile.velocity - _followTraceStartVelocity)}|"
                + $"ownerCenter={TraceVector(ownerCenter)}|localPlayerCenter={TraceVector(localPlayerCenter)}|"
                + $"ownerDistance={TraceFloat(Vector2.Distance(Projectile.Center, ownerCenter))}|"
                + $"localPlayerDistance={TraceFloat(Vector2.Distance(Projectile.Center, localPlayerCenter))}|"
                + $"marked={TraceVector(_followMarkedPosition)}|waypoint={TraceVector(currentWaypoint)}|"
                + $"pathCount={_followPath.Count}|pathIndex={_followPathIndex}|"
                + $"startPathCount={_followTraceStartPathCount}|startPathIndex={_followTraceStartPathIndex}|"
                + $"pathTimer={_followPathTimer}|pathTeleport={_pathTeleportTimer}|"
                + $"inWallTeleport={_inWallTeleportTimer}|idleTeleport={_idleTeleportTimer}|"
                + $"probesEnabled={_lastProbeApplyDiagnostics.Enabled}|"
                + $"localProbeSuppressYellow={_lastProbeApplyDiagnostics.SuppressYellow}|"
                + $"startProbesActive={_followTraceStartProbesActive}|probesActive={ProbesActive}|"
                + $"localProbePink={_lastProbeApplyDiagnostics.PinkMask}|"
                + $"localProbeGreen={_lastProbeApplyDiagnostics.GreenMask}|"
                + $"localProbeYellow={_lastProbeApplyDiagnostics.YellowMask}|"
                + $"localProbeActive={_lastProbeApplyDiagnostics.ActiveMask}|"
                + $"localProbeSuppressed={_lastProbeApplyDiagnostics.SuppressedMask}|"
                + $"localProbeYellowSuppressed={_lastProbeApplyDiagnostics.YellowSuppressedMask}|"
                + $"localProbeGreenPaused={_lastProbeApplyDiagnostics.GreenPausedMask}|"
                + $"localProbeCorrection={_lastProbeApplyDiagnostics.PositionCorrectionMask}|"
                + $"localProbeYellowCorrection={_lastProbeApplyDiagnostics.YellowCorrectionMask}|"
                + $"localProbeVelocityCorrection={_lastProbeApplyDiagnostics.VelocityCorrectionMask}|"
                + $"localProbeSuppressedVelocityCorrection={_lastProbeApplyDiagnostics.SuppressedVelocityCorrectionMask}|"
                + $"localProbePositionBefore={TraceVector(_lastProbeApplyDiagnostics.PositionBefore)}|"
                + $"localProbePositionAfter={TraceVector(_lastProbeApplyDiagnostics.PositionAfter)}|"
                + $"localProbePositionDelta={TraceVector(_lastProbeApplyDiagnostics.PositionDelta)}|"
                + $"localProbeVelocityBefore={TraceVector(_lastProbeApplyDiagnostics.VelocityBefore)}|"
                + $"localProbeVelocityAfter={TraceVector(_lastProbeApplyDiagnostics.VelocityAfter)}|"
                + $"localProbeVelocityDelta={TraceVector(_lastProbeApplyDiagnostics.VelocityDelta)}|"
                + $"ownerProbeActive={_syncedDiagnosticProbesActive}|ownerProbePink={syncedPink}|"
                + $"ownerProbeGreen={syncedGreen}|ownerProbeYellow={syncedYellow}|"
                + $"ownerProbeSuppressed={syncedSuppressed}|"
                + $"ownerProbeYellowSuppressed={syncedYellowSuppressed}|"
                + $"ownerProbeGreenPaused={syncedGreenPaused}|"
                + $"ownerInWall={_syncedDiagnosticInWall}|"
                + $"ownerOutOfBounds={_syncedDiagnosticOutOfBounds}|"
                + $"ownerCursedSeparated={_syncedDiagnosticCursedSeparated}|"
                + $"ownerFollowSight={_syncedDiagnosticFollowSight}|"
                + $"localInWall={_inWall}|localOutOfBounds={_dbgOutOfBounds}|"
                + $"localCursedSeparated={_cursedSeparated}|localFollowSight={_followSight}|"
                + $"localCoverage={TraceFloat(_dbgOverallCoverage)}|"
                + $"ownerCoverage={TraceFloat(_syncedDiagnosticOverallCoverage)}|"
                + $"localOrangeCoverage={TraceFloat(_dbgOrangeCoverage)}|"
                + $"ownerOrangeCoverage={TraceFloat(_syncedDiagnosticOrangeCoverage)}|"
                + $"remoteSnapshotSequence={_followDiagnosticReceivedSequence}|"
                + $"remoteSnapshotAge={snapshotAge}|remoteSnapshotGap={_remoteSnapshotGap}|"
                + $"remotePacketPosition={TraceVector(_remoteSnapshotPosition)}|"
                + $"remotePacketVelocity={TraceVector(_remoteSnapshotVelocity)}|"
                + $"remoteSimulationPosition={TraceVector(_remoteSimulationPosition)}|"
                + $"remoteRenderedFrameDelta={TraceVector(_remoteRenderedFrameDelta)}|"
                + $"remotePredictionError={TraceFloat(_remotePredictionError)}|"
                + $"remoteBufferCount={_remoteSnapshotCount}|"
                + $"remoteRenderTick={_remoteRenderTick}|"
                + $"remoteInterpolationAlpha={TraceFloat(_remoteInterpolationAlpha)}|"
                + $"remoteBufferStarved={_remoteBufferStarved}|"
                + $"remoteBufferSnap={_remoteBufferSnap}|"
                + $"netUpdate={Projectile.netUpdate}");
        }

        private void LogRemoteFollowReceiveTrace(
            bool active,
            Vector2 packetPosition,
            Vector2 packetVelocity,
            ulong snapshotGap)
        {
            if (!IsRemoteClient)
                return;

            SariaDebug.LogFollowTrace(
                false,
                "RX_EXTRA_AI",
                $"tick={Main.GameUpdateCount}|seq={_followDiagnosticReceivedSequence}|"
                + $"projectile={Projectile.whoAmI}|identity={Projectile.identity}|owner={Projectile.owner}|"
                + $"mode={RemoteFollowMode}|active={active}|follow={Follow}|cursed={Cursed}|"
                + $"linkCable={_linkCableFollow}|beforePosition={TraceVector(_remoteReceiveBeforePosition)}|"
                + $"beforeVelocity={TraceVector(_remoteReceiveBeforeVelocity)}|"
                + $"packetPosition={TraceVector(packetPosition)}|packetVelocity={TraceVector(packetVelocity)}|"
                + $"pathCount={_followPath.Count}|pathIndex={_followPathIndex}|"
                + $"marked={TraceVector(_followMarkedPosition)}|pathTimer={_followPathTimer}|"
                + $"inWallTeleport={_inWallTeleportTimer}|pathTeleport={_pathTeleportTimer}|"
                + $"idleTeleport={_idleTeleportTimer}|ownerProbeActive={_syncedDiagnosticProbesActive}|"
                + $"ownerProbePink={GetPinkMask(_syncedDiagnosticDetectorResults)}|"
                + $"ownerProbeGreen={GetGreenMask(_syncedDiagnosticDetectorResults)}|"
                + $"ownerProbeYellow={GetYellowMask(_syncedDiagnosticDetectorResults)}|"
                + $"ownerProbeSuppressed={GetSuppressedMask(_syncedDiagnosticDetectorResults)}|"
                + $"ownerProbeYellowSuppressed={GetYellowSuppressedMask(_syncedDiagnosticDetectorResults)}|"
                + $"ownerProbeGreenPaused={GetGreenPausedMask(_syncedDiagnosticDetectorResults)}|"
                + $"ownerInWall={_syncedDiagnosticInWall}|ownerOutOfBounds={_syncedDiagnosticOutOfBounds}|"
                + $"ownerCursedSeparated={_syncedDiagnosticCursedSeparated}|"
                + $"ownerCoverage={TraceFloat(_syncedDiagnosticOverallCoverage)}|"
                + $"ownerOrangeCoverage={TraceFloat(_syncedDiagnosticOrangeCoverage)}|"
                + $"snapshotGap={snapshotGap}|receiveCaptured={_remoteReceiveCaptureValid}");
        }

        public override bool ShouldUpdatePosition()
        {
            // The observer is advanced by the reconciled snapshot in AI. Prevent
            // Terraria from applying the received velocity a second time after AI.
            // Manual movement already integrates native tile/slope collision
            // inside AI. The server holds the owner's result between packets.
            bool shouldUpdate = !_linkCableManual && !IsRemoteFollowClient && !IsInElectricBall
                && !SubWorlds.TrainingDimensionSession.PauseActor(this);
            SariaNativeMovementDiagnostics.RecordPositionGate(this, shouldUpdate);
            return shouldUpdate;
        }

        internal void CaptureRemoteFollowReceiveStart()
        {
            _remoteReceiveCaptureValid = IsRemoteClient;
            if (!_remoteReceiveCaptureValid)
                return;

            _remoteReceiveBeforePosition = Projectile.position;
            _remoteReceiveBeforeVelocity = Projectile.velocity;
        }

        internal void RecordRemoteFollowSnapshot()
        {
            if (!IsRemoteClient)
            {
                _remoteReceiveCaptureValid = false;
                return;
            }

            bool active = OwnerDrivenMovement;
            Vector2 packetPosition = Projectile.position;
            Vector2 packetVelocity = Projectile.velocity;
            if (!active)
            {
                LogRemoteFollowReceiveTrace(
                    false,
                    packetPosition,
                    packetVelocity,
                    0);
                _remoteReceiveCaptureValid = false;
                return;
            }

            Vector2 previousPosition = _remoteSimulationInitialized
                ? _remoteSimulationPosition
                : Projectile.position;

            if (_remoteSnapshotCount > 0)
            {
                _remotePreviousSnapshotPosition = _remoteSnapshotPosition;
                _remotePreviousSnapshotVelocity = _remoteSnapshotVelocity;
                _remotePreviousSnapshotTick = _remoteSnapshotReceivedTick;
                _remoteHasPreviousSnapshot = true;
            }
            else
            {
                _remotePreviousSnapshotPosition = Projectile.position;
                _remotePreviousSnapshotVelocity = Projectile.velocity;
                _remotePreviousSnapshotTick = Main.GameUpdateCount;
                _remoteHasPreviousSnapshot = false;
            }

            _remoteSnapshotPosition = Projectile.position;
            _remoteSnapshotVelocity = Projectile.velocity;
            _remoteSnapshotReceivedTick = Main.GameUpdateCount;
            _remoteSnapshotGap = _remoteSnapshotCount == 0
                ? 0
                : _remoteSnapshotReceivedTick - _remotePreviousSnapshotTick;
            _remoteSnapshotCount++;
            _remoteSnapshotDelta = Vector2.Distance(previousPosition, _remoteSnapshotPosition);

            bool receiveCaptured = _remoteReceiveCaptureValid;
            LogRemoteFollowReceiveTrace(
                true,
                _remoteSnapshotPosition,
                _remoteSnapshotVelocity,
                _remoteSnapshotGap);
            _remoteReceiveCaptureValid = false;

            if (_remoteSnapshotCount % 6 != 0)
                return;

            Player ownerPlayer = Projectile.owner >= 0 && Projectile.owner < Main.maxPlayers
                ? Main.player[Projectile.owner]
                : null;
            float localDistance = ownerPlayer != null
                ? Vector2.Distance(Projectile.Center, ownerPlayer.Center)
                : -1f;
            float localPlayerDistance = Main.LocalPlayer != null
                ? Vector2.Distance(Projectile.Center, Main.LocalPlayer.Center)
                : -1f;
            float simulatedDistance = ownerPlayer != null
                ? Vector2.Distance(_remoteSimulationPosition + new Vector2(Projectile.width, Projectile.height) * 0.5f, ownerPlayer.Center)
                : -1f;

            SariaDebug.LogFollow(
                false,
                $"REMOTE_FOLLOW_RX tick={Main.GameUpdateCount} mode={RemoteFollowMode} "
                + $"follow={Follow} cursed={Cursed} linkCable={_linkCableFollow} "
                + $"projectile={Projectile.whoAmI} identity={Projectile.identity} owner={Projectile.owner} "
                + $"gap={_remoteSnapshotGap} path={_followPath.Count} index={_followPathIndex} "
                + $"beforePosition={_remoteReceiveBeforePosition} beforeVelocity={_remoteReceiveBeforeVelocity} "
                + $"packetPosition={_remoteSnapshotPosition} packetVelocity={_remoteSnapshotVelocity} "
                + $"packetDelta={_remoteSnapshotDelta:0.00} localDistance={localDistance:0.00} "
                + $"localPlayerDistance={localPlayerDistance:0.00} "
                + $"simulatedDistance={simulatedDistance:0.00} "
                + $"receiveCaptured={receiveCaptured}");
        }

        internal void UpdateRemoteFollowSimulation()
        {
            using var timing = PerformanceProfiler.Measure(PerformanceCategory.SariaFollowRemote);
            if (!IsRemoteFollowClient)
            {
                _remoteSimulationInitialized = false;
                _remoteSimulationActive = false;
                _remoteSnapshotCount = 0;
                _remoteHasPreviousSnapshot = false;
                _remoteRenderTick = 0;
                _remoteInterpolationAlpha = 0f;
                _remoteBufferStarved = false;
                _remoteBufferSnap = false;
                _remoteRenderedFrameDelta = Vector2.Zero;
                return;
            }

            if (!_remoteSimulationInitialized)
            {
                _remoteSimulationPosition = Projectile.position;
                _remoteSimulationFrameVelocity = Projectile.velocity;
                _remoteSimulationInitialized = true;
            }

            _remoteRenderTick = Main.GameUpdateCount > RemoteFollowInterpolationDelayTicks
                ? Main.GameUpdateCount - RemoteFollowInterpolationDelayTicks
                : 0;
            _remoteInterpolationAlpha = 0f;
            _remoteBufferStarved = false;
            _remoteBufferSnap = false;

            Vector2 targetPosition = _remoteSimulationPosition;
            Vector2 targetVelocity = _remoteSimulationFrameVelocity;
            bool teleportActive = _inWallTeleportTimer > 0
                || _pathTeleportTimer > 0
                || _idleTeleportTimer > 0;
            bool largeDiscontinuity = _remoteHasPreviousSnapshot
                && Vector2.Distance(
                    _remotePreviousSnapshotPosition,
                    _remoteSnapshotPosition) > RemoteFollowSnapDistance;

            if (_remoteSnapshotCount > 0)
            {
                targetPosition = _remoteSnapshotPosition;
                targetVelocity = _remoteSnapshotVelocity;

                if (!teleportActive
                    && !largeDiscontinuity
                    && _remoteHasPreviousSnapshot
                    && _remotePreviousSnapshotTick < _remoteSnapshotReceivedTick)
                {
                    if (_remoteRenderTick <= _remotePreviousSnapshotTick)
                    {
                        targetPosition = _remotePreviousSnapshotPosition;
                        targetVelocity = _remotePreviousSnapshotVelocity;
                    }
                    else if (_remoteRenderTick < _remoteSnapshotReceivedTick)
                    {
                        ulong interval = _remoteSnapshotReceivedTick - _remotePreviousSnapshotTick;
                        _remoteInterpolationAlpha = Math.Clamp(
                            (_remoteRenderTick - _remotePreviousSnapshotTick) / (float)interval,
                            0f,
                            1f);
                        targetPosition = Vector2.Lerp(
                            _remotePreviousSnapshotPosition,
                            _remoteSnapshotPosition,
                            _remoteInterpolationAlpha);
                        targetVelocity = Vector2.Lerp(
                            _remotePreviousSnapshotVelocity,
                            _remoteSnapshotVelocity,
                            _remoteInterpolationAlpha);
                    }
                    else
                    {
                        // Do not extrapolate from the newest packet. Holding the
                        // newest known point avoids creating another moving target
                        // when the server relay has a longer packet gap.
                        _remoteBufferStarved = true;
                    }
                }
                else if (teleportActive || largeDiscontinuity)
                {
                    _remoteBufferSnap = true;
                    _remoteHasPreviousSnapshot = false;
                }
            }

            _remoteRenderedFrameDelta = targetPosition - _remoteSimulationPosition;
            _remotePredictionError = Vector2.Distance(
                _remoteSimulationPosition,
                targetPosition);
            _remoteSimulationPosition = targetPosition;
            _remoteSimulationFramePosition = targetPosition;
            _remoteSimulationFrameVelocity = targetVelocity;
            Projectile.position = targetPosition;
            Projectile.velocity = targetVelocity;
            _remoteSimulationActive = true;
        }

        internal void FinalizeRemoteFollowSimulation()
        {
            if (!_remoteSimulationActive)
                return;

            // The remote copy is driven by the interpolated snapshot above. Keep
            // local detector and steering code from applying a second position
            // integration, and prevent vanilla projectile movement from advancing
            // the same snapshot a second time after AI returns.
            Projectile.position = _remoteSimulationFramePosition;
            Projectile.velocity = _remoteSimulationFrameVelocity;
        }

        internal void LogRemoteFollowSimulationSample(Player ownerPlayer, bool isOwnerAuthority)
        {
            if (Main.netMode == NetmodeID.Server
                || !OwnerDrivenMovement
                || Main.GameUpdateCount % 30 != 0)
            {
                return;
            }

            Vector2 position = Projectile.position;
            Vector2 center = Projectile.Center;
            float localDistance = ownerPlayer != null
                ? Vector2.Distance(center, ownerPlayer.Center)
                : -1f;
            float localPlayerDistance = Main.LocalPlayer != null
                ? Vector2.Distance(center, Main.LocalPlayer.Center)
                : -1f;
            Vector2 packetPosition = IsRemoteClient
                ? _remoteSnapshotPosition
                : position;
            float packetDistance = ownerPlayer != null
                ? Vector2.Distance(
                    packetPosition + new Vector2(Projectile.width, Projectile.height) * 0.5f,
                    ownerPlayer.Center)
                : -1f;
            ulong snapshotAge = IsRemoteClient && Main.GameUpdateCount >= _remoteSnapshotReceivedTick
                ? Main.GameUpdateCount - _remoteSnapshotReceivedTick
                : 0;

            SariaDebug.LogFollow(
                isOwnerAuthority,
                $"REMOTE_FOLLOW_SIM tick={Main.GameUpdateCount} mode={RemoteFollowMode} "
                + $"follow={Follow} cursed={Cursed} linkCable={_linkCableFollow} "
                + $"projectile={Projectile.whoAmI} identity={Projectile.identity} owner={Projectile.owner} "
                + $"position={position} center={center} velocity={Projectile.velocity} "
                + $"playerCenter={ownerPlayer?.Center ?? Vector2.Zero} localDistance={localDistance:0.00} "
                + $"localPlayerCenter={Main.LocalPlayer?.Center ?? Vector2.Zero} localPlayerDistance={localPlayerDistance:0.00} "
                + $"packetPosition={packetPosition} packetDistance={packetDistance:0.00} "
                + $"packetVelocity={_remoteSnapshotVelocity} snapshotAge={snapshotAge} "
                + $"path={_followPath.Count} index={_followPathIndex} "
                + $"predictionError={_remotePredictionError:0.00} packetDelta={_remoteSnapshotDelta:0.00} "
                + $"snapshotGap={_remoteSnapshotGap} bufferCount={_remoteSnapshotCount} "
                + $"renderTick={_remoteRenderTick} interpolationAlpha={_remoteInterpolationAlpha:0.000} "
                + $"bufferStarved={_remoteBufferStarved} bufferSnap={_remoteBufferSnap} "
                + $"renderedFrameDelta={_remoteRenderedFrameDelta}");
        }
    }
}
