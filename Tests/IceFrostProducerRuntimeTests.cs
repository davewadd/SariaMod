using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

// Main owns harness wiring. Run in the disposable engine fixture, not a live game.
// Inspect compiled producer methods and statically resolved same-mod calls. Engine
// dispatch to separately spawned projectiles (including the intended IceBurst child)
// is outside this graph. The private producer helper is exercised with its send
// boundary captured through HookEndpointManager, without sockets, attack AI or GPU.
internal static class IceFrostProducerRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static;
    private const int MaximumMethods = 4096;
    private const int MaximumIlBytes = 4 * 1024 * 1024;
    private static readonly Type Manager = typeof(TileGlowManager);
    private static readonly Assembly ModAssembly = typeof(IceBurst).Assembly;
    private static readonly FieldInfo Clock = typeof(Main).GetField("_gameUpdateCount", All);
    private static readonly Dictionary<short, OpCode> Opcodes = CreateOpcodes();
    private static int passed;

    private static IDictionary Foreground => (IDictionary)Manager.GetField("glowingTiles", All).GetValue(null);
    private static IDictionary Background => (IDictionary)Manager.GetField("wallGlows", All).GetValue(null);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("FAIL: frost producer: " + message);
        passed++;
        Console.WriteLine("PASS: frost producer: " + message);
    }

    private static Dictionary<short, OpCode> CreateOpcodes()
    {
        var result = new Dictionary<short, OpCode>();
        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (field.FieldType == typeof(OpCode))
            {
                var opcode = (OpCode)field.GetValue(null);
                result[opcode.Value] = opcode;
            }
        return result;
    }

    private static string Label(MethodBase method) => method.DeclaringType.FullName + "." + method.Name;

    private static bool IsEnvironmentWriter(MethodBase method)
    {
        if (method.DeclaringType == typeof(TileGlowNetworking))
            return method.Name == "SendRadiusGlowPacket";
        return method.DeclaringType == Manager && method.Name is
            "ApplyGlowInRadius" or "ApplyGlowToTile" or "RefreshTileGlow"
            or "ApplyWallGlowInRadius" or "ApplyWallGlowToTile" or "RefreshWallGlow";
    }

    private static List<MethodBase> References(MethodBase method, ref int byteBudget)
    {
        byte[] il = method.GetMethodBody()?.GetILAsByteArray();
        var references = new List<MethodBase>();
        if (il == null)
            return references;
        byteBudget -= il.Length;
        if (byteBudget < 0)
            throw new InvalidOperationException("Frost producer IL budget exceeded at " + Label(method));

        int offset = 0;
        while (offset < il.Length)
        {
            int start = offset;
            short value = il[offset++];
            if (value == 0xfe)
            {
                if (offset >= il.Length)
                    throw new InvalidOperationException("Truncated IL opcode in " + Label(method));
                value = unchecked((short)(0xfe00 | il[offset++]));
            }
            if (!Opcodes.TryGetValue(value, out OpCode opcode))
                throw new InvalidOperationException($"Unknown IL opcode in {Label(method)} at {start:x4}");
            if (opcode == OpCodes.Calli)
                throw new InvalidOperationException("Unresolved indirect call in " + Label(method));

            int size;
            switch (opcode.OperandType)
            {
                case OperandType.InlineNone: size = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: size = 1; break;
                case OperandType.InlineVar: size = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: size = 8; break;
                case OperandType.InlineSwitch:
                    if (offset + 4 > il.Length)
                        throw new InvalidOperationException("Truncated IL switch in " + Label(method));
                    int cases = BitConverter.ToInt32(il, offset);
                    if (cases < 0 || cases > (il.Length - offset - 4) / 4)
                        throw new InvalidOperationException("Invalid IL switch in " + Label(method));
                    size = 4 + cases * 4;
                    break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: size = 4; break;
                default:
                    throw new InvalidOperationException("Unsupported IL operand in " + Label(method));
            }
            if (offset + size > il.Length)
                throw new InvalidOperationException("Truncated IL operand in " + Label(method));

            // Includes call/callvirt, constructors, and delegate method pointers.
            if (opcode.OperandType == OperandType.InlineMethod)
            {
                int token = BitConverter.ToInt32(il, offset);
                try
                {
                    references.Add(method.Module.ResolveMethod(token,
                        method.DeclaringType.GetGenericArguments(),
                        method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"Cannot resolve {Label(method)} IL_{start:x4}, token={token:x8}", exception);
                }
            }
            offset += size;
        }
        return references;
    }

    private static IEnumerable<MethodBase> ProducerMethods(Type producer)
    {
        // Include private helpers and inherited WaterBall behavior, even if a
        // currently unused helper still contains a forbidden emission.
        for (Type type = producer; type != null && type.Assembly == ModAssembly; type = type.BaseType)
        {
            foreach (MethodInfo method in type.GetMethods(All | BindingFlags.DeclaredOnly))
                yield return method;
            foreach (ConstructorInfo constructor in type.GetConstructors(All | BindingFlags.DeclaredOnly))
                yield return constructor;
            if (type.TypeInitializer != null)
                yield return type.TypeInitializer;
        }
    }

    private static string FindWriter(IEnumerable<MethodBase> roots, out int scanned)
    {
        var pending = new Queue<(MethodBase method, string path)>();
        var visited = new HashSet<(Module module, int token)>();
        foreach (MethodBase root in roots)
            pending.Enqueue((root, Label(root)));
        scanned = 0;
        int byteBudget = MaximumIlBytes;
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (IsEnvironmentWriter(current.method))
                return current.path;
            if (!visited.Add((current.method.Module, current.method.MetadataToken)))
                continue;
            if (++scanned > MaximumMethods)
                throw new InvalidOperationException("Frost producer method budget exceeded: " + current.path);
            foreach (MethodBase called in References(current.method, ref byteBudget))
            {
                if (IsEnvironmentWriter(called))
                    return current.path + " -> " + Label(called);
                if (called.DeclaringType?.Assembly == ModAssembly)
                    pending.Enqueue((called, current.path + " -> " + Label(called)));
            }
        }
        return null;
    }

    private static void CheckProducer(Type type)
    {
        string writer = FindWriter(ProducerMethods(type), out int scanned);
        Console.WriteLine($"Producer diagnostic: {type.Name}, methods={scanned}, writer={writer ?? "none"}.");
        Assert(writer == null, type.Name + " has no compiled path to an environmental frost writer: " + writer);
    }

    private static TileGlowData WallState(int x, int y)
    {
        object state = Background[(x, y)];
        return (TileGlowData)state.GetType().GetField("Glow", All).GetValue(state);
    }

    private static void Tick(int tick) => Clock.SetValue(null, (uint)tick);

    private static void CheckIceBurst(MethodInfo apply)
    {
        using var savedState = new TileThermalFixtureState();
        var savedTiles = Main.tile;
        int savedWidth = Main.maxTilesX, savedHeight = Main.maxTilesY, savedMode = Main.netMode;
        bool savedServer = Main.dedServ;
        bool savedSolid = Main.tileSolid[TileID.Stone], savedTop = Main.tileSolidTop[TileID.Stone];
        object savedTick = Clock.GetValue(null);
        var sent = new List<(Vector2 Center, float Radius, int Duration, int Tick)>();
        MethodInfo send = typeof(TileGlowNetworking).GetMethod("SendRadiusGlowPacket", All,
            null, new[] { typeof(Vector2), typeof(float), typeof(int) }, null);
        Action<Vector2, float, int> record = (center, radius, duration) =>
        {
            Assert(Main.netMode == NetmodeID.Server, "only server IceBurst enters the radius send boundary");
            sent.Add((center, radius, duration, (int)Main.GameUpdateCount));
            // This is the real sender's local-state action; socket delivery is
            // captured and replayed below through the client's real parser.
            TileGlowManager.ApplyGlowInRadius(center, radius, duration);
        };
        bool hooked = false;
        try
        {
            Main.maxTilesX = Main.maxTilesY = 256;
            Main.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new object[] { (ushort)256, (ushort)256 }, null);
            Main.tileSolid[TileID.Stone] = true;
            Main.tileSolidTop[TileID.Stone] = false;
            Tile foreground = Main.tile[100, 100];
            foreground.HasTile = true;
            foreground.TileType = TileID.Stone;
            Tile wall = Main.tile[101, 100];
            wall.WallType = WallID.Stone;
            HookEndpointManager.Add(send, record);
            hooked = true;

            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.Server })
            {
                TileGlowManager.ClearAllGlows();
                sent.Clear();
                Main.netMode = mode;
                Main.dedServ = mode == NetmodeID.Server;
                IceBurst burst = CreateBurst();

                Tick(1000);
                apply.Invoke(burst, null);
                Assert(Foreground.Count == 1 && Foreground.Contains((100, 100))
                    && Background.Count == 1 && Background.Contains((101, 100)),
                    $"IceBurst helper admits a foreground tile and a background wall, mode={mode}");
                TileGlowData tileBefore = (TileGlowData)Foreground[(100, 100)];
                TileGlowData wallBefore = WallState(101, 100);
                Assert(tileBefore.StartTick == 1000 && wallBefore.StartTick == 1000
                    && tileBefore.MaxRadius == 400f && wallBefore.MaxRadius == 400f
                    && tileBefore.Duration == TileGlowManager.DefaultGlowDuration
                    && wallBefore.Duration == TileGlowManager.DefaultGlowDuration,
                    $"IceBurst retains its circular footprint and frost duration, mode={mode}");

                Tick(1009);
                apply.Invoke(burst, null);
                Assert(((TileGlowData)Foreground[(100, 100)]).StartTick == 1000
                    && WallState(101, 100).StartTick == 1000
                    && sent.Count == (mode == NetmodeID.Server ? 1 : 0),
                    $"IceBurst throttles both environmental writers before ten ticks, mode={mode}");
                Tick(1010);
                apply.Invoke(burst, null);
                Assert(((TileGlowData)Foreground[(100, 100)]).StartTick == 1010
                    && WallState(101, 100).StartTick == 1010
                    && sent.Count == (mode == NetmodeID.Server ? 2 : 0),
                    $"IceBurst refreshes foreground and background at ten ticks, mode={mode}");

                Tick(2400);
                apply.Invoke(burst, null);
                TileGlowData tileAfter = (TileGlowData)Foreground[(100, 100)];
                TileGlowData wallAfter = WallState(101, 100);
                Console.WriteLine($"IceBurst producer diagnostic: mode={mode}, foreground={tileBefore.StartTick}->{tileAfter.StartTick}, "
                    + $"wall={wallBefore.StartTick}->{wallAfter.StartTick}, counts={Foreground.Count}/{Background.Count}.");
                Assert(tileAfter.StartTick == 2400 && wallAfter.StartTick == 2400
                    && !tileAfter.IsExpired(3900) && !wallAfter.IsExpired(3900)
                    && tileAfter.IsExpired(3901) && wallAfter.IsExpired(3901)
                    && Foreground.Count == 1 && Background.Count == 1,
                    $"IceBurst recharges both nearly faded entries for their full lifetime, mode={mode}");

                Assert(sent.Count == (mode == NetmodeID.Server ? 3 : 0),
                    $"IceBurst sends one radius per accepted server update and none in single player, mode={mode}");
                if (mode == NetmodeID.Server)
                {
                    new TileGlowManager().PreUpdatePlayers();
                    Assert(Foreground.Count == 1 && Background.Count == 1
                        && ((IList)Manager.GetProperty("VisibleTiles", All).GetValue(null)).Count == 0
                        && (int)Manager.GetProperty("WallVisibleCount", All).GetValue(null) == 0
                        && ((IList)Manager.GetField("edgeLights", All).GetValue(null)).Count == 0
                        && ((IList)Manager.GetField("shimmerTiles", All).GetValue(null)).Count == 0,
                        "server IceBurst retains both layers without creating visual sources");
                    Assert(sent[0].Center == new Vector2(1608f) && sent[0].Radius == 400f
                        && sent[0].Duration == TileGlowManager.DefaultGlowDuration
                        && sent[0].Tick == 1000 && sent[1].Tick == 1010 && sent[2].Tick == 2400,
                        "captured server packets preserve footprint, duration and ten-tick cadence");
                }
            }

            TileGlowManager.ClearAllGlows();
            Main.netMode = NetmodeID.MultiplayerClient; Main.dedServ = false;
            int serverSendCount = sent.Count;
            IceBurst clientBurst = CreateBurst();
            foreach (int tick in new[] { 1000, 1009, 1010, 2400 })
            {
                Tick(tick); apply.Invoke(clientBurst, null);
                Assert(Foreground.Count == 0 && Background.Count == 0 && sent.Count == serverSendCount,
                    $"client IceBurst neither predicts nor sends frost at tick {tick}");
            }
            var radiusData = sent[0];
            byte[] radiusPacket = RadiusPacket(radiusData.Center, radiusData.Radius, radiusData.Duration, radiusData.Tick);
            Tick(50);
            using (var reader = new BinaryReader(new MemoryStream(radiusPacket)))
            {
                TileGlowNetworking.HandlePacket(reader, 0);
                Assert(reader.BaseStream.Position == radiusPacket.Length,
                    "client consumes exactly the received server radius payload");
            }
            TileGlowData receivedTile = (TileGlowData)Foreground[(100, 100)];
            TileGlowData receivedWall = WallState(101, 100);
            Assert(Foreground.Count == 1 && Background.Count == 1
                && receivedTile.StartTick == 50 && receivedWall.StartTick == 50
                && receivedTile.MaxRadius == radiusData.Radius && receivedWall.MaxRadius == radiusData.Radius
                && receivedTile.Duration == radiusData.Duration && receivedWall.Duration == radiusData.Duration
                && sent.Count == serverSendCount,
                "received server radius applies both client layers on its local clock without sending");
            Tick(60); apply.Invoke(clientBurst, null);
            Assert(((TileGlowData)Foreground[(100, 100)]).Equals(receivedTile)
                && WallState(101, 100).Equals(receivedWall) && sent.Count == serverSendCount,
                "client AI does not recharge server-delivered frost");

            TileGlowManager.ClearAllGlows(); Main.netMode = NetmodeID.Server; Main.dedServ = true;
            Tick(3000); TileHeatManager.ApplyHeatToTile(100, 100, 0f, 400f, owner: 0, damage: 50);
            var heat = (IDictionary)typeof(TileHeatManager).GetField("heatedTiles", All).GetValue(null);
            TileHeatData beforeForgery = (TileHeatData)heat[(100, 100)];
            using (var reader = new BinaryReader(new MemoryStream(radiusPacket)))
            {
                TileGlowNetworking.HandlePacket(reader, 1);
                Assert(reader.BaseStream.Position == 1 && Foreground.Count == 0 && Background.Count == 0
                    && heat.Contains((100, 100)) && ((TileHeatData)heat[(100, 100)]).Equals(beforeForgery)
                    && sent.Count == serverSendCount,
                    "server rejects a forged client radius before parsing or cooling damaging heat");
            }

            HookEndpointManager.Remove(send, record); hooked = false;
            Main.netMode = NetmodeID.MultiplayerClient; Main.dedServ = false;
            TileGlowNetworking.SendRadiusGlowPacket(radiusData.Center, radiusData.Radius, radiusData.Duration);
            Assert(Foreground.Count == 0 && Background.Count == 0
                && ((TileHeatData)heat[(100, 100)]).Equals(beforeForgery),
                "unhooked client SendRadiusGlowPacket is a no-op without a loaded mod or transport");
        }
        finally
        {
            if (hooked) HookEndpointManager.Remove(send, record);
            TileGlowManager.ClearAllGlows();
            Main.tile = savedTiles;
            Main.maxTilesX = savedWidth;
            Main.maxTilesY = savedHeight;
            Main.netMode = savedMode;
            Main.dedServ = savedServer;
            Main.tileSolid[TileID.Stone] = savedSolid;
            Main.tileSolidTop[TileID.Stone] = savedTop;
            Clock.SetValue(null, savedTick);
        }
    }

    private static IceBurst CreateBurst()
    {
        var burst = new IceBurst();
        var projectile = new Projectile { active = true, width = 800, height = 800, scale = 1f };
        projectile.Center = new Vector2(1608f);
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(burst, projectile);
        return burst;
    }

    private static byte[] RadiusPacket(Vector2 center, float radius, int duration, int artworkStamp)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write((byte)0); writer.Write(center.X); writer.Write(center.Y);
            writer.Write(radius); writer.Write(duration);
            writer.Write(artworkStamp);
        }
        return stream.ToArray();
    }

    internal static void Run()
    {
        passed = 0;
        Console.WriteLine($"Frost producer mod: {ModAssembly.Location}, MVID={ModAssembly.ManifestModule.ModuleVersionId}.");
        MethodInfo apply = typeof(IceBurst).GetMethod("ApplyTileGlow", All);
        Assert(apply != null, "compiled IceBurst.ApplyTileGlow is available");
        string positive = FindWriter(new[] { apply }, out int scanned);
        Console.WriteLine($"Producer positive control: methods={scanned}, path={positive ?? "none"}.");
        Assert(positive != null, "compiled-call scanner detects the retained IceBurst environmental writer");
        CheckProducer(typeof(IceImbuedWaterBall));
        CheckProducer(typeof(ColdWaveHitBox));
        CheckIceBurst(apply);
        Console.WriteLine($"Completed {passed} frost producer regression checks.");
    }
}
