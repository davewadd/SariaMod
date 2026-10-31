using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    internal sealed class PsychicFieldGapGeometry
    {
        private const int Limit = PsychicFieldRules.MaximumLinkedFields, ArcLimit = Limit * 12;
        private const double Tau = Math.PI * 2;
        private double Radius = PsychicFieldSystem.FieldRadius;
        private struct Cut { internal double Angle, Y; internal int Key; }
        private struct Arc { internal int Field, FirstKey, LastKey; internal double Start, Sweep, FirstY, LastY; }
        private struct Hole { internal int First, Count; internal Vector2 Min, Max; }
        private readonly Vector2[] centers = new Vector2[Limit];
        private readonly Cut[,] cuts = new Cut[Limit, Limit * 2];
        private readonly int[] cutCounts = new int[Limit];
        private readonly Arc[] arcs = new Arc[ArcLimit];
        private readonly Hole[] holes = new Hole[ArcLimit];
        private readonly int[] route = new int[ArcLimit];
        private readonly bool[] visited = new bool[ArcLimit];
        private int count, arcCount;
        internal int HoleCount { get; private set; }
        internal uint Revision { get; private set; }
        internal double CircleRadius => Radius;
        internal Vector2 Minimum { get; private set; }
        internal Vector2 Maximum { get; private set; }

        internal void PrepareVisual(ReadOnlySpan<Vector2> positions, float radius)
        {
            if (!float.IsFinite(radius) || radius <= 0) { count = HoleCount = 0; return; }
            if (Radius != radius) { Radius = radius; count = -1; }
            Prepare(positions);
        }

        internal void Prepare(ReadOnlySpan<Vector2> positions)
        {
            if (positions.Length > Limit) { count = HoleCount = 0; return; }
            Span<Vector2> unique = stackalloc Vector2[Limit];
            int uniqueCount = 0;
            foreach (Vector2 position in positions)
            {
                bool duplicate = false;
                for (int i = 0; i < uniqueCount; i++) duplicate |= unique[i] == position;
                if (!duplicate) unique[uniqueCount++] = position;
            }
            PrepareUnique(unique.Slice(0, uniqueCount));
        }

        private void PrepareUnique(ReadOnlySpan<Vector2> positions)
        {
            bool changed = positions.Length != count;
            for (int i = 0; i < positions.Length; i++)
            {
                if (!float.IsFinite(positions[i].X) || !float.IsFinite(positions[i].Y))
                { count = HoleCount = 0; return; }
                changed |= positions[i] != centers[i];
            }
            if (!changed) return;
            count = positions.Length; positions.CopyTo(centers);
            Revision++;
            HoleCount = arcCount = 0;
            if (count < 3) return;
            for (int i = 0; i < count; i++)
            {
                int seam = Limit * Limit * 2 + i;
                cutCounts[i] = 2;
                cuts[i, 0] = new Cut { Angle = 0, Y = centers[i].Y, Key = seam };
                cuts[i, 1] = new Cut { Angle = Tau, Y = centers[i].Y, Key = seam };
            }
            for (int a = 0; a < count; a++)
            for (int b = a + 1; b < count; b++)
            {
                double dx = (double)centers[b].X - centers[a].X, dy = (double)centers[b].Y - centers[a].Y;
                double squared = dx * dx + dy * dy;
                if (squared <= 0 || squared > 4 * Radius * Radius) continue;
                double distance = Math.Sqrt(squared), height = Math.Sqrt(Radius * Radius - squared / 4);
                double middleX = centers[a].X + dx / 2, middleY = centers[a].Y + dy / 2;
                for (int side = 0; side < (height == 0 ? 1 : 2); side++)
                {
                    double sign = side == 0 ? -1 : 1;
                    double x = middleX - dy / distance * height * sign, y = middleY + dx / distance * height * sign;
                    int key = (a * Limit + b) * 2 + side;
                    AddCut(a, x, y, key); AddCut(b, x, y, key);
                }
            }
            for (int field = 0; field < count; field++) BuildArcs(field);
            TraceHoles();
        }

        private static double Angle(double angle) => angle - Math.Floor(angle / Tau) * Tau;
        private void AddCut(int field, double x, double y, int key)
        {
            double angle = Angle(Math.Atan2(y - centers[field].Y, x - centers[field].X));
            if (angle == 0)
            { cuts[field, 0].Key = key; cuts[field, 1].Key = key; return; }
            cuts[field, cutCounts[field]++] = new Cut { Angle = angle, Y = y, Key = key };
        }

        private void BuildArcs(int field)
        {
            for (int i = 0; i < field; i++) if (centers[i] == centers[field]) return;
            int n = cutCounts[field];
            for (int i = 1; i < n; i++)
            {
                Cut value = cuts[field, i]; int j = i - 1;
                while (j >= 0 && cuts[field, j].Angle > value.Angle) { cuts[field, j + 1] = cuts[field, j]; j--; }
                cuts[field, j + 1] = value;
            }
            for (int i = 0; i < n - 1; i++)
            {
                double start = cuts[field, i].Angle, sweep = cuts[field, i + 1].Angle - start;
                if (sweep <= 1e-12) continue;
                double middle = start + sweep / 2;
                double x = centers[field].X + Math.Cos(middle) * Radius, y = centers[field].Y + Math.Sin(middle) * Radius;
                bool covered = false;
                for (int other = 0; other < count; other++)
                {
                    if (other == field || centers[other] == centers[field]) continue;
                    double dx = x - centers[other].X, dy = y - centers[other].Y;
                    if (dx * dx + dy * dy < Radius * Radius) { covered = true; break; }
                }
                if (!covered && arcCount < ArcLimit)
                    arcs[arcCount++] = new Arc { Field = field, Start = start, Sweep = sweep,
                        FirstY = cuts[field, i].Y, LastY = cuts[field, i + 1].Y,
                        FirstKey = cuts[field, i].Key, LastKey = cuts[field, i + 1].Key };
            }
        }

        private void TraceHoles()
        {
            Array.Clear(visited, 0, visited.Length);
            int written = 0;
            for (int start = 0; start < arcCount; start++)
            {
                if (visited[start]) continue;
                int first = written, current = start;
                double area = 0;
                bool closed = false;
                Vector2 min = new(float.MaxValue), max = new(float.MinValue);
                for (int hop = 0; hop < ArcLimit; hop++)
                {
                    ref Arc arc = ref arcs[current];
                    visited[current] = true; route[written++] = current;
                    Vector2 center = centers[arc.Field] - centers[0];
                    double a = arc.Start, b = a + arc.Sweep;
                    area += Radius * (center.X * (Math.Sin(b) - Math.Sin(a)) - center.Y * (Math.Cos(b) - Math.Cos(a)))
                        + Radius * Radius * arc.Sweep;
                    Extend(arc, a, ref min, ref max); Extend(arc, b, ref min, ref max);
                    for (int quadrant = 0; quadrant <= 4; quadrant++)
                    {
                        double angle = quadrant * Math.PI / 2;
                        if (angle > a && angle < b) Extend(arc, angle, ref min, ref max);
                    }
                    int next = -1, otherNext = -1, alternatives = 0, otherAlternatives = 0;
                    for (int candidate = 0; candidate < arcCount; candidate++)
                        if ((!visited[candidate] || candidate == start) && arcs[candidate].FirstKey == arc.LastKey)
                        {
                            next = candidate; alternatives++;
                            if (arcs[candidate].Field != arc.Field) { otherNext = candidate; otherAlternatives++; }
                        }
                    if (alternatives > 1) next = otherAlternatives == 1 ? otherNext : -1;
                    if (next < 0) break;
                    if (next == start) { closed = true; break; }
                    current = next;
                }
                // Exact intersection identities connect loops. Proximity never closes an open gap.
                if (closed && area < -1e-6 && -area <= Math.PI * Radius * Radius)
                {
                    holes[HoleCount++] = new Hole { First = first, Count = written - first, Min = min, Max = max };
                    if (HoleCount == 1) { Minimum = min; Maximum = max; }
                    else { Minimum = Vector2.Min(Minimum, min); Maximum = Vector2.Max(Maximum, max); }
                }
                else written = first;
            }
        }

        private void Extend(Arc arc, double angle, ref Vector2 min, ref Vector2 max)
        {
            Vector2 point = centers[arc.Field] + new Vector2((float)(Radius * Math.Cos(angle)), (float)(Radius * Math.Sin(angle)));
            min = Vector2.Min(min, point); max = Vector2.Max(max, point);
        }

        internal bool Contains(Vector2 point)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return false;
            for (int h = 0; h < HoleCount; h++)
            {
                ref Hole hole = ref holes[h];
                if (point.X < hole.Min.X || point.Y < hole.Min.Y || point.X > hole.Max.X || point.Y > hole.Max.Y) continue;
                int winding = 0;
                for (int i = hole.First; i < hole.First + hole.Count; i++)
                {
                    ref Arc arc = ref arcs[route[i]];
                    double start = arc.Start, firstY = arc.FirstY, end = arc.Start + arc.Sweep;
                    for (int k = 1; k < 4; k += 2)
                    {
                        double extremum = k * Math.PI / 2;
                        if (extremum <= start || extremum >= end) continue;
                        double lastY = centers[arc.Field].Y + (k == 1 ? Radius : -Radius);
                        RayCrossing(arc.Field, start, extremum, firstY, lastY, point, ref winding);
                        start = extremum; firstY = lastY;
                    }
                    RayCrossing(arc.Field, start, end, firstY, arc.LastY, point, ref winding);
                }
                if (winding != 0) return true;
            }
            return false;
        }

        private void RayCrossing(int field, double start, double end, double firstY, double lastY, Vector2 point, ref int winding)
        {
            if (!((firstY <= point.Y && point.Y < lastY) || (lastY <= point.Y && point.Y < firstY))) return;
            double dy = (double)point.Y - centers[field].Y;
            double sign = Math.Cos((start + end) * .5) >= 0 ? 1 : -1;
            double x = centers[field].X + sign * Math.Sqrt(Math.Max(0, Radius * Radius - dy * dy));
            if (x > point.X) winding += lastY > firstY ? 1 : -1;
        }

        internal int HoleArcCount(int hole) => holes[hole].Count;
        internal void HoleBounds(int hole, out Vector2 min, out Vector2 max)
        { min = holes[hole].Min; max = holes[hole].Max; }
        internal void HoleArc(int hole, int index, out Vector2 center, out double start, out double sweep)
        {
            ref Arc arc = ref arcs[route[holes[hole].First + index]];
            center = centers[arc.Field]; start = arc.Start; sweep = arc.Sweep;
        }
    }
}
