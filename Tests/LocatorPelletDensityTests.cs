using System;
using System.Linq;
using MonoMod.RuntimeDetour.HookGen;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static void BenchmarkFieldSearch()
    {
        foreach (int active in new[] { 63, 100, 999 })
        foreach (int fields in new[] { 0, 1, 3 })
        {
            for (int i = 0; i < GameMain.maxProjectiles; i++)
                GameMain.projectile[i] = new Projectile { active = i < active, whoAmI = i,
                    type = Terraria.ID.ProjectileID.Count + 10, Center = new Vector2(i, i) };
            var pellet = NewPellet(0, new Vector2(400, 250));
            GameMain.projectile[0] = pellet.Projectile;
            for (int i = 0; i < fields; i++)
                GameMain.projectile[996 + i] = new Projectile { active = true, whoAmI = 996 + i, owner = 254,
                    type = ModContent.ProjectileType<PsychicFieldProjectile>(), Center = new Vector2(420, 260) };
            var search = (Func<Projectile>)typeof(LocatorPellet).GetMethod("FindClosestField", All)
                .CreateDelegate(typeof(Func<Projectile>), pellet);
            Check(ReferenceEquals(search(), fields == 0 ? null : GameMain.projectile[996]), "compiled field search keeps exact native result and ties");
            double milliseconds = Measure(() => search(), 20000);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) search();
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "compiled field search allocates no managed memory");
            Console.WriteLine($"Compiled field search: active={active}, fields={fields}, per1000={milliseconds * 1000:F3} ms, module={typeof(LocatorPellet).Assembly.ManifestModule.ModuleVersionId}");
        }
    }

    private static void CheckPelletDensity()
    {
        Type budget = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorPelletVisualBudget");
        if (budget == null) return; // Baseline comparisons use the same fixture against the previous assembly.
        var admit = (Func<Projectile, bool, bool>)budget.GetMethod("Admit", All)
            .CreateDelegate(typeof(Func<Projectile, bool, bool>));
        var clear = (Action)budget.GetMethod("Clear", All).CreateDelegate(typeof(Action));
        int Visible() => (int)budget.GetProperty("VisiblePellets", All).GetValue(null);
        var originalProjectiles = GameMain.projectile;
        Vector2 camera = GameMain.screenPosition, zoom = GameMain.GameViewMatrix.Zoom;
        try
        {
            Reset(); clear(); GameMain.screenPosition = Vector2.Zero; GameMain.GameViewMatrix.Zoom = Vector2.One;
            var pellets = Enumerable.Range(0, 999).Select(i => NewPellet(i, new Vector2(400, 250))).ToArray();
            GameMain.projectile = pellets.Select(p => p.Projectile).Append(new Projectile()).ToArray();
            Check(Visible() == 999, "density budget counts all visible pellets");
            var decisions = new bool[999, 2, 20];
            for (int i = 0; i < pellets.Length; i++)
            for (int kind = 0; kind < 2; kind++)
            {
                int accepted = 0;
                for (int opportunity = 0; opportunity < 20; opportunity++)
                    if (decisions[i, kind, opportunity] = admit(pellets[i].Projectile, kind == 0)) accepted++;
                Check(accepted is 2 or 3, "each emitter and shape receives its fractional share without starvation");
            }
            clear();
            for (int i = pellets.Length - 1; i >= 0; i--)
            for (int kind = 1; kind >= 0; kind--)
            for (int opportunity = 0; opportunity < 20; opportunity++)
                Check(admit(pellets[i].Projectile, kind == 0) == decisions[i, kind, opportunity],
                    "admission is independent of iteration order and the other shape stream");

            foreach (int count in new[] { 63, 100 })
            {
                foreach (var pellet in pellets) pellet.Projectile.active = pellet.Projectile.whoAmI < count;
                tickField.SetValue(null, ++tick);
                Check(Visible() == count, "small visible population is counted exactly");
                for (int n = 0; n < 20; n++)
                foreach (var pellet in pellets.Take(count))
                    Check(admit(pellet.Projectile, true) && admit(pellet.Projectile, false),
                        "63 and 100 visible pellets retain every original emission");
            }
            foreach (var pellet in pellets)
            {
                pellet.Projectile.active = true;
                pellet.Projectile.Center = pellet.Projectile.whoAmI < 100 ? new Vector2(400, 250) : new Vector2(90000, 90000);
            }
            tickField.SetValue(null, ++tick);
            Check(Visible() == 100 && admit(pellets[0].Projectile, true) && admit(pellets[998].Projectile, false),
                "offscreen pellets do not throttle a sparse visible scene");
            pellets[100].Projectile.Center = new Vector2(1000, 250);
            GameMain.GameViewMatrix.Zoom = new Vector2(.5f);
            tickField.SetValue(null, ++tick);
            Check(Visible() == 101, "zoomed-out viewport includes newly visible pellets");
            GameMain.GameViewMatrix.Zoom = new Vector2(2f);
            tickField.SetValue(null, ++tick);
            Check(Visible() == 100, "zoomed-in viewport excludes distant pellets");
            foreach (var pellet in pellets) pellet.Projectile.Center = new Vector2(400, 250);
            GameMain.GameViewMatrix.Zoom = Vector2.One;
            tickField.SetValue(null, ++tick); clear();
            int rejected = Array.FindIndex(pellets, p => !admit(p.Projectile, false) && !admit(p.Projectile, true));
            Check(rejected >= 0, "fixture has an emitter whose first opportunity is suppressed for both shapes");
            var projectile = pellets[rejected].Projectile;
            var visuals = typeof(LocatorPellet).Assembly.GetType("SariaMod.Items.Strange.LocatorLightShapeVisuals");
            var triangle = (Action<Projectile, Vector2, Vector2, float, float, Color>)visuals.GetMethod("SpawnPelletTriangle", All)
                .CreateDelegate(typeof(Action<Projectile, Vector2, Vector2, float, float, Color>));
            var bolt = (Action<Projectile, Vector2, Vector2, float, float, int, bool>)visuals.GetMethod("SpawnPelletLightning", All)
                .CreateDelegate(typeof(Action<Projectile, Vector2, Vector2, float, float, int, bool>));
            foreach (bool lightning in new[] { false, true })
            {
                Reset(771); clear();
                Dust prior = spawnTriangle(new Vector2(420, 240), Vector2.Zero, 0, 2, Color.Cyan);
                if (lightning) spawnBolt(new Vector2(400, 250), Vector2.One, .2f, 7, 7, true);
                else spawnTriangle(new Vector2(400, 250), Vector2.One, .2f, 2, Color.Cyan);
                int expectedRandom = GameMain.rand.Next();
                Reset(771); clear();
                prior = spawnTriangle(new Vector2(420, 240), Vector2.Zero, 0, 2, Color.Cyan);
                object previousShape = prior.customData;
                if (lightning) bolt(projectile, new Vector2(400, 250), Vector2.One, .2f, 7, 7, true);
                else triangle(projectile, new Vector2(400, 250), Vector2.One, .2f, 2, Color.Cyan);
                Check(GameMain.rand.Next() == expectedRandom, "suppression preserves the complete native initialization random sequence");
                Check(prior.active && ReferenceEquals(prior.customData, previousShape) && captureShapePoints(prior) == 9,
                    "budget changes leave existing complete shape carriers intact");
                Check(GameMain.dust.Count(d => d.active) == 1, "suppression retires only the newly created carrier");
            }

            clear();
            for (int n = 0; n < 30; n++) admit(projectile, true);
            projectile.identity++;
            bool[] reused = Enumerable.Range(0, 30).Select(_ => admit(projectile, true)).ToArray();
            clear();
            Check(reused.SequenceEqual(Enumerable.Range(0, 30).Select(_ => admit(projectile, true))),
                "identity reuse resets fractional state");
            projectile.owner++;
            reused = Enumerable.Range(0, 30).Select(_ => admit(projectile, false)).ToArray();
            clear();
            Check(reused.SequenceEqual(Enumerable.Range(0, 30).Select(_ => admit(projectile, false))),
                "owner reuse resets fractional state");
            var replacement = NewPellet(projectile.whoAmI, projectile.Center).Projectile;
            replacement.identity = projectile.identity; replacement.owner = projectile.owner;
            reused = Enumerable.Range(0, 30).Select(_ => admit(replacement, false)).ToArray();
            clear();
            Check(reused.SequenceEqual(Enumerable.Range(0, 30).Select(_ => admit(replacement, false))),
                "replacement projectile object resets fractional state");
            clear();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int n = 0; n < 10000; n++) admit(projectile, n % 2 == 0);
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "density admission allocates no managed memory");
            Console.WriteLine("PASS: pellet visual density, full effects through100, fair999-emitter sharing, camera/zoom, independent credits, native random preservation, existing-carrier lifetime and slot reuse.");
        }
        finally
        {
            clear(); GameMain.projectile = originalProjectiles; GameMain.screenPosition = camera;
            GameMain.GameViewMatrix.Zoom = zoom;
        }
    }

    private delegate NPC ChaseTargetFn(Projectile projectile, ref int cachedNpc, float maxDistanceToCheck);
    private delegate NPC ChaseTargetHook(ChaseTargetFn orig, Projectile projectile, ref int cachedNpc, float maxDistanceToCheck);

    private static void CheckPelletFieldHookOrdering()
    {
        Reset(); GameMain.screenPosition = Vector2.Zero;
        foreach (Projectile projectile in GameMain.projectile) projectile.active = false;
        foreach (NPC npc in GameMain.npc) npc.active = false;
        var pellet = NewPellet(0, new Vector2(400, 250));
        GameMain.projectile[0] = pellet.Projectile;
        int fieldType = ModContent.ProjectileType<PsychicFieldProjectile>();
        var lateField = new Projectile { type = fieldType, owner = 255, whoAmI = 998, width = 40, height = 40,
            Center = new Vector2(420, 260) };
        var tieField = new Projectile { type = fieldType, owner = 254, whoAmI = 997, width = 40, height = 40,
            Center = lateField.Center };
        GameMain.projectile[998] = lateField; GameMain.projectile[997] = tieField;
        bool change = true;
        // Pellets pick targets through LocatorPelletFastPath.ChaseTarget (the per-tick chaseable list),
        // not SariaCombatExtensions.ClosestNPCAt, so a targeting side effect is injected there. The
        // barrier list is also built once per tick, so every AI call below runs on a fresh tick.
        ChaseTargetHook predicate = (ChaseTargetFn orig, Projectile projectile, ref int cached, float maxDistance) =>
        {
            if (change) { change = false; lateField.active = true; }
            return orig(projectile, ref cached, maxDistance);
        };
        var method = typeof(LocatorPelletFastPath).GetMethod("ChaseTarget", All);
        HookEndpointManager.Add(method, predicate);
        try
        {
            tickField.SetValue(null, ++tick);
            pellet.AI();
            Check(!change && pellet.Projectile.ai[1] == 999,
                $"field activated during targeting is visible to the following field search (hookRan={!change}, active={lateField.active}, marker={pellet.Projectile.ai[1]})");
            tieField.active = true; pellet.Projectile.ai[0] = pellet.Projectile.ai[1] = 0;
            tickField.SetValue(null, ++tick);
            pellet.AI();
            Check(pellet.Projectile.ai[1] == 998, "equal-distance fields keep native slot ordering, including invalid/inactive owners");
            tieField.active = false; lateField.type = 1;
            Vector2 previousVelocity = pellet.Projectile.velocity;
            tickField.SetValue(null, ++tick);
            pellet.AI();
            Check(pellet.Projectile.velocity == previousVelocity * .985f,
                "same-update field death and slot type reuse do not leave a stale field result");
        }
        finally { HookEndpointManager.Remove(method, predicate); }
        Console.WriteLine("PASS: post-target field hook ordering, native field ties, owner parity and same-update slot reuse.");
    }
}
