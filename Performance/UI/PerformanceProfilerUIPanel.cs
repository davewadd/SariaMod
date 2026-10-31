using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.UI;
using SariaMod.Performance;

namespace SariaMod.Performance.UI
{
    /// <summary>
    /// Immediate-mode dashboard drawn with Terraria's built-in font and pixel
    /// texture, so it does not require any mod assets.
    /// </summary>
    internal sealed class PerformanceProfilerUIPanel : UIState
    {
        private const int ToggleWidth = 54;
        private const int ToggleHeight = 24;
        private const int OuterMargin = 12;
        private const int PreferredPanelWidth = 620;
        private const int PreferredPanelHeight = 640;
        private const int HeaderHeight = 27;
        private const int RowHeight = 18;
        private const int Padding = 10;
        private const int FooterHeight = 102;

        private static readonly Color PanelBackground = new Color(16, 21, 30, 242);
        private static readonly Color PanelBorder = new Color(72, 103, 133, 255);
        private static readonly Color HeaderBackground = new Color(28, 40, 55, 250);
        private static readonly Color ButtonBackground = new Color(39, 55, 72, 245);
        private static readonly Color ButtonHover = new Color(61, 82, 104, 250);
        private static readonly Color NormalColor = new Color(132, 226, 154);
        private static readonly Color SlowColor = new Color(255, 205, 102);
        private static readonly Color HitchColor = new Color(255, 119, 105);
        private static readonly Color HeadingColor = new Color(151, 207, 255);
        private static readonly Color TextColor = new Color(224, 232, 241);
        private static readonly Color ValueColor = new Color(173, 229, 182);
        private static readonly Color DimColor = new Color(145, 158, 176);
        private static readonly Color DividerColor = new Color(68, 88, 108, 200);

        private static bool _panelOpen;
        private static bool _hasPanelPosition;
        private static int _panelX;
        private static int _panelY;

        private bool _dragging;
        private Point _dragOffset;

        private PerformanceUiSnapshot _cachedSnapshot;
        private int _cachedPanelWidth = -1;
        private int _cachedPanelHeight = -1;
        private string _statusText = "Hitch: waiting for samples";
        private string _lastSpikeText = "Last spike: waiting for a capture";
        private string _nextCheckText = "";
        private string _frameCurrent = "0.00";
        private string _frameAverage = "0.00";
        private string _frameP95 = "0.00";
        private string _frameMaximum = "0.00";
        private string _updateCurrent = "0.00";
        private string _updateAverage = "0.00";
        private string _updateP95 = "0.00";
        private string _updateMaximum = "0.00";
        private string _rateText = "FPS 0.0     UPS 0.0";
        private string _overheadText = "Snapshot build 0.00 ms";
        private string _allocationText = "Allocated 0 B/s     Managed 0 B";
        private string _garbageCollectionText = "GC collections/s 0/1/2: 0 / 0 / 0";
        private string _recordButtonText = "Start recording";
        private string _recordingText = "Recording: off";
        private string _recordingPathText = "Path: (not recording)";
        private string _capturePathText = "Last capture: (none this session)";
        private string[] _counterLines = Array.Empty<string>();
        private string[] _hookshotDiagnosticLines = Array.Empty<string>();
        private string[] _hookshotMotionDiagnosticLines = Array.Empty<string>();
        private string[] _hookshotCaptureLines = Array.Empty<string>();
        private CachedTimingRow[] _timingRows = Array.Empty<CachedTimingRow>();
        private int _visibleTimingRows;
        private string _hiddenTimingRowsText = string.Empty;
        private bool _cachedPsychicFocus;
        private int _timingOffset, _counterOffset;

        internal static bool IsPanelOpen => _panelOpen;

        internal static void SetPanelOpen(bool open)
        {
            _panelOpen = open;
        }

        internal static void TogglePanel()
        {
            _panelOpen = !_panelOpen;
        }

        public override void Draw(SpriteBatch spriteBatch)
        {
            using (PerformanceProfilerUiAdapter.MeasureUi())
            {
                PerformanceUiSnapshot snapshot = PerformanceProfilerUiAdapter.Snapshot;
                Rectangle toggleRectangle = GetToggleRectangle();

                DrawToggleButton(spriteBatch, toggleRectangle, snapshot);
                if (!_panelOpen)
                    return;

                int panelWidth = Math.Max(380, Math.Min(PreferredPanelWidth, Main.screenWidth - OuterMargin * 2));
                int preferredHeight = PreferredPanelHeight + (PerformanceProfilerUiAdapter.PsychicFocus ? 180 : 0);
                int panelHeight = Math.Max(450, Math.Min(preferredHeight, Main.screenHeight - OuterMargin * 2));

                EnsurePanelPosition(panelWidth, panelHeight);
                Rectangle panelRectangle = new Rectangle(_panelX, _panelY, panelWidth, panelHeight);
                HandlePanelDrag(panelRectangle);
                panelRectangle.X = _panelX;
                panelRectangle.Y = _panelY;

                EnsureTextCache(snapshot, panelWidth, panelHeight);
                DrawDashboard(spriteBatch, panelRectangle, snapshot);
            }
        }

