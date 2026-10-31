using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent.UI.Chat;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ObjectData;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// Compile this file with PlaceableShadowOrb.cs and references to the installed
// tModLoader, FNA, and ReLogic assemblies. No mod build, game, or save is needed.
internal static class ShadowOrbPlacementRuntimeTests
{
    private static int passed;

    private sealed class RecordingChatMonitor : IChatMonitor
    {
        internal int Messages;
        public void NewText(string text, byte r = 255, byte g = 255, byte b = 255) => Messages++;
        public void NewTextMultiline(string text, bool force = false, Color color = default, int widthLimit = -1) { }
        public void DrawChat(bool drawingPlayerChat) { }
        public void Clear() { }
        public void Update() { }
        public void Offset(int linesOffset) { }
        public void ResetOffset() { }
        public void OnResolutionChange() { }
    }

    public static int Main(string[] args)
    {
        string install = args.Length > 0 ? args[0]
            : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try
        {
            InitializePaths();
            Run();
            Console.WriteLine($"Passed {passed} Shadow Orb placement checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializePaths()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("FAIL: " + message);
        passed++;
        Console.WriteLine("PASS: " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        GameMain.dedServ = true;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.maxTilesX = GameMain.maxTilesY = 128;
        for (int i = 0; i < GameMain.player.Length; i++) GameMain.player[i] = new Player();
        GameMain.player[0].active = true;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            null, new object[] { (ushort)128, (ushort)128 }, null);
        TileObjectData.Initialize();
        // The standalone fixture has no mod loader startup to initialize hook arrays.
        foreach (FieldInfo field in typeof(Terraria.ModLoader.TileLoader).GetFields(
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.Name.StartsWith("Hook") && field.FieldType.IsArray && field.GetValue(null) == null)
            {
                Console.WriteLine("Fixture diagnostic: initializing empty " + field.Name);
                field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), 0));
            }
        }
        GameMain.tileFrameImportant[TileID.ShadowOrbs] = true;
        GameMain.tileSolid[TileID.Stone] = true;
        Assert(TileObjectData.GetTileData(TileID.ShadowOrbs, 0) == null,
            "installed engine has no native item placement metadata for tile 31");

        var item = (PlaceableShadowOrb)new PlaceableShadowOrb().NewInstance(new Item());
        item.SetDefaults();
        item.RegisterPlacementData();
        Assert(item.Item.createTile == TileID.ShadowOrbs && item.Item.placeStyle == 0
            && item.Item.consumable && item.Item.maxStack == 999,
            "item uses consumable native Shadow Orb placement with purple style zero");
        Assert(item.Texture == "Terraria/Images/Item_115", "item reuses the vanilla Shadow Orb icon");
        Assert(TileObjectData.CustomPlace(item.Item.createTile, item.Item.placeStyle),
            "player placement selects TileObject.Place and the object placement network path");

        foreach (bool crimson in new[] { false, true })
        {
            WorldGen.crimson = crimson;
            int x = crimson ? 70 : 40;
            int y = 40;
            SetSupport(x, y + 1, true);
            Assert(TileObject.CanPlace(x, y, item.Item.createTile, item.Item.placeStyle, 1, out TileObject placement),
                $"clear supported 2x2 space is placeable with crimson={crimson}");
            Assert(TileObject.Place(placement), $"native object placement succeeds with crimson={crimson}");
            AssertOrb(x, y - 1);
            WorldGen.CheckOrb(x, y - 1, TileID.ShadowOrbs);
            AssertOrb(x, y - 1);
            Assert(!TileObject.CanPlace(x, y, TileID.ShadowOrbs, 0, 1, out _),
                "an existing orb cannot be overwritten");
            SetSupport(x, y + 1, false);
            WorldGen.TileFrame(x, y - 1);
            AssertOrb(x, y - 1);
        }

        SetSupport(40, 71, true);
        Tile blocker = GameMain.tile[41, 69];
        blocker.HasTile = true;
        blocker.TileType = TileID.Stone;
        Assert(!TileObject.CanPlace(40, 70, TileID.ShadowOrbs, 0, 1, out _),
            "a solid block anywhere in the 2x2 footprint prevents placement");
        Assert(!TileObject.CanPlace(2, 2, TileID.ShadowOrbs, 0, 1, out _),
            "native placement rejects the world border");
        Assert(!TileObject.CanPlace(95, 70, TileID.ShadowOrbs, 0, 1, out _),
            "new placement requires support and rejects unsupported space safely");

        TileObjectData registered = TileObjectData.GetTileData(TileID.ShadowOrbs, 0);
        item.RegisterPlacementData();
        Assert(ReferenceEquals(registered, TileObjectData.GetTileData(TileID.ShadowOrbs, 0)),
            "repeated setup preserves existing placement metadata");
        item.Unload();
        Assert(TileObjectData.GetTileData(TileID.ShadowOrbs, 0) == null,
            "unload restores the original missing vanilla metadata");
        item.RegisterPlacementData();
        Assert(TileObjectData.CustomPlace(TileID.ShadowOrbs, 0), "placement metadata can be registered again after unload");
        item.Unload();

