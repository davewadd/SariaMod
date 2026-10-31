using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class DerpyRodMovementRuntimeTests
{
    private static void InvokeSentryUpdate(NPC npc, Action<NPC, int> native)
    {
        MethodInfo method = Rod.GetMethod("KeepSentryPositionAfterUpdate", All);
        var self = Expression.Parameter(typeof(NPC));
        var index = Expression.Parameter(typeof(int));
        Delegate original = Expression.Lambda(method.GetParameters()[0].ParameterType,
            Expression.Invoke(Expression.Constant(native), self, index), self, index).Compile();
        method.Invoke(null, new object[] { original, npc, npc.whoAmI });
    }

    private static void CheckSentryMode()
    {
        ResetNPCs();
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null, new object[] { (ushort)512, (ushort)512 }, null);
        GameMain.maxTilesX = GameMain.maxTilesY = 512;
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(41);
        GameMain.player[0].active = true; GameMain.player[0].dead = false; GameMain.player[0].ghost = false;
        for (int i = 1; i < GameMain.maxPlayers; i++) GameMain.player[i].active = false;
        GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        var nativeAI = typeof(NPC).GetMethod("VanillaAI_Inner", All).CreateDelegate<Action<NPC>>();
        var nativeFrames = typeof(NPC).GetMethod("VanillaFindFrame", All).CreateDelegate<Action<NPC, int, bool, int>>();
        var spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float),
                typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        var shots = new List<(Vector2 Center, Vector2 Velocity, int Type, DerpyRodGlobalProjectile Source)>();
        Func<IEntitySource, float, float, float, float, int, int, float, int, float, float, int> capture =
            (source, x, y, vx, vy, type, damage, kb, owner, ai0, ai1) =>
            {
                Entity parent = (source as EntitySource_Parent)?.Entity;
                Check(parent is NPC, "Sentry native attack retains the real NPC spawn source");
                Projectile shot = NewProjectileSource(parent);
                shot.type = type; shot.damage = damage; shot.velocity = new Vector2(vx, vy);
                var control = shot.GetGlobalProjectile<DerpyRodGlobalProjectile>();
                control.PostAI(shot);
                Check(shot.active && shot.hostile && !shot.friendly && control.CanHitPlayer(shot, GameMain.player[0]),
                    "Sentry projectiles keep their native hostile allegiance and player hit permission");
                shots.Add((new Vector2(x, y), shot.velocity, type, control));
                GameMain.projectile[800] = shot;
                return 800;
            };
        HookEndpointManager.Add(spawn, capture);
        try
        {
            foreach (int netMode in new[] { NetmodeID.SinglePlayer, NetmodeID.Server, NetmodeID.MultiplayerClient })
            foreach (int side in new[] { -1, 1 })
            {
                ResetNPCs(); shots.Clear(); GameMain.netMode = netMode;
                NPC harpy = NativeFixture(10, NPCID.Harpy);
                harpy.damage = harpy.defDamage = 25;
                Global(harpy).Configure(harpy, 0, DerpyRodAIMode.Sentry, DerpyRodCondition.None, 0);
                Vector2 anchor = harpy.Center;
                GameMain.player[0].Center = anchor + new Vector2(side * 400, 40);
                Vector2 playerPosition = GameMain.player[0].position;
                for (int tick = 0; tick < 100; tick++)
                {
                    // Simulate an outside displacement and knockback before
                    // Terraria's next update, then execute the actual Harpy AI.
                    harpy.position += new Vector2(2.5f, -1.25f);
                    harpy.velocity = new Vector2(-8, 5);
                    InvokeSentryUpdate(harpy, (npc, index) =>
                    {
                        Check(npc.Center == anchor && npc.velocity == Vector2.Zero, "Sentry cancels displacement before native AI aims");
                        Check(Global(npc).PreAI(npc), "Sentry runs native AI instead of Stand's AI suppression");
                        nativeAI(npc);
                        Global(npc).PostAI(npc);
                        Check(npc.Center == anchor && npc.velocity == Vector2.Zero, "PostAI holds position without clearing attack state");
                        nativeFrames(npc, 20, false, npc.type);
                        // UpdateNPC's later integration must also be neutralized.
                        npc.position += new Vector2(0.25f, 0.3f);
                        npc.netOffset = new Vector2(3, 4);
                    });
                    Check(harpy.Center == anchor && harpy.velocity == Vector2.Zero && harpy.netOffset == Vector2.Zero,
                        "Sentry ends every full update at the exact anchor without smoothing drift");
                    Check(harpy.direction == side && harpy.spriteDirection == side && harpy.target == 0,
                        "stationary Harpy turns its target and visible sprite toward the player");
                    Check(GameMain.player[0].position == playerPosition, "Sentry never redirects or moves the actual player");
                }
                int expected = netMode == NetmodeID.MultiplayerClient ? 0 : 3;
                Console.WriteLine($"Sentry Harpy: mode={netMode}, side={side}, feathers={shots.Count}, expected={expected}, position={harpy.Center}, timer={harpy.ai[0]}");
                Check(shots.Count == expected, "stationary Harpy preserves native 30/60/90-tick feathers and server authority");
                Check(shots.All(s => s.Type == ProjectileID.HarpyFeather && s.Center == anchor
                    && Vector2.Dot(Vector2.Normalize(s.Velocity), Vector2.Normalize(GameMain.player[0].Center - anchor)) > 0.8f),
                    "native feathers originate at the held Harpy and aim toward the real player");
                int cooldown = 0;
                Check(harpy.damage == 25 && !harpy.friendly && Global(harpy).CanHitPlayer(harpy, GameMain.player[0], ref cooldown),
                    "Sentry preserves NPC contact damage independently of shooting");
            }

            GameMain.netMode = NetmodeID.SinglePlayer;
            foreach (int type in new[] { 481 /* Hoplite */, NPCID.SkeletonArcher, NPCID.SkeletonSniper })
            {
                ResetNPCs(); shots.Clear();
                NPC shooter = NativeFixture(10, type);
                shooter.Bottom = new Vector2(2048, 2208);
                Global(shooter).Configure(shooter, 0, DerpyRodAIMode.Sentry, DerpyRodCondition.None, 0);
                Vector2 anchor = shooter.Center;
                GameMain.player[0].Center = anchor + new Vector2(400, 0);
                for (int x = 100; x < 180; x++)
                {
                    Tile tile = GameMain.tile[x, 138];
                    tile.HasTile = true; tile.TileType = TileID.Dirt;
                }
                for (int tick = 0; tick < 600; tick++)
                {
                    shooter.collideY = true;
                    Check(Global(shooter).PreAI(shooter), "ground Sentry permits its native shooting branch");
                    nativeAI(shooter);
                    Global(shooter).PostAI(shooter);
                    Check(shooter.Center == anchor && shooter.velocity == Vector2.Zero,
                        "ground shooter stays at its anchor throughout its native attack cycle");
                }
                Console.WriteLine($"Sentry ground shooter: type={type}, shots={shots.Count}, ai=[{string.Join(",", shooter.ai)}], position={shooter.Center}");
                Check(shots.Count > 0, "stationary Hoplite, Archer and Sniper retain actual native ranged attacks");
            }
            foreach (int type in new[] { 481 /* Hoplite */, NPCID.SkeletonArcher, NPCID.SkeletonSniper, NPCID.Derpling })
            {
                ResetNPCs();
                NPC npc = NativeFixture(10, type);
                Global(npc).Configure(npc, 0, DerpyRodAIMode.Sentry, DerpyRodCondition.None, 0);
                Vector2 anchor = npc.Center;
                bool gravityFlag = npc.noGravity, collisionFlag = npc.noTileCollide;
                InvokeSentryUpdate(npc, (current, index) =>
                {
                    Check(Global(current).PreAI(current), "ground Sentry still permits native AI");
                    current.ai[2] = 45; current.position += new Vector2(80, -20); current.velocity = new Vector2(12, -9);
                    Global(current).PostAI(current);
                    current.velocity.Y += 0.3f; current.position += current.velocity;
                });
                Check(npc.Center == anchor && npc.velocity == Vector2.Zero && npc.ai[2] == 45
                    && npc.noGravity == gravityFlag && npc.noTileCollide == collisionFlag,
                    "Sentry holds jumping, gravity and direct AI repositioning without rewriting physics flags or attack timers");
                NPC remote = NativeFixture(30, type);
                using (var reader = new BinaryReader(new MemoryStream(Encode(npc))))
                    Global(remote).ReceiveExtraAI(remote, new BitReader(reader), reader);
                remote.Center += new Vector2(200, 200);
                Global(remote).PreAI(remote); Global(remote).PostAI(remote);
                Check(Global(remote).AIMode == DerpyRodAIMode.Sentry && remote.Center == anchor,
                    "late observer receives the Sentry mode and existing serialized anchor");
            }

            ResetNPCs();
            NPC ordinary = NativeFixture(10, NPCID.Harpy);
            Vector2 before = ordinary.position;
            InvokeSentryUpdate(ordinary, (npc, _) => npc.position += new Vector2(7, 5));
            Check(ordinary.position == before + new Vector2(7, 5), "ordinary NPC updates are unchanged");
            Global(ordinary).Configure(ordinary, 0, DerpyRodAIMode.Stand, DerpyRodCondition.None, 0);
            Check(!Global(ordinary).PreAI(ordinary), "Stand retains its original no-attack AI behavior");
            Global(ordinary).Configure(ordinary, 0, DerpyRodAIMode.Sentry, DerpyRodCondition.None, 0);
            Vector2 sentryAnchor = ordinary.Center;
            try { InvokeSentryUpdate(ordinary, (npc, _) => { npc.position += Vector2.One * 50; throw new InvalidOperationException("fixture"); }); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { }
            Check(ordinary.Center == sentryAnchor, "Sentry final position restoration also survives an interrupted update");
        }
        finally
        {
            HookEndpointManager.Remove(spawn, capture);
            GameMain.netMode = NetmodeID.SinglePlayer;
            ResetNPCs();
        }
        Console.WriteLine("PASS: Sentry native Harpy firing, player-facing animation, stationary integration, contact/projectile hostility, observer anchor and unchanged Stand.");
    }
}
