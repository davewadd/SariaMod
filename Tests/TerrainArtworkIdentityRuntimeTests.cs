using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Actual supplemental codec and guarded state write, without sockets or GPU.
internal static class TerrainArtworkIdentityRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Manager = typeof(TileHeatManager), Network = typeof(TileHeatNetworking);
    private static readonly Type Entry = Manager.Assembly.GetType("SariaMod.TileGlow.TerrainArtworkIdentityEntry", true);
    private static readonly FieldInfo StampField = typeof(TileHeatData).GetField("ArtworkStamp", All);
    private static readonly FieldInfo GameClock = typeof(Main).GetField("_gameUpdateCount", All);
    private static IDictionary Heat => (IDictionary)Manager.GetField("heatedTiles", All).GetValue(null);
    private static IDictionary Cold => (IDictionary)typeof(TileGlowManager).GetField("glowingTiles", All).GetValue(null);
    private static int checks;
    private static object Call(Type type, string method, params object[] args) => type.GetMethod(method, All).Invoke(null, args);
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static TileHeatData Hot => (TileHeatData)Heat[(100, 100)];
    private static int Stamp(TileHeatData data) => (int)StampField.GetValue(data);
    private static TileHeatData WithStamp(TileHeatData data, int stamp)
    { object boxed = data; StampField.SetValue(boxed, stamp); return (TileHeatData)boxed; }
    private static TileHeatData Data(int stamp) => WithStamp(new TileHeatData(50, 1200, 12, 64, 2, 80) { Intensity = 0.6f }, stamp);
    private static void Role(int role) { Main.netMode = role; Main.dedServ = role == NetmodeID.Server; }
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: terrain artwork identity: {label}; role={Main.netMode}, heat={Heat.Count}.");
        checks++;
    }

    internal static void Run()
    {
        checks = 0;
        using var state = new TileThermalFixtureState();
        int oldWidth = Main.maxTilesX, oldHeight = Main.maxTilesY, oldMode = Main.netMode;
        bool oldServer = Main.dedServ;
        object oldTick = GameClock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            GameClock.SetValue(null, (uint)50);
            CheckCapture();
            CheckCodec();
            CheckGuardedUpdates();
            CheckMalformed();
            Console.WriteLine($"Completed {checks} terrain artwork identity checks (compiled codec and stamp-only mutation, no GPU or sockets).");
        }
        finally
        {
            Main.maxTilesX = oldWidth; Main.maxTilesY = oldHeight; Main.netMode = oldMode; Main.dedServ = oldServer;
            GameClock.SetValue(null, oldTick);
        }
    }

    private static IList Capture(IReadOnlyList<Point> points, int expected = 1000) =>
        (IList)Call(Manager, "CapturePlatformArtworkIdentities", points, expected);

    private static void CheckCapture()
    {
        Heat.Clear(); Role(NetmodeID.Server);
        Heat[(100, 100)] = Data(994); Heat[(94, 97)] = Data(993); Heat[(106, 103)] = Data(992);
        Heat[(100, 101)] = Data(1000); Heat[(93, 100)] = Data(991); Heat[(100, 104)] = Data(991);
        Heat[(107, 100)] = Data(991); Heat[(0, 0)] = Data(990);
        var points = new[] { new Point(100, 100), new Point(100, 100), new Point(0, 0),
            new Point(-1, 0), new Point(256, 0), new Point(int.MaxValue, int.MinValue) };
        TileHeatData before = Hot;
        IList captured = Capture(points);
        var found = new Dictionary<(int x, int y), int>();
        foreach (object entry in captured)
            found.Add((Field<ushort>(entry, "X"), Field<ushort>(entry, "Y")), Field<int>(entry, "ArtworkStamp"));
        Check(found.Count == 4 && found[(100, 100)] == 994 && found[(94, 97)] == 993
            && found[(106, 103)] == 992 && found[(0, 0)] == 990,
            "capture retains exact queued dates across 13x7 corners and the zero world boundary");
        Check(!found.ContainsKey((100, 101)) && !found.ContainsKey((93, 100))
            && !found.ContainsKey((100, 104)) && !found.ContainsKey((107, 100)),
            "matching dates and coordinates outside ordinary spread are omitted");
        Check(Hot.Equals(before) && Heat.Count == 8, "capture never re-applies or mutates server heat");

        Heat.Clear(); Heat[(100, 100)] = Data(994); Heat[(200, 200)] = Data(991);
        int maximum = (int)Manager.GetField("MaxBeamPlatformBatchTiles", All).GetRawConstantValue();
        var limited = new List<Point>(maximum + 1);
        for (int i = 0; i < maximum; i++) limited.Add(new Point(100, 100));
        limited.Add(new Point(200, 200));
        captured = Capture(limited);
        Check(captured.Count == 1 && Field<ushort>(captured[0], "X") == 100,
            "duplicate centers remain deduplicated and input beyond 4096 centers is not scanned");

        Heat.Clear(); Heat[(100, 100)] = Data(1000);
        IList empty = Capture(new[] { new Point(100, 100) });
        Check(empty.Count == 0 && ReferenceEquals(empty, Capture(new[] { new Point(100, 100) })),
            "all-matching capture reuses an empty array instead of allocating a result list");
        Call(Network, "SendPlatformArtworkIdentities", new[] { new Point(100, 100) }, 1000);
        Check(true, "all-matching sender needs no loaded mod or packet transport");
        Check(Capture(null).Count == 0, "null source list is an empty bounded capture");
        Role(NetmodeID.MultiplayerClient);
        Heat[(100, 100)] = Data(994);
        Check(Capture(new[] { new Point(100, 100) }).Count == 0, "clients cannot author captured correction records");
        Call(Network, "SendPlatformArtworkIdentities", new[] { new Point(100, 100) }, 1000);
        Check(Stamp(Hot) == 994, "client send path is a state-preserving no-op");
    }

    private static IList Entries(params (int x, int y, int stamp)[] values)
    {
        var entries = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(Entry));
        foreach (var value in values)
            entries.Add(Activator.CreateInstance(Entry, All, null, new object[] { value.x, value.y, value.stamp }, null));
        return entries;
    }

    private static byte[] Payload(int expected, IList entries, int offset = 0, int count = -1)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        Call(Network, "WriteTerrainArtworkIdentityBatch", writer, expected, entries, offset, count < 0 ? entries.Count : count);
        return stream.ToArray();
    }

    private static void Receive(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Call(Network, "ReceivePlatformArtworkIdentities", reader);
    }

    private static void CheckCodec()
    {
        Check((byte)Network.GetField("SubType_TerrainArtworkIdentity", All).GetRawConstantValue() == 7
            && (int)Network.GetField("TerrainArtworkIdentityBatchSize", All).GetRawConstantValue() == 256
            && (int)Entry.GetField("WireSize", All).GetRawConstantValue() == 8,
            "supplemental wire uses subtype 7 and at most 256 eight-byte records");
        byte[] bytes = Payload(1000, Entries((94, 97, 993), (100, 100, 994)));
        Check(bytes.Length == 6 + 2 * 8 && BitConverter.ToInt32(bytes, 0) == 1000
            && BitConverter.ToUInt16(bytes, 4) == 2 && BitConverter.ToUInt16(bytes, 6) == 94
            && BitConverter.ToUInt16(bytes, 8) == 97 && BitConverter.ToInt32(bytes, 10) == 993,
            "codec writes expected stamp, count, ushort coordinates and actual date in order");
        byte[] slice = Payload(1000, Entries((94, 97, 993), (100, 100, 994)), 1, 1);
        Check(slice.Length == 14 && BitConverter.ToUInt16(slice, 6) == 100 && BitConverter.ToInt32(slice, 10) == 994,
            "batch offsets select only their requested records");
        IList maximum = Entries();
        for (int i = 0; i < 256; i++)
            maximum.Add(Activator.CreateInstance(Entry, All, null, new object[] { 10 + i / 16, 10 + i % 16, 999 - i }, null));
        Check(Payload(1000, maximum).Length == 2054, "maximum batch stays at 2054 payload bytes");
        maximum.Add(maximum[0]);
        using var invalidStream = new MemoryStream(); using var invalidWriter = new BinaryWriter(invalidStream);
        bool rejected = false;
        try { Call(Network, "WriteTerrainArtworkIdentityBatch", invalidWriter, 1000, maximum, 0, 257); }
        catch (TargetInvocationException exception) when (exception.InnerException is ArgumentOutOfRangeException) { rejected = true; }
        Check(rejected && invalidStream.Length == 0, "oversized writer rejects before emitting a partial header");
    }

    private static void CheckGuardedUpdates()
    {
        Heat.Clear(); Cold.Clear(); Role(NetmodeID.MultiplayerClient);
        TileHeatData original = Data(1000); Heat[(100, 100)] = original;
        TileGlowData cold = new TileGlowData(40, 1500, 0, 64) { Intensity = 0.4f }; Cold[(100, 100)] = cold;
        byte[] valid = Payload(1000, Entries((100, 100, 994), (101, 100, 993)));
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            { writer.Write(valid); writer.Write(0xdecafbadU); }
            stream.Position = 0; using var reader = new BinaryReader(stream);
            Call(Network, "ReceivePlatformArtworkIdentities", reader);
            Check(stream.Position == valid.Length && reader.ReadUInt32() == 0xdecafbadU,
                "receiver consumes its complete batch without consuming the engine buffer trailer");
        }
        Check(Hot.Equals(WithStamp(original, 994)) && Heat.Count == 1,
            "matching identity changes only ArtworkStamp, leaving every mechanical field unchanged and missing tiles absent");
        Check(((TileGlowData)Cold[(100, 100)]).Equals(cold), "correction never attacks or modifies neighboring frost state");
        TileHeatData corrected = Hot; Receive(valid);
        Check(Hot.Equals(corrected), "duplicate correction cannot replay the original application");
        foreach (int existingStamp in new[] { 1001, 999 })
        {
            TileHeatData live = Data(existingStamp); Heat[(100, 100)] = live; Receive(valid);
            Check(Hot.Equals(live), "mismatching live identity is protected, stamp=" + existingStamp);
        }
        int wrappedExpected = unchecked(int.MinValue + 3);
        original = Data(wrappedExpected); Heat[(100, 100)] = original;
        Receive(Payload(wrappedExpected, Entries((100, 100, int.MaxValue - 2))));
        Check(Hot.Equals(WithStamp(original, int.MaxValue - 2)), "past-date validation preserves tick-wrap ordering");
        Role(NetmodeID.Server); original = Hot;
        using (var reader = new BinaryReader(new MemoryStream(valid)))
        {
            Call(Network, "ReceivePlatformArtworkIdentities", reader);
            Check(reader.BaseStream.Position == 0 && Hot.Equals(original), "server rejects client-authored corrections before parsing");
        }
    }

    private static void CheckMalformed()
    {
        Role(NetmodeID.MultiplayerClient); Heat.Clear();
        TileHeatData before = Data(1000); Heat[(100, 100)] = before;
        byte[] valid = Payload(1000, Entries((100, 100, 994), (101, 100, 993)));
        var malformed = new List<byte[]>();
        for (int length = 0; length < valid.Length; length++)
        { var bytes = new byte[length]; Array.Copy(valid, bytes, length); malformed.Add(bytes); }
        byte[] oversized = (byte[])valid.Clone(); Array.Copy(BitConverter.GetBytes((ushort)257), 0, oversized, 4, 2); malformed.Add(oversized);
        byte[] wrongX = (byte[])valid.Clone(); Array.Copy(BitConverter.GetBytes((ushort)256), 0, wrongX, 14, 2); malformed.Add(wrongX);
        byte[] wrongY = (byte[])valid.Clone(); Array.Copy(BitConverter.GetBytes((ushort)256), 0, wrongY, 16, 2); malformed.Add(wrongY);
        byte[] future = (byte[])valid.Clone(); Array.Copy(BitConverter.GetBytes(1001), 0, future, 18, 4); malformed.Add(future);
        for (int i = 0; i < malformed.Count; i++)
        {
            Receive(malformed[i]);
            Check(Hot.Equals(before) && Heat.Count == 1, "malformed complete/partial packet leaves all identities unchanged, case=" + i);
        }
        Receive(Payload(1000, Entries()));
        Check(Hot.Equals(before), "empty valid batch is a no-op");
    }
}