        private void DrawToggleButton(SpriteBatch spriteBatch, Rectangle rectangle, PerformanceUiSnapshot snapshot)
        {
            bool hovered = rectangle.Contains(Main.mouseX, Main.mouseY);
            if (hovered)
            {
                BlockGameInput();
                if (WasLeftClicked())
                {
                    TogglePanel();
                    ConsumeLeftClick();
                }
            }

            Color accent = GetHitchColor(snapshot.HitchLevel);
            DrawRectangle(spriteBatch, rectangle, hovered ? ButtonHover : ButtonBackground, accent);
            DrawCenteredText(spriteBatch, "PERF", rectangle, accent, 0.72f);
        }

        private void DrawDashboard(SpriteBatch spriteBatch, Rectangle panelRectangle, PerformanceUiSnapshot snapshot)
        {
            if (panelRectangle.Contains(Main.mouseX, Main.mouseY))
                BlockGameInput();

            DrawRectangle(spriteBatch, panelRectangle, PanelBackground, PanelBorder);

            Rectangle headerRectangle = new Rectangle(panelRectangle.X, panelRectangle.Y, panelRectangle.Width, HeaderHeight);
            DrawRectangle(spriteBatch, headerRectangle, HeaderBackground, PanelBorder);
            DrawText(spriteBatch, "SariaMod Performance", panelRectangle.X + Padding, panelRectangle.Y + 5, HeadingColor, 0.8f);
            DrawRightAlignedText(spriteBatch, "drag header", panelRectangle.Right - Padding, panelRectangle.Y + 7, DimColor, 0.64f);

            int currentY = panelRectangle.Y + HeaderHeight + 5;
            Color hitchColor = GetHitchColor(snapshot.HitchLevel);
            DrawText(spriteBatch, _statusText, panelRectangle.X + Padding, currentY, hitchColor, 0.7f);
            currentY += 21;
            DrawText(spriteBatch, _lastSpikeText, panelRectangle.X + Padding, currentY, TextColor, 0.62f);
            currentY += 20;
            DrawText(spriteBatch, _nextCheckText, panelRectangle.X + Padding, currentY, DimColor, 0.59f);
            currentY += 20;

            int controlX = panelRectangle.X + Padding;
            if (DrawControlButton(spriteBatch, new Rectangle(controlX, currentY, 72, 23), "Reset"))
                PerformanceProfilerUiAdapter.Reset();
            controlX += 78;
            if (DrawControlButton(spriteBatch, new Rectangle(controlX, currentY, 82, 23), "Capture 10s"))
                PerformanceProfilerUiAdapter.Capture();
            controlX += 88;
            if (DrawControlButton(spriteBatch, new Rectangle(controlX, currentY, 126, 23), _recordButtonText))
                PerformanceProfilerUiAdapter.ToggleRecording();
            controlX += 132;
            if (DrawControlButton(spriteBatch, new Rectangle(controlX, currentY, 72, 23),
                PerformanceProfilerUiAdapter.PsychicFocus ? "All" : "Psychic"))
                PerformanceProfilerUiAdapter.SetPsychicFocus(!PerformanceProfilerUiAdapter.PsychicFocus);
            currentY += 30;

            DrawDivider(spriteBatch, panelRectangle, currentY);
            currentY += 5;
            DrawSectionHeading(spriteBatch, panelRectangle, "Frame and update timing (milliseconds)", currentY);
            currentY += 20;

            int currentColumn = panelRectangle.Right - 292;
            int averageColumn = panelRectangle.Right - 218;
            int p95Column = panelRectangle.Right - 144;
            int maximumColumn = panelRectangle.Right - 76;
            DrawText(spriteBatch, "Current", currentColumn, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "Average", averageColumn, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "P95", p95Column, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "Max", maximumColumn, currentY, DimColor, 0.62f);
            currentY += 17;

            DrawTimingRow(spriteBatch, panelRectangle, "Frame", currentY, currentColumn, averageColumn, p95Column, maximumColumn,
                _frameCurrent, _frameAverage, _frameP95, _frameMaximum);
            currentY += RowHeight;
            DrawTimingRow(spriteBatch, panelRectangle, "Update", currentY, currentColumn, averageColumn, p95Column, maximumColumn,
                _updateCurrent, _updateAverage, _updateP95, _updateMaximum);
            currentY += 20;
            DrawText(spriteBatch, _rateText, panelRectangle.X + Padding, currentY, ValueColor, 0.69f);
            DrawRightAlignedText(spriteBatch, _overheadText, panelRectangle.Right - Padding, currentY, DimColor, 0.61f);
            currentY += 22;

            DrawSectionHeading(spriteBatch, panelRectangle, "Managed runtime", currentY);
            currentY += 20;
            DrawText(spriteBatch, _allocationText, panelRectangle.X + Padding, currentY, TextColor, 0.66f);
            DrawRightAlignedText(spriteBatch, _garbageCollectionText, panelRectangle.Right - Padding, currentY, TextColor, 0.66f);
            currentY += 22;

            DrawSectionHeading(spriteBatch, panelRectangle, "Entity and profiler state counts", currentY);
            if (PerformanceProfilerUiAdapter.PsychicFocus
                && DrawControlButton(spriteBatch, new Rectangle(panelRectangle.Right - 100, currentY - 3, 90, 20), "Next counts"))
            {
                _counterOffset += 6;
                if (_counterOffset >= snapshot.Counters.Count) _counterOffset = 0;
                _cachedSnapshot = null;
            }
            currentY += 20;
            if (_counterLines.Length == 0)
            {
                DrawText(spriteBatch, "(no counters reported yet)", panelRectangle.X + Padding, currentY, DimColor, 0.64f);
                currentY += RowHeight;
            }
            else
            {
                for (int index = 0; index < _counterLines.Length; index++)
                {
                    DrawText(spriteBatch, _counterLines[index], panelRectangle.X + Padding, currentY, TextColor, 0.64f);
                    currentY += RowHeight;
                }
            }

            if (!PerformanceProfilerUiAdapter.PsychicFocus)
            {
                DrawSectionHeading(spriteBatch, panelRectangle, "Hookshot collision diagnostics", currentY);
                currentY += 20;
                for (int index = 0; index < _hookshotDiagnosticLines.Length; index++)
                {
                    DrawText(spriteBatch, _hookshotDiagnosticLines[index], panelRectangle.X + Padding, currentY, TextColor, 0.62f);
                    currentY += RowHeight;
                }

                DrawText(spriteBatch, "Temporary motion check", panelRectangle.X + Padding, currentY, HeadingColor, 0.64f);
                currentY += RowHeight;
                for (int index = 0; index < _hookshotMotionDiagnosticLines.Length; index++)
                {
                    DrawText(spriteBatch, _hookshotMotionDiagnosticLines[index], panelRectangle.X + Padding, currentY, TextColor, 0.62f);
                    currentY += RowHeight;
                }

                DrawText(spriteBatch, "Automatic right-click capture", panelRectangle.X + Padding, currentY, HeadingColor, 0.64f);
                currentY += RowHeight;
                for (int index = 0; index < _hookshotCaptureLines.Length; index++)
                {
                    DrawText(spriteBatch, _hookshotCaptureLines[index], panelRectangle.X + Padding, currentY, TextColor, 0.62f);
                    currentY += RowHeight;
                }
                currentY += 22;
            }

            DrawSectionHeading(spriteBatch, panelRectangle,
                PerformanceProfilerUiAdapter.PsychicFocus ? "Psychic subsystem timing" : "Named subsystem timing", currentY);
            if (PerformanceProfilerUiAdapter.PsychicFocus
                && DrawControlButton(spriteBatch, new Rectangle(panelRectangle.Right - 100, currentY - 3, 90, 20), "Next rows"))
            {
                _timingOffset += Math.Max(1, _visibleTimingRows);
                if (_timingOffset >= snapshot.SubsystemTimings.Count) _timingOffset = 0;
                _cachedSnapshot = null;
            }
            currentY += 20;
            DrawText(spriteBatch, "Subsystem", panelRectangle.X + Padding, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "Current", currentColumn, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "Average", averageColumn, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "P95", p95Column, currentY, DimColor, 0.62f);
            DrawText(spriteBatch, "Max", maximumColumn, currentY, DimColor, 0.62f);
            currentY += 17;

            if (_timingRows.Length == 0)
            {
                DrawText(spriteBatch, "(no named timing samples yet)", panelRectangle.X + Padding, currentY, DimColor, 0.64f);
                currentY += RowHeight;
            }
            else
            {
                for (int index = 0; index < _visibleTimingRows; index++)
                {
                    CachedTimingRow row = _timingRows[index];
                    DrawTimingRow(spriteBatch, panelRectangle, row.Name, currentY, currentColumn, averageColumn, p95Column, maximumColumn,
                        row.Current, row.Average, row.P95, row.Maximum);
                    currentY += RowHeight;
                }

                if (_hiddenTimingRowsText.Length > 0)
                {
                    DrawText(spriteBatch, _hiddenTimingRowsText, panelRectangle.X + Padding, currentY, DimColor, 0.62f);
                    currentY += RowHeight;
                }
            }

            int footerY = panelRectangle.Bottom - FooterHeight;
            if (currentY < footerY)
                currentY = footerY;
            DrawDivider(spriteBatch, panelRectangle, currentY);
            currentY += 6;
            DrawText(spriteBatch, "Unattributed", panelRectangle.X + Padding, currentY, HeadingColor, 0.66f);
            currentY += 17;
            DrawText(spriteBatch, "Full update time outside the broad entity, dust, gore, item, and world phases.", panelRectangle.X + Padding, currentY, DimColor, 0.61f);
            currentY += 15;
            DrawText(spriteBatch, "Spike records separate drawing, presentation, update pacing and unexplained gaps.", panelRectangle.X + Padding, currentY, DimColor, 0.61f);
            currentY += 19;
            Color recordingColor = snapshot.RecordingError.Length > 0
                ? HitchColor
                : snapshot.IsRecording ? NormalColor : DimColor;
            DrawText(spriteBatch, _recordingText, panelRectangle.X + Padding, currentY, recordingColor, 0.62f);
            currentY += 15;
            DrawText(spriteBatch, _recordingPathText, panelRectangle.X + Padding, currentY, DimColor, 0.59f);
            currentY += 14;
            DrawText(spriteBatch, _capturePathText, panelRectangle.X + Padding, currentY, DimColor, 0.59f);
        }

