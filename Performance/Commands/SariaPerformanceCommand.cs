using System;
using System.Globalization;
using Microsoft.Xna.Framework;
using SariaMod.Performance.UI;
using Terraria.ModLoader;

namespace SariaMod.Performance.Commands
{
    /// <summary>
    /// Keyboard-friendly controls for the same actions exposed by the in-game
    /// dashboard. The command is intentionally client-side because the
    /// profiler describes the local game process.
    /// </summary>
    public sealed class SariaPerformanceCommand : ModCommand
    {
        public override string Command => "sariaperf";
        public override CommandType Type => CommandType.Chat;
        public override string Usage => "/sariaperf [open|close|psychic|all|toggle|reset|capture [seconds]|record [on|off]|status]";
        public override string Description => "Controls the SariaMod performance dashboard and capture logger.";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (args.Length > 0 && (EqualsArgument(args[0], "psychic") || EqualsArgument(args[0], "all")))
            {
                PerformanceProfilerUiAdapter.SetPsychicFocus(EqualsArgument(args[0], "psychic"));
                PerformanceProfilerUIPanel.SetPanelOpen(true);
                Reply(caller, PerformanceProfilerUiAdapter.PsychicFocus ? "Psychic performance view opened." : "All performance subsystems shown.");
                return;
            }
            if (args.Length == 0 || EqualsArgument(args[0], "toggle"))
            {
                PerformanceProfilerUIPanel.TogglePanel();
                Reply(caller, "Performance dashboard " + (PerformanceProfilerUIPanel.IsPanelOpen ? "opened." : "closed."));
                return;
            }

            if (EqualsArgument(args[0], "open"))
            {
                PerformanceProfilerUIPanel.SetPanelOpen(true);
                Reply(caller, "Performance dashboard opened.");
                return;
            }

            if (EqualsArgument(args[0], "close"))
            {
                PerformanceProfilerUIPanel.SetPanelOpen(false);
                Reply(caller, "Performance dashboard closed.");
                return;
            }

            if (EqualsArgument(args[0], "reset"))
            {
                PerformanceProfilerUiAdapter.Reset();
                Reply(caller, "Performance samples reset.");
                return;
            }

            if (EqualsArgument(args[0], "capture"))
            {
                int seconds = 10;
                if (args.Length > 1 && (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) || seconds < 1 || seconds > PerformanceProfiler.MaximumCaptureSeconds))
                {
                    caller.Reply(
                        "Capture length must be from 1 to "
                            + PerformanceProfiler.MaximumCaptureSeconds.ToString(CultureInfo.InvariantCulture)
                            + " seconds.",
                        Color.OrangeRed);
                    return;
                }

                PerformanceProfilerUiAdapter.Capture(seconds);
                Reply(caller, "Capturing performance data for " + seconds.ToString(CultureInfo.InvariantCulture) + " seconds.");
                return;
            }

            if (EqualsArgument(args[0], "record"))
            {
                bool enabled;
                if (args.Length == 1)
                {
                    enabled = !PerformanceProfilerUiAdapter.IsRecording;
                }
                else if (EqualsArgument(args[1], "on"))
                {
                    enabled = true;
                }
                else if (EqualsArgument(args[1], "off"))
                {
                    enabled = false;
                }
                else
                {
                    caller.Reply("Use /sariaperf record on or /sariaperf record off.", Color.OrangeRed);
                    return;
                }

                PerformanceProfilerUiAdapter.SetRecording(enabled);
                Reply(caller, enabled ? "Continuous performance recording started." : "Continuous performance recording stopped.");
                return;
            }

            if (EqualsArgument(args[0], "status"))
            {
                PerformanceUiSnapshot snapshot = PerformanceProfilerUiAdapter.Snapshot;
                string status = "FPS " + snapshot.FramesPerSecond.ToString("0.0", CultureInfo.InvariantCulture)
                    + ", UPS " + snapshot.UpdatesPerSecond.ToString("0.0", CultureInfo.InvariantCulture)
                    + ", frame " + snapshot.FrameTiming.CurrentMilliseconds.ToString("0.00", CultureInfo.InvariantCulture) + " ms"
                    + ", update " + snapshot.UpdateTiming.CurrentMilliseconds.ToString("0.00", CultureInfo.InvariantCulture) + " ms"
                    + ", recording " + (PerformanceProfilerUiAdapter.IsRecording ? "on" : "off") + ".";
                Reply(caller, status);
                if (snapshot.RecordingError.Length > 0)
                    caller.Reply("Recording error: " + snapshot.RecordingError, Color.OrangeRed);
                if (PerformanceProfilerUiAdapter.RecordingPath.Length > 0)
                    caller.Reply("Log: " + PerformanceProfilerUiAdapter.RecordingPath, Color.LightGray);
                return;
            }

            caller.Reply("Usage: " + Usage, Color.OrangeRed);
        }

        private static bool EqualsArgument(string value, string expected)
        {
            return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
        }

        private static void Reply(CommandCaller caller, string text)
        {
            caller.Reply(text, Color.LightGreen);
        }
    }
}
