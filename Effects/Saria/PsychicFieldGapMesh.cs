using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    internal sealed class PsychicFieldGapMesh
    {
        private const int MaximumQuads = 4096;
        private struct Quad { internal Vector2 A, B, C, D, Center; }
        private struct Edge { internal Vector2 Center; internal int Sign; internal double X; }
        internal readonly PsychicFieldGapGeometry Geometry = new();
        private readonly Quad[] quads = new Quad[MaximumQuads];
        private readonly double[] levels = new double[384];
        private readonly Edge[] edges = new Edge[144];
        private int quadCount;
        private uint revision = uint.MaxValue;
        private bool overflow;
        private float opacity;

        internal void Draw(float alpha)
        {
            if (Geometry.HoleCount == 0 || alpha <= .001f) return;
            opacity = alpha;
            if (revision != Geometry.Revision || overflow)
            {
                quadCount = 0; overflow = false;
                Build(); revision = Geometry.Revision;
            }
            Submit();
        }

        private void Build()
        {
            double radius = Geometry.CircleRadius;
            for (int hole = 0; hole < Geometry.HoleCount; hole++)
            {
                int count = 0, arcs = Geometry.HoleArcCount(hole);
                Geometry.HoleBounds(hole, out Vector2 min, out Vector2 max);
                Vector2 center = (min + max) * .5f;
                for (int arc = 0; arc < arcs; arc++)
                {
                    Geometry.HoleArc(hole, arc, out Vector2 circle, out double start, out double sweep);
                    levels[count++] = circle.Y + Math.Sin(start) * radius;
                    levels[count++] = circle.Y + Math.Sin(start + sweep) * radius;
                    for (int k = 1; k < 4; k += 2)
                    {
                        double angle = k * Math.PI / 2;
                        if (angle > start && angle < start + sweep) levels[count++] = circle.Y + Math.Sin(angle) * radius;
                    }
                }
                Array.Sort(levels, 0, count);
                for (int slab = 1; slab < count; slab++)
                {
                    double top = levels[slab - 1], bottom = levels[slab];
                    if (bottom - top < 1e-7) continue;
                    double middle = (top + bottom) * .5;
                    int intersections = 0;
                    for (int arc = 0; arc < arcs; arc++)
                    {
                        Geometry.HoleArc(hole, arc, out Vector2 circle, out double start, out double sweep);
                        double relative = (middle - circle.Y) / radius;
                        if (relative <= -1 || relative >= 1) continue;
                        double angle = Math.Asin(relative);
                        AddEdge(circle, angle, start, sweep, 1, middle, ref intersections);
                        AddEdge(circle, Math.PI - angle, start, sweep, -1, middle, ref intersections);
                    }
                    for (int i = 1; i < intersections; i++)
                    {
                        Edge edge = edges[i]; int j = i - 1;
                        while (j >= 0 && edges[j].X > edge.X) { edges[j + 1] = edges[j]; j--; }
                        edges[j + 1] = edge;
                    }
                    if ((intersections & 1) != 0) continue;
                    for (int i = 0; i < intersections; i += 2)
                        Subdivide(edges[i], edges[i + 1], top, bottom, center, 0);
                }
            }
        }

        private void AddEdge(Vector2 center, double angle, double start, double sweep, int sign, double y, ref int count)
        {
            const double tau = Math.PI * 2;
            angle -= Math.Floor(angle / tau) * tau;
            if (angle < start || angle >= start + sweep) return;
            Edge edge = new() { Center = center, Sign = sign };
            edge.X = X(edge, y); edges[count++] = edge;
        }

        private double X(Edge edge, double y)
        {
            double dy = y - edge.Center.Y, radius = Geometry.CircleRadius;
            return edge.Center.X + edge.Sign * Math.Sqrt(Math.Max(0, radius * radius - dy * dy));
        }

        private void Subdivide(Edge left, Edge right, double top, double bottom, Vector2 center, int depth)
        {
            double a = X(left, top), b = X(right, top), c = X(right, bottom), d = X(left, bottom);
            double middle = (top + bottom) * .5;
            double error = Math.Max(Math.Abs(X(left, middle) - (a + d) * .5), Math.Abs(X(right, middle) - (b + c) * .5));
            if (error > .04 && depth < 24)
            { Subdivide(left, right, top, middle, center, depth + 1); Subdivide(left, right, middle, bottom, center, depth + 1); return; }
            if (quadCount == quads.Length) { Submit(); quadCount = 0; overflow = true; }
            quads[quadCount++] = new Quad { A = new Vector2((float)a, (float)top), B = new Vector2((float)b, (float)top),
                C = new Vector2((float)c, (float)bottom), D = new Vector2((float)d, (float)bottom), Center = center };
        }

        private void Submit()
        {
            float time = Main.GlobalTimeWrappedHourly;
            for (int layer = 0; layer < 2; layer++)
            for (int i = 0; i < quadCount; i++)
            {
                ref Quad q = ref quads[i];
                PsychicSpriteBatch.GapQuad(layer == 0 ? PsychicSpriteBatch.Soft4 : PsychicSpriteBatch.Soft3,
                    q.A, q.B, q.C, q.D, q.Center, layer == 0 ? 31f : 26f,
                    time * (layer == 0 ? .018f : -.035f), layer == 0 ? new Color(24, 3, 43) : new Color(72, 8, 110),
                    opacity * (layer == 0 ? .48f : .17f));
            }
        }
    }
}
