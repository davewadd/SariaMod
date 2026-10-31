using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class DerpyRodMovementRuntimeTests
{
    private static void CheckNativeEnvironment()
    {
        bool dayTime = GameMain.dayTime;
        double surface = GameMain.worldSurface;
        bool jungle = GameMain.player[0].ZoneJungle;
        try
        {
            CheckNativeBossEnvironmentScopes();
            CheckVirtualPlantAnchors();
            CheckNativeEnvironmentRewrites();
            CheckNPCCombatProjectileSafety();
        }
        finally
        {
            Call("RestoreRedirectedPlayer", null);
            GameMain.dayTime = dayTime;
            GameMain.worldSurface = surface;
            GameMain.player[0].ZoneJungle = jungle;
        }
    }

    private static void CheckNPCCombatProjectileSafety()
    {
        foreach (DerpyRodAIMode mode in Enum.GetValues<DerpyRodAIMode>())
        {
            ResetNPCs();
            NPC parent = Spawn(10, NPCID.PrimeCannon, 35);
            Global(parent).Configure(parent, 0, mode, DerpyRodCondition.None, 0);
            Projectile bomb = NewProjectileSource(parent);
            bomb.type = ProjectileID.BombSkeletronPrime;
            bomb.aiStyle = 16;
            bomb.timeLeft = 1;
            bomb.owner = GameMain.myPlayer;
            bool npcCombat = mode == DerpyRodAIMode.Follow || mode == DerpyRodAIMode.Ignore
                || mode == DerpyRodAIMode.AttackAndDefend || mode == DerpyRodAIMode.Feral;
            var bombGlobal = bomb.GetGlobalProjectile<DerpyRodGlobalProjectile>();
            Check(bomb.npcProj == npcCombat && bombGlobal.CanHitPlayer(bomb, GameMain.player[0]) != npcCombat
                && bombGlobal.CanHitPvp(bomb, GameMain.player[0]) != npcCombat,
                mode + " Prime bombs retain native NPC ownership and block both player hit paths in NPC combat modes");

            if (npcCombat)
            {
                bomb.friendly = false;
                bomb.hostile = true;
                bomb.npcProj = false;
                bombGlobal.PostAI(bomb);
                Check(bomb.friendly && !bomb.hostile && bomb.npcProj,
                    mode + " native projectile AI cannot reenable explosive player self-damage");
            }

            Projectile descendant = NewProjectileSource(bomb);
            var descendantGlobal = descendant.GetGlobalProjectile<DerpyRodGlobalProjectile>();
            Check(descendant.npcProj == npcCombat
                && descendantGlobal.CanHitPvp(descendant, GameMain.player[0]) != npcCombat,
                mode + " projectile descendants retain player safety and NPC attribution");

            var bits = new BitWriter();
            using var payload = new MemoryStream();
            using (var writer = new BinaryWriter(payload, System.Text.Encoding.UTF8, true))
                descendantGlobal.SendExtraAI(descendant, bits, writer);
            using var encoded = new MemoryStream();
            using (var writer = new BinaryWriter(encoded, System.Text.Encoding.UTF8, true))
            {
                bits.Flush(writer);
                writer.Write(payload.ToArray());
            }
            encoded.Position = 0;
            Projectile received = NewProjectileSource(null);
            var receivedGlobal = received.GetGlobalProjectile<DerpyRodGlobalProjectile>();
            using (var reader = new BinaryReader(encoded))
                receivedGlobal.ReceiveExtraAI(received, new BitReader(reader), reader);
            Check(received.npcProj == npcCombat && receivedGlobal.CanHitPlayer(received, GameMain.player[0]) != npcCombat
                && receivedGlobal.CanHitPvp(received, GameMain.player[0]) != npcCombat,
                mode + " network reception restores both player safety hooks and native NPC projectile attribution");

            NPC hostile = Spawn(20, NPCID.DemonEye, 2);
            NPC friendly = Spawn(21, NPCID.Bunny, 7);
            friendly.friendly = true;
            if (npcCombat)
            {
                Check(receivedGlobal.CanHitNPC(received, hostile) == (mode != DerpyRodAIMode.Ignore)
                    && receivedGlobal.CanHitNPC(received, friendly)
                        == (mode == DerpyRodAIMode.Ignore || mode == DerpyRodAIMode.Feral),
                    mode + " NPC attribution preserves ordinary and friendly NPC target permissions");
            }
        }

        Projectile wild = NewProjectileSource(null);
        var wildGlobal = wild.GetGlobalProjectile<DerpyRodGlobalProjectile>();
        wildGlobal.PostAI(wild);
        Check(!wild.npcProj && wild.hostile && !wild.friendly
            && wildGlobal.CanHitPlayer(wild, GameMain.player[0]) && wildGlobal.CanHitPvp(wild, GameMain.player[0]),
            "wild projectile flags and native player hit permissions remain unchanged");
    }

    private static void CheckNativeBossEnvironmentScopes()
    {
        ResetNPCs();
        GameMain.dayTime = true;
        GameMain.worldSurface = 200;
        GameMain.player[0].ZoneJungle = false;
        NPC eye = Spawn(10, NPCID.EyeofCthulhu, 4);
        Global(eye).Configure(eye, 0, DerpyRodAIMode.AttackAndDefend, DerpyRodCondition.None, 0);
        InvokeGuard("RunControlledBossAI", eye, _ => Check(!GameMain.dayTime,
            "controlled Eye of Cthulhu can use its combat AI during daytime"));
        Check(GameMain.dayTime, "Eye of Cthulhu native context restores the real daytime");
        foreach (int type in new[] { NPCID.QueenBee, NPCID.Plantera })
        {
            NPC boss = Spawn(20, type, type == NPCID.QueenBee ? 43 : 51);
            Global(boss).Configure(boss, 0, DerpyRodAIMode.Ignore, DerpyRodCondition.None, 0);
            InvokeGuard("RunControlledBossAI", boss, _ => Check(GameMain.worldSurface == 0
                && GameMain.player[0].ZoneJungle, "controlled jungle boss uses its ordinary combat biome: " + type));
            Check(GameMain.worldSurface == 200 && !GameMain.player[0].ZoneJungle,
                "jungle boss native context restores world depth and player biome");
            bool threw = false;
            try { InvokeGuard("RunControlledBossAI", boss, _ => throw new InvalidOperationException("fixture")); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { threw = true; }
            Check(threw && GameMain.worldSurface == 200 && !GameMain.player[0].ZoneJungle,
                "jungle boss context also restores temporary state after a native exception");
        }

        NPC wild = Spawn(30, NPCID.QueenBee, 43);
        InvokeGuard("RunControlledBossAI", wild, _ => Check(GameMain.worldSurface == 200
            && !GameMain.player[0].ZoneJungle, "wild jungle bosses retain their real environment"));
        NPC duke = Spawn(40, NPCID.DukeFishron, 69);
        Check(!(bool)Call("UsesControlledDukeBiome", null, duke), "wild Duke retains his native ocean check");
        Global(duke).Configure(duke, 0, DerpyRodAIMode.AttackAndDefend, DerpyRodCondition.None, 0);
        Check((bool)Call("UsesControlledDukeBiome", null, duke), "controlled Duke bypasses only the ocean enrage modifier block");
        NPC plant = Spawn(50, NPCID.Plantera, 51);
        Check((int)Call("GetControlledPlanteraDepth", null, 312, plant) == 312,
            "wild Plantera retains native Underworld enrage depth");
        Global(plant).Configure(plant, 0, DerpyRodAIMode.Follow, DerpyRodCondition.None, 0);
        Check((int)Call("GetControlledPlanteraDepth", null, 312, plant) == GameMain.maxTilesY,
            "controlled Plantera supports training targets through the full world depth");

        Call("BeginPlayerRedirect", null, 0, new Vector2(2600, 2400));
        eye.targetRect = Rectangle.Empty;
        InvokeGuard("RunControlledBossAI", eye, current => Check(current.target == 0
            && current.targetRect == GameMain.player[0].Hitbox,
            "native branches that skip TargetClosest still receive the current redirected target rectangle"));
        Call("RestoreRedirectedPlayer", null);
    }

    private static void CheckVirtualPlantAnchors()
    {
        ResetNPCs();
        NPC wild = Spawn(10, NPCID.ManEater, 13);
        Check(!(bool)Call("AcceptControlledPlantAnchor", null, false, wild)
            && (bool)Call("AcceptControlledPlantAnchor", null, true, wild),
            "wild anchored plants keep the original supporting-tile validity check");
        NPC plant = Spawn(20, NPCID.Snatcher, 13);
        Global(plant).Configure(plant, 0, DerpyRodAIMode.Patrol, DerpyRodCondition.None, 0);
        Vector2 anchor = new Vector2(plant.ai[0] * 16f + 8f, plant.ai[1] * 16f + 8f);
        Check(Vector2.DistanceSquared(anchor, plant.Center) < 0.01f,
            "controlled plant initialization places its native anchor at the selected spawn center");
        int x = (int)plant.ai[0], y = (int)plant.ai[1];
        bool tileActive = GameMain.tile[x, y].HasTile;
        Console.WriteLine($"Native plant anchor diagnostic: x={x}, y={y}, HasTile={tileActive}");
        Check((bool)Call("AcceptControlledPlantAnchor", null, false, plant)
            && GameMain.tile[x, y].HasTile == tileActive,
            "controlled plant can retain a virtual anchor without changing a world tile");
        Call("MovePlantAnchor", null, plant, new Vector2(32, -16));
        Vector2 moved = new Vector2(plant.ai[0] * 16f + 8f, plant.ai[1] * 16f + 8f);
        Check(moved == anchor + new Vector2(32, -16), "plant anchor follows exact commanded teleport displacement");
        plant.velocity = new Vector2(4, 2);
        Call("UpdateMobilePlantAnchor", null, plant);
        Check(new Vector2(plant.ai[0] * 16f + 8f, plant.ai[1] * 16f + 8f) == moved + plant.velocity,
            "plant patrol moves its anchor by the same velocity the native update will integrate");
        Call("MovePlantAnchor", null, plant, new Vector2(float.MaxValue, -float.MaxValue));
        Check(plant.ai[0] >= 1 && plant.ai[0] <= GameMain.maxTilesX - 2
            && plant.ai[1] >= 1 && plant.ai[1] <= GameMain.maxTilesY - 2,
            "virtual plant anchors stay inside native tile array bounds");
    }

    private static void CheckNativeEnvironmentRewrites()
    {
        Type moduleType = Assembly.Load("Mono.Cecil").GetType("Mono.Cecil.ModuleDefinition", true);
        using var module = (IDisposable)moduleType.GetMethod("ReadModule", new[] { typeof(string) })
            .Invoke(null, new object[] { typeof(NPC).Assembly.Location });
        object type = ((IEnumerable)moduleType.GetProperty("Types").GetValue(module)).Cast<object>()
            .Single(value => (string)value.GetType().GetProperty("FullName").GetValue(value) == "Terraria.NPC");
        object[] methods = ((IEnumerable)type.GetType().GetProperty("Methods").GetValue(type)).Cast<object>().ToArray();
        foreach (var rewrite in new[]
        {
            ("VanillaAI_Inner", "KeepControlledPlantAnchors", "AcceptControlledPlantAnchor", 1),
            ("AI_069_DukeFishron", "KeepControlledDukeInNormalBiome", "UsesControlledDukeBiome", 1),
        })
        {
            object method = methods.Single(value => (string)value.GetType().GetProperty("Name").GetValue(value) == rewrite.Item1);
            Type contextType = Rod.GetMethod(rewrite.Item2, All).GetParameters()[0].ParameterType;
            using var context = (IDisposable)Activator.CreateInstance(contextType, new[] { method });
            // Invoke performs MonoMod's real branch-label conversion before
            // calling the manipulator, and restores executable operands after.
            MethodInfo invoke = contextType.GetMethod("Invoke");
            Delegate manipulator = Rod.GetMethod(rewrite.Item2, All)
                .CreateDelegate(invoke.GetParameters()[0].ParameterType);
            invoke.Invoke(context, new object[] { manipulator });
            object body = method.GetType().GetProperty("Body").GetValue(method);
            object[] instructions = ((IEnumerable)body.GetType().GetProperty("Instructions").GetValue(body)).Cast<object>().ToArray();
            int count = instructions.Count(instruction => instruction.GetType().GetProperty("Operand")
                .GetValue(instruction)?.ToString().Contains(rewrite.Item3) == true);
            Check(count == rewrite.Item4, "actual installed native IL receives exactly the intended environment guard: " + rewrite.Item1);
            if (rewrite.Item1 == "VanillaAI_Inner")
            {
                int depths = instructions.Count(instruction => instruction.GetType().GetProperty("Operand")
                    .GetValue(instruction)?.ToString().Contains("GetControlledPlanteraDepth") == true);
                Check(depths == 2, "actual installed native IL patches both Plantera depth checks and no other depth branch");
            }
            Console.WriteLine($"Native environment IL diagnostic: method={rewrite.Item1}, guard={rewrite.Item3}, matches={count}");
        }
    }
}
