using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    // One projectile type's measured time in a frame or a second.
    internal readonly record struct PerformanceProjectileCost(int Type, int Count, double Milliseconds)
    {
        // Resolved when a spike record is written, not while the game runs.
        public string Content => Count > 0 ? PerformanceEntityDiagnostics.GetContentName(true, Type) : null;
    }

    // The projectile types that took the most update and draw time in one
    // frame, with the local Saria's form. Every spike frame keeps one.
    internal readonly record struct PerformanceProjectileFrame(string SariaForm,
        double UpdateMs, double DrawMs, int Updates, int Draws,
        PerformanceProjectileCost Update1, PerformanceProjectileCost Update2, PerformanceProjectileCost Update3,
        PerformanceProjectileCost Draw1, PerformanceProjectileCost Draw2, PerformanceProjectileCost Draw3);

    /// <summary>
    /// Update and draw time per projectile type. Every projectile update and
    /// draw is already timed (PerformanceFrameDiagnostics.ObserveEntity); this
    /// adds those times up per type for each frame (kept with spike frames) and
    /// for each second (performance-projectiles-*.csv, with Saria's form). A
    /// spike then names the projectile type behind it even when no single
    /// projectile was slow. Fixed arrays, grown only for new projectile types.
    /// </summary>
    internal static class PerformanceProjectileCosts
    {
        internal const int SecondLineTypes = 12;
        internal const string SecondLineHeader =
            "utc,saria_form,update_ms,draw_ms,top_types (Content:updates:draws:updateMs:drawMs, largest total first)";
        private static readonly double MillisecondsPerTick = 1000d / Stopwatch.Frequency;
        // The local player's Saria form (Saria.Transform), -1 without Saria.
        // Set once a second by PerformanceProfilerSystem.
        internal static int SariaForm = -1;
        private static Window frame = new Window(0), second = new Window(0);

        private sealed class Window
        {
            internal readonly long[] UpdateTicks, DrawTicks;
            internal readonly int[] Updates, Draws, Touched;
            internal readonly bool[] Seen;
            internal int TouchedCount;

            internal Window(int capacity)
            {
                UpdateTicks = new long[capacity]; DrawTicks = new long[capacity];
                Updates = new int[capacity]; Draws = new int[capacity];
                Touched = new int[capacity]; Seen = new bool[capacity];
            }

            internal int Capacity => Seen.Length;

            internal void Add(bool drawing, int type, long ticks)
            {
                if (!Seen[type]) { Seen[type] = true; Touched[TouchedCount++] = type; }
                if (drawing) { DrawTicks[type] += ticks; Draws[type]++; }
                else { UpdateTicks[type] += ticks; Updates[type]++; }
            }

            internal void Clear()
            {
                for (int i = 0; i < TouchedCount; i++)
                {
                    int type = Touched[i];
                    UpdateTicks[type] = DrawTicks[type] = 0L;
                    Updates[type] = Draws[type] = 0;
                    Seen[type] = false;
                }
                TouchedCount = 0;
            }

            internal Window CopyInto(int capacity)
            {
                var grown = new Window(capacity);
                for (int i = 0; i < TouchedCount; i++)
                {
                    int type = Touched[i];
                    grown.Seen[type] = true;
                    grown.Touched[grown.TouchedCount++] = type;
                    grown.UpdateTicks[type] = UpdateTicks[type]; grown.DrawTicks[type] = DrawTicks[type];
                    grown.Updates[type] = Updates[type]; grown.Draws[type] = Draws[type];
                }
                return grown;
            }

            internal long Total(int type) => UpdateTicks[type] + DrawTicks[type];
        }

        internal static string FormName(int form) => form switch
        {
            < 0 => "none",
            0 => "Psychic",
            1 => "Water",
            2 => "Fire",
            _ => "Form " + form.ToString(CultureInfo.InvariantCulture)
        };

        // Called for every timed projectile update and draw on the game thread.
        internal static void Observe(bool drawing, int type, long ticks)
        {
            if (type <= 0) return;
            if (type >= frame.Capacity)
            {
                int capacity = Math.Max(type + 1, ProjectileLoader.ProjectileCount);
                frame = frame.CopyInto(capacity);
                second = second.CopyInto(capacity);
            }
            frame.Add(drawing, type, ticks);
            second.Add(drawing, type, ticks);
        }

        // The frame's three costliest types for update and for draw, then a fresh frame.
        internal static PerformanceProjectileFrame TakeFrame()
        {
            Window window = frame;
            long updateTicks = 0L, drawTicks = 0L;
            int updates = 0, draws = 0;
            int u1 = -1, u2 = -1, u3 = -1, d1 = -1, d2 = -1, d3 = -1;
            for (int i = 0; i < window.TouchedCount; i++)
            {
                int type = window.Touched[i];
                updateTicks += window.UpdateTicks[type]; drawTicks += window.DrawTicks[type];
                updates += window.Updates[type]; draws += window.Draws[type];
                Rank(window.UpdateTicks, type, ref u1, ref u2, ref u3);
                Rank(window.DrawTicks, type, ref d1, ref d2, ref d3);
            }
            var result = new PerformanceProjectileFrame(FormName(SariaForm),
                Math.Round(updateTicks * MillisecondsPerTick, 3), Math.Round(drawTicks * MillisecondsPerTick, 3), updates, draws,
                Cost(window, u1, false), Cost(window, u2, false), Cost(window, u3, false),
                Cost(window, d1, true), Cost(window, d2, true), Cost(window, d3, true));
            window.Clear();
            return result;
        }

        // One line per telemetry second: Saria's form, the total projectile
        // update and draw time, and the costliest types by update plus draw.
        internal static string TakeSecondLine()
        {
            Window window = second;
            long updateTicks = 0L, drawTicks = 0L;
            for (int i = 0; i < window.TouchedCount; i++)
            {
                updateTicks += window.UpdateTicks[window.Touched[i]];
                drawTicks += window.DrawTicks[window.Touched[i]];
            }
            var line = new StringBuilder(640);
            line.Append(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)).Append(',')
                .Append(FormName(SariaForm)).Append(',')
                .Append(Ms(updateTicks)).Append(',').Append(Ms(drawTicks)).Append(',');
            for (int rank = 0; rank < SecondLineTypes; rank++)
            {
                int best = -1;
                for (int i = 0; i < window.TouchedCount; i++)
                {
                    int type = window.Touched[i];
                    if (window.Total(type) > 0L && (best < 0 || window.Total(type) > window.Total(best))) best = type;
                }
                if (best < 0) break;
                if (rank > 0) line.Append(';');
                line.Append(PerformanceEntityDiagnostics.GetContentName(true, best)).Append(':')
                    .Append(window.Updates[best].ToString(CultureInfo.InvariantCulture)).Append(':')
                    .Append(window.Draws[best].ToString(CultureInfo.InvariantCulture)).Append(':')
                    .Append(Ms(window.UpdateTicks[best])).Append(':').Append(Ms(window.DrawTicks[best]));
                // Ranked: leave it out of the next search.
                window.UpdateTicks[best] = -window.UpdateTicks[best] - 1L;
                window.DrawTicks[best] = -window.DrawTicks[best] - 1L;
            }
            window.Clear();
            return line.ToString();
        }

        internal static void Reset()
        {
            frame.Clear();
            second.Clear();
            SariaForm = -1;
        }

        // Without a recording the second totals are dropped instead of written.
        internal static void ClearSecond() => second.Clear();

        private static void Rank(long[] ticks, int type, ref int first, ref int secondBest, ref int third)
        {
            if (ticks[type] <= 0L) return;
            if (first < 0 || ticks[type] > ticks[first]) { third = secondBest; secondBest = first; first = type; }
            else if (secondBest < 0 || ticks[type] > ticks[secondBest]) { third = secondBest; secondBest = type; }
            else if (third < 0 || ticks[type] > ticks[third]) third = type;
        }

        private static PerformanceProjectileCost Cost(Window window, int type, bool drawing)
            => type < 0 ? default : new PerformanceProjectileCost(type, drawing ? window.Draws[type] : window.Updates[type],
                Math.Round((drawing ? window.DrawTicks[type] : window.UpdateTicks[type]) * MillisecondsPerTick, 3));

        private static string Ms(long ticks) => (ticks * MillisecondsPerTick).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
