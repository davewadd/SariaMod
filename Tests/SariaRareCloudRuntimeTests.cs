using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static class SariaRareCloudRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static;
    private static Type networking;
    private static Type cloudSystem;
    private static Type sharedCloudType;
    private static Type snapshotType;
    private static Type stateType;
    private static Type protocol;
    private static readonly List<int> authorityRecipientsExcluded = new();
    private static readonly List<(object Snapshot, int Excluded)> snapshotsSent = new();
    private static int passed;
    private static int originalRareRollCalls;

    public static int Main(string[] args)
    {
        string install = args.Length > 0 ? args[0]
            : @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("Native", StringComparison.OrdinalIgnoreCase)).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(candidate => Path.GetFileNameWithoutExtension(candidate) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try
        {
            InitializeAndRun();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializeAndRun()
    {
        string workspace = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(workspace, "SariaMod.csproj")))
        {
            DirectoryInfo parent = Directory.GetParent(workspace);
            if (parent == null) throw new InvalidOperationException("Run this harness from the SariaMod workspace.");
            workspace = parent.FullName;
        }
        string records = Path.Combine(workspace, "Performance", "Temporary", "Logs");
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, records);
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, records);

        Assembly mod = typeof(SariaMod.Items.SariaCloudSystem).Assembly;
        networking = mod.GetType("SariaMod.Netcode.SariaRareCloudNetworking", true);
        cloudSystem = mod.GetType("SariaMod.Items.SariaCloudSystem", true);
        sharedCloudType = mod.GetType("SariaMod.Netcode.SariaRareCloud", true);
        snapshotType = mod.GetType("SariaMod.Netcode.SariaRareCloudSnapshot", true);
        stateType = mod.GetType("SariaMod.Netcode.SariaRareCloudState", true);
        protocol = mod.GetType("SariaMod.Netcode.SariaRareCloudProtocol", true);
        Console.WriteLine($"Engine: {typeof(Cloud).Assembly.Location}, MVID={typeof(Cloud).Module.ModuleVersionId}");
        Console.WriteLine($"Mod: {mod.Location}, MVID={mod.ManifestModule.ModuleVersionId}");

        GameMain.gameMenu = false;
        GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.myPlayer = 1;
        GameMain.screenWidth = 1920;
        GameMain.screenPosition = new Vector2(1000f, 0f);
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(1234);
        InitializeTextures();
        CheckNativeClone();
        CheckRareRollAuthority();
        CheckSnapshotApplication();

        using Hook authorityHook = new Hook(networking.GetMethod("SendAuthority", All),
            typeof(SariaRareCloudRuntimeTests).GetMethod(nameof(RecordAuthority), All));
        DynamicMethod recordSnapshot = new DynamicMethod("CaptureRareCloudSnapshot", typeof(void),
            new[] { snapshotType, typeof(int) }, typeof(SariaRareCloudRuntimeTests), true);
        ILGenerator il = recordSnapshot.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(SariaRareCloudRuntimeTests).GetMethod(nameof(RecordSnapshot), All));
        il.Emit(OpCodes.Ret);
        using Hook snapshotHook = new Hook(networking.GetMethod("SendSnapshot", All), recordSnapshot);
        CheckIdentityLifecycleAndCadence();
        CheckServerAuthority();
        CheckClientAuthority();
        Call(networking, "Reset");
        Console.WriteLine($"Passed {passed} rare cloud runtime checks without opening a game or socket.");
    }

    private static void InitializeTextures()
    {
        Texture2D texture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        GC.SuppressFinalize(texture);
        typeof(Texture2D).GetField("<Width>k__BackingField", All).SetValue(texture, 100);
        typeof(Texture2D).GetField("<Height>k__BackingField", All).SetValue(texture, 60);
        Asset<Texture2D> asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>),
            All, null, new object[] { "rare-cloud-runtime-fixture" }, null);
        foreach (FieldInfo field in typeof(Asset<Texture2D>).GetFields(All))
        {
            if (field.IsStatic) continue;
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        TextureAssets.Cloud = Enumerable.Repeat(asset, CloudID.Count + 2).ToArray();
        Check(TextureAssets.Cloud[CloudID.Rare_Bird].Width() == 100
            && TextureAssets.Cloud[CloudID.Count + 1].Height() == 60,
            "in-memory vanilla and custom cloud assets expose dimensions without a graphics device");
    }

    private static void CheckNativeClone()
    {
        Cloud ordinary = new Cloud
        {
            active = true, type = CloudID.Rare_Bird, position = new Vector2(345.5f, -25.5f),
            scale = 1.3f, rotation = 0.01f, rSpeed = 0.0002f, sSpeed = -0.001f,
            Alpha = 0.75f, kill = true, spriteDir = SpriteEffects.FlipHorizontally,
            width = 130, height = 78
        };
        Cloud shared = (Cloud)Call(sharedCloudType, "Copy", ordinary);
        Set(shared, "Id", 123u);
        Set(shared, "Epoch", 12u);
        Cloud clone = (Cloud)shared.Clone();
        Check(clone.GetType() == sharedCloudType && !ReferenceEquals(shared, clone)
            && Get<uint>(clone, "Id") == 123 && Get<uint>(clone, "Epoch") == 12,
            "real vanilla Cloud.Clone retains the synchronization subclass and both identities");
        Check(EqualCloudFields(ordinary, clone), "real vanilla Cloud.Clone retains every engine cloud field");
    }

    private static void CheckRareRollAuthority()
    {
        Call(networking, "Reset");
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.myPlayer = 1;
        SetStatic(networking, "authorityPlayer", 0);
        MethodInfo roll = cloudSystem.GetMethod("RollRareCloud", All);
        Delegate original = Delegate.CreateDelegate(roll.GetParameters()[0].ParameterType,
            typeof(SariaRareCloudRuntimeTests).GetMethod(nameof(OriginalRareRoll), All));
        originalRareRollCalls = 0;
        SetStatic(cloudSystem, "cloudBeingAdded", new Cloud { type = CloudID.Cirrus5 });
        int followerType = (int)roll.Invoke(null, new object[] { original });
        Check(followerType == CloudID.Cirrus5 && originalRareRollCalls == 0,
            "follower rare roll keeps the already selected ordinary type without calling the rare generator");
        SetStatic(cloudSystem, "cloudBeingAdded", null);
        Check((int)roll.Invoke(null, new object[] { original }) == 0 && originalRareRollCalls == 0,
            "follower fallback remains a valid ordinary texture index");

        GameMain.dedServ = true;
        SetStatic(networking, "authorityPlayer", 1);
        Check((int)roll.Invoke(null, new object[] { original }) == CloudID.Rare_Bird
            && originalRareRollCalls == 1,
            "elected source preserves its original rare roll exactly once");
        GameMain.netMode = NetmodeID.SinglePlayer;
        Check((int)roll.Invoke(null, new object[] { original }) == CloudID.Rare_Bird
            && originalRareRollCalls == 2,
            "single-player preserves its original rare roll exactly once");
        GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.MultiplayerClient;
    }

    private static void CheckSnapshotApplication()
    {
        Call(networking, "Reset");
        ResetClouds(false);
        Cloud ordinary = GameMain.cloud[0];
        ordinary.active = true;
        ordinary.type = CloudID.Regular4;
        ordinary.position = new Vector2(22f, 44f);
        object first = State(1, CloudID.Rare_Bird, 345f, -25f, 1.3f, 0.01f, 0.0002f, 0.001f, 0.6f, 1, false);
        object second = State(2, CloudID.Count + 1, 1500f, 100f, 0.8f, -0.01f, -0.0001f, -0.001f, 0.3f, 0, true);
        object snapshot = Snapshot(4, 1, first, second);
        Call(networking, "ApplySnapshot", snapshot);
        Cloud rareOne = FindCloud(1);
        Cloud rareTwo = FindCloud(2);
        Check(CountRare() == 2 && rareOne != null && rareTwo != null,
            "snapshot creates its vanilla and custom rare population");
        Check(rareOne.position == new Vector2(345f, -25f) && rareOne.scale == 1.3f
            && rareOne.rotation == 0.01f && rareOne.rSpeed == 0.0002f && rareOne.sSpeed == 0.001f
            && rareOne.Alpha == 0.6f && rareOne.spriteDir == SpriteEffects.FlipHorizontally
            && !rareOne.kill && rareOne.width == 130 && rareOne.height == 78,
            "snapshot applies appearance, animation, opacity, direction and texture dimensions");
        Call(networking, "ApplySnapshot", snapshot);
        Check(CountRare() == 2 && ReferenceEquals(FindCloud(1), rareOne)
            && ReferenceEquals(FindCloud(2), rareTwo),
            "repeated snapshot updates existing identities without stacking clouds or replacing their objects");

        int originalSlot = Array.IndexOf(GameMain.cloud, rareOne);
        Cloud sortedClone = (Cloud)rareOne.Clone();
        GameMain.cloud[originalSlot] = sortedClone;
        Call(networking, "ApplySnapshot", snapshot);
        Check(CountRare() == 2 && ReferenceEquals(FindCloud(1), sortedClone),
            "snapshot recognizes identities after native scale sorting clones a cloud");

        Call(networking, "ApplySnapshot", Snapshot(4, 2, second));
        Check(CountRare() == 1 && !sortedClone.active && ReferenceEquals(FindCloud(2), rareTwo),
            "new manifest removes obsolete rare identities while retaining survivors");
        Call(networking, "ApplySnapshot", Snapshot(4, 3));
        Check(CountRare() == 0 && !rareTwo.active && ordinary.active
            && ReferenceEquals(GameMain.cloud[0], ordinary) && ordinary.type == CloudID.Regular4
            && ordinary.position == new Vector2(22f, 44f),
            "empty manifest removes obsolete rares and preserves the ordinary cloud");

        ResetClouds(true);
        Call(networking, "ApplySnapshot", snapshot);
        Cloud fullOne = FindCloud(1);
        Cloud fullTwo = FindCloud(2);
        Check(GameMain.cloud.Length == 200 && GameMain.cloud.Count(cloud => cloud.active) == 200
            && CountRare() == 2 && GameMain.cloud.Count(cloud => cloud.active && cloud.type < CloudID.Rare_Bird) == 198,
            "full 200-cloud population replaces ordinary slots instead of adding another population");
        Call(networking, "ApplySnapshot", snapshot);
        Check(GameMain.cloud.Count(cloud => cloud.active) == 200 && CountRare() == 2
            && ReferenceEquals(FindCloud(1), fullOne) && ReferenceEquals(FindCloud(2), fullTwo),
            "full-population repeated synchronization does not consume more ordinary slots");
    }

    private static void CheckServerAuthority()
    {
        Call(networking, "Reset");
        authorityRecipientsExcluded.Clear();
        snapshotsSent.Clear();
        GameMain.netMode = NetmodeID.Server;
        GameMain.dedServ = true;
        GameMain.player = new Player[256];
        GameMain.player[0] = new Player { active = true };
        GameMain.player[1] = new Player { active = true };
        Tick(1000);
        Call(networking, "Update");
        uint epoch = Static<uint>(networking, "epoch");
        Check(Static<int>(networking, "authorityPlayer") == 0 && epoch != 0
            && authorityRecipientsExcluded.Count == 1,
            "dedicated server elects one connected source without cloud assets or rendering");
        object snapshot = Snapshot(epoch, 1, State(1, CloudID.Rare_Bird));
        ReceiveSnapshot(snapshot, 0);
        Check(Static<uint>(networking, "sequence") == 1 && snapshotsSent.Count == 1
            && snapshotsSent[0].Excluded == 0 && authorityRecipientsExcluded.Last() == 0,
            "valid source snapshot is accepted and both relay messages exclude the source to prevent feedback");
        object accepted = Static<object>(networking, "latestSnapshot");

        Tick(1040);
        ReceiveSnapshot(Snapshot(epoch, 2, State(2, CloudID.Rare_Bird)), 1);
        Check(ReferenceEquals(Static<object>(networking, "latestSnapshot"), accepted)
            && snapshotsSent.Count == 1, "server rejects a non-source client's competing cloud population");
        ReceiveSnapshot(Snapshot(epoch + 1, 2, State(2, CloudID.Rare_Bird)), 0);
        ReceiveSnapshot(snapshot, 0);
        Check(ReferenceEquals(Static<object>(networking, "latestSnapshot"), accepted)
            && snapshotsSent.Count == 1, "server rejects wrong epochs and duplicate sequences");

        Tick(1001);
        ReceiveSnapshot(Snapshot(epoch, 2, State(2, CloudID.Rare_Bird)), 0);
        Check(Static<uint>(networking, "sequence") == 1 && snapshotsSent.Count == 1,
            "server rejects source publications arriving inside its flood bound");
        Tick(1040);
        ReceiveSnapshot(Snapshot(epoch, 2, State(2, CloudID.Rare_Bird)), 0);
        Check(Static<uint>(networking, "sequence") == 2 && snapshotsSent.Count == 2,
            "server accepts the next source snapshot after the publication bound");

        GameMain.player[0].active = false;
        SetStatic(networking, "serverPollTicks", 60);
        Tick(1100);
        Call(networking, "Update");
        Check(Static<int>(networking, "authorityPlayer") == 1
            && Static<uint>(networking, "epoch") != epoch && Static<uint>(networking, "sequence") == 0
            && Static<object>(networking, "latestSnapshot") == null,
            "source departure elects one successor and resets the old epoch and snapshot");
    }

    private static void CheckIdentityLifecycleAndCadence()
    {
        ResetClouds(false);
        Call(networking, "Reset");
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = false;
        GameMain.myPlayer = 0;
        GameMain.player = new Player[256];
        GameMain.player[0] = new Player { active = true };
        SetStatic(networking, "authorityPlayer", 0);
        SetStatic(networking, "epoch", 7u);
        Cloud reused = (Cloud)Call(sharedCloudType, "Copy", new Cloud
            { active = true, type = CloudID.Rare_Bird, scale = 0.8f, Alpha = 1f });
        Cloud survivor = (Cloud)Call(sharedCloudType, "Copy", new Cloud
            { active = true, type = CloudID.Rare_Bunny, scale = 0.9f, Alpha = 1f });
        Set(reused, "Id", 100u);
        Set(reused, "Epoch", 7u);
        Set(survivor, "Id", 101u);
        Set(survivor, "Epoch", 7u);
        GameMain.cloud[0] = reused;
        GameMain.cloud[1] = survivor;
        Call(networking, "MarkSpawned", reused);
        Check(Get<uint>(reused, "Id") == 0 && Get<uint>(reused, "Epoch") == 0
            && Static<bool>(networking, "dirty"),
            "recycled source cloud discards its old identity and queues one coalesced publication");
        Call(networking, "PublishSnapshot");
        uint firstIdentity = Get<uint>(reused, "Id");
        Check(firstIdentity != 0 && firstIdentity != Get<uint>(survivor, "Id")
            && Get<uint>(reused, "Epoch") == 7,
            "recycled cloud receives a fresh identity without changing an existing survivor");
        Call(networking, "MarkSpawned", reused);
        Call(networking, "PublishSnapshot");
        Check(Get<uint>(reused, "Id") != firstIdentity && Get<uint>(reused, "Id") != Get<uint>(survivor, "Id"),
            "a second recycle cannot reuse either active rare identity");

        SetStatic(networking, "authorityPlayer", 1);
        SetStatic(networking, "dirty", false);
        uint retained = Get<uint>(reused, "Id");
        Call(networking, "MarkSpawned", reused);
        Check(Get<uint>(reused, "Id") == retained && !Static<bool>(networking, "dirty"),
            "follower cloud events cannot replace source identities or start publications");

        Call(networking, "Reset");
        Check(Get<uint>(reused, "Id") == 0 && Get<uint>(reused, "Epoch") == 0
            && Get<uint>(survivor, "Id") == 0 && Get<uint>(survivor, "Epoch") == 0
            && reused.active && survivor.active,
            "world lifecycle clears retained identities while preserving visual cloud state");
        SetStatic(networking, "authorityPlayer", 0);
        SetStatic(networking, "epoch", 1u);
        Call(networking, "PublishSnapshot");
        Check(Get<uint>(reused, "Id") != 0 && Get<uint>(survivor, "Id") != 0
            && Get<uint>(reused, "Id") != Get<uint>(survivor, "Id")
            && Get<uint>(reused, "Epoch") == 1 && Get<uint>(survivor, "Epoch") == 1,
            "new world epoch assigns distinct fresh identities to retained clouds");

        Call(networking, "Reset");
        SetStatic(networking, "authorityPlayer", 0);
        SetStatic(networking, "epoch", 11u);
        snapshotsSent.Clear();
        Tick(2000);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 1, "source publishes its initial rare manifest once");
        for (int i = 0; i < 50; i++) Call(networking, "MarkSpawned", reused);
        Tick(2059);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 1, "fifty spawn notices cannot bypass the one-second publication bound");
        Tick(2060);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 2 && !Static<bool>(networking, "dirty"),
            "spawn burst becomes exactly one publication at the permitted tick");
        Tick(2659);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 2, "unchanged source waits through the periodic recovery interval");
        Tick(2660);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 3, "unchanged source publishes recovery exactly ten seconds later");

        Call(networking, "OnCloudsReset");
        Check(snapshotsSent.Count == 3 && Static<bool>(networking, "dirty"),
            "source cloud reset queues a shared update without sending inside the reset loop");
        Tick(2719);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 3 && Static<bool>(networking, "dirty"),
            "source reset remains queued until the publication throttle expires");
        Tick(2720);
        Call(networking, "Update");
        Check(snapshotsSent.Count == 4 && !Static<bool>(networking, "dirty"),
            "source reset becomes one publication after the throttle expires");

        Action update = (Action)networking.GetMethod("Update", All).CreateDelegate(typeof(Action));
        MeasureIdleUpdates(update, "source");
        SetStatic(networking, "authorityPlayer", 1);
        MeasureIdleUpdates(update, "follower");
    }

    private static void MeasureIdleUpdates(Action update, string role)
    {
        const int iterations = 10000;
        for (int i = 0; i < 1000; i++) update();
        long started = Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) update();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        double milliseconds = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
        Console.WriteLine($"Idle {role}: {iterations} direct Update calls, {allocated} allocated bytes, {milliseconds:F3} ms.");
        Check(allocated == 0, $"idle {role} update path allocates zero bytes across {iterations} calls");
    }

    private static void CheckClientAuthority()
    {
        Call(networking, "Reset");
        GameMain.netMode = NetmodeID.MultiplayerClient;
        GameMain.dedServ = false;
        GameMain.myPlayer = 2;
        ReceiveAuthority(0, 5);
        Check(Static<int>(networking, "authorityPlayer") == 0 && Static<uint>(networking, "epoch") == 5,
            "client accepts its first server source election");
        ReceiveAuthority(1, 4);
        ReceiveAuthority(1, 5);
        Check(Static<int>(networking, "authorityPlayer") == 0 && Static<uint>(networking, "epoch") == 5,
            "client rejects stale elections and a conflicting owner inside the same epoch");
        ReceiveSnapshot(Snapshot(5, 1, State(1, CloudID.Rare_Bird)), 255);
        object accepted = Static<object>(networking, "pendingSnapshot");
        Check(accepted != null && Static<uint>(networking, "sequence") == 1,
            "follower queues the valid server rare manifest");
        ReceiveSnapshot(Snapshot(4, 2, State(2, CloudID.Rare_Bird)), 255);
        ReceiveSnapshot(Snapshot(5, 1, State(2, CloudID.Rare_Bird)), 255);
        Check(ReferenceEquals(Static<object>(networking, "pendingSnapshot"), accepted),
            "follower ignores obsolete epochs and duplicate manifests");
        ReceiveAuthority(1, 6);
        Check(Static<int>(networking, "authorityPlayer") == 1 && Static<uint>(networking, "epoch") == 6
            && Static<uint>(networking, "sequence") == 0 && Static<object>(networking, "pendingSnapshot") == null,
            "new source epoch discards the previous pending population");
    }

    private static int OriginalRareRoll()
    {
        originalRareRollCalls++;
        return CloudID.Rare_Bird;
    }

    private static void RecordAuthority(int ignoreClient) => authorityRecipientsExcluded.Add(ignoreClient);
    private static void RecordSnapshot(object snapshot, int ignoreClient) => snapshotsSent.Add((snapshot, ignoreClient));

    private static object State(uint id, byte type, float x = 345f, float y = -25f, float scale = 1.3f,
        float rotation = 0.01f, float rotationSpeed = 0.0002f, float scaleSpeed = 0f,
        float alpha = 1f, byte direction = 0, bool kill = false)
    {
        return Activator.CreateInstance(stateType, All, null, new object[] {
            id, type, x, y, scale, rotation, rotationSpeed, scaleSpeed, alpha, direction, kill }, null);
    }

    private static object Snapshot(uint epoch, uint sequence, params object[] states)
    {
        Array values = Array.CreateInstance(stateType, states.Length);
        for (int i = 0; i < states.Length; i++) values.SetValue(states[i], i);
        return Activator.CreateInstance(snapshotType, All, null,
            new object[] { epoch, sequence, 1000f, (ushort)1920, values }, null);
    }

    private static void ReceiveSnapshot(object snapshot, int sender)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write((byte)1);
            Call(protocol, "WriteSnapshot", writer, snapshot);
        }
        stream.Position = 0;
        using BinaryReader reader = new BinaryReader(stream);
        Call(networking, "HandlePacket", reader, sender);
    }

    private static void ReceiveAuthority(short owner, uint epoch)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write((byte)0);
            writer.Write(owner);
            writer.Write(epoch);
        }
        stream.Position = 0;
        using BinaryReader reader = new BinaryReader(stream);
        Call(networking, "HandlePacket", reader, 255);
    }

    private static void ResetClouds(bool active)
    {
        GameMain.cloud = new Cloud[200];
        for (int i = 0; i < GameMain.cloud.Length; i++)
            GameMain.cloud[i] = new Cloud { active = active, type = i % CloudID.Rare_Bird, scale = 0.8f };
    }

    private static Cloud FindCloud(uint id) => GameMain.cloud.FirstOrDefault(cloud => cloud.active
        && cloud.GetType() == sharedCloudType && Get<uint>(cloud, "Id") == id);
    private static int CountRare() => GameMain.cloud.Count(cloud => cloud != null && cloud.active
        && cloud.type >= CloudID.Rare_Bird && cloud.type <= CloudID.Count + 1);
    private static bool EqualCloudFields(Cloud expected, Cloud actual) => typeof(Cloud).GetFields(All)
        .Where(field => !field.IsStatic).All(field => Equals(field.GetValue(expected), field.GetValue(actual)));
    private static object Call(Type type, string method, params object[] arguments) => type.GetMethod(method, All).Invoke(null, arguments);
    private static T Get<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
    private static void Set(object value, string name, object field) => value.GetType().GetField(name, All).SetValue(value, field);
    private static T Static<T>(Type type, string name) => (T)type.GetField(name, All).GetValue(null);
    private static void SetStatic(Type type, string name, object value) => type.GetField(name, All).SetValue(null, value);
    private static void Tick(uint value) => typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, value);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + message);
        passed++;
        Console.WriteLine("PASS: " + message);
    }
}
