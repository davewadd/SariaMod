using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Gores;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private delegate bool GlobalStrike(NPC npc, ref double damage, int defense, ref float knockback, int direction, ref bool crit);
    private delegate void FrozenSend(int type, int remote, int ignore, NetworkText text, int number, float n2, float n3, float n4, int n5, int n6, int n7);
    private delegate void FrozenRequest(NPC npc, Projectile projectile, int damage, float knockback, int direction, bool crit);
    private sealed class EndSariaContactTick : Exception { }

    // Exercise the installed engine's minion damage recalculation and Saria's
    // actual AI up to contact damage. Stop before unrelated biome/audio/movement.
    private static void TickSariaContact(Projectile projectile)
    {
        int oldMode = GameMain.netMode, oldPlayer = GameMain.myPlayer;
        float oldRight = GameMain.rightWorld, oldBottom = GameMain.bottomWorld;
        MethodInfo ai = typeof(Projectile).GetMethod("AI", All);
        MethodInfo biome = typeof(SariaCombatExtensions).GetMethod("SariaBiomeEffectivness", All);
        MethodInfo playerFairy = typeof(MiscUtilities).GetMethod("Fairy", All, null, new[] { typeof(Player) }, null);
        MethodInfo projectileFairy = typeof(MiscUtilities).GetMethod("Fairy", All, null, new[] { typeof(Projectile) }, null);
        var fairyPlayer = new FairyPlayer();
        var fairyProjectile = new FairyProjectile();
        Func<Player, FairyPlayer> getPlayer = _ => fairyPlayer;
        Func<Projectile, FairyProjectile> getProjectile = _ => fairyProjectile;
        Action<Projectile, int, int> stop = (_, _, _) => throw new EndSariaContactTick();
        int beforeAI = -1;
        Action<Projectile> runAI = p => { beforeAI = p.damage; p.ModProjectile.AI(); };
        HookEndpointManager.Add(ai, runAI);
        HookEndpointManager.Add(biome, stop);
        HookEndpointManager.Add(playerFairy, getPlayer);
        HookEndpointManager.Add(projectileFairy, getProjectile);
        try
        {
            GameMain.rightWorld = GameMain.bottomWorld = 8192;
            projectile.minion = true;
            projectile.position = new Vector2(2300, 2100); projectile.width = 48; projectile.height = 78;
            projectile.noEnchantmentVisuals = true;
            foreach (int mode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
            foreach (int original in new[] { 0, 24 })
            {
                GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 1;
                projectile.originalDamage = original;
                for (int tick = 0; tick < 5; tick++)
                {
                    bool reachedContact = false;
                    try { projectile.Update(projectile.whoAmI); }
                    catch (EndSariaContactTick) { reachedContact = true; }
                    Check(reachedContact && beforeAI == original,
                        "real minion update replaces synced damage before actual Saria AI");
                    Check(projectile.damage == 62741,
                        $"Saria cached contact damage survives tick {tick}, mode={mode}, nativeOriginalDamage={original}");
                }
                Console.WriteLine($"Saria native updates: mode={mode}, beforeAI={beforeAI}, afterContactAI={projectile.damage}, originalDamage={projectile.originalDamage}.");
            }
        }
        finally
        {
            HookEndpointManager.Remove(projectileFairy, getProjectile);
            HookEndpointManager.Remove(playerFairy, getPlayer);
            HookEndpointManager.Remove(biome, stop);
            HookEndpointManager.Remove(ai, runAI);
            GameMain.netMode = oldMode; GameMain.myPlayer = oldPlayer;
            GameMain.rightWorld = oldRight; GameMain.bottomWorld = oldBottom;
        }
    }

    private static void FrozenCorpseHitCoverage(ThermalFixture fixture, NpcFrozenController controller, CorpseFixture corpses)
    {
        int oldMode = GameMain.netMode, oldPlayer = GameMain.myPlayer;
        Projectile[] oldProjectiles = GameMain.projectile;
        SceneMetrics oldScene = GameMain.SceneMetrics;
        var context = new NpcFrozenHitContext();
        var sent = new List<int>();
        var syncedSlots = new List<int>();
        int combatTexts = 0;
        MethodInfo combatText = typeof(CombatText).GetMethod("NewText", All, null,
            new[] { typeof(Rectangle), typeof(Color), typeof(string), typeof(bool), typeof(bool) }, null);
        Func<Rectangle, Color, string, bool, bool, int> recordCombatText = (_, _, _, _, _) => { combatTexts++; return GameMain.maxCombatText; };
        MethodInfo send = typeof(NetMessage).GetMethod("SendData", All);
        FieldInfo deathGoreFlag = typeof(FairyGlobalNPC).GetField("FrozenDeathHit", All);
        byte[] bossGoreSnapshot = null;
        FrozenSend recordSend = (type, _, _, _, slot, _, _, _, _, _, _) =>
        {
            sent.Add(type);
            if (type == MessageID.SyncNPC) syncedSlots.Add(slot);
            if (type == MessageID.SyncNPC && (uint)slot < GameMain.maxNPCs && GameMain.npc[slot].boss
                && (bool)deathGoreFlag.GetValue(GameMain.npc[slot].GetGlobalNPC<FairyGlobalNPC>()))
                bossGoreSnapshot = EncodeThermalSnapshot(GameMain.npc[slot]);
        };
        MethodInfo nativeGlobal = typeof(NPCLoader).GetMethod("StrikeNPC", All);
        GlobalStrike global = (NPC npc, ref double damage, int defense, ref float knockback, int direction, ref bool crit)
            => npc.GetGlobalNPC<FairyGlobalNPC>().StrikeNPC(npc, ref damage, defense, ref knockback, direction, ref crit);
        MethodInfo effects = typeof(NPC).GetMethod("VanillaHitEffect_Inner", All);
        int suppressedGores = 0;
        FrozenNativeHitEffect noCosmetics = (npc, _, _) =>
        {
            if (npc.life > 0) return;
            Check(Gore.NewGore(npc.GetSource_Death(), npc.position, Vector2.Zero, 1) == GameMain.maxGore,
                "native lethal freezing strike blocks original body gore allocation");
            suppressedGores++;
        };
        MethodInfo request = typeof(FrozenNPCNetworking).GetMethod("SendFrozenHitRequest", All);
        MethodInfo bubbleRelay = typeof(FrozenNPCNetworking).GetMethod("SendHealBubbleHitRelay", All);
        MethodInfo heldBySaria = typeof(FairyGlobalNPC).Assembly.GetType("SariaMod.Items.Strange.SariaAttackAttachmentGlobalProjectile", true)
            .GetMethod("IsFollowingHand", All);
        Func<Projectile, bool> noHandAttachment = _ => false;
        Action<int, int, int, float, int, bool> recordBubbleRelay = (_, _, _, _, _, _) => { };
        byte[] clientRequest = null;
        int requestCount = 0;
        uint sequence = 0;
        byte[] Packet(NPC npc, Projectile projectile, int damage, uint? lifetime = null, uint? serial = null)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            writer.Write((byte)4); writer.Write(npc.whoAmI); writer.Write(npc.type); writer.Write(lifetime ?? Lifetime(npc));
            writer.Write(projectile.identity); writer.Write(serial ?? ++sequence); writer.Write(damage);
            writer.Write(0f); writer.Write((sbyte)1); writer.Write(false); return stream.ToArray();
        }
        FrozenRequest recordRequest = (npc, projectile, damage, knockback, direction, crit) =>
        {
            Check(projectile.active, "client sends freezing request while source projectile still exists");
            clientRequest = Packet(npc, projectile, damage); requestCount++;
        };
        void Receive(byte[] bytes, int sender = 0)
        { using var reader = new BinaryReader(new MemoryStream(bytes)); FrozenNPCNetworking.HandlePacket(reader, sender); }
        NPC Spawn(bool boss = false, int life = 1000)
        {
            controller.OnWorldLoad(); foreach (NPC item in GameMain.npc) item.active = false;
            NPC attached = fixture.Spawn(10);
            var npc = new NPC { whoAmI = 10, type = NPCID.BlueSlime, netID = NPCID.BlueSlime, active = true,
                boss = boss, life = life, lifeMax = life, width = 32, height = 32, scale = 1,
                defense = 100, damage = 10, realLife = -1, position = new Vector2(2300, 2100),
                frame = new Rectangle(0, 0, 40, 1), target = 0, timeLeft = 750 };
            typeof(NPC).GetField("globalNPCs", All).SetValue(npc, typeof(NPC).GetField("globalNPCs", All).GetValue(attached));
            GameMain.npc[10] = npc;
            return npc;
        }
        try
        {
            GameMain.SceneMetrics ??= new SceneMetrics();
            Check(GameMain.SceneMetrics.NPCBannerBuff != null, "native SceneMetrics constructor supplies banner lookup for projectile damage");
            HookEndpointManager.Add(send, recordSend);
            HookEndpointManager.Add(nativeGlobal, global);
            HookEndpointManager.Add(effects, noCosmetics);
            HookEndpointManager.Add(request, recordRequest);
            HookEndpointManager.Add(bubbleRelay, recordBubbleRelay);
            HookEndpointManager.Add(combatText, recordCombatText);
            HookEndpointManager.Add(heldBySaria, noHandAttachment);
            context.Load(); context.OnWorldLoad();
            GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.Server;
            GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
            Projectile projectile = new Projectile { whoAmI = 0, owner = 0, identity = 101, active = true,
                type = ProjectileID.JavelinFriendly, damage = 100, width = 32, height = 32,
                friendly = true, penetrate = -1, timeLeft = 100, scale = 1 };
            GameMain.projectile[0] = projectile;

            foreach (bool chilled in new[] { false, true })
            foreach (bool ichor in new[] { false, true })
            {
                NPC target = Spawn(); target.ichor = ichor;
                if (chilled) FrozenNPCVisualManager.MarkNPCAsChilledLocal(10);
                int defense = ichor ? 85 : 100;
                int raw = (int)(100 + (chilled ? defense * .1 : 0));
                double expected = GameMain.CalculateDamageNPCsTake(raw, defense);
                double actual = target.StrikeNPC(100, 0, 1, false, true, true);
                Check(actual == expected && target.defense == 100 && target.ichor == ichor,
                    $"native chilled defense stacks independently with Ichor: chilled={chilled}, ichor={ichor}, damage={actual}");
            }

            var regressionFailures = new List<string>();
            void Regression(bool success, string label)
            {
                Console.WriteLine((success ? "PASS: " : "BASELINE FAILURE: ") + label);
                if (!success) regressionFailures.Add(label);
            }
            Projectile sariaOwner = new Projectile { owner = 0, active = true, identity = 900, whoAmI = 2 };
            var saria = new global::SariaMod.Items.Strange.Saria();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, sariaOwner);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(sariaOwner, saria);
            saria.Transform = 1;
            typeof(global::SariaMod.Items.Strange.Saria).GetField("CurrentDamageScale", All).SetValue(saria, 125482);
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) saria.SendExtraAI(writer);
                // SyncProjectile assigns its signed 16-bit damage before ExtraAI.
                sariaOwner.damage = unchecked((short)62741);
                stream.Position = 0;
                using var reader = new BinaryReader(stream);
                saria.ReceiveExtraAI(reader);
            }
            Regression(sariaOwner.damage == 62741, "Saria projectile snapshot restores full contact damage after native 16-bit overflow");
            TickSariaContact(sariaOwner);
            Regression(sariaOwner.damage == 62741, "server retains synced Saria contact damage after the native minion update");
            GameMain.projectile[2] = sariaOwner;
            NPC contactSurvivor = Spawn();
            Receive(Packet(contactSurvivor, sariaOwner, 100));
            Check(contactSurvivor.active && contactSurvivor.life < 1000 && !contactSurvivor.HasBuff(fixture.Frozen)
                && FrozenNPCVisualManager.HasChilledGoreEffect(contactSurvivor.whoAmI),
                "authoritative water-form contact damages and chills a surviving enemy without freezing it");
            NPC contactDeath = Spawn(life: 40);
            int contactLoot = corpses.LootCalls;
            Receive(Packet(contactDeath, sariaOwner, 200)); controller.PostUpdateEverything();
            Check(!contactDeath.active && corpses.LootCalls == contactLoot + 1
                && GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC) == 1,
                "lethal water-form contact leaves a frozen corpse even when the enemy was not already frozen");

            Projectile snowCore = ColdPolicyProjectile(typeof(global::SariaMod.Items.Sapphire.WaterSummon));
            snowCore.whoAmI = 4; snowCore.identity = 905; GameMain.projectile[4] = snowCore;
            typeof(global::SariaMod.Items.Sapphire.WaterSummon).GetProperty("IsInSnowBiome", All)
                .SetValue(snowCore.ModProjectile, true);
            Projectile snowPulse = ColdPolicyProjectile(typeof(global::SariaMod.Items.Sapphire.WaterBarrier));
            snowPulse.whoAmI = 5; snowPulse.identity = 906; snowPulse.damage = 100;
            snowPulse.ai[1] = snowCore.identity + 1; GameMain.projectile[5] = snowPulse;
            NPC snowVictim = Spawn();
            Receive(Packet(snowVictim, snowPulse, 100));
            Check(snowVictim.active && snowVictim.life < 1000 && snowVictim.HasBuff(fixture.Frozen),
                "authoritative snow-summon pulse damages and hard-freezes its surviving target");
            NPC snowBoss = Spawn(boss: true);
            Receive(Packet(snowBoss, snowPulse, 100));
            Check(snowBoss.active && snowBoss.life < 1000 && !snowBoss.HasBuff(fixture.Frozen),
                "snow-summon pulse respects the existing living-boss freeze exclusion");
            GameMain.projectile[4] = GameMain.projectile[5] = null;

            NPC sharedRoot = Spawn(); sharedRoot.type = sharedRoot.netID = NPCID.DuneSplicerHead; sharedRoot.aiStyle = 6;
            NPC followerGlobals = fixture.Spawn(11);
            NPC sharedFollower = new NPC { whoAmI = 11, active = true, type = NPCID.DuneSplicerBody,
                netID = NPCID.DuneSplicerBody, aiStyle = 6, realLife = 10, life = 1000, lifeMax = 1000,
                position = sharedRoot.position, width = 32, height = 32, scale = 1, frame = new Rectangle(0, 0, 32, 1) };
            typeof(NPC).GetField("globalNPCs", All).SetValue(sharedFollower, typeof(NPC).GetField("globalNPCs", All).GetValue(followerGlobals));
            GameMain.npc[11] = sharedFollower;
            sharedRoot.ai[0] = 11; sharedFollower.ai[1] = sharedFollower.ai[3] = 10;
            sharedFollower.AddBuff(fixture.Frozen, 900, true);
            byte[] followerSnapshot = EncodeThermalSnapshot(sharedFollower);
            sharedFollower.realLife = -1; // SetDefaults on a respawned client slot.
            ApplyThermalSnapshot(sharedFollower, followerSnapshot);
            Regression(sharedFollower.realLife == 10, "frozen NPC snapshot restores shared health without running worm AI");
            sharedFollower.realLife = 10; syncedSlots.Clear();
            Receive(Packet(sharedFollower, projectile, 100));
            Regression(sharedRoot.life < 1000 && syncedSlots.Count(slot => slot == 10) == 2,
                "ordinary worm body hit synchronizes head health before and after authoritative damage");
            // Head slot zero is valid and cannot rely on vanilla's ai[3] > 0 test.
            GameMain.npc[10] = new NPC { whoAmI = 10 };
            sharedRoot.whoAmI = 0; GameMain.npc[0] = sharedRoot;
            sharedFollower.realLife = 0; sharedFollower.ai[1] = sharedFollower.ai[3] = 0;
            sharedRoot.AddBuff(fixture.Frozen, 900, true);
            followerSnapshot = EncodeThermalSnapshot(sharedFollower);
            sharedFollower.realLife = -1;
            GameMain.netMode = NetmodeID.MultiplayerClient;
            ApplyThermalSnapshot(sharedFollower, followerSnapshot);
            int rootLifeBefore = sharedRoot.life;
            sharedFollower.StrikeNPC(100, 0, 1, false, true, true);
            Check(sharedFollower.realLife == 0 && sharedRoot.life < rootLifeBefore
                && sharedFollower.life == sharedRoot.life && sharedFollower.active,
                "observer native strike routes frozen body damage to head slot zero without running AI");
            GameMain.netMode = NetmodeID.Server;
            GameMain.projectile[2] = sariaOwner;
            byte[] sariaLethal = Packet(sharedRoot, sariaOwner, 62741);
            int sariaLootBefore = corpses.LootCalls;
            Receive(sariaLethal); controller.PostUpdateEverything();
            Check(!sharedRoot.active && !sharedFollower.active && corpses.LootCalls == sariaLootBefore + 1
                && GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC) == 2,
                "synced high-level water Saria kills once and leaves the full frozen worm, including dummy head");
            Receive(sariaLethal); controller.PostUpdateEverything();
            Check(corpses.LootCalls == sariaLootBefore + 1
                && GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC) == 2,
                "replaying lethal Saria request cannot respawn the head or duplicate frozen bodies");

            NPC victim = Spawn(); int lifeBefore = victim.life;
            byte[] accepted = Packet(victim, projectile, 100);
            Receive(accepted); int lifeAfter = victim.life;
            Check(victim.HasBuff(fixture.Frozen) && lifeBefore - lifeAfter == GameMain.CalculateDamageNPCsTake(110, 100),
                "server combined request freezes and performs one real native chilled-adjusted strike");
            Receive(accepted);
            Check(victim.life == lifeAfter, "duplicate accepted hit sequence cannot damage twice");
            byte[] stale = Packet(victim, projectile, 100);
            victim = Spawn(); int replacementLife = victim.life;
            Receive(stale);
            Check(victim.life == replacementLife && !victim.HasBuff(fixture.Frozen), "old lifetime packet cannot hit a reused NPC slot");
            uint transformed = Lifetime(victim);
            victim.GetGlobalNPC<FairyGlobalNPC>().SetDefaults(victim);
            Check(Lifetime(victim) != transformed, "same-object SetDefaults/Transform invalidates old freezing hit identity");
            sent.Clear();
            projectile.active = false; Receive(Packet(victim, projectile, 100)); projectile.active = true;
            Check(victim.life == replacementLife, "missing projectile source rejects hit");
            Check(sent.Contains(MessageID.SyncNPC), "rejected freeze prediction receives server buff/pose correction");
            Receive(Packet(victim, projectile, 100), 1);
            Check(victim.life == replacementLife, "another player cannot claim an owned projectile");
            for (int length = 1; length < accepted.Length; length++) Receive(accepted.Take(length).ToArray());
            Check(victim.life == replacementLife, "truncated freezing packets never strike or throw");

            NPC boss = Spawn(boss: true, life: 1000);
            Receive(Packet(boss, projectile, 100));
            Check(boss.active && boss.life < 1000 && !boss.HasBuff(fixture.Frozen) && !NpcFrozenController.HasFrozenEffect(boss),
                "nonlethal server freezing hit damages boss without applying hard freeze");
            int loot = corpses.LootCalls;
            byte[] lethal = Packet(boss, projectile, 2000);
            Receive(lethal); controller.PostUpdateEverything();
            NPC[] remains = GameMain.npc.Where(n => n?.active == true && n.ModNPC is FrozenCorpseNPC).ToArray();
            Check(!boss.active && remains.Length == 1 && corpses.LootCalls == loot + 1,
                "lethal server freezing hit leaves boss dummy after one native death and loot boundary");
            Receive(lethal); controller.PostUpdateEverything();
            Check(corpses.LootCalls == loot + 1 && GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC) == 1,
                "replayed lethal hit creates neither duplicate corpse nor duplicate loot");
            Check(bossGoreSnapshot != null && !(bool)deathGoreFlag.GetValue(boss.GetGlobalNPC<FairyGlobalNPC>()),
                "authority publishes gore context before the hit and clears it immediately afterward");
            NPC observerBoss = Spawn(boss: true);
            GameMain.netMode = NetmodeID.MultiplayerClient;
            ApplyThermalSnapshot(observerBoss, bossGoreSnapshot);
            observerBoss.life = 0;
            Check(Gore.NewGore(observerBoss.GetSource_Death(), observerBoss.position, Vector2.Zero, 1) == GameMain.maxGore,
                "observer blocks boss death gore from synchronized context without a frozen buff or projectile");
            GameMain.netMode = NetmodeID.Server;

            // Native Eater pieces have independent health, realLife=-1 and no
            // boss flag until the final piece dies (DropEoWLoot). They are still bosses.
            NPC eater = Spawn(); eater.type = eater.netID = NPCID.EaterofWorldsHead; eater.aiStyle = 6;
            NPC eaterAttached = fixture.Spawn(11);
            NPC eaterBody = new NPC { whoAmI = 11, active = true, life = 100, lifeMax = 100, realLife = -1,
                type = NPCID.EaterofWorldsBody, netID = NPCID.EaterofWorldsBody, aiStyle = 6,
                width = 38, height = 38, scale = 1, position = eater.position - new Vector2(38, 0),
                frame = new Rectangle(0, 0, 38, 1) };
            typeof(NPC).GetField("globalNPCs", All).SetValue(eaterBody, typeof(NPC).GetField("globalNPCs", All).GetValue(eaterAttached));
            GameMain.npc[11] = eaterBody;
            eater.ai[0] = 11; eaterBody.ai[1] = 10;
            eater.AddBuff(fixture.Frozen, 900, true); eaterBody.AddBuff(fixture.Frozen, 900, true);
            bool eaterImmune = !eater.HasBuff(fixture.Frozen) && !eaterBody.HasBuff(fixture.Frozen);
            Console.WriteLine($"Independent boss before death: immune={eaterImmune}, headBoss={eater.boss}, bodyBoss={eaterBody.boss}, bodyInteractionsReady={eaterBody.playerInteraction != null}.");
            Receive(Packet(eater, projectile, 2000)); controller.PostUpdateEverything();
            Console.WriteLine($"Independent boss diagnostic: immune={eaterImmune}, survivingPart={eaterBody.active}, corpses={GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC)}.");
            Check(eaterImmune && eaterBody.active && GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC) == 1,
                "independent-health boss pieces remain immune; killing one cannot convert living boss segments");

            bool sharedPartsCorrect = true;
            Projectile iceBall = ColdPolicyProjectile(typeof(global::SariaMod.Items.Sapphire.IceImbuedWaterBall));
            iceBall.identity = 203; iceBall.whoAmI = 3; iceBall.damage = 200;
            GameMain.projectile[3] = iceBall;
            foreach (Projectile sharedSource in new[] { projectile, iceBall })
            foreach (bool bossRoot in new[] { false, true })
            {
                NPC sharedHead = Spawn(boss: bossRoot); sharedHead.aiStyle = 6;
                sharedHead.type = sharedHead.netID = bossRoot ? NPCID.TheDestroyer : NPCID.WyvernHead;
                NPC attached = fixture.Spawn(11);
                var sharedBody = new NPC { whoAmI = 11, active = true, life = 1000, lifeMax = 1000, realLife = 10,
                    type = bossRoot ? NPCID.TheDestroyerBody : NPCID.WyvernBody, aiStyle = 6,
                    width = 32, height = 32, scale = 1, position = sharedHead.position - new Vector2(32, 0),
                    frame = new Rectangle(0, 0, 32, 1) };
                typeof(NPC).GetField("globalNPCs", All).SetValue(sharedBody, typeof(NPC).GetField("globalNPCs", All).GetValue(attached));
                GameMain.npc[11] = sharedBody; sharedHead.ai[0] = 11; sharedBody.ai[1] = 10;
                Receive(Packet(sharedBody, sharedSource, 100));
                Check(sharedHead.active && !sharedHead.HasBuff(fixture.Frozen)
                    && !(bool)deathGoreFlag.GetValue(sharedHead.GetGlobalNPC<FairyGlobalNPC>()),
                    "nonlethal freezing body hit cannot freeze the leader or retain lethal-hit eligibility");
                if (sharedSource == iceBall)
                    Check(!sharedBody.HasBuff(fixture.Frozen), "ice Water Ball leaves a surviving body segment unfrozen");
                Receive(Packet(sharedBody, sharedSource, 2000)); controller.PostUpdateEverything();
                int count = GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC);
                Console.WriteLine($"Shared-life lethal follower diagnostic: iceBall={sharedSource == iceBall}, boss={bossRoot}, headBuff={sharedHead.HasBuff(fixture.Frozen)}, bodyBuff={sharedBody.HasBuff(fixture.Frozen)}, corpses={count}.");
                sharedPartsCorrect &= count == 2;
            }
            NPC bubbleBoss = Spawn(life: 1); bubbleBoss.lifeMax = 1000;
            bubbleBoss.type = bubbleBoss.netID = NPCID.EaterofWorldsHead; bubbleBoss.aiStyle = 6;
            Projectile bubbleSource = ColdPolicyProjectile(typeof(global::SariaMod.Items.Sapphire.HealBubble));
            bubbleSource.identity = 202; bubbleSource.whoAmI = 1; bubbleSource.active = true;
            bubbleSource.ai = new float[] { 10, bubbleBoss.whoAmI + 1 }; GameMain.projectile[1] = bubbleSource;
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                { writer.Write((byte)2); writer.Write(bubbleBoss.whoAmI); writer.Write(bubbleSource.identity); writer.Write(0f); writer.Write((sbyte)1); }
                Receive(stream.ToArray());
            }
            controller.PostUpdateEverything();
            int bubbleCorpses = GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC);
            Console.WriteLine($"Lethal utility bubble boss diagnostic: life={bubbleBoss.life}, active={bubbleBoss.active}, frozen={bubbleBoss.HasBuff(fixture.Frozen)}, corpses={bubbleCorpses}.");
            Check(sharedPartsCorrect && !bubbleBoss.active && bubbleCorpses == 1,
                "lethal freezing follower hit leaves the entire ordinary/boss shared-health body; utility bubble retains lethal-freeze eligibility");

            // Exercise the actual Projectile.Damage -> NPC.StrikeNPC path.
            GameMain.netMode = NetmodeID.SinglePlayer;
            NPC spBoss = Spawn(boss: true, life: 40); spBoss.defense = 0;
            projectile.position = spBoss.position; projectile.damage = 200; projectile.active = true;
            Console.WriteLine($"Native projectile fixture: damageClass={projectile.DamageType}, aiReady={projectile.ai != null}, globals={typeof(Projectile).GetField("globalProjectiles", All)?.GetValue(projectile)}, npcLife={spBoss.life}, sceneMetricsReady={GameMain.SceneMetrics != null}, bannerArrayReady={GameMain.SceneMetrics?.NPCBannerBuff != null}.");
            try { projectile.Damage(); }
            catch
            {
                Console.WriteLine("Native projectile failed with npcLife=" + spBoss.life);
                context.Unload();
                try { projectile.Damage(); }
                catch (Exception error)
                {
                    foreach (var frame in new System.Diagnostics.StackTrace(error).GetFrames())
                    {
                        Console.WriteLine($"Native projectile original diagnostic: {frame.GetMethod()}, IL={frame.GetILOffset():x}");
                        byte[] instructions = frame.GetMethod().GetMethodBody()?.GetILAsByteArray(); int at = frame.GetILOffset();
                        if (instructions != null && at >= 0)
                            for (int index = Math.Max(0, at - 20); index <= at + 12 && index + 4 < instructions.Length; index++)
                                if (instructions[index] == 0x7b || instructions[index] == 0x7e || instructions[index] == 0x28 || instructions[index] == 0x6f)
                                { try { Console.WriteLine($"IL {index:x}: {frame.GetMethod().Module.ResolveMember(BitConverter.ToInt32(instructions, index + 1))}"); } catch { } }
                    }
                }
                throw;
            }
            controller.PostUpdateEverything();
            Check(!spBoss.active && GameMain.npc.Any(n => n.active && n.ModNPC is FrozenCorpseNPC),
                "real singleplayer projectile Damage scopes a lethal freezing boss hit");

            foreach (Type pulseType in new[] { typeof(global::SariaMod.Items.Sapphire.WaterBarrier), typeof(global::SariaMod.Items.Sapphire.WaterBarrier3) })
            {
                NPC iceRemains = GameMain.npc.First(n => n.active && n.ModNPC is FrozenCorpseNPC);
                var pulseMod = (ModProjectile)Activator.CreateInstance(pulseType);
                var pulse = new Projectile { active = true, type = ProjectileID.WoodenArrowFriendly, owner = 0,
                    whoAmI = 3, identity = 999, damage = 100, friendly = true, penetrate = -1, timeLeft = 24,
                    position = iceRemains.position, width = 500, height = 500, scale = 1 };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(pulseMod, pulse);
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(pulse, pulseMod);
                pulse.Center = iceRemains.Center;
                GameMain.projectile[3] = pulse;
                int remainsLife = iceRemains.life, beforeShatters = thermalShatters;
                pulse.Damage();
                Check(iceRemains.active && iceRemains.life == remainsLife && thermalShatters == beforeShatters,
                    pulseType.Name + " real projectile Damage leaves ice remains intact");
                Check(new FairyProjectile().CanHitNPC(pulse, iceRemains) == false,
                    pulseType.Name + " global target guard excludes frozen remains");
                typeof(NpcFrozenHitContext).GetMethod("ApplyNetworkHit", All)
                    .Invoke(null, new object[] { pulse, iceRemains, 100, 0f, 1, false });
                Check(iceRemains.active && iceRemains.life == remainsLife && thermalShatters == beforeShatters,
                    pulseType.Name + " network strike context also preserves ice remains");
                pulse.active = false;
            }

            NPC client = Spawn(boss: true); client.defense = 0;
            uint clientLifetime = Lifetime(client);
            GameMain.netMode = NetmodeID.MultiplayerClient;
            projectile.position = client.position; projectile.active = true; projectile.damage = 100; projectile.numHits = 0;
            Array.Clear(client.immune, 0, client.immune.Length); sent.Clear();
            projectile.Damage();
            Check(requestCount == 1 && clientRequest != null && !sent.Contains(MessageID.DamageNPC),
                "real owner projectile Damage sends combined request and suppresses duplicate vanilla damage packet");
            GameMain.netMode = NetmodeID.Server;
            NPC authoritative = Spawn(boss: true); authoritative.defense = 0;
            typeof(FairyGlobalNPC).GetProperty("FrozenLifetime", All).SetValue(authoritative.GetGlobalNPC<FairyGlobalNPC>(), clientLifetime);
            Receive(clientRequest);
            Check(authoritative.life == client.life && !authoritative.HasBuff(fixture.Frozen),
                "server accepts actual owner raw payload and agrees with predicted damage");

            // Exercise the actual Damage wrapper with the ice variant's distinct
            // lethal-only policy, including the owner's real request packet.
            var iceMod = new global::SariaMod.Items.Sapphire.IceImbuedWaterBall();
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(iceMod, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, iceMod);
            typeof(global::SariaMod.Items.Sapphire.IceImbuedWaterBall).GetField("releaseCommitted", All).SetValue(iceMod, true);
            foreach (bool multiplayer in new[] { false, true })
            foreach (bool isBoss in new[] { false, true })
            {
                GameMain.netMode = multiplayer ? NetmodeID.Server : NetmodeID.SinglePlayer;
                NPC iceVictim = Spawn(boss: isBoss, life: 40); iceVictim.defense = 0;
                uint iceLifetime = Lifetime(iceVictim);
                if (multiplayer) GameMain.netMode = NetmodeID.MultiplayerClient;
                projectile.position = iceVictim.position; projectile.damage = 200; projectile.active = true;
                clientRequest = null; requestCount = 0; sent.Clear();
                int lootBefore = corpses.LootCalls;
                Check(iceMod.CanDamage() == true && iceMod.CanHitNPC(iceVictim) == true,
                    "native ice Water Ball fixture is released and its victim can be hit");
                projectile.Damage();
                if (multiplayer)
                {
                    Console.WriteLine($"Ice Water Ball owner diagnostic: lifetime={iceLifetime}, requests={requestCount}, nativeDamageSent={sent.Contains(MessageID.DamageNPC)}.");
                    Check(requestCount == 1 && clientRequest != null && !sent.Contains(MessageID.DamageNPC),
                        "ice Water Ball owner sends exactly one authoritative lethal request");
                    GameMain.netMode = NetmodeID.Server;
                    iceVictim = Spawn(boss: isBoss, life: 40); iceVictim.defense = 0;
                    typeof(FairyGlobalNPC).GetProperty("FrozenLifetime", All).SetValue(iceVictim.GetGlobalNPC<FairyGlobalNPC>(), iceLifetime);
                    // The fixture records entry to NPCLoot even on the client,
                    // before its native authority guard. Count the server here.
                    lootBefore = corpses.LootCalls;
                    Receive(clientRequest);
                }
                controller.PostUpdateEverything();
                Console.WriteLine($"Ice Water Ball lethal diagnostic: multiplayer={multiplayer}, boss={isBoss}, life={iceVictim.life}, active={iceVictim.active}, corpses={GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC)}, lootDelta={corpses.LootCalls - lootBefore}.");
                Check(!iceVictim.active && GameMain.npc.Count(n => n.active && n.ModNPC is FrozenCorpseNPC) == 1
                    && corpses.LootCalls == lootBefore + 1,
                    $"ice Water Ball leaves one frozen corpse and one loot event: multiplayer={multiplayer}, boss={isBoss}");
            }
            Check(combatTexts > 0, "real native strikes reach cosmetic combat text boundary");
            Check(suppressedGores > 0, "native death gore suppression exercised through the actual gore hook");
            Console.WriteLine("Native combat text submissions=" + combatTexts);
            Check(regressionFailures.Count == 0, "living multiplayer regressions: " + string.Join("; ", regressionFailures));
            Console.WriteLine("PASS: native defense/Ichor, real SP and owner projectile hits, exactly-once server replay, boss immunity/lethal corpse, stale/missing/malformed requests.");
        }
        finally
        {
            context.Unload();
            HookEndpointManager.Remove(heldBySaria, noHandAttachment);
            HookEndpointManager.Remove(combatText, recordCombatText);
            HookEndpointManager.Remove(bubbleRelay, recordBubbleRelay);
            HookEndpointManager.Remove(request, recordRequest); HookEndpointManager.Remove(effects, noCosmetics);
            HookEndpointManager.Remove(nativeGlobal, global); HookEndpointManager.Remove(send, recordSend);
            GameMain.netMode = oldMode; GameMain.myPlayer = oldPlayer; GameMain.projectile = oldProjectiles;
            GameMain.SceneMetrics = oldScene;
        }
    }
}
