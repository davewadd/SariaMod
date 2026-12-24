using System;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    [Flags]
    internal enum RoamTile : ushort
    {
        Open = 0,
        Known = 1,
        Solid = 2,      // cannot be entered
        Top = 4,        // can be stood on and dropped through: platforms, tables
        Water = 8,
        Harmful = 16,   // lava, spikes
        Trigger = 32,   // pressure plates, she sets them off
        Half = 64,      // half a block, its top lies lower
        Furniture = 128, // holds her like a platform, but people do not stand on tables
        FallsRight = 256, // a slope, lower on this side
        FallsLeft = 512,
    }

    /// <summary>
    /// The tiles around Saria as her free roam planner sees them. Every tile is read from
    /// the world once per plan, so a search can ask for the same tile as often as it likes.
    /// A place to stand is named by the tile column right of her middle and the row under her feet.
    /// </summary>
    internal sealed class SariaRoamTiles
    {
        internal const int Width = 168, Height = 124;
        internal const int BodyRows = 3;

        private readonly RoamTile[] tiles = new RoamTile[Width * Height];
        internal int Left { get; private set; }
        internal int Top { get; private set; }
        internal bool AvoidsWater { get; private set; }

        internal void Begin(int centerX, int centerY, bool avoidsWater)
        {
            Left = centerX - Width / 2;
            Top = centerY - Height / 2;
            AvoidsWater = avoidsWater;
            Array.Clear(tiles, 0, tiles.Length);
        }

        internal bool Contains(int x, int y) => (uint)(x - Left) < Width && (uint)(y - Top) < Height;

        internal int Index(int x, int y) => (y - Top) * Width + x - Left;

        internal RoamTile this[int x, int y]
        {
            get
            {
                if (!Contains(x, y)) return RoamTile.Known | RoamTile.Solid;
                ref RoamTile tile = ref tiles[Index(x, y)];
                if (tile == RoamTile.Open) tile = Read(x, y);
                return tile;
            }
        }

        internal static RoamTile Read(int x, int y)
        {
            if (x < 1 || y < 1 || x >= Main.maxTilesX - 1 || y >= Main.maxTilesY - 1)
                return RoamTile.Known | RoamTile.Solid;
            Tile tile = Main.tile[x, y];
            RoamTile seen = RoamTile.Known;
            if (tile.LiquidAmount > 60)
                seen |= tile.LiquidType == LiquidID.Lava ? RoamTile.Harmful : RoamTile.Water;
            if (!tile.HasTile || tile.IsActuated) return seen;

            int type = tile.TileType;
            if (TileID.Sets.Platforms[type]) return seen | RoamTile.Top;
            if (Main.tileSolidTop[type])
                return Main.tileSolid[type] ? seen | RoamTile.Top : tile.TileFrameY == 0 ? seen | RoamTile.Top | RoamTile.Furniture : seen;
            if (type == TileID.PressurePlates) return seen | RoamTile.Trigger;
            if (!Main.tileSolid[type]) return seen;
            if (type == TileID.ClosedDoor) return WorldGen.IsLockedDoor(x, y) ? seen | RoamTile.Solid : seen;
            if (type == TileID.TallGateClosed) return seen;
            if (type == TileID.Spikes || type == TileID.WoodenSpikes) seen |= RoamTile.Harmful;
            seen |= RoamTile.Solid;
            if (tile.IsHalfBlock) return seen | RoamTile.Half;
            return tile.Slope switch { SlopeType.SlopeDownLeft => seen | RoamTile.FallsRight, SlopeType.SlopeDownRight => seen | RoamTile.FallsLeft, _ => seen };
        }

        /// <summary>Whole blocks inside this box. Slopes and half blocks do not count, she stands in part of their tile.</summary>
        internal static bool IsInsideBlocks(float left, float top, float right, float bottom)
        {
            for (int x = (int)(left / 16f); x <= (int)(right / 16f); x++)
                for (int y = (int)(top / 16f); y <= (int)(bottom / 16f); y++)
                    if ((Read(x, y) & RoamTile.Solid) != 0 && WorldGen.InWorld(x, y) && Main.tile[x, y].BlockType == BlockType.Solid) return true;
            return false;
        }

        internal bool IsSolid(int x, int y) => (this[x, y] & RoamTile.Solid) != 0;
        internal bool IsWater(int x, int y) => (this[x, y] & RoamTile.Water) != 0;
        internal bool Holds(int x, int y) => (this[x, y] & (RoamTile.Solid | RoamTile.Top)) != 0;

        /// <summary>Her body fits with its feet on the top edge of this row.</summary>
        internal bool Fits(int x, int y)
        {
            for (int row = y - BodyRows; row < y; row++)
                if (((this[x - 1, row] | this[x, row]) & (RoamTile.Solid | RoamTile.Harmful)) != 0)
                    return false;
            return true;
        }

        /// <summary>In the air her head counts too, five rows in all. Right above a floor she fits like a player, see SariaLinkCableMotion.IsInLowPassage.</summary>
        internal bool FitsInAir(int x, int y) => Fits(x, y) && (IsInLowPassage(x, y)
            || !IsSolid(x - 1, y - 4) && !IsSolid(x, y - 4) && !IsSolid(x - 1, y - 5) && !IsSolid(x, y - 5));

        // The floor can also begin a little to the side, where a shaft opens into a tunnel.
        private bool IsInLowPassage(int x, int y)
        {
            for (int side = -3; side <= 2; side++)
                if (Holds(x + side, y) && !IsSolid(x + side, y - 1)) return true;
            return false;
        }

        // On the last tile before a drop she only stands if it does not slope down toward the drop. At the foot of a hill the ground goes on there.
        private bool Carries(int x, int y)
        {
            bool left = Holds(x - 1, y), right = Holds(x, y);
            return left && right || left && ((this[x - 1, y] & RoamTile.FallsRight) == 0 || Holds(x, y + 1))
                || right && ((this[x, y] & RoamTile.FallsLeft) == 0 || Holds(x - 1, y + 1));
        }

        internal bool CanStand(int x, int y) => Carries(x, y)
            && ((this[x - 1, y] | this[x, y]) & RoamTile.Harmful) == 0 && Fits(x, y);

        /// <summary>
        /// She floats here with her shoulders at the surface. Water she can stand in is walked through instead.
        /// </summary>
        internal bool CanSwim(int x, int y) => IsWater(x, y - 1) && IsWater(x, y - BodyRows)
            && !IsWater(x, y - BodyRows - 1) && !IsSolid(x, y - BodyRows - 1) && Fits(x, y) && !Holds(x - 1, y) && !Holds(x, y);

        internal bool CanStay(int x, int y) => CanStand(x, y) || CanSwim(x, y);

        /// <summary>Walking one column on, over at most one tile up or down.</summary>
        internal bool TryStep(int x, int y, int direction, out int next)
        {
            int beside = x + direction;
            next = y;
            if (CanStay(beside, y)) return true;
            next = y - 1;
            if (CanStand(beside, y - 1) && Fits(x, y - 1) && (!IsLow(x, y) || IsLow(beside, y - 1))) return true;
            next = y + 1;
            return CanStay(beside, y + 1) && Fits(beside, y);
        }

        /// <summary>She stands on half a block here, so one tile up is too high for a step, unless that is half a block as well.</summary>
        internal bool IsLow(int x, int y) => ((this[x - 1, y] | this[x, y]) & RoamTile.Half) != 0
            && ((this[x - 1, y] & RoamTile.Half) != 0 || !Holds(x - 1, y)) && ((this[x, y] & RoamTile.Half) != 0 || !Holds(x, y));

        internal bool IsOnlyTop(int x, int y) => !IsSolid(x - 1, y) && !IsSolid(x, y) && Holds(x - 1, y) | Holds(x, y);

        internal bool IsFurniture(int x, int y) => ((this[x - 1, y] | this[x, y]) & RoamTile.Furniture) != 0;

        /// <summary>What this place costs beyond the way there: things a person walks around.</summary>
        internal float Unpleasant(int x, int y)
        {
            RoamTile feet = this[x - 1, y - 1] | this[x, y - 1];
            float cost = (feet & RoamTile.Trigger) != 0 ? 240f : 0f;
            if ((feet & RoamTile.Water) != 0) cost += AvoidsWater ? 200f : 6f;
            if (IsFurniture(x, y)) cost += 140f;
            return cost;
        }

        /// <summary>The place to stand nearest below a point, or as far up as the body needs. False when there is none.</summary>
        internal bool TryGround(int x, int y, int reach, out int ground)
            => TryGround(x, y, reach, false, out ground) || TryGround(x, y, reach, true, out ground);

        // On a table only if there is no floor.
        private bool TryGround(int x, int y, int reach, bool onFurniture, out int ground)
        {
            if (!CanStay(x, y, onFurniture))
                for (int up = 1; up <= 2; up++)
                    if (CanStay(x, y - up, onFurniture)) { ground = y - up; return true; }
            return TryGroundBelow(x, y, reach, onFurniture, out ground);
        }

        private bool CanStay(int x, int y, bool onFurniture) => CanStay(x, y) && (onFurniture || !IsFurniture(x, y));

        internal bool TryGroundBelow(int x, int y, int reach, out int ground)
            => TryGroundBelow(x, y, reach, false, out ground) || TryGroundBelow(x, y, reach, true, out ground);

        private bool TryGroundBelow(int x, int y, int reach, bool onFurniture, out int ground)
        {
            for (ground = y; ground <= y + reach; ground++)
            {
                if (CanStay(x, ground, onFurniture)) return true;
                if (IsSolid(x - 1, ground) && IsSolid(x, ground)) return false;
            }
            return false;
        }
    }
}
