using System;
using Terraria;

namespace SariaMod.SubWorlds
{
    public sealed partial class TrainingDimensionSession
    {
        internal static bool CanFlagIssue => TrainingDimensionTravel.InTraining && !Busy
            && activeSaria?.Projectile.active == true && Started;
        internal static string LastIssueFlag { get; private set; }
        internal static string IssueFlagNotice { get; private set; }
        private static uint issueNoticeUntil;
        internal static string IssueFlagLabel => (uint)Main.GameUpdateCount < issueNoticeUntil
            ? IssueFlagNotice?.StartsWith("Issue saved") == true ? "Flag saved"
                : IssueFlagNotice?.StartsWith("Issue recording could") == true ? "Flag failed" : "Saving flag..."
            : "Flag issue";

        internal static async void FlagIssue()
        {
            if (!CanFlagIssue) return;
            int section = SectionIndex + 1;
            try
            {
                var saved = Performance.TrainingDimensionRecorder.FlagIssue(Owner, activeSaria);
                Status = "Keeping this section's recording...";
                IssueFlagNotice = Status;
                issueNoticeUntil = (uint)Main.GameUpdateCount + 300;
                string path = await saved.ConfigureAwait(false);
                Main.QueueMainThreadAction(() =>
                {
                    LastIssueFlag = path;
                    Status = "Issue saved for section " + section + ". Its recording is in Performance/Temporary/Logs/TrainingDimension, under IssueFlags.";
                    IssueFlagNotice = Status;
                    issueNoticeUntil = (uint)Main.GameUpdateCount + 300;
                });
            }
            catch (Exception error)
            {
                Performance.TrainingDimensionDiagnostics.RecordFailure(error);
                Main.QueueMainThreadAction(() =>
                {
                    Status = IssueFlagNotice = "Issue recording could not be saved: " + error.Message;
                    issueNoticeUntil = (uint)Main.GameUpdateCount + 300;
                });
            }
        }
    }
}

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal object TrainingIssueSample() => new
        {
            state = TrainingMovementSample(), navigation = SariaNavRef, target = _followMarkedPosition,
            route = _followPath.ToArray(), node = _followPathIndex,
            follow = Follow, relaxed = RelaxedFollowEnabled, dots = _followTrailDots.ToArray(),
            marker = _followMarkedNumber, teleportTicks = _pathTeleportTimer, teleportTarget = _pathTeleportTarget
        };
    }
}
