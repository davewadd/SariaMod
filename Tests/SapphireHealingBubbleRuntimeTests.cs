using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Sapphire;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static void SapphireHealingBubbleCoverage()
    {
        using var fixture = new ThermalFixture();
        Type helper = typeof(HealBubble).Assembly.GetType("SariaMod.Items.Sapphire.HealBubbleSpawnHelper", true);
        var isFull = (Func<Player, bool>)helper.GetMethod("IsReserveFull", All).CreateDelegate(typeof(Func<Player, bool>));
        var addHealth = (Func<Player, int, bool>)helper.GetMethod("AddStoredHealth", All).CreateDelegate(typeof(Func<Player, int, bool>));
        MethodInfo update = typeof(HealBubble).GetMethod("UpdateOwnedTarget", All);
        MethodInfo spawn = helper.GetMethod("SpawnOrOverflow", All);
        MethodInfo showPop = helper.GetMethod("ShowCursorPop", All);
        MethodInfo kill = typeof(Projectile).GetMethod("Kill", Type.EmptyTypes);
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        Type content = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true);
        PropertyInfo playerContent = content.MakeGenericType(typeof(FairyPlayer)).GetProperty("Instance", All);
        PropertyInfo bubbleContent = content.MakeGenericType(typeof(HealBubble)).GetProperty("Instance", All);
        object oldPlayerContent = playerContent.GetValue(null), oldBubbleContent = bubbleContent.GetValue(null);
        object oldClock = clock.GetValue(null);
        Player[] oldPlayers = GameMain.player;
        Projectile[] oldProjectiles = GameMain.projectile;
        int oldOwner = GameMain.myPlayer;
        int pops = 0, kills = 0;
        Action<Vector2> countPop = _ => pops++;
        Action<Projectile> countKill = projectile => { kills++; projectile.active = false; projectile.ModProjectile?.Kill(projectile.timeLeft); };
        HookEndpointManager.Add(showPop, countPop);
        HookEndpointManager.Add(kill, countKill);
        try
        {
            var reserve = Fake<FairyPlayer>();
            var owner = Fake<Player>();
            owner.active = true;
            owner.whoAmI = 0;
            owner.statLife = 1;
            playerContent.SetValue(null, reserve);
            typeof(Player).GetField("modPlayers", All).SetValue(owner, new ModPlayer[] { reserve });
            GameMain.player = new Player[GameMain.maxPlayers + 1];
            GameMain.player[0] = owner;
            GameMain.myPlayer = 0;
            Check(ReferenceEquals(owner.GetModPlayer<FairyPlayer>(), reserve), "bubble fixture uses the installed player mod lookup");

            Projectile projectile = ColdPolicyProjectile(typeof(HealBubble));
            projectile.ai = new float[2];
            projectile.ai[0] = 10f;
            var bubble = (HealBubble)projectile.ModProjectile;
            bubble.SetDefaults();
            projectile.Center = Vector2.Zero;
            bubbleContent.SetValue(null, bubble);
            NPC near = fixture.Spawn(10), farther = fixture.Spawn(11), excluded = fixture.Spawn(12);
            near.chaseable = farther.chaseable = excluded.chaseable = true;
            near.Center = new Vector2(100f, 0f);
            farther.Center = new Vector2(200f, 0f);
            excluded.Center = new Vector2(10f, 0f);
            excluded.boss = true;
            clock.SetValue(null, (uint)100);

            reserve.StoredHealth = reserve.MaxStoredHealth - 1;
            update.Invoke(bubble, new object[] { owner });
            Check(!isFull(owner) && projectile.ai[1] == 0f && bubble.CanDamage() == false
                && bubble.CanHitNPC(near) == false && !bubble.MinionContactDamage(),
                "reserve below its current cap keeps healing bubbles harmless");
            Check(addHealth(owner, 10) && reserve.StoredHealth == reserve.MaxStoredHealth && isFull(owner),
                "healing credit clamps to the same current capacity used by targeting");
            Check(!addHealth(owner, 10) && reserve.StoredHealth == reserve.MaxStoredHealth,
                "full reserve rejects additional overflow credit");

            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == 0 && bubble.CanDamage() == false,
                "full reserve without Water upgrade 3 keeps bubbles following the cursor");
            reserve.SariaUpgrade9 = true;
            update.Invoke(bubble, new object[] { owner });
            Check(owner.statLife == 1 && projectile.ai[1] == near.whoAmI + 1 && projectile.netUpdate,
                "full reserve targets the nearest eligible enemy even when owner HP is low");
            Check(bubble.CanDamage() != false && bubble.MinionContactDamage()
                && bubble.CanHitNPC(near) != false && bubble.CanHitNPC(farther) == false
                && projectile.ai[0] == 10f,
                "offensive bubble permits only its selected target and retains its healing payload");

            farther.Center = new Vector2(40f, 0f);
            projectile.netUpdate = false;
            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == near.whoAmI + 1 && !projectile.netUpdate,
                "duplicate AI calls in one real tick do not rescan or resynchronize");
            clock.SetValue(null, (uint)115);
            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == farther.whoAmI + 1, "next scheduled search selects the now-nearest eligible enemy");
            farther.AddBuff(fixture.Frozen, 600, quiet: true);
            Check(bubble.CanHitNPC(farther) == false && bubble.CanDamage() == false,
                "an enemy frozen after selection cannot receive an offensive bubble hit");
            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == -1f, "invalid target is dropped without bypassing the search interval");
            clock.SetValue(null, (uint)130);
            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == near.whoAmI + 1, "search excludes already frozen enemies and bosses");

            foreach (string reason in new[] { "friendly", "dontTakeDamage", "immortal", "inactive" })
            {
                near.friendly = reason == "friendly";
                near.dontTakeDamage = reason == "dontTakeDamage";
                near.immortal = reason == "immortal";
                near.active = reason != "inactive";
                Check(bubble.CanHitNPC(near) == false, "target becoming " + reason + " immediately prevents contact damage");
            }
            near.active = true;
            near.friendly = near.dontTakeDamage = near.immortal = false;

            reserve.StoredHealth--;
            GameMain.myPlayer = 1;
            projectile.netUpdate = false;
            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == near.whoAmI + 1 && !projectile.netUpdate,
                "observer does not change owner-synchronized target or mode");
            GameMain.myPlayer = 0;
            update.Invoke(bubble, new object[] { owner });
            Check(projectile.ai[1] == 0f && bubble.CanDamage() == false,
                "spending reserve returns an existing offensive bubble to harmless healing");

            GameMain.projectile = new Projectile[GameMain.maxProjectiles + 1];
            for (int i = 0; i < GameMain.projectile.Length; i++)
                GameMain.projectile[i] = Fake<Projectile>();
            for (int i = 0; i < 20; i++)
            {
                GameMain.projectile[i].active = true;
                GameMain.projectile[i].owner = 0;
                GameMain.projectile[i].type = projectile.type;
            }
            int before = pops;
            spawn.Invoke(null, new object[] { null, Vector2.Zero, Vector2.One, 100, 0f, 0 });
            Check(reserve.StoredHealth == reserve.MaxStoredHealth && pops == before + 1,
                "twenty-bubble limiter credits only remaining reserve and emits one overflow pop");
            spawn.Invoke(null, new object[] { null, Vector2.Zero, Vector2.One, 100, 0f, 0 });
            Check(reserve.StoredHealth == reserve.MaxStoredHealth && pops == before + 1,
                "full reserve and bubble limit suppress further overflow credit and pops");

            projectile.ai[1] = near.whoAmI + 1;
            reserve.StoredHealth--;
            int stored = reserve.StoredHealth;
            bubble.Kill(projectile.timeLeft);
            Check(reserve.StoredHealth == stored, "offensive bubble expiry gives no healing credit");
            projectile.ai[1] = 0f;
            bubble.Kill(projectile.timeLeft);
            Check(reserve.StoredHealth == reserve.MaxStoredHealth, "healing-mode pop still fills remaining reserve");
            reserve.StoredHealth--;
            owner.dead = true;
            bubble.Kill(projectile.timeLeft);
            Check(reserve.StoredHealth == reserve.MaxStoredHealth - 1, "dead owner receives no bubble credit");
            owner.dead = false;

            projectile.ai[1] = near.whoAmI + 1;
            BubbleDamageScopeCoverage(projectile, near, farther);
            int killsBefore = kills;
            bubble.OnHitNPC(near, 1, 0f, false);
            Check(kills == killsBefore + 1 && !projectile.friendly && bubble.CanDamage() == false
                && reserve.StoredHealth == reserve.MaxStoredHealth - 1,
                "offensive contact consumes the bubble after one hit without healing credit");
            BubbleProtocolCoverage(fixture);
            Console.WriteLine("PASS: reserve-based bubble modes, nearest eligible target, owner authority, search cadence, cap/overflow and scoped damage.");
        }
        finally
        {
            HookEndpointManager.Remove(kill, countKill);
            HookEndpointManager.Remove(showPop, countPop);
            clock.SetValue(null, oldClock);
            GameMain.myPlayer = oldOwner;
            GameMain.player = oldPlayers;
            GameMain.projectile = oldProjectiles;
            bubbleContent.SetValue(null, oldBubbleContent);
            playerContent.SetValue(null, oldPlayerContent);
        }
    }

    private static void BubbleDamageScopeCoverage(Projectile bubble, NPC target, NPC other)
    {
        Type context = typeof(HealBubbleDamageContext);
        MethodInfo wrap = context.GetMethod("WithProjectileDamage", All);
        var isHit = (Func<NPC, bool>)context.GetMethod("IsOffensiveHit", All).CreateDelegate(typeof(Func<NPC, bool>));
        void Run(Projectile projectile, Action<Projectile> action)
        {
            Delegate original = Delegate.CreateDelegate(wrap.GetParameters()[0].ParameterType, action.Target, action.Method);
            wrap.Invoke(null, new object[] { original, projectile });
        }
        Check(!isHit(target), "bubble damage context starts empty");
        Run(bubble, _ =>
        {
            Check(isHit(target) && !isHit(other), "damage context only identifies the selected bubble target");
            double damage = 75d;
            float knockback = 0f;
            bool crit = true;
            bool vanilla = target.GetGlobalNPC<FairyGlobalNPC>().StrikeNPC(target, ref damage, 300, ref knockback, 1, ref crit);
            Check(!vanilla && damage == 1d && !crit,
                "offensive strike supplies exactly one damage and bypasses native defense/crit/multiplier calculations");
            Run(ColdPolicyProjectile(null), nested => Check(!isHit(target), "nested unrelated damage does not inherit bubble context"));
            Check(isHit(target), "nested damage restores the outer bubble context");
            MethodInfo send = context.GetMethod("SendUnrelatedData", All);
            int forwarded = 0;
            Action<int, int, int, NetworkText, int, float, float, float, int, int, int> record =
                (message, remote, ignore, text, number, n2, n3, n4, n5, n6, n7) => forwarded++;
            Delegate nativeSend = Delegate.CreateDelegate(send.GetParameters()[0].ParameterType, record.Target, record.Method);
            void Send(int message, int npcIndex) => send.Invoke(null,
                new object[] { nativeSend, message, -1, -1, null, npcIndex, 1f, 0f, 1f, 0, 0, 0 });
            Send(MessageID.DamageNPC, target.whoAmI);
            Check(forwarded == 0, "matching bubble damage suppresses its duplicate native damage packet");
            Send(MessageID.DamageNPC, other.whoAmI);
            Send(MessageID.SyncNPC, target.whoAmI);
            Check(forwarded == 2, "other targets and ordinary native packets are forwarded unchanged");
        });
        Check(!isHit(target), "completed damage restores empty context");
        try
        {
            Run(bubble, _ => throw new InvalidOperationException("intentional scope probe"));
            throw new Exception("scope probe did not throw");
        }
        catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException)
        {
            Check(!isHit(target), "exception restores empty damage context");
        }
        double ordinaryDamage = 75d;
        float ordinaryKnockback = 0f;
        bool ordinaryCrit = true;
        Check(target.GetGlobalNPC<FairyGlobalNPC>().StrikeNPC(target, ref ordinaryDamage, 0, ref ordinaryKnockback, 1, ref ordinaryCrit)
            && ordinaryDamage == 75d && ordinaryCrit, "unrelated strike after bubble remains unchanged");
    }

    private static void BubbleProtocolCoverage(ThermalFixture fixture)
    {
        int oldMode = GameMain.netMode, oldOwner = GameMain.myPlayer;
        MethodInfo strike = typeof(NPC).GetMethod("StrikeNPC", All);
        MethodInfo relay = typeof(FrozenNPCNetworking).GetMethod("SendHealBubbleHitRelay", All);
        var order = new List<string>();
        int strikes = 0, relays = 0;
        bool relayedFrozen = false;
        Func<NPC, int, float, int, bool, bool, bool, double> recordStrike =
            (npc, incoming, knockback, direction, critical, noEffect, fromNet) =>
            {
                order.Add("strike");
                double damage = incoming;
                bool crit = critical;
                bool vanilla = npc.GetGlobalNPC<FairyGlobalNPC>().StrikeNPC(npc, ref damage, 300, ref knockback, direction, ref crit);
                Check(fromNet && !vanilla && damage == 1d && !crit,
                    "network replay enters scoped exact-one native strike path");
                npc.life -= (int)damage;
                strikes++;
                return damage;
            };
        Action<int, int, int, float, int, bool> recordRelay = (npcIndex, owner, identity, knockback, direction, frozen) =>
        {
            order.Add("relay");
            relays++;
            relayedFrozen = frozen;
            Check(owner == 0 && GameMain.npc[npcIndex].life == 100,
                "server relay precedes native life changes and excludes the predictive owner");
        };
        HookEndpointManager.Add(strike, recordStrike);
        HookEndpointManager.Add(relay, recordRelay);
        try
        {
            NPC Target(int slot)
            {
                NPC npc = fixture.Spawn(slot);
                npc.chaseable = true;
                // Installed PlayerInteraction reads this array or realLife's array.
                npc.realLife = -1;
                npc.playerInteraction = new bool[GameMain.maxPlayers];
                npc.takenDamageMultiplier = 3f;
                npc.netUpdate = false;
                return npc;
            }
            Projectile Replica(int slot, int identity)
            {
                Projectile projectile = ColdPolicyProjectile(typeof(HealBubble));
                projectile.ai = new float[] { 10f, -1f };
                projectile.identity = identity;
                projectile.whoAmI = slot;
                GameMain.projectile[slot] = projectile;
                return projectile;
            }
            void Packet(byte kind, int npc, int identity, float knockback = 1f, bool frozen = true)
            {
                using var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                {
                    writer.Write(kind);
                    writer.Write(npc);
                    writer.Write(identity);
                    writer.Write(knockback);
                    writer.Write((sbyte)1);
                    if (kind == 3) { writer.Write((byte)0); writer.Write(frozen); }
                }
                stream.Position = 0;
                using var reader = new BinaryReader(stream);
                FrozenNPCNetworking.HandlePacket(reader, 0);
            }

            GameMain.netMode = NetmodeID.Server;
            GameMain.myPlayer = GameMain.maxPlayers;
            NPC server = Target(20);
            Replica(20, 1234);
            Packet(2, server.whoAmI, 1234);
            Check(server.life == 99 && server.HasBuff(fixture.Frozen) && server.playerInteraction[0]
                && server.GetGlobalNPC<FairyGlobalNPC>().freezeInitiatorPlayer == 0 && server.netUpdate
                && relayedFrozen && order.Count == 2 && order[0] == "relay" && order[1] == "strike",
                "authority freezes before exactly one hit, then reconciles life with an NPC snapshot");
            Packet(2, server.whoAmI, 1234);
            Check(server.life == 99 && strikes == 1 && relays == 1,
                "duplicate owner request cannot replay a consumed bubble hit");

            NPC raced = Target(21);
            raced.AddBuff(fixture.Frozen, 100, quiet: true);
            raced.netUpdate = false;
            Replica(21, 1235);
            Packet(2, raced.whoAmI, 1235);
            Check(raced.life == 100 && raced.netUpdate && strikes == 1 && relays == 1,
                "target frozen before server receipt rejects damage and corrects owner prediction");

            NPC malformed = Target(22);
            Replica(22, 1236);
            Packet(2, malformed.whoAmI, 1236, float.NaN);
            Packet(2, malformed.whoAmI, 1236, 21f);
            Check(malformed.life == 100 && strikes == 1 && relays == 1,
                "nonfinite and out-of-range knockback payloads cannot consume or damage");
            Packet(2, malformed.whoAmI, 1236);
            Check(malformed.life == 99 && strikes == 2 && relays == 2,
                "valid request still succeeds after rejected malformed payloads");

            NPC noSlots = Target(23);
            foreach (int buff in new[] { BuffID.Poisoned, BuffID.OnFire, BuffID.Bleeding, BuffID.Darkness, fixture.Frost })
                noSlots.AddBuff(buff, 100, quiet: true);
            Replica(23, 1237);
            Packet(2, noSlots.whoAmI, 1237);
            Check(noSlots.life == 99 && !noSlots.HasBuff(fixture.Frozen) && !relayedFrozen,
                "full debuff slots relay actual chilled fallback while keeping one damage");

            GameMain.netMode = NetmodeID.MultiplayerClient;
            GameMain.myPlayer = 1;
            NPC observer = Target(20);
            Replica(20, 1234);
            int beforeObserver = strikes;
            Packet(3, observer.whoAmI, 1234);
            Packet(3, observer.whoAmI, 1234);
            Check(observer.life == 99 && observer.HasBuff(fixture.Frozen) && strikes == beforeObserver + 1,
                "observer applies exactly one relayed freeze/hit despite duplicate delivery");

            NPC predictiveOwner = Target(24);
            Replica(24, 1238);
            GameMain.myPlayer = 0;
            Packet(3, predictiveOwner.whoAmI, 1238);
            Check(predictiveOwner.life == 100, "predictive owner ignores a relay and cannot take duplicate damage");
            GameMain.myPlayer = 1;
            GameMain.projectile[24].active = false;
            Packet(3, predictiveOwner.whoAmI, 1238);
            Check(predictiveOwner.life == 100, "observer without projectile replica waits for authoritative snapshot");
        }
        finally
        {
            HookEndpointManager.Remove(relay, recordRelay);
            HookEndpointManager.Remove(strike, recordStrike);
            GameMain.netMode = oldMode;
            GameMain.myPlayer = oldOwner;
        }
    }
}
