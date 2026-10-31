using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static class DerpyRodCountRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(candidate => Path.GetFileNameWithoutExtension(candidate) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        DerpyRodCountRuntimeTests.Run();
        DerpyRodSlimeMenuRuntimeTests.Run();
    }
}

internal static class DerpyRodCountRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Network = typeof(DerpyRod).Assembly.GetType("SariaMod.Netcode.DerpyRodNetworking", true);
    private static int checks;
    private delegate void Snapshot(int type, int remote, int ignore, NetworkText text, int index,
        float number2, float number3, float number4, int number5, int number6, int number7);

    private static object Call(string name, params object[] args) => Network.GetMethod(name, All).Invoke(null, args);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: Derpy Rod count: " + message);
        checks++;
    }

    private static void Register<T>(T value)
    {
        Type content = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(typeof(T));
        content.GetProperty("Instance", All).SetValue(null, value);
    }

    public static void Run()
    {
        GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        GameMain.maxTilesX = GameMain.maxTilesY = 512;
        GameMain.player = new Player[GameMain.maxPlayers + 1];
        var owner = new Player { whoAmI = 0, active = true, width = 20, height = 40 };
        owner.Center = new Vector2(1600, 1700);
        GameMain.player[0] = owner;
        GameMain.npc = Enumerable.Range(0, GameMain.maxNPCs + 1).Select(index => new NPC { whoAmI = index }).ToArray();
        var rod = new DerpyRod { SelectedAIMode = DerpyRodAIMode.Follow, SelectedCondition = DerpyRodCondition.None,
            SelectedDurationSeconds = 120, SelectedHealthPercent = 50 };
        var item = new Item { type = ItemID.DirtBlock };
        typeof(ModItem).GetProperty("Entity", All).SetValue(rod, item);
        typeof(Item).GetProperty("ModItem", All).SetValue(item, rod);
        owner.inventory[0] = item;
        Register(rod);
        Register(new DerpyRodGlobalNPC());

        Check(DerpyRodUISystem.MaximumSpawnCount == GameMain.maxNPCs && GameMain.maxNPCs == 200,
            "selector uses the installed Terraria limit of 200 NPCs");
        var saved = new TagCompound();
        rod.SelectedSpawnCount = 137; rod.SaveData(saved);
        var restored = new DerpyRod(); restored.LoadData(saved);
        Check(restored.SelectedSpawnCount == 137, "count survives rod save and load");
        saved.Remove("SpawnCount"); restored.LoadData(saved);
        Check(restored.SelectedSpawnCount == 1, "older rods default to one enemy");
        foreach (int value in new[] { int.MinValue, 0, 1, 137, 200, 201, int.MaxValue })
        {
            saved["SpawnCount"] = value; restored.LoadData(saved);
            DerpyRodUISystem.SelectedSpawnCount = value;
            Check(restored.SelectedSpawnCount == Math.Clamp(value, 1, GameMain.maxNPCs)
                && DerpyRodUISystem.SelectedSpawnCount == Math.Clamp(value, 1, GameMain.maxNPCs), "saved and selected counts clamp: " + value);
        }

        int calls = 0, snapshots = 0;
        bool failSpawn = false;
        var spawned = new List<int>();
        MethodInfo spawn = typeof(NPC).GetMethod("NewNPC", All);
        Func<IEntitySource, int, int, int, int, float, float, float, float, int, int> createNPC =
            (source, x, y, type, start, ai0, ai1, ai2, ai3, target) =>
            {
                calls++;
                if (failSpawn) return GameMain.maxNPCs;
                int index = Array.FindIndex(GameMain.npc, 0, GameMain.maxNPCs, npc => !npc.active);
                if (index < 0) throw new InvalidOperationException("attempted to spawn into a full NPC pool");
                var npc = new NPC { active = true, whoAmI = index, type = type, life = 1000, lifeMax = 1000, width = 40, height = 40 };
                npc.Center = new Vector2(x, y);
                var global = new DerpyRodGlobalNPC();
                global.SetDefaults(npc);
                FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
                Type entry = globals.FieldType.GetElementType();
                Array entries = Array.CreateInstance(entry, 1);
                entries.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)0, global }, null), 0);
                globals.SetValue(npc, entries);
                GameMain.npc[index] = npc;
                spawned.Add(index);
                return index;
            };
        MethodInfo send = typeof(NetMessage).GetMethod("SendData", All);
        Snapshot sync = (type, remote, ignore, text, index, n2, n3, n4, n5, n6, n7) =>
        {
            Check(type == MessageID.SyncNPC && remote == -1 && ignore == -1 && spawned.Contains(index),
                "each server spawn broadcasts its NPC to all clients");
            snapshots++;
        };
        var mod = new SariaMod.SariaMod();
        typeof(SariaMod.SariaMod).GetProperty("Instance", All).SetValue(null, mod);
        var starts = new Dictionary<ModPacket, long>();
        byte[] payload = null;
        MethodInfo getPacket = typeof(Mod).GetMethod("GetPacket", All);
        Func<Mod, int, ModPacket> packetFactory = (_, capacity) =>
        {
            ConstructorInfo ctor = typeof(ModPacket).GetConstructors(All).Single();
            object[] values = ctor.GetParameters().Select(parameter => Convert.ChangeType(parameter.Name == "capacity" ? 256 : 0, parameter.ParameterType)).ToArray();
            var packet = (ModPacket)ctor.Invoke(values);
            starts[packet] = packet.BaseStream.Position;
            return packet;
        };
        MethodInfo sendPacket = typeof(ModPacket).GetMethod("Send", All);
        Action<ModPacket, int, int> capturePacket = (packet, _, _) =>
            payload = ((MemoryStream)packet.BaseStream).ToArray().Skip((int)starts[packet]).ToArray();
        HookEndpointManager.Add(spawn, createNPC);
        HookEndpointManager.Add(send, sync);
        HookEndpointManager.Add(getPacket, packetFactory);
        HookEndpointManager.Add(sendPacket, capturePacket);
        void Clear()
        {
            foreach (NPC npc in GameMain.npc) npc.active = false;
            calls = snapshots = 0; spawned.Clear();
        }
        int Batch(int count) => (int)Call("SpawnBatchOnServer", owner, owner.Center, 0,
            DerpyRodAIMode.Follow, DerpyRodCondition.None, 120, 50, count);
        void Deliver(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            Check(reader.ReadByte() == 22, "request retains packet ID 22");
            Call("HandlePacket", reader, 0);
        }
        try
        {
            foreach (int count in new[] { 1, 7, 100, 200 })
            {
                Clear(); rod.SelectedSpawnCount = count; rod.UseItem(owner);
                Check(calls == count && spawned.Distinct().Count() == count && spawned.All(index =>
                {
                    NPC npc = GameMain.npc[index];
                    DerpyRodGlobalNPC global = npc.GetGlobalNPC<DerpyRodGlobalNPC>();
                    return npc.Center == GameMain.MouseWorld && npc.type == NPCID.Derpling && npc.life == 500
                        && global.IsDerpyRodSpawned && global.OwnerPlayerIndex == 0 && global.AIMode == DerpyRodAIMode.Follow
                        && global.Condition == DerpyRodCondition.None && global.DurationSeconds == 120 && npc.netUpdate;
                }), "one rod use spawns the selected batch and applies settings to every enemy: " + count);
            }
            foreach (int occupied in new[] { 1, 197, 200 })
            {
                Clear();
                for (int i = 0; i < occupied; i++) GameMain.npc[i].active = true;
                NPC[] existing = GameMain.npc.Take(occupied).ToArray();
                Check(Batch(200) == 200 - occupied && calls == 200 - occupied
                    && existing.Select((npc, index) => ReferenceEquals(npc, GameMain.npc[index]) && npc.active).All(value => value),
                    "batch respects occupied NPC slots without replacing existing enemies: " + occupied);
                Check(Batch(200) == 0 && calls == 200 - occupied, "full NPC pool issues no additional spawn");
            }
            Clear(); failSpawn = true;
            GameMain.npc[GameMain.maxNPCs].active = true;
            Check(Batch(200) == 0 && calls == 1, "native spawn failure stops immediately and rejects Terraria's sentinel slot");
            failSpawn = false;
            foreach (int invalid in new[] { int.MinValue, 0, 201, int.MaxValue })
            {
                Clear(); Check(Batch(invalid) == 0 && calls == 0, "invalid batch size is rejected: " + invalid);
            }
            Clear(); owner.altFunctionUse = 2; rod.UseItem(owner); owner.altFunctionUse = 0;
            Check(calls == 0, "opening the menu never spawns enemies");
            GameMain.myPlayer = 1; rod.UseItem(owner); GameMain.myPlayer = 0;
            Check(calls == 0, "remote item use cannot duplicate a batch");
            GameMain.netMode = NetmodeID.MultiplayerClient;
            rod.SelectedSpawnCount = 137; rod.UseItem(owner);
            Check(calls == 0 && payload != null && payload.Length == 17, "client sends one counted request without spawning locally");
            using (var reader = new BinaryReader(new MemoryStream(payload, 1, payload.Length - 1)))
            {
                LastSentPacketRecord.Begin("DerpyRodSpawnRequest");
                PacketSchema.Replay(22, reader);
                Check(LastSentPacketRecord.TotalBytes == 16 && LastSentPacketRecord.Fields.Last().Name == "spawnCount"
                    && LastSentPacketRecord.Fields.Last().Value == "137", "packet inspector reads the requested count");
            }
            Check(Batch(137) == 0 && calls == 0, "client cannot execute the server spawning path");
            GameMain.netMode = NetmodeID.Server;
            Clear(); Deliver(payload);
            Check(calls == 137 && snapshots == 137, "server creates and broadcasts exactly the requested batch");
            foreach (short invalid in new short[] { -1, 0, 201, short.MaxValue })
            {
                Clear(); byte[] bad = (byte[])payload.Clone();
                Array.Copy(BitConverter.GetBytes(invalid), 0, bad, bad.Length - 2, 2);
                Deliver(bad); Check(calls == 0, "server rejects an invalid wire count: " + invalid);
            }
            for (int length = 1; length < payload.Length; length++)
            {
                Clear(); Deliver(payload.Take(length).ToArray());
                Check(calls == 0, "truncated request cannot partially spawn a batch: " + length);
            }
            Console.WriteLine($"Passed {checks} Derpy Rod count persistence, item use, pool limit and multiplayer checks.");
        }
        finally
        {
            HookEndpointManager.Remove(sendPacket, capturePacket);
            HookEndpointManager.Remove(getPacket, packetFactory);
            HookEndpointManager.Remove(send, sync);
            HookEndpointManager.Remove(spawn, createNPC);
            GameMain.netMode = NetmodeID.SinglePlayer;
        }
    }
}
