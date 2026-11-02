using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria.Audio;
using ReLogic.Utilities;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckPsychicAttack()
    {
        CheckPsychicEnemyMovement();
        var applyPsychicMovement = (Action<NPC>)typeof(Saria).Assembly.GetType("SariaMod.PsychicEnemyMovement", true)
            .GetMethod("Apply", All).CreateDelegate(typeof(Action<NPC>));
        int burstTick = (int)typeof(Psychic).GetField("BurstTick", All).GetRawConstantValue();
        int holdEnd = burstTick - (int)typeof(Psychic).GetField("ImplosionTicks", All).GetRawConstantValue();
        int fadeTicks = (int)(float)typeof(Psychic).GetField("FadeTicks", All).GetRawConstantValue();
        var fairy = NewOwner();
        fairy.LinkCable = false;
        GameMain.myPlayer = 0;
        GameMain.dedServ = true;
        GameMain.netMode = NetmodeID.SinglePlayer;
        int previousScreenWidth = GameMain.screenWidth, previousScreenHeight = GameMain.screenHeight;
        Vector2 previousScreenPosition = GameMain.screenPosition;
        float previousMinimumZoom = GameMain.ForcedMinimumZoom, previousGameZoom = GameMain.GameZoomTarget;
        GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
        GameMain.ForcedMinimumZoom = 1f; GameMain.GameZoomTarget = 1f;
        GameMain.screenPosition = Vector2.Zero;
        foreach (Projectile p in GameMain.projectile) p.active = false;
        foreach (NPC n in GameMain.npc) n.active = false;
        var saria = NewSaria();
        saria.Projectile.whoAmI = 0;
        saria.Projectile.Center = new Vector2(500, 500);
        GameMain.projectile[0] = saria.Projectile;
        foreach (var sample in new[] { (4900, 3900), (2000, 1000), (1500, 1000), (1000, 1000), (700, 700) })
        {
            Set(saria, "MoveTimer", sample.Item1);
            Call(saria, "ExtendCombatWakeTime");
            Check(saria.MoveTimerValue == sample.Item2, "an enemy attack gives one thousand ticks back without raising a fresh timer");
        }
        Set(saria, "MoveTimer", 0);
        var enemy = WithPsychicFieldState(new NPC { active = true, whoAmI = 0, type = 1, width = 40, height = 60,
            life = 10000, lifeMax = 10000, chaseable = true });
        enemy.Center = new Vector2(650, 500);
        GameMain.npc[0] = enemy;
        Set(saria, "HasEnemyAttackTarget", true);
        Set(saria, "MoveTimer", 4900);
        saria.Projectile.SariaAI(0, 0, true, true, false, true, 0, 0, 0, true);
        Check(saria.Projectile.ai[0] == 1 && saria.MoveTimerValue == 3900,
            "starting a permitted enemy attack reduces the sleep counter once");
        saria.Projectile.SariaAI(0, 0, true, true, false, true, 0, 0, 0, true);
        Check(saria.MoveTimerValue == 3900, "an ongoing attack does not repeatedly reduce the timer");
        saria.Projectile.ai[0] = 0;
        saria.Projectile.SariaAI(0, 0, true, true, false, true, 120, 0, 0, true);
        Check(saria.MoveTimerValue == 3900, "a blocked attack does not reduce the timer");
        Set(saria, "HasEnemyAttackTarget", false);
        saria.Projectile.SariaAI(0, 0, true, true, false, true, 0, 0, 0, true);
        Check(saria.MoveTimerValue == 3900, "aiming an attack at an empty manual marker gives no enemy wake credit");
        saria.Projectile.ai[0] = 0; Set(saria, "MoveTimer", 0);
        GameMain.screenPosition = new Vector2(450, 450);
        GameMain.mouseX = 50; GameMain.mouseY = 50;

        T Attach<T>(T mod, int index, int type, Vector2 center) where T : ModProjectile
        {
            var p = new Projectile { active = true, whoAmI = index, identity = 1000 + index,
                type = type, owner = 0, oldPos = new Vector2[100], damage = 60, originalDamage = 60 };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, mod);
            mod.SetDefaults(); p.active = true; p.Center = center;
            GameMain.projectile[index] = p;
            return mod;
        }
        Register(Attach(new LocatorPellet(), 900, 580, Vector2.Zero));
        Register(Attach(new PsychicPelletGroup(), 901, 581, Vector2.Zero));
        Register(Attach(new Psychic(), 902, 582, Vector2.Zero));
        Register(Attach(new LocatorHitVisual(), 904, 583, Vector2.Zero));
        Register(Attach(new PsychicFieldProjectile(), 905, 584, Vector2.Zero));
        Register(Attach(new PsychicHeadEcho(), 906, 585, Vector2.Zero));
        for (int i = 900; i <= 906; i++) GameMain.projectile[i].active = false;
        var curse = new SariaMod.Buffs.SariaCurse2();
        typeof(ModBuff).GetProperty("Type", All).SetValue(curse, 320);
        Register(curse);
        var statRaise = new SariaMod.Buffs.StatRaise();
        var statLower = new SariaMod.Buffs.StatLower();
        typeof(ModBuff).GetProperty("Type", All).SetValue(statRaise, 300);
        typeof(ModBuff).GetProperty("Type", All).SetValue(statLower, 301);
        Register(statRaise); Register(statLower);
        var overcharged = new SariaMod.Buffs.Overcharged();
        typeof(ModBuff).GetProperty("Type", All).SetValue(overcharged, 303); Register(overcharged);

        int next = 1;
        int successfulSpawnsBeforeFailure = -1;
        MethodInfo spawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int),
                typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> make =
            (source, center, velocity, type, damage, knockback, owner, a0, a1) =>
            {
                if (successfulSpawnsBeforeFailure == 0) return GameMain.maxProjectiles;
                if (successfulSpawnsBeforeFailure > 0) successfulSpawnsBeforeFailure--;
                int index = next++;
                ModProjectile mod = type == 580 ? new LocatorPellet() : type == 581 ? new PsychicPelletGroup()
                    : type == 583 ? new LocatorHitVisual() : type == 585 ? new PsychicHeadEcho() : new Psychic();
                Attach(mod, index, type, center);
                mod.Projectile.damage = damage;
                mod.Projectile.originalDamage = 0;
                mod.Projectile.ai[0] = a0; mod.Projectile.ai[1] = a1;
                mod.Projectile.velocity = velocity;
                mod.OnSpawn(source);
                return index;
            };
        MethodInfo kill = typeof(Projectile).GetMethod("Kill", All, null, Type.EmptyTypes, null);
        Action<Projectile> killProjectile = p => { p.ModProjectile?.Kill(p.timeLeft); p.active = false; };
        MethodInfo combatText = typeof(CombatText).GetMethod("NewText", All, null,
            new[] { typeof(Rectangle), typeof(Color), typeof(string), typeof(bool), typeof(bool) }, null);
        Func<Rectangle, Color, string, bool, bool, int> headlessText = (_, _, _, _, _) => GameMain.maxCombatText;
        HookEndpointManager.Add(spawn, make);
        HookEndpointManager.Add(kill, killProjectile);
        HookEndpointManager.Add(combatText, headlessText);
        FieldInfo reapplyHooks = typeof(BuffLoader).GetField("HookReApplyNPC", All);
        object previousReapplyHooks = reapplyHooks.GetValue(null);
        reapplyHooks.SetValue(null, Array.CreateInstance(reapplyHooks.FieldType.GetElementType(), 0));
        try
        {
            var megashark = new Item(); megashark.SetDefaults(ItemID.Megashark);
            Check(megashark.useTime == 7 && megashark.useAnimation == 7
                && (int)typeof(PsychicPelletGroup).GetField("ShotIntervalTicks", All).GetRawConstantValue() == megashark.useTime,
                "small pellet volleys retain the installed game's unmodified Megashark base interval");
            Console.WriteLine($"Native Megashark: useTime={megashark.useTime}, useAnimation={megashark.useAnimation}");
            Type serializer = typeof(TagCompound).Assembly.GetType("Terraria.ModLoader.IO.TagSerializer");
            Type booleanSerializer = serializer.Assembly.GetTypes().Single(type => !type.IsAbstract
                && serializer.IsAssignableFrom(type) && type.BaseType.IsGenericType
                && type.BaseType.GetGenericArguments()[0] == typeof(bool));
            serializer.GetMethod("AddSerializer", All).Invoke(null, new[] { Activator.CreateInstance(booleanSerializer, true) });
            foreach (int value in new[] { 0, 17, 50, 70, 73, 80 })
            {
                fairy.StoredPower = value;
                var saved = new TagCompound(); fairy.SaveData(saved);
                var restored = new SariaMod.FairyPlayer(); restored.LoadData(saved);
                Check(restored.StoredPower == value, "StoredPower survives character save and reload at " + value);
                fairy.StoredPower = 0;
                fairy.LoadData(saved);
                var resummoned = NewSaria();
                Check(Get<int>(resummoned, "PsychicStoredPellets") == value,
                    "a fresh Saria projectile reads the restored character reserve");
            }
            var legacySave = new TagCompound(); fairy.SaveData(legacySave); legacySave.Remove("StoredPower");
            fairy.LoadData(legacySave);
            Check(fairy.StoredPower == 0, "older characters without StoredPower load with zero reserve");
            foreach (int value in new[] { int.MinValue, -1, 51, int.MaxValue })
            {
                legacySave["StoredPower"] = value; fairy.LoadData(legacySave);
                Check(fairy.StoredPower == Math.Max(0, value), "saved StoredPower preserves positive overflow and rejects negatives");
            }
            fairy.StoredPower = 0;
            Call(fairy, "ApplySariaProgressionSnapshot", 0, 0, 0, false, false, false, false, false, 17);
            Check(fairy.StoredPower == 17, "received player progression restores StoredPower without a pellet group");
            Call(fairy, "ApplySariaProgressionSnapshot", 0, 0, 0, false, false, false, false, false, null);
            Check(fairy.StoredPower == 17, "progression callers without a reserve leave existing StoredPower intact");
            using (var reader = new BinaryReader(new MemoryStream(new byte[] { 0, 3, 100, 0, 0, 0, 1, 0, 17, 0, 0, 0 })))
            {
                SariaMod.Diagnostics.LastSentPacketRecord.Begin("StoredPowerFixture");
                SariaMod.Diagnostics.PacketSchema.Replay(20, reader);
                Check(reader.BaseStream.Position == 12 && SariaMod.Diagnostics.LastSentPacketRecord.TotalBytes == 12
                    && SariaMod.Diagnostics.LastSentPacketRecord.Fields[^1].Name == "storedPower"
                    && SariaMod.Diagnostics.LastSentPacketRecord.Fields[^1].Value == "17",
                    "packet inspector consumes the synchronized reserve after the existing progression fields");
            }
            fairy.StoredPower = 0;
            MethodInfo countMethod = typeof(Psychic).GetMethod("GetPelletCount", All);
            for (int hits = 1; hits < 30; hits++)
            {
                Check((int)countMethod.Invoke(null, new object[] { false, hits }) == Math.Min(10, 3 + hits - 1),
                    "base collateral contributes one pellet per additional enemy, capped at ten");
                Check((int)countMethod.Invoke(null, new object[] { true, hits }) == Math.Min(10, 5 + hits - 1),
                    "tier two starts at five without multiplying collateral awards");
            }
            var group = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", saria.Projectile.Center);
            var source = new Projectile { owner = 0, damage = 40, originalDamage = 60, width = 40, height = 60 };
            source.Center = saria.Projectile.Center;
            Set(saria, "PsychicStoredPellets", 50);
            Call(group, "AddBatch", source, 3, new Vector2(40, 60));
            Check(Get<int>(group, "count") == 10 && Get<int>(saria, "PsychicStoredPellets") == 43,
                "a three-pellet batch takes seven of fifty stored pellets and keeps forty-three");
            for (uint tick = 1; tick <= 45; tick++) { Tick(tick); group.AI(); }
            Check(!Get<bool>(group, "hasIncoming"), "the entire incoming formation arrives together");
            var members = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
            TickPsychicPelletDamage(members[0]);
            Console.WriteLine($"Native pellet damage after update: {members[0].damage}, original={members[0].originalDamage}");
            Check(members[0].damage == 20 && members[0].originalDamage == 20,
                "real minion update retains the pellet's one-third source damage");
            Check(members.Length == 10 && members.All(p => p.ModProjectile.CanDamage() == false),
                "all ten waiting pellets are harmless");
            int waitingLife = enemy.life;
            Vector2 waitingCenter = members[0].Center;
            members[0].Center = enemy.Center; members[0].Damage(); members[0].Center = waitingCenter;
            Check(enemy.life == waitingLife, "waiting pellets cannot hurt an overlapping NPC through the native damage path");
            // The atom grows with the group: 3 rings up to 9 pellets, 4 up to 16.
            Check(members.Select(p => Get<int>(p.ModProjectile, "orbitPlane")).OrderBy(x => x).Distinct()
                .SequenceEqual(new[] { 3, 4, 5, 6 }), "ten cursor waiting pellets occupy the four atom rings");
            foreach (var plane in members.GroupBy(p => Get<int>(p.ModProjectile, "orbitPlane")))
            {
                float[] phases = plane.Select(p => Get<float>(p.ModProjectile, "orbitOffset")).OrderBy(x => x).ToArray();
                for (int i = 1; i < phases.Length; i++) Near(phases[i] - phases[i - 1], MathHelper.TwoPi / phases.Length,
                    "cursor pellets retain equal phase spacing within their own plane");
            }
            Check(members.All(p => Get<bool>(p.ModProjectile, "CursorOrbit")
                && Get<Vector2>(p.ModProjectile, "OrbitCenter") == group.Projectile.Center),
                "the atom formation is anchored to the cursor group's center");
            Call(group, "BeginVolley");
            var releaseTicks = new List<int>();
            int previous = Get<int>(group, "count");
            for (int tick = 0; tick < 7; tick++)
            {
                Tick((uint)(100 + tick)); group.AI();
                int current = Get<int>(group, "count");
                if (current < previous) releaseTicks.Add(tick);
                previous = current;
            }
            Check(releaseTicks.SequenceEqual(new[] { 0, 3, 6 }), "ten-pellet groups use a steady three-tick interval");
            Console.WriteLine("Psychic cadence: " + string.Join(",", releaseTicks));
            int beforeSwitch = Get<int>(group, "count");
            fairy.HealBallRightHoldActive = true;
            Tick(200); group.AI();
            Check(Get<bool>(group, "waitingForBatch") && !Get<bool>(group, "firing"), "right hold immediately suspends the volley");
            for (uint tick = 201; tick < 300; tick++) { Tick(tick); group.AI(); }
            Check(Get<int>(group, "count") == beforeSwitch, "waiting for a new batch emits no shots despite elapsed cooldowns");
            Call(group, "AddBatch", source, 5, new Vector2(40, 60));
            Check(Get<int>(group, "count") == 10 && Get<int>(saria, "PsychicStoredPellets") == 45,
                "a partial group only admits free slots and carries excess forward");
            for (uint tick = 301; tick < 350; tick++) { Tick(tick); group.AI(); }
            Check(!Get<bool>(group, "waitingForBatch") && !Get<bool>(group, "firing"),
                "arrival clears the regroup gate but does not fire before another attack starts");
            Call(group, "BeginVolley"); group.AI();
            Check(Get<int>(group, "count") == 9, "the next attack releases exactly one pellet");
            var flying = GameMain.projectile.First(p => p.active && p.ModProjectile is LocatorPellet lp
                && Get<byte>(lp, "psychicPhase") == 2);
            Check(flying.penetrate == -1, "released pellets pierce");
            var flight = (LocatorPellet)flying.ModProjectile;
            flying.Center = enemy.Center;
            TickPsychicPelletDamage(flying);
            // Only a pellet touching an NPC runs the native damage checks (aggressive fast path).
            Check(flying.ModProjectile.CanDamage() == true, "a released pellet touching an enemy can damage");
            int lifeBeforePellet = enemy.life;
            flying.Damage();
            Check(enemy.life < lifeBeforePellet && flying.active && Get<int>(flight, "hitCount") == 1,
                "a released pellet really damages an NPC and remains active for piercing");
            int afterFirstPelletHit = enemy.life;
            flying.Damage();
            Check(enemy.life == afterFirstPelletHit, "piercing cannot repeatedly damage the same NPC while overlapping it");
            var nextVictim = new NPC { whoAmI = 2, type = 1, active = true, life = 1000, lifeMax = 1000,
                width = 20, height = 20, chaseable = true, buffImmune = new bool[512] };
            nextVictim.Center = enemy.Center + new Vector2(100, 0); GameMain.npc[2] = nextVictim;
            // The pellet fast path lists NPCs once per tick; a new enemy counts from the next one.
            Tick(400);
            flying.Center = nextVictim.Center; flying.Damage();
            Check(nextVictim.life < 1000 && flying.active && Get<int>(flight, "hitCount") == 2,
                "the same released pellet damages another enemy through the native piercing path");
            Console.WriteLine($"Native pellet hits: first={lifeBeforePellet - afterFirstPelletHit}, second={1000 - nextVictim.life}, base={flying.damage}");
            nextVictim.active = false;
            using (var pelletBytes = new MemoryStream())
            {
                using (var writer = new BinaryWriter(pelletBytes, System.Text.Encoding.UTF8, true)) flight.SendExtraAI(writer);
                pelletBytes.Position = 0;
                // Placed on a live enemy, since only a touching pellet may damage.
                var remotePellet = Attach(new LocatorPellet(), next++, 580, enemy.Center);
                using (var reader = new BinaryReader(pelletBytes)) remotePellet.ReceiveExtraAI(reader);
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
                remotePellet.Projectile.originalDamage = remotePellet.Projectile.damage = 0;
                TickPsychicPelletDamage(remotePellet.Projectile);
                Check(remotePellet.Projectile.damage == 20 && remotePellet.CanDamage() == true,
                    "synchronized pellet damage survives a remote native update with zero originalDamage");
                remotePellet.Projectile.active = false;
                GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            }
            Set(flight, "hitCount", 1); flying.velocity = new Vector2(40, 0);
            flight.AI();
            Check(flying.velocity.X < 40 && flying.velocity.Y > 0, "a hit preserves momentum with deceleration and gravity");

            // A missed shot is a value only after its return and fade complete.
            var missed = members.Select(p => p.ModProjectile).OfType<LocatorPellet>().First(p => Get<byte>(p, "psychicPhase") == 2 && Get<int>(p, "hitCount") == 0);
            int reserveBefore = Get<int>(saria, "PsychicStoredPellets");
            Call(missed, "BeginRecall"); missed.Projectile.Center = saria.Projectile.Center;
            missed.Projectile.numUpdates = 0;
            for (int i = 0; i < 11; i++) missed.AI();
            Check(Get<int>(saria, "PsychicStoredPellets") == reserveBefore && missed.CanDamage() == false,
                "recall is harmless and does not credit storage before the fade completes");
            missed.AI();
            Check(!missed.Projectile.active && Get<int>(saria, "PsychicStoredPellets") == reserveBefore + 1,
                "the twelfth fade tick converts the pellet to one stored value");
            missed.AI();
            Check(Get<int>(saria, "PsychicStoredPellets") == reserveBefore + 1, "recovery cannot credit the same pellet twice");

            Set(saria, "PsychicStoredPellets", 50);
            var capped = Attach(new LocatorPellet(), next++, 580, saria.Projectile.Center);
            Call(capped, "InitializePsychic", saria.Projectile.identity, group.Projectile.identity);
            Call(capped, "BeginRecall"); capped.Projectile.numUpdates = 0;
            for (int i = 0; i < 12; i++) capped.AI();
            Check(Get<int>(saria, "PsychicStoredPellets") == 50, "stored power never exceeds fifty");

            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true)) group.SendExtraAI(writer);
            bytes.Position = 0;
            var replica = Attach(new PsychicPelletGroup(), next++, 581, group.Projectile.Center);
            replica.Projectile.ai[0] = group.Projectile.ai[0];
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            using (var reader = new BinaryReader(bytes, System.Text.Encoding.UTF8, true)) replica.ReceiveExtraAI(reader);
            Check(Get<int>(replica, "count") == Get<int>(group, "count")
                && new[] { "volleyRemaining", "volleyTotal", "volleyAge", "volleyShots" }
                    .All(field => Get<int>(replica, field) == Get<int>(group, field))
                && Get<bool>(replica, "psychicNext") == Get<bool>(group, "psychicNext")
                && Get<float>(replica, "orbitRotation") == Get<float>(group, "orbitRotation")
                && Get<bool>(replica, "manual") == Get<bool>(group, "manual"), "group state round-trips for multiplayer observers");
            fairy.HealBallRightHoldActive = false;
            Check((Vector2)typeof(PsychicPelletGroup).GetProperty("RecallDestination", All).GetValue(replica) == saria.Projectile.Center,
                "observers use the synchronized manual anchor for returning pellets without local right-hold input");
            fairy.HealBallRightHoldActive = true;
            int beforeRemote = next;
            Call(replica, "AddBatch", source, 5, new Vector2(40, 60));
            Check(next == beforeRemote, "remote observers cannot create duplicate pellets");
            GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;

            MethodInfo findTarget = typeof(Psychic).GetMethod("FindTarget", All);
            var nearerCursor = new NPC { whoAmI = 1, type = 1, active = true, life = 100, lifeMax = 100,
                width = 20, height = 20, chaseable = true };
            nearerCursor.Center = GameMain.MouseWorld;
            GameMain.npc[1] = nearerCursor;
            Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == 1,
                "without a target, nearest to cursor wins");
            fairy.Player.MinionAttackTargetNPC = 0;
            Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == 0,
                "an explicit target overrides proximity to cursor");
            CheckPsychicHeadPreference(fairy.Player);

            MethodInfo acquire = typeof(Psychic).GetMethod("FindTargetAtCastPosition", All);
            Vector2 savedEnemyCenter = enemy.Center, savedOtherCenter = nearerCursor.Center;
            Vector2 aimPoint = new(1000, 800);
            nearerCursor.active = false;
            enemy.Center = aimPoint + new Vector2(130f, 0f);
            Check((int)acquire.Invoke(null, new object[] { aimPoint, 120f, true }) == 0,
                "manual aim catches a small enemy 110 pixels beyond the cursor's edge");
            Check((int)acquire.Invoke(null, new object[] { aimPoint, 42f, false }) == -1,
                "automatic fallback retains its original narrow acquisition footprint");
            enemy.position = aimPoint + new Vector2(120.1f, -30f);
            Check((int)acquire.Invoke(null, new object[] { aimPoint, 120f, true }) == -1,
                "manual assistance has a bounded edge and cannot jump to distant enemies");
            enemy.width = 600; enemy.height = 120; enemy.position = aimPoint - new Vector2(1f, 60f);
            nearerCursor.active = true; nearerCursor.Center = aimPoint - new Vector2(45f, 0f);
            Check((int)acquire.Invoke(null, new object[] { aimPoint, 120f, true }) == 0,
                "aiming directly inside a large enemy beats a smaller enemy with a nearer center");
            enemy.position = aimPoint + new Vector2(90f, -60f);
            Check((int)acquire.Invoke(null, new object[] { aimPoint, 120f, true }) == 1,
                "when neither enemy is under the cursor, the nearest hitbox wins");
            nearerCursor.friendly = true;
            Check((int)acquire.Invoke(null, new object[] { aimPoint, 120f, true }) == 0,
                "manual assistance ignores friendly NPCs");
            nearerCursor.friendly = false;
            enemy.width = 40; enemy.height = 60; enemy.Center = savedEnemyCenter; nearerCursor.Center = savedOtherCenter;

            var body = Attach(new Psychic(), next++, 582, enemy.Center);
            body.Projectile.ai[0] = 1; body.Projectile.ai[1] = saria.Projectile.identity + 1;
            body.Projectile.damage = body.Projectile.originalDamage = 60;
            enemy.velocity = new Vector2(3, 7);
            body.AI();
            applyPsychicMovement(enemy);
            Check(body.Projectile.damage == 40, "Psychic deals four sixths of source damage");
            Check(enemy.velocity.X > 0f && enemy.velocity.X < 3f, "psychic slows sideways movement without reversing it");
            Near(enemy.velocity.Y, 7f, "a weak Psychic cast slows without adding lift");
            Check(body.CanDamage() == false, "formation cannot damage enemies");
            for (int age = 2; age <= holdEnd; age++) body.AI();
            Check(Get<int>(body, "age") == holdEnd && body.CanDamage() == false, "formation and hold remain harmless before the sound-aligned implosion");
            Set(body, "age", burstTick);
            fairy.SariaUpgrade6 = false;
            // CanHitNPC also needs the hitboxes to touch, so the collateral enemy stands inside the cast.
            nearerCursor.Center = enemy.Center + new Vector2(10f, 0f);
            Check(body.CanHitNPC(enemy) == true && body.CanHitNPC(nearerCursor) == true, "base Psychic permits collateral through its existing collision checks");
            fairy.SariaUpgrade6 = true;
            Check(body.CanHitNPC(nearerCursor) == true, "the legacy upgrade bit does not change collateral eligibility");
            nearerCursor.Center = savedOtherCenter;
            enemy.boss = true; enemy.noGravity = true; enemy.velocity = new Vector2(4, 8);
            Tick((uint)GameMain.GameUpdateCount + 1); Set(body, "age", 20); body.AI(); applyPsychicMovement(enemy);
            Check(enemy.velocity.X > 0f && enemy.velocity.X < 4f && enemy.velocity.Y == 8f,
                "flying bosses slow horizontally but receive no added lift");
            enemy.noGravity = false;

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            Set(saria, "PsychicStoredPellets", 0);
            fairy.HealBallRightHoldActive = false;
            group = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", saria.Projectile.Center);
            Call(group, "AddBatch", source, 3, new Vector2(40, 60));
            for (int i = 0; i < 50; i++) group.AI();
            int spawnsBefore = next;
            Call(saria, "BeginPsychicAttack");
            Check(Get<bool>(group, "firing") && next == spawnsBefore,
                "normal release consumes its own attack cycle without casting a second body");
            Check(!(bool)Call(saria, "CanBeginPsychicAttack"), "normal mode waits for its volley to finish");
            fairy.HealBallRightHoldActive = true;
            Call(group, "RefreshControlMode");
            Call(saria, "BeginPsychicAttack");
            Check(!Get<bool>(group, "firing") && next == spawnsBefore + 1
                && GameMain.projectile[next - 1].ModProjectile is Psychic,
                "switching to right hold pauses the volley and casts the batch it must await");
            Check(!(bool)Call(saria, "CanBeginPsychicAttack"), "an unfinished Psychic prevents overlapping cast cycles");

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            group = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", saria.Projectile.Center);
            Call(group, "AddBatch", source, 10, new Vector2(40, 60));
            for (int i = 0; i < 50; i++) group.AI();
            spawnsBefore = next;
            Call(saria, "BeginPsychicAttack");
            Check(Get<bool>(group, "firing") && next == spawnsBefore + 1,
                "right hold starts a new Psychic while releasing even a full ten-pellet group");
            group.AI();
            Call(group, "AddBatch", source, 1, new Vector2(40, 60));
            // Shots fall due on a schedule from the volley start: make the next one due now.
            Set(group, "volleyAge", (int)typeof(PsychicPelletGroup).GetMethod("GetShotInterval", All).Invoke(null, new object[] { 10 })
                * Get<int>(group, "volleyShots"));
            fairy.HealBallRightHoldActive = false;
            enemy.active = nearerCursor.active = false;
            group.AI();
            Check(Get<int>(group, "count") == 10 && Get<bool>(group, "hasIncoming") && Get<int>(group, "noTargetTicks") == 0,
                "target loss pauses firing while a new batch arrives, preserving the full later linger window");
            for (int i = 0; i < 45; i++) group.AI();
            int lingeringCount = Get<int>(group, "count");
            float lingeringRotation = Get<float>(group, "rotation");
            Check(lingeringCount == 10 && Get<int>(saria, "PsychicStoredPellets") == 0,
                "unused pellets keep orbiting instead of immediately returning when targets disappear");
            for (int i = 1; i < 90; i++) group.AI();
            Check(Get<float>(group, "rotation") != lingeringRotation
                && GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet lp && Get<byte>(lp, "psychicPhase") == 1)
                    .All(p => p.ModProjectile.CanDamage() == false),
                "lingering pellets remain harmless and continue rotating");
            enemy.active = true;
            group.AI();
            Check(Get<int>(group, "noTargetTicks") == 0 && Get<int>(group, "count") == lingeringCount - 1,
                "an enemy returning during the linger window lets the existing volley resume");
            enemy.active = false;
            var leftovers = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet lp
                && Get<byte>(lp, "psychicPhase") == 1).ToArray();
            for (int i = 0; i < 179; i++) group.AI();
            Check(Get<int>(group, "count") == leftovers.Length && Get<int>(saria, "PsychicStoredPellets") == 0
                && leftovers.All(p => Get<byte>(p.ModProjectile, "psychicPhase") == 1),
                "leftovers remain visible for a fresh full three-second window after targets disappear again");
            using (var lingerBytes = new MemoryStream())
            {
                using (var writer = new BinaryWriter(lingerBytes, System.Text.Encoding.UTF8, true)) group.SendExtraAI(writer);
                lingerBytes.Position = 0;
                var lingerReplica = Attach(new PsychicPelletGroup(), next++, 581, group.Projectile.Center);
                lingerReplica.Projectile.ai[0] = group.Projectile.ai[0];
                using var reader = new BinaryReader(lingerBytes);
                lingerReplica.ReceiveExtraAI(reader);
                Check(Get<int>(lingerReplica, "noTargetTicks") == 179, "multiplayer snapshots preserve the linger timer");
                lingerReplica.Projectile.active = false;
            }
            group.AI();
            Check(Get<int>(group, "count") == 0 && Get<int>(saria, "PsychicStoredPellets") == 0,
                "only the full linger timeout begins recall, without instantly crediting storage");
            Check(leftovers.All(p => Get<byte>(p.ModProjectile, "psychicPhase") == 3 && p.ModProjectile.CanDamage() == false),
                "every leftover pellet enters harmless recall after lingering");

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            enemy.active = true; enemy.boss = false; enemy.velocity = Vector2.Zero;
            enemy.buffImmune = new bool[512];
            Array.Clear(enemy.buffType, 0, enemy.buffType.Length); Array.Clear(enemy.buffTime, 0, enemy.buffTime.Length);
            fairy.SariaUpgrade5 = fairy.SariaUpgrade6 = false;
            body = Attach(new Psychic(), next++, 582, enemy.Center);
            body.Projectile.ai[0] = 1; body.Projectile.ai[1] = saria.Projectile.identity + 1;
            body.Projectile.originalDamage = 0; body.Projectile.damage = 60;
            body.OnSpawn(body.Projectile.GetSource_FromThis());
            body.AI();
            Check(body.Projectile.damage == 40 && body.Projectile.originalDamage == 60,
                "fresh Psychic preserves source damage when the engine begins with zero originalDamage");
            Set(body, "age", burstTick - 1);
            Console.WriteLine("Psychic integration: invoking the actual engine burst against one NPC.");
            body.AI();
            Check(Get<bool>(body, "primaryHit") && Get<bool>(body, "burstResolved"),
                "the native damage path confirms the main victim before producing pellets");
            group = (PsychicPelletGroup)Call(saria, "FindPsychicGroup");
            Check(group != null && Get<int>(group, "count") == 3,
                "the successful base burst produces exactly three pellets");
            Check(enemy.HasBuff(BuffID.Slow) && enemy.HasBuff(BuffID.Confused) && !enemy.HasBuff(320),
                "a weak actual hit retains Slow and Confused without bypassing its no-lift tier through the hover debuff");
            foreach (var scenario in new[] { (collateral: false, upgraded: false, expected: 6),
                (collateral: true, upgraded: false, expected: 6), (collateral: true, upgraded: true, expected: 10) })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                foreach (NPC n in GameMain.npc) if (n != enemy) n.active = false;
                fairy.SariaUpgrade5 = scenario.upgraded; fairy.SariaUpgrade6 = scenario.collateral;
                int neighbors = scenario.upgraded ? 8 : 3;
                for (int i = 1; i <= neighbors + 1; i++)
                {
                    var neighbor = new NPC { whoAmI = i, type = 1, active = true, life = 1000, lifeMax = 1000,
                        width = 20, height = 20, chaseable = true, buffImmune = new bool[512] };
                    neighbor.Center = enemy.Center + new Vector2(i <= neighbors ? 10f : 300f, 0f);
                    GameMain.npc[i] = neighbor;
                }
                // The lift reads the per-tick NPC grid, which lists new neighbors from the next tick.
                Tick((uint)GameMain.GameUpdateCount + 1);
                body = Attach(new Psychic(), next++, 582, enemy.Center);
                body.Projectile.ai[0] = 1; body.Projectile.ai[1] = saria.Projectile.identity + 1;
                GameMain.npc[1].velocity = new Vector2(3f, 7f);
                body.AI();
                applyPsychicMovement(GameMain.npc[1]);
                Check(GameMain.npc[1].velocity.X > 0f && GameMain.npc[1].velocity.X < 3f
                    && GameMain.npc[1].velocity.Y == 7f,
                    "adjacent enemies use their own max-health ratio and weak casts only slow them: " + GameMain.npc[1].velocity);
                Set(body, "age", burstTick - 1); body.AI();
                group = (PsychicPelletGroup)Call(saria, "FindPsychicGroup");
                Check(group != null && Get<int>(group, "count") == scenario.expected,
                    $"native burst produces {scenario.expected} pellets with collateral={scenario.collateral}, tier2={scenario.upgraded}");
                Check(GameMain.npc[1].life < 1000 && GameMain.npc[neighbors + 1].life == 1000,
                    "base collateral hits adjacent enemies with either legacy flag and retains its original reach");
                int afterBurst = next, afterLife = enemy.life;
                body.AI(); body.AI();
                Check(next == afterBurst && enemy.life == afterLife, "the expanding after-effect cannot hit or produce another batch");
            }
            Console.WriteLine("Psychic storage: base 3 + reserve 50 -> batch 10, reserve 43; regroup retained shots; recovery cap 50.");

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            var marker = Attach(new ZtargetReal(), next++, 584, new Vector2(700, 525));
            var healingPulse = new SariaMod.Buffs.HealpulseBuff();
            typeof(ModBuff).GetProperty("Type", All).SetValue(healingPulse, 302); Register(healingPulse);
            fairy.HealBallRightHoldActive = false;
            saria.Transform = 0; saria.ChannelAttack = 0;
            object[] targeting = { true, true, marker.Projectile.Center, true };
            Call(saria, "SelectPsychicBaseTarget", targeting);
            Check((bool)targeting[1] && (Vector2)targeting[2] == marker.Projectile.Center && (bool)targeting[3],
                "NPC lookup cannot erase the manual Ztarget when there are no enemies");
            saria.Projectile.ai[0] = 0;
            SariaMod.SariaResources.SariaAI(saria.Projectile, 0, 0, true, true, false, true, 0, 0, 0, true, true);
            Check(saria.Projectile.ai[0] == 1, "manual Ztarget starts the base attack without an NPC");
            int beforeManual = next;
            saria.Projectile.ai[0] = 2; saria.Projectile.frame = 43;
            for (int frame = 44; frame <= 48; frame++)
            {
                SariaMod.SariaResources.SariaAttacks(saria.Projectile, 0, 0, 0, true, marker.Projectile.Center);
                if (frame < 48) Check(next == beforeManual, "neutral Psychic waits until attack frame forty-eight");
            }
            Check(next == beforeManual + 1 && GameMain.projectile[next - 1].Center == marker.Projectile.Center,
                "manual Psychic is cast at the actual Ztarget point without an enemy prerequisite");
            body = (Psychic)GameMain.projectile[next - 1].ModProjectile;
            Check(Get<bool>(body, "manualCast"), "the actual manual attack records its mode before the body resolves");
            body.AI();
            Check(body.Projectile.active && Get<bool>(body, "emptyCast") && body.CanDamage() == false,
                "an empty cast remains active and harmless after its first AI tick");
            for (int i = 1; i < holdEnd; i++) body.AI();
            Check(body.Projectile.active && Get<int>(body, "fadeStart") == holdEnd
                && Get<Vector2>(body, "targetSize") == new Vector2(48) && body.Projectile.Center == marker.Projectile.Center,
                "empty Psychic holds at its normal size and chosen position before fading");
            Check((bool)Get<bool>(body, "pelletsResolved") && (PsychicPelletGroup)Call(saria, "FindPsychicGroup") != null,
                "an actual empty manual cast loads a pellet batch when its visual starts fading");
            using (var emptyBytes = new MemoryStream())
            {
                using (var writer = new BinaryWriter(emptyBytes, System.Text.Encoding.UTF8, true)) body.SendExtraAI(writer);
                emptyBytes.Position = 0;
                var emptyReplica = Attach(new Psychic(), next++, 582, body.Projectile.Center);
                using var reader = new BinaryReader(emptyBytes);
                emptyReplica.ReceiveExtraAI(reader);
                Check(Get<bool>(emptyReplica, "emptyCast") && Get<int>(emptyReplica, "fadeStart") == holdEnd
                    && emptyReplica.CanDamage() == false, "empty-cast state and fade timing synchronize to other clients");
                Check(emptyReplica.Projectile.originalDamage == body.Projectile.originalDamage,
                    "Psychic synchronizes its unscaled source damage together with its visual state");
                emptyReplica.Projectile.active = false;
            }
            int beforeFade = next;
            for (int i = 0; i < fadeTicks; i++)
            {
                body.AI();
                if (i == 7) Check(Get<float>(body, "CastSoundVolume") == 0f,
                    "an empty cast fades its sound before the recorded explosion, without cutting its longer visual fade");
            }
            Check(!body.Projectile.active && next == beforeFade && Get<int>(body, "hitCount") == 0,
                "empty manual Psychic expires with no native hit, impact or duplicate pellet batch");

            enemy.active = true; enemy.Center = new Vector2(750, 525);
            body = Attach(new Psychic(), next++, 582, marker.Projectile.Center);
            body.AI();
            Check(!Get<bool>(body, "emptyCast") && body.Projectile.ai[0] == 1 && body.Projectile.Center == enemy.Center,
                "an independent cast detects an enemy intersecting its normal footprint");
            Vector2 lastTargetCenter = body.Projectile.Center, lastTargetSize = Get<Vector2>(body, "targetSize");
            enemy.active = false;
            enemy.Center = marker.Projectile.Center + new Vector2(130f, 0f); enemy.active = true;
            var assistedManual = Attach(new Psychic(), next++, 582, marker.Projectile.Center);
            Call(assistedManual, "SetManualCast"); assistedManual.AI();
            Check(!Get<bool>(assistedManual, "emptyCast") && assistedManual.Projectile.Center == enemy.Center,
                "a real manual cast uses the generous radius and locks its visual to the selected enemy");
            assistedManual.Projectile.active = false; enemy.active = false;
            body.AI();
            Check(body.Projectile.active && !Get<bool>(body, "emptyCast") && Get<bool>(body, "targetLost")
                && Get<int>(body, "fadeStart") == -1 && Get<Vector2>(body, "targetSize") == lastTargetSize
                && body.Projectile.Center == lastTargetCenter,
                "a dead victim leaves the active cast at its last size and position without entering the miss fade");
            using (var detachedState = new MemoryStream())
            {
                using (var writer = new BinaryWriter(detachedState, System.Text.Encoding.UTF8, true)) body.SendExtraAI(writer);
                detachedState.Position = 0;
                var detachedReplica = Attach(new Psychic(), next++, 582, lastTargetCenter);
                using (var reader = new BinaryReader(detachedState)) detachedReplica.ReceiveExtraAI(reader);
                enemy.active = true; enemy.Center += new Vector2(400, 200);
                detachedReplica.AI();
                Check(Get<bool>(detachedReplica, "targetLost") && !Get<bool>(detachedReplica, "emptyCast")
                    && detachedReplica.Projectile.Center == lastTargetCenter,
                    "observers preserve the detached cast and cannot attach it to a reused enemy slot");
                detachedReplica.Projectile.active = false;
            }
            int lifeBeforeDetachedBurst = enemy.life;
            for (int i = Get<int>(body, "age"); i < burstTick + fadeTicks; i++) body.AI();
            Check(Get<bool>(body, "burstResolved") && body.Projectile.Center == lastTargetCenter
                && Get<int>(body, "fadeStart") == -1 && enemy.life == lifeBeforeDetachedBurst,
                "the detached cast completes its normal eruption and fade without following or hitting the reused target");
            enemy.active = true; enemy.Center = marker.Projectile.Center + new Vector2(300, 0);
            var distantCast = Attach(new Psychic(), next++, 582, marker.Projectile.Center);
            distantCast.AI();
            Check(Get<bool>(distantCast, "emptyCast"), "a cast does not jump to a distant enemy outside its footprint");
            enemy.active = false;

            var charge = Attach(new Ztarget2(), next++, 585, new Vector2(850, 500));
            Register(charge); charge.ChannelTimer = 180;
            saria.ChannelTime = 180; saria.ChannelState = 120; saria.IsCharging = 1;
            Call(saria, "HandleChannelRelease", fairy.Player, true);
            Check(saria.ChannelAttack == 1 && saria.Projectile.ai[0] == 1,
                "charged release starts even with an unfinished base Psychic and no enemy");
            Check((bool)Call(saria, "CanBeginPsychicAttack"), "the base volley gate never blocks a charged attack");
            object[] chargeTarget = { false, true, charge.Projectile.Center, true };
            Call(saria, "SelectPsychicBaseTarget", chargeTarget);
            Check((bool)chargeTarget[1] && (Vector2)chargeTarget[2] == charge.Projectile.Center,
                "base target selection leaves charged targeting untouched");
            MethodInfo summon = typeof(PsychicFieldSystem).GetMethod("TrySummonFieldFromCharge", All);
            int fieldReleases = 0;
            Func<Projectile, Projectile, bool> releaseField = (parent, charged) =>
            { if (parent == saria.Projectile && charged == charge.Projectile) fieldReleases++; return true; };
            HookEndpointManager.Add(summon, releaseField);
            try
            {
                saria.Projectile.ai[0] = 2; saria.Projectile.frame = 48;
                SariaMod.SariaResources.SariaAttacks(saria.Projectile, 0, 0, 1, false, charge.Projectile.Center);
                Check(fieldReleases == 1 && saria.CantAttackTimer == 200,
                    "charged frame 49 still releases the charged field without requiring an enemy");
            }
            finally { HookEndpointManager.Remove(summon, releaseField); }
            Console.WriteLine("Psychic regression: empty manual Ztarget, cast footprint, stationary finish after target loss and charged release verified.");
            fairy.Player.inventory[0].type = ItemID.DirtBlock;
            Check((bool)typeof(PsychicPelletGroup).GetMethod("IsManual", All).Invoke(null, new object[] { fairy.Player }),
                "put-away pellet handling does not erase an existing ordinary manual Ztarget");

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            enemy.active = true; enemy.Center = saria.Projectile.Center + new Vector2(150, 0);
            fairy.HealBallRightHoldActive = false;
            fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
            fairy.Player.MinionAttackTargetNPC = -1;
            fairy.StoredPower = 0;
            saria.ChannelAttack = saria.CantAttackTimer = 0;
            source.Center = saria.Projectile.Center;
            group = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
            Call(group, "AddBatch", source, 3, new Vector2(40, 60));
            for (int i = 0; i < 50; i++) group.AI();
            var stowing = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
            Call(group, "BeginVolley"); group.AI();
            Check(stowing.Count(p => Get<byte>(p.ModProjectile, "psychicPhase") == 2) == 1,
                "stow fixture begins with one missed shot and two waiting pellets");
            fairy.Player.inventory[0].type = ItemID.DirtBlock;
            Call(group, "BeginVolley"); group.AI();
            foreach (Projectile p in stowing) { p.numUpdates = 0; p.ModProjectile.AI(); }
            var waitingToStore = stowing.Where(p => Get<byte>(p.ModProjectile, "psychicPhase") == 1).ToArray();
            var alreadyFired = stowing.Single(p => Get<byte>(p.ModProjectile, "psychicPhase") == 2);
            Check(Get<int>(group, "count") == 2 && waitingToStore.Length == 2 && Get<int>(group, "noTargetTicks") == 1
                && waitingToStore.All(p => p.ModProjectile.CanDamage() == false),
                "putting away the Heal Ball pauses firing and keeps harmless pellets in orbit");
            // Only a pellet touching an NPC may damage (aggressive fast path), so test it on the enemy.
            Vector2 firedCenter = alreadyFired.Center;
            alreadyFired.Center = enemy.Center; Tick((uint)GameMain.GameUpdateCount + 1);
            Check(alreadyFired.ModProjectile.CanDamage() == true,
                "putting away the Heal Ball does not interrupt a shot already in flight");
            alreadyFired.Center = firedCenter;
            Check((Vector2)typeof(PsychicPelletGroup).GetProperty("RecallDestination", All).GetValue(group) == saria.Projectile.Center,
                "put-away pellets orbit and eventually return to Saria instead of chasing the cursor");
            float putAwayRotation = Get<float>(group, "rotation");
            for (int i = 1; i < 90; i++) group.AI();
            Check(Get<int>(group, "count") == 2 && Get<float>(group, "rotation") != putAwayRotation && fairy.StoredPower == 0,
                "put-away pellets keep rotating with no early storage even while an enemy remains available");
            fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
            Call(group, "BeginVolley");
            Console.WriteLine($"Resuming stored volley: remaining={Get<int>(group, "volleyRemaining")}, age={Get<int>(group, "volleyAge")}, serial={Get<int>(group, "volleySerial")}");
            for (int i = 0; i < 7; i++) group.AI();
            Check(Get<int>(group, "count") == 1 && Get<int>(group, "noTargetTicks") == 0,
                "re-equipping the Heal Ball resumes the remaining volley at its existing cadence");
            fairy.Player.inventory[0].type = ItemID.DirtBlock;
            group.AI();
            var finalWaiting = waitingToStore.Single(p => Get<byte>(p.ModProjectile, "psychicPhase") == 1);
            for (int i = 1; i < 179; i++) group.AI();
            Check(Get<int>(group, "count") == 1 && Get<int>(group, "noTargetTicks") == 179
                && Get<byte>(finalWaiting.ModProjectile, "psychicPhase") == 1 && fairy.StoredPower == 0,
                "unequipped pellets remain visible until the last tick of their full three-second timeout");
            using (var pausedBytes = new MemoryStream())
            {
                using (var writer = new BinaryWriter(pausedBytes, System.Text.Encoding.UTF8, true)) group.SendExtraAI(writer);
                var pausedReplica = Attach(new PsychicPelletGroup(), next++, 581, group.Projectile.Center);
                pausedReplica.Projectile.ai[0] = group.Projectile.ai[0]; pausedBytes.Position = 0;
                using (var reader = new BinaryReader(pausedBytes)) pausedReplica.ReceiveExtraAI(reader);
                Check(Get<int>(pausedReplica, "noTargetTicks") == 179 && Get<int>(pausedReplica, "count") == 1,
                    "multiplayer snapshots preserve a put-away group's remaining lifetime");
                pausedReplica.Projectile.active = false;
            }
            group.AI();
            Check(Get<int>(group, "count") == 0 && Get<byte>(finalWaiting.ModProjectile, "psychicPhase") == 3
                && fairy.StoredPower == 0, "the full put-away timeout begins recall without instantly crediting storage");
            for (int i = 0; i < 100; i++) if (finalWaiting.active) finalWaiting.ModProjectile.AI();
            Check(fairy.StoredPower == 1 && !finalWaiting.active,
                "the unused pellet credits StoredPower only after returning and fading");
            fairy.StoredPower = 0;
            int beforeStoredBatch = next;
            Call(group, "AddBatch", source, 5, new Vector2(40, 60));
            var delayedBatch = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet lp
                && Get<byte>(lp, "psychicPhase") == 1).ToArray();
            Check(next == beforeStoredBatch + 5 && Get<int>(group, "count") == 5 && fairy.StoredPower == 0,
                "a Psychic finishing while the ball is put away still forms its pellets for their normal lifetime");
            for (int i = 0; i < 60; i++) group.AI();
            Check(Get<int>(group, "count") == 5 && !Get<bool>(group, "hasIncoming") && fairy.StoredPower == 0,
                "unequipped incoming pellets finish forming before their storage timeout runs");
            for (int i = 0; i < 240 && Get<int>(group, "noTargetTicks") < 179; i++) group.AI();
            Check(Get<int>(group, "noTargetTicks") == 179, "put-away batch reaches its final waiting tick within a bounded test");
            group.AI();
            for (int i = 0; i < 100; i++) foreach (Projectile p in delayedBatch) if (p.active) { p.numUpdates = 0; p.ModProjectile.AI(); }
            Check(fairy.StoredPower == 5, "a batch created while unequipped stores after its orbit and fade");
            fairy.StoredPower = 49;
            Call(group, "AddBatch", source, 5, new Vector2(40, 60));
            var cappedBatch = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet lp
                && Get<byte>(lp, "psychicPhase") == 1).ToArray();
            for (int i = 0; i < 60; i++) group.AI();
            for (int i = 0; i < 240 && Get<int>(group, "noTargetTicks") < 179; i++) group.AI();
            Check(Get<int>(group, "noTargetTicks") == 179, "put-away batch reaches its final waiting tick within a bounded test");
            group.AI();
            for (int i = 0; i < 100; i++) foreach (Projectile p in cappedBatch) if (p.active) { p.numUpdates = 0; p.ModProjectile.AI(); }
            Check(fairy.StoredPower == 50, "delayed put-away storage retains the fifty-pellet reserve cap");

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            fairy.StoredPower = 0; fairy.LinkCable = true; fairy.HealBallRightHoldActive = true;
            GameMain.screenPosition = new Vector2(400, 300); GameMain.mouseX = 600; GameMain.mouseY = 100;
            nearerCursor.active = true; nearerCursor.Center = GameMain.MouseWorld;
            fairy.Player.MinionAttackTargetNPC = 1;
            group = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
            Call(group, "AddBatch", source, 3, new Vector2(40, 60));
            for (int i = 0; i < 60; i++) group.AI();
            Check(Get<int>(group, "count") == 3 && fairy.StoredPower == 0 && !Get<bool>(group, "hasIncoming"),
                "LinkCable keeps its pellet group available even without the Heal Ball");
            Check(!Get<bool>(group, "manual"), "stale right-hold input cannot put an unattended LinkCable group in manual mode");
            Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == 0,
                "unattended LinkCable selects the closest enemy to Saria instead of the cursor or an old minion target");
            saria.Projectile.Center += new Vector2(70, 40); group.AI();
            var cableMembers = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
            float maximumWaitingRadius = cableMembers.Max(p => Vector2.Distance(p.Center, saria.Projectile.Center));
            Check(group.Projectile.Center == saria.Projectile.Center
                && cableMembers.All(p => Get<bool>(p.ModProjectile, "orbitAssigned")
                    && Get<Vector2>(p.ModProjectile, "orbitMotionOffset").Length() <= 6.001f)
                && maximumWaitingRadius <= 69f,
                $"LinkCable's orbit center follows Saria exactly while its heads react within the small motion margin (radius {maximumWaitingRadius:F2})");
            float[] savedOrbitOffsets = cableMembers.Select(p => Get<float>(p.ModProjectile, "orbitOffset")).ToArray();
            using (var orbitBytes = new MemoryStream())
            {
                var localOrbitPellet = (LocatorPellet)cableMembers[1].ModProjectile;
                using (var writer = new BinaryWriter(orbitBytes, System.Text.Encoding.UTF8, true)) localOrbitPellet.SendExtraAI(writer);
                orbitBytes.Position = 0;
                var remoteOrbitPellet = Attach(new LocatorPellet(), next++, 580, localOrbitPellet.Projectile.Center);
                using (var reader = new BinaryReader(orbitBytes)) remoteOrbitPellet.ReceiveExtraAI(reader);
                Check(Get<bool>(remoteOrbitPellet, "orbitAssigned")
                    && Get<int>(remoteOrbitPellet, "orbitPlane") == Get<int>(localOrbitPellet, "orbitPlane")
                    && Get<float>(remoteOrbitPellet, "orbitOffset") == savedOrbitOffsets[1],
                    "observers receive the assigned orbit slot even after the group count changes");
                remoteOrbitPellet.Projectile.active = false;
            }
            Call(group, "BeginVolley"); group.AI();
            for (int i = 0; i < cableMembers.Length; i++)
                if (Get<byte>(cableMembers[i].ModProjectile, "psychicPhase") == 1)
                    Check(Get<float>(cableMembers[i].ModProjectile, "orbitOffset") == savedOrbitOffsets[i],
                        "remaining pellets retain their orbit slots when a neighbor fires");
            var automaticShot = cableMembers.Single(p => Get<byte>(p.ModProjectile, "psychicPhase") == 2);
            Check(Vector2.Distance(Get<Vector2>(automaticShot.ModProjectile, "flightDirection"),
                (enemy.Center - automaticShot.Center).SafeNormalize(Vector2.UnitX)) < 0.001f,
                "unattended LinkCable fires at the nearest enemy");

            var bloodmoon = new SariaMod.Buffs.BloodmoonBuff();
            typeof(ModBuff).GetProperty("Type", All).SetValue(bloodmoon, 321); Register(bloodmoon);
            var eclipse = new SariaMod.Buffs.EclipseBuff();
            typeof(ModBuff).GetProperty("Type", All).SetValue(eclipse, 322); Register(eclipse);
            fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
            fairy.HealBallRightHoldActive = false;
            Check(Get<bool>(fairy, "LinkCableControlActive"), "holding the Heal Ball enables the existing play-as-Saria control mode");
            saria.Projectile.Center += new Vector2(90, 70); group.AI();
            Check(group.Projectile.Center == saria.Projectile.Center, "directly controlled Saria keeps the same centered pellet orbit");
            Call(group, "BeginVolley");
            for (int i = 0; i < 7; i++) group.AI();
            var controlledShot = cableMembers.Single(p => Get<byte>(p.ModProjectile, "psychicPhase") == 2 && p != automaticShot);
            Check(Vector2.Distance(Get<Vector2>(controlledShot.ModProjectile, "flightDirection"),
                (GameMain.MouseWorld - controlledShot.Center).SafeNormalize(Vector2.UnitX)) < 0.001f,
                "playing as Saria aims the pellet at the cursor without requiring right hold");
            using (var cableBytes = new MemoryStream())
            {
                using (var writer = new BinaryWriter(cableBytes, System.Text.Encoding.UTF8, true)) group.SendExtraAI(writer);
                var cableReplica = Attach(new PsychicPelletGroup(), next++, 581, Vector2.Zero);
                cableReplica.Projectile.ai[0] = group.Projectile.ai[0];
                cableBytes.Position = 0;
                using (var reader = new BinaryReader(cableBytes)) cableReplica.ReceiveExtraAI(reader);
                GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
                cableReplica.AI();
                Check(cableReplica.Projectile.Center == saria.Projectile.Center,
                    "observers anchor LinkCable pellets to the owning Saria without reading their own cursor");
                cableReplica.Projectile.active = false;
                GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
            }
            fairy.LinkCable = false;
            Check((Vector2)typeof(PsychicPelletGroup).GetMethod("GetDestination", All)
                .Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == GameMain.MouseWorld,
                "returning to ordinary summon control restores the cursor-centered group");
            Console.WriteLine("Psychic modes: put-away recovery, unattended LinkCable nearest-enemy shots, direct Saria cursor shots and observer anchoring verified.");

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            fairy.LinkCable = true; fairy.HealBallRightHoldActive = false; fairy.StoredPower = 0;
            fairy.Player.inventory[0].type = ItemID.DirtBlock;
            enemy.active = true; source.Center = saria.Projectile.Center;
            var automaticReserveGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
            Call(automaticReserveGroup, "AddBatch", source, 3, new Vector2(40, 60));
            for (int i = 0; i < 60; i++) automaticReserveGroup.AI();
            fairy.StoredPower = 50;
            Call(saria, "BeginPsychicAttack");
            Check(Get<int>(automaticReserveGroup, "count") == 10 && fairy.StoredPower == 43,
                "automatic Link Cable fills a ready three-pellet volley from reserves gained after its initial cast");
            Check(!Get<bool>(automaticReserveGroup, "hasIncoming") && Get<bool>(automaticReserveGroup, "firing"),
                "reserve refill preserves the scheduled release without another gathering delay");
            automaticReserveGroup.AI();
            Check(Get<int>(automaticReserveGroup, "count") == 9 && fairy.StoredPower == 43,
                "automatic reserve refill launches immediately and charges the bank only once");
            Call(automaticReserveGroup, "BeginVolley");
            Check(fairy.StoredPower == 43, "calling release during an active volley cannot spend twice");
            foreach (int allowed in new[] { 0, 2, 7, -1, -2 })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.StoredPower = 0;
                var refillGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(refillGroup, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) refillGroup.AI();
                fairy.StoredPower = 50;
                var ready = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
                if (allowed == -1) ready[0].active = false;
                if (allowed == -2) foreach (Projectile p in ready) p.active = false;
                int before = next;
                successfulSpawnsBeforeFailure = allowed >= 0 ? allowed : -1;
                GameMain.myPlayer = 1; Call(refillGroup, "BeginVolley"); GameMain.myPlayer = 0;
                Check(next == before && fairy.StoredPower == 50, "observer cannot create or spend automatic reserve pellets");
                Call(refillGroup, "BeginVolley");
                int expected = allowed == -1 ? 8 : allowed == -2 ? 0 : allowed;
                Check(next - before == expected && fairy.StoredPower == 50 - expected,
                    "automatic reserve refill charges only successful live replacements, scenario=" + allowed);
                Check(GameMain.projectile.Skip(before).Take(next - before).All(p => p.damage == ready[0].damage),
                    "reserve refills retain their parent's full original pellet damage");
                successfulSpawnsBeforeFailure = -1;
            }

            foreach (bool controlling in new[] { false, true })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.LinkCable = true; fairy.HealBallRightHoldActive = false; fairy.StoredPower = 0;
                fairy.Player.inventory[0].type = controlling ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
                enemy.active = true; source.Center = saria.Projectile.Center;
                var idleGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(idleGroup, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) idleGroup.AI();
                var idlePellets = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
                Check(Get<int>(idleGroup, "count") == 3 && Get<int>(idleGroup, "noTargetTicks") > 0,
                    "idle LinkCable counts its wait even with a nearby enemy, controlled=" + controlling);
                for (int i = 0; i < 240 && Get<int>(idleGroup, "noTargetTicks") < 179; i++) idleGroup.AI();
                Check(Get<int>(idleGroup, "noTargetTicks") == 179 && Get<int>(idleGroup, "count") == 3,
                    "idle LinkCable preserves the full wait before absorption");
                idleGroup.AI();
                Check(Get<int>(idleGroup, "count") == 0 && idlePellets.All(p => Get<byte>(p.ModProjectile, "psychicPhase") == 3),
                    "idle LinkCable recalls its pellets without another attack");
                for (int i = 0; i < 100; i++) foreach (Projectile p in idlePellets) if (p.active) { p.numUpdates = 0; p.ModProjectile.AI(); }
                Check(fairy.StoredPower == 3, "idle LinkCable completes absorption into StoredPower");
            }

            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.LinkCable = false; fairy.HealBallRightHoldActive = false; fairy.StoredPower = 0;
                fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                enemy.active = true; source.Center = saria.Projectile.Center;
                var formGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(formGroup, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) formGroup.AI();
                var formPellets = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
                Check(Get<int>(formGroup, "count") == 3 && formGroup.Projectile.active,
                    "attack pellets wait in the group while Saria is in her Psychic form");
                int savedForm = saria.Transform;
                try
                {
                    saria.Transform = 2;
                    formGroup.AI();
                    Check(!formGroup.Projectile.active && Get<int>(formGroup, "count") == 0
                        && formPellets.All(p => Get<byte>(p.ModProjectile, "psychicPhase") == 3),
                        "in another form the waiting attack pellets leave and their group closes");
                    for (int i = 0; i < 100; i++) foreach (Projectile p in formPellets) if (p.active) { p.numUpdates = 0; p.ModProjectile.AI(); }
                    Check(formPellets.All(p => !p.active) && fairy.StoredPower == 3,
                        "the attack pellets fade out and return as stored power for her next Psychic form");
                }
                finally { saria.Transform = savedForm; }
            }

            foreach (int reserve in new[] { 0, 2, 8, 15, 50, 73, int.MaxValue })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                foreach (NPC npc in GameMain.npc) npc.active = false;
                fairy.LinkCable = false; fairy.HealBallRightHoldActive = true; fairy.StoredPower = reserve;
                fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                var retryBody = Attach(new Psychic(), next++, 582, saria.Projectile.Center + new Vector2(200, 0));
                retryBody.Projectile.ai[1] = saria.Projectile.identity + 1;
                Call(retryBody, "SetManualCast");
                for (int i = 0; i < holdEnd; i++) retryBody.AI();
                var retryGroup = (PsychicPelletGroup)Call(saria, "FindPsychicGroup");
                int expected = Math.Min(10, Math.Max(3, reserve));
                Check(retryGroup != null && Get<int>(retryGroup, "count") == expected
                    && fairy.StoredPower == Math.Max(0, reserve - expected),
                    "empty manual cast uses reserve first and guarantees three pellets, reserve=" + reserve);
                Check(retryBody.CanDamage() == false && Get<int>(retryBody, "hitCount") == 0,
                    "loading a manual miss does not create impact damage");
                int afterRetry = next;
                for (int i = 0; i < 20; i++) retryBody.AI();
                Check(next == afterRetry, "manual miss cannot issue its reserve batch twice");
                for (int i = 0; i < 70; i++) retryGroup.AI();
                Call(retryGroup, "BeginVolley"); retryGroup.AI();
                Check(Get<int>(retryGroup, "count") == expected - 1
                    && GameMain.projectile.Any(p => p.active && p.ModProjectile is LocatorPellet lp
                        && Get<byte>(lp, "psychicPhase") == 2 && p.friendly),
                    "reloaded manual pellets fire armed at the cursor even with no enemy present");
            }

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            fairy.StoredPower = 0; fairy.HealBallRightHoldActive = true;
            var overflowGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
            Call(overflowGroup, "AddBatch", source, 5, new Vector2(40, 60));
            fairy.StoredPower = int.MaxValue;
            var overflowBody = Attach(new Psychic(), next++, 582, source.Center);
            overflowBody.Projectile.ai[1] = saria.Projectile.identity + 1;
            Call(overflowBody, "SetManualCast"); Call(overflowBody, "ResolveManualMiss");
            Check(Get<int>(overflowGroup, "count") == 10 && fairy.StoredPower == int.MaxValue - 5,
                "manual miss with five waiting and full Int32 overflow spends five reserves without integer wraparound");
            foreach (int successes in new[] { 0, 2, 5 })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.StoredPower = 73;
                var failedGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                successfulSpawnsBeforeFailure = successes;
                Call(failedGroup, "AddBatch", source, 3, new Vector2(40, 60));
                successfulSpawnsBeforeFailure = -1;
                Check(Get<int>(failedGroup, "count") == successes && fairy.StoredPower == 73 - Math.Max(0, successes - 3),
                    "native failed allocation refunds only unspawned reserve with " + successes + " successful pellets");
            }
            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            fairy.StoredPower = 0; fairy.HealBallRightHoldActive = false;
            GameMain.screenPosition = new Vector2(450, 450); GameMain.mouseX = GameMain.mouseY = 50;
            source.Center = saria.Projectile.Center + new Vector2(800, 0);
            var movingGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
            Call(movingGroup, "AddBatch", source, 3, new Vector2(40, 60));
            for (int i = 0; i < 80; i++) { GameMain.mouseX += 80; movingGroup.AI(); }
            var movingPellets = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
            Check(!Get<bool>(movingGroup, "hasIncoming") && Get<bool>(movingGroup, "ReadyToRelease")
                && Vector2.Distance(movingGroup.Projectile.Center, GameMain.MouseWorld) < 1f,
                "incoming pellets finish gathering while the cursor moves faster than the old chase speed");
            Check(movingPellets.Length == 3 && movingPellets.Select(p => p.Center).Distinct().Count() == 3
                && movingPellets.Select(p => Get<int>(p.ModProjectile, "orbitPlane")).Distinct().Count() == 3
                && movingPellets.All(p => Get<bool>(p.ModProjectile, "CursorOrbit")
                    && Get<bool>(p.ModProjectile, "orbitAssigned")
                    && Get<Vector2>(p.ModProjectile, "OrbitCenter") == movingGroup.Projectile.Center
                    && Vector2.Distance(p.Center, movingGroup.Projectile.Center) <= 62f),
                "a moving cursor carries all three atom planes without bunching pellets into one ball");
            var movingRecall = (LocatorPellet)movingPellets[0].ModProjectile;
            Call(movingRecall, "BeginRecall");
            movingRecall.Projectile.Center = GameMain.MouseWorld + new Vector2(600, 0);
            for (int i = 0; i < 90 && movingRecall.Projectile.active; i++)
            { GameMain.mouseX += 80; movingRecall.Projectile.numUpdates = 0; movingRecall.AI(); }
            Check(!movingRecall.Projectile.active && fairy.StoredPower == 1,
                "recall catches and absorbs into a continuously moving cursor");

            foreach (int aimDistance in new[] { 0, 100, 300, 1800, 3800, 6000 })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.StoredPower = 0; fairy.HealBallRightHoldActive = aimDistance != 300;
                enemy.active = true; enemy.Center = saria.Projectile.Center + new Vector2(300, 0);
                source.Center = saria.Projectile.Center;
                GameMain.screenPosition = Vector2.Zero;
                GameMain.mouseX = (int)source.Center.X + aimDistance; GameMain.mouseY = (int)source.Center.Y;
                var missGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(missGroup, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) missGroup.AI();
                // Exercise projectile travel independently of the new activation boundary.
                var missedShot = GameMain.projectile.Select(p => p.ModProjectile).OfType<LocatorPellet>()
                    .First(lp => lp.Projectile.active && Get<byte>(lp, "psychicPhase") == 1);
                Call(missedShot, "LaunchPsychic", aimDistance != 300);
                Vector2 launchedAt = missedShot.Projectile.Center;
                Vector2 shotAim = aimDistance == 300 ? enemy.Center : GameMain.MouseWorld;
                float aimedDistance = Math.Min(4000f, Vector2.Distance(launchedAt, shotAim));
                float expectedTravel = Math.Max(1200f, aimedDistance + 800f);
                bool passedOldReturnPoint = false;
                for (int i = 0; i < 125 && Get<byte>(missedShot, "psychicPhase") == 2; i++)
                {
                    missedShot.AI();
                    if (Get<byte>(missedShot, "psychicPhase") == 2)
                    {
                        missedShot.Projectile.Center += missedShot.Projectile.velocity;
                        if (Vector2.Distance(launchedAt, missedShot.Projectile.Center) > aimedDistance + 160f)
                            passedOldReturnPoint = true;
                    }
                }
                float travelled = Vector2.Distance(launchedAt, missedShot.Projectile.Center);
                Check(passedOldReturnPoint, "missed pellets keep flying beyond the old early turnaround, aim=" + aimDistance);
                Check(Get<byte>(missedShot, "psychicPhase") == 3 && missedShot.CanDamage() == false
                    && travelled >= expectedTravel - 70f && travelled <= expectedTravel + 1f,
                    "misses travel at least 1200 pixels or 800 beyond the bounded aim before recall, aim=" + aimDistance);
                using (var flightBytes = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(flightBytes, System.Text.Encoding.UTF8, true)) missedShot.SendExtraAI(writer);
                    var flightReplica = Attach(new LocatorPellet(), next++, 580, missedShot.Projectile.Center);
                    flightBytes.Position = 0;
                    using (var reader = new BinaryReader(flightBytes)) flightReplica.ReceiveExtraAI(reader);
                    Near(Get<float>(flightReplica, "flightDistanceLimit"), Get<float>(missedShot, "flightDistanceLimit"),
                        "miss distance limit round-trips for observers");
                    flightReplica.Projectile.active = false;
                }
                for (int i = 0; i < 120 && missedShot.Projectile.active; i++)
                { missGroup.AI(); missedShot.Projectile.numUpdates = 0; missedShot.AI(); }
                Check(!missedShot.Projectile.active && fairy.StoredPower == 1,
                    "the recovered missed shot returns to the stored count");
            }
            fairy.LinkCable = false; fairy.HealBallRightHoldActive = false;
            GameMain.mouseX = (int)saria.Projectile.Center.X + 300; GameMain.mouseY = (int)saria.Projectile.Center.Y;
            Console.WriteLine("Psychic lifecycle: idle LinkCable absorption, manual miss reloads, moving-cursor grouping/recall and bounded misses verified.");

            foreach (int size in new[] { 3, 5, 10 })
            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.LinkCable = false; fairy.HealBallRightHoldActive = true; fairy.StoredPower = 0;
                fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                source.Center = saria.Projectile.Center;
                var volley = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(volley, "AddBatch", source, size, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) volley.AI();
                var original = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet).ToArray();
                Call(volley, "BeginVolley");
                int interval = size == 3 ? 7 : size == 5 ? 5 : 3;
                int lastShot = (size - 1) * interval;
                LocatorPellet earlyReturn = null;
                for (int tick = 0; tick <= lastShot; tick++)
                {
                    Tick((uint)(1000 + tick)); volley.AI();
                    int released = original.Count(p => Get<byte>(p.ModProjectile, "psychicPhase") != 1);
                    Check(released == Math.Min(size, 1 + tick / interval),
                        "fixed volley cadence for " + size + " pellets at tick " + tick);
                    if (size == 10 && tick == 0)
                    {
                        earlyReturn = (LocatorPellet)original.First(p => Get<byte>(p.ModProjectile, "psychicPhase") == 2).ModProjectile;
                        Call(earlyReturn, "BeginRecall"); earlyReturn.Projectile.Center = saria.Projectile.Center;
                    }
                    if (earlyReturn != null)
                    {
                        earlyReturn.Projectile.numUpdates = 0; earlyReturn.AI();
                        Check(fairy.StoredPower == 0 && earlyReturn.CanDamage() == false,
                            "early return stays harmless and uncredited while its own volley fires at tick " + tick);
                    }
                    if (size == 10 && tick == 6)
                    {
                        Call(volley, "AddBatch", source, 3, new Vector2(40, 60));
                        int before = next;
                        Check(!(bool)Call(saria, "CanBeginPsychicAttack"), "a firing volley cannot start a second attack cycle");
                        Call(saria, "BeginPsychicAttack");
                        Check(next == before, "a repeated attack call cannot add another cast during a volley");
                    }
                }
                Check(lastShot <= 27 && !Get<bool>(volley, "firing"), "all " + size + " pellets finish within 27 ticks");
                if (size == 10)
                {
                    var queued = GameMain.projectile.Where(p => p.active && p.ModProjectile is LocatorPellet && !original.Contains(p)).ToArray();
                    for (int i = 0; i < 60; i++) { volley.AI(); earlyReturn.Projectile.numUpdates = 0; earlyReturn.AI(); }
                    Check(queued.Length == 3 && queued.All(p => Get<byte>(p.ModProjectile, "psychicPhase") == 1)
                        && Get<int>(volley, "count") == 3, "an incoming batch never extends the active volley, even after settling");
                    Check(fairy.StoredPower == 1 && !earlyReturn.Projectile.active,
                        "early return credits exactly once after its original volley finishes");
                    using var snapshot = new MemoryStream();
                    using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, true)) volley.SendExtraAI(writer);
                    snapshot.Position = 0;
                    var volleyReplica = Attach(new PsychicPelletGroup(), next++, 581, source.Center);
                    using (var reader = new BinaryReader(snapshot)) volleyReplica.ReceiveExtraAI(reader);
                    Check(Get<int>(volleyReplica, "volleySerial") == Get<int>(volley, "volleySerial")
                        && Get<int>(volleyReplica, "volleyRemaining") == 0 && Get<int>(volleyReplica, "volleyTotal") == 10
                        && Get<int>(volleyReplica, "volleyShots") == Get<int>(volley, "volleyShots"),
                        "volley identity, membership and fixed cadence synchronize together");
                    volleyReplica.Projectile.active = false;
                    Call(volley, "BeginVolley"); volley.AI();
                    Check(queued.Count(p => Get<byte>(p.ModProjectile, "psychicPhase") == 2) == 1
                        && Get<int>(volley, "volleyTotal") == 3, "the queued group begins its own three-pellet volley at the next release");
                }
            }
            fairy.HealBallRightHoldActive = false;

            foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            Register(new FairyGlobalNPC());
            uint wormLifetime = 100;
            NPC MakeWormPart(int slot, int type, Vector2 center)
            {
                var part = new NPC { active = true, whoAmI = slot, type = type, aiStyle = 6,
                    life = 10000, lifeMax = 10000, chaseable = true, noGravity = true, noTileCollide = true,
                    realLife = -1, width = 40, height = 40, velocity = new Vector2(30, 5), buffImmune = new bool[512] };
                var global = new FairyGlobalNPC();
                typeof(FairyGlobalNPC).GetProperty("FrozenLifetime", All).SetValue(global, ++wormLifetime);
                FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
                Type entryType = globals.FieldType.GetElementType();
                Array entries = Array.CreateInstance(entryType, 1);
                entries.SetValue(Activator.CreateInstance(entryType, All, null, new object[] { (ushort)0, global }, null), 0);
                globals.SetValue(part, entries);
                WithPsychicFieldState(part);
                part.Center = center; GameMain.npc[slot] = part; return part;
            }
            NPC wyvernHead = MakeWormPart(0, NPCID.WyvernHead, new Vector2(1000, 500));
            NPC wyvernBody = MakeWormPart(1, NPCID.WyvernBody, new Vector2(650, 500));
            NPC wyvernTail = MakeWormPart(2, NPCID.WyvernTail, new Vector2(660, 500));
            wyvernHead.ai[1] = -1; wyvernHead.ai[0] = 1;
            wyvernBody.ai[1] = 0; wyvernBody.ai[0] = 2; wyvernTail.ai[1] = 1;
            body = Attach(new Psychic(), next++, 582, wyvernBody.Center);
            body.Projectile.damage = body.Projectile.originalDamage = 15000;
            body.Projectile.ai[0] = 2; body.Projectile.ai[1] = saria.Projectile.identity + 1;
            Tick(6000); body.AI();
            var echo = GameMain.projectile.Where(p => p.active).Select(p => p.ModProjectile).OfType<PsychicHeadEcho>().Single();
            int afterEchoSpawn = next;
            echo.AI(); applyPsychicMovement(wyvernHead); applyPsychicMovement(wyvernBody); applyPsychicMovement(wyvernTail);
            Check(wyvernHead.velocity.X == 0 && wyvernHead.velocity.Y < 5
                && wyvernBody.velocity == new Vector2(30, 5) && wyvernTail.velocity == new Vector2(30, 5),
                "a real segment cast restrains the head while both body parts keep native movement");
            Check(body.Projectile.Center == wyvernBody.Center && !body.Projectile.Hitbox.Intersects(wyvernHead.Hitbox)
                && echo.Projectile.Center == wyvernHead.Center && Get<int>(echo, "age") == Get<int>(body, "age"),
                "the original damage area stays on the segment while the head visual shares its animation clock");
            for (int i = 0; i < 12; i++) { Tick((uint)(6001 + i)); body.AI(); echo.AI(); }
            Check(next == afterEchoSpawn, "multiple caught segments of one worm create only one head visual");
            Check(echo.CanDamage() == false && echo.CanHitNPC(wyvernHead) == false && echo.CanCutTiles() == false
                && !echo.Projectile.friendly && !echo.Projectile.hostile && echo.Projectile.damage == 0,
                "the head copy cannot damage enemies or tiles");
            int beforeHeadLife = wyvernHead.life, beforeReserve = fairy.StoredPower;
            echo.Projectile.Damage();
            Check(wyvernHead.life == beforeHeadLife && fairy.StoredPower == beforeReserve && next == afterEchoSpawn,
                "native damage dispatch on the head visual cannot add damage or pellets");
            body.OnHitNPC(wyvernBody, 40, 0f, false);
            Check(wyvernHead.life == beforeHeadLife && wyvernHead.HasBuff(BuffID.Slow)
                && wyvernHead.HasBuff(BuffID.Confused) && wyvernHead.HasBuff(320),
                "the original segment hit forwards Psychic statuses to its head without a second damage hit");
            Check(wyvernBody.buffType.All(buff => buff == 0) && wyvernTail.buffType.All(buff => buff == 0),
                "body segments receive the original damage area without independent hover or movement statuses");
            using (var snapshot = new MemoryStream())
            {
                using (var writer = new BinaryWriter(snapshot, System.Text.Encoding.UTF8, true)) echo.SendExtraAI(writer);
                var echoReplica = Attach(new PsychicHeadEcho(), next++, 585, echo.Projectile.Center);
                echoReplica.Projectile.ai[0] = echo.Projectile.ai[0]; echoReplica.Projectile.ai[1] = echo.Projectile.ai[1];
                snapshot.Position = 0;
                using (var reader = new BinaryReader(snapshot)) echoReplica.ReceiveExtraAI(reader);
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
                int beforeObserver = next; body.AI(); echoReplica.AI();
                Check(next == beforeObserver && echoReplica.Projectile.Center == wyvernHead.Center
                    && Get<int>(echoReplica, "age") == Get<int>(body, "age") && echoReplica.CanDamage() == false,
                    "observers synchronize the head copy without spawning another one or adding damage");
                echoReplica.Projectile.active = false; GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            }
            Vector2 detachedAt = echo.Projectile.Center;
            wyvernHead.active = false; echo.AI();
            MakeWormPart(0, NPCID.WyvernHead, new Vector2(1500, 500)); echo.AI();
            Check(echo.Projectile.Center == detachedAt && Get<bool>(echo, "detached"),
                "a dead head's echo finishes in place instead of following a new head in the same slot");
            body.Projectile.active = false;
            for (int i = 0; i < 140 && echo.Projectile.active; i++) echo.AI();
            Check(!echo.Projectile.active, "a detached head echo finishes its fade and expires without its parent");
            Console.WriteLine("Segmented Psychic: native wyvern links, original damage area, one harmless head echo, head statuses, observer parity and expiry passed.");

            // The visual review projectile follows the target without applying any
            // of Psychic's lift, hit, debuff, pellet, XP, or damage behavior.
            foreach (NPC npc in GameMain.npc) npc.active = false;
            var reviewEnemy = WithPsychicFieldState(new NPC { active = true, whoAmI = 0, type = 1, width = 40, height = 60,
                life = 10000, lifeMax = 10000, chaseable = true, velocity = new Vector2(3, 4) });
            reviewEnemy.Center = new Vector2(650, 500); GameMain.npc[0] = reviewEnemy;
            var slowed = Attach(new SlowedPsychic(), 890, 594, reviewEnemy.Center);
            int priorReserve = fairy.StoredPower, priorSpawns = next;
            for (int tick = 0; tick < 576; tick++)
            {
                reviewEnemy.Center += new Vector2(0.25f, 0);
                slowed.AI();
                Check(slowed.CanDamage() == false && slowed.CanCutTiles() == false
                    && !slowed.Projectile.friendly && !slowed.Projectile.hostile
                    && slowed.Projectile.damage == 0 && slowed.Projectile.originalDamage == 0,
                    "slow visual remains harmless at tick " + tick);
            }
            Check(reviewEnemy.life == 10000 && reviewEnemy.velocity == new Vector2(3, 4)
                && reviewEnemy.buffType.All(buff => buff == 0) && fairy.StoredPower == priorReserve && next == priorSpawns,
                "slow preview leaves enemy health, movement, debuffs and stored power unchanged and spawns no projectiles");
            Check(slowed.Projectile.Center == reviewEnemy.Center, "slow preview follows the selected enemy visually");
            using (var sync = new MemoryStream())
            {
                using (var writer = new BinaryWriter(sync, System.Text.Encoding.UTF8, true)) slowed.SendExtraAI(writer);
                sync.Position = 0;
                var slowedReplica = Attach(new SlowedPsychic(), 891, 594, reviewEnemy.Center);
                using (var reader = new BinaryReader(sync)) slowedReplica.ReceiveExtraAI(reader);
                Check(Get<int>(slowedReplica, "age") == 576 && slowedReplica.Projectile.timeLeft == 2,
                    "slow preview synchronizes its animation age and remaining lifetime");
                slowedReplica.Projectile.active = false;
            }
            slowed.AI();
            Check(!slowed.Projectile.active, "slow preview ends only after its shared animation has fully faded");

            float recordedBurst = (float)typeof(Psychic).GetField("SoundBurstSeconds", All).GetRawConstantValue();
            Check(Math.Abs((burstTick - 1) / 60f - recordedBurst) < 1f / 60f && burstTick == 96,
                "damage and visual eruption land within one tick of Psychic1's measured 1.578-second explosion");
            Check(fadeTicks == 28, "ending visuals receive eight extra fade ticks");
            MethodInfo playSound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
                new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
            var cues = new List<SoundStyle>();
            VisualSound recordCue = (in SoundStyle style, Vector2? position) => { cues.Add(style); return SlotId.Invalid; };
            bool previousMenu = GameMain.gameMenu;
            HookEndpointManager.Add(playSound, recordCue);
            try
            {
                GameMain.dedServ = false; GameMain.gameMenu = true;
                var audible = Attach(new Psychic(), next++, 582, reviewEnemy.Center);
                audible.Projectile.ai[0] = 1; audible.Projectile.ai[1] = saria.Projectile.identity + 1;
                for (int i = 0; i < burstTick + fadeTicks; i++) audible.AI();
                // Overlapping casts start up to CastSoundDelayMax ticks late, sped up just
                // enough that the burst still lands at SoundBurstSeconds (Psychic.ChooseSound).
                int delayMax = (int)typeof(Psychic).GetField("CastSoundDelayMax", All).GetRawConstantValue();
                float maxPitch = MathF.Log2(recordedBurst / (recordedBurst - delayMax / 60f));
                Check(cues.Count == 1 && cues[0].SoundPath == "SariaMod/Sounds/Psychic1"
                    && cues[0].Pitch >= 0f && cues[0].Pitch <= maxPitch + .00001f
                    && cues[0].PitchVariance == 0f && cues[0].MaxInstances == 4
                    && cues[0].SoundLimitBehavior == SoundLimitBehavior.IgnoreNew,
                    "normal Psychic keeps its authored cue, only sped up to keep a staggered start on time, and caps simultaneous playback at four without replacing current sounds: "
                    + string.Join(",", cues.Select(cue => cue.SoundPath + "@" + cue.Pitch)));
                Check(audible.Projectile.timeLeft > burstTick + fadeTicks,
                    "projectile lifetime includes the complete extended visual fade");
                var lateReplica = Attach(new Psychic(), next++, 582, reviewEnemy.Center);
                using var audioState = new MemoryStream();
                using (var writer = new BinaryWriter(audioState, System.Text.Encoding.UTF8, true)) audible.SendExtraAI(writer);
                audioState.Position = 0;
                using (var reader = new BinaryReader(audioState)) lateReplica.ReceiveExtraAI(reader);
                lateReplica.AI();
                Check(cues.Count == 1, "late synchronization cannot restart the full sound out of phase");

                cues.Clear();
                reviewEnemy.active = false;
                var audibleMiss = Attach(new Psychic(), next++, 582, reviewEnemy.Center);
                for (int i = 0; i < holdEnd + fadeTicks; i++) audibleMiss.AI();
                Check(cues.Count == 1 && cues[0].SoundPath == "SariaMod/Sounds/Psychup"
                    && cues[0].MaxInstances == 0
                    && Get<bool>(audibleMiss, "emptyCast"),
                    "a genuinely empty cast plays Psychup once and never plays the explosion recording");
                cues.Clear();
                reviewEnemy.active = true;
                // Psychic admits two cast sounds per 10 ticks in an area (Psychic.AdmitSound).
                Tick((uint)GameMain.GameUpdateCount + 10);
                var interruptedTarget = Attach(new Psychic(), next++, 582, reviewEnemy.Center);
                interruptedTarget.Projectile.ai[0] = 1;
                interruptedTarget.AI();
                Vector2 anchoredCenter = interruptedTarget.Projectile.Center;
                reviewEnemy.life = 0;
                for (int i = 1; i < burstTick + fadeTicks; i++) interruptedTarget.AI();
                Check(cues.Count == 1 && cues[0].SoundPath == "SariaMod/Sounds/Psychic1"
                    && Get<bool>(interruptedTarget, "burstResolved") && !Get<bool>(interruptedTarget, "emptyCast")
                    && interruptedTarget.Projectile.Center == anchoredCenter
                    && Get<float>(interruptedTarget, "CastSoundVolume") == 1f,
                    "enemy death preserves the original cue and complete stationary eruption without Psychup: "
                    + $"cues={string.Join(",", cues.Select(cue => cue.SoundPath))}, resolved={Get<bool>(interruptedTarget, "burstResolved")}, "
                    + $"empty={Get<bool>(interruptedTarget, "emptyCast")}, moved={interruptedTarget.Projectile.Center - anchoredCenter}, "
                    + $"volume={Get<float>(interruptedTarget, "CastSoundVolume")}");
                reviewEnemy.life = 10000;

                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.LinkCable = false; fairy.HealBallRightHoldActive = true; fairy.StoredPower = 0;
                fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                source.Center = saria.Projectile.Center;
                var soundingVolley = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(soundingVolley, "AddBatch", source, 10, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) soundingVolley.AI();
                cues.Clear();
                Call(soundingVolley, "BeginVolley"); soundingVolley.AI();
                Check(cues.Count == 2 && cues[0].SoundPath == "SariaMod/Sounds/Psychic"
                    && cues[0].Pitch == 0f && cues[0].PitchVariance == 0f
                    && cues[1].Equals(SoundID.DD2_SkyDragonsFuryShot),
                    "pellet release keeps Psychic and restores the first pellet's original launch sound unchanged");
                using (var volleyAudioState = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(volleyAudioState, System.Text.Encoding.UTF8, true)) soundingVolley.SendExtraAI(writer);
                    volleyAudioState.Position = 0;
                    var soundingReplica = Attach(new PsychicPelletGroup(), next++, 581, source.Center);
                    soundingReplica.Projectile.ai[0] = soundingVolley.Projectile.ai[0];
                    using (var reader = new BinaryReader(volleyAudioState)) soundingReplica.ReceiveExtraAI(reader);
                    GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
                    soundingReplica.AI(); soundingReplica.AI();
                    Check(cues.Count == 3 && cues[2].SoundPath == "SariaMod/Sounds/Psychic",
                        "an observing client plays the synchronized volley cue exactly once");
                    soundingReplica.Projectile.active = false;
                    GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
                }
                // Launch sounds are budgeted per game tick, so advance it like the game does.
                for (int i = 0; i < 30; i++) { Tick((uint)GameMain.GameUpdateCount + 1); soundingVolley.AI(); }
                foreach (Projectile p in GameMain.projectile)
                    if (p.active && p.ModProjectile is LocatorPellet pellet) pellet.AI();
                Check(cues.Count == 12 && !Get<bool>(soundingVolley, "firing")
                    && cues.Count(cue => cue.Equals(SoundID.DD2_SkyDragonsFuryShot)) == 10
                    && cues.Count(cue => cue.SoundPath == "SariaMod/Sounds/Psychic") == 2,
                    "all ten pellets play their own original launch sound once while the separate volley cue remains intact");
                var launchedPellet = GameMain.projectile.Select(p => p.ModProjectile).OfType<LocatorPellet>()
                    .First(p => p.Projectile.active && Get<byte>(p, "psychicPhase") == 2);
                using (var pelletSoundState = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(pelletSoundState, System.Text.Encoding.UTF8, true)) launchedPellet.SendExtraAI(writer);
                    pelletSoundState.Position = 0;
                    var remoteShot = Attach(new LocatorPellet(), next++, 580, launchedPellet.Projectile.Center);
                    using (var reader = new BinaryReader(pelletSoundState, System.Text.Encoding.UTF8, true)) remoteShot.ReceiveExtraAI(reader);
                    int beforeRemoteShot = cues.Count;
                    GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
                    remoteShot.AI(); remoteShot.AI();
                    pelletSoundState.Position = 0;
                    using (var reader = new BinaryReader(pelletSoundState, System.Text.Encoding.UTF8, true)) remoteShot.ReceiveExtraAI(reader);
                    remoteShot.AI();
                    Check(cues.Count == beforeRemoteShot + 1 && cues[^1].Equals(SoundID.DD2_SkyDragonsFuryShot),
                        "a synchronized pellet plays its launch sound once, without repeating on extra updates or new snapshots");
                    remoteShot.Projectile.active = false;
                    GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
                }
                Call(soundingVolley, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 60; i++) soundingVolley.AI();
                int beforeNextVolley = cues.Count;
                Call(soundingVolley, "BeginVolley"); soundingVolley.AI();
                Check(cues.Count == beforeNextVolley + 2 && cues[^2].SoundPath == "SariaMod/Sounds/Psychic"
                    && cues[^1].Equals(SoundID.DD2_SkyDragonsFuryShot),
                    "the next volley retains its separate release cue and individual pellet sound");

                saria.Transform = 0; saria.ChannelAttack = 0; saria.ChannelState = 0; saria.IsCharging = 0;
                saria.Sleep = false; Set(saria, "Cursed", false); saria.Eating = 0; saria.Projectile.ai[0] = 2;
                Type markerType = typeof(Saria).Assembly.GetType("SariaMod.Items.Strange.SariaAttackMarkedSpot", true);
                MethodInfo markedHand = markerType.GetMethod("TryGetMarkedSpotPosition", All, null,
                    new[] { typeof(Projectile), typeof(int), typeof(Vector2).MakeByRefType() }, null);
                saria.Projectile.scale = 1.7f; saria.Projectile.rotation = 0.35f; saria.Projectile.gfxOffY = 3f;
                foreach (int direction in new[] { -1, 1 })
                {
                    saria.Projectile.spriteDirection = direction;
                    for (int frame = 45; frame < 50; frame++)
                    {
                        saria.Projectile.frame = frame; Call(saria, "UpdatePsychicHandVisual");
                        Check(Get<float>(saria, "psychicHandOpacity") == 0f, "hand rings wait until the hand is fully extended");
                    }
                    for (int frame = 50; frame <= 56; frame++)
                    {
                        saria.Projectile.frame = frame; saria.Projectile.Center += new Vector2(2f, -1f);
                        Call(saria, "UpdatePsychicHandVisual");
                        object[] handArguments = { saria.Projectile, Math.Min(frame, 52), Vector2.Zero };
                        Check((bool)markedHand.Invoke(null, handArguments)
                            && Vector2.Distance(Get<Vector2>(saria, "PsychicHandCenter"), (Vector2)handArguments[2]
                                + new Vector2((4f + (frame - 50) * 2.4f) * direction * saria.Projectile.scale, 0f).RotatedBy(saria.Projectile.rotation)) < 0.001f,
                            $"Psychic hand rings travel outward from the authored point at frame {frame}, direction {direction}, with rotation and scale");
                    }
                    for (int i = 0; i < 5; i++) Call(saria, "UpdatePsychicHandVisual");
                    Check(Get<bool>(saria, "psychicHandDetached"), "final rings detach after traveling twenty-four pixels beyond their initial hand offset");
                    Vector2 releasedHand = Get<Vector2>(saria, "PsychicHandCenter");
                    Vector2 releaseVelocity = Get<Vector2>(saria, "psychicHandReleaseVelocity");
                    saria.Projectile.Center += new Vector2(100, -45);
                    Call(saria, "UpdatePsychicHandVisual");
                    Vector2 previousHand = Get<Vector2>(saria, "PsychicHandCenter");
                    float previousStep = Vector2.Distance(previousHand, releasedHand);
                    Check(previousStep > releaseVelocity.Length() * .9f && previousStep <= releaseVelocity.Length(),
                        "final rings retain their outgoing momentum instead of stopping on release or following Saria's teleport");
                    saria.Projectile.frame = 57;
                    float priorOpacity = Get<float>(saria, "psychicHandOpacity");
                    for (int i = 0; i < 13; i++)
                    {
                        Call(saria, "UpdatePsychicHandVisual");
                        float value = Get<float>(saria, "psychicHandOpacity");
                        Vector2 nextHand = Get<Vector2>(saria, "PsychicHandCenter");
                        float step = Vector2.Distance(nextHand, previousHand);
                        Check(step <= previousStep + .002f && Vector2.Dot(nextHand - previousHand, releaseVelocity) >= -.001f,
                            "detached rings slow smoothly without reversing their outward travel");
                        Check(Vector2.Distance(nextHand, releasedHand) < 24f * saria.Projectile.scale,
                            "released rings finish near their release point instead of remaining attached to Saria");
                        previousStep = step; previousHand = nextHand;
                        Check(value <= priorOpacity && priorOpacity - value <= 0.084f, "hand visual fades continuously after the final marked frame");
                        priorOpacity = value;
                    }
                    Check(priorOpacity == 0f, "hand visual has no lingering rings after its fade");
                    Check(previousStep == 0f, "the outgoing glide settles before the visual is removed");
                }
                saria.Projectile.frame = 50; saria.Transform = 2; Call(saria, "UpdatePsychicHandVisual");
                Check(Get<float>(saria, "psychicHandOpacity") == 0f, "non-Psychic forms do not get the Psychic casting orb");
                saria.Transform = 0; saria.ChannelAttack = 1; Call(saria, "UpdatePsychicHandVisual");
                Check(Get<float>(saria, "psychicHandOpacity") > 0f, "charged Psychic release also starts the hand visual");
                saria.ChannelAttack = 0;
                saria.Projectile.frame = 43; saria.AttackSequenceId++;
                Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 84, "head flash waits for the casting animation");
                int beforeHeadProjectiles = GameMain.projectile.Count(p => p.active), beforeHeadSounds = cues.Count;
                saria.Projectile.frame = 44;
                Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 0, "head flash starts before the Psychic release frame");
                for (int tick = 0; tick < 16; tick++) Call(saria, "UpdatePsychicHeadVisual");
                saria.Projectile.frame = 48;
                Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 17, "Psychic release continues the earlier flash without restarting it");
                foreach (int direction in new[] { -1, 1 })
                {
                    saria.Projectile.spriteDirection = direction;
                    // Frame 48's authored head center is (70.5, 26), relative to (64, 40).
                    Vector2 expectedHead = saria.Projectile.Center + new Vector2(0f, saria.Projectile.gfxOffY + 1f)
                        + (new Vector2(6.5f * direction, -14f) * saria.Projectile.scale).RotatedBy(saria.Projectile.rotation);
                    Check(Vector2.Distance(Get<Vector2>(saria, "PsychicHeadCenter"), expectedHead) < .001f,
                        $"head flash follows the casting sprite with scale, rotation and facing {direction}");
                }
                for (int i = 0; i < 90; i++) Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 84,
                    "head flash finishes within 84 ticks and cannot repeat while the release pose is held");
                saria.AttackSequenceId++; Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 0, "the next attack can trigger another head flash");
                for (int i = 0; i < 84; i++) Call(saria, "UpdatePsychicHeadVisual");
                saria.AttackSequenceId++; saria.Transform = 2; Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 84, "other forms do not start the Psychic head flash");
                saria.Transform = 0; saria.ChannelAttack = 1; Call(saria, "UpdatePsychicHeadVisual");
                Check(Get<int>(saria, "psychicHeadAge") == 0, "charged Psychic release also starts the head flash");
                saria.ChannelAttack = 0;
                Check(GameMain.projectile.Count(p => p.active) == beforeHeadProjectiles && cues.Count == beforeHeadSounds,
                    "head flash adds no projectiles or sound cues");
                foreach (int direction in new[] { -1, 1 })
                {
                    saria.AttackSequenceId++; saria.Projectile.spriteDirection = direction;
                    saria.Projectile.frame = 45; saria.Projectile.frameCounter = 8;
                    for (int i = 0; i < 8; i++) Call(saria, "UpdatePsychicArmVisual");
                    Array loops = Get<Array>(saria, "psychicArmLoops");
                    object first = loops.GetValue(0);
                    object[] handArguments = { saria.Projectile, 45, Vector2.Zero };
                    Check((bool)markedHand.Invoke(null, handArguments)
                        && Vector2.Distance(Get<Vector2>(first, "Center"), (Vector2)handArguments[2]
                            - new Vector2(6f * direction * saria.Projectile.scale, 0).RotatedBy(saria.Projectile.rotation)) < .001f
                        && !Get<bool>(first, "Detached"),
                        "first arm loop wraps the authored wrist before the hand is extended");
                    Check(saria.Projectile.frame == 45 && saria.Projectile.frameCounter == 8
                        && saria.Projectile.ai[0] == 2 && Get<int>(saria, "psychicArmSpawned") == 1,
                        "forming a loop does not change attack timing or repeatedly spawn on a held frame");
                    saria.Projectile.frame = 47; Call(saria, "UpdatePsychicArmVisual");
                    first = loops.GetValue(0);
                    Vector2 released = Get<Vector2>(first, "Center");
                    Vector2 flightVelocity = Get<Vector2>(first, "Velocity");
                    Check(Get<bool>(first, "Detached") && Get<bool>(loops.GetValue(1), "Active")
                        && !Get<bool>(loops.GetValue(1), "Detached"), "first loop slips off as the second forms");
                    saria.Projectile.Center += new Vector2(11, -4);
                    Call(saria, "UpdatePsychicArmVisual");
                    Check(Vector2.Distance(Get<Vector2>(loops.GetValue(0), "Center"), released + flightVelocity + new Vector2(11, -4)) < .001f,
                        "rings leaving the wrist carry Saria's movement until the final hand-cluster release");
                    saria.Projectile.frame = 49; Call(saria, "UpdatePsychicArmVisual");
                    Check(Get<bool>(loops.GetValue(1), "Detached") && Get<bool>(loops.GetValue(2), "Active"),
                        "third loop forms while its predecessor flies away");
                    saria.Projectile.frame = 50; Call(saria, "UpdatePsychicArmVisual");
                    Check(Get<bool>(loops.GetValue(2), "Detached"), "last added loop leaves at the existing hand-effect frame");
                    saria.Projectile.frame = 52;
                    int firstAge = Get<int>(loops.GetValue(0), "Age");
                    for (int i = 0; i < 26; i++)
                    {
                        Call(saria, "UpdatePsychicHandVisual");
                        Call(saria, "UpdatePsychicArmVisual");
                    }
                    Check(loops.Length == 3 && loops.Cast<object>().All(loop => Get<bool>(loop, "Active") && Get<bool>(loop, "Binding"))
                        && Get<int>(loops.GetValue(0), "Age") == firstAge + 26,
                        "the same three arm rings survive their flight and form the finish without replacement rings");
                    Vector2 gather = Get<Vector2>(saria, "PsychicHandCenter");
                    Vector2[] centers = loops.Cast<object>().Select(loop => Get<Vector2>(loop, "Center")).ToArray();
                    Check(centers.All(center => Vector2.Distance(center, gather) < 19f * saria.Projectile.scale)
                        && Vector2.Distance(centers[0], centers[1]) > saria.Projectile.scale
                        && Vector2.Distance(centers[1], centers[2]) > saria.Projectile.scale,
                        "outgoing rings occupy a compact launch area at distinct stages of their travel");
                    saria.Projectile.frame = 57;
                    for (int i = 0; i < 20; i++)
                    {
                        Call(saria, "UpdatePsychicHandVisual");
                        Call(saria, "UpdatePsychicArmVisual");
                    }
                    Check(loops.Cast<object>().All(loop => !Get<bool>(loop, "Active")), "all added arm loops finish and leave no persistent visuals");
                }
                saria.AttackSequenceId++; saria.Projectile.frame = 45; saria.Transform = 2;
                Call(saria, "UpdatePsychicArmVisual");
                Check(Get<Array>(saria, "psychicArmLoops").Cast<object>().All(loop => !Get<bool>(loop, "Active")),
                    "non-Psychic forms do not produce arm loops");
                saria.Transform = 0; saria.ChannelAttack = 1; Call(saria, "UpdatePsychicArmVisual");
                Check(Get<Array>(saria, "psychicArmLoops").Cast<object>().Any(loop => Get<bool>(loop, "Active")),
                    "charged Psychic release also produces the traveling arm loops");
                saria.ChannelAttack = 0;
                CheckPsychicCastMotion();
                Check(GameMain.projectile.Count(p => p.active) == beforeHeadProjectiles && cues.Count == beforeHeadSounds,
                    "arm loops add no projectiles or sound cues");
            }
            finally
            {
                HookEndpointManager.Remove(playSound, recordCue);
                GameMain.dedServ = true; GameMain.gameMenu = previousMenu;
            }


            {
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                foreach (NPC npc in GameMain.npc) npc.active = false;
                fairy.LinkCable = false; fairy.HealBallRightHoldActive = false; fairy.StoredPower = 0;
                fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                fairy.Player.MinionAttackTargetNPC = -1;
                saria.ChannelAttack = 0; saria.Projectile.Center = new Vector2(400, 400);
                GameMain.screenWidth = 800; GameMain.screenHeight = 600;
                GameMain.screenPosition = new Vector2(100, 100);
                GameMain.mouseX = 750; GameMain.mouseY = 300;
                enemy.active = true; enemy.Center = new Vector2(850, 400);
                GameMain.npc[0] = enemy;
                Check(ReferenceEquals(GameMain.npc[0], enemy) && enemy.CanBeChasedBy(),
                    "view fixture registers its live enemy after the separate visual-preview fixture");
                MethodInfo maximumView = typeof(Psychic).GetMethod("GetMaximumAttackView", All);
                foreach (float zoom in new[] { 1f, 1.5f, 2f })
                {
                    GameMain.GameZoomTarget = zoom;
                    Check((Rectangle)maximumView.Invoke(null, null) == new Rectangle(100, 100, 800, 600),
                        "maximum attack view ignores adjustable zoom, zoom=" + zoom);
                    Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == 0,
                        "zooming in preserves an eligible enemy near the zoomed-out screen edge");
                }
                GameMain.screenWidth = 3840; GameMain.screenHeight = 2160; GameMain.ForcedMinimumZoom = 2f;
                Check((Rectangle)maximumView.Invoke(null, null) == new Rectangle(1060, 640, 1920, 1080),
                    "high resolution uses the native minimum zoom and preserves the camera center");
                GameMain.screenWidth = 800; GameMain.screenHeight = 600; GameMain.ForcedMinimumZoom = 1f;
                foreach (Vector2 outside in new[] { new Vector2(79, 400), new Vector2(921, 400), new Vector2(400, 69), new Vector2(400, 731) })
                {
                    enemy.Center = outside;
                    fairy.Player.MinionAttackTargetNPC = enemy.whoAmI;
                    Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == -1,
                        "an explicit enemy target outside each screen edge cannot override the view limit");
                    Check(!(bool)Call(saria, "CanBeginPsychicAttack"), "offscreen enemies cannot start Saria's attack animation");
                }
                enemy.Center = new Vector2(910, 400);
                Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == 0,
                    "an enemy partially visible at the boundary can still be selected");
                enemy.Center = new Vector2(850, 400);
                Check((bool)Call(saria, "CanBeginPsychicAttack"), "an onscreen enemy permits the attack start");
                int beforeBoundaryCast = next;
                enemy.Center = new Vector2(1200, 400); Call(saria, "BeginPsychicAttack");
                Check(next == beforeBoundaryCast, "an enemy leaving during windup is rechecked before a new Psychic is created");
                enemy.Center = new Vector2(850, 400); Call(saria, "BeginPsychicAttack");
                var continuingBody = (Psychic)GameMain.projectile[next - 1].ModProjectile;
                continuingBody.AI(); enemy.Center = new Vector2(1200, 400); continuingBody.AI();
                Check(continuingBody.Projectile.active && continuingBody.Projectile.Center == enemy.Center,
                    "an already-created Psychic continues following its target beyond the screen");
                continuingBody.Projectile.active = false;

                source.Center = saria.Projectile.Center; enemy.Center = new Vector2(850, 400);
                var boundedGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(boundedGroup, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 50; i++) boundedGroup.AI();
                enemy.Center = new Vector2(1200, 400); Call(boundedGroup, "BeginVolley");
                Check(!Get<bool>(boundedGroup, "firing") && Get<int>(boundedGroup, "count") == 3,
                    "pellet release cannot begin toward an offscreen enemy");
                enemy.Center = new Vector2(850, 400); Call(boundedGroup, "BeginVolley"); boundedGroup.AI();
                var boundedShot = GameMain.projectile.Select(p => p.ModProjectile).OfType<LocatorPellet>()
                    .Single(lp => lp.Projectile.active && Get<byte>(lp, "psychicPhase") == 2);
                float flightLimit = Get<float>(boundedShot, "flightDistanceLimit");
                enemy.Center = new Vector2(1200, 400);
                for (int i = 0; i < 20; i++) boundedGroup.AI();
                Check(Get<int>(boundedGroup, "count") == 2 && Get<byte>(boundedShot, "psychicPhase") == 2
                    && Get<float>(boundedShot, "flightDistanceLimit") == flightLimit && boundedShot.Projectile.friendly,
                    "offscreen targeting holds unfired pellets without disarming or changing an already-fired pellet");
                enemy.Center = new Vector2(850, 400);
                for (int i = 0; i < 7; i++) boundedGroup.AI();
                Check(Get<int>(boundedGroup, "count") == 1, "pellet launching resumes at its existing cadence when a target is eligible again");

                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                fairy.HealBallRightHoldActive = true;
                var viewMarker = Attach(new ZtargetReal(), next++, 584, new Vector2(1200, 400));
                beforeBoundaryCast = next;
                Check(!(bool)Call(saria, "CanBeginPsychicAttack"), "an offscreen manual marker cannot start Psychic");
                Call(saria, "BeginPsychicAttack");
                Check(next == beforeBoundaryCast, "manual marker casts also respect the view boundary at release");
                viewMarker.Projectile.active = false;
                GameMain.mouseX = 1000;
                Check(!(bool)Call(saria, "CanBeginPsychicAttack"), "an offscreen manual cursor cannot start Psychic");
                boundedGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                Call(boundedGroup, "AddBatch", source, 3, new Vector2(40, 60));
                for (int i = 0; i < 50; i++) boundedGroup.AI();
                Call(boundedGroup, "BeginVolley");
                Check(!Get<bool>(boundedGroup, "firing"), "manual pellet release rejects an offscreen cursor even with an onscreen enemy");
                GameMain.mouseX = 750;
                Call(boundedGroup, "BeginVolley"); boundedGroup.AI();
                GameMain.mouseX = 1000;
                for (int i = 0; i < 15; i++) boundedGroup.AI();
                Check(Get<int>(boundedGroup, "count") == 2, "manual volleys recheck the cursor before each pellet launch");
                GameMain.myPlayer = 1; GameMain.netMode = NetmodeID.MultiplayerClient;
                enemy.Center = new Vector2(1200, 400);
                Check((int)findTarget.Invoke(null, new object[] { fairy.Player, saria.Projectile.Center }) == 0,
                    "an observer's camera does not constrain another player's targeting");
                GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
                fairy.HealBallRightHoldActive = false;
                Console.WriteLine("Psychic screen boundary: zoom, camera, resolution, screen edges, automatic/manual activation, per-shot gating and ongoing projectiles verified.");

                // Psychic form attack group (commit ad53d31): barrier pellets wait beside
                // attack pellets, which stay capped at 10, in a group of up to 26.
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                next = 1;
                enemy.active = true; enemy.Center = new Vector2(850, 400); GameMain.mouseX = 750;
                fairy.LinkCable = false; fairy.HealBallRightHoldActive = false; fairy.Player.MinionAttackTargetNPC = -1;
                fairy.Player.selectedItem = 0; fairy.Player.inventory[0].type = ModContent.ItemType<HealBall>();
                saria.ChannelAttack = saria.CantAttackTimer = 0;
                Set(saria, "PsychicStoredPellets", 50);
                source.Center = saria.Projectile.Center;
                int normalLimit = (int)typeof(PsychicPelletGroup).GetField("MaximumPellets", All).GetRawConstantValue();
                int capacity = (int)typeof(PsychicPelletGroup).GetField("GroupCapacity", All).GetRawConstantValue();
                Check(normalLimit == 10 && capacity == 26, "the attack group holds ten attack pellets plus up to sixteen barrier pellets");
                var attackGroup = (PsychicPelletGroup)Call(saria, "GetOrCreatePsychicGroup", source.Center);
                LocatorPellet BarrierPellet()
                {
                    var pellet = Attach(new LocatorPellet(), next++, 580, enemy.Center);
                    pellet.Projectile.damage = pellet.Projectile.originalDamage = 20;
                    return pellet;
                }
                bool Join(LocatorPellet pellet) => (bool)Call(attackGroup, "AddBarrierMember", pellet);
                bool[] BarrierMade(PsychicPelletGroup g) => Get<bool[]>(g, "barrierMade").Take(Get<int>(g, "count")).ToArray();
                void RoundTrip(string state)
                {
                    using var stream = new MemoryStream();
                    using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) attackGroup.SendExtraAI(writer);
                    stream.Position = 0;
                    var copy = Attach(new PsychicPelletGroup(), next++, 581, attackGroup.Projectile.Center);
                    copy.Projectile.ai[0] = attackGroup.Projectile.ai[0];
                    using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true)) copy.ReceiveExtraAI(reader);
                    int count = Get<int>(attackGroup, "count");
                    Check(stream.Position == stream.Length
                        && new[] { "count", "volleySerial", "volleyRemaining", "volleyTotal", "volleyAge", "volleyShots" }
                            .All(field => Get<int>(copy, field) == Get<int>(attackGroup, field))
                        && new[] { "firing", "psychicNext", "waitingForBatch", "hasIncoming" }
                            .All(field => Get<bool>(copy, field) == Get<bool>(attackGroup, field))
                        && Get<int[]>(copy, "identities").Take(count).SequenceEqual(Get<int[]>(attackGroup, "identities").Take(count))
                        && BarrierMade(copy).SequenceEqual(BarrierMade(attackGroup)),
                        "attack group state round-trips through SendExtraAI and ReceiveExtraAI " + state);
                    copy.Projectile.active = false;
                }

                var firstBarrier = BarrierPellet();
                Check(Join(firstBarrier) && Get<byte>(firstBarrier, "psychicPhase") == 1
                    && Get<int>(firstBarrier, "groupIdentity") == attackGroup.Projectile.identity
                    && !Get<bool>(firstBarrier, "incoming") && firstBarrier.Projectile.damage == 20 && !firstBarrier.Projectile.friendly,
                    "a barrier pellet joins Saria's group as a harmless waiting attack pellet, keeping its damage");
                for (int i = 1; i < 6; i++) Join(BarrierPellet());
                Call(attackGroup, "AddBatch", source, 10, new Vector2(40, 60));
                Check(Get<int>(attackGroup, "count") == 16 && Get<int>(attackGroup, "NormalCount") == normalLimit
                    && BarrierMade(attackGroup).Count(made => made) == 6,
                    "barrier pellets take no attack pellet places: ten attack pellets join six barrier pellets");
                Call(attackGroup, "AddBatch", source, 3, new Vector2(40, 60));
                Check(Get<int>(attackGroup, "count") == 16 && Get<int>(attackGroup, "NormalCount") == normalLimit,
                    "attack pellets stay capped at ten beside barrier pellets");
                int joined = 0;
                LocatorPellet refused;
                while (Join(refused = BarrierPellet())) joined++;
                refused.Projectile.active = false;
                Check(joined == 10 && Get<int>(attackGroup, "count") == capacity && !Get<bool>(attackGroup, "HasBarrierRoom")
                    && Get<byte>(refused, "psychicPhase") == 0,
                    "barrier pellets fill the group up to twenty-six and no further");
                Set(attackGroup, "psychicNext", true);
                Check(!Get<bool>(attackGroup, "PrefersPsychic"),
                    "with ten attack pellets present Saria releases instead of casting a Psychic that could add none");
                Set(attackGroup, "psychicNext", false);
                for (int i = 0; i < 60; i++) attackGroup.AI();
                RoundTrip("while gathered");

                int beforeRelease = next;
                Check((bool)Call(saria, "CanBeginPsychicAttack"), "a full gathered group lets Saria attack");
                Call(saria, "BeginPsychicAttack");
                Check(Get<bool>(attackGroup, "firing") && Get<int>(attackGroup, "volleyTotal") == capacity && next == beforeRelease,
                    "Saria's attack releases all twenty-six gathered pellets without casting a Psychic");
                Tick((uint)GameMain.GameUpdateCount + 1); attackGroup.AI();
                var lateBarrier = BarrierPellet();
                Check(Join(lateBarrier) && Get<int>(attackGroup, "volleyRemaining") == Get<int>(attackGroup, "count") - 1,
                    "a barrier pellet joining during a volley is placed outside it");
                RoundTrip("during a volley");
                for (int i = 0; i < 40 && Get<bool>(attackGroup, "firing"); i++) { Tick((uint)GameMain.GameUpdateCount + 1); attackGroup.AI(); }
                Check(!Get<bool>(attackGroup, "firing") && Get<int>(attackGroup, "count") == 1
                    && Get<byte>(lateBarrier, "psychicPhase") == 1 && BarrierMade(attackGroup).SequenceEqual(new[] { true }),
                    "a barrier pellet that joined during a volley waits for the next one");
                Check(Get<bool>(attackGroup, "psychicNext") && Get<bool>(attackGroup, "PrefersPsychic"),
                    "a finished volley makes Saria's next attack a Psychic");
                RoundTrip("after a volley");

                int beforeCast = next;
                Check((bool)Call(saria, "CanBeginPsychicAttack"), "Saria may attack while a pellet waits after a volley");
                Call(saria, "BeginPsychicAttack");
                Check(next == beforeCast + 1 && GameMain.projectile[next - 1].ModProjectile is Psychic
                    && !Get<bool>(attackGroup, "firing") && !Get<bool>(attackGroup, "psychicNext") && Get<int>(attackGroup, "count") == 1,
                    "the next attack after a volley is a Psychic, and the waiting pellet stays");
                GameMain.projectile[next - 1].active = false;
                beforeCast = next;
                Call(saria, "BeginPsychicAttack");
                Check(Get<bool>(attackGroup, "firing") && Get<int>(attackGroup, "volleyTotal") == 1 && next == beforeCast,
                    "the attack after that Psychic releases everything gathered");
                foreach (Projectile p in GameMain.projectile) if (p != saria.Projectile) p.active = false;
                Console.WriteLine("Psychic attack group: barrier members, caps of 10 and 26, late joiners, Psychic after a volley and synchronization verified.");
            }

            Type storedPowerType = typeof(Saria).Assembly.GetType("SariaMod.StoredPower", true);
            var storedPower = (InfoDisplay)Activator.CreateInstance(storedPowerType, true);
            Set(saria, "PsychicStoredPellets", 50);
            Check(storedPower.Active() && storedPower.DisplayValue() == "50 StoredPower",
                "StoredPower displays the actual reserve while Saria is active");
            Set(saria, "PsychicStoredPellets", 0);
            Check(storedPower.Active() && storedPower.DisplayValue() == "0 StoredPower",
                "StoredPower remains available and toggleable at zero while Saria is active");
            fairy.Player.ownedProjectileCounts[saria.Projectile.type] = 0;
            Check(!storedPower.Active(), "StoredPower disappears when Saria is no longer active");
            fairy.Player.ownedProjectileCounts[saria.Projectile.type] = 1;
            fairy.Sarialevel = 5; fairy.SariaXp = 0; fairy.PlayerisPsychic = true;
            var damageDisplay = (InfoDisplay)Activator.CreateInstance(typeof(Saria).Assembly.GetType("SariaMod.SariaInfoDisplay", true), true);
            Check(damageDisplay.DisplayValue() == "133 BaseDamage",
                "the Psychic damage display matches four sixths of Saria's current base damage");
        }
        finally
        {
            HookEndpointManager.Remove(spawn, make); HookEndpointManager.Remove(kill, killProjectile);
            HookEndpointManager.Remove(combatText, headlessText);
            reapplyHooks.SetValue(null, previousReapplyHooks);
            GameMain.myPlayer = 0; GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.screenWidth = previousScreenWidth; GameMain.screenHeight = previousScreenHeight;
            GameMain.screenPosition = previousScreenPosition;
            GameMain.ForcedMinimumZoom = previousMinimumZoom; GameMain.GameZoomTarget = previousGameZoom;
        }
    }

    private static void CheckPsychicHeadPreference(Player owner)
    {
        NPC[] savedNpcs = (NPC[])GameMain.npc.Clone();
        int savedTarget = owner.MinionAttackTargetNPC;
        bool savedLinkCable = owner.Fairy().LinkCable;
        int savedWidth = GameMain.screenWidth, savedHeight = GameMain.screenHeight;
        float savedZoom = GameMain.ForcedMinimumZoom;
        Vector2 savedScreen = GameMain.screenPosition;
        var findCast = (Func<Player, Vector2, int>)typeof(Psychic).GetMethod("FindCastTarget", All)
            .CreateDelegate(typeof(Func<Player, Vector2, int>));
        var findPellet = (Func<Player, Vector2, int>)typeof(Psychic).GetMethod("FindTarget", All)
            .CreateDelegate(typeof(Func<Player, Vector2, int>));
        try
        {
            for (int i = 0; i < GameMain.maxNPCs; i++) GameMain.npc[i] = new NPC { whoAmI = i };
            GameMain.screenWidth = 1920; GameMain.screenHeight = 1080;
            GameMain.screenPosition = Vector2.Zero; GameMain.ForcedMinimumZoom = 1f;
            owner.Fairy().LinkCable = false;
            Vector2 origin = new(500, 500);
            NPC Make(int index, Vector2 center)
            {
                var npc = new NPC { whoAmI = index, active = true, type = 1, life = 100,
                    lifeMax = 100, chaseable = true, width = 40, height = 40, realLife = -1 };
                npc.Center = center; GameMain.npc[index] = npc; return npc;
            }
            NPC segment = Make(1, new Vector2(600, 500));
            NPC head = Make(2, new Vector2(900, 500));
            segment.realLife = head.whoAmI;
            owner.MinionAttackTargetNPC = segment.whoAmI;
            Check(findCast(owner, origin) == head.whoAmI, "Psychic prefers a reachable head over its selected segment");
            Check(findPellet(owner, origin) == segment.whoAmI, "pellet aiming keeps its original segment target");
            var caster = NewSaria(); caster.Projectile.owner = owner.whoAmI; caster.Projectile.Center = origin;
            caster.Transform = 0; caster.ChannelAttack = 0;
            object[] aim = { false, false, Vector2.Zero, false };
            Call(caster, "SelectPsychicBaseTarget", aim);
            Check((bool)aim[1] && (Vector2)aim[2] == head.Center && (bool)aim[3],
                "Saria faces the preferred head during Psychic attack selection");
            aim = new object[] { true, true, segment.Center, true };
            Call(caster, "SelectPsychicBaseTarget", aim);
            Check((Vector2)aim[2] == segment.Center, "head preference does not move a manual marker");
            head.Center = new Vector2(1941, 500);
            Check(findCast(owner, origin) == segment.whoAmI, "an offscreen head leaves the visible segment target intact");
            head.Center = new Vector2(1939, 500);
            Check(findCast(owner, origin) == head.whoAmI, "a head hitbox touching the maximum view remains eligible");
            head.Center = new Vector2(900, 500);
            Check(findCast(owner, new Vector2(-1101, 500)) == segment.whoAmI,
                "a head beyond two thousand pixels cannot inherit a reachable segment's range");
            Check(findCast(owner, new Vector2(-1100, 500)) == head.whoAmI,
                "the original two-thousand-pixel range boundary remains inclusive");
            head.dontTakeDamage = true;
            Check(findCast(owner, origin) == segment.whoAmI, "an invulnerable head leaves the hittable segment selected");
            head.dontTakeDamage = false; head.friendly = true;
            Check(findCast(owner, origin) == segment.whoAmI, "a friendly linked head is not selected");
            head.friendly = false; head.active = false;
            Check(findCast(owner, origin) == segment.whoAmI, "a dead or missing head does not cancel a segment cast");
            head.active = true;
            segment.realLife = GameMain.maxNPCs + 10;
            Check(findCast(owner, origin) == segment.whoAmI, "an invalid head index safely retains the segment");

            NPC middle = Make(3, new Vector2(750, 500));
            segment.realLife = -1;
            segment.aiStyle = middle.aiStyle = head.aiStyle = 6;
            segment.type = NPCID.EaterofWorldsTail; middle.type = NPCID.EaterofWorldsBody; head.type = NPCID.EaterofWorldsHead;
            segment.ai[1] = middle.whoAmI; middle.ai[0] = segment.whoAmI;
            middle.ai[1] = head.whoAmI; head.ai[0] = middle.whoAmI;
            Check(findCast(owner, origin) == head.whoAmI,
                "an independently damaged worm chain resolves its actual head through reciprocal segment links");
            middle.ai[0] = 0;
            Check(findCast(owner, origin) == segment.whoAmI, "broken reciprocal links cannot redirect a cast to a reused NPC slot");
            middle.ai[0] = segment.whoAmI;
            head.ai[1] = segment.whoAmI; segment.ai[0] = head.whoAmI;
            Check(findCast(owner, origin) == segment.whoAmI, "cyclic segment links stop safely without selecting a false head");
            head.ai[1] = 0; segment.ai[0] = 0;
            segment.aiStyle = middle.aiStyle = head.aiStyle = 37;
            segment.realLife = middle.realLife = head.whoAmI;
            Check(findCast(owner, origin) == head.whoAmI, "Destroyer-style chains also prefer their reachable head");
            for (int i = 0; i < 10; i++) findCast(owner, origin);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) findCast(owner, origin);
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "head preference adds no steady managed allocation");
            owner.MinionAttackTargetNPC = 4;
            NPC unrelated = Make(4, new Vector2(650, 500));
            Check(findCast(owner, origin) == unrelated.whoAmI, "a nearby worm head does not steal another enemy's selected cast");
            Console.WriteLine("Psychic head preference: shared-health and native chains, range/view limits, fallbacks, manual aim and pellet isolation passed.");
        }
        finally
        {
            Array.Copy(savedNpcs, GameMain.npc, savedNpcs.Length);
            owner.MinionAttackTargetNPC = savedTarget; owner.Fairy().LinkCable = savedLinkCable;
            GameMain.screenWidth = savedWidth; GameMain.screenHeight = savedHeight;
            GameMain.screenPosition = savedScreen; GameMain.ForcedMinimumZoom = savedZoom;
        }
    }

    private static void CheckPsychicEnemyMovement()
    {
        Type movement = typeof(Saria).Assembly.GetType("SariaMod.PsychicEnemyMovement", true);
        var request = (Action<NPC, int, int>)movement.GetMethod("Request", All).CreateDelegate(typeof(Action<NPC, int, int>));
        var fraction = (Func<NPC, int, int, float>)movement.GetMethod("DamageFraction", All).CreateDelegate(typeof(Func<NPC, int, int, float>));
        var apply = (Action<NPC>)movement.GetMethod("Apply", All).CreateDelegate(typeof(Action<NPC>));
        var restore = (Action<NPC>)movement.GetMethod("Restore", All).CreateDelegate(typeof(Action<NPC>));
        var system = (ModSystem)Activator.CreateInstance(movement, true);
        MethodInfo gravity = typeof(NPC).GetMethod("UpdateNPC_UpdateGravity", All);
        FieldInfo gravityField = typeof(NPC).GetField("gravity", All);
        uint savedTick = (uint)GameMain.GameUpdateCount, tick = 4000;
        int savedMode = GameMain.netMode;
        double savedSurface = GameMain.worldSurface;
        float savedGravity = (float)gravityField.GetValue(null);
        NPC[] saved = GameMain.npc.Skip(190).Take(10).ToArray();
        NPC Make(int slot, bool boss = false, bool flying = false)
        {
            var npc = new NPC { whoAmI = slot, type = boss ? flying ? NPCID.EyeofCthulhu : NPCID.KingSlime : NPCID.Zombie,
                active = true, life = 10000, lifeMax = 10000, boss = boss, noGravity = flying, chaseable = true,
                width = 40, height = 60, realLife = -1, position = new Vector2(1000, 1800), velocity = new Vector2(80, 6) };
            GameMain.npc[slot] = npc;
            return npc;
        }
        void Move(NPC npc, int damage)
        {
            restore(npc);
            gravity.Invoke(npc, new object[] { 10f });
            request(npc, damage, 0); apply(npc);
            if (!npc.noGravity) npc.velocity.Y += (float)gravityField.GetValue(null);
            npc.position += npc.velocity;
        }
        try
        {
            system.OnWorldUnload();
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.worldSurface = 600;
            foreach (bool boss in new[] { false, true })
            foreach (bool flying in new[] { false, true })
            {
                float previousX = float.MaxValue;
                foreach (int damage in new[] { 1, 999, 1000, 1001, 2499, 2500, 2501, 3334, 5000, 5001, 7500, 10000, 20000 })
                {
                    system.OnWorldUnload(); Tick(tick++);
                    NPC npc = Make(191, boss, flying);
                    request(npc, damage, 0); apply(npc);
                    bool held = damage > (boss ? 5000 : 2500);
                    Check(npc.velocity.X >= 0 && npc.velocity.X <= previousX,
                        "stronger Psychic never gives an enemy more horizontal freedom");
                    previousX = npc.velocity.X;
                    if (!held) Near(npc.velocity.Y, 6f, "slow-only tiers do not add lift or stop vertical movement");
                    else Check(npc.velocity.X <= 4f && npc.velocity.Y < 6f,
                        "hold-capable casts cap fast horizontal movement and control vertical motion, including flying bosses");
                    if (damage <= 1000) Near(npc.velocity.X, 76f, "ten-hit and weaker casts have a five percent baseline slow");
                    if (damage == 2500) Near(npc.velocity.X, 52f, "four-hit strength has a stronger slow without a hold");
                    if (damage >= 10000) Near(npc.velocity.X, 0f, "one-shot strength fully stops horizontal movement");
                }
            }

            foreach (bool boss in new[] { false, true })
            foreach (bool flying in new[] { false, true })
            {
                system.OnWorldUnload(); NPC npc = Make(191, boss, flying);
                float previousY = 0f, startY = npc.position.Y;
                for (int i = 0; i < 90; i++)
                {
                    Tick(tick++); npc.velocity = new Vector2(i % 2 == 0 ? 80f : -80f, 12f);
                    Move(npc, 10000);
                    Near(npc.velocity.X, 0f, "full control withstands AI reapplying a fast dash in either direction");
                    Check(npc.velocity.Y <= previousY + .00001f && npc.velocity.Y >= -.201f,
                        "fully held enemies ease into the same small controlled lift under native gravity");
                    previousY = npc.velocity.Y;
                }
                Check(npc.position.Y < startY && startY - npc.position.Y < 19f,
                    "a fully controlled ordinary enemy or boss rises gradually without shooting upward");
            }

            system.OnWorldUnload(); NPC normal = Make(191); normal.velocity = new Vector2(10, 0);
            for (int i = 0; i < 90; i++)
            {
                Tick(tick++); Move(normal, 1000);
                Near(normal.velocity.X, 9.5f, "the tiny slow stays tiny instead of compounding into a full stop");
            }
            Tick(tick++); normal.velocity.X = 0f; restore(normal);
            Near(normal.velocity.X, 0f, "restoring AI input preserves a tile collision that stopped the enemy");
            request(normal, 1000, 0); apply(normal);
            Tick(tick++); normal.velocity.X = -8f; restore(normal);
            Near(normal.velocity.X, -8f, "restoring AI input preserves new knockback from another hit");

            normal = Make(191); normal.life = 1;
            Near(fraction(normal, 2500, 0), .25f, "strength uses maximum health even when the victim is almost dead");
            normal.defense = 200;
            Near(fraction(normal, 2600, 0), .25f, "expected burst damage accounts for normal defense");
            Near(fraction(normal, 2600, 200), .26f, "armor penetration contributes using the native damage rule");
            normal.ichor = normal.betsysCurse = true;
            Near(fraction(normal, 2600, 0), .25275f, "defense debuffs contribute to the expected hit");
            normal.ichor = normal.betsysCurse = false; normal.takenDamageMultiplier = 2f;
            Near(fraction(normal, 2600, 0), .5f, "the victim's native taken-damage multiplier affects control strength");

            system.OnWorldUnload(); NPC root = Make(190, true, true), segment = Make(197);
            segment.realLife = 190; segment.lifeMax = 100; segment.life = 10;
            Near(fraction(segment, 1000, 0), .1f, "a shared-health segment uses its head's maximum health");
            Tick(tick++); request(segment, 5001, 0);
            Vector2 segmentVelocity = segment.velocity;
            apply(segment); apply(root);
            Check(segment.velocity == segmentVelocity && root.velocity.X <= 4f && root.velocity.Y < 6f,
                "grabbing a body segment controls its head and never separately lifts the body");
            system.OnWorldUnload(); root.boss = false; root.aiStyle = segment.aiStyle = 6;
            root.ai[0] = segment.whoAmI; root.ai[1] = -1; segment.ai[1] = root.whoAmI; segment.realLife = -1;
            Tick(tick++); root.velocity = new Vector2(80, 6); request(segment, 10000, 0); apply(root); apply(segment);
            Check(root.velocity.X == 0 && segment.velocity == segmentVelocity,
                "native linked enemies such as wyverns route restraint to the head without realLife");

            system.OnWorldUnload(); normal = Make(191);
            Tick(tick++); request(normal, 1000, 0); request(normal, 10000, 0); request(normal, 1000, 0); apply(normal);
            Near(normal.velocity.X, 0f, "overlapping casts use the strongest request instead of order-dependent stacking");
            Vector2 once = normal.velocity; request(normal, 10000, 0); apply(normal);
            Check(normal.velocity == once, "multiple affected segments or casts apply control only once per tick");
            Tick(tick++); normal.velocity = new Vector2(10, 4); request(normal, 1000, 0); apply(normal);
            Check(normal.velocity == new Vector2(9.5f, 4f), "a finished strong cast does not leave its hold on a continuing weak cast");
            Tick(tick++); restore(normal); Tick(tick++); apply(normal);
            Check(normal.velocity == new Vector2(10, 4), "control expires when no Psychic cast renews it");
            Tick(tick++); request(normal, 10000, 0); NPC replacement = Make(191); apply(replacement);
            Check(replacement.velocity == new Vector2(80, 6), "another NPC cannot inherit a stale hold from a reused slot");

            // Clients predict the server's hold (jitter fix, Learning/PsychicEnemyMovement.txt);
            // only the server marks the enemy for its 15-tick sync.
            system.OnWorldUnload(); tick += 15 - tick % 15; Tick(tick++); GameMain.netMode = NetmodeID.MultiplayerClient;
            normal.netUpdate = false; request(normal, 10000, 0); apply(normal);
            Near(normal.velocity.X, 0f, "multiplayer clients predict the server's full control");
            Check(!normal.netUpdate, "only the server sends the held enemy");
            Vector2 predicted = normal.velocity; apply(normal); restore(normal);
            Check(normal.velocity == predicted, "multiplayer clients do not apply or restore movement twice");
            system.OnWorldUnload(); normal.velocity = new Vector2(10, 4);
            Tick(tick++); GameMain.netMode = NetmodeID.Server; request(normal, 10000, 0); apply(normal);
            Near(normal.velocity.X, 0f, "the server applies full control authoritatively");
            system.OnWorldUnload(); normal.velocity = new Vector2(3, 5); apply(normal); restore(normal);
            Check(normal.velocity == new Vector2(3, 5), "world unload clears movement and restoration state");

            GameMain.netMode = NetmodeID.SinglePlayer; normal = Make(191);
            for (int i = 0; i < 20; i++) { Tick(tick++); restore(normal); request(normal, 3334, 0); apply(normal); }
            long allocated = 0;
            for (int i = 0; i < 120; i++)
            {
                Tick(tick++); long before = GC.GetAllocatedBytesForCurrentThread();
                restore(normal); request(normal, 3334, 0); apply(normal);
                allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Check(allocated == 0, "damage-scaled control and head routing allocate no managed memory per update");
            Console.WriteLine("Psychic strength: max-health thresholds, noncompounding slows, strong dash restraint, boss lift, head-only control, expiry and authority passed.");
        }
        finally
        {
            system.OnWorldUnload(); Array.Copy(saved, 0, GameMain.npc, 190, saved.Length);
            GameMain.netMode = savedMode; GameMain.worldSurface = savedSurface; gravityField.SetValue(null, savedGravity); Tick(savedTick);
        }
    }

    private static void CheckPsychicCastMotion()
    {
        foreach (int charged in new[] { 0, 1 })
        foreach (int facing in new[] { -1, 1 })
        foreach (Vector2 movement in new[] { new Vector2(0, -22), new Vector2(12, 19), new Vector2(-27, -11) })
        {
            Saria still = NewSaria(), moving = NewSaria();
            foreach (Saria cast in new[] { still, moving })
            {
                cast.ChannelAttack = charged;
                cast.Projectile.ai[0] = 2;
                cast.Projectile.spriteDirection = facing;
                cast.Projectile.scale = 1.25f;
                cast.Projectile.rotation = .31f;
                cast.AttackSequenceId = 8;
            }
            for (int tick = 0; tick < 28; tick++)
            {
                int frame = tick < 8 ? 45 : tick < 16 ? 47 : tick < 20 ? 49 : 50;
                moving.Projectile.Center += movement;
                foreach (Saria cast in new[] { still, moving })
                {
                    cast.Projectile.frame = frame;
                    Call(cast, "UpdatePsychicHandVisual");
                    Call(cast, "UpdatePsychicArmVisual");
                    Call(cast, "UpdatePsychicLegVisual");
                    Call(cast, "UpdatePsychicHeadVisual");
                }
                Array a = Get<Array>(still, "psychicArmLoops"), b = Get<Array>(moving, "psychicArmLoops");
                for (int i = 0; i < 3; i++)
                {
                    if (!Get<bool>(a.GetValue(i), "Active")) continue;
                    Vector2 relativeA = (Vector2)Call(still, "PsychicArmLoopCenter", i) - still.Projectile.Center;
                    Vector2 relativeB = (Vector2)Call(moving, "PsychicArmLoopCenter", i) - moving.Projectile.Center;
                    Check(Vector2.Distance(relativeA, relativeB) < .003f,
                        "fast flight preserves forming arm-ring positions relative to the caster");
                    Vector2 before = (Vector2)Call(moving, "PsychicArmLoopCenter", i);
                    moving.Projectile.Center += movement;
                    moving.Projectile.gfxOffY += 3f;
                    Check(Vector2.Distance((Vector2)Call(moving, "PsychicArmLoopCenter", i), before + movement + new Vector2(0, 3)) < .003f,
                        "draw-time arm rings include native movement and pose shifts after AI");
                    moving.Projectile.Center -= movement;
                    moving.Projectile.gfxOffY -= 3f;
                }
            }
            Check(Get<int>(moving, "psychicHeadAge") < 84 && Get<int>(moving, "psychicLegSpawned") == 3,
                "both ordinary and charged Psychic casts start the head and both leg rings");
            for (int i = 0; i < 8; i++)
            {
                Call(moving, "UpdatePsychicHandVisual"); Call(moving, "UpdatePsychicArmVisual");
            }
            Check(Get<bool>(moving, "psychicHandDetached"), "cluster still releases at the original travel limit");
            Vector2 finalCenter = (Vector2)Call(moving, "PsychicArmLoopCenter", 0);
            moving.Projectile.Center += new Vector2(400, -300);
            Check((Vector2)Call(moving, "PsychicArmLoopCenter", 0) == finalCenter,
                "released hand rings finish in world space without following later caster movement");
            foreach (Saria cast in new[] { still, moving })
            {
                cast.Projectile.frame = 0;
                for (int i = 0; i < 40; i++)
                {
                    Call(cast, "UpdatePsychicHandVisual"); Call(cast, "UpdatePsychicArmVisual"); Call(cast, "UpdatePsychicLegVisual");
                }
                Check(Get<Array>(cast, "psychicArmLoops").Cast<object>().All(loop => !Get<bool>(loop, "Active"))
                    && Get<Array>(cast, "psychicLegLoops").Cast<object>().All(loop => !Get<bool>(loop, "Active")),
                    "ordinary and charged cast rings fully expire");
            }
        }
        var charging = NewSaria();
        charging.Projectile.ai[0] = 2; charging.Projectile.frame = 48;
        charging.ChannelAttack = charging.IsCharging = charging.ChannelState = 1;
        Call(charging, "UpdatePsychicHeadVisual"); Call(charging, "UpdatePsychicArmVisual"); Call(charging, "UpdatePsychicLegVisual");
        Check(Get<int>(charging, "psychicHeadAge") == 84 && Get<int>(charging, "psychicArmSpawned") == 0
            && Get<int>(charging, "psychicLegSpawned") == 0, "holding charge does not repeat released-cast visuals");
        CheckPsychicHandEmission();
    }

    private static void CheckPsychicHandEmission()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            Saria cast = NewSaria();
            cast.Projectile.ai[0]=2; cast.Projectile.spriteDirection=facing;
            cast.AttackSequenceId=5;
            void Step(int frame)
            {
                cast.Projectile.frame=frame;
                Call(cast,"UpdatePsychicHandVisual"); Call(cast,"UpdatePsychicArmVisual");
            }
            Step(45); Step(47); Step(49);
            Array loops=Get<Array>(cast,"psychicArmLoops");
            float[] previousProgress=new float[3], previousRadius=new float[3], previousForward=new float[3], previousOpacity=new float[3];
            int[] identities=new int[3];
            int resets=0;
            for(int tick=0;tick<110;tick++)
            {
                Step(50);
                for(int i=0;i<3;i++)
                {
                    object loop=loops.GetValue(i);
                    float progress=Get<float>(loop,"EmissionProgress"), opacity=Get<float>(loop,"EmissionDrawOpacity");
                    float radius=Get<Vector2>(loop,"EmissionRadius").Y;
                    float forward=(Get<Vector2>(loop,"Center").X-Get<Vector2>(cast,"PsychicHandCenter").X)*facing;
                    object handle=Get<object>(loop,"Dust"); Dust carrier=Get<Dust>(handle,"Dust");
                    if(tick==0) identities[i]=carrier?.dustIndex ?? -1;
                    Check((carrier?.dustIndex ?? -1)==identities[i],"emission cycles retain the original arm-ring carrier");
                    if(tick>0 && progress<previousProgress[i])
                    {
                        Check(previousOpacity[i]==0f && opacity==0f,"a recycled contour's actual drawn alpha is zero on both sides, including initial binding");
                        resets++;
                    }
                    else if(tick>16)
                    {
                            Check(radius>previousRadius[i] && forward>previousForward[i],
                                "each visible outgoing contour grows and moves forward instead of orbiting or parking");
                    }
                    if(tick>16 && opacity>.1f)
                    {
                        Vector2 radii=Get<Vector2>(loop,"EmissionRadius");
                        float rotation=Get<float>(loop,"EmissionRotation");
                        float halfWidth=MathF.Sqrt(MathF.Pow(radii.X*MathF.Cos(rotation),2)+MathF.Pow(radii.Y*MathF.Sin(rotation),2));
                        Check(forward+8f-halfWidth<4.01f,"bright outgoing rings overlap the source instead of separating into a tube");
                    }
                    previousProgress[i]=progress; previousRadius[i]=radius; previousForward[i]=forward; previousOpacity[i]=opacity;
                }
            }
            Check(resets>=6,"a sustained cast exercises multiple staggered ring cycles");
            for(int tick=0;tick<12;tick++)
            {
                Step(0);
                for(int i=0;i<3;i++)
                {
                    object loop=loops.GetValue(i);
                    float progress=Get<float>(loop,"EmissionProgress");
                    Check(progress>=previousProgress[i],"cast exit drains current contours without restarting a cycle");
                    previousProgress[i]=progress;
                }
            }
            Check(loops.Cast<object>().All(loop=>!Get<bool>(loop,"Active")),"emission finish keeps the existing twelve-tick cleanup");
        }
        for(int exitPhase=0;exitPhase<36;exitPhase++)
        {
            Saria cast=NewSaria(); cast.Projectile.ai[0]=2; cast.AttackSequenceId=41;
            void Step(int frame)
            {
                cast.Projectile.frame=frame;
                Call(cast,"UpdatePsychicHandVisual"); Call(cast,"UpdatePsychicArmVisual");
            }
            Step(45); Step(47); Step(49);
            for(int tick=0;tick<60+exitPhase;tick++) Step(50);
            Array loops=Get<Array>(cast,"psychicArmLoops");
            float[] previous=loops.Cast<object>().Select(loop=>Get<float>(loop,"EmissionProgress")).ToArray();
            for(int tick=0;tick<12;tick++)
            {
                Step(0);
                for(int i=0;i<3;i++)
                {
                    float progress=Get<float>(loops.GetValue(i),"EmissionProgress");
                    Check(progress>=previous[i],"every exit boundary drains the last displayed cycle without birthing another ring");
                    previous[i]=progress;
                }
            }
        }
    }

    private sealed class PsychicDamageTickComplete : Exception { }

    private static void TickPsychicPelletDamage(Projectile projectile)
    {
        float priorRight = GameMain.rightWorld, priorBottom = GameMain.bottomWorld;
        MethodInfo ai = typeof(Projectile).GetMethod("AI", All);
        Action<Projectile> update = p => { p.ModProjectile.AI(); throw new PsychicDamageTickComplete(); };
        HookEndpointManager.Add(ai, update);
        try
        {
            GameMain.rightWorld = GameMain.bottomWorld = 8192;
            projectile.noEnchantmentVisuals = true;
            try { projectile.Update(projectile.whoAmI); }
            catch (PsychicDamageTickComplete) { return; }
            throw new InvalidOperationException("Native pellet update did not reach its AI.");
        }
        finally
        {
            HookEndpointManager.Remove(ai, update);
            GameMain.rightWorld = priorRight; GameMain.bottomWorld = priorBottom;
        }
    }

    // Every NPC carries PsychicFieldGlobalNPC in game, and Psychic reads the
    // barriers around its target from it; fixture NPCs get one the same way.
    private static NPC WithPsychicFieldState(NPC npc)
    {
        if (ModContent.GetInstance<SariaMod.NPCs.PsychicFieldGlobalNPC>() == null)
        {
            var template = new SariaMod.NPCs.PsychicFieldGlobalNPC();
            Set(template, "Index", (ushort)1); Register(template);
        }
        var state = new SariaMod.NPCs.PsychicFieldGlobalNPC();
        Set(state, "Index", (ushort)1);
        FieldInfo globals = typeof(NPC).GetField("globalNPCs", All);
        Array existing = (Array)globals.GetValue(npc) ?? Array.CreateInstance(globals.FieldType.GetElementType(), 0);
        Array entries = Array.CreateInstance(globals.FieldType.GetElementType(), existing.Length + 1);
        Array.Copy(existing, entries, existing.Length);
        entries.SetValue(Activator.CreateInstance(globals.FieldType.GetElementType(), All, null,
            new object[] { (ushort)1, state }, null), existing.Length);
        globals.SetValue(npc, entries);
        return npc;
    }
}
