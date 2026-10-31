using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Sapphire;
using SariaMod.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private delegate void NpcBuffTransport(int type, int remote, int ignore, Terraria.Localization.NetworkText text,
        int number, float number2, float number3, float number4, int number5, int number6, int number7);

    private static void CheckNpcPulseBuffs(WaterSummonField field, WaterBarrier pulse)
    {
        NPC[] oldNpcs = GameMain.npc;
        bool[] oldDebuffs = GameMain.debuff;
        int oldMode = GameMain.netMode;
        Vector2 oldPlayerPosition = GameMain.player[0].position, oldPulseCenter = pulse.Projectile.Center;
        int oldPulseTime = pulse.Projectile.timeLeft;
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        object oldClock = clock.GetValue(null);
        FieldInfo nextBuff = typeof(BuffLoader).GetField("nextBuff", All);
        int oldNextBuff = (int)nextBuff.GetValue(null);
        var buffs = (IList<ModBuff>)typeof(BuffLoader).GetField("buffs", All).GetValue(null);
        int oldBuffCount = buffs.Count;
        var content = new List<(PropertyInfo Property, object Value)>();
        var hooks = new List<(FieldInfo Field, object Value)>();
        void Content(object instance)
        {
            PropertyInfo property = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1")
                .MakeGenericType(instance.GetType()).GetProperty("Instance", All);
            content.Add((property, property.GetValue(null)));
            property.SetValue(null, instance);
        }
        int AddBuff(ModBuff buff)
        {
            int id = BuffID.Count + buffs.Count;
            typeof(ModBuff).GetProperty("Type", All).SetValue(buff, id);
            buffs.Add(buff); Content(buff);
            nextBuff.SetValue(null, id + 1);
            return id;
        }
        int veil = AddBuff(new Veil());
        AddBuff(new LifeDew()); AddBuff(new LifeDewPriority1()); AddBuff(new LifeDewPriority2());
        int dew = AddBuff(new LifeDewPriority3());
        AddBuff(new LifeDewPriority4()); AddBuff(new LifeDewPriority5()); AddBuff(new LifeDewPriority6());
        GameMain.debuff = new bool[BuffLoader.BuffCount];
        Array.Copy(oldDebuffs, GameMain.debuff, oldDebuffs.Length);
        foreach (FieldInfo info in typeof(BuffLoader).GetFields(All))
            if (info.IsStatic && info.FieldType.IsArray && typeof(Delegate).IsAssignableFrom(info.FieldType.GetElementType()))
            {
                hooks.Add((info, info.GetValue(null)));
                info.SetValue(null, Array.CreateInstance(info.FieldType.GetElementType(), 0));
            }
        var veilPrototype = new VeilNPC();
        var fairyPrototype = new FairyGlobalNPC();
        typeof(GlobalNPC).GetProperty("Index", All).SetValue(fairyPrototype, (ushort)1);
        Content(veilPrototype); Content(fairyPrototype);
        GameMain.npc = Enumerable.Range(0, GameMain.maxNPCs + 1).Select(_ => new NPC()).ToArray();
        NPC Spawn(int slot, float offset = 0)
        {
            var npc = new NPC { whoAmI = slot, active = true, type = NPCID.Merchant, townNPC = true,
                friendly = true, width = 18, height = 40, life = 250, lifeMax = 250,
                breath = NPC.breathMax, buffImmune = new bool[BuffLoader.BuffCount] };
            npc.Center = field.Projectile.Center + new Vector2(offset, 0);
            FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
            Type entry = globals.FieldType.GetElementType();
            Array entries = Array.CreateInstance(entry, 2);
            entries.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)0, new VeilNPC() }, null), 0);
            entries.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)1, new FairyGlobalNPC() }, null), 1);
            globals.SetValue(npc, entries);
            GameMain.npc[slot] = npc;
            return npc;
        }
        void Tick(NPC npc)
        {
            clock.SetValue(null, GameMain.GameUpdateCount + 1);
            npc.GetGlobalNPC<VeilNPC>().ResetEffects(npc);
            npc.UpdateNPC_BuffSetFlags();
            npc.CheckDrowning();
        }
        MethodInfo healEffect = typeof(NPC).GetMethod("HealEffect", new[] { typeof(int), typeof(bool) });
        Action<NPC, int, bool> noHealGraphics = (_, _, _) => { };
        MethodInfo send = typeof(NetMessage).GetMethod("SendData", All);
        int syncs = 0;
        NpcBuffTransport transport = (type, _, _, _, _, _, _, _, _, _, _) => { if (type == 54) syncs++; };
        HookEndpointManager.Add(healEffect, noHealGraphics);
        HookEndpointManager.Add(send, transport);
        var water = new WaterBallLiquidSystem(); water.Load(); water.OnWorldLoad();
        try
        {
            GameMain.player[0].position = new Vector2(100, 100);
            pulse.Projectile.Center = field.Projectile.Center;
            pulse.Projectile.timeLeft = 23;
            NPC merchant = Spawn(10), edge = Spawn(11, 290), outside = Spawn(12, 330), enemy = Spawn(13);
            enemy.friendly = enemy.townNPC = false;
            NPC dead = Spawn(14), inactive = Spawn(15), immune = Spawn(16), critter = Spawn(17);
            dead.life = 0; inactive.active = false; immune.dontTakeDamage = true; critter.townNPC = false;
            NPC corner = Spawn(18); corner.Center += new Vector2(260, 260);
            NPC wounded = Spawn(19); wounded.life = 100;
            pulse.AI();
            Check(merchant.HasBuff(veil) && merchant.HasBuff(dew) && merchant.life == 250,
                "actual water pulse grants Veil and LifeDew to a full-health Merchant");
            Check(edge.HasBuff(veil) && edge.HasBuff(dew) && Collision.DrownCollision(edge.position, edge.width, edge.height),
                "NPC protection reaches the field's outer water beyond the damage circle");
            Check(new[] { outside, enemy, dead, inactive, immune, corner }.All(npc => !npc.HasBuff(veil) && !npc.HasBuff(dew)),
                "pulse protection excludes enemies, invalid NPCs, outside targets and circular corners");
            Check(critter.HasBuff(veil) && critter.HasBuff(dew), "friendly non-town NPCs also receive pulse buffs");
            Check(wounded.life == 188 && wounded.HasBuff(veil) && wounded.buffTime[wounded.FindBuffIndex(dew)] == 420,
                "wounded NPC keeps the existing direct heal and receives LifeDew only once");
            for (int i = 0; i < 23; i++)
            {
                foreach (NPC npc in GameMain.npc) if (npc.active) npc.GetGlobalNPC<VeilNPC>().ResetEffects(npc);
                pulse.AI();
            }
            Check(merchant.buffTime[merchant.FindBuffIndex(dew)] == 420 && wounded.life == 188,
                "one pulse's repeated AI does not stack buff duration or bypass the existing healing cooldown");

            merchant.breath = 0; merchant.breathCounter = 6;
            Vector2 position = merchant.position;
            for (int i = 0; i < 3600; i++) Tick(merchant);
            Check(merchant.life == 250 && merchant.breath == NPC.breathMax && merchant.lavaImmune,
                "native NPC buff and drowning updates keep the Merchant safe through a minute underwater");
            Check(merchant.position == position && merchant.velocity == Vector2.Zero && merchant.buffType.All(type => type == 0 || type == veil || type == dew),
                "NPC Veil introduces no freeze debuff or movement override");
            merchant.buffTime[merchant.FindBuffIndex(veil)] = 0;
            merchant.breath = 1; merchant.breathCounter = 6;
            Tick(merchant);
            Check(merchant.life == 248 && !merchant.lavaImmune,
                "expired Veil restores ordinary drowning and removes only its temporary lava immunity");
            merchant.lavaImmune = true; merchant.AddBuff(veil, 2);
            Tick(merchant); merchant.buffTime[merchant.FindBuffIndex(veil)] = 0; Tick(merchant);
            Check(merchant.lavaImmune, "expiration preserves an NPC's pre-existing lava immunity");

            merchant.buffType = new int[NPC.maxBuffs]; merchant.buffTime = new int[NPC.maxBuffs];
            merchant.Center = new Vector2(480, 480); merchant.breath = 0;
            for (int x = 29; x <= 30; x++) for (int y = 28; y <= 31; y++)
            { Tile tile = GameMain.tile[x, y]; tile.LiquidType = LiquidID.Water; tile.LiquidAmount = 255; }
            merchant.AddBuff(veil, 600);
            int startingLife = merchant.life;
            for (int i = 0; i < 120; i++) Tick(merchant);
            Check(Collision.DrownCollision(merchant.position, merchant.width, merchant.height) && merchant.life == startingLife,
                "the same NPC Veil protects in ordinary world water, independent of a summon field");

            GameMain.netMode = NetmodeID.MultiplayerClient;
            NPC remote = Spawn(20);
            pulse.AI();
            Check(!remote.HasBuff(veil) && !remote.HasBuff(dew), "multiplayer clients do not author NPC pulse buffs");
            GameMain.netMode = NetmodeID.Server;
            pulse.AI();
            Check(remote.HasBuff(veil) && remote.HasBuff(dew) && remote.netUpdate && syncs >= 2,
                "server grants and synchronizes NPC protection through existing NPC buff networking");
            int index = remote.FindBuffIndex(veil); remote.buffTime[index] = 2;
            remote.GetGlobalNPC<VeilNPC>().ResetEffects(remote);
            for (int i = 0; i < 30; i++) remote.GetGlobalNPC<VeilNPC>().ResetEffects(remote);
            pulse.AI();
            Check(remote.buffTime[remote.FindBuffIndex(veil)] == 10800,
                "a later pulse refreshes the existing three-minute Veil duration");
            Console.WriteLine("NPC Veil: native buff dispatch/drowning verified for full-health allies, field edge, world water, expiration and server authority.");
        }
        finally
        {
            for (int x = 29; x <= 30; x++) for (int y = 28; y <= 31; y++) GameMain.tile[x, y].LiquidAmount = 0;
            water.Unload();
            HookEndpointManager.Remove(send, transport); HookEndpointManager.Remove(healEffect, noHealGraphics);
            foreach (var saved in hooks) saved.Field.SetValue(null, saved.Value);
            for (int i = content.Count - 1; i >= 0; i--) content[i].Property.SetValue(null, content[i].Value);
            while (buffs.Count > oldBuffCount) buffs.RemoveAt(buffs.Count - 1);
            nextBuff.SetValue(null, oldNextBuff); GameMain.debuff = oldDebuffs;
            GameMain.npc = oldNpcs; GameMain.netMode = oldMode; clock.SetValue(null, oldClock);
            GameMain.player[0].position = oldPlayerPosition;
            pulse.Projectile.Center = oldPulseCenter; pulse.Projectile.timeLeft = oldPulseTime;
        }
    }
}
