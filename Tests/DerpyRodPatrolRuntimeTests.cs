using System;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class DerpyRodMovementRuntimeTests
{
    private static NPC NativeFixture(int slot, int type)
    {
        NPC npc = Spawn(slot, type);
        Array globals = (Array)Globals.GetValue(npc);
        npc.SetDefaults(type);
        Globals.SetValue(npc, globals);
        npc.whoAmI = slot;
        npc.active = true;
        npc.target = 0;
        npc.Center = new Vector2(2048, 2048);
        // Contact damage has a separate initialized engine fixture. These cases
        // measure movement, links and native appearance without inflicting hits.
        npc.damage = npc.defDamage = 0;
        Global(npc).SetDefaults(npc);
        return npc;
    }

    private static void CheckPatrolAndHoldBehaviours()
    {
        CheckEveryWormPatrol();
        CheckNativeWormVisibility();
        CheckOrdinaryPatrolIntegration();
        CheckHoldAndReturnBehaviour();
    }

    private static void CheckEveryWormPatrol()
    {
        for (int row = 0; row < DerpyRodUISystem.WormOptionCount; row++)
        {
            ResetNPCs();
            int type = DerpyRodUISystem.GetNPCType(DerpyRodUISystem.GetWormNPCIndex(row));
            NPC head = NativeFixture(10, type);
            Global(head).Configure(head, 0, DerpyRodAIMode.Patrol, DerpyRodCondition.None, 0);
            // Full native chains are exercised below. Here a nonzero link marks
            // an initialized head so its commanded path can be measured alone.
            if (type != NPCID.StardustWormHead) head.ai[0] = 11;
            Vector2 anchor = head.Center;
            float minX = 0, maxX = 0, minY = 0, maxY = 0, maxStep = 0;
            bool finite = true, heldByController = true, bounded = true;
            for (int tick = 1; tick <= 1080; tick++)
            {
                heldByController &= !Global(head).PreAI(head);
                Global(head).PostAI(head);
                head.position += head.velocity;
                Vector2 offset = head.Center - anchor;
                finite &= float.IsFinite(head.rotation) && float.IsFinite(head.position.X) && float.IsFinite(head.position.Y);
                bounded &= Math.Abs(offset.X) <= 480.01f && Math.Abs(offset.Y) <= 240.01f;
                minX = Math.Min(minX, offset.X); maxX = Math.Max(maxX, offset.X);
                minY = Math.Min(minY, offset.Y); maxY = Math.Max(maxY, offset.Y);
                maxStep = Math.Max(maxStep, head.velocity.Length());
                if (tick == 540 || tick == 1080)
                    Check(offset.Length() < 0.02f, $"worm {type}: enlarged figure eight crosses its spawn center at tick {tick}");
            }
            Console.WriteLine($"Patrol diagnostic: type={type}, x=[{minX},{maxX}], y=[{minY},{maxY}], maxStep={maxStep}");
            Check(heldByController && finite && bounded && maxStep < 4f
                && maxX - minX > 959f && maxY - minY > 479f,
                $"worm {type}: patrol completes the full 960 by 480 figure eight smoothly in 1080 ticks");
        }
    }

    private static void CheckNativeWormVisibility()
    {
        Action<NPC> wormAI = typeof(NPC).GetMethod("AI_006_Worms", All).CreateDelegate<Action<NPC>>();
        Action<NPC> destroyerAI = typeof(NPC).GetMethod("AI_037_Destroyer", All).CreateDelegate<Action<NPC>>();
        Dust[] previousDust = GameMain.dust;
        bool previousPaused = GameMain.gamePaused;
        bool previousMenu = GameMain.gameMenu;
        try
        {
            GameMain.dust = new Dust[GameMain.maxDust + 1];
            for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust();
            GameMain.gamePaused = true;
            GameMain.gameMenu = true;
            foreach (var family in WormFamilies)
            foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Stand, DerpyRodAIMode.Patrol })
            {
                ResetNPCs();
                NPC head = NativeFixture(10, family.Head);
                Global(head).Configure(head, 0, mode, DerpyRodCondition.None, 0);
                NPC body = NativeFixture(11, family.Body);
                Global(body).OnSpawn(body, new EntitySource_Parent(head));
                NPC tail = NativeFixture(12, family.Tail);
                Global(tail).OnSpawn(tail, new EntitySource_Parent(body));
                head.ai[0] = body.whoAmI;
                body.ai[0] = tail.whoAmI;
                body.ai[1] = head.whoAmI;
                tail.ai[1] = body.whoAmI;
                body.ai[3] = tail.ai[3] = head.whoAmI;
                body.realLife = tail.realLife = family.Head == NPCID.EaterofWorldsHead ? -1 : head.whoAmI;
                body.Center = head.Center - new Vector2(Math.Max(40, body.width), 0);
                tail.Center = body.Center - new Vector2(Math.Max(40, tail.width), 0);
                // Native Destroyer arms accumulate this timer before firing.
                // Keep the movement/fade fixture below its projectile threshold.
                if (family.Head == NPCID.TheDestroyer) body.localAI[0] = tail.localAI[0] = -1000;
                Console.WriteLine($"Native worm fade start: head={head.type}, mode={mode}, alpha={head.alpha}/{body.alpha}/{tail.alpha}");
                for (int tick = 0; tick < 24; tick++)
                {
                    Check(!Global(head).PreAI(head), $"worm {head.type}, {mode}: initialized head uses commanded movement");
                    Global(head).PostAI(head);
                    head.position += head.velocity;
                    foreach (NPC segment in new[] { body, tail })
                    {
                        Check(Global(segment).PreAI(segment), $"worm {head.type}, {mode}: native body update remains enabled");
                        if (family.Head == NPCID.TheDestroyer)
                            InvokeGuard("KeepControlledDestroyerActive", segment, destroyerAI);
                        else
                            wormAI(segment);
                        Global(segment).PostAI(segment);
                        Check(segment.active && segment.life > 0 && float.IsFinite(segment.position.X)
                            && float.IsFinite(segment.position.Y) && float.IsFinite(segment.rotation),
                            $"worm {head.type}, part {segment.type}, {mode}, tick {tick}: native chain remains alive and finite");
                    }
                }
                Console.WriteLine($"Native worm fade end: head={head.type}, mode={mode}, alpha={head.alpha}/{body.alpha}/{tail.alpha}");
                Check(head.alpha == 0 && body.alpha == 0 && tail.alpha == 0,
                    $"worm {head.type}, {mode}: head and native body finish their actual spawn fades");
                if (family.Head == NPCID.CultistDragonHead || family.Head == NPCID.BloodEelHead)
                    Check(!head.dontTakeDamage && !body.dontTakeDamage && !tail.dontTakeDamage,
                        $"worm {head.type}, {mode}: visible chain exits native fade invulnerability");
            }
        }
        finally
        {
            Call("RestoreRedirectedPlayer", null);
            GameMain.dust = previousDust;
            GameMain.gamePaused = previousPaused;
            GameMain.gameMenu = previousMenu;
        }
    }

    private static void CheckOrdinaryPatrolIntegration()
    {
        Tilemap previousTiles = GameMain.tile;
        bool previousSolid = GameMain.tileSolid[TileID.Stone];
        try
        {
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)512, (ushort)512 }, null);
            GameMain.tileSolid[TileID.Stone] = true;
            for (int x = 80; x < 180; x++)
            {
                Tile tile = GameMain.tile[x, 145];
                tile.HasTile = true;
                tile.TileType = TileID.Stone;
            }
            foreach (int type in new int[] { NPCID.Zombie, NPCID.Ghost })
            {
                ResetNPCs();
                NPC npc = NativeFixture(10, type);
                npc.Center = new Vector2(2048, 2140);
                Global(npc).Configure(npc, 0, DerpyRodAIMode.Patrol, DerpyRodCondition.None, 0);
                Vector2 anchor = npc.Center;
                if (npc.noGravity) npc.position.Y += 80;
                float minX = 0, maxX = 0;
                bool preserved = true, bounded = true;
                for (int tick = 0; tick < 1080; tick++)
                {
                    Vector2 before = npc.position;
                    npc.oldPosition = before - new Vector2(0, 777);
                    float fallingSpeed = npc.velocity.Y;
                    Check(!Global(npc).PreAI(npc), $"patrol {type}: custom motion suppresses native attack AI");
                    Global(npc).PostAI(npc);
                    preserved &= npc.position == before && (npc.noGravity || npc.velocity.Y == fallingSpeed);
                    // Engine order: PostAI, gravity, native tile collision, integration.
                    if (!npc.noGravity) npc.velocity.Y = Math.Min(10f, npc.velocity.Y + 0.3f);
                    if (!npc.noTileCollide)
                        npc.velocity = Collision.TileCollision(npc.position, npc.velocity, npc.width, npc.height);
                    npc.position += npc.velocity;
                    float offset = npc.Center.X - anchor.X;
                    bounded &= Math.Abs(offset) <= 240.01f && float.IsFinite(npc.position.Y);
                    minX = Math.Min(minX, offset); maxX = Math.Max(maxX, offset);
                }
                Console.WriteLine($"Ordinary patrol diagnostic: type={type}, x=[{minX},{maxX}], y={npc.position.Y}, vy={npc.velocity.Y}");
                Check(preserved && bounded && minX < -230 && maxX > 230,
                    $"patrol {type}: left/right movement stays within the spawn bounds without rewinding position or ground gravity");
                Check(npc.noGravity ? Math.Abs(npc.Center.Y - anchor.Y) < 0.01f
                    : Math.Abs(npc.position.Y + npc.height - 145 * 16) < 0.1f,
                    $"patrol {type}: normal integration settles to its flight height or solid floor");
            }
            ResetNPCs();
            NPC blocked = NativeFixture(10, NPCID.Zombie);
            Global(blocked).Configure(blocked, 0, DerpyRodAIMode.Patrol, DerpyRodCondition.None, 0);
            for (int y = 110; y < 145; y++)
            {
                Tile tile = GameMain.tile[132, y];
                tile.HasTile = true;
                tile.TileType = TileID.Stone;
            }
            blocked.position.X = 132 * 16 - blocked.width - 0.5f;
            Global(blocked).PreAI(blocked);
            Global(blocked).PostAI(blocked);
            Check(blocked.velocity.X < 0 && Global(blocked).PatrolDirection == -1,
                "ordinary patrol reverses at a native solid-tile obstruction");
        }
        finally
        {
            GameMain.tile = previousTiles;
            GameMain.tileSolid[TileID.Stone] = previousSolid;
        }
    }

    private static void CheckHoldAndReturnBehaviour()
    {
        foreach (int type in new int[] { NPCID.Zombie, NPCID.Ghost })
        foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Stand, DerpyRodAIMode.Follow, DerpyRodAIMode.Feral })
        {
            ResetNPCs();
            NPC npc = NativeFixture(10, type);
            Global(npc).Configure(npc, 0, mode, DerpyRodCondition.None, 0);
            if (mode == DerpyRodAIMode.Follow) npc.Center = (Vector2)Call("GetFollowTargetCenter", null, npc);
            npc.velocity.Y = npc.noGravity ? 0 : 4;
            Vector2 playerPosition = GameMain.player[0].position;
            Global(npc).PreAI(npc);
            Global(npc).PostAI(npc);
            Check(npc.velocity.X == 0 && npc.velocity.Y == (npc.noGravity ? 0 : 4)
                && GameMain.player[0].position == playerPosition,
                $"{mode}, NPC {type}: idle holds horizontal motion, retains ground gravity and does not target players");
        }
        foreach (int type in new int[] { NPCID.WyvernHead, NPCID.Ghost })
        {
            ResetNPCs();
            NPC guard = NativeFixture(10, type);
            Global(guard).Configure(guard, 0, DerpyRodAIMode.AttackAndDefend, DerpyRodCondition.None, 0);
            guard.ai[0] = 11;
            Vector2 origin = guard.Center;
            guard.Center += new Vector2(240, 100);
            for (int tick = 0; tick < 240; tick++)
            {
                Check(!Global(guard).PreAI(guard), $"guard {type}: an empty battlefield uses return-to-post steering");
                Global(guard).PostAI(guard);
                guard.position += guard.velocity;
            }
            Check(Vector2.Distance(guard.Center, origin) <= 12.01f && guard.velocity == Vector2.Zero,
                $"guard {type}: after combat the guard returns to its original post and stops");
        }
        ResetNPCs();
        NPC groundGuard = NativeFixture(10, NPCID.Zombie);
        Global(groundGuard).Configure(groundGuard, 0, DerpyRodAIMode.AttackAndDefend, DerpyRodCondition.None, 0);
        Vector2 groundOrigin = groundGuard.Center;
        groundGuard.position.X += 160;
        Vector2 realPlayer = GameMain.player[0].position;
        Check(Global(groundGuard).PreAI(groundGuard) && groundGuard.aiStyle == 3
            && GameMain.player[0].Center == groundOrigin,
            "ground guard returns through its native walking AI using the original spawn post");
        Global(groundGuard).PostAI(groundGuard);
        Check(GameMain.player[0].position == realPlayer, "ground guard return immediately restores the real player after AI");
    }
}
