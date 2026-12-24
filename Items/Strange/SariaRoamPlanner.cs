using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    internal enum RoamMoveKind : byte { Walk, Leap, Fly }

    /// <summary>One piece of a route: walk to a place, leap to it, or fly to it.</summary>
    internal readonly struct RoamMove
    {
        internal readonly RoamMoveKind Kind;
        internal readonly int FromX, FromY, X, Y;
        internal readonly RoamLeap Leap;

        internal RoamMove(RoamMoveKind kind, int fromX, int fromY, int x, int y, RoamLeap leap = default)
        {
            Kind = kind; FromX = fromX; FromY = fromY; X = x; Y = y; Leap = leap;
        }

        internal float WorldX => X * 16f;
        internal float WorldFeet => Y * 16f;
    }

    internal enum RoamPlanState : byte { Idle, Searching, Found, Closer, Failed }

    /// <summary>
    /// Finds a way made only of moves her body can do: walking, single steps, jumps, drops and platforms.
    /// The search (A*, by travel time) runs in small slices so it never costs a noticeable part of a frame,
    /// and it reuses its arrays, so planning creates no garbage. When it cannot reach the goal it offers
    /// the closest place it found (Closer).
    /// </summary>
    internal sealed class SariaRoamPlanner
    {
        private const int Cells = SariaRoamTiles.Width * SariaRoamTiles.Height;
        private const int LongestSearch = 45_000;   // units of work, see Advance
        private const float Eager = 1.2f;           // rather a good way soon than the best way late
        private const int MostMoves = 96;
        private const float FlyTicksPerTile = 16f / 4.5f;
        private const int HighestJump = 19;         // rows, with all three jumps

        private readonly SariaRoamTiles tiles = new SariaRoamTiles();
        private readonly float[] cost = new float[Cells];
        private readonly int[] cameFrom = new int[Cells];
        private readonly byte[] visited = new byte[Cells];  // 0 new, 1 open, 2 done
        private readonly RoamMoveKind[] kinds = new RoamMoveKind[Cells];
        private readonly RoamLeap[] leaps = new RoamLeap[Cells];
        private readonly sbyte[] runUp = new sbyte[Cells];  // tiles walked in one direction before this place
        private int[] heap = new int[4096];
        private float[] heapKeys = new float[4096];
        private int heapCount;

        private readonly RoamMove[] moves = new RoamMove[MostMoves];
        private RoamLegs legs;
        private int startX, startY, goalX, goalY, goalReach, closest;
        private float closestRest;
        private bool flying, staysDry, thorough;
        private readonly Point[] dangers = new Point[6];
        private int dangerCount;
        private int work;

        internal RoamPlanState State { get; private set; }
        internal int Count { get; private set; }
        internal ref readonly RoamMove this[int index] => ref moves[index];
        internal SariaRoamTiles Tiles => tiles;
        internal bool Flying => flying;
        /// <summary>The goal lies outside the searched area, so the route only leads toward it.</summary>
        internal bool GoalIsFar { get; private set; }
        /// <summary>How much of the way a route that does not get there covers, in tiles.</summary>
        internal float TilesGained { get; private set; }
        /// <summary>Where a finished route ends.</summary>
        internal Point End { get; private set; }

        internal void Cancel() { State = RoamPlanState.Idle; Count = 0; }

        internal void ForgetDangers() => dangerCount = 0;

        /// <summary>An enemy at this place. Routes keep a few tiles away from it, over it or around it, where they can.</summary>
        internal void AvoidDanger(Point at) { if (dangerCount < dangers.Length) dangers[dangerCount++] = at; }

        private float DangerAt(int x, int y)
        {
            float price = 0f;
            for (int i = 0; i < dangerCount; i++)
                if (Math.Abs(dangers[i].X - x) <= 3 && y >= dangers[i].Y - 3 && y <= dangers[i].Y + 4) price += 50f;
            return price;
        }

        /// <summary>Starts a search. Both places are named by column and foot row, see SariaRoamTiles.</summary>
        internal void Begin(Point start, Point goal, int reach, in RoamLegs legs, bool fly, bool avoidsWater)
        {
            this.legs = legs;
            flying = fly;
            goalReach = reach;
            (startX, startY) = (start.X, start.Y);
            // The search area holds the start and leans toward the goal. A goal outside it is approached.
            int leanX = Math.Clamp((goal.X - start.X) / 2, 24 - SariaRoamTiles.Width / 2, SariaRoamTiles.Width / 2 - 24);
            int leanY = Math.Clamp((goal.Y - start.Y) / 2, 24 - SariaRoamTiles.Height / 2, SariaRoamTiles.Height / 2 - 24);
            tiles.Begin(start.X + leanX, start.Y + leanY, avoidsWater);
            goalX = Math.Clamp(goal.X, tiles.Left + 2, tiles.Left + SariaRoamTiles.Width - 3);
            goalY = Math.Clamp(goal.Y, tiles.Top + 4, tiles.Top + SariaRoamTiles.Height - 3);
            GoalIsFar = goalX != goal.X || goalY != goal.Y;
            FindFooting(ref startX, ref startY, !fly);
            if (!GoalIsFar && !fly) FindFooting(ref goalX, ref goalY, true);
            // Where she avoids water she swims only to get out of it.
            staysDry = avoidsWater && !fly && tiles.CanStand(startX, startY);
            Count = 0;
            work = 0;
            State = RoamPlanState.Searching;
            if (!fly && dangerCount == 0 && CanWalkStraight()) return;

            thorough = false;
            StartSearch();
        }

        private void StartSearch()
        {
            Array.Clear(visited, 0, Cells);
            heapCount = 0;
            closest = tiles.Index(startX, startY);
            closestRest = Rest(startX, startY);
            cost[closest] = 0f;
            cameFrom[closest] = -1;
            runUp[closest] = 0;
            visited[closest] = 1;
            Push(closest, closestRest);
        }

        // Where she stands on an edge, a slope or half a block, the tile next to it can be the one that holds her.
        private void FindFooting(ref int x, ref int y, bool needsGround)
        {
            for (int off = 0; off <= 2; off++)
                for (int side = -1; side <= 1; side++)
                    for (int up = -off; up <= off; up++)
                    {
                        if (Math.Max(Math.Abs(side), Math.Abs(up)) != off) continue;
                        if (needsGround ? !tiles.CanStay(x + side, y + up) : !tiles.FitsInAir(x + side, y + up)) continue;
                        x += side;
                        y += up;
                        return;
                    }
        }

        /// <summary>
        /// Continues the search. One unit of work is about one simulated tick of a jump or one checked place.
        /// Returns true once the search has ended.
        /// </summary>
        internal bool Advance(int units)
        {
            if (State != RoamPlanState.Searching) return true;
            int until = work + units;
            while (work < until)
            {
                // In a maze the way down can begin with a way up. Such jumps are only tried once nothing simpler leads there.
                if (heapCount == 0 && !thorough && !flying) { thorough = true; StartSearch(); }
                if (heapCount == 0 || work > LongestSearch) { Finish(closest, RoamPlanState.Closer); return true; }
                int at = Pop();
                if (visited[at] == 2) continue;
                visited[at] = 2;
                int x = tiles.Left + at % SariaRoamTiles.Width, y = tiles.Top + at / SariaRoamTiles.Width;
                // A flight may end a little above the place, but not under its floor.
                if (Math.Abs(x - goalX) <= goalReach && y <= goalY && goalY - y <= (flying ? goalReach : 0))
                {
                    Finish(at, RoamPlanState.Found);
                    return true;
                }
                float rest = Rest(x, y);
                if (rest < closestRest) { closest = at; closestRest = rest; }
                if (flying) ExpandFlight(at, x, y);
                else ExpandGround(at, x, y);
            }
            return false;
        }

        // The least time the rest of the way can take.
        private float Rest(int x, int y)
        {
            int dx = Math.Abs(goalX - x), dy = goalY - y;
            if (flying)
            {
                int far = Math.Max(dx, Math.Abs(dy)), near = Math.Min(dx, Math.Abs(dy));
                return (far + near * 0.41f) * FlyTicksPerTile;
            }
            return Math.Max(dx * 16f / legs.Speed, dy < 0 ? -dy * 4f : dy * 1.6f);
        }

        private bool CanWalkStraight()
        {
            if (!tiles.CanStand(startX, startY)) return false;
            int x = startX, y = startY, direction = Math.Sign(goalX - startX);
            while (Math.Abs(x - goalX) > goalReach)
            {
                work++;
                if (!tiles.TryStep(x, y, direction, out int next) || tiles.Unpleasant(x + direction, next) > 0f) return false;
                x += direction;
                y = next;
            }
            if (Math.Abs(y - goalY) > 0) return false;
            End = new Point(x, y);
            if (x != startX) moves[Count++] = new RoamMove(RoamMoveKind.Walk, startX, startY, x, y);
            State = RoamPlanState.Found;
            return true;
        }

        private void ExpandGround(int at, int x, int y)
        {
            work += 6;
            bool swimming = !tiles.CanStand(x, y);
            float stepTicks = 16f / (swimming ? legs.Speed * 0.8f : legs.Speed);
            bool upward = goalY < y - 1 || thorough, worthwhile = upward && (thorough || (x - tiles.Left) % 3 == 0);
            for (int direction = -1; direction <= 1; direction += 2)
            {
                int run = runUp[at] * direction > 0 ? Math.Abs((int)runUp[at]) : 0;
                if (tiles.TryStep(x, y, direction, out int next))
                {
                    sbyte ran = (sbyte)(direction * Math.Min(run + 1, 40));
                    float unpleasant = tiles.Unpleasant(x + direction, next);
                    Add(at, x + direction, next, stepTicks + (next == y ? 0f : 3f) + unpleasant, RoamMoveKind.Walk, default, ran);
                    // A puddle or a pressure plate is jumped over.
                    if (unpleasant > 20f && tiles.Unpleasant(x, y) <= 20f) TryJumps(at, x, y, direction, run);
                    else if (worthwhile && HasLedgeAbove(x, y, direction)) TryJumps(at, x, y, direction, run);
                    continue;
                }
                if (!swimming && tiles.Fits(x + direction, y))
                {
                    TryLeap(at, x, y, new RoamLeap(direction, 0, 0), run);
                    TryLeap(at, x, y, new RoamLeap(direction, 0, 0, true), Math.Min(run, 1));
                }
                TryJumps(at, x, y, direction, run);
            }
            if (tiles.IsOnlyTop(x, y)) TryLeap(at, x, y, new RoamLeap(0, 0, 0), 0);
            if (upward && HasPlatformAbove(x, y) && !TryLeap(at, x, y, new RoamLeap(0, 1, 5), 0))
                for (int jumps = 1; jumps <= legs.MostJumps; jumps++)
                    if (TryLeap(at, x, y, new RoamLeap(0, jumps, 20), 0)) break;
        }

        private void TryJumps(int at, int x, int y, int direction, int run)
        {
            if (legs.MostJumps == 0) return;
            TryLeap(at, x, y, new RoamLeap(direction, 1, 5), run);
            TryLeap(at, x, y, new RoamLeap(direction, 1, 9, true), run);
            for (int jumps = 1; jumps <= legs.MostJumps; jumps++)
            {
                TryLeap(at, x, y, new RoamLeap(direction, jumps, 20), run);
                TryLeap(at, x, y, new RoamLeap(direction, jumps, 20, true), run);
            }
        }

        private bool HasLedgeAbove(int x, int y, int direction)
        {
            work += 12;
            for (int up = 2; up <= HighestJump; up++)
                for (int along = 1; along <= 7; along += 2)
                    if (tiles.Holds(x + direction * along, y - up) && !tiles.IsSolid(x + direction * along, y - up - 1)) return true;
            return false;
        }

        private bool HasPlatformAbove(int x, int y)
        {
            for (int up = 1; up <= HighestJump; up++)
            {
                if (tiles.IsSolid(x - 1, y - up - 2) || tiles.IsSolid(x, y - up - 2)) return false;
                if (up > 1 && tiles.IsOnlyTop(x, y - up)) return true;
            }
            return false;
        }

        private bool TryLeap(int at, int x, int y, RoamLeap leap, int run)
        {
            float from = x * 16f;
            if (leap.Jumps == 0 && leap.Direction != 0)
            {
                // She has left the ground once her whole body is past its edge.
                bool besideHolds = tiles.Holds(leap.Direction > 0 ? x : x - 1, y);
                from += leap.Direction * ((besideHolds ? 16f : 0f) + RoamFlight.HalfWidth + 0.5f);
            }
            // From half a block she starts lower, so she needs a stronger jump for the same height.
            RoamLegs strength = leap.Jumps > 0 && tiles.IsLow(x, y) ? legs.Weaker(0.9f) : legs;
            var flight = new RoamFlight(tiles, strength, from, y * 16f, leap.Direction * legs.SpeedAfter(run));
            bool lands = flight.Land(leap, out int landX, out int landY);
            work += flight.Ticks;
            if (!lands || (landX == x && landY == y)) return false;
            // Several jumps in a row are effort, a person walks around if that is nearly as quick.
            float effort = leap.Jumps == 0 ? 4f : 20f + 22f * (leap.Jumps - 1);
            Add(at, landX, landY, flight.Ticks + effort + tiles.Unpleasant(landX, landY), RoamMoveKind.Leap, leap,
                (sbyte)(leap.Brakes ? 0 : leap.Direction * Math.Min(run, 6)));
            return true;
        }

        private void ExpandFlight(int at, int x, int y)
        {
            work += 10;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx == 0 && dy == 0) || !tiles.FitsInAir(x + dx, y + dy)) continue;
                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && (!tiles.FitsInAir(x + dx, y) || !tiles.FitsInAir(x, y + dy))) continue;
                    float price = (diagonal ? 1.41f : 1f) * FlyTicksPerTile;
                    if (tiles.AvoidsWater && tiles.IsWater(x + dx, y + dy - 1)) price += 60f;
                    if (IsNearHarm(x + dx, y + dy)) price += 45f;
                    // Not scraping along walls when there is room.
                    if (tiles.IsSolid(x + dx - 2, y + dy - 2) || tiles.IsSolid(x + dx + 1, y + dy - 2)) price += 0.8f;
                    Add(at, x + dx, y + dy, price, RoamMoveKind.Fly, default, 0);
                }
        }

        private bool IsNearHarm(int x, int y)
        {
            for (int side = x - 2; side <= x + 1; side++)
                if (((tiles[side, y] | tiles[side, y + 1] | tiles[side, y - 1]) & RoamTile.Harmful) != 0) return true;
            return false;
        }

        private void Add(int from, int x, int y, float price, RoamMoveKind kind, RoamLeap leap, sbyte ran)
        {
            if (!tiles.Contains(x, y) || staysDry && tiles.CanSwim(x, y) && !tiles.CanStand(x, y)) return;
            int to = tiles.Index(x, y);
            if (visited[to] == 2) return;
            float total = cost[from] + price + DangerAt(x, y);
            if (visited[to] == 1 && total >= cost[to]) return;
            cost[to] = total;
            cameFrom[to] = from;
            kinds[to] = kind;
            leaps[to] = leap;
            runUp[to] = ran;
            visited[to] = 1;
            Push(to, total + Eager * Rest(x, y));
        }

        private void Finish(int last, RoamPlanState outcome)
        {
            int length = 0;
            End = PlaceOf(last);
            for (int at = last; cameFrom[at] >= 0; at = cameFrom[at]) length++;
            State = outcome;
            TilesGained = (Rest(startX, startY) - closestRest) * legs.Speed / 16f;
            if (outcome == RoamPlanState.Closer && closestRest > Rest(startX, startY) - 12f) { State = RoamPlanState.Failed; return; }
            if (length == 0) return;

            // The chain runs backward, so it is turned around in place first.
            int next = -1;
            for (int at = last; at >= 0;)
            {
                int before = cameFrom[at];
                cameFrom[at] = next;
                next = at;
                at = before;
            }
            if (flying) CollectFlight(next);
            else CollectGround(next);
        }

        private Point PlaceOf(int at) => new Point(tiles.Left + at % SariaRoamTiles.Width, tiles.Top + at / SariaRoamTiles.Width);

        private void CollectGround(int first)
        {
            int walkFrom = first;
            for (int at = first; cameFrom[at] >= 0; at = cameFrom[at])
            {
                int to = cameFrom[at];
                bool walks = kinds[to] == RoamMoveKind.Walk, walksOn = cameFrom[to] >= 0 && kinds[cameFrom[to]] == RoamMoveKind.Walk
                    && Math.Sign(PlaceOf(cameFrom[to]).X - PlaceOf(to).X) == Math.Sign(PlaceOf(to).X - PlaceOf(at).X);
                if (walks && walksOn) continue;
                Point from = PlaceOf(walks ? walkFrom : at), end = PlaceOf(to);
                if (Count == MostMoves) return;
                moves[Count++] = new RoamMove(kinds[to], from.X, from.Y, end.X, end.Y, leaps[to]);
                walkFrom = to;
            }
        }

        // Only the corners of a flight matter.
        private void CollectFlight(int first)
        {
            Point from = PlaceOf(first);
            int at = first;
            while (cameFrom[at] >= 0 && Count < MostMoves)
            {
                int corner = cameFrom[at], checkedPlaces = 0;
                for (int ahead = corner; cameFrom[ahead] >= 0 && checkedPlaces++ < 24; ahead = cameFrom[ahead])
                    if (IsClearFlight(from, PlaceOf(cameFrom[ahead]))) corner = cameFrom[ahead];
                    else break;
                Point end = PlaceOf(corner);
                moves[Count++] = new RoamMove(RoamMoveKind.Fly, from.X, from.Y, end.X, end.Y);
                from = end;
                at = corner;
            }
        }

        private bool IsClearFlight(Point from, Point to)
        {
            int steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) * 2;
            for (int i = 1; i <= steps; i++)
            {
                float along = i / (float)steps;
                float x = MathHelper.Lerp(from.X, to.X, along), y = MathHelper.Lerp(from.Y, to.Y, along);
                if (!tiles.FitsInAir((int)MathF.Floor(x), (int)MathF.Floor(y)) || !tiles.FitsInAir((int)MathF.Ceiling(x), (int)MathF.Ceiling(y))
                    || !tiles.FitsInAir((int)MathF.Floor(x), (int)MathF.Ceiling(y)) || !tiles.FitsInAir((int)MathF.Ceiling(x), (int)MathF.Floor(y))) return false;
            }
            return true;
        }

        private void Push(int at, float key)
        {
            if (heapCount == heap.Length)
            {
                Array.Resize(ref heap, heapCount * 2);
                Array.Resize(ref heapKeys, heapCount * 2);
            }
            int i = heapCount++;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (heapKeys[parent] <= key) break;
                heap[i] = heap[parent];
                heapKeys[i] = heapKeys[parent];
                i = parent;
            }
            heap[i] = at;
            heapKeys[i] = key;
        }

        private int Pop()
        {
            int top = heap[0], last = heap[--heapCount];
            float key = heapKeys[heapCount];
            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= heapCount) break;
                if (child + 1 < heapCount && heapKeys[child + 1] < heapKeys[child]) child++;
                if (heapKeys[child] >= key) break;
                heap[i] = heap[child];
                heapKeys[i] = heapKeys[child];
                i = child;
            }
            heap[i] = last;
            heapKeys[i] = key;
            return top;
        }
    }
}
