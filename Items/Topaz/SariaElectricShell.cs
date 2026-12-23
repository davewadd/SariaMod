using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// Jagged pieces of lightning that run sideways around a middle instead of away from it.
    /// Several layers of them make up a sphere. Calculation only.
    /// </summary>
    internal static class SariaElectricShell
    {
        private const float PointDistance = 13f;
        // Large layers get no wilder than small ones, or their pieces would not look sideways any more.
        private const float Jag = 0.09f;
        private const float LargestJag = 5f;
        // Some pieces run around the sphere at a tilt. They make it look round instead of flat.
        private const int TiltedOneIn = 4;
        private const int SightGap = 2;

        /// <summary>One layer around zero, with gaps between its pieces.</summary>
        internal static List<Vector2[]> Layer(float radius, int pieces, UnifiedRandom random)
        {
            var layer = new List<Vector2[]>();
            float turn = random.NextFloat(MathHelper.TwoPi), share = MathHelper.TwoPi / pieces, jag = Math.Min(LargestJag, radius * Jag);
            for (int i = 0; i < pieces; i++)
            {
                float start = turn + share * (i + random.NextFloat(0.3f)), length = share * random.NextFloat(0.5f, 0.9f);
                bool isTilted = random.NextBool(TiltedOneIn);
                float flatness = isTilted ? random.NextFloat(0.25f, 0.65f) : 1f, tilt = isTilted ? random.NextFloat(MathHelper.TwoPi) : 0f;
                var points = new Vector2[Math.Max(3, (int)(radius * length / PointDistance) + 1)];
                for (int j = 0; j < points.Length; j++)
                {
                    float side = (j % 2 == 0 ? 1f : -1f) * random.NextFloat(0.2f, 1f) * jag;
                    Vector2 point = (start + length * j / (points.Length - 1)).ToRotationVector2() * (radius + side);
                    points[j] = new Vector2(point.X, point.Y * flatness).RotatedBy(tilt);
                }
                layer.Add(points);
            }
            return layer;
        }

        /// <summary>The parts of a piece in the world that can be seen from the middle. Tiles cut out the rest.</summary>
        internal static IEnumerable<Vector2[]> Visible(Vector2 middle, Vector2[] piece)
        {
            var part = new List<Vector2>();
            foreach (Vector2 offset in piece)
            {
                Vector2 point = middle + offset;
                bool isConnected = part.Count == 0 || SariaLightningPlanner.FarthestClear(part[^1], point, SightGap) == point;
                if (SariaLightningPlanner.HasSight(middle, point) && isConnected)
                {
                    part.Add(point);
                    continue;
                }
                if (part.Count > 1) yield return part.ToArray();
                part.Clear();
            }
            if (part.Count > 1) yield return part.ToArray();
        }
    }
}
