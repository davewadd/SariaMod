using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

internal static class TileHeatSnapshotRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileHeatManager);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static IDictionary Heat => (IDictionary)Manager.GetField("heatedTiles", All).GetValue(null);
    private static IDictionary Visuals => (IDictionary)Manager.GetField("visualHeatStates", All).GetValue(null);
    private static IDictionary Frost => (IDictionary)typeof(TileGlowManager).GetField("glowingTiles", All).GetValue(null);
    private static TileHeatData Hot => (TileHeatData)Heat[(100, 100)];
    private static TileGlowData Cold => (TileGlowData)Frost[(100, 100)];
    private static int checks;
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Role(int role) { Main.netMode = role; Main.dedServ = role == NetmodeID.Server; }
    private static float Strength() => (float)Manager.GetMethod("GetCurrentHeatStrength", All).Invoke(null, new object[] { 100, 100 });
    private static void Reset()
    {
        Heat.Clear(); Visuals.Clear(); TileGlowManager.ClearAllGlows();
        Manager.GetMethod("ClearOptimizedTileHeatWorldState", All).Invoke(null, null);
    }
    private static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException($"FAIL: heat snapshot: {label}; mode={Main.netMode}, tick={Main.GameUpdateCount}, heat={Heat.Count}, visuals={Visuals.Count}, frost={Frost.Count}");
        checks++;
    }
    private static byte[] Capture(bool frost = false, Rectangle? area = null)
    {
        Type manager = frost ? typeof(TileGlowManager) : Manager;
        var entries = area.HasValue
            ? (IList)manager.GetMethod(frost ? "CaptureFrostSection" : "CaptureHeatSection", All).Invoke(null, new object[] { area })
            : (IList)manager.GetMethod(frost ? "CaptureFrostSnapshot" : "CaptureHeatSnapshot", All).Invoke(null, null);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write((byte)(frost ? 3 : 5)); writer.Write((ushort)entries.Count);
            foreach (object entry in entries)
                entry.GetType().GetMethod("Write", All).Invoke(entry, new object[] { writer, (int)Main.GameUpdateCount });
        }
        return stream.ToArray();
    }
    private static void Receive(byte[] bytes, bool frost = false)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        if (frost) TileGlowNetworking.HandlePacket(reader, 0); else TileHeatNetworking.HandlePacket(reader, 0);
    }
    private static void UpdateState() => Manager.GetMethod("UpdateHeatedTiles", All).Invoke(new TileHeatManager(), null);
    private static void UpdateVisuals() => Manager.GetMethod("UpdateVisualHeatStates", All).Invoke(null, null);

    private static void SectionControl(byte kind)
    {
        Receive(new byte[] { kind, 0, 0, 0, 0 }, frost: true);
    }

    private static void BeginSection()
    {
        typeof(ThermalSectionSync).GetField("requested", All).SetValue(null, (Point?)new Point(0, 0));
        SectionControl(5);
    }

    private static void CheckSectionCatchup()
    {
        typeof(ThermalSectionSync).GetMethod("Clear", All).Invoke(null, null);
        Main.sectionManager = null; Reset(); Role(NetmodeID.Server); Tick(1000);
        Tile tile = Main.tile[100, 100]; tile.HasTile = true; tile.TileType = TileID.Platforms; tile.WallType = WallID.Stone;
        TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, 1200, 2, 80);
        byte[] originalHeat = Capture();
        TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
        Rectangle area = new(0, 0, 200, 150);
        byte[] coldHeat = Capture(area: area), coldFrost = Capture(true, area);
        Reset(); Role(NetmodeID.MultiplayerClient); Tick(50);
        Main.sectionManager = new WorldSections(2, 2); tile.ClearEverything();
        Receive(originalHeat);
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            { writer.Write((byte)0); writer.Write(1608f); writer.Write(1608f); writer.Write(64f); writer.Write(1500); writer.Write(1000); }
            Receive(stream.ToArray(), true);
        }
        Check(Heat.Count == 1 && Frost.Count == 0, "reproduces live frost missed while snapshot terrain is absent");
        tile.HasTile = true; tile.TileType = TileID.Platforms; tile.WallType = WallID.Stone;
        Main.sectionManager.SetSectionLoaded(0, 0); UpdateState(); UpdateVisuals();
        Check(Visuals.Count == 0, "dirty section cannot start rendering its stale heat when terrain arrives");
        Heat[(210, 100)] = new TileHeatData(50, 1200, 0, 64, 3, 50);
        BeginSection(); Receive(coldHeat); Receive(coldFrost, true);
        Check(Heat.Contains((100, 100)) && Frost.Count == 0, "section batches are staged without partial live mutation");
        SectionControl(6);
        Check(!Heat.Contains((100, 100)) && Cold.Intensity == 1f && Heat.Contains((210, 100)),
            "completed section replaces stale heat with current frost and leaves other sections untouched");

        // Even if a short heat attack expired, its removal of old frost must
        // survive. An explicit empty complete result clears both old fields.
        BeginSection(); Receive(new byte[] { 5, 0, 0 }); Receive(new byte[] { 3, 0, 0 }, true);
        SectionControl(6);
        Check(!Heat.Contains((100, 100)) && Frost.Count == 0 && Heat.Contains((210, 100)),
            "empty section result removes old temperatures after the opposing attack has expired");

        Heat[(100, 100)] = new TileHeatData(50, 1200, 0, 64, 2, 80);
        BeginSection(); Receive(new byte[] { 5, 1, 0 }); Receive(coldFrost, true); SectionControl(6);
        Check(Heat.Contains((100, 100)) && Frost.Count == 0, "malformed section batch aborts the complete replacement");

        Main.sectionManager = new WorldSections(2, 2);
        typeof(ThermalSectionSync).GetMethod("MarkAffected", All).Invoke(null, new object[] { area });
        Main.sectionManager.SetSectionLoaded(0, 0);
        BeginSection(); Receive(coldHeat);
        typeof(ThermalSectionSync).GetMethod("ExpireRequest", All).Invoke(null, new object[] { 181 });
        Receive(coldFrost, true); SectionControl(6);
        Check(Heat.Contains((100, 100)) && Frost.Count == 0
            && !(bool)typeof(ThermalSectionSync).GetMethod("IsReady", All).Invoke(null, new object[] { 100, 100 }),
            "timed-out transaction discards remaining batches and leaves the section dirty for retry");
        SectionControl(5); Receive(coldHeat); Receive(coldFrost, true); SectionControl(6);
        Check(Heat.Contains((100, 100)) && Frost.Count == 0,
            "late unmatched Begin cannot fall back to individual snapshot imports");
        BeginSection(); Receive(coldHeat); Receive(coldFrost, true); SectionControl(6);
        Check(!Heat.Contains((100, 100)) && Cold.Intensity == 1f
            && (bool)typeof(ThermalSectionSync).GetMethod("IsReady", All).Invoke(null, new object[] { 100, 100 }),
            "successful retry after a discarded transfer restores current state and clears the dirty marker");
        new ThermalSectionSync().OnWorldUnload();
        Check(((ICollection)typeof(ThermalSectionSync).GetField("stagedHeat", All).GetValue(null)).Count == 0
            && typeof(ThermalSectionSync).GetField("requested", All).GetValue(null) == null,
            "world unload clears outstanding section transfer state");
        Main.sectionManager = null;
    }

    public static void Run()
    {
        checks = 0;
        using var state = new TileThermalFixtureState();
        var tiles = Main.tile; var sections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY, role = Main.netMode;
        bool server = Main.dedServ, menu = Main.gameMenu;
        bool solid = Main.tileSolid[TileID.Platforms], top = Main.tileSolidTop[TileID.Platforms];
        Vector2 camera = Main.screenPosition;
        object clock = Clock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.sectionManager = null; Main.gameMenu = false; Main.screenPosition = new Vector2(1000000f);
            Main.tileSolid[TileID.Platforms] = Main.tileSolidTop[TileID.Platforms] = true;
            // Load normally initializes these CPU caches; this headless fixture
            // does not load the full mod or its GPU filters.
            Manager.GetMethod("InitializeOptimizedTileHeatRenderer", All).Invoke(null, null);
            Console.WriteLine("Heat snapshot fixture: CPU renderer cache initialized="
                + (Manager.GetField("optimizedHeatChunks", All).GetValue(null) != null));
            Tile tile = Main.tile[100, 100]; tile.HasTile = true; tile.TileType = TileID.Platforms; tile.WallType = WallID.Stone;

            foreach (int sequence in new[] { 0, 1, 2 })
            {
                Reset(); Role(NetmodeID.Server); Tick(1000);
                TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, 1200, 2, 80);
                TileGlowManager.ApplyGlowToTile(100, 100, sequence == 1 ? 56 : 0, 64);
                if (sequence == 0) TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, 1200, 2, 80);
                Tick(1100);
                float expected = Strength(); float coldFactor = Cold.Intensity;
                byte[] heatPacket = Capture(), frostPacket = Capture(true);
                Check(heatPacket.Length == 3 + (sequence == 2 ? 0 : 36), "bounded 36-byte heat records or empty field");
                Check(Visuals.Count == 0, "headless capture does not create a renderer");
                Reset(); Role(NetmodeID.MultiplayerClient); Tick(50);
                Receive(heatPacket); Receive(frostPacket, true);
                Check(Math.Abs(Strength() - expected) < 0.000002f && Cold.Intensity == coldFactor,
                    $"thermal sequence {sequence} restores heat and frost without replaying opposition");
                if (sequence == 2)
                {
                    Check(Heat.Count == 0 && Cold.Intensity == 1f, "fully extinguished heat is never revived on join");
                    continue;
                }
                Check(Hot.StartTick == -50 && Hot.Duration == 1200 && Hot.Owner == 2 && Hot.Damage == 80,
                    "clock rebasing preserves age, lifetime, owner and damage");
                Check((int)typeof(TileHeatData).GetField("ArtworkStamp", All).GetValue(Hot) == 1000,
                    "heat snapshot retains its server visual date independently of rebased age");
                for (int i = 0; i < 20; i++) UpdateVisuals();
                object visual = Visuals[(100, 100)];
                Console.WriteLine($"Heat snapshot visual diagnostic: sequence={sequence}, target={expected:R}, "
                    + $"visualEntries={Visuals.Count}, chunks={((IDictionary)Manager.GetField("optimizedHeatChunks", All).GetValue(null)).Count}.");
                Check((float)visual.GetType().GetField("Intensity", All).GetValue(visual) > expected * 0.8f
                    && ((IDictionary)Manager.GetField("optimizedHeatChunks", All).GetValue(null)).Count > 0,
                    "imported heat enters the normal visual cache and renderer index");
                TileHeatData before = Hot; Receive(heatPacket);
                Check(Hot.Equals(before), "duplicate snapshot preserves a live heat entry");
                Tick(60); TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, 1600, 3, 99); before = Hot;
                Receive(heatPacket);
                Check(Hot.Equals(before), "snapshot does not overwrite a newer live reheat");
                TileGlowManager.ApplyGlowToTile(100, 100, 0, 64);
                Check(Heat.Count == 0, "later live frost still extinguishes restored heat");
            }

            Reset(); Role(NetmodeID.Server); Tick(2000);
            TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, 1200, 2, 80);
            byte[] valid = Capture();
            Reset(); Role(NetmodeID.MultiplayerClient); Tick(50);
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) { writer.Write(valid); writer.Write(123456); }
                stream.Position = 0; using var reader = new BinaryReader(stream);
                TileHeatNetworking.HandlePacket(reader, 0);
                Check(stream.Position == valid.Length && reader.ReadInt32() == 123456, "reader leaves the engine receive-buffer trailer intact");
            }
            Reset(); Main.sectionManager = new WorldSections(2, 2); tile.ClearEverything();
            Receive(valid); UpdateState(); UpdateVisuals();
            Check(Heat.Count == 1 && Visuals.Count == 0, "unloaded terrain keeps heat without building empty geometry visuals");
            tile.HasTile = true; tile.TileType = TileID.Platforms;
            Main.sectionManager.SetSectionLoaded(0, 0); UpdateState(); UpdateVisuals();
            Check(Heat.Count == 1 && Visuals.Count == 1, "normal visuals appear after the tile section loads");
            tile.HasTile = false; UpdateState();
            Check(Heat.Count == 0, "loaded removed terrain drops stale heat");
            Reset(); Main.sectionManager = new WorldSections(2, 2); Receive(valid); Tick(1251); UpdateState();
            Check(Heat.Count == 0, "unloaded heat still expires on its original schedule");

            Main.sectionManager = null; tile.HasTile = true; tile.TileType = TileID.Platforms; Reset(); Tick(50);
            foreach ((int offset, byte[] value) in new[] {
                (3, BitConverter.GetBytes((ushort)300)), (7, BitConverter.GetBytes(-1)),
                (11, BitConverter.GetBytes(0)), (15, BitConverter.GetBytes(float.NaN)),
                (19, BitConverter.GetBytes(float.PositiveInfinity)), (23, BitConverter.GetBytes(1.1f)),
                (27, BitConverter.GetBytes(int.MaxValue)), (31, BitConverter.GetBytes(-1)) })
            {
                byte[] bad = (byte[])valid.Clone(); Array.Copy(value, 0, bad, offset, value.Length);
                Receive(bad); Check(Heat.Count == 0, $"invalid record field at offset {offset} is rejected");
            }
            foreach (byte[] bad in new[] { new byte[] { 5, 1 }, new byte[] { 5, 1, 0 }, new byte[] { 5, 1, 1 } })
            { Receive(bad); Check(Heat.Count == 0, "invalid record count or length is rejected"); }
            Role(NetmodeID.Server);
            using (var reader = new BinaryReader(new MemoryStream(valid)))
            {
                TileHeatNetworking.HandlePacket(reader, 0);
                Check(reader.BaseStream.Position == 0 && Heat.Count == 0, "server rejects forged heat snapshots before parsing");
            }
            Tick(5000); TileHeatManager.ApplyHeatToTile(100, 100, 0, 64, 1, 2, 80); Tick(5002);
            Check(Capture().Length == 3, "capture omits expired heat without reviving it");
            CheckSectionCatchup();
            Console.WriteLine($"Completed {checks} heat late-join checks (compiled state, wire parsing and renderer-cache admission, no GPU or sockets).");
        }
        finally
        {
            Main.tile = tiles; Main.sectionManager = sections; Main.maxTilesX = width; Main.maxTilesY = height;
            Main.netMode = role; Main.dedServ = server; Main.gameMenu = menu; Main.screenPosition = camera;
            Main.tileSolid[TileID.Platforms] = solid; Main.tileSolidTop[TileID.Platforms] = top;
            Clock.SetValue(null, clock);
            typeof(ThermalSectionSync).GetMethod("Clear", All).Invoke(null, null);
        }
    }
}
