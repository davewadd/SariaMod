using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ModLoader;

// Installed engine and compiled mod, disposable entities only. Main wires RunBaseline/Run.
// Reflection keeps this file compilable against the pre-WaterBallVisualLayer assembly.
internal static class WaterBallVisualLinkRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly string[] Names = { "WaterBall", "IceImbuedWaterBall", "WaterBallFoam", "WaterBallFoamUnderlay", "WaterBallFrontOverlay" };
    private static readonly Type[] Types = Names.Select(name => typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire." + name, true)).ToArray();
    private static int passed;
    private static Type LayerType => typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterBallVisualLayer", true);
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAIL: visual link: " + message);
        passed++;
        Console.WriteLine("PASS: visual link: " + message);
    }
    private static void Bind(ModProjectile mod, Projectile projectile)
    {
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
    }
    private static void Reset()
    {
        Main.projectile = new Projectile[Main.maxProjectiles + 1];
        for (int i = 0; i < Main.projectile.Length; i++) Main.projectile[i] = new Projectile { whoAmI = i };
    }
    private static Projectile Spawn(int kind, int slot, int owner = 7, int identity = 123)
    {
        var mod = (ModProjectile)Activator.CreateInstance(Types[kind]);
        var projectile = new Projectile { active = true, whoAmI = slot, identity = identity, owner = owner,
            type = 200 + kind, width = 88, height = 88, timeLeft = 900, scale = 1.25f,
            position = new Vector2(slot * 16f, 1600f), velocity = new Vector2(3f, -2f), rotation = 0.7f, gfxOffY = 3f };
        Bind(mod, projectile);
        if (kind >= 2) mod.SetDefaults();
        projectile.ai[0] = 123;
        Main.projectile[slot] = projectile;
        return projectile;
    }
    private static void Tick(Projectile child)
    {
        typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, (uint)(Main.GameUpdateCount + 1));
        child.ModProjectile.AI();
    }
    private static void Retire(Projectile projectile) => projectile.active = false;
    private static void Fixture(Action action)
    {
        Projectile[] saved = Main.projectile;
        int[] frames = (int[])Main.projFrames.Clone();
        object clock = typeof(Main).GetField("_gameUpdateCount", All).GetValue(null);
        // Only retirement is isolated: real layer AI and parent lookup execute unchanged.
        MethodInfo killMethod = typeof(Projectile).GetMethod("Kill", Type.EmptyTypes);
        Action<Projectile> killHandler = Retire;
        HookEndpointManager.Add(killMethod, killHandler);
        try
        {
            Reset();
            for (int kind = 0; kind < Types.Length; kind++)
            {
                ContentInstance.Register(Spawn(kind, kind).ModProjectile);
                Main.projFrames[200 + kind] = kind == 2 || kind == 3 ? 9 : 4;
            }
            Console.WriteLine($"Visual link assembly={typeof(WaterBall).Assembly.Location}, MVID={typeof(WaterBall).Module.ModuleVersionId}");
            action();
        }
        finally
        {
            HookEndpointManager.Remove(killMethod, killHandler);
            Main.projectile = saved;
            Array.Copy(frames, Main.projFrames, frames.Length);
            typeof(Main).GetField("_gameUpdateCount", All).SetValue(null, clock);
        }
    }
    public static void RunBaseline() => Fixture(() =>
    {
        foreach (int parentKind in new[] { 0, 1 })
        foreach (int kind in new[] { 2, 3, 4 })
        foreach (bool wrongOwnerBall in new[] { true, false })
        {
            Reset();
            Projectile parent = Spawn(parentKind, 42);
            Projectile decoy = wrongOwnerBall ? Spawn(parentKind, 123, 8) : Main.projectile[123];
            decoy.active = true;
            Projectile child = Spawn(kind, 7);
            Tick(child);
            Console.WriteLine($"BASELINE {Names[parentKind]}/{Names[kind]}: parent slot=42 owner=7 identity=123, "
                + $"child ai0={child.ai[0]} owner={child.owner} active={child.active}, decoyBall={wrongOwnerBall}, "
                + $"childCenter={child.Center}, parentCenter={parent.Center}, slot123Center={decoy.Center}");
            Assert(wrongOwnerBall ? child.active && child.Center == decoy.Center && child.Center != parent.Center : !child.active,
                $"baseline reproduces {(wrongOwnerBall ? "wrong-owner attachment" : "premature retirement")} for {Names[parentKind]}/{Names[kind]}");
        }
    });

    private static MethodInfo Lookup(bool shared) => typeof(WaterBall).GetMethods(All)
        .Single(method => method.Name == "FindVisualChild" && method.IsStatic == shared);
    private static Projectile Find(Projectile parent, int kind, bool shared = true) =>
        (Projectile)Lookup(shared).MakeGenericMethod(Types[kind])
            .Invoke(shared ? null : parent.ModProjectile, shared ? new object[] { parent } : null);
    private static bool Synchronized(Projectile child, Projectile parent, int kind) =>
        child.active && child.Center == parent.Center && child.velocity == Vector2.Zero && child.scale == parent.scale
        && child.gfxOffY == parent.gfxOffY && child.timeLeft == parent.timeLeft
        && Math.Abs(child.rotation - parent.rotation - (kind == 3 ? MathHelper.Pi : 0f)) < 0.0001f
        && (kind != 4 || child.frame == parent.frame);
    private static void CheckExpirationLookup()
    {
        MethodInfo draw = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Sapphire.WaterBallExpirationVisual", true)
            .GetMethod("DrawComposite", All);
        var calls = new System.Collections.Generic.List<Type>();
        byte[] il = draw.GetMethodBody().GetILAsByteArray();
        var opcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => (System.Reflection.Emit.OpCode)field.GetValue(null)).ToDictionary(op => unchecked((ushort)op.Value));
        for (int offset = 0; offset < il.Length;)
        {
            ushort value = il[offset++];
            if (value == 0xfe) value = (ushort)(0xfe00 | il[offset++]);
            var opcode = opcodes[value];
            var operand = opcode.OperandType;
            if (opcode == System.Reflection.Emit.OpCodes.Call)
            {
                var target = draw.Module.ResolveMethod(BitConverter.ToInt32(il, offset)) as MethodInfo;
                if (target != null && target.IsGenericMethod && target.GetGenericMethodDefinition() == Lookup(true))
                    calls.Add(target.GetGenericArguments()[0]);
            }
            offset += operand == System.Reflection.Emit.OperandType.InlineNone ? 0
                : operand == System.Reflection.Emit.OperandType.InlineSwitch ? 4 + 4 * BitConverter.ToInt32(il, offset)
                : operand == System.Reflection.Emit.OperandType.InlineI8 || operand == System.Reflection.Emit.OperandType.InlineR ? 8
                : operand == System.Reflection.Emit.OperandType.InlineVar ? 2
                : operand == System.Reflection.Emit.OperandType.ShortInlineI || operand == System.Reflection.Emit.OperandType.ShortInlineVar
                    || operand == System.Reflection.Emit.OperandType.ShortInlineBrTarget ? 1 : 4;
        }
        Assert(Types.Skip(2).All(type => calls.Contains(type)), "expiration composite calls shared lookup for all three layers (IL, no GPU draw)");
    }
    public static void Run() => Fixture(() =>
    {
        passed = 0;
        Assert(LayerType.IsPublic && LayerType.IsAbstract && LayerType.GetMethod("TryGetParent", All).IsFamily
            && LayerType.GetMethod("SynchronizeWithParent", All).IsAssembly, "shared base exposes protected resolution and internal synchronization");
        CheckExpirationLookup();
        foreach (int parentKind in new[] { 0, 1 })
        foreach (int kind in new[] { 2, 3, 4 })
        {
            string label = Names[parentKind] + "/" + Names[kind];
            Reset();
            Projectile parent = Spawn(parentKind, 42);
            parent.width = 100; parent.height = 60; parent.frame = 3;
            Spawn(parentKind, 3, 8); Spawn(parentKind, 123, 8); Spawn(parentKind, 2, 7, 321);
            Spawn(kind, 0, 8); Spawn(kind, 1).ai[0] = 321;
            Projectile child = Spawn(kind, 7);
            Tick(child);
            Assert(LayerType.IsInstanceOfType(child.ModProjectile) && Synchronized(child, parent, kind), label + " resolves owner/identity across different slots and dimensions");
            Assert(!child.ModProjectile.ShouldUpdatePosition(), label + " disables independent engine position integration");
            Assert(child.ModProjectile.Texture == "SariaMod/Items/Sapphire/WaterBall" + (kind == 4 ? "" : " Foam"), label + " preserves texture");
            if (kind != 4)
            {
                child.frame = 8; child.frameCounter = (kind == 2 ? 12 : 11) - 2;
                Tick(child);
                Assert(child.frame == 8, label + " preserves frame interval before wrap");
                Tick(child);
                Assert(child.frame == 0 && child.frameCounter == 0, label + " preserves nine-frame wrap and interval");
            }
            parent.Center += new Vector2(21f, -13f); parent.rotation += 0.2f; parent.scale = 0.6f;
            parent.gfxOffY = -4f; parent.frame = 1; parent.timeLeft = 17;
            int frame = child.frame, counter = child.frameCounter;
            Assert(child.Center != parent.Center && Find(parent, kind) == child && Synchronized(child, parent, kind), label + " draw lookup corrects child-before-parent ordering and filters colliding children");
            Assert((kind == 4 || child.frame == frame) && child.frameCounter == counter, label + " draw synchronization does not advance animation");
            parent.Center += new Vector2(9f, 7f);
            Assert(Find(parent, kind, false) == child && Synchronized(child, parent, kind), label + " instance lookup also synchronizes render state");
            child.active = false;
            Assert(Find(parent, kind) == null, label + " shared lookup rejects inactive and mismatched children");

            foreach (int reuse in new[] { 0, 1, 2, 3, 4 })
            {
                Reset(); parent = Spawn(parentKind, 42); child = Spawn(kind, 7); Tick(child);
                if (reuse == 0) parent.owner = 8;
                if (reuse == 1) parent.identity = 321;
                if (reuse == 2) Main.projectile[42] = new Projectile { active = true, owner = 7, identity = 123, whoAmI = 42 };
                if (reuse == 3) parent.active = false;
                Projectile replacement = Spawn(parentKind, reuse == 4 ? 42 : 84);
                if (reuse == 4)
                    Assert(replacement.owner == parent.owner && replacement.identity == parent.identity
                        && replacement.whoAmI == parent.whoAmI && !ReferenceEquals(replacement.ModProjectile, parent.ModProjectile),
                        label + " replacement keeps owner, identity and slot but has a different WaterBall instance");
                Assert(Find(replacement, kind) == null, label + $" draw lookup cannot rebind an orphan, reuse={reuse}");
                Tick(child);
                Assert(!child.active, label + $" cached slot invalidation retires without rebinding or another grace, reuse={reuse}");
            }
            foreach (bool changeOwner in new[] { true, false })
            {
                Reset(); parent = Spawn(parentKind, 42); child = Spawn(kind, 7); Tick(child);
                if (changeOwner) child.owner = 8; else child.ai[0] = 321;
                Projectile replacement = Spawn(parentKind, 84, changeOwner ? 8 : 7, changeOwner ? 123 : 321);
                Tick(child);
                Assert(!child.active && Find(replacement, kind) == null, label + $" cached pair mutation cannot adopt a new parent, ownerChanged={changeOwner}");
            }
            Reset(); child = Spawn(kind, 7); Spawn(parentKind, 123, 8);
            for (int tick = 0; tick < 119 && child.active; tick++) Tick(child);
            Assert(child.active, label + " wrong-owner collision cannot terminate initial arrival grace");
            parent = Spawn(parentKind, 42); Tick(child);
            Assert(Synchronized(child, parent, kind), label + " parent arriving at tick 120 attaches");
            Reset(); child = Spawn(kind, 7); Spawn(parentKind, 123, 8);
            for (int tick = 0; tick < 120 && child.active; tick++) Tick(child);
            Assert(child.active, label + " unresolved child survives the full 120-tick grace");
            Tick(child);
            Assert(!child.active, label + " unresolved child retires at tick 121");
        }
        Console.WriteLine($"Completed {passed} visual link regression checks.");
    });
}