        string naturalPurple = CheckNativeBreak(true, false, 0);
        string naturalCrimson = CheckNativeBreak(true, true, 0);
        item.RegisterPlacementData();
        Assert(CheckNativeBreak(true, false, 0) == naturalPurple,
            "adding placement metadata leaves natural purple orb framing, loot, and progression unchanged");
        Assert(CheckNativeBreak(true, true, 0) == naturalCrimson,
            "adding placement metadata leaves natural Crimson Heart framing, loot, and progression unchanged");
        Assert(CheckNativeBreak(false, false, 0) == naturalPurple,
            "item-placed orb breaks with the same first-orb loot and progression as a natural purple orb");
        Assert(CheckNativeBreak(false, true, 0) == naturalPurple,
            "item-placed purple orb keeps Corruption loot even in a Crimson world");
        CheckNativeBreak(false, false, 2);
        item.Unload();
    }

    private static string CheckNativeBreak(bool natural, bool crimson, int initialCount)
    {
        const int x = 40, y = 90;
        Console.WriteLine($"Break diagnostic: natural={natural}, crimson={crimson}, count={initialCount}, "
            + $"metadata={TileObjectData.GetTileData(TileID.ShadowOrbs, 0) != null}");
        WorldGen.crimson = crimson;
        WorldGen.gen = WorldGen.noTileActions = WorldGen.destroyObject = WorldGen.shadowOrbSmashed = false;
        WorldGen.shadowOrbCount = initialCount;
        GameMain.gameMenu = true; // Skip rendering; the engine still runs tile breaking and progression.
        GameMain.rand = new UnifiedRandom(641);
        for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust();
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC();
        if (initialCount == 2)
        {
            // Exercise vanilla's existing-boss guard without starting a live NPC simulation.
            GameMain.npc[0].active = true;
            GameMain.npc[0].type = NPCID.EaterofWorldsHead;
        }
        var chat = new RecordingChatMonitor();
        GameMain.chatMonitor = chat;
        Lang.misc[10] = Language.GetText("LegacyMisc.10");
        Lang.misc[11] = Language.GetText("LegacyMisc.11");

        // Use the engine's item-spawn cache to inspect actual loot requests without
        // loading item textures or starting a game. This does not replace loot logic.
        var loot = (int[])typeof(Item).GetField("cachedItemSpawnsByType",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
        Array.Clear(loot, 0, loot.Length);
        SetSupport(x, y + 1, false);
        if (natural)
            WorldGen.AddShadowOrb(x + 1, y);
        else
        {
            SetSupport(x, y + 1, true);
            Assert(TileObject.CanPlace(x, y, TileID.ShadowOrbs, 0, 1, out TileObject placement)
                && TileObject.Place(placement), "break fixture places a complete orb through native TileObject");
            SetSupport(x, y + 1, false);
        }
        for (int dx = 0; dx < 2; dx++)
        for (int dy = -1; dy <= 0; dy++) WorldGen.TileFrame(x + dx, y + dy);
        Assert(GameMain.tile[x, y].HasTile && GameMain.tile[x + 1, y].HasTile
            && GameMain.tile[x, y - 1].HasTile && GameMain.tile[x + 1, y - 1].HasTile,
            "native TileFrame keeps all four unsupported orb cells");
        WorldGen.KillTile(x, y - 1);
        Assert(!GameMain.tile[x, y].HasTile && !GameMain.tile[x + 1, y].HasTile
            && !GameMain.tile[x, y - 1].HasTile && !GameMain.tile[x + 1, y - 1].HasTile,
            "native KillTile destroys all four orb cells");
        int weapon = natural && crimson ? ItemID.TheUndertaker : ItemID.Musket;
        Assert(loot[weapon] == 1 && loot[ItemID.MusketBall] == 100,
            "native first-orb loot is exactly one appropriate gun and 100 Musket Balls");
        Assert(WorldGen.shadowOrbSmashed && WorldGen.shadowOrbCount == initialCount + 1,
            "native break advances Shadow Orb progression exactly once");
        Assert(chat.Messages == (initialCount == 2 ? 0 : 1), "native progression message count is unchanged");
        return string.Join(",", loot.Select((count, type) => (count, type)).Where(drop => drop.count > 0))
            + $";smashed={WorldGen.shadowOrbSmashed};count={WorldGen.shadowOrbCount};messages={chat.Messages}";
    }

    private static void SetSupport(int x, int y, bool active)
    {
        for (int dx = 0; dx < 2; dx++)
        {
            Tile tile = GameMain.tile[x + dx, y];
            tile.HasTile = active;
            tile.TileType = TileID.Stone;
        }
    }

    private static void AssertOrb(int x, int y)
    {
        for (int dx = 0; dx < 2; dx++)
        for (int dy = 0; dy < 2; dy++)
        {
            Tile tile = GameMain.tile[x + dx, y + dy];
            Assert(tile.HasTile && tile.TileType == TileID.ShadowOrbs
                && tile.TileFrameX == dx * 18 && tile.TileFrameY == dy * 18,
                $"native purple orb cell ({x + dx},{y + dy}) has type={tile.TileType}, frames={tile.TileFrameX},{tile.TileFrameY}");
        }
    }
}
