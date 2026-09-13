using System;
using System.Collections.Generic;

namespace SariaMod.Performance
{
    internal readonly struct HookshotCaptureRecord
    {
        public HookshotCaptureRecord(
            DateTime utcTime,
            string eventName,
            int sessionId,
            HookshotMotionDiagnostic diagnostic,
            bool rightClickHeld,
            int mouseX,
            int mouseY)
        {
            UtcTime = utcTime;
            EventName = eventName ?? string.Empty;
            SessionId = sessionId;
            Diagnostic = diagnostic;
            RightClickHeld = rightClickHeld;
            MouseX = mouseX;
            MouseY = mouseY;
        }

        public DateTime UtcTime { get; }
        public string EventName { get; }
        public int SessionId { get; }
        public HookshotMotionDiagnostic Diagnostic { get; }
        public bool RightClickHeld { get; }
        public int MouseX { get; }
        public int MouseY { get; }
    }

    internal readonly struct HookshotCaptureStatus
    {
        public static readonly HookshotCaptureStatus Empty = new HookshotCaptureStatus(
            false,
            -1,
            0,
            0,
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            0);

        public HookshotCaptureStatus(
            bool isActive,
            int activeProjectileIdentity,
            int activeSessionCount,
            int activeSampleCount,
            string state,
            string path,
            string error,
            int lastCompletedSessionId,
            int lastCompletedSampleCount)
        {
            IsActive = isActive;
            ActiveProjectileIdentity = activeProjectileIdentity;
            ActiveSessionCount = activeSessionCount;
            ActiveSampleCount = activeSampleCount;
            State = state ?? string.Empty;
            Path = path ?? string.Empty;
            Error = error ?? string.Empty;
            LastCompletedSessionId = lastCompletedSessionId;
            LastCompletedSampleCount = lastCompletedSampleCount;
        }

        public bool IsActive { get; }
        public int ActiveProjectileIdentity { get; }
        public int ActiveSessionCount { get; }
        public int ActiveSampleCount { get; }
        public string State { get; }
        public string Path { get; }
        public string Error { get; }
        public int LastCompletedSessionId { get; }
        public int LastCompletedSampleCount { get; }
    }

    internal static class HookshotRightClickCapture
    {
        private const int MaxSamplesPerSegment = 1200;
        private const ulong MaxUpdatesPerSegment = 1200UL;
        private const int MaxConcurrentSessions = 8;

        private sealed class CaptureSession
        {
            public CaptureSession(int sessionId, int projectileIdentity, ulong startUpdateTick)
            {
                SessionId = sessionId;
                ProjectileIdentity = projectileIdentity;
                StartUpdateTick = startUpdateTick;
                LastUpdateTick = ulong.MaxValue;
                Samples = new List<HookshotCaptureRecord>(MaxSamplesPerSegment);
            }

            public int SessionId { get; }
            public int ProjectileIdentity { get; }
            public ulong StartUpdateTick { get; }
            public ulong LastUpdateTick { get; set; }
            public List<HookshotCaptureRecord> Samples { get; }
        }

        private static readonly Dictionary<int, CaptureSession> Sessions = new Dictionary<int, CaptureSession>();
        private static int _nextSessionId;
        private static int _lastCompletedSessionId;
        private static int _lastCompletedSampleCount;
        private static string _lastState = "idle";

        public static HookshotCaptureStatus Status
        {
            get
            {
                int sampleCount = 0;
                int projectileIdentity = -1;
                foreach (CaptureSession session in Sessions.Values)
                {
                    projectileIdentity = session.ProjectileIdentity;
                    sampleCount += session.Samples.Count;
                }

                return new HookshotCaptureStatus(
                    Sessions.Count > 0,
                    projectileIdentity,
                    Sessions.Count,
                    sampleCount,
                    _lastState,
                    PerformanceTelemetryWriter.HookshotLogPath,
                    PerformanceTelemetryWriter.LastError,
                    _lastCompletedSessionId,
                    _lastCompletedSampleCount);
            }
        }

