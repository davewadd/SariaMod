using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class TrainingDimensionRuntimeTests
{
    private readonly record struct ExpandedTileState(bool HasTile, ushort Type, short FrameX, short FrameY,
        ushort Wall, byte Paint, byte WallPaint, byte Liquid, int LiquidKind, SlopeType Slope, bool Half,
        bool Red, bool Blue, bool Green, bool Yellow, bool Actuator, bool Inactive)
    {
        internal static ExpandedTileState Read(Tile tile) => new ExpandedTileState(tile.HasTile, tile.TileType,
            tile.TileFrameX, tile.TileFrameY, tile.WallType, tile.TileColor, tile.WallColor, tile.LiquidAmount,
            tile.LiquidType, tile.Slope, tile.IsHalfBlock, tile.RedWire, tile.BlueWire, tile.GreenWire,
            tile.YellowWire, tile.HasActuator, tile.IsActuated);

        internal void Apply(Tile tile)
        {
            tile.ClearEverything();
            tile.HasTile = HasTile; tile.TileType = Type; tile.TileFrameX = FrameX; tile.TileFrameY = FrameY;
            tile.WallType = Wall; tile.TileColor = Paint; tile.WallColor = WallPaint;
            tile.LiquidAmount = Liquid; tile.LiquidType = LiquidKind; tile.Slope = Slope; tile.IsHalfBlock = Half;
            tile.RedWire = Red; tile.BlueWire = Blue; tile.GreenWire = Green; tile.YellowWire = Yellow;
            tile.HasActuator = Actuator; tile.IsActuated = Inactive;
        }
    }

    private static ExpandedTileState[] CaptureExpandedArea(Rectangle area)
    {
        var cells = new ExpandedTileState[area.Width * area.Height];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = ExpandedTileState.Read(GameMain.tile[area.Left + i % area.Width, area.Top + i / area.Width]);
        return cells;
    }

    private static void RestoreExpandedArea(Rectangle area, ExpandedTileState[] cells)
    {
        for (int i = 0; i < cells.Length; i++)
            cells[i].Apply(GameMain.tile[area.Left + i % area.Width, area.Top + i / area.Width]);
    }

    private static void CheckHouseTeleporter()
    {
        var house = (Point)Feature("TrainingDimensionCourse").GetField("HouseTeleporter", All).GetValue(null);
        var castle = (Point)Feature("TrainingDimensionCourse").GetField("CastleTeleporter", All).GetValue(null);
        Check(Enumerable.Range(-1, 3).All(dx => GameMain.tile[house.X + dx, house.Y].HasTile
            && GameMain.tile[house.X + dx, house.Y].TileType == TileID.Teleporter
            && GameMain.tile[house.X + dx, house.Y].TileFrameX == (dx + 1) * 18)
            && GameMain.tile[house.X, house.Y - 1].TileType == TileID.Switches && GameMain.tile[house.X, house.Y - 1].YellowWire,
            "starting house has a teleporter pad with a wired switch above it");
        var seen = new HashSet<Point> { house };
        var pending = new Queue<Point>(seen);
        while (pending.Count > 0)
        {
            Point cell = pending.Dequeue();
            foreach (Point next in new[] { new Point(cell.X + 1, cell.Y), new Point(cell.X - 1, cell.Y),
                new Point(cell.X, cell.Y + 1), new Point(cell.X, cell.Y - 1) })
                if (next.X >= 0 && next.Y >= 0 && next.X < GameMain.maxTilesX && next.Y < GameMain.maxTilesY
                    && GameMain.tile[next.X, next.Y].YellowWire && seen.Add(next)) pending.Enqueue(next);
        }
        var pads = seen.Where(cell => GameMain.tile[cell.X, cell.Y].HasTile && GameMain.tile[cell.X, cell.Y].TileType == TileID.Teleporter)
            .Select(cell => cell.X - GameMain.tile[cell.X, cell.Y].TileFrameX / 18 % 3 + cell.Y * 10000).Distinct().Count();
        Check(seen.Contains(castle) && pads == 2, "house pad shares one yellow circuit with the castle pad and no other teleporter");
        var castleArea = new Rectangle(1200, 120, 979, 265);
        var triggered = seen.Where(cell => !castleArea.Contains(cell) && GameMain.tile[cell.X, cell.Y].HasTile
            && !(cell.Y == house.Y && Math.Abs(cell.X - house.X) <= 1) && cell != new Point(house.X, house.Y - 1)
            && (!GameMain.tileSolid[GameMain.tile[cell.X, cell.Y].TileType] || GameMain.tileFrameImportant[GameMain.tile[cell.X, cell.Y].TileType]))
            .ToList();
        foreach (Point cell in triggered.Take(10))
            Console.WriteLine($"Fixture: link wire crosses type {GameMain.tile[cell.X, cell.Y].TileType} at {cell.X},{cell.Y}");
        Check(triggered.Count == 0 && seen.All(cell => !GameMain.tile[cell.X, cell.Y].HasActuator),
            "the new link wire only crosses open space and plain blocks, so flipping it triggers nothing else");
        Console.WriteLine($"Fixture: house teleporter circuit has {seen.Count} wire cells");
    }

    private static void CheckExpandedCourse()
    {
        Check(CourseWidth == 4200 && CourseHeight == 800, "expanded course retains its height and grows to 4200 tiles wide");
        Check(Enumerable.Range(2320, 320).All(x => GameMain.tile[x, 230].HasTile
            && GameMain.tile[x, 230].TileType == TileID.Pearlwood && !GameMain.tile[x, 228].HasTile),
            "long runway provides 320 continuous tiles with clear approach space");
        foreach (var step in new (int Left, int Right, int Floor)[] { (2640, 2675, 230), (2676, 2703, 229),
            (2704, 2731, 227), (2732, 2759, 224), (2760, 2787, 220), (2788, 2811, 230) })
            Check(Enumerable.Range(step.Left, step.Right - step.Left + 1).All(x =>
                GameMain.tile[x, step.Floor].HasTile && !GameMain.tile[x, step.Floor - 1].HasTile),
                "stepped hill has a broad supported shelf at " + step.Left);
        foreach (var gap in new (int Left, int Width, int Floor)[] { (2861, 8, 238), (2925, 24, 254), (3001, 40, 274) })
        {
            bool empty = true;
            for (int x = gap.Left; x < gap.Left + gap.Width; x++)
            for (int y = 230; y < gap.Floor; y++) empty &= !GameMain.tile[x, y].HasTile;
            Check(empty && Enumerable.Range(gap.Left, gap.Width).All(x => GameMain.tile[x, gap.Floor].HasTile)
                && GameMain.tile[gap.Left - 1, 230].HasTile && GameMain.tile[gap.Left + gap.Width, 230].HasTile,
                $"gap offers a real {gap.Width}-tile opening and {gap.Floor - 230}-tile drop with supported approaches");
        }
        Check(GameMain.tile[3270, 218].HasTile && GameMain.tile[3275, 218].HasTile
            && !GameMain.tile[3269, 218].HasTile && !GameMain.tile[3276, 218].HasTile
            && Enumerable.Range(3114, 298).All(x => GameMain.tile[x, 288].HasTile),
            "narrow elevated ledge has six tiles of support and a continuous catch floor below");
        Check(Enumerable.Range(779, 51).All(x => GameMain.tile[x, 230].HasTile
            && GameMain.tile[x, 230].TileType == TileID.Pearlwood
            && Enumerable.Range(232, 11).All(y => !GameMain.tile[x, y].HasTile && GameMain.tile[x, y].LiquidAmount == 0)),
            "fresh course replaces the artificial Pearlwood pool with a dry connector");
        Check(!(bool)Call("TrainingDimensionCourseSafety", "OutsideCourse", new Vector2(3850 * 16, 230 * 16))
            && (bool)Call("TrainingDimensionCourseSafety", "OutsideCourse", new Vector2(4041 * 16, 230 * 16))
            && (bool)Call("TrainingDimensionCourseSafety", "OutsideCourse", new Vector2(3350 * 16, 407 * 16)),
            "course recovery accepts the new wing and still catches travel beyond its outer limits");
        CheckOasisFidelity();
        CheckLegacyPoolPreservation();
        CheckExpandedAreaPreservation();
    }

    private static void CheckOasisFidelity()
    {
        object data = Schematic("Oasis");
        int width = SchematicProperty<int>(data, "Width"), height = SchematicProperty<int>(data, "Height");
        Array cells = SchematicProperty<Array>(data, "Cells");
        int errors = 0, water = 0;
        var types = new HashSet<short>();
        for (int i = 0; i < cells.Length; i++)
        {
            object cell = cells.GetValue(i);
            Tile tile = GameMain.tile[3470 + i % width, 205 + i / width];
            short type = SchematicProperty<short>(cell, "Type");
            if (type >= 0) types.Add(type);
            if (SchematicProperty<byte>(cell, "Liquid") != 0) water++;
            if (!(bool)SchematicCall(cell, "Matches", tile))
            {
                if (errors < 12) Console.WriteLine($"OASIS CELL: {3470 + i % width},{205 + i / width} expected={type} actual={(tile.HasTile ? tile.TileType : -1)} water={tile.LiquidAmount}");
                errors++;
            }
        }
        Check(width == 87 && height == 44 && water == 370 && types.Count == 6 && !types.Contains((short)TileID.Pearlwood),
            "saved Oasis contributes its complete natural terrain, palms, plants and 370 water cells");
        Check(errors == 0, "placed Oasis preserves every source tile, frame, wall, slope, wire and liquid field");
        Check(Enumerable.Range(3470, width).All(x => GameMain.tile[x, 249].HasTile
            && GameMain.tile[x, 249].TileType == TileID.Sandstone),
            "original Oasis sand has a solid foundation before native framing or liquid updates");
        Check(GameMain.tile[3487, 234].LiquidAmount == 255 && GameMain.tile[3510, 240].LiquidAmount == 255
            && !GameMain.tile[3550, 230].HasTile && GameMain.tile[3550, 232].HasTile,
            "swimming objectives cover shallow water, deep water and a supported clear exit bank");
        CheckOasisSourceBytes(data);
    }

    private static void CheckOasisSourceBytes(object data)
    {
        string source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "My Games", "Terraria", "Schematics", "Oasis.TEditSch");
        if (!File.Exists(source)) { Console.WriteLine("Original Oasis source comparison unavailable on this machine."); return; }
        using var sha = SHA256.Create();
        string hash = (string)Feature("TrainingDimensionOasisLayout").GetField("SourceSha256", All).GetRawConstantValue();
        Check(Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(source))) == hash,
            "Oasis import identifies the exact saved user schematic");
        using var reader = new BinaryReader(File.OpenRead(source));
        string name = reader.ReadString();
        int version = reader.ReadInt32();
        Check(version == 10279, "Oasis source uses native V4 embedded framing metadata");
        int frameCount = reader.ReadInt16();
        byte[] frames = reader.ReadBytes((frameCount + 7) / 8);
        int width = reader.ReadInt32(), height = reader.ReadInt32();
        Array cells = SchematicProperty<Array>(data, "Cells");
        int errors = 0, compared = 0;
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height; y++)
        {
            byte first = reader.ReadByte();
            byte second = (first & 1) != 0 ? reader.ReadByte() : (byte)0;
            byte third = (second & 1) != 0 ? reader.ReadByte() : (byte)0;
            byte fourth = (third & 1) != 0 ? reader.ReadByte() : (byte)0;
            short type = -1, frameX = 0, frameY = 0;
            byte paint = 0, wallPaint = 0, liquid = 0;
            ushort wall = 0;
            bool framed = false;
            if ((first & 2) != 0)
            {
                type = reader.ReadByte();
                if ((first & 32) != 0) type |= (short)(reader.ReadByte() << 8);
                framed = type < frameCount && (frames[type / 8] & 1 << (type % 8)) != 0;
                if (framed) { frameX = reader.ReadInt16(); frameY = reader.ReadInt16(); }
                if ((third & 8) != 0) paint = reader.ReadByte();
            }
            if ((first & 4) != 0) { wall = reader.ReadByte(); if ((third & 16) != 0) wallPaint = reader.ReadByte(); }
            int liquidKind = (first >> 3) & 3;
            if (liquidKind != 0) liquid = reader.ReadByte();
            if ((third & 64) != 0) wall |= (ushort)(reader.ReadByte() << 8);
            int repeat = (first >> 6) switch { 0 => 0, 1 => reader.ReadByte(), _ => reader.ReadInt16() };
            for (int row = y; row <= y + repeat; row++)
            {
                object cell = cells.GetValue(row * width + x);
                ushort state = SchematicProperty<ushort>(cell, "State");
                bool same = SchematicProperty<short>(cell, "Type") == type
                    && SchematicProperty<short>(cell, "FrameX") == frameX && SchematicProperty<short>(cell, "FrameY") == frameY
                    && SchematicProperty<ushort>(cell, "Wall") == wall && SchematicProperty<byte>(cell, "Paint") == paint
                    && SchematicProperty<byte>(cell, "WallPaint") == wallPaint && SchematicProperty<byte>(cell, "Liquid") == liquid
                    && (liquid == 0 || SchematicProperty<byte>(cell, "LiquidKind") == liquidKind - 1)
                    && SchematicProperty<int>(cell, "Shape") == ((second >> 4) & 7)
                    && SchematicProperty<bool>(cell, "Framed") == framed
                    && ((state & 8) != 0) == ((second & 2) != 0) && ((state & 16) != 0) == ((second & 4) != 0)
                    && ((state & 32) != 0) == ((second & 8) != 0) && ((state & 64) != 0) == ((third & 2) != 0)
                    && ((state & 128) != 0) == ((third & 4) != 0) && ((state & 256) != 0) == ((third & 32) != 0)
                    && (fourth & 30) == 0 && (third & 128) == 0;
                if (!same) errors++;
                compared++;
            }
            y += repeat;
        }
        Check(errors == 0 && compared == width * height, "Oasis export matches every field and repeated tile in the original V4 source");
        short chests = reader.ReadInt16(); reader.ReadInt16();
        Check(chests == 0 && reader.ReadInt16() == 0 && reader.ReadInt32() == 0
            && reader.ReadString() == name && reader.ReadInt32() == 279
            && reader.ReadInt32() == width && reader.ReadInt32() == height && reader.BaseStream.Position == reader.BaseStream.Length,
            "Oasis source footer and empty object tables verify complete binary alignment");
    }

    private static void CheckLegacyPoolPreservation()
    {
        var area = new Rectangle(779, 230, 51, 13);
        ExpandedTileState[] saved = CaptureExpandedArea(area);
        try
        {
            for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++) GameMain.tile[x, y].ClearEverything();
            void OldWood(int left, int top, int width, int height)
            {
                for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                { Tile tile = GameMain.tile[x, y]; tile.HasTile = true; tile.TileType = TileID.Pearlwood; }
            }
            OldWood(779, 230, 2, 12); OldWood(828, 230, 2, 12); OldWood(779, 241, 51, 2);
            OldWood(781, 233, 9, 8); OldWood(790, 236, 9, 5);
            for (int x = 781; x < 828; x++)
            for (int y = 232; y < 241; y++)
                if (!GameMain.tile[x, y].HasTile) GameMain.tile[x, y].LiquidAmount = 255;
            Tile addition = GameMain.tile[790, 231]; addition.HasTile = true; addition.TileType = TileID.GoldBrick;
            GameMain.tile[779, 235].ClearTile();
            GameMain.tile[805, 235].LiquidAmount = 120;
            Tile wired = GameMain.tile[795, 231]; wired.RedWire = true;
            GameMain.tile[806, 235].WallType = WallID.Glass;
            int changed = (int)Call("TrainingDimensionCourse", "RestoreLegacyPoolConnector");
            Check(changed > 400 && GameMain.tile[800, 230].HasTile && GameMain.tile[800, 230].TileType == TileID.Pearlwood
                && !GameMain.tile[810, 242].HasTile && GameMain.tile[810, 235].LiquidAmount == 0,
                "legacy basin migration replaces unchanged floor and water cells with the dry connector");
            Check(GameMain.tile[790, 231].TileType == TileID.GoldBrick && !GameMain.tile[779, 235].HasTile
                && GameMain.tile[805, 235].LiquidAmount == 120 && GameMain.tile[795, 231].RedWire
                && !GameMain.tile[795, 231].HasTile && GameMain.tile[806, 235].WallType == WallID.Glass
                && GameMain.tile[806, 235].LiquidAmount == 255,
                "legacy basin migration preserves added tiles, removed tiles, wires, walls and changed liquid");
            Check((int)Call("TrainingDimensionCourse", "RestoreLegacyPoolConnector") == 0,
                "repeating selective basin migration does not change the result or player edits");
        }
        finally { RestoreExpandedArea(area, saved); }
    }

    private static void CheckExpandedAreaPreservation()
    {
        Rectangle[] areas = (Rectangle[])Feature("TrainingDimensionCourse").GetField("ExpandedAreas", All).GetValue(null);
        Rectangle area = areas[1];
        ExpandedTileState[] saved = CaptureExpandedArea(area);
        int mask = (int)Feature("TrainingDimensionCourse").GetField("AllExpandedAreas", All).GetRawConstantValue();
        int others = mask & ~(1 << 1);
        Type worldType = Feature("TrainingDimensionWorld");
        string[] fields = { "courseVersion", "extensionBuilt", "castleBuilt", "expandedAreasBuilt" };
        object[] oldFields = fields.Select(field => worldType.GetField(field, All).GetValue(null)).ToArray();
        object oldOwner = worldType.GetProperty("Owner", All).GetValue(null);
        bool active = GameMain.LocalPlayer.active;
        try
        {
            for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++) GameMain.tile[x, y].ClearEverything();
            Check((bool)Call("TrainingDimensionCourse", "ExpandedAreaIsEmpty", 1), "cleared future region is available for expansion");
            Tile wired = GameMain.tile[2400, 200]; wired.YellowWire = true;
            Check(!(bool)Call("TrainingDimensionCourse", "ExpandedAreaIsEmpty", 1)
                && (int)Call("TrainingDimensionCourse", "BuildExpandedCourse", others, true) == others
                && GameMain.tile[2400, 200].YellowWire && !GameMain.tile[2500, 230].HasTile,
                "even an isolated player wire prevents construction across its whole expansion region");
            GameMain.tile[2400, 200].ClearEverything();
            Check((int)Call("TrainingDimensionCourse", "BuildExpandedCourse", others, true) == mask
                && GameMain.tile[2500, 230].TileType == TileID.Pearlwood,
                "independent empty expansion region can be added without revisiting completed areas");
            GameMain.tile[2500, 230].ClearTile();
            Call("TrainingDimensionCourse", "BuildExpandedCourse", mask, true);
            Check(!GameMain.tile[2500, 230].HasTile, "completed-region metadata prevents restoring a tile the player removed later");

            for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++) GameMain.tile[x, y].ClearEverything();
            Tile personal = GameMain.tile[2400, 220]; personal.HasTile = true; personal.TileType = TileID.GoldBrick;
            worldType.GetProperty("Owner", All).SetValue(null, Guid.NewGuid());
            worldType.GetField("courseVersion", All).SetValue(null, 3);
            worldType.GetField("extensionBuilt", All).SetValue(null, true);
            worldType.GetField("castleBuilt", All).SetValue(null, true);
            worldType.GetField("expandedAreasBuilt", All).SetValue(null, others);
            GameMain.LocalPlayer.active = false;
            Call("TrainingDimensionWorld", "UpgradeCourse");
            var tag = new TagCompound();
            ((ModSystem)Activator.CreateInstance(worldType)).SaveWorldData(tag);
            Check(GameMain.tile[2400, 220].HasTile && GameMain.tile[2400, 220].TileType == TileID.GoldBrick
                && !GameMain.tile[2500, 230].HasTile && tag.GetInt("courseVersion") == 5
                && tag.GetInt("expandedAreasBuilt") == others,
                "version-3 upgrade preserves a personal build and saves which expansion regions were available");
            GameMain.tile[2400, 220].ClearTile();
            Call("TrainingDimensionWorld", "UpgradeCourse");
            Check(!GameMain.tile[2500, 230].HasTile,
                "subsequent visits do not silently rebuild a region that was deliberately preserved during migration");
        }
        finally
        {
            RestoreExpandedArea(area, saved);
            GameMain.LocalPlayer.active = active;
            worldType.GetProperty("Owner", All).SetValue(null, oldOwner);
            for (int i = 0; i < fields.Length; i++) worldType.GetField(fields[i], All).SetValue(null, oldFields[i]);
        }
    }
}
