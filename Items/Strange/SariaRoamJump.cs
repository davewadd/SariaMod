using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    /// <summary>How she runs and jumps right now, taken from the same numbers her Link Cable movement uses.</summary>
    internal readonly struct RoamLegs
    {
        internal readonly float Speed, Acceleration, Slowdown, JumpSpeed, Gravity, FallSpeed;
        /// <summary>What she reaches with her owner's boots when nothing is in the way.</summary>
        internal readonly float TopSpeed;
        internal readonly int HoldTicks, MostJumps;

        internal RoamLegs(float speed, float topSpeed, float acceleration, float slowdown, float jumpSpeed, int holdTicks, float gravity, float fallSpeed, int mostJumps = 3)
        {
            TopSpeed = Math.Max(speed, topSpeed); MostJumps = mostJumps;
            Speed = speed; Acceleration = acceleration; Slowdown = slowdown;
            JumpSpeed = jumpSpeed; HoldTicks = holdTicks; Gravity = gravity; FallSpeed = fallSpeed;
        }

        internal RoamLegs For(SariaRoamNature nature) => new RoamLegs(Speed * nature.Speed, TopSpeed * nature.Speed,
            Acceleration, Slowdown, JumpSpeed, HoldTicks, Gravity, FallSpeed, nature.Jumps);

        internal RoamLegs Weaker(float share) => new RoamLegs(Speed, TopSpeed, Acceleration, Slowdown, JumpSpeed * share, HoldTicks, Gravity, FallSpeed, MostJumps);

        /// <summary>The speed after running a number of tiles from standing.</summary>
        internal float SpeedAfter(int tiles) => Math.Min(Speed, MathF.Sqrt(2f * Acceleration * 16f * tiles));
    }

    /// <summary>One way to leave a place: how often and how long the jump key goes down, and which way she steers.</summary>
    internal readonly struct RoamLeap
    {
        internal readonly sbyte Direction;  // -1, 0 or 1
        internal readonly byte Jumps;       // 0 = she only walks or drops off
        internal readonly byte Hold;        // ticks the key stays down, for the last jump
        internal readonly bool Brakes;      // lets go of the direction at the top

        internal RoamLeap(int direction, int jumps, int hold, bool brakes = false)
        {
            Direction = (sbyte)direction; Jumps = (byte)jumps; Hold = (byte)hold; Brakes = brakes;
        }
    }

    /// <summary>
    /// Plays a jump or a drop ahead of time on the planner's tiles, to see where she would land.
    /// The order of every step follows Saria.ApplyControlledMovement.
    /// </summary>
    internal ref struct RoamFlight
    {
        // Her body as Saria.GetDetectorBodyRect reports it, and the head above it that also hits ceilings.
        internal const float HalfWidth = 11f, BodyHeight = 40f, HeadHeight = 26f, HeadHalfWidth = 7f;
        private const float ShoulderHeight = 44f;
        private const int LongestFlight = 420;

        private readonly SariaRoamTiles tiles;
        private readonly RoamLegs legs;
        internal float X, Feet, SpeedX, SpeedY;
        internal int Ticks;
        private int jumpsLeft, holdLeft;
        private float jumpSpeed;
        private long clear, harmless;

        internal RoamFlight(SariaRoamTiles tiles, in RoamLegs legs, float x, float feet, float speedX)
        {
            this.tiles = tiles;
            this.legs = legs;
            X = x; Feet = feet; SpeedX = speedX;
            SpeedY = jumpSpeed = 0f;
            clear = harmless = -1;
            Ticks = jumpsLeft = holdLeft = 0;
            Grounded = false;
        }

        /// <summary>Starts from whatever she is doing right now, on the ground or in the air, to look a short time ahead with Step.</summary>
        internal RoamFlight(SariaRoamTiles tiles, in RoamLegs legs, in RoamBody body) : this(tiles, legs, body.X, body.Feet, body.SpeedX)
        {
            SpeedY = body.SpeedY;
            Grounded = body.Grounded;
            jumpsLeft = body.JumpsLeft;
            // On half a block or a slope her feet are inside a tile that counts as full here.
            for (int lift = 0; lift < 2 && BodyBlocked(X, Feet); lift++) Feet = TileOf(Feet - 0.01f) * 16f;
        }

        internal bool Grounded { get; private set; }

        /// <summary>One tick with these keys down.</summary>
        internal void Step(int direction, bool presses, bool holds, bool fallsThrough, bool flies, int flyY)
        {
            Ticks++;
            SpeedX = SariaLinkCableMotion.RunVelocity(SpeedX, direction, legs.TopSpeed, legs.TopSpeed, legs.Acceleration, legs.Slowdown, false);
            if (flies)
                SpeedY = SariaLinkCableMotion.FlightVelocity(SpeedY, flyY, 5f, 5f, flyY < 0 ? 0.4f : legs.Acceleration, legs.Slowdown);
            else
            {
                if (presses && jumpsLeft > 0) { jumpsLeft--; holdLeft = legs.HoldTicks; jumpSpeed = legs.JumpSpeed; SpeedY = -jumpSpeed; }
                else if (!holds) holdLeft = 0;
                else if (holdLeft > 0 && SpeedY < 0f) { holdLeft--; SpeedY = -jumpSpeed; }
                SpeedY = Math.Min(legs.FallSpeed, SpeedY + legs.Gravity);
            }
            float along = SpeedX;
            MoveSideways();
            if (Grounded && along != 0f && SpeedX == 0f && !BodyBlocked(X + along, Feet - 16f)) { X += along; Feet -= 16f; SpeedX = along; }
            Grounded = MoveUpOrDown(fallsThrough) && !flies;
        }

        /// <summary>Lava, spikes, or out of the world.</summary>
        internal bool InHarm => IsHurt();

        internal bool HasGroundBelow(int rows)
        {
            int column = TileOf(X + 8f);
            for (int y = TileOf(Feet); y <= TileOf(Feet) + rows; y++)
            {
                if (((tiles[column - 1, y] | tiles[column, y]) & RoamTile.Harmful) != 0) return false;
                if (tiles.Holds(column - 1, y) || tiles.Holds(column, y)) return true;
            }
            return false;
        }

        /// <summary>Plays the leap to its end. True when she comes down somewhere she can stay.</summary>
        internal bool Land(in RoamLeap leap, out int landX, out int landY)
        {
            landX = landY = 0;
            float startX = X, startFeet = Feet;
            jumpsLeft = leap.Jumps;
            holdLeft = 0;
            bool droppedThrough = leap.Direction == 0 && leap.Jumps == 0;
            bool pastTop = false;
            for (Ticks = 1; Ticks <= LongestFlight; Ticks++)
            {
                int direction = leap.Brakes && pastTop ? 0 : leap.Direction;
                bool wet = tiles.IsWater(TileOf(X), TileOf(Feet - 1f));
                SpeedX = SariaLinkCableMotion.RunVelocity(SpeedX, direction, legs.Speed, legs.Speed, legs.Acceleration, legs.Slowdown, false);
                if (jumpsLeft > 0 && (Ticks == 1 || SpeedY >= -legs.Gravity))
                {
                    jumpsLeft--;
                    int longest = wet ? legs.HoldTicks * 2 : legs.HoldTicks;
                    holdLeft = jumpsLeft == 0 ? Math.Min(leap.Hold, longest) : longest;
                    jumpSpeed = wet ? legs.JumpSpeed + 1f : legs.JumpSpeed;
                    SpeedY = -jumpSpeed;
                }
                else if (holdLeft > 0 && SpeedY < 0f)
                {
                    holdLeft--;
                    SpeedY = -jumpSpeed;
                }
                SpeedY = Math.Min(wet ? legs.FallSpeed * 0.5f : legs.FallSpeed, SpeedY + (wet ? legs.Gravity * 0.5f : legs.Gravity));
                if (SpeedY >= 0f && jumpsLeft == 0) pastTop = true;

                MoveSideways();
                bool landed = MoveUpOrDown(droppedThrough && Feet < startFeet + 18f);
                if (IsHurt()) return false;
                if (landed) return FindFooting(out landX, out landY) && (Math.Abs(X - startX) > 6f || Math.Abs(Feet - startFeet) > 6f);
                if (SpeedY > 0f && HasReachedWater(out landX, out landY)) return true;
            }
            return false;
        }

        private static int TileOf(float at) => (int)MathF.Floor(at / 16f);

        private bool IsBlocked(float left, float right, float top, float bottom)
        {
            int lastX = TileOf(right - 0.01f), lastY = TileOf(bottom - 0.01f);
            for (int y = TileOf(top); y <= lastY; y++)
                for (int x = TileOf(left); x <= lastX; x++)
                    if (tiles.IsSolid(x, y)) return true;
            return false;
        }

        private bool BodyBlocked(float x, float feet) => IsBlocked(x - HalfWidth, x + HalfWidth, feet - BodyHeight, feet);

        // Her head only counts in the open. In a low passage she is as tall as a player.
        private bool HeadBlocked(float x, float feet) =>
            IsBlocked(x - HeadHalfWidth, x + HeadHalfWidth, feet - BodyHeight - HeadHeight, feet - BodyHeight)
            && !HasFloorNear(x, feet + 23f);

        private bool HasFloorNear(float x, float floor)
        {
            int row = TileOf(floor);
            for (float side = -40f; side <= 40f; side += 20f)
                if (tiles.Holds(TileOf(x + side), row) && !tiles.IsSolid(TileOf(x + side), row - 1)) return true;
            return false;
        }

        // The tiles her body and head cover. While they stay the same there is nothing new to run into.
        private long TilesCovered(float x, float feet)
        {
            int left = TileOf(x - HalfWidth), right = TileOf(x + HalfWidth - 0.01f), headLeft = TileOf(x - HeadHalfWidth), headRight = TileOf(x + HeadHalfWidth - 0.01f);
            int top = TileOf(feet - BodyHeight), bottom = TileOf(feet - 0.01f), headTop = TileOf(feet - BodyHeight - HeadHeight);
            return (long)left << 40 | (long)(top & 0xFFFFF) << 20 | (long)(right - left) << 16 | (long)(bottom - top) << 12
                | (long)(top - headTop) << 8 | (long)(headLeft - left) << 4 | (long)(headRight - left);
        }

        private void MoveSideways()
        {
            if (SpeedX == 0f) return;
            float next = X + SpeedX;
            long cover = TilesCovered(next, Feet);
            if (cover == clear || !BodyBlocked(next, Feet) && !HeadBlocked(next, Feet)) { X = next; clear = cover; return; }
            // Coming down onto the edge of a tile, the game lifts her onto it. She does not count on much of that.
            float step = TileOf(Feet - 0.01f) * 16f;
            if (SpeedY >= 0f && Feet - step <= 5f && !BodyBlocked(next, step) && BodyBlocked(next, Feet))
            {
                X = next;
                Feet = step;
                return;
            }
            SpeedX = 0f;
        }

        private bool MoveUpOrDown(bool fallsThrough)
        {
            float next = Feet + SpeedY;
            if (SpeedY < 0f)
            {
                long cover = TilesCovered(X, next);
                if (cover == clear) { Feet = next; return false; }
                if (BodyBlocked(X, next) || HeadBlocked(X, next)) { SpeedY = 0f; holdLeft = 0; return false; }
                Feet = next;
                clear = cover;
                return false;
            }
            int first = TileOf(Feet - 0.01f) + 1, last = TileOf(next);
            int left = TileOf(X - HalfWidth), right = TileOf(X + HalfWidth - 0.01f);
            for (int y = first; y <= last; y++)
                for (int x = left; x <= right; x++)
                    if (tiles.IsSolid(x, y) || (!fallsThrough && tiles.Holds(x, y) && y * 16f >= Feet - 0.1f))
                    {
                        Feet = y * 16f;
                        SpeedY = 0f;
                        return true;
                    }
            Feet = next;
            return false;
        }

        private bool IsHurt()
        {
            long cover = TilesCovered(X, Feet) ^ (long)(TileOf(Feet + 3f) & 1) << 62;
            if (cover == harmless) return false;
            harmless = cover;
            int bottom = TileOf(Feet - 0.01f);
            for (int y = TileOf(Feet - BodyHeight); y <= TileOf(Feet + 3f); y++)
                for (int x = TileOf(X - HalfWidth); x <= TileOf(X + HalfWidth); x++)
                    if ((tiles[x, y] & RoamTile.Harmful) != 0) return true;
            return !tiles.Contains(TileOf(X), bottom);
        }

        // A person lands with some room to spare, so the middle of her body has to have ground below it.
        private bool FindFooting(out int landX, out int landY)
        {
            landY = TileOf(Feet + 0.5f);
            int near = TileOf(X + 8f), other = X > near * 16f ? near + 1 : near - 1;
            landX = near;
            if (tiles.CanStand(near, landY) && (tiles.Holds(near - 1, landY) & tiles.Holds(near, landY) || Math.Abs(X - near * 16f) < 6f)) return true;
            landX = other;
            return tiles.CanStand(other, landY) && tiles.Holds(other - 1, landY) & tiles.Holds(other, landY);
        }

        private bool HasReachedWater(out int landX, out int landY)
        {
            int surface = TileOf(Feet - ShoulderHeight);
            landX = TileOf(X + 8f);
            landY = surface + SariaRoamTiles.BodyRows;
            return tiles.CanSwim(landX, landY);
        }
    }
}
