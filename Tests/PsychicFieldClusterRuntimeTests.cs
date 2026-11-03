using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static readonly List<Projectile> clusterScratch = new();
    private static int Linked(PsychicFieldProjectile field) => PsychicFieldSystem.GetLinkedFieldsTouching(field.Projectile, clusterScratch);
    private static ulong Group(PsychicFieldProjectile field) => Get<ulong>(field, "LinkGroupId");
    private static void InvalidateClusters() => Call(typeof(PsychicFieldSystem), null, "InvalidateFields");
    private static void ClusterRules()
    {
        DrawingNeighborRules();
        ClusterLayoutRules();
        Reset();
        var six = Enumerable.Range(0, 6).Select(i => NewField(i / 3, new Vector2(4000, 4000)
            + new Vector2(MathF.Cos(i * MathHelper.TwoPi / 6), MathF.Sin(i * MathHelper.TwoPi / 6)) * 100)).ToArray();
        Step();
        ulong established = Group(six[0]);
        var positions = six.Select(f => f.Projectile.Center).ToArray();
        nextSlot = 2;
        var seventh = NewField(2, new Vector2(4000, 4000));
        for (int step = 0; step < 700; step++)
        {
            Vector2 before = seventh.Projectile.Center;
            Step();
            Check(Linked(six[0]) == 6 && Linked(seventh) == 1, "full six retains members through rejected low-slot arrival");
            Check(Group(six[0]) == established, "unchanged group keeps exact token during drift");
            Check(Vector2.Distance(before, seventh.Projectile.Center) <= 6.01f, "seventh glide stays speed bounded");
        }
        Check(six.Select((f, i) => f.Projectile.Center == positions[i]).All(v => v), "six centers stay fixed while seventh leaves");
        Check(six.All(f => Vector2.Distance(f.Projectile.Center, seventh.Projectile.Center) >= 1279.9f),
            "seventh escapes symmetric surrounding six completely");
        foreach (int count in new[] { 4, 5, 3, 6 })
        {
            Reset();
            int otherCount = count == 5 ? 2 : count == 3 ? 4 : count;
            var a = Enumerable.Range(0, count).Select(i => NewField(0, new Vector2(3000 + i * 20, 4000))).ToArray();
            var b = Enumerable.Range(0, otherCount).Select(i => NewField(1, new Vector2(6000 + i * 20, 4000))).ToArray();
            Step(); ulong groupA = Group(a[0]), groupB = Group(b[0]);
            foreach (var f in b) f.Projectile.Center -= new Vector2(2500, 0);
            Vector2 offsetA = a[^1].Projectile.Center - a[0].Projectile.Center;
            Vector2 offsetB = b[^1].Projectile.Center - b[0].Projectile.Center;
            for (int step = 0; step < 250; step++) Step();
            Check(Linked(a[0]) == count && Linked(b[0]) == otherCount, $"{count}+{otherCount} never repacks established groups");
            Check(Group(a[0]) == groupA && Group(b[0]) == groupB, "rejected large groups retain canonical identities");
            Check(a[^1].Projectile.Center - a[0].Projectile.Center == offsetA
                && b[^1].Projectile.Center - b[0].Projectile.Center == offsetB, "large rejected groups translate rigidly");
        }
        Reset();
        var simultaneous = new PsychicFieldProjectile[7];
        int[] slots = { 80, 3, 99, 16, 31, 12, 1 };
        for (int i = 0; i < simultaneous.Length; i++) { nextSlot = slots[i]; simultaneous[i] = NewField(i / 3, new Vector2(4000, 4000)); }
        Step();
        Check(Linked(simultaneous[0]) == 6 && clusterScratch.All(p => Get<ulong>(p.ModProjectile, "FieldId") <= 6),
            "simultaneous arrivals elected by stable FieldId regardless of native slots");
        Check(Linked(simultaneous[6]) == 1, "seventh simultaneous arrival remains separate");
        var retired = simultaneous[0]; ulong oldToken = Group(simultaneous[1]);
        retired.Projectile.active = false;
        simultaneous[6].Projectile.Center = new Vector2(10000, 10000);
        Step();
        Check(Linked(simultaneous[1]) == 5 && Group(simultaneous[1]) != oldToken, "leader removal rekeys every remaining member");
        nextSlot = retired.Projectile.whoAmI;
        var replacement = NewField(0, simultaneous[1].Projectile.Center);
        Step(); Check(Linked(replacement) == 6, "new lifetime in retired native slot can join available group");

        Reset();
        var bridge = new[] { NewField(0, new Vector2(3000, 3000)), NewField(1, new Vector2(4200, 3000)), NewField(2, new Vector2(5400, 3000)) };
        Step(); ulong joined = Group(bridge[0]);
        bridge[1].Projectile.Center = new Vector2(10000, 10000); Step();
        Check(bridge.All(f => Linked(f) == 1 && Group(f) != joined), "lost bridge splits and rekeys all three components");
        bridge[1].Projectile.Center = new Vector2(4200, 3000); Step();
        Check(bridge.All(f => Linked(f) == 3), "split group can rejoin within capacity");

        ulong canonical = Group(bridge[0]);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        Call(typeof(PsychicFieldProjectile), bridge[1], "InstallLink", 0UL, (byte)0);
        InvalidateClusters(); Check(bridge.All(f => Linked(f) == 1), "partial client replication fails closed");
        Call(typeof(PsychicFieldProjectile), bridge[1], "InstallLink", canonical, (byte)3);
        InvalidateClusters(); Check(bridge.All(f => Linked(f) == 3), "complete canonical client group links");
        Call(typeof(PsychicFieldProjectile), bridge[1], "InstallLink", canonical, (byte)2);
        InvalidateClusters(); Check(bridge.All(f => Linked(f) == 1), "inconsistent expected counts fail closed");
        Call(typeof(PsychicFieldProjectile), bridge[1], "InstallLink", canonical, (byte)3);
        GameMain.player[1].dead = true; InvalidateClusters();
        Check(Linked(bridge[0]) == 1 && Linked(bridge[2]) == 1, "client dead owner cannot complete old group");
        GameMain.player[1].dead = false;
        ulong savedId = Get<ulong>(bridge[1], "FieldId");
        Call(typeof(PsychicFieldProjectile), bridge[1], "InstallField", World, Get<uint>(bridge[1], "OwnerSession"),
            Get<ulong>(bridge[0], "FieldId"), bridge[1].Projectile.Center, 100);
        InvalidateClusters(); Check(bridge.All(f => Linked(f) == 1), "duplicate field identities cannot complete group");
        Call(typeof(PsychicFieldProjectile), bridge[1], "InstallField", World, Get<uint>(bridge[1], "OwnerSession"),
            savedId, bridge[1].Projectile.Center, 100);
        GameMain.player[1].team = 2; InvalidateClusters();
        Check(bridge.All(f => Linked(f) == 1), "client team change invalidates incomplete old group");
        GameMain.player[1].team = 0;
        GameMain.netMode = NetmodeID.Server;
        using (var stream = new MemoryStream())
        {
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            writer.Write(World); writer.Write(Get<uint>(bridge[0], "OwnerSession")); writer.Write(Get<ulong>(bridge[0], "FieldId"));
            byte oldLayout = Get<byte>(bridge[0], "VisualLayout");
            byte canonicalAge = (byte)AuthorityCall("VisualAge", bridge[0]);
            writer.Write(999999UL); writer.Write((byte)6); writer.Write((byte)((oldLayout + 1) % 5));
            writer.Write((byte)3); writer.Write((ushort)1); writer.Write((byte)80); writer.Write(999999UL); writer.Write((byte)4);
            writer.Write((byte)255); writer.Flush(); stream.Position = 0;
            using var reader = new BinaryReader(stream);
            bridge[0].ReceiveExtraAI(reader);
            Check(Group(bridge[0]) == canonical, "server ignores owner-authored link group metadata");
            Check(Get<byte>(bridge[0], "VisualLayout") == oldLayout, "server ignores owner-authored visual layout");
            Check(Get<byte>(bridge[0], "VisualAge") == canonicalAge, "server ignores owner-authored opening age");
            Check(!Get<bool>(Get<object>(bridge[0], "Test"), "IsTest"), "server ignores owner-authored test team and spirit bank");
        }
        Reset(); Step();
        Check(!GetStaticHasFields(), "world reset releases all cached cluster membership");

        Reset();
        for (int i = 0; i < 6; i++) NewField(i / 3, new Vector2(3000 + i * 1100, 3000));
        Step(); NewField(2, new Vector2(9000, 3000));
        NPC remote = NewNpc(0, new Vector2(3000, 3000), 91); Step();
        Check(Power(remote, 0) == 6 && Get<int>(Get<object>(remote.GetGlobalNPC<SariaMod.NPCs.PsychicFieldGlobalNPC>(), "Marks"), "Count") == 6,
            "remote NPC touching only accepted six gets six origins despite nearby seventh");

        Reset();
        for (int i = 0; i < 9; i++) NewField(i / 3, new Vector2(3000 + i % 3 * 900, 3000 + i / 3 * 900));
        var update = (Action)Delegate.CreateDelegate(typeof(Action), typeof(PsychicFieldSystem).GetMethod("UpdateRuntime", All));
        for (int i = 0; i < 500; i++) update();
        long start = GC.GetAllocatedBytesForCurrentThread();
        var timer = new System.Diagnostics.Stopwatch();
        start = GC.GetAllocatedBytesForCurrentThread(); timer.Start();
        for (int i = 0; i < 10000; i++) update();
        timer.Stop(); long allocation = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Cluster warm update: {timer.Elapsed.TotalMilliseconds / 10000:F4} ms, {allocation} bytes/10000 updates (excludes Stopwatch object).");
        Check(allocation == 0, "steady cluster update allocates no per-tick objects");
        Reset();
        var invalidA = NewField(0, new Vector2(3000, 3000)); var invalidB = NewField(1, new Vector2(3000, 3000));
        GameMain.player[0].team = GameMain.player[1].team = 6; Step();
        Check(Group(invalidA) != Group(invalidB) && invalidA.Projectile.Center != invalidB.Projectile.Center,
            "matching invalid team values do not link and still separate");
        Reset();
        for (int i = 0; i < 9; i++) NewField(i / 3, new Vector2(3000 + i % 3 * 900, 3000 + i / 3 * 900));
        var tickSetter = new System.Reflection.Emit.DynamicMethod("SetFieldTestTick", typeof(void), new[] { typeof(ulong) }, typeof(GameMain), true);
        var il = tickSetter.GetILGenerator(); il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Stsfld, typeof(GameMain).GetField("_gameUpdateCount", All)); il.Emit(System.Reflection.Emit.OpCodes.Ret);
        var setTick = (Action<ulong>)tickSetter.CreateDelegate(typeof(Action<ulong>));
        for (int size = 9; size <= 709; size += 700)
        {
            if (size > 9) for (int i = 0; i < 700; i++) NewField(i % 3, new Vector2(50000 + i * 2000, 50000));
            for (int i = 0; i < 10; i++) { setTick(++tick); update(); }
            start = GC.GetAllocatedBytesForCurrentThread(); timer.Restart();
            for (int i = 0; i < 100; i++) { setTick(++tick); update(); }
            timer.Stop(); allocation = GC.GetAllocatedBytesForCurrentThread() - start;
            Console.WriteLine($"Cluster advancing updates, {size} fields: {timer.Elapsed.TotalMilliseconds / 100:F3} ms/update, {allocation} bytes/100 updates.");
            Check(allocation == 0, "advancing distant cluster updates allocate no objects");
        }
    }

    private static void DrawingNeighborRules()
    {
        Reset();
        Type renderer = typeof(PsychicFieldDrawSystem);
        var drawn = (List<Projectile>)renderer.GetField("fields", All).GetValue(null);
        var neighborArray = (Array)renderer.GetField("neighbors", All).GetValue(null);
        var linked = (Func<Projectile, Projectile, bool>)typeof(PsychicFieldSystem).GetMethod("AreFieldsLinked", All)
            .CreateDelegate(typeof(Func<Projectile, Projectile, bool>));
        var fields = Enumerable.Range(0, 18).Select(i => NewField(i % 3, new Vector2(4000 + i * 2, 4000))).ToArray();
        try
        {
            for (int scenario = 0; scenario < 4; scenario++)
            {
                if (scenario == 1) GameMain.player[1].team = 2;
                if (scenario == 2) GameMain.player[0].dead = true;
                if (scenario == 3) renderer.GetField("rimMemberStamp", All).SetValue(null, uint.MaxValue);
                InvalidateClusters(); drawn.Clear(); drawn.AddRange(fields.Select(f => f.Projectile));
                foreach (var field in fields)
                {
                    Call(renderer, null, "PrepareNeighbors", field, true);
                    int at = 0;
                    foreach (var other in fields.Where(f => f != field))
                    {
                        Check(Get<bool>(neighborArray.GetValue(at++), "Linked") == linked(field.Projectile, other.Projectile),
                            "render member stamps preserve accepted clusters through team/death/wrap changes");
                    }
                    Call(renderer, null, "PrepareNeighbors", field, false);
                    Check(!(bool)renderer.GetField("hasRimGap", All).GetValue(null)
                        && (int)renderer.GetField("neighborCount", All).GetValue(null) == 17,
                        "middle pass retains overlap neighbors without rim-only preparation");
                }
            }
        }
        finally { drawn.Clear(); Call(renderer, null, "ClearGaps"); Reset(); }
    }
    private static bool GetStaticHasFields() => (bool)typeof(PsychicFieldSystem).GetProperty("HasFields", All).GetValue(null);

    private static void ClusterLayoutRules()
    {
        Reset();
        var group = new List<PsychicFieldProjectile>();
        for (int i = 0; i < 6; i++)
        {
            group.Add(NewField(i / 3, new Vector2(3000 + i * 180, 3000))); Step();
            Check(group.Take(5).Select(f => Get<byte>(f, "VisualLayout")).Distinct().Count() == Math.Min(i + 1, 5),
                "first five linked layouts are unique after each arrival");
        }
        Check(Get<byte>(group[5], "VisualLayout") == Get<byte>(group[0], "VisualLayout"), "sixth layout repeats farthest canonical field");
        byte[] saved = group.Select(f => Get<byte>(f, "VisualLayout")).ToArray();
        for (int i = 0; i < 100; i++) Step();
        Check(group.Select(f => Get<byte>(f, "VisualLayout")).SequenceEqual(saved), "stable layout does not cycle or reroll per update");
        group[2].Projectile.active = false; Step();
        Check(group.Where(f => f.Projectile.active).Select(f => Get<byte>(f, "VisualLayout")).Distinct().Count() == 5,
            "six losing a unique member repairs duplicated recipe");
        byte retained = Get<byte>(group[4], "VisualLayout"); group[4].Projectile.Center = new Vector2(15000, 15000); Step();
        Check(Get<byte>(group[4], "VisualLayout") == retained, "split singleton retains its chosen recipe smoothly");
        Reset();
        var first = Enumerable.Range(0, 3).Select(i => NewField(0, new Vector2(3000 + i * 100, 3000))).ToArray();
        var second = Enumerable.Range(0, 3).Select(i => NewField(1, new Vector2(6000 + i * 100, 3000))).ToArray();
        Step(); foreach (var f in second) f.Projectile.Center -= new Vector2(2200, 0); Step();
        var merged = first.Concat(second).ToArray();
        Check(Linked(first[0]) == 6 && merged.Take(5).Select(f => Get<byte>(f, "VisualLayout")).Distinct().Count() == 5,
            "merging three plus three resolves duplicate recipes deterministically");
        Check(Get<byte>(merged[5], "VisualLayout") == Get<byte>(merged[0], "VisualLayout"), "merged sixth chooses farthest layout");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        first[1].SendExtraAI(writer); writer.Flush(); stream.Position = 0;
        byte expected = Get<byte>(first[1], "VisualLayout");
        Call(typeof(PsychicFieldProjectile), first[1], "InstallLayout", (byte)4);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        using var reader = new BinaryReader(stream); first[1].ReceiveExtraAI(reader);
        Check(Get<byte>(first[1], "VisualLayout") == expected, "late client native metadata restores canonical recipe");
        Call(typeof(PsychicFieldProjectile), first[1], "InstallLayout", (byte)255);
        Check(Get<byte>(first[1], "VisualLayout") == 0, "invalid recipe byte safely uses first recipe");
    }
}
