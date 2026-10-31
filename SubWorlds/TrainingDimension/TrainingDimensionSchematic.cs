using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Terraria;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    internal sealed class TrainingDimensionSchematic
    {
        internal readonly record struct Cell(short Type, short FrameX, short FrameY, ushort Wall,
            byte Paint, byte WallPaint, byte Liquid, byte LiquidKind, ushort State, char Legacy)
        {
            internal int Shape => State & 7;
            internal bool Framed => (State & 512) != 0;
            internal SlopeType Slope => Shape > 1 ? (SlopeType)(Shape - 1) : SlopeType.Solid;
            internal void Apply(Tile tile)
            {
                tile.ClearEverything();
                tile.HasTile = Type >= 0;
                if (Type >= 0) tile.TileType = (ushort)Type;
                tile.TileFrameX = FrameX;
                tile.TileFrameY = FrameY;
                tile.WallType = Wall;
                tile.TileColor = Paint;
                tile.WallColor = WallPaint;
                tile.LiquidAmount = Liquid;
                tile.LiquidType = LiquidKind;
                tile.IsHalfBlock = Shape == 1;
                tile.Slope = Slope;
                tile.RedWire = (State & 8) != 0;
                tile.BlueWire = (State & 16) != 0;
                tile.GreenWire = (State & 32) != 0;
                tile.HasActuator = (State & 64) != 0;
                tile.IsActuated = (State & 128) != 0;
                tile.YellowWire = (State & 256) != 0;
            }

            internal bool Matches(Tile tile) => tile.HasTile == (Type >= 0)
                && (!tile.HasTile || tile.TileType == Type && (!Framed || tile.TileFrameX == FrameX && tile.TileFrameY == FrameY))
                && tile.WallType == Wall && tile.TileColor == Paint && tile.WallColor == WallPaint
                && tile.IsHalfBlock == (Shape == 1) && tile.Slope == Slope
                && tile.LiquidAmount == Liquid && (Liquid == 0 || tile.LiquidType == LiquidKind)
                && tile.RedWire == ((State & 8) != 0) && tile.BlueWire == ((State & 16) != 0)
                && tile.GreenWire == ((State & 32) != 0) && tile.HasActuator == ((State & 64) != 0)
                && tile.IsActuated == ((State & 128) != 0) && tile.YellowWire == ((State & 256) != 0);
        }

        internal readonly record struct NamedObject(int X, int Y, string Text);
        internal int Width { get; }
        internal int Height { get; }
        internal Cell[] Cells { get; }
        internal NamedObject[] Chests { get; }
        internal NamedObject[] Signs { get; }

        private TrainingDimensionSchematic(int width, int height, Cell[] cells, NamedObject[] chests, NamedObject[] signs)
        {
            Width = width;
            Height = height;
            Cells = cells;
            Chests = chests;
            Signs = signs;
        }

        internal static TrainingDimensionSchematic Decode(string data)
        {
            using var bytes = new MemoryStream(Convert.FromBase64String(data));
            using var gzip = new GZipStream(bytes, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            if (reader.ReadInt32() != 1) throw new InvalidDataException("Unsupported training schematic data.");
            int width = reader.ReadInt32(), height = reader.ReadInt32();
            if (width <= 0 || height <= 0 || width > 2400 || height > 800)
                throw new InvalidDataException("Invalid training schematic dimensions.");
            var cells = new Cell[width * height];
            for (int i = 0; i < cells.Length; i++)
                cells[i] = new Cell(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadUInt16(),
                    reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadUInt16(), (char)reader.ReadByte());
            NamedObject[] Objects()
            {
                int count = reader.ReadInt32();
                if (count < 0 || count > cells.Length) throw new InvalidDataException("Invalid schematic object count.");
                var objects = new NamedObject[count];
                for (int i = 0; i < count; i++)
                    objects[i] = new NamedObject(reader.ReadInt32(), reader.ReadInt32(), reader.ReadString());
                return objects;
            }
            return new TrainingDimensionSchematic(width, height, cells, Objects(), Objects());
        }

        internal void Place(int left, int top)
        {
            for (int i = 0; i < Cells.Length; i++) Cells[i].Apply(Main.tile[left + i % Width, top + i / Width]);
            RegisterObjects(left, top, null);
            FrameTerrain(left, top, null);
        }

        private void RegisterObjects(int left, int top, bool[] changed)
        {
            foreach (NamedObject entry in Chests)
            {
                int index = entry.Y * Width + entry.X;
                if (changed != null && !changed[index]) continue;
                int x = left + entry.X, y = top + entry.Y;
                Tile tile = Main.tile[x, y];
                if (!tile.HasTile || (tile.TileType != TileID.Containers && tile.TileType != TileID.Containers2
                    && tile.TileType != TileID.Dressers)) continue;
                // Existing chest identities and contents survive material restoration.
                if (Chest.FindChest(x, y) >= 0) continue;
                int chest = Chest.CreateChest(x, y);
                if (chest >= 0) Main.chest[chest].name = entry.Text;
            }
            foreach (NamedObject entry in Signs)
            {
                int index = entry.Y * Width + entry.X;
                if (changed != null && !changed[index]) continue;
                int sign = Sign.ReadSign(left + entry.X, top + entry.Y);
                if (sign >= 0 && string.IsNullOrEmpty(Main.sign[sign].text)) Main.sign[sign].text = entry.Text;
            }
        }

        private void FrameTerrain(int left, int top, bool[] changed)
        {
            for (int i = 0; i < Cells.Length; i++)
            {
                if (changed != null && !changed[i]) continue;
                Cell cell = Cells[i];
                if (cell.Type >= 0 && !cell.Framed)
                {
                    Tile tile = Main.tile[left + i % Width, top + i / Width];
                    // A negative previous frame asks the native terrain framer
                    // to derive this cell without recursively validating nearby
                    // furniture. That recursion otherwise loses noBreak=true.
                    tile.TileFrameX = -1;
                    tile.TileFrameY = -1;
                    WorldGen.TileFrame(left + i % Width, top + i / Width, true, true);
                }
            }
        }

        internal int RestoreLegacy(int left, int top)
        {
            Cell[] previous = LegacyCells();
            var changed = new bool[Cells.Length];
            for (int i = 0; i < Cells.Length; i++)
                changed[i] = MatchesLegacy(previous[i], Main.tile[left + i % Width, top + i / Width]);

            // Restore a furniture object only when all its connected source cells
            // remain unchanged. A player's edit must never leave half an object.
            var visited = new bool[Cells.Length];
            var group = new List<int>();
            var pending = new Queue<int>();
            for (int i = 0; i < Cells.Length; i++)
            {
                if (visited[i] || Cells[i].Type < 0 || !Cells[i].Framed || Cells[i].Type == TileID.Platforms) continue;
                group.Clear();
                pending.Enqueue(i);
                visited[i] = true;
                bool canRestore = true;
                while (pending.Count > 0)
                {
                    int current = pending.Dequeue();
                    group.Add(current);
                    canRestore &= changed[current];
                    int x = current % Width, y = current / Width;
                    void Visit(int next)
                    {
                        if (visited[next] || Cells[next].Type != Cells[i].Type || !Cells[next].Framed) return;
                        visited[next] = true;
                        pending.Enqueue(next);
                    }
                    if (x > 0) Visit(current - 1);
                    if (x + 1 < Width) Visit(current + 1);
                    if (y > 0) Visit(current - Width);
                    if (y + 1 < Height) Visit(current + Width);
                }
                if (!canRestore) foreach (int cell in group) changed[cell] = false;
            }

            int restored = 0;
            for (int i = 0; i < Cells.Length; i++)
            {
                if (!changed[i]) continue;
                Tile tile = Main.tile[left + i % Width, top + i / Width];
                if (Cells[i].Matches(tile)) { changed[i] = false; continue; }
                Cells[i].Apply(tile);
                restored++;
            }
            RegisterObjects(left, top, changed);
            FrameTerrain(left, top, changed);
            return restored;
        }

        internal Cell[] LegacyCells()
        {
            var legacy = new Cell[Cells.Length];
            int platformStyle = ItemStyle(ItemID.PearlwoodPlatform);
            for (int i = 0; i < Cells.Length; i++)
            {
                char symbol = Cells[i].Legacy;
                short type = -1, frameX = 0, frameY = 0;
                ushort state = 0;
                if (symbol is '#' or ',' or '/' or '\\' or '^' or 'v')
                {
                    type = (short)TileID.Pearlwood;
                    state = symbol switch { ',' => 1, '/' => 3, '\\' => 2, '^' => 5, 'v' => 4, _ => 0 };
                }
                else if (symbol is '=' or '<' or '>')
                {
                    type = (short)TileID.Platforms;
                    frameY = (short)(platformStyle * 18);
                    state = symbol == '>' ? (ushort)3 : symbol == '<' ? (ushort)2 : (ushort)0;
                }
                legacy[i] = new Cell(type, frameX, frameY, symbol != ' ' ? WallID.Pearlwood : (ushort)0,
                    0, 0, 0, 0, state, symbol);
            }
            for (int i = 0; i < Cells.Length; i++)
            {
                int x = i % Width, y = i / Width;
                char symbol = Cells[i].Legacy;
                void Object(int width, int height, int type, int style, int frameWidth)
                {
                    for (int dy = 0; dy < height && y + dy < Height; dy++)
                    for (int dx = 0; dx < width && x + dx < Width; dx++)
                    {
                        int target = i + dy * Width + dx;
                        legacy[target] = legacy[target] with
                        {
                            Type = (short)type,
                            FrameX = (short)(type == TileID.ClosedDoor ? (style / 36) * 54 : style * frameWidth + dx * 18),
                            FrameY = (short)((type == TileID.ClosedDoor ? (style % 36) * 54 : 0) + dy * 18),
                            State = 512
                        };
                    }
                }
                if (symbol == 'D' && (y == 0 || Cells[i - Width].Legacy != 'D'))
                    Object(1, 3, TileID.ClosedDoor, ItemStyle(ItemID.PearlwoodDoor), 54);
                else if (symbol == 'C') Object(2, 2, TileID.Containers, ItemStyle(ItemID.PearlwoodChest), 36);
                else if (symbol == 'B') Object(3, 4, TileID.Bookcases, ItemStyle(ItemID.PearlwoodBookcase), 54);
                else if (symbol == 'M') Object(2, 2, TileID.MusicBoxes, ItemStyle(ItemID.MusicBoxOverworldDay), 36);
                else if (symbol == '!') legacy[i] = legacy[i] with { Type = (short)TileID.Torches };
            }
            return legacy;
        }

        private static bool MatchesLegacy(Cell expected, Tile tile)
        {
            if (expected.Type == TileID.ClosedDoor)
                return (expected with { State = 0 }).Matches(tile)
                    && tile.TileFrameY == expected.FrameY && tile.TileFrameX / 54 == expected.FrameX / 54;
            if (expected.Type == TileID.Platforms)
                return expected.Matches(tile) && tile.TileFrameY == expected.FrameY;
            if (expected.Type == TileID.Torches)
                return expected.Matches(tile) && tile.TileFrameY == 0;
            return expected.Matches(tile);
        }

        private static int ItemStyle(int type)
        {
            var item = new Item();
            item.SetDefaults(type);
            return item.placeStyle;
        }
    }
}

