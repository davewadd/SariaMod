using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;

// Wire/state checks against the compiled mod. No sockets, GPU or game launch.
internal static class ThermalArtworkSyncRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Heat = typeof(TileHeatManager), Frost = typeof(TileGlowManager);
    private static readonly Type Sync = Heat.Assembly.GetType("SariaMod.TileGlow.ThermalArtworkSync", true);
    private static readonly Type ArtworkClock = Heat.Assembly.GetType("SariaMod.TileGlow.ThermalArtworkClock", true);
    private static readonly Type HeatEntry = Heat.Assembly.GetType("SariaMod.TileGlow.HeatArtworkSnapshotEntry", true);
    private static readonly Type FrostEntry = Heat.Assembly.GetType("SariaMod.TileGlow.FrostArtworkSnapshotEntry", true);
    private static readonly FieldInfo GameClock = typeof(Main).GetField("_gameUpdateCount", All);
    private static int checks;
    private static int Now => (int)ArtworkClock.GetProperty("Now", All).GetValue(null);
    private static object Call(Type type, string method, params object[] args) => type.GetMethod(method, All).Invoke(null, args);
    private static IDictionary Map(Type type, string name) => (IDictionary)type.GetField(name, All).GetValue(null);
    private static T Field<T>(object value, string field) => (T)value.GetType().GetField(field, All).GetValue(value);
    private static void Tick(int tick) => GameClock.SetValue(null, unchecked((uint)tick));
    private static void Role(int role) { Main.netMode = role; Main.dedServ = role == NetmodeID.Server; }
    private static IDictionary HeatHistory => Map(Heat, "heatArtworkHistory");
    private static IDictionary FrostHistory => Map(Frost, "artworkFrostHistory");

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"FAIL: thermal artwork sync: {message}; "
            + $"mode={Main.netMode}, tick={Main.GameUpdateCount}, visualTick={Now}, heat={HeatHistory.Count}, frost={FrostHistory.Count}.");
        checks++;
    }

    private static object Hot(int x = 50, int y = 50, int tick = 800, float strength = 0.9f, int newest = 960, float recentStrength = 0.2f)
        => Activator.CreateInstance(HeatEntry, All, null, new object[] { x, y, tick, strength, newest, recentStrength }, null);
    private static object Cold(int x = 100, int y = 100, bool wall = false, int tick = 900, int expiry = 2400, float suppression = 1f)
        => Activator.CreateInstance(FrostEntry, All, null, new object[] { x, y, wall, tick, expiry, suppression }, null);

    private static byte[] Message(byte kind, ulong revision, int anchor, Action<BinaryWriter> body = null)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        { Call(Sync, "WriteHeader", writer, kind, revision, anchor); body?.Invoke(writer); }
        return stream.ToArray();
    }

    private static byte[] Batch(byte kind, ulong revision, int anchor, params object[] entries)
        => Message(kind, revision, anchor, writer => {
            writer.Write((ushort)entries.Length);
            foreach (object entry in entries) entry.GetType().GetMethod("Write", All).Invoke(entry, new object[] { writer });
        });

    private static void Receive(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Call(Sync, "Handle", reader);
    }

    private static void Begin(ulong revision, int anchor, int heat, int frost)
        => Receive(Message(0, revision, anchor, w => { w.Write((ushort)heat); w.Write((ushort)frost); }));
    private static void End(ulong revision, int anchor) => Receive(Message(3, revision, anchor));

    private static void Reset()
    {
        Call(Heat, "ClearHeatArtworkHistory"); Call(Frost, "ClearArtworkFrost");
        Map(Heat, "heatedTiles").Clear(); Map(Frost, "glowingTiles").Clear(); Map(Frost, "wallGlows").Clear();
        Call(Sync, "Clear"); Call(ArtworkClock, "Reset");
        Role(NetmodeID.MultiplayerClient); Tick(50);
    }

    public static void Run()
    {
        checks = 0;
        using var saved = new TileThermalFixtureState();
        using var transport = new TransportState();
        var tiles = Main.tile; var sections = Main.sectionManager;
        int width = Main.maxTilesX, height = Main.maxTilesY, role = Main.netMode;
        bool dedicated = Main.dedServ, menu = Main.gameMenu; object clock = GameClock.GetValue(null);
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.sectionManager = new WorldSections(2, 2); Main.gameMenu = false;
            Reset(); CheckRecordCodec(); CheckLateJoin(); CheckInterleavedUpdates();
            CheckMalformedTransfers(); CheckAuthorityAndBounds(); CheckRevisionExpiry(); CheckActualAdmission();
            Console.WriteLine($"Completed {checks} thermal artwork sync checks (compiled codecs, atomic join/section snapshots, live revisions, rejection and bounded state, no GPU or sockets).");
        }
        finally
        {
            Main.tile = tiles; Main.sectionManager = sections;
            Main.maxTilesX = width; Main.maxTilesY = height; Main.netMode = role;
            Main.dedServ = dedicated; Main.gameMenu = menu; GameClock.SetValue(null, clock);
        }
    }

    private static void CheckRecordCodec()
    {
        foreach (object original in new[] { Hot(), Hot(tick: -500), Cold(), Cold(wall: true), Cold(expiry: 220000) })
        {
            Type type = original.GetType();
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                type.GetMethod("Write", All).Invoke(original, new object[] { writer });
            Check(stream.Length == (int)type.GetField("WireSize", All).GetRawConstantValue(), "record has exact documented wire size");
            stream.Position = 0; using var reader = new BinaryReader(stream);
            object restored = Call(type, "Read", reader, 1000);
            Check(original.Equals(restored) && stream.Position == stream.Length, "absolute dates and paired strengths round-trip without rebasing");
        }
    }

    private static void CheckLateJoin()
    {
        Reset(); Role(NetmodeID.Server); Tick(1000);
        object exposure = Activator.CreateInstance(Heat.GetNestedType("ArtworkExposure", All));
        foreach (var pair in new (string name, object value)[] { ("Tick", 800), ("Strength", 0.9f), ("NewestTick", 960), ("NewestStrength", 0.2f) })
            exposure.GetType().GetField(pair.name, All).SetValue(exposure, pair.value);
        HeatHistory[(50, 50)] = exposure;
        foreach (object entry in new[] { Cold(), Cold(wall: true, suppression: 0.75f), Cold(x: 101, tick: 910, suppression: 0.6f), Cold(x: 105, tick: 500, expiry: 1500, suppression: 0f) })
        {
            object state = Activator.CreateInstance(Frost.GetNestedType("ArtworkFrostState", All));
            foreach (string name in new[] { "Tick", "Expiry", "Suppression" }) state.GetType().GetField(name, All).SetValue(state, entry.GetType().GetField(name, All).GetValue(entry));
            FrostHistory[(Field<int>(entry, "X"), Field<int>(entry, "Y"), Field<bool>(entry, "Wall"))] = state;
        }
        var heat = (IList)Call(Heat, "CaptureArtworkHistory", (object)null);
        var frost = (IList)Call(Frost, "CaptureArtworkFrost", (object)null);
        Check(heat.Count == 1 && frost.Count == 4, "dedicated server captures off-camera heat, wall, fringe and cold-cutoff records without drawing");
        byte[] heatPacket = Batch(1, 1, 1000, Copy(heat)), frostPacket = Batch(2, 1, 1000, Copy(frost));

        Reset();
        object coldData = new TileGlowData(-50, 1500, 0f, 64f);
        typeof(TileGlowData).GetField("ArtworkStamp", All).SetValue(coldData, 900);
        Map(Frost, "glowingTiles")[(100, 100)] = coldData;
        TileHeatData existingHeat = new TileHeatData(20, 1200, 0, 64, 2, 80);
        Map(Heat, "heatedTiles")[(102, 100)] = existingHeat;
        Begin(1, 1000, 1, 4); Receive(heatPacket); Receive(frostPacket);
        Check(HeatHistory.Count == 0 && FrostHistory.Count == 0 && Now == 50, "unfinished snapshot publishes no records and does not change the artwork clock");
        End(1, 1000);
        Check(Now == 1000 && HeatHistory.Count == 1 && FrostHistory.Count == 4, "joining client commits both histories at the shared server clock");
        Check(Field<int>(HeatHistory[(50, 50)], "Tick") == 800 && Field<float>(HeatHistory[(50, 50)], "Strength") == 0.9f
            && Field<int>(HeatHistory[(50, 50)], "NewestTick") == 960 && Field<float>(HeatHistory[(50, 50)], "NewestStrength") == 0.2f,
            "weak new exposure never borrows an older strong exposure's date or value");
        Check(Field<float>(FrostHistory[(100, 100, false)], "Suppression") == 1f
            && Field<float>(FrostHistory[(100, 100, true)], "Suppression") == 0.75f
            && Field<float>(FrostHistory[(101, 100, false)], "Suppression") == 0.6f,
            "foreground, background wall and fringe-only suppression remain independent");
        Check(!Main.sectionManager.TileLoaded(100, 100) && Map(Frost, "glowingTiles").Count == 1
            && Map(Frost, "wallGlows").Count == 0 && Map(Heat, "heatedTiles").Count == 1,
            "unloaded sections retain artwork metadata without creating mechanical tiles or walls");
        object restoredCold = Map(Frost, "glowingTiles")[(100, 100)];
        Check(Field<int>(restoredCold, "StartTick") == -50 && Field<int>(restoredCold, "Duration") == 1500
            && Field<float>(restoredCold, "Intensity") == 1f && Map(Heat, "heatedTiles")[(102, 100)].Equals(existingHeat),
            "snapshot leaves heat damage, ownership, mechanical ages, durations and intensity unchanged");

        // A section response is another atomic upsert, not a new effect or a
        // deletion of the other sections' world-coordinate history.
        Begin(2, 1020, 1, 0); Receive(Batch(1, 2, 1020, Hot(x: 52, tick: 1010, newest: 1010))); End(2, 1020);
        Check(HeatHistory.Count == 2 && HeatHistory.Contains((50, 50)) && FrostHistory.Count == 4,
            "area catch-up preserves records outside its returned area");
        Tick(1400); Call(Heat, "ExpireHeatArtworkHistory", Now);
        Check(HeatHistory.Count == 0 && Field<float>(FrostHistory[(100, 100, false)], "Suppression") == 1f,
            "expired burn history cannot uncover the older frost suppression on the joining client");
    }

    private static void CheckInterleavedUpdates()
    {
        Reset();
        Begin(10, 1000, 2, 2);
        Receive(Batch(1, 10, 1000, Hot(), Hot(x: 51)));
        Receive(Batch(2, 10, 1000, Cold(), Cold(wall: true)));
        Receive(Batch(4, 11, 1100, Hot(tick: 1100, strength: 0.3f, newest: 1100, recentStrength: 0.3f)));
        Receive(Batch(5, 11, 1100, Cold(tick: 1100, expiry: 2600, suppression: 0f)));
        End(10, 1000);
        Check(Field<int>(HeatHistory[(50, 50)], "NewestTick") == 1100 && Field<float>(HeatHistory[(50, 50)], "Strength") == 0.3f
            && HeatHistory.Contains((51, 50)), "new heat delta survives an older snapshot while unaffected snapshot records still arrive");
        Check(Field<int>(FrostHistory[(100, 100, false)], "Tick") == 1100 && Field<float>(FrostHistory[(100, 100, false)], "Suppression") == 0f
            && Field<float>(FrostHistory[(100, 100, true)], "Suppression") == 1f,
            "fresh cold delta survives old suppression while the independent wall snapshot is restored");
        Check(Now >= 1100, "late snapshot anchor never moves visual time backward");
        Receive(Batch(4, 10, 1000, Hot())); Receive(Batch(5, 10, 1000, Cold()));
        Check(Field<int>(HeatHistory[(50, 50)], "NewestTick") == 1100 && Field<int>(FrostHistory[(100, 100, false)], "Tick") == 1100,
            "older live batches cannot regress a newer per-coordinate revision");

        // A newer delta may already have arrived before an older Begin.
        Receive(Batch(4, 13, 1300, Hot(tick: 1300, newest: 1300, strength: 0.45f)));
        Begin(12, 1200, 1, 0); Receive(Batch(1, 12, 1200, Hot(tick: 1200, newest: 1200))); End(12, 1200);
        Check(Field<int>(HeatHistory[(50, 50)], "NewestTick") == 1300, "revision protection also covers deltas preceding Begin");

        Begin(14, 1400, 1, 0); Receive(Batch(1, 14, 1400, Hot(x: 55, tick: 1400, newest: 1400)));
        Begin(15, 1500, 1, 0); Receive(Batch(1, 14, 1400, Hot(x: 56, tick: 1400, newest: 1400))); End(14, 1400);
        Receive(Batch(1, 15, 1500, Hot(x: 57, tick: 1500, newest: 1500))); End(15, 1500);
        Check(!HeatHistory.Contains((55, 50)) && !HeatHistory.Contains((56, 50)) && HeatHistory.Contains((57, 50)),
            "new Begin supersedes unfinished older transactions and ignores their remaining batches");
        Begin(14, 1400, 1, 0); Receive(Batch(1, 14, 1400, Hot(x: 58, tick: 1400, newest: 1400))); End(14, 1400);
        Check(!HeatHistory.Contains((58, 50)), "completed/superseded revisions cannot restart as new snapshots");

        Reset(); Begin(1, 1000, 1, 0); Receive(Batch(1, 1, 1000, Hot()));
        Tick(651); Call(Sync, "FlushDeltas"); End(1, 1000);
        Check(HeatHistory.Count == 0 && Sync.GetField("staging", All).GetValue(null) == null && Now == 651,
            "timed-out transfer releases staging without importing or synchronizing its stale anchor");

        Reset(); Begin(1, 1000, 1, 0); Receive(Batch(1, 1, 1000, Hot()));
        Receive(Batch(4, 2, 3000, Hot(x: 51, tick: 3000, newest: 3000))); End(1, 1000);
        Check(!HeatHistory.Contains((50, 50)) && HeatHistory.Contains((51, 50)),
            "a delayed but complete snapshot never resurrects history already expired at the current server clock");
    }

    private static void CheckMalformedTransfers()
    {
        object[] badHeat = { Hot(x: 128), Hot(y: 128), Hot(tick: 1001), Hot(newest: 1001),
            Hot(tick: int.MinValue), Hot(strength: float.NaN), Hot(strength: float.PositiveInfinity),
            Hot(strength: -0.1f), Hot(strength: 1.1f), Hot(recentStrength: float.NaN),
            Hot(recentStrength: -0.1f), Hot(recentStrength: 1.1f), Hot(tick: 980, newest: 960),
            Hot(tick: -201, newest: -201) };
        foreach (object invalid in badHeat)
        {
            Reset(); Receive(Batch(4, 1, 1000, Hot(x: 49), invalid));
            Check(HeatHistory.Count == 0 && Now == 50, "invalid heat field rejects the entire delta before state or clock changes");
        }
        object[] badFrost = { Cold(x: 256), Cold(y: 256), Cold(tick: 1001), Cold(tick: int.MinValue),
            Cold(expiry: 800), Cold(expiry: 999), Cold(tick: -1000, expiry: int.MaxValue), Cold(suppression: float.NaN),
            Cold(suppression: float.PositiveInfinity), Cold(suppression: -0.1f), Cold(suppression: 1.1f) };
        foreach (object invalid in badFrost)
        {
            Reset(); Receive(Batch(5, 1, 1000, Cold(x: 99), invalid));
            Check(FrostHistory.Count == 0 && Now == 50, "invalid frost field rejects the entire delta before state or clock changes");
        }
        Reset(); byte[] wrongLayer = Batch(5, 1, 1000, Cold()); wrongLayer[19] = 2; Receive(wrongLayer);
        Check(FrostHistory.Count == 0, "layer byte rejects values other than foreground or background wall");

        byte[] valid = Batch(4, 1, 1000, Hot());
        for (int length = 0; length < valid.Length; length++)
        {
            Reset(); var shortPacket = new byte[length]; Array.Copy(valid, shortPacket, length); Receive(shortPacket);
            Check(HeatHistory.Count == 0 && Now == 50, "truncated header/record has no partial effects at length " + length);
        }
        Reset(); Receive(Batch(4, 1, 1000, Hot(), Hot())); Receive(Batch(5, 1, 1000, Cold(), Cold()));
        Check(HeatHistory.Count == 0 && FrostHistory.Count == 0, "duplicate keys reject complete live batches atomically");
        Receive(Message(4, 1, 1000, w => w.Write((ushort)129)));
        Check(HeatHistory.Count == 0, "oversized batch count is rejected before allocation or import");
        Receive(Message(99, 1, 1000)); Receive(Batch(4, 0, 1000, Hot()));
        Check(HeatHistory.Count == 0 && Now == 50, "unknown message kind and zero revision are rejected");

        foreach (int variant in new[] { 0, 1, 2, 3, 4, 5 })
        {
            Reset(); Begin(1, 1000, variant == 2 ? 2 : 1, 1);
            Receive(Batch(1, 1, 1000, Hot()));
            if (variant == 0) { /* Missing the declared cold record. */ }
            if (variant == 1) Receive(Batch(2, 1, 1000, Cold(), Cold(wall: true)));
            if (variant == 2) Receive(Batch(1, 1, 1000, Hot()));
            if (variant == 3) Receive(Batch(2, 1, 1001, Cold()));
            if (variant == 4) Receive(Batch(2, 1, 1000, Cold(suppression: float.NaN)));
            if (variant == 5) Receive(Batch(2, 1, 1000, Cold()));
            End(1, variant == 5 ? 1001 : 1000);
            Check(HeatHistory.Count == 0 && FrostHistory.Count == 0 && Now == 50,
                "invalid snapshot remains atomic across both layers, case " + variant);
        }
        Reset(); Begin(1, 1000, 8193, 0); Receive(Batch(1, 1, 1000, Hot())); End(1, 1000);
        Check(HeatHistory.Count == 0, "excess expected heat count cannot create an accepted transaction");
        Begin(2, 1000, 0, 16385); Receive(Batch(2, 2, 1000, Cold())); End(2, 1000);
        Check(FrostHistory.Count == 0, "excess expected cold count cannot create an accepted transaction");
        Begin(3, 1000, 0, 0); End(3, 1000);
        Check(Now == 1000 && HeatHistory.Count == 0 && FrostHistory.Count == 0, "empty current-world snapshot is valid");

        Reset();
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) { writer.Write(valid); writer.Write(123456); }
        stream.Position = 0; using var reader = new BinaryReader(stream); Call(Sync, "Handle", reader);
        Check(stream.Position == valid.Length && reader.ReadInt32() == 123456, "reader respects record boundaries in an engine receive-buffer trailer");
    }

    private static void CheckAuthorityAndBounds()
    {
        Reset();
        foreach (int role in new[] { NetmodeID.Server, NetmodeID.SinglePlayer })
        {
            Role(role);
            using var reader = new BinaryReader(new MemoryStream(new byte[] { 255 })); Call(Sync, "Handle", reader);
            Check(reader.BaseStream.Position == 0 && HeatHistory.Count == 0 && FrostHistory.Count == 0,
                "non-client receiver rejects server-forged submissions before parsing, role " + role);
        }
        Role(NetmodeID.MultiplayerClient); Call(Sync, "MarkHeatDirty", 1, 1); Call(Sync, "MarkFrostDirty", 1, 1, false);
        Check(CollectionCount("dirtyHeat") == 0 && CollectionCount("dirtyFrost") == 0, "clients cannot author outgoing dirty history");
        Role(NetmodeID.Server);
        for (int i = 0; i < 9000; i++) Call(Sync, "MarkHeatDirty", i % 128, i / 128);
        for (int i = 0; i < 17000; i++) Call(Sync, "MarkFrostDirty", i % 128, i / 128, false);
        Check(CollectionCount("dirtyHeat") == 8192 && CollectionCount("dirtyFrost") == 16384
            && (bool)Sync.GetField("heatOverflow", All).GetValue(null) && (bool)Sync.GetField("frostOverflow", All).GetValue(null),
            "dirty queues stay capped and request bounded complete-history fallback instead of losing overflowing keys");
        Call(Sync, "Clear");
        Check(CollectionCount("dirtyHeat") == 0 && CollectionCount("dirtyFrost") == 0
            && !(bool)Sync.GetField("heatOverflow", All).GetValue(null), "world cleanup releases dirty queues and overflow flags");
        CheckDeltaBudget();
    }

    private static void CheckDeltaBudget()
    {
        Reset(); Role(NetmodeID.Server); Tick(1000);
        object heat = Activator.CreateInstance(Heat.GetNestedType("ArtworkExposure", All));
        foreach (var pair in new (string name, object value)[] { ("Tick", 1000), ("Strength", 0.8f), ("NewestTick", 1000), ("NewestStrength", 0.8f) })
            heat.GetType().GetField(pair.name, All).SetValue(heat, pair.value);
        object frost = Activator.CreateInstance(Frost.GetNestedType("ArtworkFrostState", All));
        foreach (var pair in new (string name, object value)[] { ("Tick", 900), ("Expiry", 2400), ("Suppression", 0.5f) })
            frost.GetType().GetField(pair.name, All).SetValue(frost, pair.value);
        for (int i = 0; i < 1024; i++)
        {
            int x = i % 128, y = i / 128;
            HeatHistory[(x, y)] = heat; FrostHistory[(x, y, false)] = frost;
            Call(Sync, "MarkHeatDirty", x, y); Call(Sync, "MarkFrostDirty", x, y, false);
        }
        int batches = (int)Sync.GetField("MaximumDeltaBatches", All).GetRawConstantValue();
        Check(batches == 8, "live update has a fixed eight-batch burst budget");
        for (int i = 0; i < batches; i++)
        {
            object[] args = { false };
            bool collected = (bool)Sync.GetMethod("CollectNextDeltaBatch", All).Invoke(null, args);
            bool isHeat = (bool)args[0];
            Check(collected && isHeat == (i % 2 == 0) && CollectionCount(isHeat ? "deltaHeat" : "deltaFrost") == 128,
                "bounded live collection alternates complete heat/cold batches, batch " + i);
        }
        Check(CollectionCount("dirtyHeat") == 512 && CollectionCount("dirtyFrost") == 512
            && CollectionCount("heatQueue") == 512 && CollectionCount("frostQueue") == 512,
            "untransmitted backlog remains queued after one 1024-record live cycle");
        for (int repeat = 0; repeat < 4; repeat++)
        for (int x = 0; x < 128; x++) Call(Sync, "MarkHeatDirty", x, 0);
        Check(CollectionCount("heatQueue") == 640 && CollectionCount("dirtyHeat") == 640,
            "repeatedly refreshed beam keys are deduplicated and appended behind older backlog");
        object[] nextArgs = { false }; Sync.GetMethod("CollectNextDeltaBatch", All).Invoke(null, nextArgs);
        var batch = (IList)Sync.GetField("deltaHeat", All).GetValue(null);
        Check((bool)nextArgs[0] && Field<int>(batch[0], "Y") == 4, "hot beam refreshes cannot jump ahead of waiting history");

        // No sockets are needed to verify queue extraction, expiry rejection or
        // fairness. Production FlushDeltas sends at most these eight batches.
        Tick(2500); object[] coldArgs = { false }; Sync.GetMethod("CollectNextDeltaBatch", All).Invoke(null, coldArgs);
        Check(!(bool)coldArgs[0] && CollectionCount("deltaFrost") == 0 && CollectionCount("frostQueue") == 384,
            "expired cold records are dropped within the same bounded examined-key budget");
    }

    private static void CheckRevisionExpiry()
    {
        Reset();
        for (int offset = 0; offset < 8192; offset += 128)
        {
            var entries = new object[128];
            for (int i = 0; i < entries.Length; i++) entries[i] = Hot((offset + i) % 128, (offset + i) / 128, 1000, 0.5f, 1000, 0.5f);
            Receive(Batch(4, 1, 1000, entries));
        }
        Check(HeatHistory.Count == 8192 && Map(Sync, "heatRevisions").Count == 8192, "complete heat capacity is received in bounded batches");
        Receive(Batch(4, 2, 1000, Hot(0, 0, 1000, 0.9f, 1000, 0.9f), Hot(0, 100, 1000, 0.9f, 1000, 0.9f)));
        Check(HeatHistory.Count == 8192 && Field<float>(HeatHistory[(0, 0)], "Strength") == 0.5f && Map(Sync, "heatRevisions").Count == 8192,
            "capacity overflow rejects the entire delta, including its otherwise valid existing-key update");
        Tick(1251); Call(Heat, "ExpireHeatArtworkHistory", Now);
        Receive(Batch(4, 3, 2201, Hot(0, 100, 2201, 0.6f, 2201, 0.6f)));
        Check(HeatHistory.Count == 1 && Map(Sync, "heatRevisions").Count == 1, "canonical expiry frees both history and revision capacity");

        Reset();
        for (int offset = 0; offset < 16384; offset += 128)
        {
            var entries = new object[128];
            for (int i = 0; i < entries.Length; i++) entries[i] = Cold((offset + i) % 128, (offset + i) / 128, false, 900, 1500, 0.5f);
            Receive(Batch(5, 1, 1000, entries));
        }
        Check(FrostHistory.Count == 16384 && Map(Sync, "frostRevisions").Count == 16384, "complete cold metadata capacity fits without terrain or wall allocations");
        Receive(Batch(5, 2, 1000, Cold(0, 0, false, 950, 1550, 0f), Cold(200, 200, true)));
        Check(FrostHistory.Count == 16384 && Field<int>(FrostHistory[(0, 0, false)], "Tick") == 900 && Map(Sync, "frostRevisions").Count == 16384,
            "cold revision capacity cannot grow beyond the canonical record cap or partially apply a batch");
        Tick(551); Call(Frost, "ExpireArtworkFrost", Now);
        Receive(Batch(5, 3, 1501, Cold(200, 200, true, 1501, 3000, 0.2f)));
        Check(FrostHistory.Count == 1 && Map(Sync, "frostRevisions").Count == 1, "expired cold revision metadata frees capacity for new independent wall records");
        Call(Sync, "Clear"); Call(ArtworkClock, "Reset");
        Check(Map(Sync, "heatRevisions").Count == 0 && Map(Sync, "frostRevisions").Count == 0
            && (ulong)Sync.GetField("greatestSnapshotStarted", All).GetValue(null) == 0,
            "world change resets revision floors so a new server can start at revision one");
    }

    private static void CheckActualAdmission()
    {
        Reset();
        object current = new TileGlowData(50, 3000, 0f, 64f);
        typeof(TileGlowData).GetField("ArtworkStamp", All).SetValue(current, 1400);
        Map(Frost, "glowingTiles")[(100, 100)] = current;
        Receive(Batch(5, 10, 1400, Cold()));
        Check(FrostHistory.Count == 0 && Map(Sync, "frostRevisions").Count == 0,
            "metadata rejected behind a newer mechanical frost identity does not consume a revision slot");
        Receive(Batch(5, 9, 1400, Cold(tick: 1400, expiry: 4400, suppression: 0f)));
        Check(FrostHistory.Count == 1 && Map(Sync, "frostRevisions").Count == 1
            && Field<int>(FrostHistory[(100, 100, false)], "Tick") == 1400,
            "skipped old metadata cannot prevent the actual current identity from being admitted");

        Reset();
        object exposure = Activator.CreateInstance(Heat.GetNestedType("ArtworkExposure", All));
        foreach (var pair in new (string name, object value)[] { ("Tick", 1000), ("Strength", 0.8f), ("NewestTick", 1000), ("NewestStrength", 0.8f) })
            exposure.GetType().GetField(pair.name, All).SetValue(exposure, pair.value);
        for (int i = 0; i < 8192; i++) HeatHistory[(i % 128, i / 128)] = exposure;
        Receive(Batch(4, 1, 1000, Hot(0, 100, 1000, 0.7f, 1000, 0.7f)));
        Check(HeatHistory.Count == 8192 && !HeatHistory.Contains((0, 100)) && Map(Sync, "heatRevisions").Count == 0,
            "canonical heat capacity rejection is not falsely acknowledged as an imported revision");
    }

    private static object[] Copy(IList list) { var result = new object[list.Count]; list.CopyTo(result, 0); return result; }
    private static int CollectionCount(string field)
    {
        object value = Sync.GetField(field, All).GetValue(null);
        return (int)value.GetType().GetProperty("Count").GetValue(value);
    }

    // The general thermal fixture predates this transport. Preserve its clocks,
    // readonly dictionaries/lists/sets and pending transaction without assuming
    // the harness calls tests in any particular order.
    private sealed class TransportState : IDisposable
    {
        private readonly List<Action> restore = new();
        internal TransportState()
        {
            foreach (Type type in new[] { Sync, ArtworkClock })
            foreach (FieldInfo field in type.GetFields(All | BindingFlags.DeclaredOnly))
            {
                if (!field.IsStatic || field.IsLiteral) continue;
                object value = field.GetValue(null);
                if (value is IDictionary dictionary)
                {
                    var entries = new List<DictionaryEntry>(); foreach (DictionaryEntry entry in dictionary) entries.Add(entry);
                    restore.Add(() => { dictionary.Clear(); foreach (var entry in entries) dictionary.Add(entry.Key, entry.Value); });
                }
                else if (value is IList list)
                {
                    object[] entries = Copy(list);
                    restore.Add(() => { list.Clear(); foreach (object entry in entries) list.Add(entry); });
                }
                else if (value != null && value.GetType().IsGenericType
                    && (value.GetType().GetGenericTypeDefinition() == typeof(HashSet<>) || value.GetType().GetGenericTypeDefinition() == typeof(Queue<>)))
                {
                    var entries = new List<object>(); foreach (object entry in (IEnumerable)value) entries.Add(entry);
                    string append = value.GetType().GetGenericTypeDefinition() == typeof(Queue<>) ? "Enqueue" : "Add";
                    restore.Add(() => {
                        value.GetType().GetMethod("Clear").Invoke(value, null);
                        foreach (object entry in entries) value.GetType().GetMethod(append).Invoke(value, new[] { entry });
                    });
                }
                else if (!field.IsInitOnly) restore.Add(() => field.SetValue(null, value));
            }
        }
        public void Dispose() { for (int i = restore.Count - 1; i >= 0; i--) restore[i](); }
    }
}