        private void HandlePanelDrag(Rectangle panelRectangle)
        {
            Rectangle headerRectangle = new Rectangle(panelRectangle.X, panelRectangle.Y, panelRectangle.Width, HeaderHeight);
            if (!_dragging && headerRectangle.Contains(Main.mouseX, Main.mouseY) && WasLeftClicked())
            {
                _dragging = true;
                _dragOffset = new Point(Main.mouseX - panelRectangle.X, Main.mouseY - panelRectangle.Y);
                ConsumeLeftClick();
            }

            if (!Main.mouseLeft)
            {
                _dragging = false;
                return;
            }

            if (!_dragging)
                return;

            _panelX = Main.mouseX - _dragOffset.X;
            _panelY = Main.mouseY - _dragOffset.Y;
            ClampPanelPosition(panelRectangle.Width, panelRectangle.Height);
            BlockGameInput();
        }

        private void EnsurePanelPosition(int panelWidth, int panelHeight)
        {
            if (!_hasPanelPosition)
            {
                _panelX = Main.screenWidth - panelWidth - OuterMargin;
                _panelY = 48;
                _hasPanelPosition = true;
            }

            ClampPanelPosition(panelWidth, panelHeight);
        }

        private static void ClampPanelPosition(int panelWidth, int panelHeight)
        {
            int maximumX = Math.Max(0, Main.screenWidth - panelWidth);
            int maximumY = Math.Max(0, Main.screenHeight - panelHeight);
            _panelX = Math.Max(0, Math.Min(_panelX, maximumX));
            _panelY = Math.Max(0, Math.Min(_panelY, maximumY));
        }

