using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    // Uses the real constructors, NPC.UpdateNPC, worm/Destroyer AI and frame
    // wrapper in the native attack fixture, not a recorder for follower motion.
    private static void FrozenNativeSegmentCoverage(ThermalFixture fixture, NpcFrozenController controller)
    {
        controller.OnWorldLoad();
        foreach (NPC npc in GameMain.npc) npc.active = false;
        FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
        NPC Spawn(int slot, int type, int style)
        {
            NPC attached = fixture.Spawn(slot);
            NPC npc = new NPC { whoAmI = slot, active = true, type = type, aiStyle = style,
                life = 1000, lifeMax = 1000, damage = 10, defense = 10, width = 32, height = 32,
                target = 0, direction = 1, spriteDirection = 1, noGravity = true, noTileCollide = true,
                timeLeft = 750, frame = new Rectangle(0, 0, 76, 1), position = new Vector2(2048, 2048),
                realLife = -1, scale = 1f };
            globals.SetValue(npc, globals.GetValue(attached));
            GameMain.npc[slot] = npc;
            return npc;
        }
        void Link(NPC head, NPC body, NPC tail)
        {
            head.ai[0] = body.whoAmI; body.ai[1] = head.whoAmI;
            body.ai[0] = tail.whoAmI; tail.ai[1] = body.whoAmI;
            foreach (NPC npc in new[] { head, body, tail })
            { npc.ai[3] = head.whoAmI; npc.realLife = head.whoAmI; }
        }
        void Freeze(NPC npc) => npc.AddBuff(fixture.Frozen, 900, quiet: true);
        void Thaw(NPC npc)
        {
            int index = npc.FindBuffIndex(fixture.Frozen);
            if (index >= 0) npc.DelBuff(index);
        }
        NPC head = Spawn(40, NPCID.WyvernHead, 6);
        NPC hand = Spawn(4, NPCID.WyvernLegs, 6);
        NPC tail = Spawn(41, NPCID.WyvernTail, 6);
        Link(head, hand, tail);

        foreach (Vector2 gap in new[] { new Vector2(170, 75), new Vector2(-170, 60), new Vector2(20, 5) })
        {
            Thaw(hand); controller.PostUpdateNPCs();
            Vector2 initial = new Vector2(2048, 2048);
            hand.position = initial; head.position = initial + gap; tail.position = initial - new Vector2(42, 0);
            hand.spriteDirection = 1; hand.rotation = .21f; hand.velocity = Vector2.Zero;
            hand.UpdateNPC(hand.whoAmI);
            Vector2 expected = hand.position;
            float angle = hand.rotation; int side = hand.spriteDirection;
            Console.WriteLine($"Native Wyvern leg control: gap={gap}, delta={expected - initial}, rotation={angle}, side={side}.");
            hand.position = initial; hand.spriteDirection = 1; hand.rotation = .21f; hand.velocity = Vector2.Zero;
            Freeze(hand); controller.PreUpdateNPCs();
            hand.UpdateNPC(hand.whoAmI); controller.PostUpdateNPCs();
            Near(hand.position, expected, "frozen Wyvern hand retains actual native link spacing for " + gap);
            Check(Math.Abs(hand.rotation - angle) < .0001f && hand.spriteDirection == side,
                "frozen Wyvern hand matches actual native rotation and side for " + gap);
        }

        // The hand has travelled since its original frozen pose. Freezing the
        // head must capture that current facing and keep the complete shape.
        head.velocity = new Vector2(-8, -3);
        float frozenHandAngle = hand.rotation; int frozenHandSide = hand.spriteDirection;
        Vector2 handOffset = hand.position - head.position, tailOffset = tail.position - head.position;
        Freeze(head);
        Console.WriteLine($"Before head alignment: handAngle={hand.rotation:R}, side={hand.spriteDirection}, spacing={Vector2.Distance(hand.Center,head.Center):R}, tailSpacing={Vector2.Distance(tail.Center,hand.Center):R}.");
        for (int tick = 0; tick < 20; tick++)
        {
            controller.PreUpdateNPCs();
            if (tick == 0) Console.WriteLine($"After head alignment: handAngle={hand.rotation:R}, side={hand.spriteDirection}, spacing={Vector2.Distance(hand.Center,head.Center):R}, tailSpacing={Vector2.Distance(tail.Center,hand.Center):R}.");
            if (tick % 2 == 0) { hand.UpdateNPC(4); head.UpdateNPC(40); tail.UpdateNPC(41); }
            else { head.UpdateNPC(40); tail.UpdateNPC(41); hand.UpdateNPC(4); }
            controller.PostUpdateNPCs();
            Near(hand.position - head.position, handOffset, "native frozen Wyvern hand offset tick " + tick);
            Near(tail.position - head.position, tailOffset, "native frozen Wyvern tail offset tick " + tick);
            Check(hand.rotation == frozenHandAngle && hand.spriteDirection == frozenHandSide,
                "head freeze captures the hand's current pose, tick " + tick);
        }
        head.netOffset = new Vector2(6, -3);
        Vector2 beforeFrame = head.position;
        head.FindFrame(); head.FindFrame();
        Near(head.position, beforeFrame, "two real frozen frame wrappers cannot accumulate a network position offset");
        head.netOffset = Vector2.Zero;

        // A ground collision can erase all frozen velocity. Thaw must resume
        // native steering with the saved momentum, without moving the player.
        head.velocity = Vector2.Zero; head.collideX = head.collideY = true;
        Vector2 playerPosition = GameMain.player[0].position;
        Thaw(head); controller.PostUpdateNPCs();
        Near(head.velocity, new Vector2(-8, -3), "Wyvern thaw restores pre-freeze steering momentum");
        Check(!head.collideX && !head.collideY, "Wyvern thaw clears obsolete frozen collision flags");
        Vector2 thawPosition = head.position;
        for (int tick = 0; tick < 30; tick++)
        {
            controller.PreUpdateNPCs();
            head.UpdateNPC(40); hand.UpdateNPC(4); tail.UpdateNPC(41);
            controller.PostUpdateNPCs();
        }
        Check(Vector2.Distance(head.position, thawPosition) > 80f && head.velocity.LengthSquared() > 4f,
            "actual native Wyvern head resumes sustained flight while its individually frozen hand still follows");
        Near(GameMain.player[0].position, playerPosition, "thaw recovery does not require moving the player");
        Console.WriteLine($"PASS: native Wyvern hands, head transition, stable whole-chain pose, balanced frame offset and stationary-player thaw; displacement={head.position - thawPosition}.");

        // Native body comparisons also cover non-Wyvern spacing branches.
        foreach (var species in new[] { (7, 8, 9, 6), (13, 14, 15, 6), (412, 413, 414, 6),
            (454, 455, 459, 6), (513, 514, 515, 6), (621, 622, 623, 6), (134, 135, 136, 37) })
        {
            controller.OnWorldLoad();
            foreach (NPC npc in GameMain.npc) npc.active = false;
            head = Spawn(40, species.Item1, species.Item4);
            head.boss = species.Item1 == NPCID.TheDestroyer;
            hand = Spawn(4, species.Item2, species.Item4);
            tail = Spawn(41, species.Item3, species.Item4);
            Link(head, hand, tail);
            Vector2 initial = hand.position;
            head.position += new Vector2(-140, 95);
            tail.position -= new Vector2(42, 0);
            hand.scale = 1.25f;
            try { hand.UpdateNPC(4); }
            catch (Exception ex)
            {
                Console.WriteLine($"Native species fixture failure: type={hand.type}, alpha={hand.alpha}, localAI={string.Join(",", hand.localAI)}, dustLastReady={GameMain.dust[GameMain.maxDust] != null}, projectile0Ready={GameMain.projectile[0] != null}.");
                foreach (var frame in new System.Diagnostics.StackTrace(ex).GetFrames())
                    Console.WriteLine($"Native failure frame {frame.GetMethod()}, IL offset={frame.GetILOffset():x}.");
                throw;
            }
            Vector2 expected = hand.position;
            float angle = hand.rotation; int side = hand.spriteDirection;
            hand.position = initial; hand.spriteDirection = 1; hand.rotation = 0; hand.velocity = Vector2.Zero;
            Freeze(hand); controller.PreUpdateNPCs();
            hand.UpdateNPC(4); controller.PostUpdateNPCs();
            Near(hand.position, expected, "native frozen follower spacing for NPC " + hand.type);
            Check(Math.Abs(hand.rotation - angle) < .0001f && hand.spriteDirection == side,
                "native frozen follower orientation for NPC " + hand.type);
            head.velocity = new Vector2(-7, -2);
            if (species.Item1 == NPCID.EaterofWorldsHead || species.Item1 == NPCID.TheDestroyer)
            {
                Freeze(head);
                Check(!head.HasBuff(fixture.Frozen) && !hand.HasBuff(fixture.Frozen),
                    "native boss head and body reject freezing for type " + species.Item1);
                continue;
            }
            Freeze(head); controller.PreUpdateNPCs(); head.UpdateNPC(40); controller.PostUpdateNPCs();
            head.velocity = Vector2.Zero;
            Thaw(head); controller.PostUpdateNPCs();
            Near(head.velocity, new Vector2(-7, -2), "segmented thaw restores steering for head " + head.type);
        }
        Console.WriteLine("PASS: native nonboss body spacing/orientation/thaw momentum; Eater and Destroyer head/body freeze immunity.");

    }
}
