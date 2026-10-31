using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Gores;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static readonly MethodInfo ThermalGetPattern = typeof(FairyGlobalNPC).GetMethod("GetBodyVisualPattern", All);
    private static readonly MethodInfo ThermalReceivePattern = typeof(FairyGlobalNPC).GetMethod("ReceiveBodyVisualPattern", All);
    private static readonly PropertyInfo ThermalPattern = typeof(FairyGlobalNPC).GetProperty("BodyVisualPattern", All);
    private static int thermalShatters;

    // Exercise the installed native AddBuff and DelBuff implementations. Only
    // shatter rendering/audio is intercepted, and fixture content is restored.
    private static void ThermalStatusCoverage()
    {
        using var fixture = new ThermalFixture();
        Console.WriteLine("Thermal fixture: native five-slot AddBuff/DelBuff, buff IDs " +
            string.Join(",", fixture.Burning, fixture.Frost, fixture.Arctic, fixture.Frozen) +
            ", immunity length " + BuffLoader.BuffCount + ".");
        ThermalPatternAuthority(fixture);
        ThermalNativeApplications(fixture);
        ThermalSnapshotRoundTrips(fixture);
        ThermalDedicatedServerTimer(fixture);
        ThermalSlotReuse(fixture);
        Console.WriteLine("PASS: authority-owned body pattern, native accepted/rejected thermal applications, maintenance, snapshots and NPC slot reuse.");
    }

    private sealed class ThermalFixture : IDisposable
    {
        internal readonly int Burning = BuffID.Weak;
        internal readonly int Frost = BuffID.BrokenArmor;
        internal readonly int Arctic = BuffID.Silenced;
        internal readonly int Frozen = BuffID.Cursed;
        private readonly NPC[] oldNpcs = GameMain.npc;
        private readonly int oldMode = GameMain.netMode;
        private readonly UnifiedRandom oldRandom = GameMain.rand;
        private readonly bool[] oldDebuffs = GameMain.debuff;
        private readonly FieldInfo coldStates = typeof(FrozenNPCVisualManager).GetField("markedNPCs", All);
        private readonly FieldInfo fireStates = typeof(CharredNPCVisualManager).GetField("charredNPCs", All);
        private readonly FieldInfo reapply = typeof(BuffLoader).GetField("HookReApplyNPC", All);
        private readonly object oldCold, oldFire, oldReapply;
        private readonly List<(PropertyInfo Property, object Value)> content = new();
        private readonly NpcThermalStatus system = new();
        private readonly MethodInfo shatter = typeof(global::SariaMod.SariaMod).GetMethod("PlayFrozenHitEffect", All);
        private readonly Action<int> recordShatter = _ => thermalShatters++;

        internal ThermalFixture()
        {
            oldCold = coldStates.GetValue(null);
            oldFire = fireStates.GetValue(null);
            oldReapply = reapply.GetValue(null);
            GameMain.npc = new NPC[GameMain.maxNPCs + 1];
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.rand = new UnifiedRandom(71231);
            GameMain.debuff = (bool[])oldDebuffs.Clone();
            coldStates.SetValue(null, Activator.CreateInstance(coldStates.FieldType));
            fireStates.SetValue(null, Activator.CreateInstance(fireStates.FieldType));
            reapply.SetValue(null, Array.CreateInstance(reapply.FieldType.GetElementType(), 0));

            // Temporary native-range IDs avoid booting the entire mod loader.
            // None of these four native IDs has special AddBuff behavior in the
            // installed engine; the real mod objects supply ModContent.BuffType.
            RegisterBuff(new Burning2(), Burning);
            RegisterBuff(new Frostburn2(), Frost);
            RegisterBuff(new Frostburn3(), Arctic);
            RegisterBuff(new EnemyFrozen(), Frozen);
            RegisterContent(new FairyGlobalNPC());
            GameMain.debuff[0] = false;
            foreach (int id in new[] { Burning, Frost, Arctic, Frozen, BuffID.Poisoned,
                BuffID.OnFire, BuffID.Bleeding, BuffID.Darkness }) GameMain.debuff[id] = true;
            HookEndpointManager.Add(shatter, recordShatter);
            system.Load();
        }

        private void RegisterBuff(ModBuff buff, int id)
        {
            typeof(ModBuff).GetProperty("Type", All).SetValue(buff, id);
            RegisterContent(buff);
        }

        private void RegisterContent(object value)
        {
            Type holder = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
                .MakeGenericType(value.GetType());
            PropertyInfo instance = holder.GetProperty("Instance", All);
            content.Add((instance, instance.GetValue(null)));
            instance.SetValue(null, value);
        }

        internal NPC Spawn(int slot = 10)
        {
            NPC npc = Fake<NPC>();
            npc.buffType = new int[5];
            npc.buffTime = new int[5];
            npc.buffImmune = new bool[BuffLoader.BuffCount];
            npc.whoAmI = slot;
            npc.type = NPCID.BlueSlime;
            npc.active = true;
            npc.life = npc.lifeMax = 100;
            npc.width = npc.height = 20;
            npc.scale = 1f;
            var global = new FairyGlobalNPC();
            FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
            Type entryType = globals.FieldType.GetElementType();
            Array entries = Array.CreateInstance(entryType, 1);
            entries.SetValue(Activator.CreateInstance(entryType, All, null, new object[] { (ushort)0, global }, null), 0);
            globals.SetValue(npc, entries);
            GameMain.npc[slot] = npc;
            global.SetDefaults(npc);
            global.OnSpawn(npc, null);
            Check(ReferenceEquals(global, npc.GetGlobalNPC<FairyGlobalNPC>()), "thermal fixture uses the real per-NPC global lookup");
            Check(npc.FindBuffIndex(Burning) == -1, "thermal fixture native buff lookup starts empty");
            return npc;
        }

        public void Dispose()
        {
            system.Unload();
            HookEndpointManager.Remove(shatter, recordShatter);
            for (int i = content.Count - 1; i >= 0; i--) content[i].Property.SetValue(null, content[i].Value);
            coldStates.SetValue(null, oldCold);
            fireStates.SetValue(null, oldFire);
            reapply.SetValue(null, oldReapply);
            GameMain.npc = oldNpcs;
            GameMain.netMode = oldMode;
            GameMain.rand = oldRandom;
            GameMain.debuff = oldDebuffs;
        }
    }

    private static byte GetThermalPattern(NPC npc)
        => (byte)ThermalGetPattern.Invoke(npc.GetGlobalNPC<FairyGlobalNPC>(), new object[] { npc });

    private static void ReceiveThermalPattern(NPC npc, byte pattern)
        => ThermalReceivePattern.Invoke(npc.GetGlobalNPC<FairyGlobalNPC>(), new object[] { npc, pattern });

    private static void ThermalPatternAuthority(ThermalFixture fixture)
    {
        GameMain.netMode = NetmodeID.Server;
        NPC authority = fixture.Spawn();
        byte chosen = GetThermalPattern(authority);
        Check(chosen >= 1 && chosen <= 3, "authority chooses a body pattern byte in 1..3");
        for (int i = 0; i < 20; i++)
            Check(GetThermalPattern(authority) == chosen, "repeated authority reads retain pattern, read " + i);
        authority.GetGlobalNPC<FairyGlobalNPC>().SetDefaults(authority);
        authority.netUpdate = false;
        chosen = GetThermalPattern(authority);
        Check(chosen >= 1 && chosen <= 3 && authority.netUpdate,
            "lazy authoritative selection requests synchronization once");
        authority.netUpdate = false;
        Check(GetThermalPattern(authority) == chosen && !authority.netUpdate,
            "reading an already selected pattern does not request another sync");

        GameMain.netMode = NetmodeID.MultiplayerClient;
        NPC client = fixture.Spawn(11);
        client.netUpdate = false;
        for (int i = 0; i < 20; i++)
            Check(GetThermalPattern(client) == 0 && !client.netUpdate,
                "client waits without choosing before pattern sync, read " + i);
        foreach (byte pattern in new byte[] { 1, 2, 3 })
        {
            ReceiveThermalPattern(client, pattern);
            Check(GetThermalPattern(client) == pattern, "client uses received pattern " + pattern);
        }
        ReceiveThermalPattern(client, 255);
        Check(GetThermalPattern(client) == 0, "invalid received pattern stays pending on the client");
        GameMain.netMode = NetmodeID.SinglePlayer;
    }

    private static void ThermalNativeApplications(ThermalFixture fixture)
    {
        foreach (int cold in new[] { fixture.Frost, fixture.Arctic, fixture.Frozen })
        {
            NPC npc = fixture.Spawn();
            FairyGlobalNPC global = npc.GetGlobalNPC<FairyGlobalNPC>();
            byte pattern = GetThermalPattern(npc);
            Console.WriteLine("Thermal native replacement case: cold=" + cold + ", pattern=" + pattern + ".");
            npc.AddBuff(fixture.Burning, 120, quiet: true);
            global.Burning2 = true;
            Check(npc.HasBuff(fixture.Burning) && CharredNPCVisualManager.HasCharredEffect(npc.whoAmI),
                "accepted native Burning2 creates the fire family before cold " + cold);
            npc.AddBuff(cold, 200, quiet: true);
            Check(npc.HasBuff(cold) && !npc.HasBuff(fixture.Burning) && !global.Burning2
                && FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI)
                && !CharredNPCVisualManager.HasCharredEffect(npc.whoAmI),
                "accepted native cold replaces fire and clears its gameplay flag, buff " + cold);
            CharredNPCVisualManager.RefreshCharredEffect(npc.whoAmI);
            Check(!CharredNPCVisualManager.HasCharredEffect(npc.whoAmI),
                "stale fire maintenance cannot resurrect replaced state, cold " + cold);
            npc.AddBuff(cold, 400, quiet: true);
            Check(npc.buffTime[npc.FindBuffIndex(cold)] == 400 && GetThermalPattern(npc) == pattern,
                "native same-buff refresh retains the chosen body pattern, cold " + cold);
            global.Frostburn2 = true;
            int beforeShatter = thermalShatters;
            npc.AddBuff(fixture.Burning, 300, quiet: true);
            Check(npc.HasBuff(fixture.Burning) && !npc.HasBuff(cold) && !global.Frostburn2
                && !FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI)
                && CharredNPCVisualManager.HasCharredEffect(npc.whoAmI),
                "accepted native fire replaces cold and clears its gameplay flag, buff " + cold);
            Check(thermalShatters - beforeShatter == (cold == fixture.Frozen ? 1 : 0),
                "only actual frozen replacement emits one authoritative shatter, buff " + cold);
            FrozenNPCVisualManager.RefreshChilledEffect(npc.whoAmI);
            CharredNPCVisualManager.RefreshCharredEffect(npc.whoAmI);
            Check(!FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI)
                && CharredNPCVisualManager.HasCharredEffect(npc.whoAmI) && GetThermalPattern(npc) == pattern,
                "maintenance cannot resurrect cold or reroll after fire replacement, buff " + cold);
        }

        NPC rejected = fixture.Spawn();
        rejected.AddBuff(fixture.Burning, 120, quiet: true);
        rejected.buffImmune[fixture.Frost] = true;
        rejected.AddBuff(fixture.Frost, 120, quiet: true);
        Check(rejected.HasBuff(fixture.Burning) && !rejected.HasBuff(fixture.Frost)
            && CharredNPCVisualManager.HasCharredEffect(rejected.whoAmI), "immune native cold application preserves fire");
        rejected.buffImmune[fixture.Frost] = false;
        foreach (int type in new[] { BuffID.Poisoned, BuffID.OnFire, BuffID.Bleeding, BuffID.Darkness })
            rejected.AddBuff(type, 90, quiet: true);
        int[] fullBefore = (int[])rejected.buffType.Clone();
        rejected.AddBuff(fixture.Frost, 120, quiet: true);
        Console.WriteLine("Thermal rejected full-slot application: retained=" + string.Join(",", rejected.buffType) +
            ", attempted=" + fixture.Frost + ".");
        Check(rejected.buffType.SequenceEqual(fullBefore) && !rejected.HasBuff(fixture.Frost)
            && CharredNPCVisualManager.HasCharredEffect(rejected.whoAmI),
            "native full-debuff rejection preserves fire and every occupied buff slot");

        NPC chilled = fixture.Spawn();
        FrozenNPCVisualManager.MarkNPCAsChilledLocal(chilled.whoAmI);
        chilled.buffImmune[fixture.Burning] = true;
        chilled.AddBuff(fixture.Burning, 120, quiet: true);
        Check(FrozenNPCVisualManager.HasChilledGoreEffect(chilled.whoAmI)
            && !CharredNPCVisualManager.HasCharredEffect(chilled.whoAmI), "immune native fire application preserves lingering chilled");
        chilled.buffImmune[fixture.Burning] = false;
        chilled.AddBuff(fixture.Burning, 120, quiet: true);
        Check(!FrozenNPCVisualManager.HasChilledGoreEffect(chilled.whoAmI)
            && CharredNPCVisualManager.HasCharredEffect(chilled.whoAmI), "accepted native fire replaces chilled without a cold gameplay buff");

        Array.Clear(chilled.buffType, 0, chilled.buffType.Length);
        Array.Clear(chilled.buffTime, 0, chilled.buffTime.Length);
        FrozenNPCVisualManager.MarkNPCAsChilledLocal(chilled.whoAmI);
        Check(FrozenNPCVisualManager.HasChilledGoreEffect(chilled.whoAmI)
            && !CharredNPCVisualManager.HasCharredEffect(chilled.whoAmI), "new lingering cold replaces lingering fire");
        CharredNPCVisualManager.RefreshCharredEffect(chilled.whoAmI);
        Check(!CharredNPCVisualManager.HasCharredEffect(chilled.whoAmI), "maintenance cannot restore an expired or removed Burning2 buff");

        GameMain.netMode = NetmodeID.MultiplayerClient;
        NPC client = fixture.Spawn();
        client.AddBuff(fixture.Frozen, 100, quiet: true);
        int beforeClientShatter = thermalShatters;
        client.AddBuff(fixture.Burning, 100, quiet: true);
        Check(!client.HasBuff(fixture.Frozen) && client.HasBuff(fixture.Burning)
            && thermalShatters == beforeClientShatter, "client replacement waits for the authoritative shatter relay");
        GameMain.netMode = NetmodeID.SinglePlayer;
    }

    private static byte[] EncodeThermalSnapshot(NPC npc)
    {
        var bits = new BitWriter();
        using var extra = new MemoryStream();
        using (var writer = new BinaryWriter(extra, System.Text.Encoding.UTF8, true))
            npc.GetGlobalNPC<FairyGlobalNPC>().SendExtraAI(npc, bits, writer);
        using var stream = new MemoryStream();
        using var packet = new BinaryWriter(stream);
        bits.Flush(packet);
        packet.Write(extra.ToArray());
        return stream.ToArray();
    }

    private static void ApplyThermalSnapshot(NPC npc, byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        npc.GetGlobalNPC<FairyGlobalNPC>().ReceiveExtraAI(npc, new BitReader(reader), reader);
        Check(reader.BaseStream.Position == reader.BaseStream.Length, "thermal snapshot consumes its complete payload");
    }

    private static void ThermalSnapshotRoundTrips(ThermalFixture fixture)
    {
        NPC source = fixture.Spawn();
        byte pattern = GetThermalPattern(source);
        FrozenNPCVisualManager.SyncFrozenTimer(source.whoAmI, 123);
        byte[] chilled = EncodeThermalSnapshot(source);
        source.AddBuff(fixture.Burning, 321, quiet: true);
        byte[] fire = EncodeThermalSnapshot(source);
        source.AddBuff(fixture.Frozen, 456, quiet: true);
        byte[] frozen = EncodeThermalSnapshot(source);
        Array.Clear(source.buffType, 0, source.buffType.Length);
        Array.Clear(source.buffTime, 0, source.buffTime.Length);
        FrozenNPCVisualManager.UnmarkNPC(source.whoAmI);
        CharredNPCVisualManager.UnmarkNPC(source.whoAmI);
        byte[] clear = EncodeThermalSnapshot(source);

        GameMain.netMode = NetmodeID.MultiplayerClient;
        NPC receiver = fixture.Spawn(11);
        Check(GetThermalPattern(receiver) == 0, "snapshot receiver begins with a pending pattern");
        ApplyThermalSnapshot(receiver, chilled);
        Check(GetThermalPattern(receiver) == pattern
            && FrozenNPCVisualManager.TryGetChilledTimer(receiver.whoAmI, out int timer) && timer == 123
            && !CharredNPCVisualManager.HasCharredEffect(receiver.whoAmI),
            "late-join chilled snapshot restores the chosen pattern and exact lingering timer");
        ApplyThermalSnapshot(receiver, fire);
        Check(GetThermalPattern(receiver) == pattern && receiver.HasBuff(fixture.Burning)
            && receiver.buffTime[receiver.FindBuffIndex(fixture.Burning)] == 321
            && receiver.GetGlobalNPC<FairyGlobalNPC>().Burning2
            && CharredNPCVisualManager.HasCharredEffect(receiver.whoAmI)
            && !FrozenNPCVisualManager.HasChilledGoreEffect(receiver.whoAmI),
            "fire snapshot atomically replaces stale chilled state and preserves the pattern");
        ApplyThermalSnapshot(receiver, frozen);
        Check(GetThermalPattern(receiver) == pattern && receiver.HasBuff(fixture.Frozen)
            && receiver.buffTime[receiver.FindBuffIndex(fixture.Frozen)] == 456
            && !receiver.GetGlobalNPC<FairyGlobalNPC>().Burning2
            && FrozenNPCVisualManager.WasActuallyFrozen(receiver.whoAmI)
            && !CharredNPCVisualManager.HasCharredEffect(receiver.whoAmI),
            "frozen snapshot atomically replaces stale fire state and preserves the pattern");
        ApplyThermalSnapshot(receiver, clear);
        Check(GetThermalPattern(receiver) == pattern && receiver.buffType.All(type => type == 0)
            && !FrozenNPCVisualManager.HasChilledGoreEffect(receiver.whoAmI)
            && !CharredNPCVisualManager.HasCharredEffect(receiver.whoAmI),
            "clear snapshot removes both families without changing the instance pattern");
        GameMain.netMode = NetmodeID.SinglePlayer;
    }

    private static void ThermalDedicatedServerTimer(ThermalFixture fixture)
    {
        bool oldDedicated = GameMain.dedServ;
        int oldMode = GameMain.netMode;
        var manager = new CharredNPCVisualManager();
        int sentPackets = 0;
        MethodInfo sendData = typeof(NetMessage).GetMethod("SendData", All, null,
            new[] { typeof(int), typeof(int), typeof(int), typeof(Terraria.Localization.NetworkText),
                typeof(int), typeof(float), typeof(float), typeof(float), typeof(int), typeof(int), typeof(int) }, null);
        Action<int, int, int, Terraria.Localization.NetworkText, int, float, float, float, int, int, int> recordSend =
            (_, _, _, _, _, _, _, _, _, _, _) => sentPackets++;
        HookEndpointManager.Add(sendData, recordSend);
        try
        {
            GameMain.dedServ = true;
            GameMain.netMode = NetmodeID.Server;
            NPC source = fixture.Spawn(12);
            source.AddBuff(fixture.Burning, 200, quiet: true);
            CharredNPCVisualManager.RestoreCharredState(source.whoAmI, 19);
            manager.PostUpdateEverything();
            Check(CharredNPCVisualManager.TryGetCharredTimer(source.whoAmI, out int held) && held == 0,
                "dedicated server holds an active Burning2 record at full strength");
            Array.Clear(source.buffType, 0, source.buffType.Length);
            Array.Clear(source.buffTime, 0, source.buffTime.Length);
            for (int tick = 0; tick < 37; tick++) manager.PostUpdateEverything();
            Check(CharredNPCVisualManager.TryGetCharredTimer(source.whoAmI, out int aged) && aged == 37,
                "dedicated server ages lingering Charred after Burning2 expires");
            byte pattern = GetThermalPattern(source);
            byte[] lingering = EncodeThermalSnapshot(source);
            CharredNPCVisualManager.RestoreCharredState(source.whoAmI, CharredNPCVisualManager.CharredDurationTicks - 1);
            manager.PostUpdateEverything();
            Check(!CharredNPCVisualManager.HasCharredEffect(source.whoAmI),
                "dedicated server removes lingering Charred at its duration boundary");

            GameMain.dedServ = false;
            GameMain.netMode = NetmodeID.MultiplayerClient;
            NPC receiver = fixture.Spawn(13);
            FrozenNPCVisualManager.MarkNPCAsChilledLocal(receiver.whoAmI);
            receiver.netUpdate = false;
            int packetsBefore = sentPackets, shattersBefore = thermalShatters;
            ApplyThermalSnapshot(receiver, lingering);
            Check(CharredNPCVisualManager.TryGetCharredTimer(receiver.whoAmI, out int restored) && restored == 37
                && !receiver.HasBuff(fixture.Burning) && GetThermalPattern(receiver) == pattern
                && !FrozenNPCVisualManager.HasChilledGoreEffect(receiver.whoAmI),
                "late join restores the exact server-aged Charred timer and selected pattern");
            Check(sentPackets == packetsBefore && !receiver.netUpdate && thermalShatters == shattersBefore,
                "restoring a lingering thermal snapshot sends no transport echo, sync request or shatter");

            Console.WriteLine("Thermal dedicated server: active timer=0, expired-buff timer=37, restored timer=37, echoed packets=" +
                (sentPackets - packetsBefore) + ".");
        }
        finally
        {
            HookEndpointManager.Remove(sendData, recordSend);
            GameMain.dedServ = oldDedicated;
            GameMain.netMode = oldMode;
        }
    }

    private static void ThermalSlotReuse(ThermalFixture fixture)
    {
        NPC old = fixture.Spawn();
        old.AddBuff(fixture.Burning, 100, quiet: true);
        ReceiveThermalPattern(old, 3);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        NPC replacement = fixture.Spawn(old.whoAmI);
        Check((byte)ThermalPattern.GetValue(replacement.GetGlobalNPC<FairyGlobalNPC>()) == 0
            && !CharredNPCVisualManager.HasCharredEffect(replacement.whoAmI)
            && !FrozenNPCVisualManager.HasChilledGoreEffect(replacement.whoAmI),
            "reused NPC slot waits for its own pattern and inherits neither thermal family");
        old.AddBuff(fixture.Frost, 100, quiet: true);
        Check(!FrozenNPCVisualManager.HasChilledGoreEffect(replacement.whoAmI),
            "a stale NPC object's accepted buff cannot mutate its replacement slot");
        GameMain.netMode = NetmodeID.SinglePlayer;
    }
}
