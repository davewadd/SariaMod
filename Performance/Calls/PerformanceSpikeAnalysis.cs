using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace SariaMod.Performance
{
    internal sealed record PerformanceSpikeAssessment(
        string Summary, string MeasuredPhase, string Evidence, string NextCheck,
        DateTime FrameUtc, double FrameMs, double MeasuredPhaseMs, double PhaseShare,
        bool CompleteCoverage, string CoverageNote, IReadOnlyList<PerformanceContributor> FrameContributors,
        DateTime PeakUpdateUtc, double PeakUpdateMs, IReadOnlyList<PerformanceContributor> PeakUpdateContributors);

    internal readonly record struct PerformanceContributor(string Category, string Name, double Milliseconds);

    public static partial class PerformanceProfiler
    {
        private static string _lastSpikeSummary = string.Empty;
        public static string LastSpikeSummary => _lastSpikeSummary;
        private static string _lastSpikeNextCheck = string.Empty;
        public static string LastSpikeNextCheck => _lastSpikeNextCheck;
        private static readonly JsonSerializerOptions FrameJsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        private static readonly JsonSerializerOptions FrameContextJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault
        };

        private static PerformanceSpikeAssessment AssessHitch(ActiveHitchCapture capture)
        {
            PerformanceFrameSample sample = capture.MaximumFrameSample;
            PerformanceFrameContext frame = sample.Diagnostics;
            string phase = "Simulation update";
            double measured = sample.UpdateMilliseconds;
            bool? render = false;
            string next = "Inspect the named update work and slow entity recorded for this frame.";
            void Consider(double duration, string name, bool? drawing, string followup)
            {
                if (duration <= measured) return;
                measured = duration; phase = name; render = drawing; next = followup;
            }
            Consider(Math.Max(0, frame.EngineUpdateMs - sample.UpdateMilliseconds), "Update loop outside gameplay", null,
                "Inspect update-loop pacing, input, or menu/pause handling. This includes deliberate waits, not only CPU work.");
            Consider(frame.DrawMs, "Drawing", true,
                "Inspect the named draw sections and slow entity draw. Drawing timings also include any driver waits inside those calls.");
            Consider(frame.PresentationMs, "Frame presentation", true,
                "Inspect graphics presentation, vsync and driver waits. This measures the presentation call, not GPU execution time.");
            Consider(frame.OutsideMeasuredMs, "Outside measured frame work", null,
                "Inspect engine event handling, frame pacing or a process pause. A CPU trace is needed if the gap remains unexplained.");

            bool covered = frame.CompleteInterval && (frame.DrawHook && frame.PresentationHook || capture.Headless);
            string evidence = "Phase timings measure elapsed time. Nested named timings overlap and must not be added together.";
            if (!covered) evidence += " Frame coverage is incomplete; do not treat the largest phase as a confirmed cause.";
            if (!capture.Headless && (!frame.FocusedAtStart || !frame.FocusedAtEnd || frame.FocusChanged))
                evidence += " The window was unfocused or changed focus during this interval.";
            if (frame.Paused || frame.Menu) evidence += " The game was paused or in a menu at the frame boundary.";
            if (frame.MainThreadCpuMs is double cpu && sample.FrameMilliseconds >= 50)
            {
                evidence += " Main-thread CPU time was approximately " + Ms(cpu) + " ms (coarse OS accounting).";
                if (cpu < sample.FrameMilliseconds * 0.25)
                    evidence += " Low CPU use supports waiting or descheduling, but does not identify the waiter.";
            }
            if (frame.Gc0 + frame.Gc1 + frame.Gc2 > 0)
                evidence += " Garbage collection occurred in this interval; its pause duration was not measured, so GC is not established as the cause.";
            var contributors = Contributors(capture.MaximumFrameCategoryTicks, render);
            string summary = phase + ": " + Ms(measured) + " ms of " + Ms(sample.FrameMilliseconds) + " ms";
            if ((phase == "Drawing" || phase == "Simulation update") && contributors.Count > 0)
                summary += "; largest named work: " + contributors[0].Name + " (" + Ms(contributors[0].Milliseconds) + " ms)";
            PerformanceSlowWork entity = phase == "Drawing" ? frame.SlowestEntityDraw : frame.SlowestEntityUpdate;
            if ((phase == "Drawing" || phase == "Simulation update") && entity.Milliseconds >= 4)
                next = "Slowest entity: " + entity.Content + " (" + Ms(entity.Milliseconds) + " ms). " + next;
            // Many cheap projectiles of one type can cost more than any single one.
            PerformanceProjectileCost projectiles = phase == "Drawing" ? frame.Projectiles.Draw1 : frame.Projectiles.Update1;
            if ((phase == "Drawing" || phase == "Simulation update") && projectiles.Milliseconds >= 2)
                next = "Costliest projectile type (Saria form: " + frame.Projectiles.SariaForm + "): " + projectiles.Content + ", "
                    + projectiles.Count.ToString(CultureInfo.InvariantCulture) + " " + (phase == "Drawing" ? "draws" : "updates")
                    + " for " + Ms(projectiles.Milliseconds) + " ms. " + next;
            return new PerformanceSpikeAssessment(summary, phase, evidence, next, sample.UtcTime,
                sample.FrameMilliseconds, measured, sample.FrameMilliseconds > 0 ? measured / sample.FrameMilliseconds : 0,
                covered, capture.CoverageNote, contributors, capture.MaximumUpdateUtc,
                capture.MaximumUpdateMilliseconds, Contributors(capture.MaximumUpdateCategoryTicks, false));
        }

        private static List<PerformanceContributor> Contributors(long[] ticks, bool? render)
        {
            var result = new List<PerformanceContributor>(4);
            if (!render.HasValue) return result;
            for (int index = 0; index < CategoryCount; index++)
            {
                var category = (PerformanceCategory)index;
                if (ticks[index] <= 0 || category == PerformanceCategory.FullUpdate
                    || category == PerformanceCategory.FullDraw || category == PerformanceCategory.FramePresentation
                    || (CategoryDomains[index] == CategoryDomain.Render) != render.Value) continue;
                var entry = new PerformanceContributor(category.ToString(), CategoryNames[index], ticks[index] * TimestampToMilliseconds);
                int position = 0;
                while (position < result.Count && result[position].Milliseconds >= entry.Milliseconds) position++;
                if (position >= 3) continue;
                result.Insert(position, entry);
                if (result.Count > 3) result.RemoveAt(3);
            }
            return result;
        }

        private static string Ms(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
