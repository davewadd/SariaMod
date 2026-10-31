using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static void FrozenWaterFieldCoverage(ThermalFixture fixture, NpcFrozenController controller, CorpseFixture corpses)
    {
        Projectile[] oldProjectiles = GameMain.projectile;
        int oldMode = GameMain.netMode;
        WorldSections oldSections = GameMain.sectionManager;
        uint oldTick = GameMain.GameUpdateCount;
        var water = new WaterBallLiquidSystem();
        var reads = new WaterBallLiquidReads();
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
        GameMain.projectile = Enumerable.Range(0, GameMain.maxProjectiles + 1).Select(_ => new Projectile()).ToArray();
        T Ball<T>(int slot, float radius) where T : WaterBall, new()
        {
            var mod = new T();
            var projectile = new Projectile { whoAmI = slot, identity = 700 + slot, owner = 0, active = true, width = 56, height = 56 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
            projectile.Center = new Vector2(2400, 2400); projectile.scale = radius / 28;
            GameMain.projectile[slot] = projectile;
            return mod;
        }
        var core = Ball<WaterSummon>(700, 28);
        var field = Ball<WaterSummonField>(701, 304);
        field.Projectile.ai[0] = core.Projectile.identity;
        NPC Spawn(int slot, int height = 40, int style = 3)
        {
            NPC attached = fixture.Spawn(slot);
            var npc = new NPC { whoAmI = slot, active = true, type = style == 6 ? NPCID.WyvernBody : NPCID.GreekSkeleton,
                aiStyle = style, width = 24, height = height, life = 1000, lifeMax = 1000, realLife = -1,
                target = 0, timeLeft = 750, noGravity = true, noTileCollide = true, scale = 1,
                frame = new Rectangle(0, 0, 40, 1), position = new Vector2(2390, 2440) };
            globals.SetValue(npc, globals.GetValue(attached)); GameMain.npc[slot] = npc;
            return npc;
        }
        void Reset()
        { controller.OnWorldLoad(); foreach (NPC npc in GameMain.npc) npc.active = false; }
        void Tick(NPC[] bodies)
        {
            clock.SetValue(null, GameMain.GameUpdateCount + 1);
            controller.PreUpdateNPCs();
            foreach (NPC npc in bodies)
            {
                if (!npc.active) continue;
                npc.wetCount = 10; // Suppress native splash cosmetics in the headless fixture.
                npc.UpdateNPC(npc.whoAmI);
            }
            controller.PostUpdateNPCs();
        }
        try
        {
            typeof(WaterBallLiquidReads).GetMethod("InstallAssembly", All).Invoke(null, new object[] { typeof(GameMain).Assembly });
            typeof(WaterBallLiquidReads).GetMethod("InstallAssembly", All).Invoke(null, new object[] { typeof(WaterBall).Assembly });
            water.Load(); water.OnWorldLoad();
            GameMain.sectionManager = new WorldSections(4, 4);
            GameMain.sectionManager.SetTilesLoaded(0, 0, GameMain.maxTilesX - 1, GameMain.maxTilesY - 1);
            Check(GameMain.sectionManager.TilesLoaded(140, 140, 160, 160),
                "native client update fixture has loaded world sections");
            MethodInfo bodyPoint = Capture.Assembly.GetType("SariaMod.BurningBodyFlameVisuals", true)
                .GetMethod("GetNPCBodyWorldPosition", All);
            Vector2 IcePoint(NPC npc) => (Vector2)bodyPoint.Invoke(null,
                new object[] { npc, new Rectangle(0, 0, 32, 50), new Vector2(16, 25), false });
            var anchoredBodies = new[]
            {
                (NPCID.ManEater, 13), (NPCID.Snatcher, 13), (NPCID.AngryTrapper, 13),
                (NPCID.GiantFungiBulb, 13), (NPCID.FungiBulb, 13), (NPCID.PlanterasHook, 52),
                (NPCID.TargetDummy, 92), (NPCID.DD2LanePortal, 106), (NPCID.Antlion, 19)
            };
            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient })
            foreach (bool submerged in new[] { false, true })
            foreach (var (type, style) in anchoredBodies)
            {
                GameMain.netMode = mode;
                Reset();
                core.Projectile.active = field.Projectile.active = submerged;
                NPC npc = Spawn(60, 40, style); npc.type = type;
                if (type == NPCID.TargetDummy) npc.noGravity = npc.noTileCollide = false;
                npc.AddBuff(fixture.Frozen, 3000, true);
                Vector2 anchor = npc.position, iceAnchor = IcePoint(npc);
                for (int tick = 0; tick < 600; tick++)
                {
                    npc.velocity = new Vector2(3, -2);
                    Tick(new[] { npc });
                    if (tick == 0)
                        Console.WriteLine($"Frozen anchor: type={type}, style={style}, mode={mode}, submerged={submerged}, displacement={npc.position - anchor}.");
                    Near(npc.position, anchor, $"anchored frozen body stays fixed, type={type}, mode={mode}, submerged={submerged}");
                    Near(IcePoint(npc), iceAnchor, "ice fallback stays on the fixed body instead of floating away");
                    Check(npc.velocity == Vector2.Zero && npc.HasBuff(fixture.Frozen),
                        "anchored freeze cancels native movement without thawing");
                }
            }
            GameMain.netMode = NetmodeID.SinglePlayer;
            core.Projectile.active = field.Projectile.active = true;
            foreach (var (type, style) in new[] { (NPCID.DemonEye, 2), (NPCID.GraniteFlyer, 91), (NPCID.Antlion, 19) })
            {
                Reset();
                NPC npc = Spawn(60, 40, style); npc.type = type;
                if (style == 19) npc.noGravity = npc.noTileCollide = false;
                npc.AddBuff(fixture.Frozen, 3000, true);
                float startY = npc.position.Y;
                for (int tick = 0; tick < 240; tick++) Tick(new[] { npc });
                Check(npc.position.Y < startY - 300,
                    "mobile frozen enemy still floats, including an antlion outside its burrow, type=" + type);
                core.Projectile.active = field.Projectile.active = false;
                float floatingY = npc.position.Y;
                Tick(new[] { npc });
                Check(npc.position.Y > floatingY, "mobile frozen enemy still falls when water disappears, type=" + type);
                core.Projectile.active = field.Projectile.active = true;
            }
            foreach (int height in new[] { 16, 40, 80 })
            {
                Reset(); NPC npc = Spawn(60, height); npc.AddBuff(fixture.Frozen, 3000, true);
                float initialY = npc.position.Y, largestStep = 0, minY = float.MaxValue, maxY = float.MinValue;
                for (int tick = 0; tick < 600; tick++)
                {
                    float before = npc.position.Y; Tick(new[] { npc });
                    if (tick >= 400)
                    { largestStep = Math.Max(largestStep, Math.Abs(npc.position.Y - before)); minY = Math.Min(minY, npc.position.Y); maxY = Math.Max(maxY, npc.position.Y); }
                }
                float target = 2400 - 304 - height * .75f;
                Console.WriteLine($"Field float: height={height}, rise={initialY - npc.position.Y:F2}, y={npc.position.Y:F2}, expected={target:F2}, step={largestStep:F3}, bob={maxY-minY:F3}.");
                Check(npc.HasBuff(fixture.Frozen) && initialY - npc.position.Y > 300 && Math.Abs(npc.position.Y - target) < 3,
                    "actual frozen NPC update rises to the summoned water surface, height=" + height);
                Check(largestStep < .5f && maxY - minY < 5, "frozen NPC settles into stable surface bob, height=" + height);
            }
            foreach (bool corpse in new[] { false, true })
            {
                Reset(); NPC[] body = Enumerable.Range(60, 3).Select(slot => Spawn(slot, 32, 6)).ToArray();
                body[0].type = NPCID.WyvernHead;
                for (int i = 0; i < body.Length; i++)
                {
                    body[i].position.X -= 42 * i;
                    body[i].realLife = body[0].whoAmI; body[i].ai[3] = body[0].whoAmI;
                    if (i > 0) { body[i].ai[1] = body[i - 1].whoAmI; body[i - 1].ai[0] = body[i].whoAmI; }
                }
                body[0].AddBuff(fixture.Frozen, 3000, true);
                controller.PreUpdateNPCs();
                if (corpse) body = corpses.Kill(body[0], controller, body);
                Vector2[] offsets = body.Select(npc => npc.position - body[0].position).ToArray();
                for (int tick = 0; tick < 600; tick++) Tick(body);
                Check(body.All(NpcFrozenController.HasFrozenEffect) && body[0].position.Y < 2100
                    && body.Select((npc, i) => Vector2.Distance(npc.position - body[0].position, offsets[i])).Max() < .02f,
                    "connected frozen body floats with its shape intact, corpse=" + corpse);
                float before = body[0].position.Y;
                field.Projectile.active = core.Projectile.active = false; Tick(body);
                Check(body[0].position.Y > before, "removing water immediately releases the floating body, corpse=" + corpse);
                field.Projectile.active = core.Projectile.active = true;
            }
            Reset(); NPC outside = Spawn(60); outside.position = new Vector2(2660, 2660); outside.AddBuff(fixture.Frozen, 900, true);
            float dryY = outside.position.Y; Tick(new[] { outside });
            Check(outside.position.Y > dryY, "circular bounding-box corners do not provide false buoyancy");
            Reset(); NPC edge = Spawn(60); edge.position = new Vector2(2630, 2350); edge.AddBuff(fixture.Frozen, 900, true);
            for (int tick = 0; tick < 220; tick++) Tick(new[] { edge });
            float curvedTop = 2400 - MathF.Sqrt(304 * 304 - 230 * 230) - edge.height * .75f;
            Check(Math.Abs(edge.position.Y - curvedTop) < 3, "side buoyancy settles on the curved surface rather than the field's highest point");
            Console.WriteLine("Frozen water-field tests use real NPC updates, native terrain collision, connected remnant movement and active core identity.");
        }
        finally
        {
            reads.Unload(); water.Unload(); controller.OnWorldLoad();
            GameMain.projectile = oldProjectiles; clock.SetValue(null, oldTick);
            GameMain.netMode = oldMode;
            GameMain.sectionManager = oldSections;
        }
    }
}