        private void EnsureTextCache(PerformanceUiSnapshot snapshot, int panelWidth, int panelHeight)
        {
            bool psychic = PerformanceProfilerUiAdapter.PsychicFocus;
            if (ReferenceEquals(snapshot, _cachedSnapshot) && panelWidth == _cachedPanelWidth
                && panelHeight == _cachedPanelHeight && psychic == _cachedPsychicFocus)
                return;

            if (psychic != _cachedPsychicFocus) _timingOffset = _counterOffset = 0;
            _cachedPsychicFocus = psychic;

            _cachedSnapshot = snapshot;
            _cachedPanelWidth = panelWidth;
            _cachedPanelHeight = panelHeight;

            _statusText = "Hitch: " + snapshot.HitchStatus;
            CacheTiming(snapshot.FrameTiming, out _frameCurrent, out _frameAverage, out _frameP95, out _frameMaximum);
            CacheTiming(snapshot.UpdateTiming, out _updateCurrent, out _updateAverage, out _updateP95, out _updateMaximum);
            _rateText = "FPS " + FormatRate(snapshot.FramesPerSecond) + "     UPS " + FormatRate(snapshot.UpdatesPerSecond);
            _overheadText = "Snapshot build " + FormatMilliseconds(snapshot.ProfilerOverheadMilliseconds) + " ms";
            _allocationText = "Allocated " + FormatBytes(snapshot.AllocatedBytesPerSecond) + "/s     Managed " + FormatBytes(snapshot.ManagedMemoryBytes);
            _garbageCollectionText = "GC collections/s 0/1/2: "
                + snapshot.GenerationZeroCollections.ToString(CultureInfo.InvariantCulture) + " / "
                + snapshot.GenerationOneCollections.ToString(CultureInfo.InvariantCulture) + " / "
                + snapshot.GenerationTwoCollections.ToString(CultureInfo.InvariantCulture);
            _recordButtonText = snapshot.IsRecording ? "Stop recording" : "Start recording";

            int textWidth = panelWidth - Padding * 2;
            _lastSpikeText = Ellipsize("Last spike: " + (PerformanceProfiler.LastSpikeSummary.Length == 0
                ? "waiting for a capture" : PerformanceProfiler.LastSpikeSummary), textWidth, 0.62f);
            _nextCheckText = Ellipsize(PerformanceProfiler.LastSpikeNextCheck.Length == 0
                ? "Automatic spike details appear here after a capture finishes."
                : "Next: " + PerformanceProfiler.LastSpikeNextCheck, textWidth, 0.59f);
            _recordingText = snapshot.RecordingError.Length > 0
                ? Ellipsize("Recording error: " + snapshot.RecordingError, textWidth, 0.62f)
                : snapshot.IsRecording ? "Recording: on" : "Recording: off";
            _recordingPathText = Ellipsize("Path: " + (snapshot.RecordingPath.Length == 0 ? "(not recording)" : snapshot.RecordingPath), textWidth, 0.59f);
            _capturePathText = Ellipsize("Last capture: " + (snapshot.LastCapturePath.Length == 0 ? "(none this session)" : snapshot.LastCapturePath), textWidth, 0.59f);
            if (psychic)
            {
                if (_counterOffset >= snapshot.Counters.Count) _counterOffset = 0;
                var page = new List<PerformanceUiCounter>(6);
                for (int i = _counterOffset; i < Math.Min(snapshot.Counters.Count, _counterOffset + 6); i++)
                    page.Add(snapshot.Counters[i]);
                _counterLines = BuildCounterLines(page, textWidth, 4);
            }
            else _counterLines = BuildCounterLines(snapshot.Counters, textWidth, 5);
            _hookshotDiagnosticLines = BuildHookshotDiagnosticLines(snapshot.HookshotCollision, textWidth);
            _hookshotMotionDiagnosticLines = BuildHookshotMotionDiagnosticLines(snapshot.HookshotMotion, textWidth);
            _hookshotCaptureLines = BuildHookshotCaptureLines(snapshot.HookshotCapture, textWidth);

            int fixedHeightBeforeRows = 27 + 5 + 21 + 40 + 30 + 5 + 20 + 17 + RowHeight * 2 + 20 + 22 + 20 + 22 + 20
                + Math.Max(1, _counterLines.Length) * RowHeight
                + (psychic ? 0 : 20 + RowHeight * 3 + RowHeight * 5 + RowHeight * 3 + 22)
                + 20 + 17;
            int rowsAvailable = Math.Max(1, (panelHeight - fixedHeightBeforeRows - FooterHeight - Padding) / RowHeight);
            if (psychic) rowsAvailable = Math.Max(1, rowsAvailable - 1);
            int totalTimingRows = snapshot.SubsystemTimings.Count;
            if (_timingOffset >= totalTimingRows) _timingOffset = 0;
            int remainingRows = totalTimingRows - (psychic ? _timingOffset : 0);
            if (remainingRows > rowsAvailable && rowsAvailable > 1)
            {
                _visibleTimingRows = rowsAvailable - 1;
                _hiddenTimingRowsText = "+" + (totalTimingRows - _visibleTimingRows).ToString(CultureInfo.InvariantCulture) + " lower-cost subsystems";
            }
            else
            {
                _visibleTimingRows = Math.Min(remainingRows, rowsAvailable);
                _hiddenTimingRowsText = string.Empty;
            }
            if (psychic && totalTimingRows > 0)
                _hiddenTimingRowsText = "Rows " + (_timingOffset + 1) + "-" + (_timingOffset + _visibleTimingRows)
                    + " of " + totalTimingRows + ". Timings overlap; do not add them together.";

            _timingRows = new CachedTimingRow[_visibleTimingRows];
            for (int index = 0; index < _timingRows.Length; index++)
            {
                PerformanceUiTimingRow source = snapshot.SubsystemTimings[index + (psychic ? _timingOffset : 0)];
                _timingRows[index] = new CachedTimingRow(
                    Ellipsize(source.Name, Math.Max(100, panelWidth - 330), 0.66f),
                    FormatMilliseconds(source.Timing.CurrentMilliseconds),
                    FormatMilliseconds(source.Timing.AverageMilliseconds),
                    FormatMilliseconds(source.Timing.P95Milliseconds),
                    FormatMilliseconds(source.Timing.MaximumMilliseconds));
            }
        }

