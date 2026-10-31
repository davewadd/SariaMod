using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class TrainingDimensionRuntimeTests
{
    private static object Schematic(string name) => Feature("TrainingDimension" + name + "Layout").GetField("Data", All).GetValue(null);
    private static T SchematicProperty<T>(object instance, string name) => (T)instance.GetType().GetProperty(name, All).GetValue(instance);
    private static object SchematicCall(object instance, string method, params object[] args) =>
        instance.GetType().GetMethod(method, All).Invoke(instance, args);

    private static void CheckSchematicFidelityAndMigration()
    {
        foreach (var fixture in new[] { (Name: "Cabin", Left: 940, Top: 145, Tiles: 26, Walls: 10),
            (Name: "Castle", Left: 1200, Top: 120, Tiles: 95, Walls: 36) })
        {
            object data = Schematic(fixture.Name);
            int width = SchematicProperty<int>(data, "Width");
            Array cells = SchematicProperty<Array>(data, "Cells");
            var materials = new HashSet<short>();
            var walls = new HashSet<ushort>();
            int tileErrors = 0, wallErrors = 0, frameErrors = 0, shapeErrors = 0, stateErrors = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                object cell = cells.GetValue(i);
                short type = SchematicProperty<short>(cell, "Type");
                ushort wall = SchematicProperty<ushort>(cell, "Wall");
                Tile tile = GameMain.tile[fixture.Left + i % width, fixture.Top + i / width];
                if (type >= 0)
                {
                    materials.Add(type);
                    if (!tile.HasTile || tile.TileType != type)
                    {
                        if (tileErrors < 16) Console.WriteLine($"IMPORT TILE: {fixture.Name} {fixture.Left + i % width},{fixture.Top + i / width} expected={type} actual={(tile.HasTile ? tile.TileType : -1)} sourceFrame={SchematicProperty<short>(cell, "FrameX")}/{SchematicProperty<short>(cell, "FrameY")}");
                        tileErrors++;
                    }
                    else
                    {
                        if (SchematicProperty<bool>(cell, "Framed")
                            && (tile.TileFrameX != SchematicProperty<short>(cell, "FrameX")
                                || tile.TileFrameY != SchematicProperty<short>(cell, "FrameY")))
                        {
                            if (frameErrors < 16) Console.WriteLine($"IMPORT FRAME: {fixture.Name} {fixture.Left + i % width},{fixture.Top + i / width} type={type} expected={SchematicProperty<short>(cell, "FrameX")}/{SchematicProperty<short>(cell, "FrameY")} actual={tile.TileFrameX}/{tile.TileFrameY}");
                            frameErrors++;
                        }
                        if (tile.Slope != SchematicProperty<SlopeType>(cell, "Slope")
                            || tile.IsHalfBlock != (SchematicProperty<int>(cell, "Shape") == 1)) shapeErrors++;
                        ushort state = SchematicProperty<ushort>(cell, "State");
                        if (tile.IsActuated != ((state & 128) != 0) || tile.HasActuator != ((state & 64) != 0)
                            || tile.TileColor != SchematicProperty<byte>(cell, "Paint")) stateErrors++;
                    }
                }
                if (wall != 0) walls.Add(wall);
                if (tile.WallType != wall || tile.WallColor != SchematicProperty<byte>(cell, "WallPaint")) wallErrors++;
            }
            Console.WriteLine($"{fixture.Name} import: tileErrors={tileErrors}, wallErrors={wallErrors}, frameErrors={frameErrors}, shapeErrors={shapeErrors}, stateErrors={stateErrors}");
            Check(materials.Count == fixture.Tiles && walls.Count == fixture.Walls,
                fixture.Name + " retains every original tile and wall material");
            Check(tileErrors + wallErrors + frameErrors + shapeErrors + stateErrors == 0,
                fixture.Name + " preserves native tiles, walls, furniture frames, paint, slopes and actuation");
            Array chests = SchematicProperty<Array>(data, "Chests");
            Check(chests.Cast<object>().All(chest => Chest.FindChest(fixture.Left + SchematicProperty<int>(chest, "X"),
                    fixture.Top + SchematicProperty<int>(chest, "Y")) >= 0),
                fixture.Name + " registers storage for every original chest and dresser");
            CheckOriginalSchematicBytes(fixture.Name, data);
        }
        CheckCourseFurniturePlacement();
        CheckLegacySchematicMigration();
        CheckSchematicUpgradeBackup();
        CheckCourseSectionGeometry();
        CheckScriptedEncounterEnvironment();
    }

    private static void CheckCourseFurniturePlacement()
    {
        Check(GameMain.tile[1375, 260].HasTile && GameMain.tile[1375, 260].TileType == TileID.MusicBoxes
            && GameMain.tile[1376, 261].HasTile && GameMain.tile[1376, 261].TileType == TileID.MusicBoxes,
            "castle music objective has a complete music box in empty supported space");
        Tile original = GameMain.tile[1390, 260];
        ushort type = original.TileType;
        short frameX = original.TileFrameX, frameY = original.TileFrameY;
        bool placed = (bool)Call("TrainingDimensionCourse", "PlaceCourseFurniture", 1390, 261, (int)TileID.MusicBoxes, 0);
        Tile retained = GameMain.tile[1390, 260];
        Check(!placed && retained.HasTile && retained.TileType == type
            && retained.TileFrameX == frameX && retained.TileFrameY == frameY,
            "blocked extra furniture placement leaves original castle furniture intact");
        Type world = Feature("TrainingDimensionWorld");
        object owner = world.GetProperty("Owner", All).GetValue(null);
        object version = world.GetField("courseVersion", All).GetValue(null);
        object extension = world.GetField("extensionBuilt", All).GetValue(null);
        object castle = world.GetField("castleBuilt", All).GetValue(null);
        try
        {
            for (int x = 1375; x <= 1376; x++)
            for (int y = 260; y <= 261; y++) GameMain.tile[x, y].ClearTile();
            world.GetProperty("Owner", All).SetValue(null, Guid.NewGuid());
            world.GetField("courseVersion", All).SetValue(null, 2);
            world.GetField("extensionBuilt", All).SetValue(null, true);
            world.GetField("castleBuilt", All).SetValue(null, true);
            Call("TrainingDimensionWorld", "UpgradeCourse");
            Check(GameMain.tile[1375, 260].HasTile && GameMain.tile[1375, 260].TileType == TileID.MusicBoxes
                && GameMain.tile[1376, 261].HasTile && GameMain.tile[1376, 261].TileType == TileID.MusicBoxes,
                "upgrading an existing castle adds the relocated music objective in empty space");
        }
        finally
        {
            world.GetProperty("Owner", All).SetValue(null, owner);
            world.GetField("courseVersion", All).SetValue(null, version);
            world.GetField("extensionBuilt", All).SetValue(null, extension);
            world.GetField("castleBuilt", All).SetValue(null, castle);
        }
    }

    private static void CheckOriginalSchematicBytes(string name, object data)
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Terraria", "Schematics");
        string source = Path.Combine(directory, name == "Cabin" ? "Tall cabin.TEditSch" : "Castle Bigger.TEditSch");
        string versions = @"C:\Users\david\Downloads\TerrariaStuff and Mods\Tedit\Terraria-Map-Editor-4.15.0\Terraria-Map-Editor-4.15.0\TEdit_main\TEdit_main\TerrariaVersionTileData.json";
        if (!File.Exists(source) || !File.Exists(versions))
        {
            Console.WriteLine("Original schematic source comparison unavailable on this machine: " + name);
            return;
        }
        string expectedHash = (string)Feature("TrainingDimension" + name + "Layout").GetField("SourceSha256", All).GetRawConstantValue();
        using var sha = SHA256.Create();
        Check(Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(source))) == expectedHash,
            name + " generated data identifies the exact user schematic");
        using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(versions));
        var framed = metadata.RootElement.GetProperty("saveVersions").GetProperty("192").GetProperty("framedTileIds")
            .EnumerateArray().Select(value => value.GetInt32()).ToHashSet();
        using var reader = new BinaryReader(File.OpenRead(source));
        reader.ReadString();
        Check(reader.ReadInt32() == 192, name + " source uses the historical version-192 framing table");
        int width = reader.ReadInt32(), height = reader.ReadInt32();
        Array cells = SchematicProperty<Array>(data, "Cells");
        int errors = 0, compared = 0;
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height; y++)
        {
            byte first = reader.ReadByte();
            byte second = (first & 1) != 0 ? reader.ReadByte() : (byte)0;
            byte third = (second & 1) != 0 ? reader.ReadByte() : (byte)0;
            int type = -1; short frameX = 0, frameY = 0;
            byte paint = 0, wallPaint = 0, wall = 0, liquid = 0;
            if ((first & 2) != 0)
            {
                type = reader.ReadByte();
                if ((first & 32) != 0) type |= reader.ReadByte() << 8;
                if (framed.Contains(type)) { frameX = reader.ReadInt16(); frameY = reader.ReadInt16(); }
                if ((third & 8) != 0) paint = reader.ReadByte();
            }
            if ((first & 4) != 0) { wall = reader.ReadByte(); if ((third & 16) != 0) wallPaint = reader.ReadByte(); }
            int liquidCode = (first & 24) >> 3;
            if (liquidCode != 0) liquid = reader.ReadByte();
            int repeat = (first >> 6) switch { 0 => 0, 1 => reader.ReadByte(), _ => reader.ReadInt16() };
            for (int repeatY = y; repeatY <= y + repeat; repeatY++)
            {
                object cell = cells.GetValue(repeatY * width + x);
                ushort state = SchematicProperty<ushort>(cell, "State");
                bool same = SchematicProperty<short>(cell, "Type") == type
                    && SchematicProperty<short>(cell, "FrameX") == frameX && SchematicProperty<short>(cell, "FrameY") == frameY
                    && SchematicProperty<ushort>(cell, "Wall") == wall
                    && SchematicProperty<byte>(cell, "Paint") == paint && SchematicProperty<byte>(cell, "WallPaint") == wallPaint
                    && SchematicProperty<byte>(cell, "Liquid") == liquid
                    && (liquid == 0 || SchematicProperty<byte>(cell, "LiquidKind") == liquidCode - 1)
                    && SchematicProperty<int>(cell, "Shape") == ((second >> 4) & 7)
                    && ((state & 8) != 0) == ((second & 2) != 0) && ((state & 16) != 0) == ((second & 4) != 0)
                    && ((state & 32) != 0) == ((second & 8) != 0) && ((state & 64) != 0) == ((third & 2) != 0)
                    && ((state & 128) != 0) == ((third & 4) != 0) && ((state & 256) != 0) == ((third & 32) != 0);
                if (!same) errors++;
                compared++;
            }
            y += repeat;
        }
        Check(errors == 0 && compared == width * height,
            name + " exported cells match every original source field and repeated tile");
    }

    private static void CheckLegacySchematicMigration()
    {
        object data = Schematic("Cabin");
        int width = SchematicProperty<int>(data, "Width"), height = SchematicProperty<int>(data, "Height");
        Array source = SchematicProperty<Array>(data, "Cells");
        Array legacy = (Array)SchematicCall(data, "LegacyCells");
        const int left = 40, top = 500;
        var newChestSlots = new List<int>();
        try
        {
            PlaceNativeLegacySchematic(source, width, height, left, top);
            int markerIndex = Enumerable.Range(0, source.Length).First(i => SchematicProperty<char>(source.GetValue(i), "Legacy") == '#');
            int emptyIndex = Enumerable.Range(0, source.Length).First(i => SchematicProperty<char>(source.GetValue(i), "Legacy") == ' ');
            Tile marker = GameMain.tile[left + markerIndex % width, top + markerIndex / width];
            marker.TileType = TileID.GoldBrick; marker.RedWire = true; marker.TileColor = 7; marker.WallType = WallID.Glass;
            Tile addition = GameMain.tile[left + emptyIndex % width, top + emptyIndex / width];
            addition.HasTile = true; addition.TileType = TileID.SilverBrick;
            int removedIndex = Enumerable.Range(markerIndex + 1, source.Length - markerIndex - 1)
                .First(i => SchematicProperty<char>(source.GetValue(i), "Legacy") == '#');
            Tile removed = GameMain.tile[left + removedIndex % width, top + removedIndex / width];
            removed.ClearTile();
            int furnitureIndex = Enumerable.Range(0, source.Length - width).First(i =>
                SchematicProperty<short>(source.GetValue(i), "Type") == TileID.Chairs
                && SchematicProperty<short>(source.GetValue(i + width), "Type") == TileID.Chairs
                && SchematicProperty<short>(legacy.GetValue(i), "Type") == -1);
            Tile changedFurniture = GameMain.tile[left + furnitureIndex % width, top + furnitureIndex / width];
            changedFurniture.HasTile = true; changedFurniture.TileType = TileID.GoldBrick;
            int chestIndex = Enumerable.Range(0, source.Length).First(i => SchematicProperty<char>(source.GetValue(i), "Legacy") == 'C');
            int chestSlot = Chest.FindChest(left + chestIndex % width, top + chestIndex / width);
            if (chestSlot < 0) chestSlot = Chest.CreateChest(left + chestIndex % width, top + chestIndex / width);
            newChestSlots.Add(chestSlot);
            MainChest(chestSlot).name = "Player storage";
            MainChest(chestSlot).item[0].SetDefaults(ItemID.Diamond);
            MainChest(chestSlot).item[0].stack = 17;
            int restore = (int)SchematicCall(data, "RestoreLegacy", left, top);
            Check(restore > 500, "legacy import migration restores original content in place");
            Check(marker.TileType == TileID.GoldBrick && marker.RedWire && marker.TileColor == 7 && marker.WallType == WallID.Glass,
                "migration preserves player material, wiring, paint and wall edits");
            Check(addition.HasTile && addition.TileType == TileID.SilverBrick,
                "migration preserves player construction in originally empty schematic cells");
            Check(!removed.HasTile, "migration preserves blocks removed by the player");
            Check(changedFurniture.TileType == TileID.GoldBrick
                && (bool)SchematicCall(legacy.GetValue(furnitureIndex + width), "Matches",
                    GameMain.tile[left + furnitureIndex % width, top + furnitureIndex / width + 1]),
                "one player edit protects the whole original furniture object from partial restoration");
            Check(Chest.FindChest(left + chestIndex % width, top + chestIndex / width) == chestSlot
                && MainChest(chestSlot).name == "Player storage" && MainChest(chestSlot).item[0].type == ItemID.Diamond
                && MainChest(chestSlot).item[0].stack == 17, "restoring chest furniture keeps player storage identities and contents");
            Check((int)SchematicCall(data, "RestoreLegacy", left, top) == 0, "schematic migration is idempotent");
        }
        finally
        {
            for (int x = left; x < left + width; x++)
            for (int y = top; y < top + height; y++) GameMain.tile[x, y].ClearEverything();
            for (int i = 0; i < GameMain.chest.Length; i++)
                if (GameMain.chest[i] is Chest chest && chest.x >= left && chest.x < left + width && chest.y >= top && chest.y < top + height)
                    GameMain.chest[i] = null;
        }
        static Chest MainChest(int index) => GameMain.chest[index];
    }

    private static void PlaceNativeLegacySchematic(Array cells, int width, int height, int left, int top)
    {
        int Style(int item) { var value = new Item(); value.SetDefaults(item); return value.placeStyle; }
        char Symbol(int x, int y) => SchematicProperty<char>(cells.GetValue(y * width + x), "Legacy");
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            char symbol = Symbol(x, y);
            Tile tile = GameMain.tile[left + x, top + y];
            tile.ClearEverything();
            if (symbol != ' ') tile.WallType = WallID.Pearlwood;
            if (symbol is '#' or ',' or '/' or '\\' or '^' or 'v')
            {
                tile.HasTile = true; tile.TileType = TileID.Pearlwood; tile.IsHalfBlock = symbol == ',';
                tile.Slope = symbol switch { '/' => SlopeType.SlopeDownRight, '\\' => SlopeType.SlopeDownLeft,
                    '^' => SlopeType.SlopeUpRight, 'v' => SlopeType.SlopeUpLeft, _ => SlopeType.Solid };
            }
            else if (symbol is '=' or '<' or '>')
            {
                WorldGen.PlaceTile(left + x, top + y, TileID.Platforms, true, true, -1, Style(ItemID.PearlwoodPlatform));
                tile.Slope = symbol == '>' ? SlopeType.SlopeDownRight : symbol == '<' ? SlopeType.SlopeDownLeft : SlopeType.Solid;
            }
        }
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            char symbol = Symbol(x, y);
            if (symbol == 'D' && (y + 1 == height || Symbol(x, y + 1) != 'D'))
            {
                for (int row = y - 2; row <= y; row++) GameMain.tile[left + x, top + row].ClearTile();
                WorldGen.PlaceTile(left + x, top + y, TileID.ClosedDoor, true, false, -1, Style(ItemID.PearlwoodDoor));
            }
            if (symbol == 'C') WorldGen.PlaceChest(left + x, top + y + 1, TileID.Containers, false, Style(ItemID.PearlwoodChest));
            if (symbol == 'B') WorldGen.PlaceTile(left + x + 1, top + y + 3, TileID.Bookcases, true, false, -1, Style(ItemID.PearlwoodBookcase));
            if (symbol == 'M') WorldGen.PlaceTile(left + x, top + y + 1, TileID.MusicBoxes, true, false, -1, Style(ItemID.MusicBoxOverworldDay));
            if (symbol == '!') WorldGen.PlaceTile(left + x, top + y, TileID.Torches, true);
        }
        for (int x = left - 1; x <= left + width; x++)
        for (int y = top - 1; y <= top + height; y++) WorldGen.SquareTileFrame(x, y, true);
    }

    private static void CheckCourseSectionGeometry()
    {
        Array exercises = (Array)Feature("TrainingDimensionSession").GetField("Exercises", All).GetValue(null);
        var bodyFailures = new List<string>();
        var routeFailures = new List<string>();
        MethodInfo detector = typeof(Saria).GetMethod("GetDetectorBodyRect", All);
        bool BodyClear(Vector2 nav)
        {
            Vector2 position = nav - new Vector2(24, 57);
            foreach (int direction in new[] { -1, 1 })
            {
                Rectangle body = (Rectangle)detector.Invoke(null, new object[] { position, 48, direction });
                if (Collision.SolidCollision(body.TopLeft(), body.Width, body.Height)) return false;
            }
            return true;
        }
        string RouteDetail(List<Vector2> path)
        {
            if (path == null || path.Count == 0) return "no route";
            float distance = 0;
            for (int i = 1; i < path.Count; i++) distance += Vector2.Distance(path[i - 1], path[i]) / 16f;
            return $"distance={distance:F2}, endpoint={path[^1] / 16f}";
        }
        for (int index = 0; index < exercises.Length; index++)
        {
            Vector2 start = (Vector2)Call("TrainingDimensionCourse", "SectionStart", index);
            Rectangle bounds = (Rectangle)Call("TrainingDimensionCourse", "SectionBounds", index);
            object exercise = exercises.GetValue(index);
            Vector2 goal = (Vector2)Call("TrainingDimensionCourse", "Point",
                SchematicProperty<int>(exercise, "X"), SchematicProperty<int>(exercise, "Y"));
            Check(bounds.Contains(start.ToPoint()) && bounds.Contains(goal.ToPoint()),
                "section start and objective lie within fixed section bounds " + index);
            if (!BodyClear(start))
            {
                var alternatives = new List<string>();
                for (int radius = 1; radius <= 4 && alternatives.Count < 3; radius++)
                for (int y = -radius; y <= radius && alternatives.Count < 3; y++)
                for (int x = -radius; x <= radius && alternatives.Count < 3; x++)
                {
                    Vector2 candidate = start + new Vector2(x * 16, y * 16);
                    if (Math.Abs(x) != radius && Math.Abs(y) != radius || !BodyClear(candidate)) continue;
                    List<Vector2> candidatePath = SariaPathfinder.FindPath(candidate, goal, 2, 3, 200, true);
                    if (candidatePath?.Count > 0 && Vector2.Distance(candidatePath[^1], goal) <= 24f)
                        alternatives.Add((candidate / 16f).ToString());
                }
                string failure = $"section={index}, start={start / 16f}, clear nearby={string.Join("; ", alternatives)}";
                if (bodyFailures.Count < 16) Console.WriteLine("SECTION BODY: " + failure);
                bodyFailures.Add(failure);
            }
            List<Vector2> path = SariaPathfinder.FindPath(start, goal, 2, 3, 200, true);
            if (path == null || path.Count == 0 || Vector2.Distance(path[^1], goal) > 24f)
            {
                List<Vector2> extended = SariaPathfinder.FindPath(start, goal, 2, 3, 450, true);
                string failure = $"section={index}, start={start / 16f}, goal={goal / 16f}, allowance200={RouteDetail(path)}, allowance450={RouteDetail(extended)}";
                if (routeFailures.Count < 16) Console.WriteLine("SECTION ROUTE: " + failure);
                routeFailures.Add(failure);
            }
            if (index == 94)
            {
                Vector2 oldStart = (Vector2)Call("TrainingDimensionCourse", "Point", 1202, 281);
                Console.WriteLine("SECTION 94 PRIOR START: " + RouteDetail(SariaPathfinder.FindPath(oldStart, goal, 2, 3, 450, true))
                    + "; CURRENT START: " + RouteDetail(path));
            }
        }
        Check(bodyFailures.Count == 0, "all fixed section starts have clear native Saria bodies in both directions: " + string.Join("; ", bodyFailures));
        Check(routeFailures.Count == 0, "all section destinations are reachable from fixed starts within normal pathfinding range: " + string.Join("; ", routeFailures));
        Tile downRight = GameMain.tile[357, 227], downLeft = GameMain.tile[367, 231];
        Check(downRight.Slope == SlopeType.SlopeDownLeft,
            "ground descending to the right uses the native high-left slope");
        Check(downLeft.Slope == SlopeType.SlopeDownRight,
            "ground descending to the left uses the native high-right slope");
        foreach (int index in new[] { 22, 23, 24 })
        {
            var encounters = ((IEnumerable)Call("TrainingDimensionCourse", "EncounterPlan", index)).Cast<object>().ToArray();
            Check(encounters.Length > 0 && encounters.All(spawn => SchematicProperty<int>(spawn, "DelayTicks") >= 180),
                "encounter gives observation time before spawning enemies " + index);
            Check(encounters.Select(spawn => SchematicProperty<int>(spawn, "DelayTicks")).SequenceEqual(
                encounters.Select(spawn => SchematicProperty<int>(spawn, "DelayTicks")).OrderBy(value => value).Distinct()),
                "encounter threats arrive at separate ordered times " + index);
        }
    }

    private static void CheckSchematicUpgradeBackup()
    {
        string directory = Path.Combine(TestBuildRoot, "Backup");
        Directory.CreateDirectory(directory);
        string world = Path.Combine(directory, "TrainingDimension.wld");
        string metadata = Path.ChangeExtension(world, ".twld");
        byte[] worldBytes = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
        byte[] metadataBytes = { 7, 1, 41, 99, 213, 254, 0, 31 };
        File.WriteAllBytes(world, worldBytes);
        File.WriteAllBytes(metadata, metadataBytes);
        string backup = (string)Call("TrainingDimensionStorage", "BackupCourseFiles", world, 2);
        Check(File.ReadAllBytes(Path.Combine(backup, "TrainingDimension.wld")).SequenceEqual(worldBytes)
            && File.ReadAllBytes(Path.Combine(backup, "TrainingDimension.twld")).SequenceEqual(metadataBytes),
            "upgrade backup preserves both world data and mod metadata byte for byte");
        Check(File.ReadAllBytes(world).SequenceEqual(worldBytes) && File.ReadAllBytes(metadata).SequenceEqual(metadataBytes),
            "creating an upgrade backup leaves the saved world pair untouched");
        string second = (string)Call("TrainingDimensionStorage", "BackupCourseFiles", world, 2);
        Check(second != backup && File.Exists(Path.Combine(backup, "TrainingDimension.wld")),
            "another upgrade attempt creates a new snapshot without replacing the first");
        Check(Path.Combine(second, "TrainingDimension.twld").Length < 240,
            "generated world-backup fixture has a copy-safe path");
    }

    private static void CheckScriptedEncounterEnvironment()
    {
        bool originalDay = GameMain.dayTime;
        var player = new Player { width = 20, height = 42, position = new Vector2(100, 200), velocity = new Vector2(3, 4) };
        Vector2 target = new Vector2(600, 700);
        foreach (bool initialDay in new[] { true, false })
        foreach (bool throws in new[] { false, true })
        {
            GameMain.dayTime = initialDay;
            bool nativeContext = false;
            try
            {
                Call("TrainingDimensionCourseSafety", "WithSimulatedPlayer", player, target, (Action)(() =>
                {
                    nativeContext = !GameMain.dayTime && player.Center == target && player.velocity == Vector2.Zero;
                    if (throws) throw new InvalidOperationException("scripted encounter fixture");
                }));
            }
            catch (TargetInvocationException error) when (throws && error.InnerException is InvalidOperationException) { }
            Check(nativeContext && GameMain.dayTime == initialDay && player.position == new Vector2(100, 200)
                && player.velocity == new Vector2(3, 4), "scripted native enemies target the simulated player and restore time and player state, throw=" + throws);
        }
        GameMain.dayTime = originalDay;
    }
}

