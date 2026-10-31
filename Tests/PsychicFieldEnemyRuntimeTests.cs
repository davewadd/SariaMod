using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.NPCs;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private delegate void EnemyBuffTransport(int type, int remote, int ignore, Terraria.Localization.NetworkText text,
        int number, float number2, float number3, float number4, int number5, int number6, int number7);

    private static void EnemyBuffSlotRules()
    {
        Reset(); NewField(0, new Vector2(4000, 4000)); NPC npc = NewNpc(0, new Vector2(4000, 4000), 4); Step();
        var state = npc.GetGlobalNPC<PsychicFieldGlobalNPC>();
        var refresh = (Action<NPC, uint>)typeof(PsychicFieldGlobalNPC).GetMethod("RefreshSummary", All)
            .CreateDelegate(typeof(Action<NPC, uint>), state);
        var send = typeof(NetMessage).GetMethod("SendData", All);
        int packets = 0;
        EnemyBuffTransport transport = (type, _, _, _, _, _, _, _, _, _, _) => { if (type == 54) packets++; };
        var reapply = typeof(BuffLoader).GetField("HookReApplyNPC", All); object previousReapply = reapply.GetValue(null);
        int[] otherTypes = { 20, 24, 31, 32, 33 };
        bool[] previousDebuffs = otherTypes.Select(t => GameMain.debuff[t]).ToArray();
        void Fill()
        {
            for (int i = 0; i < NPC.maxBuffs; i++) { npc.buffType[i] = otherTypes[i]; npc.buffTime[i] = 600; }
        }
        HookEndpointManager.Add(send, transport);
        try
        {
            GameMain.netMode = NetmodeID.Server;
            foreach (int type in otherTypes) GameMain.debuff[type] = true;
            Fill(); npc.buffImmune[100] = true;
            for (int i = 0; i < 120; i++) refresh(npc, tick);
            Check(packets == 0 && npc.buffType.SequenceEqual(otherTypes) && npc.buffTime.All(t => t == 600)
                && Power(npc, 0) == 1 && !npc.buffImmune[100], "full debuff slots preserve marks and immunity without failed insertion packets");
            npc.buffType[2] = npc.buffTime[2] = 0;
            refresh(npc, tick); Check(packets == 1 && npc.HasBuff(100), "a newly free slot inserts and synchronizes the psychic buff once");
            for (int i = 0; i < 120; i++) refresh(npc, tick);
            Check(packets == 1, "established buff uses direct timer refresh without repeated packets");
            for (int slot = 0; slot < NPC.maxBuffs; slot++)
            {
                Fill(); GameMain.debuff[otherTypes[slot]] = false;
                var reference = new NPC { buffType = (int[])npc.buffType.Clone(), buffTime = (int[])npc.buffTime.Clone() };
                reference.AddBuff(100, 240); refresh(npc, tick);
                Check(reference.buffType.SequenceEqual(npc.buffType) && reference.buffTime.SequenceEqual(npc.buffTime),
                    "replaceable buff eviction matches native insertion at slot" + slot);
                GameMain.debuff[otherTypes[slot]] = true;
                foreach (bool handled in new[] { false, true })
                {
                    Fill(); npc.buffType[slot] = 100; npc.buffTime[slot] = 0; int callbacks = 0;
                    reapply.SetValue(null, new Func<int, NPC, int, int, bool>[] { (type, target, time, index) =>
                    { callbacks++; if (handled) target.buffTime[index] = 17; return handled; } });
                    refresh(npc, tick);
                    Check(callbacks == 1 && npc.buffTime[slot] == (handled ? 17 : 240),
                        "zero-time matching slot preserves native ReApply at slot" + slot);
                    reapply.SetValue(null, previousReapply);
                }
            }
        }
        finally
        {
            HookEndpointManager.Remove(send, transport); reapply.SetValue(null, previousReapply);
            for (int i = 0; i < otherTypes.Length; i++) GameMain.debuff[otherTypes[i]] = previousDebuffs[i];
            Reset();
        }
    }

    private static void EnemyLoadRules()
    {
        Reset();
        var fields = new PsychicFieldProjectile[12];
        for (int i = 0; i < fields.Length; i++)
            fields[i] = NewField(i / 3 % 3, new Vector2(4000 + i % 3 * 850, 4000 + i / 3 * 850));
        for (int i = 0; i < 3; i++)
        {
            var companion = new Saria();
            var p = new Projectile { active = true, owner = i, whoAmI = i + 5, identity = i + 5, type = 993 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(companion, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, companion);
            p.Center = fields[i * 3].Projectile.Center; GameMain.projectile[i + 5] = p;
        }
        for (int i = 0; i < 200; i++)
        {
            NewNpc(i, fields[i % 12].Projectile.Center, (uint)(i + 1));
            GameMain.projectile[300 + i] = new Projectile { active = true, whoAmI = 300 + i, identity = 300 + i,
                owner = i % 3, type = ProjectileID.WoodenArrowFriendly, Center = fields[i % 12].Projectile.Center };
        }
        var runtime = (Action)typeof(PsychicFieldSystem).GetMethod("UpdateRuntime", All).CreateDelegate(typeof(Action));
        var clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        for (int i = 0; i < 120; i++) Step();
        var times = new double[600]; long bytes = 0;
        for (int frame = 0; frame < times.Length; frame++)
        {
            clock.SetValue(null, ++tick);
            for (int n = 0; n < 200; n++) GameMain.npc[n].Center = fields[n % 12].Projectile.Center + new Vector2(n % 10 * 4, n / 10 * 2);
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            runtime(); times[frame] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Array.Sort(times);
        Check(GameMain.npc.Count(n => n.active) == 200 && GameMain.projectile.Count(p => p.active && p.ModProjectile is Saria) == 3
            && GameMain.projectile.Count(p => p.active && p.type == ProjectileID.WoodenArrowFriendly) == 200,
            "field logic load fixture contains 200 enemies, three Sarias and200 other projectiles");
        for (int n = 0; n < 200; n++) Check(Power(GameMain.npc[n], 0) == 6, "all200 stationary covered enemies retain full cluster marks");
        Check(bytes == 0, "steady200-enemy field mark refresh has no warm allocations");
        Console.WriteLine($"Field logic only,12fields/3Sarias/200NPC/200otherprojectiles: {times[300]:F4}/{times[570]:F4}ms median/p95, allocation={bytes}; native NPC/Saria AI and drawing excluded");
        Reset();
    }
}
