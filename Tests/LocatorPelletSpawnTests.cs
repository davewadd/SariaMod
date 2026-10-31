using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using MonoMod.Utils;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.Core;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private sealed class SpawnProbe : GlobalProjectile
    {
        internal static Action<Projectile> Defaults;
        internal static Action<Projectile, IEntitySource> Spawn;
        public override void SetDefaults(Projectile p) => Defaults?.Invoke(p);
        public override void OnSpawn(Projectile p, IEntitySource source) => Spawn?.Invoke(p, source);
    }

    private static void CheckNativePelletSpawning()
    {
        const int pelletType = ProjectileID.Count + 10, typeCount = ProjectileID.Count + 32;
        foreach (Type owner in new[] { typeof(ProjectileID.Sets), typeof(GameMain) })
        foreach (FieldInfo field in owner.GetFields(All))
        {
            if (!field.IsStatic || !field.FieldType.IsArray || field.FieldType.GetArrayRank() != 1) continue;
            if (owner == typeof(GameMain) && (!field.Name.StartsWith("proj") || field.Name == "projectile")) continue;
            var old = (Array)field.GetValue(null);
            if (old == null || old.Length >= typeCount || old.Length < ProjectileID.Count) continue;
            var expanded = Array.CreateInstance(field.FieldType.GetElementType(), typeCount);
            Array.Copy(old, expanded, old.Length); field.SetValue(null, expanded);
        }
        var templates = (List<ModProjectile>)typeof(ProjectileLoader).GetField("projectiles", All).GetValue(null);
        while (templates.Count < 32) templates.Add(ModContent.GetInstance<LocatorPellet>());
        typeof(ProjectileLoader).GetField("nextProjectile", All).SetValue(null, typeCount);
        Check(ProjectileLoader.GetProjectile(pelletType) is LocatorPellet, "native spawn fixture has a registered pellet template");
        Console.WriteLine($"Spawn fixture: registered types={ProjectileLoader.ProjectileCount}, slots={GameMain.projectile.Length}, pellet template={ProjectileLoader.GetProjectile(pelletType).GetType().Name}.");
        ProjectileID.Sets.TrailCacheLength[pelletType] = 30;
        ProjectileID.Sets.MinionShot[pelletType] = true;
        var globals = (List<GlobalProjectile>)typeof(ProjectileLoader).GetField("globalProjectiles", All).GetValue(null);
        globals.Clear(); globals.Add(new SariaMod.FairyProjectile()); globals.Add(new DerpyRodGlobalProjectile()); globals.Add(new SpawnProbe());
        for (ushort i = 0; i < globals.Count; i++)
        { typeof(GlobalProjectile).GetProperty("Index", All).SetValue(globals[i], i); ContentInstance.Register(globals[i]); }
        foreach (string name in new[] { "HookSetDefaults", "HookOnSpawn" })
            ((HookList<GlobalProjectile>)typeof(ProjectileLoader).GetField(name, All).GetValue(null)).Update(globals);
        GameMain.maxTilesX = GameMain.maxTilesY = 200;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)200, (ushort)200 }, null);
        GameMain.rand = new UnifiedRandom(137);
        var source = new EntitySource_Misc("pellet-spawn-fixture");
        MethodInfo native = typeof(Projectile).GetMethod(nameof(Projectile.SetDefaults), All);
        ILContext.Manipulator identity = _ => { };
        HookEndpointManager.Modify(native, identity);
        Type optimization = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletDefaults", true);
        var install = (Action)optimization.GetMethod("TryInstall", All).CreateDelegate(typeof(Action));
        var remove = (Action)optimization.GetMethod("RemovePatch", All).CreateDelegate(typeof(Action));
        int spawnCalls = 0;
        SpawnProbe.Spawn = (_, _) => spawnCalls++;
        try
        {
            SetPool(true);
            int sentinel = Projectile.NewProjectile(source, new Vector2(1000, 1000), Vector2.One, pelletType, 60, 0, 0);
            Check(sentinel == GameMain.maxProjectiles && spawnCalls == 1, "full native pool initializes sentinel and invokes spawn callback");
            Action fullPool = () => { for (int i = 0; i < 200; i++) Projectile.NewProjectile(source, new Vector2(1000, 1000), Vector2.One, pelletType, 60, 0, 0); };
            Action freePool = () => { SetPool(false); for (int i = 0; i < 200; i++) Projectile.NewProjectile(source, new Vector2(1000, 1000), Vector2.One, pelletType, 60, 0, 0); };
            var resetTarget = new Projectile(); resetTarget.SetDefaults(pelletType);
            Action defaults = () => { for (int i = 0; i < 200; i++) resetTarget.SetDefaults(pelletType); };
            double nativeDefaults = Measure(defaults, 5), nativeFull = Measure(fullPool, 5), nativeFree = Measure(freePool, 5);
            install();
            Check((string)optimization.GetProperty("Status", All).GetValue(null) == "Active", "spawn default dispatch proof active");
            double optimizedDefaults = Measure(defaults, 5), optimizedFree = Measure(freePool, 5);
            SetPool(true); double optimizedFull = Measure(fullPool, 5);
            Console.WriteLine($"Native 200 spawn attempts: defaults={nativeDefaults:F3}->{optimizedDefaults:F3} ms; full pool={nativeFull:F3}->{optimizedFull:F3} ms; free pool={nativeFree:F3}->{optimizedFree:F3} ms.");
            CheckSpawnDefaultsParity(install, remove);
            CheckSpawnSequenceParity(install, remove);
            CheckSpawnDispatchProof(optimization, install, remove);
        }
        finally { SpawnProbe.Spawn = null; SpawnProbe.Defaults = null; remove(); HookEndpointManager.Unmodify(native, identity); }

        static void SetPool(bool full)
        {
            for (int i = 0; i < GameMain.projectile.Length; i++)
            { Projectile p = GameMain.projectile[i]; p.active = full; p.netImportant = true; p.whoAmI = i; p.timeLeft = 600; }
        }
    }

    private static void CheckSpawnDefaultsParity(Action install, Action remove)
    {
        var fields = typeof(Projectile).GetFields(All).Where(f => !f.IsStatic
            && (f.FieldType.IsValueType || f.FieldType == typeof(string) || f.FieldType.IsArray)).OrderBy(f => f.Name).ToArray();
        string State(Projectile p) => string.Join("|", fields.Select(f => f.Name + "=" + Format(f.GetValue(p))))
            + "|mod=" + p.ModProjectile?.GetType().Name + "|damage=" + p.DamageType.GetType().Name;
        static string Format(object value) => value is Array array ? string.Join(",", array.Cast<object>().Select(Format))
            : value is float f ? BitConverter.SingleToInt32Bits(f).ToString() : value?.ToString() ?? "null";
        var original = new Dictionary<(int Type, int Scenario), string>();
        foreach (bool optimized in new[] { false, true })
        {
            if (optimized) install(); else remove();
            foreach (int type in new[] { 0, 1, 191, 194, 461, 707, 971, 972, 982, 1003, -1 })
            foreach (int scenario in Enumerable.Range(0, 7))
            {
                string Run()
                {
                    var p = new Projectile { width = 23, height = 27, type = 461, scale = 3, damage = 555 };
                    Array.Fill(p.oldPos, new Vector2(23, -17)); Array.Fill(p.oldRot, 55); Array.Fill(p.oldSpriteDirection, -1);
                    Array.Fill(p.ai, 45); Array.Fill(p.localAI, 33); Array.Fill(p.playerImmune, 123); Array.Fill(p.localNPCImmunity, 99);
                    if (scenario == 1) p.oldRot = new float[1];
                    if (scenario == 2) p.playerImmune = new int[3];
                    if (scenario == 3) p.localNPCImmunity = null;
                    if (scenario == 4) p.ai = null;
                    int calls = 0;
                    SpawnProbe.Defaults = q => { calls++; if (scenario == 5) { q.type = 1; q.scale = 2.5f; q.width = 31; q.penetrate = 17; }
                        if (scenario == 6) throw new InvalidOperationException("defaults-probe"); };
                    string failure = "";
                    try { p.SetDefaults(type); } catch (Exception e) { failure = e.GetType().Name + ":" + e.Message; }
                    return calls + ":" + failure + ":" + State(p);
                }
                string state = Run();
                if (!optimized) original[(type, scenario)] = state;
                else Check(original[(type, scenario)] == state, $"native defaults state and exceptions type={type}, scenario={scenario}");
            }
        }
        SpawnProbe.Defaults = null;
        Console.WriteLine("PASS: native defaults state, mod/global callbacks, live callback mutation, vanilla types and partial array exception state.");
    }

    private static void CheckSpawnSequenceParity(Action install, Action remove)
    {
        var expected = new List<string>();
        var events = new List<string>();
        MethodInfo native = typeof(Projectile).GetMethod(nameof(Projectile.SetDefaults), All);
        Action<Action<Projectile, int>, Projectile, int> observer = (original, p, type) =>
        { events.Add("entry:" + type); original(p, type); events.Add("exit:" + p.type + ":" + p.width); };
        HookEndpointManager.Add(native, observer);
        try
        {
            foreach (bool optimized in new[] { false, true })
            {
                if (optimized) install(); else remove();
                for (int scene = 0; scene < 5; scene++)
                {
                    GameMain.rand = new UnifiedRandom(410);
                    for (int i = 0; i < GameMain.projectile.Length; i++)
                        GameMain.projectile[i] = new Projectile { active = scene != 0, netImportant = true,
                            timeLeft = 600, whoAmI = i };
                    if (scene == 2) GameMain.projectile[17].netImportant = false;
                    var parent = new Projectile(); parent.SetDefaults(1); parent.owner = 0; parent.damage = 37;
                    events.Clear(); int serial = 0;
                    var instances = new HashSet<ModProjectile>();
                    var sources = new HashSet<IEntitySource>();
                    bool freshInstances = true, freshSources = true;
                    SpawnProbe.Defaults = p => { events.Add("defaults:" + p.type); p.width += 2; };
                    SpawnProbe.Spawn = (p, source) =>
                    {
                        freshInstances &= instances.Add(p.ModProjectile);
                        freshSources &= sources.Add(source);
                        events.Add("spawn:" + p.whoAmI + ":" + p.type + ":" + p.width + ":" + GameMain.rand.Next());
                        if (scene == 3) GameMain.projectile[5].active = false;
                        if (scene == 4 && serial++ == 1) throw new InvalidOperationException("spawn-probe");
                    };
                    for (int i = 0; i < 4; i++)
                    {
                        try
                        {
                            Vector2 velocity = MainRandomVector();
                            int slot = Projectile.NewProjectile(parent.GetSource_FromThis(), new Vector2(1000, 1000),
                                velocity, ProjectileID.Count + 10, 60, 0, 0);
                            Projectile p = GameMain.projectile[slot];
                            events.Add("result:" + slot + ":" + p.position + ":" + p.velocity + ":" + p.damage + ":"
                                + p.originalDamage + ":" + p.active + ":" + p.netImportant + ":" + p.wet + ":" + p.honeyWet);
                        }
                        catch (Exception e) { events.Add(e.GetType().Name + ":" + e.Message); }
                    }
                    events.Add("rng:" + GameMain.rand.Next());
                    Check(freshInstances && freshSources && instances.Count == 4,
                        "each actual and sentinel attempt constructs a fresh mod projectile and source identity");
                    string result = string.Join("|", events);
                    if (!optimized) expected.Add(result);
                    else Check(expected[scene] == result, "full native spawn callback, slot, state and RNG parity scene " + scene);
                    SpawnProbe.Defaults = null; SpawnProbe.Spawn = null;
                }
            }
        }
        finally { HookEndpointManager.Remove(native, observer); SpawnProbe.Defaults = null; SpawnProbe.Spawn = null; }
        Console.WriteLine("PASS: native spawn entry/exit, default/spawn order, fresh identities, free/oldest/sentinel slots, reentrant pool changes, exceptions and RNG.");
        static Vector2 MainRandomVector() => new Vector2(GameMain.rand.NextFloat(), GameMain.rand.NextFloat());
    }

    private static void CheckSpawnDispatchProof(Type optimization, Action install, Action remove)
    {
        MethodInfo native = typeof(Projectile).GetMethod(nameof(Projectile.SetDefaults), All);
        var patch = (ILContext.Manipulator)optimization.GetMethod("PatchDefaults", All).CreateDelegate(typeof(ILContext.Manipulator));
        string Status() => (string)optimization.GetProperty("Status", All).GetValue(null);
        remove();
        for (int scene = 0; scene < 7; scene++)
        {
            using var definition = new DynamicMethodDefinition(native);
            using var il = new ILContext(definition.Definition);
            bool initialized = il.Body.InitLocals;
            int locals = il.Body.Variables.Count;
            il.Invoke(context =>
            {
                var code = context.Body.Instructions;
                int start = code.ToList().FindIndex(i => i.Operand is FieldReference f
                    && f.FullName == "System.Int32 Terraria.Projectile::type" && i.OpCode == OpCodes.Ldfld) - 1;
                Instruction branch = code[start + 3];
                Instruction next = branch.Operand is ILLabel label ? label.Target : (Instruction)branch.Operand;
                int second = code.IndexOf(next);
                if (scene == 1) code[second].OpCode = OpCodes.Nop;
                if (scene == 2) { code[second + 2].OpCode = OpCodes.Ldc_I4; code[second + 2].Operand = (int)ProjectileID.Count; }
                if (scene == 3) ((ILLabel)branch.Operand).Target = code[start];
                if (scene == 4) context.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
                    { TryStart = code[start], TryEnd = code[start + 1], HandlerStart = code[start + 1], HandlerEnd = code[start + 2] });
                if (scene == 5) { code[second + 1].OpCode = OpCodes.Stfld; }
                if (scene == 6) { code[second].OpCode = OpCodes.Call; code[second].Operand = context.Import(typeof(GameMain).GetProperty("rand", All).GetMethod); }
                patch(context);
            });
            Check((Status() == "Active") == (scene == 0), "default proof altered-path acceptance scene " + scene);
            Check(initialized == il.Body.InitLocals && locals == il.Body.Variables.Count, "default proof preserves native local initialization");
        }
        remove();
        int beforeCalls = 0;
        ILContext.Manipulator earlier = il =>
        {
            var code = il.Body.Instructions;
            int start = code.ToList().FindIndex(i => i.Operand is FieldReference f
                && f.FullName == "System.Int32 Terraria.Projectile::type" && i.OpCode == OpCodes.Ldfld) - 1;
            var cursor = new ILCursor(il) { Index = start };
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<Projectile>>(p => { beforeCalls++; p.type = 1; });
        };
        HookEndpointManager.Modify(native, earlier);
        try
        {
            var baseline = new Projectile(); baseline.SetDefaults(ProjectileID.Count + 10);
            install(); Check(Status() == "Active", "earlier side effect before dispatch remains supported");
            var candidate = new Projectile(); candidate.SetDefaults(ProjectileID.Count + 10);
            Check(beforeCalls == 2 && candidate.type == 1 && candidate.width == baseline.width
                && candidate.aiStyle == baseline.aiStyle && candidate.ModProjectile == null,
                "guard uses live type after earlier callbacks and retains native vanilla dispatch");
        }
        finally { remove(); HookEndpointManager.Unmodify(native, earlier); }
        install(); Check(Status() == "Active", "defaults optimization reinstalls after unload"); remove();
        Console.WriteLine("PASS: default dispatch live prefix mutation, altered paths, cycles, EH, uncertain type, locals and unload/reinstall.");
    }
}
