using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    internal static partial class TrainingDimensionCourse
    {
        // A teleporter in the starting house on the castle teleporter's yellow
        // wire (the user, 2026-11-01: a quick way back to the castle for barrier
        // tests). Standing on either pad and flipping the switch above it swaps
        // to the other pad, as with any pair of vanilla teleporters. The castle
        // pad and its switch come from the castle schematic (cells 106-108, 176).
        internal static readonly Point HouseTeleporter = new Point(265, Floor - 1);
        internal static readonly Point CastleTeleporter = new Point(CastleLeft + 107, CastleTop + 176);

        // Returns the number of wire cells added, or -1 when an edited house or
        // castle leaves no room, in which case nothing is changed.
        internal static int LinkHouseTeleporter()
        {
            Tile castle = Main.tile[CastleTeleporter.X, CastleTeleporter.Y];
            if (!castle.HasTile || castle.TileType != TileID.Teleporter || !castle.YellowWire) return -1;
            int padY = HouseTeleporter.Y, switchY = padY - 1;
            for (int x = HouseTeleporter.X - 1; x <= HouseTeleporter.X + 1; x++)
                if (Main.tile[x, padY].HasTile || !WorldGen.SolidTile(x, padY + 1) || HasAnyWire(Main.tile[x, padY]))
                    return -1;
            if (Main.tile[HouseTeleporter.X, switchY].HasTile || HasAnyWire(Main.tile[HouseTeleporter.X, switchY])) return -1;

            List<Point> route = FindLinkWireRoute();
            if (route == null) return -1;
            for (int i = 0; i < 3; i++)
            {
                Tile pad = Main.tile[HouseTeleporter.X - 1 + i, padY];
                pad.HasTile = true;
                pad.TileType = TileID.Teleporter;
                pad.TileFrameX = (short)(i * 18);
                pad.TileFrameY = 0;
            }
            WorldGen.PlaceTile(HouseTeleporter.X, switchY, TileID.Switches, true, true);
            Tile lever = Main.tile[HouseTeleporter.X, switchY];
            if (!lever.HasTile || lever.TileType != TileID.Switches)
            {
                // Same frame as the castle switch, which also sits on its pad.
                Tile castleLever = Main.tile[CastleTeleporter.X, CastleTeleporter.Y - 1];
                lever.HasTile = true;
                lever.TileType = TileID.Switches;
                lever.TileFrameX = castleLever.TileType == TileID.Switches ? castleLever.TileFrameX : (short)0;
                lever.TileFrameY = castleLever.TileType == TileID.Switches ? castleLever.TileFrameY : (short)18;
            }
            lever.YellowWire = true;
            foreach (Point cell in route)
            {
                Tile tile = Main.tile[cell.X, cell.Y];
                tile.YellowWire = true;
            }
            return route.Count + 1;
        }

        private static bool HasAnyWire(Tile tile) => tile.RedWire || tile.BlueWire || tile.GreenWire || tile.YellowWire;

        // Shortest route from the house pad to the castle pad's circuit. A route
        // cell must not trigger anything when the wire fires (empty, or a plain
        // solid block without an actuator) and must not touch any other yellow
        // circuit, which would merge the two.
        private static List<Point> FindLinkWireRoute()
        {
            var bounds = new Rectangle(HouseTeleporter.X - 20, CastleArea.Top,
                CastleTeleporter.X + 21 - (HouseTeleporter.X - 20), CastleArea.Height);
            int width = bounds.Width, size = width * bounds.Height;
            int Index(int x, int y) => (y - bounds.Top) * width + x - bounds.Left;

            var circuit = new bool[size];
            var pending = new Queue<int>();
            int castleIndex = Index(CastleTeleporter.X, CastleTeleporter.Y);
            circuit[castleIndex] = true;
            pending.Enqueue(castleIndex);
            while (pending.Count > 0)
            {
                int current = pending.Dequeue();
                int x = bounds.Left + current % width, y = bounds.Top + current / width;
                foreach (Point next in Neighbors(x, y))
                {
                    if (!bounds.Contains(next) || !Main.tile[next.X, next.Y].YellowWire) continue;
                    int index = Index(next.X, next.Y);
                    if (circuit[index]) continue;
                    circuit[index] = true;
                    pending.Enqueue(index);
                }
            }

            bool Carries(int x, int y)
            {
                Tile tile = Main.tile[x, y];
                if (tile.YellowWire || tile.HasActuator) return false;
                if (tile.HasTile && (!Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]
                    || Main.tileFrameImportant[tile.TileType]
                    || tile.TileType == TileID.ActiveStoneBlock || tile.TileType == TileID.InactiveStoneBlock))
                    return false;
                foreach (Point next in Neighbors(x, y))
                    if (WorldGen.InWorld(next.X, next.Y) && Main.tile[next.X, next.Y].YellowWire
                        && !(bounds.Contains(next) && circuit[Index(next.X, next.Y)]))
                        return false;
                return true;
            }

            var parent = new int[size];
            for (int i = 0; i < size; i++) parent[i] = -2;
            int start = Index(HouseTeleporter.X, HouseTeleporter.Y);
            parent[start] = -1;
            pending.Enqueue(start);
            while (pending.Count > 0)
            {
                int current = pending.Dequeue();
                int x = bounds.Left + current % width, y = bounds.Top + current / width;
                foreach (Point next in Neighbors(x, y))
                {
                    if (!bounds.Contains(next)) continue;
                    int index = Index(next.X, next.Y);
                    if (circuit[index])
                    {
                        var route = new List<Point>();
                        for (int cell = current; cell != -1; cell = parent[cell])
                            route.Add(new Point(bounds.Left + cell % width, bounds.Top + cell / width));
                        return route;
                    }
                    if (parent[index] != -2 || !Carries(next.X, next.Y)) continue;
                    parent[index] = current;
                    pending.Enqueue(index);
                }
            }
            return null;
        }

        private static IEnumerable<Point> Neighbors(int x, int y)
        {
            yield return new Point(x + 1, y);
            yield return new Point(x, y + 1);
            yield return new Point(x - 1, y);
            yield return new Point(x, y - 1);
        }
    }
}
