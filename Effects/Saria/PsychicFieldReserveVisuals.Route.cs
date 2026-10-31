using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldReserveVisuals
    {
        private sealed partial class Cluster
        {
            private const int MaximumArcs = PsychicFieldRules.MaximumLinkedFields * 6;
            private struct Arc
            {
                internal int Field;
                internal float Start, Sweep;
                internal Vector2 First, Last;
            }
            private struct Loop
            {
                internal int First, Count;
                internal float Length;
            }
            private readonly Vector2[] centers = new Vector2[PsychicFieldRules.MaximumLinkedFields];
            private readonly Arc[] arcs = new Arc[MaximumArcs];
            private readonly Loop[] loops = new Loop[MaximumArcs];
            private readonly int[] route = new int[MaximumArcs];
            private readonly float[] ends = new float[MaximumArcs];
            private readonly bool[] traced = new bool[MaximumArcs];
            private readonly float[] cuts = new float[12];
            private ulong routeKey, routeTick = ulong.MaxValue;
            private int arcCount, loopCount;
            internal uint RouteVersion { get; private set; }

            internal void PrepareRoute()
            {
                if (routeTick == Main.GameUpdateCount && routeKey == Key) return;
                routeTick = Main.GameUpdateCount;
                bool changed = routeKey != Key;
                for (int i = 0; i < Fields.Count; i++)
                {
                    Vector2 center = ((PsychicFieldProjectile)Fields[i].ModProjectile).DrawingCenter;
                    changed |= center != centers[i]; centers[i] = center;
                }
                if (!changed) return;
                routeKey = Key; arcCount = loopCount = 0;
                RouteVersion++;
                for (int i = 0; i < Fields.Count; i++) BuildArcs(i);
                TraceLoops();
            }

            private static float Angle(float angle)
                => angle - MathF.Floor(angle / MathHelper.TwoPi) * MathHelper.TwoPi;

            private void BuildArcs(int field)
            {
                int count = 2; cuts[0] = 0f; cuts[1] = MathHelper.TwoPi;
                for (int other = 0; other < Fields.Count; other++)
                {
                    if (other == field) continue;
                    Vector2 delta = centers[other] - centers[field];
                    float squared = delta.LengthSquared();
                    if (squared < .0001f)
                    {
                        if (other < field) return;
                        continue;
                    }
                    if (squared >= ReserveRadius * ReserveRadius * 4f) continue;
                    float direction = MathF.Atan2(delta.Y, delta.X);
                    float half = MathF.Acos(Math.Clamp(MathF.Sqrt(squared) / (ReserveRadius * 2f), -1f, 1f));
                    cuts[count++] = Angle(direction - half); cuts[count++] = Angle(direction + half);
                }
                for (int i = 1; i < count; i++)
                {
                    float value = cuts[i]; int j = i - 1;
                    while (j >= 0 && cuts[j] > value) { cuts[j + 1] = cuts[j]; j--; }
                    cuts[j + 1] = value;
                }
                for (int i = 0; i < count - 1; i++)
                {
                    float start = cuts[i], sweep = cuts[i + 1] - start;
                    if (sweep < .00001f) continue;
                    float middle = start + sweep * .5f;
                    Vector2 point = centers[field] + new Vector2(MathF.Cos(middle), MathF.Sin(middle)) * ReserveRadius;
                    bool covered = false;
                    for (int other = 0; other < Fields.Count; other++)
                        if (other != field && Vector2.DistanceSquared(centers[field], centers[other]) >= .0001f
                            && Vector2.DistanceSquared(point, centers[other]) < ReserveRadius * ReserveRadius - .1f)
                        { covered = true; break; }
                    if (covered || arcCount >= arcs.Length) continue;
                    arcs[arcCount++] = new Arc { Field = field, Start = start, Sweep = sweep,
                        First = centers[field] + new Vector2(MathF.Cos(start), MathF.Sin(start)) * ReserveRadius,
                        Last = centers[field] + new Vector2(MathF.Cos(start + sweep), MathF.Sin(start + sweep)) * ReserveRadius };
                }
            }

            private void TraceLoops()
            {
                Array.Clear(traced, 0, traced.Length);
                int written = 0;
                for (int start = 0; start < arcCount; start++)
                {
                    if (traced[start]) continue;
                    int first = written, current = start, count = 0;
                    double area = 0d; float length = 0f;
                    bool closed = false;
                    for (int hop = 0; hop < MaximumArcs; hop++)
                    {
                        ref Arc arc = ref arcs[current];
                        traced[current] = true;
                        route[written] = current; length += arc.Sweep * ReserveRadius; ends[written++] = length; count++;
                        Vector2 center = centers[arc.Field];
                        double a = arc.Start, b = arc.Start + arc.Sweep;
                        area += ReserveRadius * (center.X * (Math.Sin(b) - Math.Sin(a)) - center.Y * (Math.Cos(b) - Math.Cos(a)))
                            + ReserveRadius * ReserveRadius * arc.Sweep;
                        if (Vector2.DistanceSquared(arc.Last, arcs[start].First) < .25f) { closed = true; break; }
                        int next = -1; float nearest = .25f;
                        for (int candidate = 0; candidate < arcCount; candidate++)
                        {
                            if (traced[candidate]) continue;
                            float distance = Vector2.DistanceSquared(arc.Last, arcs[candidate].First);
                            if (distance < nearest) { nearest = distance; next = candidate; }
                        }
                        if (next < 0) break;
                        current = next;
                    }
                    // Outer boundaries wind positively; enclosed holes wind negatively.
                    // Separate positive loops also cover temporarily disconnected client replicas.
                    if (closed && area > 0d && length > 1f)
                        loops[loopCount++] = new Loop { First = first, Count = count, Length = length };
                    else written = first;
                }
            }

            internal float RouteLength(int loop) => (uint)loop < loopCount ? loops[loop].Length : 0f;

            internal void FindRoute(Vector2 point, out int selectedLoop, out float phase)
            {
                selectedLoop = 0; phase = 0f; float nearest = float.MaxValue;
                for (int l = 0; l < loopCount; l++)
                {
                    ref Loop loop = ref loops[l];
                    for (int i = loop.First; i < loop.First + loop.Count; i++)
                    {
                        ref Arc arc = ref arcs[route[i]];
                        float angle = Angle((point - centers[arc.Field]).ToRotation());
                        float along = Angle(angle - arc.Start);
                        if (along > arc.Sweep)
                            along = Vector2.DistanceSquared(point, arc.First) <= Vector2.DistanceSquared(point, arc.Last) ? 0f : arc.Sweep;
                        Vector2 position = centers[arc.Field] + (arc.Start + along).ToRotationVector2() * ReserveRadius;
                        float distance = Vector2.DistanceSquared(point, position);
                        if (distance >= nearest) continue;
                        nearest = distance; selectedLoop = l;
                        phase = ((i == loop.First ? 0f : ends[i - 1]) + along * ReserveRadius) / loop.Length;
                    }
                }
            }

            internal bool SampleRoute(int selectedLoop, float phase, out Vector2 point, out Vector2 normal, out ulong fieldId)
            {
                point = normal = Vector2.Zero; fieldId = 0;
                if ((uint)selectedLoop >= loopCount) return false;
                ref Loop loop = ref loops[selectedLoop];
                float distance = WrapPhase(phase) * loop.Length;
                int low = loop.First, high = loop.First + loop.Count - 1;
                while (low < high)
                {
                    int middle = (low + high) / 2;
                    if (distance < ends[middle]) high = middle; else low = middle + 1;
                }
                ref Arc arc = ref arcs[route[low]];
                float angle = arc.Start + (distance - (low == loop.First ? 0f : ends[low - 1])) / ReserveRadius;
                normal = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                point = centers[arc.Field] + normal * ReserveRadius;
                fieldId = ((PsychicFieldProjectile)Fields[arc.Field].ModProjectile).FieldId;
                return true;
            }
        }
    }
}