        public static void Record(
            int projectileIdentity,
            HookshotMotionDiagnostic diagnostic,
            bool rightClickHeld,
            int mouseX,
            int mouseY)
        {
            if (!PerformanceTelemetryWriter.IsRecording)
                return;

            if (projectileIdentity < 0 || !diagnostic.HasSample)
                return;

            if (!Sessions.TryGetValue(projectileIdentity, out CaptureSession session))
            {
                if (Sessions.Count >= MaxConcurrentSessions)
                {
                    _lastState = "session limit reached";
                    return;
                }

                session = new CaptureSession(++_nextSessionId, projectileIdentity, diagnostic.UpdateTick);
                Sessions.Add(projectileIdentity, session);
                _lastState = "recording";
            }

            if (session.LastUpdateTick == diagnostic.UpdateTick)
                return;

            if (diagnostic.UpdateTick - session.StartUpdateTick >= MaxUpdatesPerSegment
                || session.Samples.Count >= MaxSamplesPerSegment)
            {
                FinishSession(session, diagnostic, rightClickHeld, mouseX, mouseY, "segment_limit");
                Sessions.Remove(projectileIdentity);
                session = new CaptureSession(++_nextSessionId, projectileIdentity, diagnostic.UpdateTick);
                Sessions.Add(projectileIdentity, session);
                _lastState = "recording";
            }

            HookshotCaptureRecord sample = new HookshotCaptureRecord(
                DateTime.UtcNow,
                "sample",
                session.SessionId,
                diagnostic,
                rightClickHeld,
                mouseX,
                mouseY);
            session.Samples.Add(sample);
            session.LastUpdateTick = diagnostic.UpdateTick;
        }

        public static void End(
            int projectileIdentity,
            string reason,
            bool rightClickHeld,
            int mouseX,
            int mouseY)
        {
            if (!PerformanceTelemetryWriter.IsRecording)
            {
                Sessions.Remove(projectileIdentity);
                _lastState = "disabled";
                return;
            }

            if (!Sessions.TryGetValue(projectileIdentity, out CaptureSession session))
                return;

            HookshotMotionDiagnostic diagnostic = session.Samples.Count > 0
                ? session.Samples[session.Samples.Count - 1].Diagnostic
                : HookshotMotionDiagnostic.Empty;
            FinishSession(session, diagnostic, rightClickHeld, mouseX, mouseY, reason);
            Sessions.Remove(projectileIdentity);
            _lastState = "idle";
        }

        public static void Reset()
        {
            Sessions.Clear();
            _lastCompletedSessionId = 0;
            _lastCompletedSampleCount = 0;
            _lastState = "idle";
        }

        private static void FinishSession(
            CaptureSession session,
            HookshotMotionDiagnostic finalDiagnostic,
            bool rightClickHeld,
            int mouseX,
            int mouseY,
            string reason)
        {
            if (session.Samples.Count == 0)
                return;

            _lastCompletedSessionId = session.SessionId;
            _lastCompletedSampleCount = session.Samples.Count;

            HookshotCaptureRecord first = session.Samples[0];
            PerformanceTelemetryWriter.EnqueueHookshotRecord(new HookshotCaptureRecord(
                first.UtcTime,
                "start",
                session.SessionId,
                first.Diagnostic,
                first.RightClickHeld,
                first.MouseX,
                first.MouseY));

            for (int index = 0; index < session.Samples.Count; index++)
                PerformanceTelemetryWriter.EnqueueHookshotRecord(session.Samples[index]);

            PerformanceTelemetryWriter.EnqueueHookshotRecord(new HookshotCaptureRecord(
                DateTime.UtcNow,
                reason,
                session.SessionId,
                finalDiagnostic,
                rightClickHeld,
                mouseX,
                mouseY));
        }
    }
}