        private static string[] BuildCounterLines(IReadOnlyList<PerformanceUiCounter> counters, int maximumWidth, int maximumLines)
        {
            if (counters.Count == 0)
                return Array.Empty<string>();

            List<string> lines = new List<string>(maximumLines);
            StringBuilder current = new StringBuilder();
            for (int index = 0; index < counters.Count; index++)
            {
                string part = counters[index].Name + " " + counters[index].Value.ToString("N0", CultureInfo.InvariantCulture);
                string candidate = current.Length == 0 ? part : current + "     " + part;
                if (current.Length > 0 && MeasureWidth(candidate, 0.64f) > maximumWidth)
                {
                    lines.Add(current.ToString());
                    if (lines.Count == maximumLines)
                        break;
                    current.Clear();
                    current.Append(part);
                }
                else
                {
                    if (current.Length > 0)
                        current.Append("     ");
                    current.Append(part);
                }
            }

            if (current.Length > 0 && lines.Count < maximumLines)
                lines.Add(current.ToString());

            return lines.ToArray();
        }

        private static string[] BuildHookshotDiagnosticLines(
            HookshotCollisionDiagnostic diagnostic,
            int maximumWidth)
        {
            if (!diagnostic.HasSample)
            {
                return new[]
                {
                    "No hookshot tile collision has been recorded this session."
                };
            }

            string path = diagnostic.Path switch
            {
                HookshotCollisionPath.PlatformSweep => "PlatformSweep",
                HookshotCollisionPath.TileCollision => "TileCollision",
                HookshotCollisionPath.TrailRecovery => "TrailRecovery",
                _ => "None"
            };

            string result;
            if (diagnostic.TrailRecoverySucceeded)
            {
                result = "trail recovered "
                    + diagnostic.TrailRecoveryDistance.ToString("0.0", CultureInfo.InvariantCulture)
                    + "px/"
                    + diagnostic.TrailRecoverySamples.ToString(CultureInfo.InvariantCulture)
                    + " samples";
            }
            else if (diagnostic.UsedCollisionContactFallback
                && diagnostic.TrailRecoveryAttempted)
            {
                result = "trail exhausted, contact fallback";
            }
            else
            {
                result = diagnostic.UsedCollisionContactFallback
                    ? "contact fallback"
                    : diagnostic.FoundTileSnap
                        ? "pixel snap"
                        : "no snap";
            }

            return new[]
            {
                Ellipsize(
                    "Path " + path
                    + "   tick " + diagnostic.UpdateTick.ToString(CultureInfo.InvariantCulture)
                    + "   projectile " + diagnostic.ProjectileIdentity.ToString(CultureInfo.InvariantCulture),
                    maximumWidth,
                    0.62f),
                Ellipsize(
                    "Contact " + FormatVector(diagnostic.ContactCenter)
                    + "   Snap " + FormatVector(diagnostic.SnapCenter)
                    + "   delta " + diagnostic.ContactToSnapDistance.ToString("0.0", CultureInfo.InvariantCulture),
                    maximumWidth,
                    0.62f),
                Ellipsize(
                    "Result " + result
                    + "   attached " + diagnostic.IsAttached
                    + "   retracting " + diagnostic.IsRetracting
                    + "   velocity " + FormatVector(diagnostic.OldVelocity),
                    maximumWidth,
                    0.62f)
            };
        }

