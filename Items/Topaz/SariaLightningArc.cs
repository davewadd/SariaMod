using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// One finished piece of Saria's lightning: the main bolt or a branch. It holds the
    /// jagged shape and when it runs. Ages are counted in ticks from the start of the strike.
    /// </summary>
    internal sealed class SariaLightningArc
    {
        private const float BurstTicks = 10f;
        private const float RouteEndGap = 8f;
        private const int TileGap = 6;

        internal readonly Vector2[] Points;
        internal readonly float Length;
        internal readonly float Thickness;
        private readonly float startAge;
        private readonly int runTicks;
        private readonly int lifetimeTicks;

        /// <summary>Whether it comes out of nothing: invisible where it starts and bright where it ends.</summary>
        internal bool FadesIn { get; init; }

        internal SariaLightningArc(Vector2[] points, float thickness, float startAge, int runTicks, int lifetimeTicks)
        {
            Points = points;
            Length = LengthOf(points);
            Thickness = thickness;
            this.startAge = startAge;
            this.runTicks = runTicks;
            this.lifetimeTicks = lifetimeTicks;
        }

        /// <summary>The same arc in another place or shape.</summary>
        internal SariaLightningArc Reshape(Converter<Vector2, Vector2> change)
            => new SariaLightningArc(Array.ConvertAll(Points, change), Thickness, startAge, runTicks, lifetimeTicks) { FadesIn = FadesIn };

        internal bool IsOver(float age) => age >= startAge + lifetimeTicks;
        internal bool Arrived(float age) => age >= startAge + runTicks;
        internal bool Damages(float age) => age > startAge && age <= startAge + runTicks + 1;
        internal float Burst(float age) => Math.Max(0f, 1f - (age - startAge) / BurstTicks);
        internal float Brightness(float age)
            => age <= startAge ? 0f : MathHelper.Clamp((startAge + lifetimeTicks - age) / (lifetimeTicks - runTicks), 0f, 1f);

        internal float Reached(float age) => Length * MathHelper.Clamp((age - startAge) / runTicks, 0f, 1f);

        // The straight pieces it has run through by this age.
        internal IEnumerable<(Vector2 from, Vector2 to)> Pieces(float age)
        {
            float left = Reached(age);
            for (int i = 1; i < Points.Length && left > 0f; i++)
            {
                float length = Vector2.Distance(Points[i - 1], Points[i]);
                yield return (Points[i - 1], left >= length ? Points[i] : Vector2.Lerp(Points[i - 1], Points[i], left / length));
                left -= length;
            }
        }

        internal bool Hits(float age, Rectangle hitbox)
        {
            if (!Damages(age)) return false;
            foreach ((Vector2 from, Vector2 to) in Pieces(age))
                if (SariaLightningPlanner.Crosses(from, to, hitbox)) return true;
            return false;
        }

        internal static float LengthOf(IReadOnlyList<Vector2> points)
        {
            float length = 0f;
            for (int i = 1; i < points.Count; i++) length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        /// <summary>
        /// Gives a route its jagged shape. Every point of the route stays, with bends between
        /// them up to maxWidth to either side. Next to tiles they lean away, and one that would
        /// still touch them stays on the route.
        /// </summary>
        internal static Vector2[] Jag(IReadOnlyList<Vector2> route, UnifiedRandom random, float averageStep, float maxWidth)
        {
            var onRoute = new List<Vector2> { route[0] };
            var aside = new List<Vector2> { Vector2.Zero };
            int side = random.NextBool() ? 1 : -1;
            for (int i = 1; i < route.Count; i++)
            {
                float length = Vector2.Distance(route[i - 1], route[i]);
                if (length < 0.5f)
                {
                    // Too short to draw. The route still ends where it should.
                    if (i == route.Count - 1) onRoute[^1] = route[i];
                    continue;
                }
                Vector2 forward = (route[i] - route[i - 1]) / length;
                for (float at = NextStep(); at < length - RouteEndGap; at += NextStep())
                {
                    if (!random.NextBool(4)) side = -side;
                    Vector2 spot = route[i - 1] + forward * at;
                    Vector2 bend = new Vector2(-forward.Y, forward.X) * (side * random.NextFloat(0.3f, 1f) * maxWidth);
                    if (SariaLightningPlanner.FarthestClear(spot, spot + bend, TileGap) != spot + bend) bend = -bend;
                    onRoute.Add(spot);
                    aside.Add(bend);
                }
                onRoute.Add(route[i]);
                aside.Add(Vector2.Zero);
            }

            // Moving a bend back changes the piece before it as well, so this repeats until nothing touches.
            bool moved;
            do
            {
                moved = false;
                for (int i = 1; i < onRoute.Count; i++)
                {
                    Vector2 to = onRoute[i] + aside[i];
                    if (aside[i - 1] == Vector2.Zero && aside[i] == Vector2.Zero
                        || SariaLightningPlanner.FarthestClear(onRoute[i - 1] + aside[i - 1], to, TileGap) == to) continue;
                    aside[i - 1] = aside[i] = Vector2.Zero;
                    moved = true;
                }
            } while (moved);

            var shape = new Vector2[onRoute.Count];
            for (int i = 0; i < shape.Length; i++) shape[i] = onRoute[i] + aside[i];
            return shape;

            float NextStep() => averageStep * random.NextFloat(0.5f, 1.5f);
        }
    }
}
