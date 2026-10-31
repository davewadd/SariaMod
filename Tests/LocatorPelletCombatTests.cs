using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using MonoMod.Cil;
using MonoMod.Utils;
using Mono.Cecil;
using Mono.Cecil.Cil;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.Core;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static void CheckNativePelletCombat()
    {
        const int pelletCount = 990;
        const int npcCount = 154;
        int typeCount = ProjectileID.Count + 32;
        foreach (Type owner in new[] { typeof(ProjectileID.Sets), typeof(GameMain) })
        foreach (FieldInfo field in owner.GetFields(All))
        {
            if (!field.IsStatic || !field.FieldType.IsArray || field.FieldType.GetArrayRank() != 1) continue;
            if (owner == typeof(GameMain) && !field.Name.StartsWith("proj")) continue;
            var old = (Array)field.GetValue(null);
            if (old == null || old.Length >= typeCount || old.Length < ProjectileID.Count) continue;
            var expanded = Array.CreateInstance(field.FieldType.GetElementType(), typeCount);
            Array.Copy(old, expanded, old.Length);
            field.SetValue(null, expanded);
        }
        var globals = new GlobalProjectile[] { new SariaMod.FairyProjectile(), new DerpyRodGlobalProjectile() };
        for (ushort i = 0; i < globals.Length; i++) typeof(GlobalProjectile).GetProperty("Index", All).SetValue(globals[i], i);
        var canHitHooks = (HookList<GlobalProjectile>)typeof(ProjectileLoader).GetField("HookCanHitNPC", All).GetValue(null);
        var savedIndices = canHitHooks.GetType().GetField("indices", All).GetValue(canHitHooks);
        canHitHooks.Update(globals);
        var globalField = typeof(Projectile).GetField("globalProjectiles", All);
        var pellets = new LocatorPellet[pelletCount];
        for (int i = 0; i < pelletCount; i++)
        {
            pellets[i] = NewPellet(i, new Vector2(1400, 1200));
            Projectile p = pellets[i].Projectile;
            p.damage = p.originalDamage = 60;
            p.friendly = false;
            globalField.SetValue(p, new[] { new Instanced<GlobalProjectile>(0, globals[0]), new Instanced<GlobalProjectile>(1, globals[1]) });
            GameMain.projectile[i] = p;
        }
        foreach (NPC npc in GameMain.npc) npc.active = false;
        for (int i = 0; i < npcCount; i++)
        {
            NPC npc = GameMain.npc[i];
            npc.active = true; npc.type = 1; npc.whoAmI = i;
            npc.life = npc.lifeMax = 10000; npc.width = npc.height = 20;
            npc.position = new Vector2(10000 + i * 100, 10000);
        }
        var damage = (Action<Projectile>)typeof(Projectile).GetMethod("Damage", All).CreateDelegate(typeof(Action<Projectile>));
        MethodInfo canHit = typeof(ProjectileLoader).GetMethod("CanHitNPC", All);
        MethodInfo canBeHit = typeof(NPCLoader).GetMethod("CanBeHitByProjectile", All);
        MethodInfo playerHit = typeof(PlayerLoader).GetMethod("CanHitNPCWithProj", All);
        long projectileCalls = 0, npcCalls = 0, playerCalls = 0;
        Func<Func<Projectile, NPC, bool?>, Projectile, NPC, bool?> observeProjectile = (original, p, n) => { projectileCalls++; return original(p, n); };
        Func<Func<NPC, Projectile, bool?>, NPC, Projectile, bool?> observeNpc = (original, n, p) => { npcCalls++; return original(n, p); };
        Func<Func<Projectile, NPC, bool?>, Projectile, NPC, bool?> observePlayer = (original, p, n) => { playerCalls++; return original(p, n); };
        Action frame = () => { foreach (LocatorPellet pellet in pellets) { damage(pellet.Projectile); damage(pellet.Projectile); } };
        var emptyPatches = new List<(MethodInfo Method, ILContext.Manipulator Patch)>();
        Type diagnosticType = typeof(LocatorPellet).Assembly.GetType("SariaMod.Diagnostics.LocatorPelletCombatDiagnostics");
        var diagnostics = diagnosticType == null ? null : (ModSystem)Activator.CreateInstance(diagnosticType);
        try
        {
            diagnostics?.Load();
            foreach (MethodInfo method in new[] { canHit, canBeHit, playerHit, typeof(ProjectileLoader).GetMethod("Colliding", All), typeof(Projectile).GetMethod("Colliding", All) })
            {
                ILContext.Manipulator identity = _ => { };
                HookEndpointManager.Modify(method, identity);
                emptyPatches.Add((method, identity));
            }
            HookEndpointManager.Add(canHit, observeProjectile);
            HookEndpointManager.Add(canBeHit, observeNpc);
            HookEndpointManager.Add(playerHit, observePlayer);
            frame();
            Check(projectileCalls == pelletCount * 2L * npcCount && npcCalls == projectileCalls && playerCalls == projectileCalls,
                "native combat fixture executes every NPC eligibility callback for harmless pellets");
            HookEndpointManager.Remove(canHit, observeProjectile);
            HookEndpointManager.Remove(canBeHit, observeNpc);
            HookEndpointManager.Remove(playerHit, observePlayer);
            double harmless = Measure(frame, 3);
            foreach (LocatorPellet pellet in pellets) pellet.Projectile.friendly = true;
            double friendly = Measure(frame, 3);
            Console.WriteLine($"Native Damage, pellets={pelletCount}, NPCs={npcCount}, two subupdates: harmless={harmless:F3} ms, friendly/far={friendly:F3} ms; eligibility calls/frame={projectileCalls} per loader.");
            if (Environment.GetEnvironmentVariable("SARIA_COMBAT_COLLISION_OPT") == "1")
            {
                Type collision = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletCollision", true);
                collision.GetMethod("TryInstall", All).Invoke(null, null);
                Check((string)collision.GetProperty("DispatchStatus", All).GetValue(null) == "Active", "native pure collision dispatch proof is active");
                double patchedFriendly = Measure(frame, 3);
                foreach (LocatorPellet pellet in pellets) pellet.Projectile.friendly = false;
                double patchedHarmless = Measure(frame, 3);
                Console.WriteLine($"Production empty eligibility iterator shortcut: harmless={patchedHarmless:F3} ms, friendly/far={patchedFriendly:F3} ms.");
                projectileCalls = npcCalls = playerCalls = 0;
                HookEndpointManager.Add(canHit, observeProjectile);
                HookEndpointManager.Add(canBeHit, observeNpc);
                HookEndpointManager.Add(playerHit, observePlayer);
                frame();
                Check(projectileCalls == pelletCount * 2L * npcCount && npcCalls == projectileCalls && playerCalls == projectileCalls,
                    "optimized combat still executes every native eligibility loader entry");
                HookEndpointManager.Remove(canHit, observeProjectile);
                HookEndpointManager.Remove(canBeHit, observeNpc);
                HookEndpointManager.Remove(playerHit, observePlayer);
                collision.GetMethod("RemovePatch", All).Invoke(null, null);
                CheckCombatEligibilityCallbacks(collision);
                CheckNativeCollisionDispatch(collision);
                CheckPelletFrozenEligibility();
            }
        }
        finally
        {
            diagnostics?.Unload();
            foreach (var entry in emptyPatches) HookEndpointManager.Unmodify(entry.Method, entry.Patch);
            HookEndpointManager.Remove(canHit, observeProjectile);
            HookEndpointManager.Remove(canBeHit, observeNpc);
            HookEndpointManager.Remove(playerHit, observePlayer);
            canHitHooks.GetType().GetField("indices", All).SetValue(canHitHooks, savedIndices);
        }
    }

    private sealed class CombatNpcGlobal : GlobalNPC
    {
        internal Func<NPC, Projectile, bool?> Callback;
        public override bool? CanBeHitByProjectile(NPC npc, Projectile p) => Callback(npc, p);
    }
    private sealed class CombatNpc : ModNPC
    {
        internal Func<Projectile, bool?> Callback;
        public override bool? CanBeHitByProjectile(Projectile p) => Callback(p);
    }
    private sealed class CombatPlayer : ModPlayer
    {
        internal Func<Projectile, NPC, bool?> Callback;
        public override bool? CanHitNPCWithProj(Projectile p, NPC n) => Callback(p, n);
    }
    private sealed class CombatGlobal : GlobalProjectile
    {
        internal Func<Projectile, Rectangle, Rectangle, bool?> Callback;
        public override bool? Colliding(Projectile p, Rectangle a, Rectangle b) => Callback(p, a, b);
    }
    private sealed class CombatProjectile : ModProjectile
    {
        internal Func<Rectangle, Rectangle, bool?> Callback;
        public override bool? Colliding(Rectangle a, Rectangle b) => Callback(a, b);
    }

    private static void CheckCombatEligibilityCallbacks(Type collision)
    {
        var install = (Action)collision.GetMethod("TryInstall", All).CreateDelegate(typeof(Action));
        var remove = (Action)collision.GetMethod("RemovePatch", All).CreateDelegate(typeof(Action));
        var status = (Func<int, string>)collision.GetMethod("Status", All).CreateDelegate(typeof(Func<int, string>));
        var nh = (HookList<GlobalNPC>)typeof(NPCLoader).GetField("HookCanBeHitByProjectile", All).GetValue(null);
        var ph = (HookList<ModPlayer>)typeof(PlayerLoader).GetField("HookCanHitNPCWithProj", All).GetValue(null);
        var ch = (HookList<GlobalProjectile>)typeof(ProjectileLoader).GetField("HookColliding", All).GetValue(null);
        object ni = nh.GetType().GetField("indices", All).GetValue(nh), pi = ph.GetType().GetField("indices", All).GetValue(ph),
            ci = ch.GetType().GetField("indices", All).GetValue(ch);
        Player oldPlayer = GameMain.player[0];
        var n0 = new CombatNpcGlobal(); var n1 = new CombatNpcGlobal();
        var p0 = new CombatPlayer(); var p1 = new CombatPlayer();
        var c0 = new CombatGlobal(); var c1 = new CombatGlobal();
        typeof(GlobalNPC).GetProperty("Index", All).SetValue(n0, (ushort)0);
        typeof(GlobalNPC).GetProperty("Index", All).SetValue(n1, (ushort)1);
        typeof(ModPlayer).GetProperty("Index", All).SetValue(p0, (ushort)0);
        typeof(ModPlayer).GetProperty("Index", All).SetValue(p1, (ushort)1);
        typeof(GlobalProjectile).GetProperty("Index", All).SetValue(c0, (ushort)0);
        typeof(GlobalProjectile).GetProperty("Index", All).SetValue(c1, (ushort)1);
        var npc = new NPC { active = true, type = 1, whoAmI = 0 };
        var modNpc = new CombatNpc();
        typeof(ModNPC).GetProperty("Entity", All).SetValue(modNpc, npc);
        typeof(NPC).GetProperty("ModNPC", All).SetValue(npc, modNpc);
        var projectile = new Projectile { active = true, type = ProjectileID.Count + 10, owner = 0 };
        var modProjectile = new CombatProjectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(modProjectile, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, modProjectile);
        var player = new Player { whoAmI = 0 };
        var events = new List<string>();
        Rectangle a = new(0, 0, 20, 20), b = new(100, 100, 20, 20);
        MethodInfo npcMethod = typeof(NPCLoader).GetMethod("CanBeHitByProjectile", All);
        Func<Func<NPC, Projectile, bool?>, NPC, Projectile, bool?> observer = (original, n, p) =>
        { events.Add("entry"); var result = original(n, p); events.Add("exit"); return result; };
        HookEndpointManager.Add(npcMethod, observer);
        try
        {
            var expected = new List<string>();
            for (int version = 0; version < 2; version++)
            {
                remove();
                if (version == 1) { install(); Check(Enumerable.Range(0, 3).All(i => status(i) == "Active"), "all native collision guards are active"); }
                int index = 0;
                foreach (bool empty in new[] { true, false })
                foreach (bool? first in new bool?[] { null, false, true })
                foreach (bool? second in new bool?[] { null, false, true })
                foreach (bool? own in new bool?[] { null, false, true })
                {
                    Setup(empty);
                    n0.Callback = (_, _) => { events.Add("n0"); return first; };
                    n1.Callback = (_, _) => { events.Add("n1"); return second; };
                    modNpc.Callback = _ => { events.Add("modN"); return own; };
                    p0.Callback = (_, _) => { events.Add("p0"); return first; };
                    p1.Callback = (_, _) => { events.Add("p1"); return second; };
                    c0.Callback = (_, x, y) => { Check(x == a && y == b, "global collision rectangles"); events.Add("c0"); return first; };
                    c1.Callback = (_, _, _) => { events.Add("c1"); return second; };
                    modProjectile.Callback = (x, y) => { Check(x == a && y == b, "mod collision rectangles"); events.Add("modP"); return own; };
                    events.Clear();
                    string result = Result(() => NPCLoader.CanBeHitByProjectile(npc, projectile)) + "/"
                        + Result(() => PlayerLoader.CanHitNPCWithProj(projectile, npc)) + "/"
                        + Result(() => ProjectileLoader.Colliding(projectile, a, b)) + ":" + string.Join(",", events);
                    Compare(result);
                }
                for (int scene = 0; scene < 12; scene++)
                {
                    Setup(scene % 2 == 0);
                    n0.Callback = (_, _) => { events.Add("n0"); nh.Update(Array.Empty<GlobalNPC>()); return null; };
                    n1.Callback = (_, _) => { events.Add("n1"); return true; };
                    modNpc.Callback = _ => { events.Add("modN"); ph.Update(new ModPlayer[] { p0, p1 }); return null; };
                    p0.Callback = (_, _) => { events.Add("p0"); return null; };
                    p1.Callback = (_, _) => { events.Add("p1"); return true; };
                    c0.Callback = (_, _, _) => { events.Add("c0"); ch.Update(Array.Empty<GlobalProjectile>()); return null; };
                    c1.Callback = (_, _, _) => { events.Add("c1"); return false; };
                    modProjectile.Callback = (_, _) => { events.Add("modP"); return null; };
                    switch (scene)
                    {
                        case 0: GameMain.player[0] = null; break;
                        case 1: projectile.owner = -1; break;
                        case 2: projectile.owner = GameMain.player.Length; break;
                        case 3: projectile.npcProj = true; GameMain.player[0] = null; break;
                        case 4: projectile.trap = true; GameMain.player[0] = null; break;
                        case 5: typeof(Player).GetField("modPlayers", All).SetValue(player, null); break;
                        case 6: modNpc.Callback = _ => null; ph.GetType().GetField("indices", All).SetValue(ph, null); break;
                        case 7: typeof(NPC).GetField("globalNPCs", All).SetValue(npc, null); break;
                        case 8: typeof(Projectile).GetField("globalProjectiles", All).SetValue(projectile, null); break;
                        case 9: n0.Callback = (_, _) => throw new InvalidOperationException("callback"); break;
                    }
                    events.Clear();
                    string result = Result(() => NPCLoader.CanBeHitByProjectile(npc, projectile)) + "/"
                        + Result(() => PlayerLoader.CanHitNPCWithProj(projectile, npc)) + "/"
                        + Result(() => ProjectileLoader.Colliding(projectile, a, b)) + "/"
                        + Result(() => NPCLoader.CanBeHitByProjectile(npc, projectile)) + ":" + string.Join(",", events);
                    Compare(result);
                }
                string nulls = Result(() => NPCLoader.CanBeHitByProjectile(null, projectile)) + "/"
                    + Result(() => PlayerLoader.CanHitNPCWithProj(null, npc)) + "/"
                    + Result(() => ProjectileLoader.Colliding(null, a, b));
                Compare(nulls);
                void Compare(string result)
                {
                    if (version == 0) expected.Add(result);
                    else Check(expected[index] == result, "native eligibility result/events/exceptions remain exact, case " + index);
                    index++;
                }
            }
            remove();
            ILContext.Manipulator altered = il => new ILCursor(il).Emit(OpCodes.Nop);
            HookEndpointManager.Modify(npcMethod, altered);
            try { install(); Check(status(0) == "UnrecognizedIl", "modified native eligibility IL falls back"); }
            finally { remove(); HookEndpointManager.Unmodify(npcMethod, altered); }
            Check(!(bool)collision.GetMethod("IsSupportedMethod", All).Invoke(null, new object[] { typeof(LocatorPelletScalingTests).GetMethod("CheckNativePelletCombat", All) }),
                "unknown collision module is rejected");
            Array targets = (Array)collision.GetField("targets", All).GetValue(null);
            object firstTarget = targets.GetValue(0);
            FieldInfo methodField = firstTarget.GetType().GetField("Method", All);
            object oldMethod = methodField.GetValue(firstTarget);
            try
            {
                methodField.SetValue(firstTarget, null);
                install();
                Check(status(0) == "UnrecognizedVersion", "missing native method falls back safely");
                Type diagnostics = typeof(LocatorPellet).Assembly.GetType("SariaMod.Diagnostics.LocatorPelletCombatDiagnostics", true);
                Check(diagnostics.GetMethod("CaptureState", All).Invoke(null, null) != null, "missing-method fallback metadata remains readable");
            }
            finally { remove(); methodField.SetValue(firstTarget, oldMethod); }
            install(); remove();
            Check(Enumerable.Range(0, 3).All(i => status(i) == "NotLoaded"), "collision unload restores native methods");
            Console.WriteLine("PASS: native collision callbacks, nullable results, order, live registry changes, null/invalid inputs, exceptions, unrelated projectiles, modified IL and unload.");
        }
        finally
        {
            remove(); HookEndpointManager.Remove(npcMethod, observer);
            nh.GetType().GetField("indices", All).SetValue(nh, ni);
            ph.GetType().GetField("indices", All).SetValue(ph, pi);
            ch.GetType().GetField("indices", All).SetValue(ch, ci);
            GameMain.player[0] = oldPlayer;
        }
        void Setup(bool empty)
        {
            nh.Update(empty ? Array.Empty<GlobalNPC>() : new GlobalNPC[] { n0, n1 });
            ph.Update(empty ? Array.Empty<ModPlayer>() : new ModPlayer[] { p0, p1 });
            ch.Update(empty ? Array.Empty<GlobalProjectile>() : new GlobalProjectile[] { c0, c1 });
            typeof(NPC).GetField("globalNPCs", All).SetValue(npc, new[] { new Instanced<GlobalNPC>(0, n0), new Instanced<GlobalNPC>(1, n1) });
            typeof(Projectile).GetField("globalProjectiles", All).SetValue(projectile, new[] { new Instanced<GlobalProjectile>(0, c0), new Instanced<GlobalProjectile>(1, c1) });
            typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { p0, p1 });
            GameMain.player[0] = player; projectile.owner = 0; projectile.trap = projectile.npcProj = false;
        }
        string Result(Func<bool?> run)
        {
            try { return run()?.ToString() ?? "null"; }
            catch (Exception error)
            {
                while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
                return error.GetType().Name;
            }
        }
    }

    private static void CheckNativeCollisionDispatch(Type collision)
    {
        var install = (Action)collision.GetMethod("TryInstall", All).CreateDelegate(typeof(Action));
        var remove = (Action)collision.GetMethod("RemovePatch", All).CreateDelegate(typeof(Action));
        MethodInfo method = typeof(Projectile).GetMethod("Colliding", All);
        MethodInfo patch = collision.GetMethod("PatchDispatch", All);
        var hooks = (HookList<GlobalProjectile>)typeof(ProjectileLoader).GetField("HookColliding", All).GetValue(null);
        FieldInfo indices = hooks.GetType().GetField("indices", All);
        object saved = indices.GetValue(hooks);
        bool[] whip = ProjectileID.Sets.IsAWhip;
        FieldInfo whipField = typeof(ProjectileID.Sets).GetField("IsAWhip", All);
        var projectile = new Projectile { type = ProjectileID.Count + 10, owner = 0, width = 20, height = 20, scale = 1f };
        var mod = new CombatProjectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
        var events = new List<string>();
        int scene = 0;
        Func<Func<Projectile, Rectangle, Rectangle, bool>, Projectile, Rectangle, Rectangle, bool> observer = (original, p, a, b) =>
        {
            events.Add("entry");
            if (scene == 8) p.type = 461;
            if (scene == 9) p.aiStyle = 15;
            if (scene == 10) ProjectileID.Sets.IsAWhip[p.type] = true;
            bool result = original(p, a, b);
            events.Add("exit"); return result;
        };
        HookEndpointManager.Add(method, observer);
        try
        {
            var expected = new List<string>();
            for (int version = 0; version < 2; version++)
            {
                remove(); if (version == 1) install();
                for (scene = 0; scene < 19; scene++)
                {
                    hooks.Update(Array.Empty<GlobalProjectile>());
                    whipField.SetValue(null, whip);
                    whip[ProjectileID.Count + 10] = false;
                    projectile.type = ProjectileID.Count + 10; projectile.aiStyle = 0;
                    projectile.position = Vector2.Zero; projectile.velocity = new Vector2(100, 0);
                    projectile.localAI[1] = 5f;
                    Rectangle a = new(0, 0, 20, 20), b = new(200, 0, 20, 20);
                    if (scene == 1) b = a;
                    if (scene == 11) whipField.SetValue(null, null);
                    if (scene == 12) whipField.SetValue(null, new bool[1]);
                    if (scene == 13) projectile.type = 1;
                    if (scene == 14) projectile.aiStyle = 137;
                    mod.Callback = (_, _) =>
                    {
                        events.Add("mod");
                        if (scene == 2) return true;
                        if (scene == 3) return false;
                        if (scene == 4) projectile.type = 461;
                        if (scene == 5) projectile.aiStyle = 15;
                        if (scene == 6) ProjectileID.Sets.IsAWhip[projectile.type] = true;
                        if (scene == 7) projectile.type = int.MaxValue;
                        if (scene == 15) projectile.type = 697;
                        if (scene == 16) projectile.type = 707;
                        if (scene == 17) throw new InvalidOperationException("collision callback");
                        return null;
                    };
                    events.Clear();
                    string result;
                    try { result = projectile.Colliding(a, b).ToString(); }
                    catch (Exception error) { result = error.GetType().Name; }
                    result += ":" + projectile.type + ":" + projectile.aiStyle + ":" + string.Join(",", events);
                    if (version == 0) expected.Add(result);
                    else Check(expected[scene] == result, "native collision dispatch callbacks/mutations/whip exceptions, scene " + scene);
                    if (scene == 4) Check(result.StartsWith("True:"), "callback type mutation actually exercises vanilla beam collision after failed AABB");
                }
            }
            remove();
            for (int alteration = 0; alteration < 6; alteration++)
            {
                using var definition = new DynamicMethodDefinition(method);
                using var il = new ILContext(definition.Definition);
                var code = il.Body.Instructions;
                bool initialLocals = il.Body.InitLocals;
                int initialCount = il.Body.Variables.Count;
                if (alteration == 1) code.Insert(0, Instruction.Create(OpCodes.Nop));
                if (alteration == 2)
                {
                    int loader = code.ToList().FindIndex(i => i.Operand is MethodReference m
                        && m.DeclaringType.FullName == typeof(ProjectileLoader).FullName && m.Name == "Colliding");
                    int aabb = code.ToList().FindIndex(loader + 1, i => i.Operand is MethodReference m && m.Name == "Intersects");
                    var branch = code[aabb + 1];
                    if (branch.Operand is ILLabel label) label.Target = code[^2]; else branch.Operand = code[^2];
                }
                if (alteration == 3) { code[0].OpCode = OpCodes.Br; code[0].Operand = code[0]; }
                if (alteration == 4) il.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
                    { TryStart = code[0], TryEnd = code[1], HandlerStart = code[1], HandlerEnd = code[2] });
                if (alteration == 5)
                    code.First(i => i.OpCode == OpCodes.Ldc_I4 && Equals(i.Operand, 623)).Operand = (int)ProjectileID.Count;
                il.Invoke((ILContext.Manipulator)patch.CreateDelegate(typeof(ILContext.Manipulator)));
                string state = (string)collision.GetProperty("DispatchStatus", All).GetValue(null);
                Check((state == "Active") == (alteration == 0), "bounded collision proof acceptance/rejection, alteration " + alteration);
                Check(initialLocals == il.Body.InitLocals && initialCount == il.Body.Variables.Count, "native collision local initialization and locals remain unchanged");
                if (alteration == 0)
                {
                    int loader = code.ToList().FindIndex(i => i.Operand is MethodReference m
                        && m.DeclaringType.FullName == typeof(ProjectileLoader).FullName && m.Name == "Colliding");
                    int aabb = code.ToList().FindIndex(loader + 1, i => i.Operand is MethodReference m && m.Name == "Intersects");
                    Instruction guard = Target(code[aabb + 1]);
                    int guardAt = code.IndexOf(guard);
                    Check(guard.OpCode == OpCodes.Ldarg_0 && code[guardAt + 3].OpCode == OpCodes.Bge,
                        "original failed-AABB branch reaches the new post-loader guard");
                    Instruction destination = Target(code[guardAt + 3]);
                    Check(destination.OpCode == OpCodes.Ldc_I4_0 && code[code.IndexOf(destination) + 1].OpCode == OpCodes.Ret,
                        "post-loader guard reaches the original false return without looping");
                }
            }
            Console.WriteLine("PASS: native collision dispatch, before/after callbacks, forced results, live type/style/whip mutations, native fallback, proof rejection and bounded label targets.");
        }
        finally
        {
            remove(); HookEndpointManager.Remove(method, observer); indices.SetValue(hooks, saved); whipField.SetValue(null, whip);
            whip[ProjectileID.Count + 10] = false;
        }
        static Instruction Target(Instruction branch) => branch.Operand is ILLabel label ? label.Target : (Instruction)branch.Operand;
    }

    private static void CheckPelletFrozenEligibility()
    {
        Assembly assembly = typeof(LocatorPellet).Assembly;
        Type frozen = assembly.GetTypes().Single(t => t.Name == "FrozenCorpseNPC");
        Type controller = assembly.GetTypes().Single(t => t.Name == "NpcFrozenController");
        Type cold = assembly.GetTypes().Single(t => t.Name == "SapphireColdStatus");
        var isCorpse = (Func<NPC, bool>)controller.GetMethod("IsCorpse", All).CreateDelegate(typeof(Func<NPC, bool>));
        var preserves = (Func<Projectile, bool>)cold.GetMethod("PreservesFrozenRemains", All).CreateDelegate(typeof(Func<Projectile, bool>));
        var corpse = new NPC { active = true, type = 1 };
        var modNpc = (ModNPC)Activator.CreateInstance(frozen);
        typeof(ModNPC).GetProperty("Entity", All).SetValue(modNpc, corpse);
        typeof(NPC).GetProperty("ModNPC", All).SetValue(corpse, modNpc);
        var pellet = NewPellet(0, Vector2.Zero).Projectile;
        var global = new SariaMod.FairyProjectile();
        foreach (NPC target in new[] { corpse, new NPC { type = 1 }, null })
        foreach (Projectile p in new[] { pellet, new Projectile { type = ProjectileID.JavelinFriendly }, null })
        {
            foreach (int type in new[] { ProjectileID.JavelinFriendly, ProjectileID.Count + 10 })
            {
                if (p != null) p.type = type;
                string original = Result(() => isCorpse(target) && preserves(p) ? false : null);
                Check(original == Result(() => global.CanHitNPC(p, target)), "pellet non-ice eligibility retains frozen, test-Javelin and null cases");
            }
        }
        Console.WriteLine("PASS: pellet eligibility fast guard matches original frozen-remains and temporary Javelin rules.");
        static string Result(Func<bool?> action)
        {
            try { return action()?.ToString() ?? "null"; }
            catch (Exception error) { return error.GetType().Name; }
        }
    }
}