        private static string[] BuildHookshotMotionDiagnosticLines(
            HookshotMotionDiagnostic diagnostic,
            int maximumWidth)
        {
            if (!diagnostic.HasSample)
            {
                return new[]
                {
                    "No right-click motion sample has been recorded this session."
                };
            }

            string state;
            if (!diagnostic.HasPreviousSample)
            {
                state = "baseline sample";
            }
            else if (diagnostic.VisualOnlyStall)
            {
                state = "VISUAL-ONLY STALL: projectile moved, render did not";
            }
            else if (diagnostic.ActualStall)
            {
                state = "ACTUAL PROJECTILE STALL: projectile did not move";
            }
            else if (diagnostic.ActualMoved && diagnostic.VisualMoved)
            {
                state = "both projectile and render moved";
            }
            else
            {
                state = "both stationary or state transition";
            }

            string tileCollision = diagnostic.TileCollisionCount > 0
                ? "callbacks " + diagnostic.TileCollisionCount.ToString(CultureInfo.InvariantCulture)
                    + " last " + diagnostic.LastTileCollisionTick.ToString(CultureInfo.InvariantCulture)
                : "callbacks 0";

            return new[]
            {
                Ellipsize(
                    "Tick " + diagnostic.UpdateTick.ToString(CultureInfo.InvariantCulture)
                    + "   projectile " + diagnostic.ProjectileIdentity.ToString(CultureInfo.InvariantCulture)
                    + "   tileCollide " + diagnostic.TileCollideEnabled,
                    maximumWidth,
                    0.62f),
                Ellipsize(
                    "Actual step " + diagnostic.ActualStepDistance.ToString("0.0", CultureInfo.InvariantCulture)
                    + "px   visual step " + diagnostic.VisualStepDistance.ToString("0.0", CultureInfo.InvariantCulture)
                    + "px   velocity " + FormatVector(diagnostic.Velocity),
                    maximumWidth,
                    0.62f),
                Ellipsize(
                    "State " + state
                    + "   laserClamp " + diagnostic.VisualClampedToLaserEndpoint
                    + "   attached " + diagnostic.IsAttached
                    + "   retracting " + diagnostic.IsRetracting,
                    maximumWidth,
                    0.62f),
                Ellipsize(
                    "Tile collision " + tileCollision,
                    maximumWidth,
                    0.62f)
            };
        }

