using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static readonly Type PelletAuthority = Authority.Assembly.GetType("SariaMod.Netcode.PsychicPelletAuthority", true);
    private static readonly Type Sources = Authority.Assembly.GetType("SariaMod.Netcode.PsychicPelletSources", true);
    private static readonly Type PelletNetwork = typeof(PsychicFieldNetworking);
    private static object PelletCall(string name, params object[] args) => Call(PelletAuthority, null, name, args);
    private static object Accounts => PelletAuthority.GetField("Accounts", All).GetValue(null);
    private static IDictionary Grants => (IDictionary)PelletAuthority.GetField("grants", All).GetValue(null);
    private static int ExtraCount(int owner = 0) => (int)Call(Accounts.GetType(), Accounts, "ExtraCount", owner);
    private static int GovernedCount => Get<int>(Accounts, "Count");
    private static bool failSpawn;
    private static uint request;

    private static void AttachGlobals(Projectile p)
    {
        var fairy = new FairyProjectile(); Set(fairy, "Index", (ushort)0);
        var source = new PsychicPelletSourceGlobal(); Set(source, "Index", (ushort)1);
        var globals = typeof(Projectile).GetField("globalProjectiles", All); Type entry = globals.FieldType.GetElementType();
        Array instances = Array.CreateInstance(entry, 2);
        instances.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)0, fairy }, null), 0);
        instances.SetValue(Activator.CreateInstance(entry, All, null, new object[] { (ushort)1, source }, null), 1);
        globals.SetValue(p, instances);
    }

    private static void PelletReset()
    {
        Reset(); request = 0; failSpawn = false;
        // Pellet rules run on the projectile path multiplayer uses (single player uses the swarm).
        typeof(PsychicPelletSwarm).GetField("ForceProjectilePellets", All).SetValue(null, true);
        for (int i = 0; i < 3; i++)
        {
            var player = new FairyPlayer();
            typeof(ModPlayer).GetProperty("Entity", All).SetValue(player, GameMain.player[i]);
            typeof(Player).GetField("modPlayers", All).SetValue(GameMain.player[i], new ModPlayer[] { player });
            if (i == 0) Register(player);
            GameMain.player[i].Center = new Vector2(3000, 3000);
        }
    }

    private static Projectile NewSource(bool psychic = false, bool original = false, int owner = 0, int damage = 300)
    {
        ModProjectile mod = original ? new LocatorPellet() : psychic ? new Psychic() : null;
        var p = new Projectile { active = true, owner = owner, identity = nextSlot, whoAmI = nextSlot++,
            type = original ? 992 : psychic ? 993 : 1, damage = damage, originalDamage = damage,
            friendly = true, width = 20, height = 20 };
        if (mod != null)
        {
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
            mod.SetDefaults();
            if (psychic) Set(mod, "sourceDamage", damage);
        }
        AttachGlobals(p); p.Center = new Vector2(3000, 3000); GameMain.projectile[p.whoAmI] = p;
        var tag = p.GetGlobalProjectile<PsychicPelletSourceGlobal>();
        int oldOwner = GameMain.myPlayer; GameMain.myPlayer = owner;
        IEntitySource spawnSource = original ? new EntitySource_Parent(NewSource(psychic: true, owner: owner, damage: damage * 3)) : new EntitySource_Misc("test");
        tag.OnSpawn(p, spawnSource); GameMain.myPlayer = oldOwner;
        return p;
    }

    private static int SpawnPellet(IEntitySource source, Vector2 position, Vector2 velocity, int type,
        int damage, float knockback, int owner, float ai0, float ai1)
    {
        if (failSpawn) return GameMain.maxProjectiles;
        var pellet = new LocatorPellet();
        var p = new Projectile { active = true, owner = owner, identity = nextSlot, whoAmI = nextSlot++,
            type = type, damage = damage, originalDamage = damage, velocity = velocity, knockBack = knockback };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellet, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, pellet);
        pellet.SetDefaults(); AttachGlobals(p); p.Center = position; GameMain.projectile[p.whoAmI] = p;
        pellet.OnSpawn(source); p.GetGlobalProjectile<PsychicPelletSourceGlobal>().OnSpawn(p, source);
        return p.whoAmI;
    }

    private static void Hit(Projectile p, NPC npc, uint? sequence = null)
        => PelletCall("HandleHit", World, Session(p.owner), p.owner, sequence ?? ++request,
            Get<uint>(p.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp"), p.identity, p.type,
            npc.whoAmI, Get<uint>(npc.GetGlobalNPC<FairyGlobalNPC>(), "FrozenLifetime"));

    private static void PelletRules()
    {
        var fairy = new FairyProjectile(); Set(fairy, "Index", (ushort)0); Register(fairy);
        var sourceTag = new PsychicPelletSourceGlobal(); Set(sourceTag, "Index", (ushort)1); Register(sourceTag);
        var template = new LocatorPellet(); typeof(ModProjectile).GetProperty("Entity", All).SetValue(template, new Projectile { type = 992 }); Register(template);
        var psychicTemplate = new Psychic(); typeof(ModProjectile).GetProperty("Entity", All).SetValue(psychicTemplate, new Projectile { type = 993 }); Register(psychicTemplate);
        var staff = new TestingStaff(); typeof(ModItem).GetProperty("Entity", All).SetValue(staff, new Item { type = 990 }); Register(staff);
        MethodInfo native = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> spawn = SpawnPellet;
        HookEndpointManager.Add(native, spawn);
        try
        {
            PelletAttackGroupRules(); PelletAttackGroupJoin(); PelletContributionRules(); PelletSourceRules(); PelletCapacityAndRecovery(); PelletStorageCapacity(); PelletNetworkRules();
            PelletProvenanceAndCleanup(); PelletBatching();
        }
        finally { HookEndpointManager.Remove(native, spawn); }
    }

    // Psychic form attack group rules (the user, 2026-11-01).
    private static void PelletAttackGroupRules()
    {
        int Due(int total, int age) => (int)Call(typeof(PsychicPelletGroup), null, "ShotsDue", total, age);
        int Interval(int total) => (int)Call(typeof(PsychicPelletGroup), null, "GetShotInterval", total);
        int fullVolley = (int)typeof(PsychicPelletGroup).GetProperty("FullVolleyTicks", All).GetValue(null);
        Check(fullVolley == 27, "ten pellets take 27 ticks today (9 gaps of 3)");
        for (int total = 1; total <= 10; total++)
            for (int age = 0; age < 80; age++)
                Check(Due(total, age) == Math.Min(total, age / Interval(total) + 1), $"up to ten pellets keep today's spacing ({total} at {age})");
        for (int total = 11; total <= 26; total++)
        {
            Check(Due(total, fullVolley) == total, $"{total} pellets all leave within the time ten take today");
            for (int age = 0; age <= fullVolley; age++)
            {
                Check(Due(total, age) >= Math.Min(total, age / Interval(10) + 1), $"{total} pellets never fire slower than today's rate");
                Check(age == 0 || Due(total, age) >= Due(total, age - 1), "the schedule never goes backwards");
            }
        }
        int Rings(int total) => (int)Call(typeof(LocatorPellet), null, "OrbitRingCount", total);
        Check(Rings(9) == 3 && Rings(10) == 4 && Rings(16) == 4 && Rings(17) == 6 && Rings(26) == 6, "the atom adds rings at 10 and 17 pellets");
        for (int plane = 0; plane <= 2; plane++)
        {
            float radius = plane == 0 ? 58f : plane == 1 ? 61f : 56f;
            float tilt = plane == 0 ? 0f : plane == 1 ? -MathHelper.Pi / 3f : MathHelper.Pi / 3f;
            Vector2 expected = new Vector2(MathF.Cos(1.3f) * radius, MathF.Sin(1.3f) * 18f).RotatedBy(tilt);
            var pose = (Vector3)Call(typeof(LocatorPellet), null, "OrbitPosition", Vector2.Zero, plane, 1.3f);
            Check(Vector2.Distance(new Vector2(pose.X, pose.Y), expected) < 0.001f, "the original three rings are unchanged");
        }
        int Count(bool upgraded, int hits) => (int)Call(typeof(Psychic), null, "GetPelletCount", upgraded, hits);
        Check(Count(false, 1) == 3 && Count(true, 1) == 5 && Count(false, 1 + 2) == 5 && Count(true, 20) == 10,
            "two barriers around the target count as two more enemies hit, up to ten");
        Type marksType = typeof(PsychicPelletGroup).Assembly.GetType("SariaMod.Items.Strange.PsychicFieldMarks", true);
        object marks = Activator.CreateInstance(marksType, true);
        foreach (var (field, team) in new[] { (1UL, 2), (2UL, 2), (3UL, 4) }) Call(marksType, marks, "Touch", field, team, 100u);
        int Usable(int team) => (int)Call(marksType, marks, "UsableCount", team);
        Check(Usable(2) == 2 && Usable(0) == 3 && Usable(4) == 1, "a Psychic counts only the barriers its team may use");
    }

    // Barrier pellets made for a player whose Saria is in her Psychic form join her
    // attack group (PsychicPelletAuthority.TrySpawnInAttackGroup, commit ad53d31).
    private static void PelletAttackGroupJoin()
    {
        T Spawn<T>(T mod, int type, float ai0 = 0f, bool setDefaults = true) where T : ModProjectile
        {
            var p = new Projectile { active = true, owner = 0, identity = nextSlot, whoAmI = nextSlot++, type = type };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
            if (setDefaults) mod.SetDefaults();
            p.active = true; p.ai[0] = ai0; p.Center = new Vector2(3000, 3000); GameMain.projectile[p.whoAmI] = p;
            return mod;
        }
        LocatorPellet[] BarrierPellets(int form)
        {
            PelletReset(); GameMain.player[0].team = GameMain.player[1].team = 2;
            for (int i = 0; i < 3; i++) NewField(1, new Vector2(3000 + i * 30, 3000));
            NPC zombie = NewNpc(0, new Vector2(3000, 3000), 120);
            var saria = Spawn(new Saria(), 994, setDefaults: false);
            saria.Transform = form;
            Spawn(new PsychicPelletGroup(), 995, saria.Projectile.identity + 1);
            Step(); Hit(NewSource(), zombie);
            return GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet)
                .Select(p => (LocatorPellet)p.ModProjectile).ToArray();
        }
        PsychicPelletGroup Group() => GameMain.projectile.Select(p => p.ModProjectile).OfType<PsychicPelletGroup>().Single();

        LocatorPellet[] free = BarrierPellets(form: 2);
        Check(ExtraCount() == 3 && free.Length == 3 && Get<int>(Group(), "count") == 0
            && free.All(lp => Get<byte>(lp, "psychicPhase") == 0 && lp.Projectile.damage == 60),
            "with Saria in another form barrier pellets stay free with their own damage");

        LocatorPellet[] members = BarrierPellets(form: 0);
        PsychicPelletGroup group = Group();
        int attackDamage = Math.Max(1, SariaCombatExtensions.GetSariaDamage(GameMain.player[0]) / 3);
        Check(attackDamage != 60, "fixture: Saria's attack damage differs from the barrier pellet damage");
        Check(ExtraCount() == 3 && members.Length == 3 && Get<int>(group, "count") == 3
            && Get<int>(group, "NormalCount") == 0 && Get<bool[]>(group, "barrierMade").Take(3).All(made => made),
            "barrier pellets join a Psychic-form Saria's group as barrier members and still count toward the allowance");
        Check(members.All(lp => Get<byte>(lp, "psychicPhase") == 1 && Get<int>(lp, "groupIdentity") == group.Projectile.identity
                && lp.Projectile.damage == attackDamage && lp.Projectile.originalDamage == attackDamage && lp.Projectile.penetrate == -1),
            $"barrier members wait with Saria's attack damage, a third of hers ({attackDamage})");
        Check(members.All(lp => Grants.Values.Cast<object>().Any(g => Get<ulong>(Get<object>(g, "Account"), "Ticket") == Get<ulong>(lp, "PelletTicket")))
                && members.All(lp => !(bool)Call(Sources, null, "Eligible", lp.Projectile)),
            "barrier members keep their pellet accounts and never make more pellets");

        // The authority's acknowledgement, and every client receiving the pellet,
        // installs the account again (LocatorPellet.InstallAccount).
        foreach (int mode in new[] { NetmodeID.MultiplayerClient, NetmodeID.Server })
        {
            GameMain.netMode = mode;
            foreach (LocatorPellet lp in members)
                Call(typeof(LocatorPellet), lp, "InstallAccount", Get<ulong>(lp, "PelletWorld"), Get<object>(lp, "pelletAccount"));
            Check(members.All(lp => Get<byte>(lp, "psychicPhase") == 1 && Get<int>(lp, "groupIdentity") == group.Projectile.identity
                    && lp.Projectile.damage == attackDamage && lp.Projectile.penetrate == -1),
                $"barrier attack pellets keep their state when their account is installed again (netMode {mode})");
        }
        GameMain.netMode = NetmodeID.SinglePlayer;
        Call(typeof(LocatorPellet), free[0], "InstallAccount", Get<ulong>(free[0], "PelletWorld"), Get<object>(free[0], "pelletAccount"));
        Check(Get<byte>(free[0], "psychicPhase") == 0 && free[0].Projectile.damage == 60,
            "installing the account still resets a free barrier pellet to its account");
    }

    private static void PelletContributionRules()
    {
        PelletReset(); GameMain.player[0].team = GameMain.player[1].team = 2;
        for (int i = 0; i < 3; i++) NewField(1, new Vector2(3000 + i * 30, 3000));
        NPC zombie = NewNpc(0, new Vector2(3000, 3000), 100), slime = NewNpc(1, new Vector2(3030, 3000), 101);
        Step(); Projectile source = NewSource(); Hit(source, zombie);
        Check(ExtraCount() == 3, "first zombie hit fills one exact allowance per green field");
        Hit(source, slime); Step(); Hit(source, zombie);
        Check(ExtraCount() == 3, "zombie and slime share player occupied barrier allowances");
        Check(Grants.Values.Cast<object>().All(g => Get<int>(Get<object>(g, "Account"), "Damage") == 60), "ordinary source retains twenty percent damage");
        object first = Grants.Values.Cast<object>().First(); ulong ticket = Get<ulong>(Get<object>(first, "Account"), "Ticket");
        PelletCall("Finish", World, Session(0), ticket, 0, false); Step(); Hit(source, slime);
        Check(ExtraCount() == 3, "ending one pellet reopens exactly one field allowance on either enemy");
        var friend = NewSource(owner: 1); GameMain.myPlayer = 1; Hit(friend, zombie); GameMain.myPlayer = 0;
        Check(ExtraCount(1) == 3 && ExtraCount() == 3, $"each player has independent field allowances (owner0={ExtraCount()}, owner1={ExtraCount(1)})");

        PelletReset();
        for (int i = 0; i < 5; i++) NewField(1, new Vector2(3000 + i * 30, 3000));
        NewField(0, new Vector2(12000, 12000)); NewField(0, new Vector2(15000, 15000));
        zombie = NewNpc(0, new Vector2(3000, 3000), 110); Step(); source = NewSource(psychic: true);
        Check(!source.friendly && !GameMain.player[0].Fairy().PlayerisPsychic, "fixture uses server-like nonfriendly Psychic and current form flag false");
        Hit(source, zombie);
        Check(ExtraCount() == 7, "five marked fields plus two own fields creates seven full-strength extras");
        Check(Grants.Values.Cast<object>().All(g => Get<int>(Get<object>(g, "Account"), "Damage") == 100), "direct Psychic uses normal pellet baseline source damage divided by three");
        for (int i = 0; i < 3; i++) NewField(2, new Vector2(22000 + i * 30, 22000));
        slime = NewNpc(1, new Vector2(22000, 22000), 111); Step(); source = NewSource(psychic: true); source.Center = slime.Center;
        Hit(source, slime); Check(ExtraCount() == 12, "seven existing extras plus the new cluster's three and two bonus fit under fourteen");
        foreach (object field in Fields.Values.Cast<object>().Where(f => Get<int>(f, "Owner") == 0).ToArray())
            Get<Projectile>(field, "Field").active = false;
        Step(); source = NewSource(psychic: true); Hit(source, zombie);
        Check(ExtraCount() == 12, "field loss keeps existing overflow without admitting another extra");
    }

    private static void PelletSourceRules()
    {
        PelletReset(); NewField(0, new Vector2(3000, 3000)); NewField(1, new Vector2(3030, 3000));
        NPC npc = NewNpc(0, new Vector2(3000, 3000), 120); Step();
        var sariaBody = new Projectile { active = true, owner = 0, friendly = true, damage = 300, type = 994 };
        var sariaMod = new Saria();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(sariaMod, sariaBody);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(sariaBody, sariaMod);
        Check(!(bool)Call(Sources, null, "Eligible", sariaBody) && (bool)Call(Sources, null, "Eligible", NewSource()),
            "Saria's contact damage makes no pellets while her shots still do");
        Projectile original = NewSource(original: true, damage: 177);
        Check(Get<bool>(original.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "OriginalPsychicPellet")
            && !Get<bool>(original.ModProjectile, "IsPsychicPellet"), "original provenance exists before InitializePsychic and first native packet");
        Hit(original, npc); Check(ExtraCount() == 3, "original attack pellet triggers two normal extras plus owned-field bonus");
        Check(Grants.Values.Cast<object>().All(g => Get<int>(Get<object>(g, "Account"), "Damage") == 177), "original pellet baseline is not divided again");
        // In single player barrier pellets are swarm records, never projectiles, so they
        // cannot be a hit source at all; a projectile extra must still be refused.
        static Projectile GrantProjectile(object g) => g.GetType().GetField("Projectile", All)?.GetValue(g) as Projectile;
        object extra = Grants.Values.Cast<object>().FirstOrDefault(g => GrantProjectile(g) != null);
        if (extra != null)
            Check(!(bool)Call(Sources, null, "Eligible", GrantProjectile(extra)), "generated extra cannot recursively produce extras");
        else
            Check(Grants.Values.Cast<object>().All(g => Get<int>(g, "SwarmHandle") != 0), "generated extras are swarm records, which never produce extras");
        Hit(original, npc); Check(ExtraCount() == 3, "a new request sequence cannot replay original projectile hit on same NPC lifetime");

        Projectile retired = NewSource(psychic: true); retired.GetGlobalProjectile<PsychicPelletSourceGlobal>().Kill(retired, 10); retired.active = false;
        npc.active = false; Hit(retired, npc);
        Check(ExtraCount() == 4, "retired source and lethal same-incarnation enemy retain legitimate hit eligibility");
        object[] lookup = { 0, Get<uint>(retired.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp"), retired.identity, retired.type, Session(0), null };
        Check((bool)Call(Sources, null, "TryGet", lookup), "recent source exists with copied damage and lifetime");
        for (int i = 0; i < 121; i++) Step();
        Check(!(bool)Call(Sources, null, "TryGet", lookup), "recent source expires after bounded grace period");

        PelletReset(); NewField(1, new Vector2(3000, 3000)); npc = NewNpc(0, new Vector2(3000, 3000), 130); Step();
        Projectile old = NewSource(); uint stamp = Get<uint>(old.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp"), oldSession = Session(0);
        GameMain.player[0] = new Player { whoAmI = 0, active = true };
        uint fresh = Session(0); Check(fresh != oldSession, "source fixture rotates owner connection session");
        Check(!(bool)Call(Sources, null, "TryGet", 0, stamp, old.identity, old.type, fresh, null), "surviving old projectile cannot authorize new connection");
        Projectile newSource = NewSource();
        old.GetGlobalProjectile<PsychicPelletSourceGlobal>().Kill(old, 10);
        Check((bool)Call(Sources, null, "TryGet", 0, Get<uint>(newSource.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp"),
            newSource.identity, newSource.type, fresh, null), "old retirement cannot remove new-session source");
        Call(Sources, null, "Reassign", newSource);
        Check(Get<uint>(newSource.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp") >= 0x80000000u,
            "reflected ownership receives separate authoritative source stamp namespace");
        Check((bool)Call(Sources, null, "TryGet", 0, Get<uint>(newSource.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp"),
            newSource.identity, newSource.type, fresh, null), "reflected source is immediately registered under new ownership");
    }

    private static void PelletCapacityAndRecovery()
    {
        PelletReset(); GameMain.player[0].HeldItem.type = 990;
        PelletCall("HandleStaff", World, Session(0), 0, ++request, new Vector2(3000, 3000), Vector2.UnitX, 100, 0f, 800);
        // Projectile pellets also stop when the native pool is full.
        int staffPellets = GovernedCount;
        Check(staffPellets == 800 && ExtraCount() == 0, $"Testing Staff goes past the natural limit without consuming personal extra allowances (governed {staffPellets})");
        Projectile original = NewSource(original: true);
        Check(original.active && GovernedCount == staffPellets, "original base creation stays independent of governed staff pellets");
        PelletCall("HandleStaff", World, Session(0), 0, ++request, new Vector2(3000, 3000), Vector2.UnitX, 100, 0f, 999);
        Check(GovernedCount > staffPellets && GovernedCount <= 1000, "another staff batch fills the pool but cannot overshoot the staff allowance of 1000");

        PelletReset(); NewField(0, new Vector2(3000, 3000)); NPC npc = NewNpc(0, new Vector2(3000, 3000), 140); Step();
        failSpawn = true; Hit(NewSource(psychic: true), npc);
        Check(GovernedCount == 0 && ExtraCount() == 0, "failed native sentinel spawn releases reservation and field allowance");
        failSpawn = false; Hit(NewSource(psychic: true), npc);
        Check(ExtraCount() == 2, "failed spawn does not block later normal and bonus slots");
        object grant = Grants.Values.Cast<object>().First(); var pellet = (LocatorPellet)Get<Projectile>(grant, "Projectile").ModProjectile;
        ulong ticket = Get<ulong>(Get<object>(grant, "Account"), "Ticket");
        for (int i = 0; i < 45; i++) Step();
        Set(pellet, "ExtraRecalling", true); pellet.Projectile.Center = GameMain.player[0].Center;
        PelletCall("Finish", World, Session(0), ticket, 0, true);
        Check(GameMain.player[0].Fairy().StoredPower == 1 && ExtraCount() == 1, "unspent committed return adds one stored power and releases extra");
        PelletCall("Finish", World, Session(0), ticket, 0, true);
        Check(GameMain.player[0].Fairy().StoredPower == 1, "duplicate return cannot credit twice");
        grant = Grants.Values.Cast<object>().First(); pellet = (LocatorPellet)Get<Projectile>(grant, "Projectile").ModProjectile;
        ticket = Get<ulong>(Get<object>(grant, "Account"), "Ticket");
        Set(pellet, "ExtraRecalling", true); pellet.Projectile.Center = GameMain.player[0].Center;
        PelletCall("MarkSpent", World, Session(0), ticket, 0);
        PelletCall("Finish", World, Session(0), ticket, 0, true);
        Check(GameMain.player[0].Fairy().StoredPower == 1 && ExtraCount() == 0, "spent pellet cannot refund and still releases its allowance");
    }

    private static void PelletStorageCapacity()
    {
        PelletReset();
        Check((int)Call(typeof(PsychicFieldSystem), null, "CountOwnedFields", 0) == 0, "prime empty field cache");
        NewField(0, new Vector2(3000, 3000));
        Check((int)Call(typeof(PsychicFieldSystem), null, "CountOwnedFields", 0) == 1,
            "newly registered field raises storage capacity in the same frame");
        PelletReset();
        var mod = new global::SariaMod.SariaMod();
        GameMain.netMode = NetmodeID.MultiplayerClient;
        foreach (int bank in new[] { 73, 256, 1000, int.MaxValue })
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)20); writer.Write((byte)1); writer.Write((byte)0); writer.Write(0);
            writer.Write((byte)0); writer.Write((byte)0); writer.Write(bank); writer.Flush();
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            mod.HandlePacket(reader, 255);
            Check(GameMain.player[1].Fairy().StoredPower == bank && stream.Position == stream.Length,
                $"production progression packet consumes full Int32 reserve {bank}");
        }
        foreach (var sample in new[] { (0, 49, 50), (0, 50, 50), (1, 59, 60), (1, 60, 60),
            (2, 69, 70), (2, 70, 70), (3, 79, 80), (3, 80, 80), (0, 73, 73) })
        {
            PelletReset();
            NewField(1, new Vector2(3000, 3000));
            for (int i = 0; i < sample.Item1; i++) NewField(0, new Vector2(3000 + i * 100, 3000));
            NPC npc = NewNpc(0, new Vector2(3000, 3000), 145); Step();
            Hit(NewSource(psychic: true), npc);
            object grant = Grants.Values.Cast<object>().First();
            var pellet = (LocatorPellet)Get<Projectile>(grant, "Projectile").ModProjectile;
            ulong ticket = Get<ulong>(Get<object>(grant, "Account"), "Ticket");
            GameMain.player[0].Fairy().StoredPower = sample.Item2;
            for (int i = 0; i < 45; i++) Step();
            Set(pellet, "ExtraRecalling", true); pellet.Projectile.Center = GameMain.player[0].Center;
            PelletCall("Finish", World, Session(0), ticket, 0, true);
            Check(GameMain.player[0].Fairy().StoredPower == sample.Item3,
                $"actual recovery with {sample.Item1} own fields changes reserve {sample.Item2} to {sample.Item3}, friend field adds no capacity");
            PelletCall("Finish", World, Session(0), ticket, 0, true);
            Check(GameMain.player[0].Fairy().StoredPower == sample.Item3, "capacity-limited retirement remains exactly once");
        }
        PelletReset();
        var fields = new[] { NewField(0, new Vector2(3000, 3000)), NewField(0, new Vector2(3300, 3000)),
            NewField(0, new Vector2(3600, 3000)) };
        GameMain.player[0].Fairy().StoredPower = 73; Step();
        foreach (var field in fields) field.Projectile.active = false;
        Step();
        Check((int)Call(typeof(PsychicFieldSystem), null, "CountOwnedFields", 0) == 0 && GameMain.player[0].Fairy().StoredPower == 73,
            "removing all fields immediately reduces addition capacity without deleting existing reserve");
    }

    private static void PelletNetworkRules()
    {
        PelletReset(); NewField(0, new Vector2(3000, 3000)); NPC npc = NewNpc(0, new Vector2(3000, 3000), 150); Step();
        Hit(NewSource(psychic: true), npc);
        object grant = Grants.Values.Cast<object>().First(); var pellet = (LocatorPellet)Get<Projectile>(grant, "Projectile").ModProjectile;
        GameMain.netMode = NetmodeID.MultiplayerClient; Set(pellet, "PelletAcknowledged", false);
        Check(pellet.CanDamage() == false, "unacknowledged governed pellet cannot deal client damage");
        Set(pellet, "PelletAcknowledged", true); Check(pellet.CanDamage() == null, "acknowledged governed pellet uses normal damage behavior");
        var original = NewSource(original: true);
        Check(original.ModProjectile.CanDamage() == null, "base pellet does not acquire governed acknowledgement gate");
        GameMain.netMode = NetmodeID.SinglePlayer;
        byte[] valid;
        using (var stream = new MemoryStream()) { using var writer = new BinaryWriter(stream); pellet.SendExtraAI(writer); valid = stream.ToArray(); }
        GameMain.netMode = NetmodeID.Server;
        ((object[])Authority.GetField("connections", All).GetValue(null))[0] = Netplay.Clients[0]?.Socket;
        Check((bool)AuthorityCall("IsCurrent", World, 0, Get<uint>(pellet, "PelletSession")), "network fixture keeps same connection lifetime across simulated peers");
        using (var reader = new BinaryReader(new MemoryStream(valid))) pellet.ReceiveExtraAI(reader);
        Check(pellet.Projectile.active && Get<bool>(pellet, "IsGoverned"), "owner trajectory packet preserves committed governed identity");
        Set(pellet, "ExtraHit", true); PelletCall("MarkSpent", World, Session(0), Get<ulong>(pellet, "PelletTicket"), 0);
        using (var reader = new BinaryReader(new MemoryStream(valid))) pellet.ReceiveExtraAI(reader);
        Check(Get<bool>(pellet, "ExtraHit"), "older trajectory packet cannot reset authoritative spent state");
        ulong ticket = Get<ulong>(pellet, "PelletTicket"); uint session = Get<uint>(pellet, "PelletSession");
        Check(!(bool)PelletCall("ReceivePellet", pellet, World + 1, session, ticket), "wrong world cannot bind an extra");
        pellet.Projectile.active = true;
        Check(!(bool)PelletCall("ReceivePellet", pellet, World, session + 1, ticket), "wrong session cannot bind an extra");
        pellet.Projectile.active = true;
        Check(!(bool)PelletCall("ReceivePellet", pellet, World, session, ticket + 1000), "unknown ticket cannot bind an extra");
        pellet.Projectile.active = true; pellet.Projectile.owner = 1;
        Check(!(bool)PelletCall("ReceivePellet", pellet, World, Session(1), ticket), "another owner cannot adopt an extra ticket");
        pellet.Projectile.owner = 0; pellet.Projectile.active = true;
        Check((bool)PelletCall("ReceivePellet", pellet, World, session, ticket), "valid ticket remains registered after invalid claims");
        pellet.Projectile.Fairy().TestingStaffDamageOverride = 999999;
        Call(typeof(LocatorPellet), pellet, "UpdateFieldExtra");
        pellet.Projectile.Fairy().PostAI(pellet.Projectile);
        Check(pellet.Projectile.damage == 100, "canonical extra baseline survives existing GlobalProjectile PostAI override");
    }

    private static byte[] SourcePacket(Projectile p)
    {
        var bits = new BitWriter(); using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, System.Text.Encoding.UTF8, true))
            p.GetGlobalProjectile<PsychicPelletSourceGlobal>().SendExtraAI(p, bits, writer);
        using var packet = new MemoryStream(); using var combined = new BinaryWriter(packet);
        bits.Flush(combined); combined.Write(data.ToArray()); return packet.ToArray();
    }

    private static void PelletProvenanceAndCleanup()
    {
        PelletReset(); NewField(1, new Vector2(3000, 3000)); NPC npc = NewNpc(0, new Vector2(3000, 3000), 160); Step();
        Projectile source = NewSource(); Hit(source, npc);
        var histories = (IDictionary)Sources.GetField("histories", All).GetValue(null);
        Check(histories.Count == 1, "accepted ordinary source creates one bounded hit history");
        source.friendly = false; source.damage = 0;
        source.GetGlobalProjectile<PsychicPelletSourceGlobal>().Kill(source, 0);
        Check(histories.Count == 0, "source disabling damage before death removes otherwise orphaned history");

        PelletReset();
        Projectile original = NewSource(original: true, damage: 40000);
        Projectile parent = GameMain.projectile.First(candidate => candidate.active && candidate.ModProjectile is Psychic);
        parent.damage = unchecked((short)120000);
        Check(parent.damage < 0 && parent.originalDamage == 120000, "parent fixture preserves full-width source while native damage truncates");
        byte[] packet = SourcePacket(original);
        var remote = new LocatorPellet();
        var p = new Projectile { type = 992, active = true, owner = 0, identity = original.identity,
            whoAmI = original.whoAmI, damage = unchecked((short)40000) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(remote, p);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, remote);
        remote.SetDefaults(); AttachGlobals(p); GameMain.projectile[p.whoAmI] = p;
        GameMain.netMode = NetmodeID.Server;
        ((object[])Authority.GetField("connections", All).GetValue(null))[0] = Netplay.Clients[0]?.Socket;
        using (var reader = new BinaryReader(new MemoryStream(packet)))
            p.GetGlobalProjectile<PsychicPelletSourceGlobal>().ReceiveExtraAI(p, new BitReader(reader), reader);
        Check(Get<bool>(p.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "OriginalPsychicPellet"), "first phase-zero base packet proves its original Psychic parent");
        Check(Get<int>(p.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "BaselineDamage") == 40000,
            "original baseline derives full-width parent damage despite signed native truncation");
        Check((bool)PelletCall("IsAllowedPellet", remote) && GovernedCount == 0,
            "proven original first packet remains outside governed admission and accounts");
        var unaccounted = new LocatorPellet();
        var raw = new Projectile { type = 992, active = true, owner = 0, identity = nextSlot, whoAmI = nextSlot++ };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(unaccounted, raw);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(raw, unaccounted);
        unaccounted.SetDefaults(); AttachGlobals(raw); GameMain.projectile[raw.whoAmI] = raw;
        Check(!(bool)PelletCall("IsAllowedPellet", unaccounted), "raw non-base pellet cannot bypass governed world admission");
        Call(typeof(LocatorPellet), unaccounted, "UpdateFieldExtra");
        Check(!raw.active && p.active, "raw non-base rejected while original base remains active");

        Call(typeof(LocatorPellet), remote, "InitializePsychic", 0, 0);
        GameMain.myPlayer = 0;
        int refillIndex = SpawnPellet(p.GetSource_FromThis(), p.Center, Vector2.Zero, 992, 40000, 2.5f, 0, 0, 0);
        Projectile refill = GameMain.projectile[refillIndex];
        Check(Get<bool>(refill.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "OriginalPsychicPellet"),
            "stored-power refill inherits original provenance from a waiting original pellet");
        byte[] refillPacket = SourcePacket(refill);
        AttachGlobals(refill); refill.damage = unchecked((short)40000);
        using (var reader = new BinaryReader(new MemoryStream(refillPacket)))
            refill.GetGlobalProjectile<PsychicPelletSourceGlobal>().ReceiveExtraAI(refill, new BitReader(reader), reader);
        Check(Get<bool>(refill.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "OriginalPsychicPellet")
            && Get<int>(refill.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "BaselineDamage") == 40000
            && GovernedCount == 0, "server accepts exact waiting-parent refill with full damage and no extra-pellet admission");
        bool ParentAllowed()
        {
            object[] args = { 0, Get<uint>(p.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "Stamp"), p.identity, Session(0), 0 };
            return (bool)Sources.GetMethod("TryOriginalParent", All).Invoke(null, args);
        }
        Check(ParentAllowed() && !p.friendly, "waiting nonfriendly parent proof is independent of hit eligibility");
        Set(remote, "psychicPhase", (byte)0);
        Check(ParentAllowed(), "proven original first-packet phase zero also proves its later reserve children");
        Set(remote, "psychicPhase", (byte)1);
        p.active = false; Check(!ParentAllowed(), "retired parent cannot prove a reserve refill"); p.active = true;
        Set(remote, "psychicPhase", (byte)2); Check(!ParentAllowed(), "flying original cannot create a waiting-volley refill");
        Set(remote, "psychicPhase", (byte)1);
        Set(p.GetGlobalProjectile<PsychicPelletSourceGlobal>(), "OriginalPsychicPellet", false);
        Check(!ParentAllowed(), "unproven or field-extra parent cannot create base reserve pellets");
    }

    private static void PelletBatching()
    {
        PelletReset(); Projectile source = NewSource(); NPC npc = NewNpc(0, new Vector2(3000, 3000), 170);
        GameMain.netMode = NetmodeID.MultiplayerClient;
        var batches = new System.Collections.Generic.List<byte[]>();
        MethodInfo flushMethod = PelletNetwork.GetMethod("FlushPelletHits", All);
        Action flush = () =>
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            Call(PelletNetwork, null, "WritePelletHits", writer); batches.Add(stream.ToArray());
        };
        HookEndpointManager.Add(flushMethod, flush);
        try
        {
            for (uint i = 1; i <= 129; i++) Call(PelletNetwork, null, "SendPelletHit", source, i, npc);
            Check(batches.Count == 2 && (int)PelletNetwork.GetField("hitBatchCount", All).GetValue(null) == 1,
                "full64 buffers flush without losing the remaining129th hit");
            Call(PelletNetwork, null, "FlushPelletHits");
        }
        finally { HookEndpointManager.Remove(flushMethod, flush); }
        uint expected = 0;
        foreach (byte[] batch in batches)
        {
            using var reader = new BinaryReader(new MemoryStream(batch)); int count = reader.ReadByte();
            Check(batch.Length == 1 + count * 22, "hit batch has exact bounded fixed-width records");
            for (int i = 0; i < count; i++)
            {
                uint sequence = reader.ReadUInt32(), stamp = reader.ReadUInt32(); expected++;
                Check(sequence == expected && stamp == expected, "hit batching retains order and unique request sequence");
                Check(reader.ReadInt32() == source.identity && reader.ReadInt32() == source.type
                    && reader.ReadUInt16() == npc.whoAmI && reader.ReadUInt32() == 170, "batch copies exact source and enemy incarnation");
            }
        }
        Check(expected == 129, "all129 hits survive full and remainder flushes");
        Call(PelletNetwork, null, "FlushPelletHits");
        Check((int)PelletNetwork.GetField("hitBatchCount", All).GetValue(null) == 0, "empty flush safely avoids packet creation");
        Call(PelletNetwork, null, "SendPelletHit", source, 500u, npc); AuthorityCall("Reset", false);
        Check((int)PelletNetwork.GetField("hitBatchCount", All).GetValue(null) == 0, "world reset clears queued hit requests");
    }
}
