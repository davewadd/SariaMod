using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// Finds the preset line for Saria's electric attack: from her hand to an enemy
    /// she can reach, then onward through whatever stands behind it.
    /// Going around solid tiles uses up a detour value. Once that is spent the line
    /// simply runs into the tiles. Calculation only: nothing is spawned or drawn here.
    /// </summary>
    internal static class SariaLightningPlanner
    {
        internal const float MaxLength = 2000f;
        internal const float StrikeWidth = 20f;

        // The detour value. Every extra tile of travel costs 1, every turn costs more.
        internal const float DetourValue = 30f;
        internal const float TurnCost = 3f;

        private const float EnemyRange = 800f;
        private const int BodySize = 12;
        private const int CurveBodySize = 4;
        private const int SightSize = 2;
        private const float CurveRadius = 24f;
        private const float StepLength = 6f;
        private const int MaxStraightTargets = 12;
        private const int MaxSearchedTargets = 3;
        private const int MaxObstacleTiles = 12;
        private const int MaxExpandedTiles = 3000;
        private const float DiagonalCost = 1.41421356f;

        private static readonly Point[] Neighbors =
        {
            new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1),
            new Point(1, 1), new Point(1, -1), new Point(-1, 1), new Point(-1, -1),
        };

        // Working memory of the tile search: a square of tiles around its start, kept between searches.
        private const int SearchReach = 150;
        private const int SearchSide = SearchReach * 2 + 1;
        private const byte NoArrival = byte.MaxValue;
        private static readonly int[] searchMark = new int[SearchSide * SearchSide];
        private static readonly float[] searchTravelled = new float[SearchSide * SearchSide];
        private static readonly byte[] searchArrival = new byte[SearchSide * SearchSide];
        private static readonly PriorityQueue<int, float> searchOpen = new PriorityQueue<int, float>();
        private static int searchNumber;

        internal readonly struct Route
        {
            internal readonly Vector2[] Points;
            internal readonly Vector2 Target;

            internal Route(Vector2[] points, Vector2 target)
            {
                Points = points;
                Target = target;
            }

            internal bool Valid => Points != null;
        }

        /// <summary>
        /// Plans to the best enemy near rangeOrigin. A straight line that pierces the
        /// most enemies wins, but with a facing (-1 or 1) lines to that side come first.
        /// Tiles are only searched when no enemy is in plain sight.
        /// </summary>
        internal static bool TryPlan(Vector2 origin, Vector2 rangeOrigin, int facing, out Route route)
        {
            route = default;
            if (!IsClear(origin, BodySize)) return false;
            List<NPC> enemies = FindEnemies(origin, rangeOrigin);

            List<Vector2> best = null;
            Vector2 bestTarget = default;
            (bool ahead, int hits) bestScore = default;
            for (int i = 0; i < Math.Min(MaxStraightTargets, enemies.Count); i++)
            {
                if (!TryStraight(origin, enemies[i].Hitbox, out List<Vector2> line)) continue;
                Vector2 end = FarthestClear(origin, origin + Heading(line) * MaxLength, BodySize);
                (bool ahead, int hits) score = ((enemies[i].Center.X - origin.X) * facing > 0f, CountCrossed(origin, end, enemies));
                if (score.CompareTo(bestScore) <= 0) continue;
                bestScore = score;
                best = line;
                bestTarget = enemies[i].Center;
            }

            float detourLeft = DetourValue;
            if (best == null)
            {
                var hidden = new List<Rectangle>();
                for (int i = 0; i < Math.Min(MaxSearchedTargets, enemies.Count); i++) hidden.Add(enemies[i].Hitbox);
                if (!TryAround(origin, hidden, DetourValue, MaxLength, out best, out float cost, out Rectangle reached)) return false;
                detourLeft -= cost;
                bestTarget = reached.Center.ToVector2();
            }

            route = Finish(best, bestTarget, detourLeft);
            return true;
        }

        /// <summary>
        /// Plans to one chosen target. Unless it has to be reached there is always a line:
        /// with no way through it goes as far as the detour value takes it.
        /// </summary>
        internal static bool TryPlanTo(Vector2 origin, Rectangle target, bool mustReach, out Route route)
        {
            route = default;
            Vector2 center = target.Center.ToVector2();
            if (!IsClear(origin, BodySize) || Vector2.DistanceSquared(origin, center) < 1f) return false;

            float detourLeft = DetourValue;
            if (!TryStraight(origin, target, out List<Vector2> line))
            {
                if (TryAround(origin, new List<Rectangle> { target }, DetourValue, MaxLength, out line, out float cost, out _)) detourLeft -= cost;
                else if (mustReach) return false;
                else line = new List<Vector2> { origin, origin + (center - origin).SafeNormalize(Vector2.UnitX) };
            }
            route = Finish(line, center, detourLeft);
            return true;
        }

        internal static bool Crosses(Vector2 start, Vector2 end, Rectangle hitbox) => Distance(start, end, hitbox) <= StrikeWidth * 0.5f;

        // Collision.CheckAABBvLineCollision misses hitboxes when the line is as short as the pieces of a bolt.
        internal static float Distance(Vector2 start, Vector2 end, Rectangle hitbox)
        {
            Vector2 topLeft = hitbox.TopLeft(), bottomRight = hitbox.BottomRight();
            float enter = 0f, leave = 1f;
            if (Overlaps(start.X, end.X - start.X, topLeft.X, bottomRight.X, ref enter, ref leave)
                && Overlaps(start.Y, end.Y - start.Y, topLeft.Y, bottomRight.Y, ref enter, ref leave)) return 0f;

            float closest = Math.Min(Vector2.Distance(start, Vector2.Clamp(start, topLeft, bottomRight)),
                Vector2.Distance(end, Vector2.Clamp(end, topLeft, bottomRight)));
            if (start == end) return closest;
            foreach (Vector2 corner in stackalloc[] { topLeft, bottomRight, hitbox.TopRight(), hitbox.BottomLeft() })
                closest = Math.Min(closest, Vector2.Distance(corner, corner.ClosestPointOnLine(start, end)));
            return closest;
        }

        // Narrows down which part of the line is between low and high on one axis. False when none is left.
        private static bool Overlaps(float from, float move, float low, float high, ref float enter, ref float leave)
        {
            if (move == 0f) return from >= low && from <= high;
            float toLow = (low - from) / move, toHigh = (high - from) / move;
            enter = Math.Max(enter, Math.Min(toLow, toHigh));
            leave = Math.Min(leave, Math.Max(toLow, toHigh));
            return enter <= leave;
        }

        // Moves toward the destination and returns the last spot before a solid tile.
        internal static Vector2 FarthestClear(Vector2 from, Vector2 to, int bodySize = BodySize)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(from, to) / StepLength));
            Vector2 reached = from;
            for (int i = 1; i <= steps; i++)
            {
                Vector2 next = Vector2.Lerp(from, to, i / (float)steps);
                if (!IsClear(next, bodySize)) return reached;
                reached = next;
            }
            return to;
        }

        // Collision.CanHitLine also stops at tiles right above and below the line,
        // so in a low tunnel it never sees anything. This only asks for the line itself.
        internal static bool HasSight(Vector2 from, Vector2 to)
            => IsClear(from, SightSize) && FarthestClear(from, to, SightSize) == to;

        private static List<NPC> FindEnemies(Vector2 origin, Vector2 rangeOrigin)
        {
            var enemies = new List<NPC>();
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (npc.active && npc.CanBeChasedBy()
                    && Vector2.DistanceSquared(npc.Center, rangeOrigin) < EnemyRange * EnemyRange)
                    enemies.Add(npc);
            }
            enemies.Sort((a, b) => Vector2.DistanceSquared(origin, a.Center).CompareTo(Vector2.DistanceSquared(origin, b.Center)));
            return enemies;
        }

        private static int CountCrossed(Vector2 start, Vector2 end, List<NPC> enemies)
        {
            int crossed = 0;
            foreach (NPC npc in enemies)
                if (Crosses(start, end, npc.Hitbox)) crossed++;
            return crossed;
        }

        private static bool TryStraight(Vector2 origin, Rectangle target, out List<Vector2> line)
        {
            Vector2 center = target.Center.ToVector2();
            Vector2 reached = FarthestClear(origin, center);
            line = new List<Vector2> { origin, reached };
            return reached != origin && Crosses(origin, reached, target);
        }

        // The line goes on past its target, around what the rest of the detour value allows.
        private static Route Finish(List<Vector2> line, Vector2 target, float detourLeft)
        {
            Vector2 heading = Heading(line);
            float lengthLeft = MaxLength - SariaLightningArc.LengthOf(line);
            while (lengthLeft > StepLength)
            {
                Vector2 position = line[^1];
                Vector2 end = position + heading * lengthLeft;
                Vector2 reached = FarthestClear(position, end);
                Extend(line, heading, reached);
                lengthLeft -= Vector2.Distance(position, reached);
                if (reached == end || !TryPassObstacle(reached, heading, detourLeft, lengthLeft, out List<Vector2> detour, out float cost))
                    break;
                line.AddRange(detour.GetRange(1, detour.Count - 1));
                detourLeft -= cost;
                lengthLeft -= SariaLightningArc.LengthOf(detour);
            }
            return new Route(RoundCorners(line), target);
        }

        private static bool TryPassObstacle(Vector2 from, Vector2 heading, float detourLeft, float lengthLeft,
            out List<Vector2> detour, out float cost)
        {
            detour = null;
            cost = 0f;
            for (int tiles = 1; tiles <= MaxObstacleTiles; tiles++)
            {
                Vector2 behind = from + heading * (tiles * 16f);
                if (!IsClear(behind, BodySize) || FarthestClear(from, behind) == behind) continue;
                var spot = new Rectangle((int)behind.X - 1, (int)behind.Y - 1, 2, 2);
                return TryAround(from, new List<Rectangle> { spot }, detourLeft, lengthLeft, out detour, out cost, out _);
            }
            return false;
        }

        // A tile search bounded by the detour value, pulled tight into a few straight pieces.
        // One search covers all targets and ends at the first it reaches.
        private static bool TryAround(Vector2 from, List<Rectangle> targets, float detourLeft, float maxLength,
            out List<Vector2> line, out float cost, out Rectangle reached)
        {
            line = null;
            cost = 0f;
            reached = default;
            while (targets.Count > 0 && detourLeft > TurnCost)
            {
                List<Vector2> steps = SearchTiles(from, targets, detourLeft, out int found);
                if (steps == null) return false;

                reached = targets[found];
                Vector2 center = reached.Center.ToVector2();
                if (FarthestClear(steps[^1], center) == center) steps.Add(center);
                List<Vector2> pulled = PullTight(steps);
                float length = SariaLightningArc.LengthOf(pulled);
                cost = Math.Max(0f, length - Vector2.Distance(from, pulled[^1])) / 16f + (pulled.Count - 2) * TurnCost;
                if (cost <= detourLeft && length <= maxLength)
                {
                    line = pulled;
                    return true;
                }
                targets.RemoveAt(found);
            }
            return false;
        }

        private static List<Vector2> SearchTiles(Vector2 from, List<Rectangle> targets, float detourLeft, out int found)
        {
            Point start = from.ToTileCoordinates();
            var first = new Point[targets.Count];
            var last = new Point[targets.Count];
            var limit = new float[targets.Count];
            for (int i = 0; i < targets.Count; i++)
            {
                first[i] = targets[i].TopLeft().ToTileCoordinates();
                last[i] = (targets[i].BottomRight() - Vector2.One).ToTileCoordinates();
                limit[i] = Remaining(start, first[i], last[i]) + detourLeft;
            }

            // Marks from earlier searches are recognized by their number, so nothing has to be cleared.
            int opened = searchNumber += 2, closed = opened + 1;
            int corner = start.X - SearchReach, top = start.Y - SearchReach, expanded = 0;
            int startCell = SearchReach * SearchSide + SearchReach;
            searchOpen.Clear();
            searchOpen.Enqueue(startCell, 0f);
            searchMark[startCell] = opened;
            searchTravelled[startCell] = 0f;
            searchArrival[startCell] = NoArrival;

            while (searchOpen.Count > 0 && expanded < MaxExpandedTiles)
            {
                int cell = searchOpen.Dequeue();
                if (searchMark[cell] == closed) continue;
                searchMark[cell] = closed;
                expanded++;
                var current = new Point(corner + cell % SearchSide, top + cell / SearchSide);
                for (found = 0; found < targets.Count; found++)
                    if (Remaining(current, first[found], last[found]) <= 0f) return Retrace(from, cell, corner, top);

                for (byte n = 0; n < Neighbors.Length; n++)
                {
                    Point step = Neighbors[n];
                    int column = cell % SearchSide + step.X, row = cell / SearchSide + step.Y;
                    if (column < 0 || row < 0 || column >= SearchSide || row >= SearchSide) continue;
                    int next = row * SearchSide + column;
                    if (searchMark[next] == closed || IsSolid(corner + column, top + row)) continue;
                    bool diagonal = step.X != 0 && step.Y != 0;
                    if (diagonal && (IsSolid(corner + column, current.Y) || IsSolid(current.X, top + row))) continue;

                    float distance = searchTravelled[cell] + (diagonal ? DiagonalCost : 1f);
                    if (searchMark[next] == opened && searchTravelled[next] <= distance) continue;
                    float total = float.MaxValue;
                    for (int i = 0; i < limit.Length; i++)
                    {
                        float throughHere = distance + Remaining(new Point(corner + column, top + row), first[i], last[i]);
                        if (throughHere <= limit[i]) total = Math.Min(total, throughHere);
                    }
                    if (total == float.MaxValue) continue;
                    searchMark[next] = opened;
                    searchTravelled[next] = distance;
                    searchArrival[next] = n;
                    searchOpen.Enqueue(next, total);
                }
            }
            found = -1;
            return null;
        }

        private static List<Vector2> Retrace(Vector2 from, int cell, int corner, int top)
        {
            var steps = new List<Vector2>();
            while (true)
            {
                steps.Add(new Point(corner + cell % SearchSide, top + cell / SearchSide).ToWorldCoordinates());
                if (searchArrival[cell] == NoArrival) break;
                Point step = Neighbors[searchArrival[cell]];
                cell -= step.Y * SearchSide + step.X;
            }
            steps.Add(from);
            steps.Reverse();
            return steps;
        }

        private static float Remaining(Point tile, Point first, Point last)
        {
            int dx = Math.Max(Math.Max(first.X - tile.X, tile.X - last.X), 0);
            int dy = Math.Max(Math.Max(first.Y - tile.Y, tile.Y - last.Y), 0);
            return Math.Max(dx, dy) + (DiagonalCost - 1f) * Math.Min(dx, dy);
        }

        private static List<Vector2> PullTight(List<Vector2> steps)
        {
            var line = new List<Vector2> { steps[0] };
            int anchor = 0;
            while (anchor < steps.Count - 1)
            {
                int next = anchor + 1;
                while (next + 1 < steps.Count && FarthestClear(steps[anchor], steps[next + 1]) == steps[next + 1]) next++;
                line.Add(steps[next]);
                anchor = next;
            }
            return line;
        }

        // Turns become small curves wherever the tiles leave room for them.
        private static Vector2[] RoundCorners(List<Vector2> line)
        {
            var rounded = new List<Vector2> { line[0] };
            for (int i = 1; i < line.Count - 1; i++)
            {
                Vector2 corner = line[i];
                Vector2 before = line[i - 1] - corner, after = line[i + 1] - corner;
                float radius = Math.Min(CurveRadius, Math.Min(before.Length(), after.Length()) * 0.5f);
                Vector2 enter = corner + before.SafeNormalize(Vector2.Zero) * radius;
                Vector2 leave = corner + after.SafeNormalize(Vector2.Zero) * radius;
                Vector2 early = Curve(enter, corner, leave, 0.25f), middle = Curve(enter, corner, leave, 0.5f), late = Curve(enter, corner, leave, 0.75f);
                bool fits = FarthestClear(enter, early, CurveBodySize) == early && FarthestClear(early, middle, CurveBodySize) == middle
                    && FarthestClear(middle, late, CurveBodySize) == late && FarthestClear(late, leave, CurveBodySize) == leave;
                if (fits) rounded.AddRange(new[] { enter, early, middle, late, leave });
                else rounded.Add(corner);
            }
            rounded.Add(line[^1]);
            return rounded.ToArray();
        }

        private static Vector2 Curve(Vector2 enter, Vector2 corner, Vector2 leave, float progress)
            => Vector2.Lerp(Vector2.Lerp(enter, corner, progress), Vector2.Lerp(corner, leave, progress), progress);

        // Lengthens the last piece instead of adding a point in the middle of a straight line.
        private static void Extend(List<Vector2> line, Vector2 heading, Vector2 end)
        {
            if (end == line[^1]) return;
            if (Vector2.Dot(Heading(line), heading) > 0.999999f) line[^1] = end;
            else line.Add(end);
        }

        private static Vector2 Heading(List<Vector2> line) => (line[^1] - line[^2]).SafeNormalize(Vector2.UnitX);

        private static bool IsClear(Vector2 center, int bodySize)
        {
            float half = bodySize * 0.5f;
            return float.IsFinite(center.X) && float.IsFinite(center.Y)
                && center.X >= 16f + half && center.Y >= 16f + half
                && center.X < (Main.maxTilesX - 1) * 16f - half
                && center.Y < (Main.maxTilesY - 1) * 16f - half
                && !Collision.SolidCollision(center - new Vector2(half), bodySize, bodySize);
        }

        // The same tiles that stop IsClear, so the search and the straight checks agree.
        private static bool IsSolid(int x, int y)
        {
            if (x < 1 || y < 1 || x >= Main.maxTilesX - 1 || y >= Main.maxTilesY - 1) return true;
            Tile tile = Main.tile[x, y];
            return tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
        }
    }
}