        private static string[] BuildHookshotCaptureLines(
            HookshotCaptureStatus status,
            int maximumWidth)
        {
            string state = status.Error.Length > 0
                ? status.State + ": " + status.Error
                : status.State;

            return new[]
            {
                Ellipsize(
                    "Capture " + (status.IsActive ? "active" : "idle")
                    + "   sessions " + status.ActiveSessionCount.ToString(CultureInfo.InvariantCulture)
                    + "   projectile " + status.ActiveProjectileIdentity.ToString(CultureInfo.InvariantCulture)
                    + "   samples " + status.ActiveSampleCount.ToString(CultureInfo.InvariantCulture)
                                       + "   last saved " + status.LastCompletedSampleCount.ToString(CultureInfo.InvariantCulture),
                    maximumWidth,
                    0.62f),
                Ellipsize(
                    "State " + state
                    + "   file " + (status.Path.Length == 0 ? "(not available)" : status.Path),
                    maximumWidth,
                    0.62f)
            };
        }

        private static string FormatVector(Vector2 value)
        {
            return "(" + value.X.ToString("0.0", CultureInfo.InvariantCulture)
                + ", " + value.Y.ToString("0.0", CultureInfo.InvariantCulture) + ")";
        }

        private static void CacheTiming(PerformanceUiTimingStats timing, out string current, out string average, out string p95, out string maximum)
        {
            current = FormatMilliseconds(timing.CurrentMilliseconds);
            average = FormatMilliseconds(timing.AverageMilliseconds);
            p95 = FormatMilliseconds(timing.P95Milliseconds);
            maximum = FormatMilliseconds(timing.MaximumMilliseconds);
        }

