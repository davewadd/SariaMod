using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Compiled manager and in-memory wire buffers only. No GPU, sockets or hooks.
internal static class IceFrostSnapshotRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly Type Entry = Manager.Assembly.GetType("SariaMod.TileGlow.FrostSnapshotEntry", true);
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static readonly TileGlowManager Instance = new TileGlowManager();
    private static int checks;
    private static IDictionary Tiles => (IDictionary)Manager.GetField("glowingTiles", All).GetValue(null);
    private static IDictionary Walls => (IDictionary)Manager.GetField("wallGlows", All).GetValue(null);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static TileGlowData Wall => Field<TileGlowData>(Walls[(40, 40)], "Glow");
    private static IList Capture() => (IList)Manager.GetMethod("CaptureFrostSnapshot", All).Invoke(null, null);
    private static float Strength(TileGlowData data, int tick) => (float)typeof(TileGlowData)
        .GetMethod("GetChillStrength", All).Invoke(data, new object[] { tick });
    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);
    private static void Sample(int tick) { Tick(tick); Manager.GetMethod("UpdateGlowingTiles", All).Invoke(Instance, null); }
    private static void Role(int mode) { Main.netMode = mode; Main.dedServ = mode == NetmodeID.Server; }
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: frost snapshot: {message}; tick={Main.GameUpdateCount}, mode={Main.netMode}, tiles={Tiles.Count}, walls={Walls.Count}.");
        checks++;
        Console.WriteLine("PASS: frost snapshot: " + message);
    }
    private static void Receive(BinaryReader reader) => Manager.Assembly.GetType("SariaMod.TileGlow.TileGlowNetworking")
        .GetMethod("ReceiveSnapshotBatch", All).Invoke(null, new object[] { reader });
    private static void Receive(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Receive(reader);
    }

    public static void Run()
    {
        checks = 0;
        using var savedState = new TileThermalFixtureState();
        var savedTiles = Main.tile; var savedSections = Main.sectionManager; var savedView = Main.GameViewMatrix;
        int savedX = Main.maxTilesX, savedY = Main.maxTilesY, savedMode = Main.netMode;
        int savedWidth = Main.screenWidth, savedHeight = Main.screenHeight;
        bool savedServer = Main.dedServ, savedMenu = Main.gameMenu;
        bool savedSolid = Main.tileSolid[TileID.Tables], savedTop = Main.tileSolidTop[TileID.Tables];
        Vector2 savedCamera = Main.screenPosition; object savedTick = Clock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.sectionManager = null; Main.gameMenu = false;
            Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
            Main.screenPosition = new Vector2(20000f); Main.screenWidth = 1280; Main.screenHeight = 720;
            Main.tileSolid[TileID.Tables] = Main.tileSolidTop[TileID.Tables] = false;
            TileGlowManager.ClearAllGlows(); Role(NetmodeID.Server); Tick(1000);
            Assert(Capture().Count == 0, "empty server capture");
            Tile cell = Main.tile[40, 40]; cell.HasTile = true; cell.TileType = TileID.Tables; cell.WallType = WallID.Stone;
            TileGlowManager.ApplyGlowToTile(40, 40, 96f, 128f, 1500);
            TileGlowData retainedTile = (TileGlowData)Tiles[(40, 40)];
            retainedTile.Intensity = 0.4f; Tiles[(40, 40)] = retainedTile;
            TileGlowData retainedWall = Wall; retainedWall.Intensity = 0.65f;
            object pressure = retainedWall;
            typeof(TileGlowData).GetMethod("BeginPressureFade", All).Invoke(pressure, new object[] { 1740 });
            object wallState = Walls[(40, 40)]; wallState.GetType().GetField("Glow", All).SetValue(wallState, pressure); Walls[(40, 40)] = wallState;
            Tick(1800); Instance.PreUpdatePlayers(); IList captured = Capture();
            Assert(captured.Count == 2 && Tiles.Count == 1 && Walls.Count == 1, "dedicated capture includes tile and wall at the same coordinate");
            foreach (string field in new[] { "visibleTiles", "edgeLights", "shimmerTiles", "fogSources", "breathSources" })
                Assert(((IList)Manager.GetField(field, All).GetValue(null)).Count == 0, "server leaves " + field + " empty");
            Assert((int)Manager.GetProperty("WallVisibleCount", All).GetValue(null) == 0, "server creates no wall display samples");
            byte[] batch;
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                {
                    writer.Write((ushort)captured.Count);
                    foreach (object entry in captured) Entry.GetMethod("Write", All).Invoke(entry, new object[] { writer, 1800 });
                }
                batch = stream.ToArray();
            }
            Assert((int)Entry.GetField("WireSize", All).GetRawConstantValue() == 32
                && batch.Length == 2 + 32 * 2, "wire records occupy exactly 32 bytes each");
            Assert(BitConverter.ToSingle(batch, 2 + 24) == 0.4f
                && BitConverter.ToSingle(batch, 2 + 32 + 24) == 0.65f,
                "retained intensity follows pressure age in each wire record");
            Assert(BitConverter.ToInt32(batch, 2 + 28) == 1000
                && BitConverter.ToInt32(batch, 2 + 32 + 28) == 1000,
                "stable application stamps follow all legacy fields in both layers");
            TileGlowData serverTile = (TileGlowData)Tiles[(40, 40)], serverWall = Wall;
            TileGlowManager.ClearAllGlows(); Role(NetmodeID.MultiplayerClient); Tick(50);
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                { writer.Write((byte)0xaa); writer.Write(batch); writer.Write(0xdecafbadU); }
                stream.Position = 1;
                using var reader = new BinaryReader(stream); Receive(reader);
                Assert(stream.Position == 1 + batch.Length && reader.ReadUInt32() == 0xdecafbadU,
                    "batch consumes exactly count header plus records and leaves the receive-buffer trailer untouched");
            }
            TileGlowData clientTile = (TileGlowData)Tiles[(40, 40)], clientWall = Wall;
            Assert(Field<int>(clientTile, "ArtworkStamp") == 1000 && Field<int>(clientWall, "ArtworkStamp") == 1000,
                "snapshot keeps authoritative visual dates despite different local clocks");
            Assert(clientTile.StartTick == -750 && clientWall.StartTick == -750 && clientTile.Duration == 1500
                && clientTile.DistanceFromCenter == 96f && clientTile.MaxRadius == 128f
                && clientTile.Intensity == 0.4f && clientWall.Intensity == 0.65f
                && Field<int>(clientWall, "PressureFadeStartTick") == -10 && Field<bool>(clientWall, "PressureFading"),
                "different client clock preserves lifetime, footprint, retained factors and independent pressure age");
            Assert(Math.Abs(Strength(serverTile, 1800) - Strength(clientTile, 50)) < 0.000002f
                && Math.Abs(Strength(serverWall, 1800) - Strength(clientWall, 50)) < 0.000002f,
                "round trip preserves natural and pressure-reduced strength");
            Sample(146); Assert(Tiles.Count == 1 && Walls.Count == 1, "pressure tail endpoint is inclusive");
            Sample(152); Assert(Tiles.Count == 1 && Walls.Count == 0, "pressure tail expires independently");
            Sample(750); Assert(Tiles.Count == 1, "natural lifetime endpoint is inclusive");
            Sample(756); Assert(Tiles.Count == 0, "client prunes naturally expired snapshot state");
            Tick(5000); Receive(batch); Tick(5010); TileGlowManager.ApplyGlowToTile(40, 40, 0f, 128f, 2000);
            TileGlowData liveTile = (TileGlowData)Tiles[(40, 40)], liveWall = Wall; Receive(batch);
            Assert(((TileGlowData)Tiles[(40, 40)]).Equals(liveTile) && Wall.Equals(liveWall), "duplicate snapshot cannot overwrite a stronger live refresh");
            TileGlowManager.ClearAllGlows(); cell.ClearEverything(); Main.sectionManager = new WorldSections(2, 2);
            Tick(6000); Receive(batch); Sample(6006);
            Assert(!Main.sectionManager.TileLoaded(40, 40) && Tiles.Count == 1 && Walls.Count == 1,
                "unloaded sections retain both records despite empty client terrain");
            cell.HasTile = true; cell.TileType = TileID.Tables; cell.WallType = WallID.Stone;
            Main.sectionManager.SetSectionLoaded(0, 0); Sample(6012);
            Assert(Tiles.Count == 1 && Walls.Count == 1, "matching terrain survives validation when its section loads");
            cell.HasTile = false; cell.WallType = WallID.DirtUnsafe; Sample(6018);
            Assert(Tiles.Count == 0 && Walls.Count == 0, "loaded terrain validation removes missing tile and replaced wall");
            Main.sectionManager = new WorldSections(2, 2); Tick(7000); Receive(batch); Sample(7706);
            Assert(Tiles.Count == 0 && Walls.Count == 0, "unloaded sections still expire on schedule");
            const int secondRecord = 2 + 32;
            byte[] malformed = (byte[])batch.Clone(); malformed[secondRecord] = malformed[secondRecord + 1] = 255;
            byte[] nonfinite = (byte[])batch.Clone(); Array.Copy(BitConverter.GetBytes(float.NaN), 0, nonfinite, secondRecord + 18, 4);
            foreach (byte[] bytes in new[] { malformed, nonfinite, new byte[] { 1, 0 }, new byte[] { 1, 1 }, new byte[] { 1 } })
            {
                Receive(bytes);
                Assert(Tiles.Count == 0 && Walls.Count == 0, "malformed coordinates, finite fields, length or count reject the entire batch without throwing");
            }
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.001f, 1.001f })
            {
                byte[] invalidFactor = (byte[])batch.Clone();
                Array.Copy(BitConverter.GetBytes(invalid), 0, invalidFactor, secondRecord + 24, 4);
                Receive(invalidFactor);
                Assert(Tiles.Count == 0 && Walls.Count == 0,
                    $"invalid retained factor {invalid} in the second record rejects both records atomically");
            }
            byte[] zeroFactor = (byte[])batch.Clone();
            Array.Copy(BitConverter.GetBytes(0f), 0, zeroFactor, secondRecord + 24, 4);
            Tick(7800); Receive(zeroFactor);
            Assert(Tiles.Count == 1 && Walls.Count == 1 && Wall.Intensity == 0f
                && Strength(Wall, 7800) == 0f && Field<bool>(Wall, "PressureFading")
                && Field<int>(Wall, "PressureFadeStartTick") == 7740,
                "zero retained factor preserves the rebased retirement tail without restoring chill");
            Sample(7896); Assert(Walls.Count == 1, "zero-strength snapshot pressure endpoint is inclusive");
            Sample(7902); Assert(Walls.Count == 0, "zero-strength snapshot retires on its original pressure clock");
            TileGlowManager.ClearAllGlows();
            Receive(new byte[] { 0, 0 }); Assert(Tiles.Count == 0 && Walls.Count == 0, "empty batch is accepted");
            Role(NetmodeID.Server);
            using (var forged = new BinaryReader(new MemoryStream(new byte[] { 3, 255, 255 })))
            {
                TileGlowNetworking.HandlePacket(forged, 0);
                Assert(forged.BaseStream.Position == 1 && Tiles.Count == 0 && Walls.Count == 0, "server ignores forged client snapshot writes");
            }
            Main.sectionManager = null; cell.HasTile = true; cell.WallType = WallID.Stone; Tick(8000);
            TileGlowManager.ApplyGlowToTile(40, 40, 0f, 128f, 5); Tick(8006);
            Assert(Capture().Count == 0, "server capture prunes expired state immediately");
            TileGlowManager.ApplyGlowToTile(40, 40, 0f, 128f); Instance.OnWorldUnload(); Instance.OnWorldUnload();
            Assert(Capture().Count == 0 && Tiles.Count == 0 && Walls.Count == 0, "world unload clears both layers and is repeatable");
            Console.WriteLine($"Completed {checks} frost snapshot checks (compiled state and wire protocol, no live sockets).");
        }
        finally
        {
            TileGlowManager.ClearAllGlows(); Main.tile = savedTiles; Main.sectionManager = savedSections;
            Main.maxTilesX = savedX; Main.maxTilesY = savedY; Main.netMode = savedMode;
            Main.dedServ = savedServer; Main.gameMenu = savedMenu;
            Main.screenWidth = savedWidth; Main.screenHeight = savedHeight; Main.screenPosition = savedCamera; Main.GameViewMatrix = savedView;
            Main.tileSolid[TileID.Tables] = savedSolid; Main.tileSolidTop[TileID.Tables] = savedTop; Clock.SetValue(null, savedTick);
        }
    }
}
