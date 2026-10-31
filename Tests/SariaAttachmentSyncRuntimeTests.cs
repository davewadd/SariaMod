using System;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

// Main wires RunBaseline before rebuilding the mod, then Run against the new DLL.
// The real Projectile.Update runs up to AI, including its netUpdate reset. Only
// unrelated projectile AI and the remainder of the tick are replaced. Packet
// roundtrips use the compiled global hooks and engine BitWriter/BitReader in memory.
internal static class SariaAttachmentSyncRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private const int Owner = 7;
    private static readonly Type AttachmentType = typeof(Saria).Assembly.GetType(
        "SariaMod.Items.Strange.SariaAttackAttachmentGlobalProjectile", true);
    private static readonly MethodInfo Configure = AttachmentType.GetMethod("Configure", All);
    private static readonly MethodInfo ResetAttachment = AttachmentType.GetMethod("Reset", All);
    private static GlobalProjectile currentAttachment;
    private static bool enteredAI;
    private static bool syncAtAIEntry;
    private static int checks;

    private sealed class EndOfAI : Exception { }

    private sealed class World
    {
        internal readonly Projectile[] Projectiles = new Projectile[Main.maxProjectiles + 1];
        internal readonly GlobalProjectile Attachment = (GlobalProjectile)Activator.CreateInstance(AttachmentType);
        internal readonly int Mode;
        internal readonly int LocalPlayer;
        internal readonly Projectile Parent;
        internal readonly Projectile Ball;

        internal World(int mode, int localPlayer, int parentSlot, int ballSlot, int direction = 1)
        {
            Mode = mode;
            LocalPlayer = localPlayer;
            for (int i = 0; i < Projectiles.Length; i++)
                Projectiles[i] = new Projectile { whoAmI = i };
            Parent = NewParent(parentSlot, Owner, 123, direction);
            Projectiles[parentSlot] = Parent;
            // The owner's parent slot resolves to a wrong-owner Saria remotely.
            if (parentSlot != 11) Projectiles[11] = NewParent(11, Owner + 1, 123, direction);
            Projectiles[13] = NewParent(13, Owner, 999, direction);
            Ball = new Projectile { active = true, whoAmI = ballSlot, identity = 124,
                owner = Owner, type = 0, width = 88, height = 88, scale = 1f,
                position = new Vector2(1600f, 1600f), timeLeft = 600,
                ignoreWater = true, tileCollide = false, penetrate = -1 };
            Bind(new WaterBall(), Ball);
            Ball.ai[0] = 11f;
            Ball.ai[1] = 1f;
            Projectiles[ballSlot] = Ball;
        }

        internal void Activate()
        {
            Main.projectile = Projectiles;
            Main.netMode = Mode;
            Main.myPlayer = LocalPlayer;
            Main.dedServ = Mode == NetmodeID.Server;
        }
    }

    private static Projectile NewParent(int slot, int owner, int identity, int direction)
    {
        var projectile = new Projectile { active = true, whoAmI = slot, owner = owner,
            identity = identity, width = 40, height = 60, scale = 1f,
            position = new Vector2(1600f), spriteDirection = direction, frame = 45 };
        Bind(new Saria { Transform = 1, ChannelAttack = 0, AttackSequenceId = 19 }, projectile);
        projectile.ai[0] = 2f;
        return projectile;
    }

    private static void Bind(ModProjectile mod, Projectile projectile)
    {
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: attachment sync: " + message);
        checks++;
        Console.WriteLine("PASS: attachment sync: " + message);
    }

    private static object Field(World world, string name) => AttachmentType.GetField(name, All).GetValue(world.Attachment);
    private static string Phase(World world) => Field(world, "phase").ToString();
    private static void ConfigureOwner(World world)
    {
        world.Activate();
        Configure.Invoke(world.Attachment, new object[] { world.Ball, world.Parent, 45, 51 });
    }

    private static void AtAI(Projectile projectile)
    {
        enteredAI = true;
        syncAtAIEntry = projectile.netUpdate;
        currentAttachment.PreAI(projectile);
        throw new EndOfAI();
    }

    private static void IgnoreLog(string tag, string message) { }

    private static bool Tick(World world)
    {
        world.Activate();
        currentAttachment = world.Attachment;
        enteredAI = false;
        typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, (uint)(Main.GameUpdateCount + 1));
        try { world.Ball.Update(world.Ball.whoAmI); }
        catch (EndOfAI) { }
        if (!enteredAI)
            throw new InvalidOperationException($"Attachment fixture did not reach engine AI: "
                + $"mode={world.Mode}, active={world.Ball.active}, owner={world.Ball.owner}, "
                + $"slot={world.Ball.whoAmI}, timeLeft={world.Ball.timeLeft}.");
        Assert(!syncAtAIEntry, "installed engine clears netUpdate before attachment PreAI");
        return world.Ball.netUpdate;
    }

    private static byte[] Send(World world)
    {
        world.Activate();
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        var bits = new BitWriter();
        world.Attachment.SendExtraAI(world.Ball, bits, writer);
        writer.Flush();
        using var packet = new MemoryStream();
        using var packetWriter = new BinaryWriter(packet);
        bits.Flush(packetWriter);
        packetWriter.Write(data.ToArray());
        packetWriter.Flush();
        return packet.ToArray();
    }

    private static void Receive(World world, byte[] packet)
    {
        world.Activate();
        using var stream = new MemoryStream(packet);
        using var reader = new BinaryReader(stream);
        var bits = new BitReader(reader);
        world.Attachment.ReceiveExtraAI(world.Ball, bits, reader);
        Assert(stream.Position == stream.Length && bits.BitsRead == bits.MaxBits,
            "attachment payload is fully consumed");
    }

    private static void Fixture(Action action)
    {
        Projectile[] savedProjectiles = Main.projectile;
        Player savedPlayer = Main.player[Owner];
        int savedMode = Main.netMode, savedLocal = Main.myPlayer;
        bool savedDedicated = Main.dedServ;
        object savedClock = typeof(Main).GetField("_gameUpdateCount", All).GetValue(null);
        MethodInfo aiMethod = typeof(Projectile).GetMethod("AI", Type.EmptyTypes);
        MethodInfo logMethod = typeof(Saria).Assembly.GetType("SariaMod.Diagnostics.SariaDebug", true)
            .GetMethod("LogSilent", All);
        Action<Projectile> aiHandler = AtAI;
        Action<string, string> logHandler = IgnoreLog;
        bool aiHooked = false, logHooked = false;
        try
        {
            HookEndpointManager.Add(aiMethod, aiHandler);
            aiHooked = true;
            HookEndpointManager.Add(logMethod, logHandler);
            logHooked = true;
            checks = 0;
            Main.player[Owner] = new Player { active = true };
            Console.WriteLine($"Attachment mod={typeof(Saria).Assembly.Location}, MVID={typeof(Saria).Module.ModuleVersionId}");
            Console.WriteLine($"Attachment engine={typeof(Projectile).Assembly.Location}, MVID={typeof(Projectile).Module.ModuleVersionId}");
            action();
            Console.WriteLine($"Completed {checks} attachment synchronization checks.");
        }
        finally
        {
            if (logHooked) HookEndpointManager.Remove(logMethod, logHandler);
            if (aiHooked) HookEndpointManager.Remove(aiMethod, aiHandler);
            currentAttachment = null;
            Main.projectile = savedProjectiles;
            Main.player[Owner] = savedPlayer;
            Main.netMode = savedMode;
            Main.myPlayer = savedLocal;
            Main.dedServ = savedDedicated;
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, savedClock);
        }
    }

    public static void RunBaseline() => Fixture(() =>
    {
        var owner = new World(NetmodeID.MultiplayerClient, Owner, 11, 12);
        var server = new World(NetmodeID.Server, 255, 55, 56);
        var observer = new World(NetmodeID.MultiplayerClient, Owner + 1, 77, 78);
        // NewProjectile's immediate packet precedes Configure in the helper.
        byte[] initialPacket = Send(owner);
        Receive(server, initialPacket);
        Receive(observer, Send(server));
        ConfigureOwner(owner);
        Assert(owner.Ball.netUpdate && Phase(owner) == "FollowingHand", "old Configure requests a sync outside child AI");
        byte[] configuredPacket = Send(owner);
        Assert(!Tick(owner), "NEGATIVE CONTROL: old DLL loses Configure sync at real engine reset");
        Assert(Phase(server) == "None" && Phase(observer) == "None", "initial packet leaves both replicas unattached");
        Vector2 remoteCenter = observer.Ball.Center;
        for (int frame = 45; frame <= 50; frame++)
        {
            owner.Parent.frame = server.Parent.frame = observer.Parent.frame = frame;
            Assert(!Tick(owner), "old owner does not request configured attachment during hold");
            Tick(server);
            Tick(observer);
        }
        Assert(observer.Ball.Center == remoteCenter && owner.Ball.Center != remoteCenter,
            "NEGATIVE CONTROL: observer remains stationary while owner follows hand");
        Receive(server, configuredPacket);
        Receive(observer, Send(server));
        Tick(observer);
        Assert(Phase(observer) == "FollowingHand" && observer.Ball.Center != remoteCenter
            && (int)Field(observer, "parentWhoAmI") == 77,
            "positive control: existing serialized metadata enables observer hand follow at a different slot");
    });

    private static void CheckRoundtrip(int direction)
    {
        var owner = new World(NetmodeID.MultiplayerClient, Owner, 11, 12, direction);
        var server = new World(NetmodeID.Server, 255, 55, 56, direction);
        var observer = new World(NetmodeID.MultiplayerClient, Owner + 1, 77, 78, direction);
        Receive(server, Send(owner));
        Receive(observer, Send(server));
        ConfigureOwner(owner);
        Assert(Tick(owner), "first owner PreAI reasserts the configured sync after engine reset");
        Receive(server, Send(owner));
        Receive(observer, Send(server));
        foreach (World remote in new[] { server, observer })
        {
            Assert(Phase(remote) == "FollowingHand" && (int)Field(remote, "parentOwner") == Owner
                && (int)Field(remote, "parentIdentity") == 123 && (int)Field(remote, "expectedAttackSequence") == 19
                && (int)Field(remote, "spawnFrame") == 45 && (int)Field(remote, "exitFrame") == 51,
                "owner/server/observer roundtrip preserves attachment identity and attack interval");
        }
        Vector2 observerStart = observer.Ball.Center;
        for (int frame = 45; frame <= 50; frame++)
        {
            owner.Parent.frame = server.Parent.frame = observer.Parent.frame = frame;
            Vector2 observerBefore = observer.Ball.Center;
            Assert(!Tick(owner), "initial sync latch is consumed once during uninterrupted hold");
            Assert(!Tick(server) && !Tick(observer), "server and observer follow without requesting authority");
            Assert(Phase(observer) == "FollowingHand" && !observer.Attachment.ShouldUpdatePosition(observer.Ball)
                && observer.Ball.Center != observerBefore && observer.Ball.velocity == Vector2.Zero,
                $"observer follows frame {frame}, direction {direction}, without starting flight");
        }
        Assert(observer.Ball.Center != observerStart && (int)Field(server, "parentWhoAmI") == 55
            && (int)Field(observer, "parentWhoAmI") == 77, "remote lookup ignores owner's slot and wrong-owner/wrong-identity decoys");
        server.Parent.frame = observer.Parent.frame = 51;
        Assert(!Tick(server) && !Tick(observer) && Phase(server) == "FollowingHand" && Phase(observer) == "FollowingHand",
            "remote frame 51 cannot detach before owner's release snapshot");
        owner.Parent.frame = 51;
        Vector2 launchVelocity = new Vector2(direction * 6f, 0f);
        owner.Ball.velocity = launchVelocity;
        Assert(Tick(owner) && Phase(owner) == "Detached", "owner detaches and requests release snapshot at frame 51");
        // Vanilla snapshot fields arrive alongside ExtraAI.
        server.Ball.Center = observer.Ball.Center = owner.Ball.Center;
        server.Ball.velocity = observer.Ball.velocity = launchVelocity;
        Receive(server, Send(owner));
        Receive(observer, Send(server));
        Vector2 releaseCenter = observer.Ball.Center;
        Assert(!Tick(server) && !Tick(observer) && Phase(observer) == "Detached"
            && observer.Attachment.ShouldUpdatePosition(observer.Ball)
            && observer.Ball.Center == releaseCenter && observer.Ball.velocity == launchVelocity,
            "release roundtrip ends attachment and preserves authoritative launch state");
    }

    private static void CheckLatchEdges()
    {
        var owner = new World(NetmodeID.MultiplayerClient, Owner, 11, 12);
        ConfigureOwner(owner);
        owner.Parent.active = false;
        Assert(Tick(owner) && Phase(owner) == "FollowingHand", "pending sync precedes missing-parent early return");
        Assert(!Tick(owner), "missing-parent grace does not repeat initial sync");
        owner = new World(NetmodeID.MultiplayerClient, Owner, 11, 12);
        ConfigureOwner(owner);
        byte[] configured = Send(owner);
        Receive(owner, configured);
        Assert(!Tick(owner), "receiving configured state clears a local pending sync");
        ConfigureOwner(owner);
        Receive(owner, Send(new World(NetmodeID.MultiplayerClient, Owner, 11, 12)));
        Assert(!Tick(owner) && Phase(owner) == "None", "receiving unconfigured state resets pending sync");
        ConfigureOwner(owner);
        ResetAttachment.Invoke(owner.Attachment, null);
        Assert(!Tick(owner) && Phase(owner) == "None", "explicit Reset clears pending sync");
    }

    private static void CheckStartupAuthority()
    {
        MethodInfo shouldStart = typeof(WaterBall).GetMethod("ShouldStartActivePhase", All);
        FieldInfo startup = typeof(WaterBall).GetField("startupActive", All);
        FieldInfo timer = typeof(WaterBall).GetField("startupTimer", All);
        foreach (int role in new[] { 0, 1, 2, 3 })
        {
            int mode = role == 0 ? NetmodeID.SinglePlayer : role == 3 ? NetmodeID.Server : NetmodeID.MultiplayerClient;
            int local = role < 2 ? Owner : role == 2 ? Owner + 1 : 255;
            var world = new World(mode, local, role < 2 ? 11 : 77, 78);
            world.Activate();
            startup.SetValue(world.Ball.ModProjectile, true);
            timer.SetValue(world.Ball.ModProjectile, 0);
            Projectile slotParent = world.Projectiles[11];
            slotParent.frame = 50;
            Assert(!(bool)shouldStart.Invoke(world.Ball.ModProjectile, null), $"role {role} stays starting before release frame");
            slotParent.frame = 51;
            Assert((bool)shouldStart.Invoke(world.Ball.ModProjectile, null) == (role < 2),
                $"role {role} parent-frame startup transition respects owner authority");
            world.Ball.ai[0] = -1f;
            timer.SetValue(world.Ball.ModProjectile, 59);
            Assert(!(bool)shouldStart.Invoke(world.Ball.ModProjectile, null), $"role {role} standalone waits before tick 60");
            timer.SetValue(world.Ball.ModProjectile, 60);
            Assert((bool)shouldStart.Invoke(world.Ball.ModProjectile, null) == (role < 2),
                $"role {role} standalone timeout respects owner authority");
            if (role < 2) continue;
            using var packet = new MemoryStream();
            using var writer = new BinaryWriter(packet);
            writer.Write(false); writer.Write(0); writer.Write(false); writer.Write(0);
            writer.Flush(); packet.Position = 0;
            using var reader = new BinaryReader(packet);
            typeof(WaterBall).GetMethod("ReceiveExtraAI", All).Invoke(world.Ball.ModProjectile, new object[] { reader });
            Assert(!(bool)startup.GetValue(world.Ball.ModProjectile) && world.Ball.ai[1] == 0f,
                $"role {role} still accepts authoritative startup completion via ReceiveExtraAI");
        }
    }

    public static void Run() => Fixture(() =>
    {
        CheckRoundtrip(-1);
        CheckRoundtrip(1);
        CheckLatchEdges();
        CheckStartupAuthority();
    });
}