        private static string FormatMilliseconds(double milliseconds)
        {
            if (double.IsNaN(milliseconds))
                return "-";
            return milliseconds.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static string FormatRate(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string FormatBytes(long bytes)
        {
            double value = Math.Max(0L, bytes);
            if (value >= 1024d * 1024d * 1024d)
                return (value / (1024d * 1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            if (value >= 1024d * 1024d)
                return (value / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            if (value >= 1024d)
                return (value / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return value.ToString("0", CultureInfo.InvariantCulture) + " B";
        }

        private static string Ellipsize(string text, int maximumWidth, float scale)
        {
            if (MeasureWidth(text, scale) <= maximumWidth)
                return text;

            const string Ellipsis = "...";
            int prefixLength = Math.Min(12, text.Length);
            int suffixLength = Math.Max(0, text.Length - prefixLength);
            while (suffixLength > 0)
            {
                string candidate = text.Substring(0, prefixLength) + Ellipsis + text.Substring(text.Length - suffixLength);
                if (MeasureWidth(candidate, scale) <= maximumWidth)
                    return candidate;
                suffixLength--;
            }

            return Ellipsis;
        }

        private static float MeasureWidth(string text, float scale)
        {
            return FontAssets.MouseText.Value.MeasureString(text).X * scale;
        }

        private static Rectangle GetToggleRectangle()
        {
            int y = Math.Max(OuterMargin, (Main.screenHeight - ToggleHeight) / 2 - 42);
            return new Rectangle(Main.screenWidth - ToggleWidth - OuterMargin, y, ToggleWidth, ToggleHeight);
        }

        private static bool DrawControlButton(SpriteBatch spriteBatch, Rectangle rectangle, string label)
        {
            bool hovered = rectangle.Contains(Main.mouseX, Main.mouseY);
            if (hovered)
                BlockGameInput();

            DrawRectangle(spriteBatch, rectangle, hovered ? ButtonHover : ButtonBackground, PanelBorder);
            DrawCenteredText(spriteBatch, label, rectangle, TextColor, 0.62f);

            if (!hovered || !WasLeftClicked())
                return false;

            ConsumeLeftClick();
            return true;
        }

        private static void DrawTimingRow(
            SpriteBatch spriteBatch,
            Rectangle panelRectangle,
            string name,
            int y,
            int currentColumn,
            int averageColumn,
            int p95Column,
            int maximumColumn,
            string current,
            string average,
            string p95,
            string maximum)
        {
            DrawText(spriteBatch, name, panelRectangle.X + Padding, y, TextColor, 0.66f);
            DrawText(spriteBatch, current, currentColumn, y, ValueColor, 0.66f);
            DrawText(spriteBatch, average, averageColumn, y, ValueColor, 0.66f);
            DrawText(spriteBatch, p95, p95Column, y, ValueColor, 0.66f);
            DrawText(spriteBatch, maximum, maximumColumn, y, ValueColor, 0.66f);
        }

        private static void DrawSectionHeading(SpriteBatch spriteBatch, Rectangle panelRectangle, string text, int y)
        {
            DrawText(spriteBatch, text, panelRectangle.X + Padding, y, HeadingColor, 0.69f);
        }

        private static void DrawDivider(SpriteBatch spriteBatch, Rectangle panelRectangle, int y)
        {
            spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(panelRectangle.X + Padding, y, panelRectangle.Width - Padding * 2, 1), DividerColor);
        }

        private static void DrawRectangle(SpriteBatch spriteBatch, Rectangle rectangle, Color fill, Color border)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, rectangle, fill);
            spriteBatch.Draw(pixel, new Rectangle(rectangle.X, rectangle.Y, rectangle.Width, 1), border);
            spriteBatch.Draw(pixel, new Rectangle(rectangle.X, rectangle.Bottom - 1, rectangle.Width, 1), border);
            spriteBatch.Draw(pixel, new Rectangle(rectangle.X, rectangle.Y, 1, rectangle.Height), border);
            spriteBatch.Draw(pixel, new Rectangle(rectangle.Right - 1, rectangle.Y, 1, rectangle.Height), border);
        }

        private static void DrawText(SpriteBatch spriteBatch, string text, int x, int y, Color color, float scale)
        {
            DrawPlainText(spriteBatch, text, new Vector2(x, y), color, scale);
        }

        private static void DrawRightAlignedText(SpriteBatch spriteBatch, string text, int right, int y, Color color, float scale)
        {
            float width = MeasureWidth(text, scale);
            DrawPlainText(spriteBatch, text, new Vector2(right - width, y), color, scale);
        }

        private static void DrawCenteredText(SpriteBatch spriteBatch, string text, Rectangle rectangle, Color color, float scale)
        {
            Vector2 size = FontAssets.MouseText.Value.MeasureString(text) * scale;
            Vector2 position = new Vector2(
                rectangle.X + (rectangle.Width - size.X) * 0.5f,
                rectangle.Y + (rectangle.Height - size.Y) * 0.5f);
            DrawPlainText(spriteBatch, text, position, color, scale);
        }

        private static void DrawPlainText(SpriteBatch spriteBatch, string text, Vector2 position, Color color, float scale)
        {
            spriteBatch.DrawString(
                FontAssets.MouseText.Value,
                text,
                position,
                color,
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                0f);
        }

        private static Color GetHitchColor(PerformanceUiHitchLevel level)
        {
            if (level == PerformanceUiHitchLevel.Hitch)
                return HitchColor;
            if (level == PerformanceUiHitchLevel.Slow)
                return SlowColor;
            return NormalColor;
        }

        private static bool WasLeftClicked()
        {
            return Main.mouseLeft && Main.mouseLeftRelease;
        }

        private static void ConsumeLeftClick()
        {
            Main.mouseLeftRelease = false;
        }

        private static void BlockGameInput()
        {
            Main.LocalPlayer.mouseInterface = true;
        }

        private readonly struct CachedTimingRow
        {
            public CachedTimingRow(string name, string current, string average, string p95, string maximum)
            {
                Name = name;
                Current = current;
                Average = average;
                P95 = p95;
                Maximum = maximum;
            }

            public string Name { get; }
            public string Current { get; }
            public string Average { get; }
            public string P95 { get; }
            public string Maximum { get; }
        }
    }
}
