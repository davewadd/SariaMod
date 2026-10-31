using System;
using System.Collections;
using System.IO;
using System.Reflection;
using SariaMod.Diagnostics;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Stable presentation dates and existing wire paths only. No sockets or GPU.
internal static class ThermalArtworkClockRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type ClockType = typeof(TileHeatData).Assembly.GetType("SariaMod.TileGlow.ThermalArtworkClock", true);
    private static readonly FieldInfo GameClock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static void Tick(int tick) => GameClock.SetValue(null, unchecked((uint)tick));
    private static object Call(string method, params object[] args) => ClockType.GetMethod(method, All).Invoke(null, args);
    private static int Now => (int)ClockType.GetProperty("Now", All).GetValue(null);
    private static int Stamp(object data) => (int)data.GetType().GetField("ArtworkStamp", All).GetValue(data);
    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: artwork clock: {label}; mode={Main.netMode}, local={Main.GameUpdateCount}, server={Now}.");
        checks++;
    }

    internal static void Run()
    {
        checks = 0;
        using var state = new TileThermalFixtureState();
        int oldRole = Main.netMode;
        bool oldServer = Main.dedServ;
        object oldTick = GameClock.GetValue(null);
        try
        {
            Call("Reset");
            foreach (int role in new[] { NetmodeID.SinglePlayer, NetmodeID.Server })
            {
                Main.netMode = role; Main.dedServ = role == NetmodeID.Server; Tick(4000);
                Call("Synchronize", 9000);
                Check(Now == 4000 && (int)Call("ApplicationTick", 3900) == 3900,
                    "authority ignores remote clock mapping, role=" + role);
                Check(Stamp(new TileHeatData(3900, 1200, 0, 64)) == 3900
                    && Stamp(new TileGlowData(3900, 1500, 0, 64)) == 3900,
                    "both server constructors retain original attack date, role=" + role);
            }

            Main.netMode = NetmodeID.MultiplayerClient; Main.dedServ = false; Tick(50);
            Check(Now == 50, "uninitialized client clock has a deterministic local fallback");
            Call("Synchronize", 4000);
            Check(Now == 4000 && (int)Call("ApplicationTick", 40) == 3990,
                "snapshot anchor maps both current time and historical local dates");
            Tick(80); Call("Synchronize", 4000);
            Check(Now == 4030, "repeated capture anchor cannot rewind age during transfer");
            Call("Synchronize", 3980);
            Check(Now == 4030, "older delayed anchor cannot restore elapsed lifetime");
            Call("Synchronize", 4035);
            Check(Now == 4035, "newer server lower bound corrects a lagging mapping");

            TileHeatData heat = new(70, 1200, 12, 64, 2, 80);
            TileGlowData cold = new(70, 1500, 12, 64);
            Check(heat.StartTick == 70 && cold.StartTick == 70 && Stamp(heat) == 4025 && Stamp(cold) == 4025
                && heat.GetProgress(80) == 10f / 1200 && cold.GetProgress(80) == 10f / 1500
                && heat.Owner == 2 && heat.Damage == 80 && heat.Intensity == 1f && cold.Intensity == 1f,
                "mapping changes presentation identity only, not gameplay state or age");

            using ((IDisposable)Call("UseApplicationTick", 2500))
            {
                Check(Stamp(new TileHeatData(80, 1200, 0, 64)) == 2500
                    && Stamp(new TileGlowData(80, 1500, 0, 64)) == 2500,
                    "incoming stamp overrides either local constructor");
                try
                {
                    using ((IDisposable)Call("UseApplicationTick", 2600))
                    {
                        Check((int)Call("ApplicationTick", 80) == 2600, "nested receive uses inner attack date");
                        throw new InvalidOperationException("scope test");
                    }
                }
                catch (InvalidOperationException exception) when (exception.Message == "scope test") { }
                Check((int)Call("ApplicationTick", 80) == 2500, "exception unwinding restores outer date");
            }
            Check((int)Call("ApplicationTick", 80) == 4035 && Now == 4035,
                "receive scope leaves mapping and current time untouched");

            Type scopeType = ClockType.GetMethod("UseApplicationTick", All).ReturnType;
            Action exercise = (Action)typeof(ThermalArtworkClockRuntimeTests).GetMethod(nameof(ScopeLoop), All)
                .MakeGenericMethod(scopeType).Invoke(null, null);
            exercise();
            long before = GC.GetAllocatedBytesForCurrentThread();
            exercise();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(allocated == 0, "ten thousand typed receive scopes allocate no memory, bytes=" + allocated);

            Call("Reset"); Tick(int.MaxValue - 2); Call("Synchronize", int.MaxValue - 1);
            Tick(unchecked(int.MinValue + 2));
            Check(Now == unchecked(int.MinValue + 3), "mapped ticks retain unchecked clock-wrap arithmetic");
            Call("Synchronize", int.MaxValue - 2);
            Check(Now == unchecked(int.MinValue + 3), "pre-wrap delayed sample cannot rewind post-wrap clock");
            Call("Reset"); Tick(100);
            Check(Now == 100 && (int)Call("ApplicationTick", 90) == 90, "reset clears mapping and receive context");
            CheckLivePackets();
            CheckSnapshotStamps();
            Console.WriteLine($"Completed {checks} thermal artwork clock and wire checks (no GPU or sockets).");
        }
        finally
        {
            Main.netMode = oldRole; Main.dedServ = oldServer; GameClock.SetValue(null, oldTick);
        }
    }

    private static Action ScopeLoop<TScope>() where TScope : struct, IDisposable
    {
        var enter = (Func<int, TScope>)ClockType.GetMethod("UseApplicationTick", All).CreateDelegate(typeof(Func<int, TScope>));
        return () => { for (int i = 0; i < 10000; i++) { using TScope scope = enter(i); } };
    }

    private static byte[] LivePacket(bool frost, byte kind, int stamp)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(kind);
            if (kind == 0)
            {
                writer.Write(1608f); writer.Write(1608f); writer.Write(64f); writer.Write(frost ? 1500 : 1200);
                if (!frost) { writer.Write(2); writer.Write(80); }
            }
            else if (kind == 1)
            { writer.Write(100); writer.Write(100); writer.Write(0f); writer.Write(64f); writer.Write(frost ? 1500 : 1200); }
            else if (kind == 2)
            { writer.Write(100); writer.Write(100); writer.Write(1200); writer.Write(2); writer.Write(80); }
            else if (kind == 3)
            { writer.Write(1584f); writer.Write(1602f); writer.Write(1648f); writer.Write(1602f); writer.Write(1200); writer.Write(2); writer.Write(80); }
            else
            { writer.Write(1200); writer.Write(2); writer.Write(80); writer.Write((ushort)1); writer.Write(100); writer.Write(100); }
            writer.Write(stamp);
        }
        return stream.ToArray();
    }

    private static void Receive(bool frost, BinaryReader reader)
    {
        if (frost) TileGlowNetworking.HandlePacket(reader, 0);
        else TileHeatNetworking.HandlePacket(reader, 0);
    }

    private static void CheckLivePackets()
    {
        var oldTiles = Main.tile; var oldSections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY;
        bool oldMenu = Main.gameMenu;
        bool solid = Main.tileSolid[TileID.Platforms], top = Main.tileSolidTop[TileID.Platforms];
        object oldName = typeof(LastSentPacketRecord).GetProperty("PacketName").GetValue(null);
        object oldBytes = typeof(LastSentPacketRecord).GetProperty("TotalBytes").GetValue(null);
        object oldFields = typeof(LastSentPacketRecord).GetProperty("Fields").GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.sectionManager = null; Main.gameMenu = false;
            Main.tileSolid[TileID.Platforms] = Main.tileSolidTop[TileID.Platforms] = true;
            Tile cell = Main.tile[100, 100]; cell.HasTile = true; cell.TileType = TileID.Platforms; cell.WallType = WallID.Stone;
            foreach (bool frost in new[] { false, true })
            for (byte kind = 0; kind < (frost ? 2 : 5); kind++)
            {
                Map(typeof(TileHeatManager), "heatedTiles").Clear(); TileGlowManager.ClearAllGlows();
                Main.netMode = NetmodeID.MultiplayerClient; Main.dedServ = false; Tick(50);
                byte[] payload = LivePacket(frost, kind, 6000);
                for (int missing = 1; missing <= 4; missing++)
                {
                    using var shortReader = new BinaryReader(new MemoryStream(payload, 0, payload.Length - missing));
                    Receive(frost, shortReader);
                    Check(Map(typeof(TileHeatManager), "heatedTiles").Count == 0
                        && Map(typeof(TileGlowManager), "glowingTiles").Count == 0
                        && Map(typeof(TileGlowManager), "wallGlows").Count == 0,
                        $"truncated stamp cannot partially apply frost={frost}, kind={kind}, missing={missing}");
                }
                using (var stream = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                    { writer.Write(payload); writer.Write(123456); }
                    stream.Position = 0; using var reader = new BinaryReader(stream);
                    Receive(frost, reader);
                    Check(stream.Position == payload.Length && reader.ReadInt32() == 123456,
                        $"complete reader leaves receive-buffer trailer, frost={frost}, kind={kind}");
                }
                IDictionary entries = frost ? Map(typeof(TileGlowManager), "glowingTiles") : Map(typeof(TileHeatManager), "heatedTiles");
                Check(entries.Contains((100, 100)), $"valid live packet keeps original footprint, frost={frost}, kind={kind}");
                foreach (object data in entries.Values)
                    Check(Stamp(data) == 6000 && (int)data.GetType().GetField("StartTick", All).GetValue(data) == 50,
                        $"live entries retain server visual date and local gameplay age, frost={frost}, kind={kind}");
                Check((int)Call("ApplicationTick", 50) == 50, "live receiver restores the caller's clock scope");
                using (var reader = new BinaryReader(new MemoryStream(payload)))
                {
                    LastSentPacketRecord.Begin("ThermalArtworkClockFixture");
                    PacketSchema.Replay(frost ? TileGlowNetworking.PacketId : TileHeatNetworking.PacketId, reader);
                    Check(reader.BaseStream.Position == payload.Length && LastSentPacketRecord.TotalBytes == payload.Length
                        && LastSentPacketRecord.Fields[^1].Name == "artworkStamp"
                        && LastSentPacketRecord.Fields[^1].Value == "6000",
                        $"packet inspector consumes appended application stamp, frost={frost}, kind={kind}");
                }
                Main.netMode = NetmodeID.Server; Main.dedServ = true;
                using (var reader = new BinaryReader(new MemoryStream(payload)))
                {
                    Receive(frost, reader);
                    Check(reader.BaseStream.Position == (frost ? 1 : 0), "server rejects client-authored stamped attack before payload parsing");
                }
            }
        }
        finally
        {
            Main.tile = oldTiles; Main.sectionManager = oldSections; Main.maxTilesX = width; Main.maxTilesY = height;
            Main.tileSolid[TileID.Platforms] = solid; Main.tileSolidTop[TileID.Platforms] = top; Main.gameMenu = oldMenu;
            typeof(LastSentPacketRecord).GetProperty("PacketName").SetValue(null, oldName);
            typeof(LastSentPacketRecord).GetProperty("TotalBytes").SetValue(null, oldBytes);
            typeof(LastSentPacketRecord).GetProperty("Fields").SetValue(null, oldFields);
        }
    }

    private static void CheckSnapshotStamps()
    {
        foreach (bool frost in new[] { false, true })
        {
            Type entryType = typeof(TileHeatData).Assembly.GetType("SariaMod.TileGlow." + (frost ? "FrostSnapshotEntry" : "HeatSnapshotEntry"), true);
            object data;
            using ((IDisposable)Call("UseApplicationTick", 6000))
                data = frost ? (object)new TileGlowData(100, 1500, 12, 64) : new TileHeatData(100, 1200, 12, 64, 2, 80);
            object entry = Activator.CreateInstance(entryType, All, null,
                frost ? new object[] { 1, 1, (ushort)0, data } : new object[] { 1, 1, data }, null);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            entryType.GetMethod("Write", All).Invoke(entry, new object[] { writer, 200 });
            Check(stream.Length == (frost ? 32 : 36), "snapshot stamp adds exactly four bytes, frost=" + frost);
            foreach (int receiveTick in new[] { 50, 10000 })
            {
                stream.Position = 0;
                using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
                object restoredEntry = entryType.GetMethod("Read", All).Invoke(null, new object[] { reader, receiveTick });
                object restored = entryType.GetField(frost ? "Glow" : "Heat", All).GetValue(restoredEntry);
                Check(Stamp(restored) == 6000 && (int)restored.GetType().GetField("StartTick", All).GetValue(restored) == receiveTick - 100,
                    $"snapshot read rebases mechanical age but never presentation identity, frost={frost}, receive={receiveTick}");
            }
        }
    }
}
