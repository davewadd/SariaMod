using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

// What David wants free roam to be: three things to tell her, hits on her sickness meter, wounded, her cursed form,
// a barrier she trusts, a look at things that fits her form, no furniture under her feet.
internal static partial class SariaFreeRoamRuntimeTests
{
    private static void RunPlanTasks()
    {
        Number<SariaMod.Items.FlashBarrier>(901);
        Number<SariaCurseWhip>(902);
        if (Wants("order")) Orders();
        if (Wants("meter")) Meter();
        if (Wants("wounded")) WoundedLife();
        if (Wants("cursed")) CursedLife();
        if (Wants("whip")) Whips();
        if (Wants("pellets")) Pellets();
        if (Wants("reflect")) Reflecting();
        if (Wants("stroll")) Strolling();
        if (Wants("taste")) Tastes();
        if (Wants("furniture")) FurnitureTasks();
    }

    /// <summary>Gives a kind of projectile a number of its own, as loading the mod would.</summary>
    private static void Number<T>(int type) where T : ModProjectile, new()
    {
        var content = new T();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(content, new Projectile { type = type });
        Register(content);
    }

    private static string Condition() => Get<object>(saria, "Condition").ToString();
    private static void Settle() => Call(saria, "UpdateCondition", player, true);
    private static void Hits() { NextTick(); Call(saria, "TakeHits", player, true); }
    private static Vector2 Home => Get<Vector2>(saria, "RoamHome");

    // --- What she is told ---

    private static void Orders()
    {
        Begin("order", "Roam here, follow me and wait here do what they say, and she goes back to them after everything else.");
        foreach (int away in new[] { 30, 70, 400 })
            Task($"on guard she stays on her spot while her owner is {away} tiles away", () =>
            {
                Flat(700); Together(200, 197, 100, order: "Guard"); PutOwner(200 + away, 100);
                Watch watch = Run(1500, _ => OwnerKeys(0));
                return Math.Abs(At.X - 200) > 1 ? Fail("left her post", watch) : watch.Teleports > 0 ? Fail("teleported", watch) : null;
            });
        foreach (int side in new[] { -1, 1 })
            Task($"on guard she steps out of the way of a shot from the {(side < 0 ? "left" : "right")} and comes back", () =>
            {
                Flat(); Together(200, 197, 100, order: "Guard"); ClearShots(); Run(60, _ => OwnerKeys(0));
                int hits = 0; float moved = 0f;
                for (int volley = 0; volley < 6; volley++)
                {
                    Shoot(Middle + new Vector2(side * 420f, -30f), Aim(Middle + new Vector2(side * 420f, -30f), 7f));
                    Run(200, _ => OwnerKeys(0), _ => { hits += MoveShots(); moved = Math.Max(moved, Vector2.Distance(Feet, new Vector2(200 * 16f, 1600f))); });
                }
                ClearShots();
                Watch watch = Run(400, _ => OwnerKeys(0));
                return moved < 10f ? Fail("did not move at all", watch) : hits > 1 ? Fail($"was hit {hits} times of 6", watch) : Math.Abs(At.X - 200) > 1 ? Fail("did not come back to her post", watch) : null;
            });
        Task("on guard she looks at nothing else: no walks to a campfire or an animal", () =>
        {
            Meadow(); Together(250, 255, 120, order: "Guard"); PutSaria(StandNear(250, 120) ?? new Point(250, 120)); Order("Guard"); Creature(5, 262, 121, NPCID.Bunny, 0, 18, 20);
            Point start = At;
            Watch watch = Run(5000, _ => OwnerKeys(0));
            return Math.Abs(At.X - start.X) > 1 || watch.Turns > 0 ? Fail("wandered off", watch) : null;
        });
        foreach (int away in new[] { 40, 300 })
            Task($"told to roam here she stays around that place, her owner {away} tiles away", () =>
            {
                Flat(900); Together(400, 397, 100, order: "OnHerOwn"); PutOwner(400 + away, 100);
                float farthest = 0f; int moved = 0;
                Watch watch = Run(7200, _ => OwnerKeys(0), _ => { farthest = Math.Max(farthest, Math.Abs(At.X - 400)); if (Math.Abs(body.velocity.X) > 0.5f) moved++; });
                return farthest > 40f ? Fail($"went {farthest} tiles away from there", watch) : watch.Teleports > 0 ? Fail("teleported", watch) : moved < 600 ? Fail("hardly moved", watch) : null;
            });
        foreach (string order in new[] { "Guard", "OnHerOwn" })
            foreach (int far in new[] { 60, 130, 220 })
                Task($"{order}: carried {far} tiles away from her spot she walks back to it", () =>
                {
                    Flat(700); Together(200, 197, 100, order: order); PutSaria(new Point(200 + far, 100));
                    int left = far - (order == "Guard" ? 0 : 32); Watch watch = Run(200 + far * 9, _ => OwnerKeys(0));
                    return Math.Abs(At.X - 200) > (order == "Guard" ? 1 : 40) ? Fail("did not get back", watch) : watch.Teleports > 0 ? Fail("teleported", watch) : null;
                });
        Task("walled off from her spot she teleports to it instead of standing there for ever", () =>
        {
            Flat(700); Together(200, 197, 100, order: "Guard"); Block(260, 20, 262, 99); Block(320, 20, 322, 99); Block(260, 18, 322, 20); PutSaria(new Point(290, 100));
            Watch watch = Run(1500, _ => OwnerKeys(0)); return Math.Abs(At.X - 200) > 1 ? Fail("is still there", watch) : null;
        });
        Task("her owner eats yogurt at the other end of the world: she stays at her post", () =>
        {
            Flat(900); Together(200, 197, 100, order: "Guard"); PutOwner(600, 100);
            typeof(Item).GetProperty("ModItem", All).SetValue(player.inventory[0], new SariaMod.Items.zPearls.FrozenYogurt()); player.inventory[0].stack = 1;
            Watch watch = Run(300, _ => OwnerKeys(0)); if (Wish == "Treat") return "wants it from there"; return Math.Abs(At.X - 200) > 1 ? Fail("left", watch) : null;
        });
        Task("called back from a stroll she does not stroll off again at once", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off"); uint longAgo = unchecked((uint)GameMain.GameUpdateCount - 20000u); Set(company, "foughtAt", longAgo); Set(company, "settledAt", longAgo); Set(company, "settledSpot", player.Center); Set(saria, "strolls", true); Order("Off");
            for (int i = 0; i < 100; i++) { NextTick(); Call(saria, "UpdateStroll", player, fairy, true); } return Get<bool>(saria, "Strolls") ? "strolls again" : null;
        });
        foreach ((string order, bool from) in new[] { ("Off", false), ("Guard", true) })
            Task($"{order}: her aim starts from {(from ? "her" : "her owner")}", () =>
            {
                Flat(); Together(200, 150, 100, order: order); PutOwner(260, 100); Vector2 origin = Get<Vector2>(saria, "WaterAimRangeOrigin");
                return origin == (from ? body.Center : player.Center) ? null : "is measured from the wrong one";
            });
        foreach ((string order, bool fights) in new[] { ("Off", false), ("Guard", true) })
            Task($"{order}: an enemy outside her owner's picture is {(fights ? "" : "not ")}a target of her psychic attack", () =>
            {
                Flat(700); Together(200, 197, 100, order: order); PutOwner(500, 100); GameMain.projectile[0] = body; body.type = 903; Number<Saria>(903); player.ownedProjectileCounts = new int[GameMain.maxProjectileTypes < 1000 ? 1000 : GameMain.maxProjectileTypes]; player.ownedProjectileCounts[903] = 1;
                (GameMain.screenPosition, GameMain.screenWidth, GameMain.screenHeight) = (player.Center - new Vector2(960f, 540f), 1920, 1080); Creature(5, 210, 100);
                int target = (int)Inside("Psychic").GetMethod("FindTarget", All).Invoke(null, new object[] { player, body.Center });
                return target == (fights ? 5 : -1) ? null : $"found {target}";
            });
        Task("told the same again on another spot, that spot counts", () =>
        {
            Flat(700); Together(200, 197, 100, order: "Guard"); PutSaria(new Point(300, 100)); Order("Guard");
            Watch watch = Run(300, _ => OwnerKeys(0));
            return Math.Abs(At.X - 300) > 1 ? Fail("went back to the old one", watch) : null;
        });
        Task("she stands still and listens while they talk", () =>
        {
            Flat(); Together(200, 197, 100, order: "OnHerOwn"); Run(100, _ => OwnerKeys(0));
            saria.SariaTalking = true; Run(40, _ => OwnerKeys(0)); Vector2 before = Feet;
            Watch watch = Run(1200, _ => OwnerKeys(0));
            return Vector2.Distance(before, Feet) > 8f ? Fail("walked off", watch) : null;
        });
        Task("she only defends herself without the Heal Ball on guard and when badly wounded", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off");
            bool Fights() => Get<bool>(saria, "AttacksOnHerOwn");
            if (Fights()) return "while following";
            Order("OnHerOwn"); if (Fights()) return "while roaming";
            Order("Guard"); if (!Fights()) return "not on guard";
            Order("Off"); Wound(); return Fights() ? null : "not when wounded";
        });
        foreach (string order in new[] { "Off", "OnHerOwn", "Guard" })
            Task($"after her cursed form she does what she was told before: {order}", () =>
            {
                Flat(); Together(200, 197, 100, order: order); Vector2 home = Home;
                saria.SicknessBar = 0; Settle();
                if (Condition() != "CursedForm" || !Get<bool>(saria, "FreeRoaming")) return "did not turn";
                Order("Guard"); if (Get<object>(saria, "RoamOrder").ToString() != order) return "listened in her cursed form";
                Run(200, _ => OwnerKeys(0));
                saria.SicknessBar = 9000; Settle();
                if (Condition() != "Healthy") return "did not come back at 75 percent";
                return Get<object>(saria, "RoamOrder").ToString() != order || Get<bool>(saria, "FreeRoaming") != (order != "Off") || order != "Off" && Home != home ? "forgot it" : null;
            });
    }

    // --- Hits on her meter ---

    private static void Meter()
    {
        Begin("meter", "A hit costs her 60 percent of the share of their life it would have cost her owner, and only when she can be hit at all.");
        int LostTo(int damage, int life, int defense, float endurance)
        {
            Flat(); Together(200, 197, 100, order: "Guard");
            (player.statLifeMax2, player.statDefense, player.endurance) = (life, defense, endurance);
            NPC npc = Creature(5, 200, 100); npc.damage = damage;
            Hits();
            return 12000 - saria.SicknessBar;
        }
        foreach ((int damage, int life, int defense, float endurance) in new[] { (20, 100, 0, 0f), (20, 400, 0, 0f), (60, 400, 40, 0f), (60, 500, 20, 0.2f), (5, 100, 60, 0f), (900, 100, 0, 0f) })
            Task($"{damage} damage against {life} life, {defense} armor and {endurance:P0} reduction", () =>
            {
                int lost = LostTo(damage, life, defense, endurance);
                double taken = Math.Max(1, (damage - defense * 0.5) * (1 - endurance)), expected = Math.Min(1, taken / life) * 0.6 * 12000;
                return Math.Abs(lost - expected) > 2 ? $"lost {lost}, {expected:F0} is right" : null;
            });
        Task("a hostile shot counts like the game's own hits, twice its number", () =>
        {
            Flat(); Together(200, 197, 100, order: "Guard"); ClearShots();
            Shoot(Middle, Vector2.Zero); Hits(); ClearShots();
            int lost = 12000 - saria.SicknessBar;
            return Math.Abs(lost - 40 / 400.0 * 0.6 * 12000) > 2 ? $"lost {lost}" : null;
        });
        Task("she is safe for a moment after a hit, like a player", () =>
        {
            Flat(); Together(200, 197, 100, order: "Guard"); Creature(5, 200, 100).damage = 40;
            int hits = 0, last = saria.SicknessBar;
            for (int i = 0; i < 123; i++) { Hits(); if (saria.SicknessBar != last) hits++; last = saria.SicknessBar; }
            return hits == 3 ? null : $"was hit {hits} times in two seconds";
        });
        foreach ((string state, bool hurt) in new[] { ("Off", false), ("OnHerOwn", true), ("Guard", true), ("steered", true), ("cursed", false), ("teleporting", false) })
            Task($"{state}: she {(hurt ? "can" : "cannot")} be hurt", () =>
            {
                Flat(); Together(200, 197, 100, order: state is "OnHerOwn" or "Guard" or "teleporting" ? state == "teleporting" ? "Guard" : state : "Off");
                if (state == "steered") Set(saria, "_linkCableManual", true);
                if (state == "teleporting") Set(saria, "_inWallTeleportTimer", 20);
                if (state == "cursed") TurnCursed();
                Creature(5, 200, 100).damage = 40;
                int before = saria.SicknessBar; Hits();
                return saria.SicknessBar < before == hurt ? null : "is wrong";
            });
        foreach ((int age, bool hurts) in new[] { (30, false), (90, true) })
            Task($"a lance of the Empress of Light after {age} ticks {(hurts ? "hurts" : "only warns")}", () =>
            {
                Flat(); Together(200, 197, 100, order: "Guard"); ClearShots(); Shoot(Middle, Vector2.Zero); Projectile lance = GameMain.projectile.First(p => p.active && p.hostile);
                lance.type = ProjectileID.FairyQueenLance; lance.localAI[0] = age; Hits(); ClearShots(); return saria.SicknessBar < 12000 == hurts ? null : "is wrong";
            });
        Task("friendly, harmless and far away ones do nothing", () =>
        {
            Flat(); Together(200, 197, 100, order: "Guard");
            Creature(5, 200, 100, NPCID.Guide, 0, 18, 40, town: true).damage = 0; Creature(6, 200, 100, NPCID.Bunny, 0, 18, 20).damage = 0; Creature(7, 206, 100).damage = 40;
            Hits();
            return saria.SicknessBar == 12000 ? null : "was hurt";
        });
        Task("wounded at 20 percent, better again at 25, no flicker in between", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off");
            foreach ((int sickness, string expected) in new[] { (2401, "Healthy"), (2400, "Wounded"), (2700, "Wounded"), (3000, "Wounded"), (3001, "Healthy"), (2700, "Healthy"), (2000, "Wounded"), (1, "Wounded"), (0, "CursedForm") })
            {
                saria.SicknessBar = sickness; Settle();
                if (Condition() != expected) return $"{Condition()} at {sickness}";
            }
            return null;
        });
        Task("in her cursed form nothing but kills moves the meter", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off"); TurnCursed();
            Call(saria, "ChangeSickness", 12000); Call(saria, "ChangeSickness", -24);
            if (saria.SicknessBar != 0) return "sleep or a treat brought her back";
            Call(saria, "RefillByKill", new NPC()); int one = saria.SicknessBar;
            Call(saria, "RefillByKill", new NPC { boss = true }); int boss = saria.SicknessBar - one;
            Call(saria, "RefillByKilledPlayer");
            return one != 300 || boss != 3000 ? $"an enemy gave {one}, a boss {boss}" : saria.SicknessBar != 12000 ? "a player did not fill it" : null;
        });
        Task("kills only count in her cursed form", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off"); saria.SicknessBar = 5000; Call(saria, "RefillByKill", new NPC()); Call(saria, "RefillByKilledPlayer");
            return saria.SicknessBar == 5000 ? null : "healed her";
        });
        foreach (string state in new[] { "Healthy", "Wounded", "CursedForm" })
            foreach (string order in new[] { "Off", "OnHerOwn", "Guard" })
                Task($"{state} and {order} arrive together in the one byte", () =>
                {
                    Flat(); Together(200, 197, 100, order: order); Condition(state, 12000); Set(saria, "strolls", order == "Off");
                    var stream = new MemoryStream(); Call(saria, "WriteRoamState", new BinaryWriter(stream));
                    NewSaria(new Point(200, 100)); stream.Position = 0; Call(saria, "ReadRoamState", new BinaryReader(stream));
                    return stream.Length != 1 ? $"{stream.Length} bytes" : Condition() != state || Get<object>(saria, "RoamOrder").ToString() != order || Get<bool>(saria, "Strolls") != (order == "Off") ? "arrived wrong" : null;
                });
    }

    // --- Badly wounded ---

    private static void WoundedLife()
    {
        Begin("wounded", "Badly wounded she stays behind, only walks, and fights with very long pauses.");
        Task("her owner walks on and she does not follow", () =>
        {
            Flat(700); Together(200, 197, 100, order: "Off"); Wound();
            Watch watch = Run(1800, tick => OwnerKeys(tick < 900 ? 1 : 0));
            return Math.Abs(At.X - 200) > 36 ? Fail("came along", watch) : watch.Teleports > 0 ? Fail("teleported", watch) : null;
        });
        foreach (string place in new[] { "gap", "ledge", "platform" })
            Task($"an enemy drives her to a {place}: she never jumps or flies", () =>
            {
                Flat();
                if (place == "gap") Open(215, 100, 219, 112);
                if (place == "ledge") Block(214, 96, 260, 99);
                if (place == "platform") Platform(205, 240, 95);
                Together(208, 260, 100, order: "Off"); PutSaria(new Point(208, 100)); Wound();
                NPC npc = Creature(5, 188, 100);
                int flew = 0; float highest = Feet.Y;
                Watch watch = Run(1500, _ => Hunts(npc, 1f), _ => { if (Get<bool>(Get<object>(saria, "roamKeys"), "Flying")) flew++; highest = Math.Min(highest, Feet.Y); });
                return flew > 0 ? Fail($"flew for {flew} ticks", watch) : watch.Jumps > 0 ? Fail($"jumped {watch.Jumps} times", watch) : highest < 99 * 16f - 4f ? Fail("got up in the air", watch) : null;
            });
        Task("her owner comes with frozen yogurt: she walks up to them", () =>
        {
            Flat(); Together(214, 260, 100, order: "Off"); PutSaria(new Point(214, 100)); Wound(); PutOwner(200, 100);
            typeof(Item).GetProperty("ModItem", All).SetValue(player.inventory[0], new SariaMod.Items.zPearls.FrozenYogurt()); player.inventory[0].stack = 1;
            Watch watch = Run(1400, _ => OwnerKeys(0));
            return Vector2.Distance(body.Center, player.Center + new Vector2(20f * player.direction, -15f)) > 20f ? Fail("did not come", watch) : null;
        });
        Task("eight seconds between two attacks", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off"); Wound(); Set(saria, "CantAttackTimer", 60);
            body.ai[0] = 1f; Call(saria, "PaceWoundedAttacks", true);
            if (Get<int>(saria, "CantAttackTimer") != 60) return "paused in the middle of an attack";
            body.ai[0] = 0f; Call(saria, "PaceWoundedAttacks", true); int pause = Get<int>(saria, "CantAttackTimer");
            Wound(false); body.ai[0] = 1f; Set(saria, "CantAttackTimer", 60); Call(saria, "PaceWoundedAttacks", true); body.ai[0] = 0f; Call(saria, "PaceWoundedAttacks", true);
            return pause != 480 ? $"waits {pause} ticks" : Get<int>(saria, "CantAttackTimer") != 60 ? "waits when healthy too" : null;
        });
    }

    // --- Her cursed form ---

    private static void CursedLife()
    {
        Begin("cursed", "In her cursed form she walks after her owner without a pause, whatever they do.");
        foreach (int away in new[] { 12, 40, 80 })
            Task($"her owner stands {away} tiles away: she walks up to them", () =>
            {
                Flat(); Together(200, 200 + away, 100, order: "Off"); TurnCursed();
                float fastest = 0f;
                Watch watch = Run(away * 14 + 200, _ => OwnerKeys(0), _ => fastest = Math.Max(fastest, Math.Abs(body.velocity.X)));
                return Apart > 3f ? Fail("did not get there", watch) : fastest > 2.2f ? Fail($"ran at {fastest:F1}", watch) : watch.Jumps > 0 || watch.Starts > 2 ? Fail("jumped or paused", watch) : null;
            });
        Task("she keeps after an owner who runs up and down", () =>
        {
            Flat(); Together(200, 215, 100, order: "Off"); TurnCursed();
            int near = 0;
            Watch watch = Run(2400, tick => OwnerKeys(tick / 240 % 2 == 0 ? 1 : -1), _ => { if (Apart < 26f) near++; });
            return near < 2000 ? Fail($"near them for {near} of 2400 ticks", watch) : null;
        });
        Task("after an owner who runs away over hills she walks without ever stopping to think", () =>
        {
            Meadow(); Together(60, 66, 100, order: "Off"); PutSaria(StandNear(60, 110) ?? new Point(60, 110)); PutOwner(66, (StandNear(66, 110) ?? new Point(66, 110)).Y); TurnCursed();
            Run(60, _ => OwnerKeys(0));
            int still = 0; float from = Feet.X;
            Watch watch = Run(1200, tick => OwnerKeys(1, tick % 90 < 20), _ => { if (Math.Abs(body.velocity.X) < 0.6f && Apart > 5f) still++; });
            return watch.Teleports > 0 ? Fail("teleported", watch) : still > 90 ? Fail($"stood still for {still} ticks", watch) : Feet.X - from < 100 * 16f ? Fail($"only got {(Feet.X - from) / 16f:F0} tiles far", watch) : null;
        });
        Task("a crowd in between does not stop her or make her turn", () =>
        {
            Flat(); Together(200, 240, 100, order: "Off"); TurnCursed();
            for (int i = 0; i < 6; i++) Creature(5 + i, 212 + i * 3, 100);
            Watch watch = Run(900, _ => OwnerKeys(0));
            return Apart > 3f ? Fail("did not get there", watch) : watch.Turns > 0 ? Fail("turned around", watch) : null;
        });
        Task("over a ledge she cannot climb she does not stop for ever", () =>
        {
            Flat(); Block(220, 92, 260, 99); Together(200, 235, 92, order: "Off"); PutSaria(new Point(200, 100)); TurnCursed();
            Watch watch = Run(1600, _ => OwnerKeys(0));
            return Apart > 9f ? Fail("lost them", watch) : watch.Jumps > 0 ? Fail("jumped", watch) : null;
        });
        Task("her owner is dead: she does not teleport to the body and does not stop being there", () =>
        {
            Flat(700); Together(200, 400, 100, order: "Off"); TurnCursed(); player.dead = true;
            Watch watch = Run(600);
            return watch.Teleports > 0 ? Fail("teleported", watch) : !body.active ? "is gone" : null;
        });
        Task("an attack she was charging is gone when she turns", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off"); body.ai[0] = 2f; body.ai[1] = 30f; body.frame = 50; saria.ChannelAttack = 1; saria.ChannelState = 40; saria.ChannelTime = 60; saria.IsCharging = 1;
            saria.SicknessBar = 0; Settle();
            return body.ai[0] != 0f || saria.ChannelAttack != 0 || saria.ChannelState != 0 || saria.ChannelTime != 0 || saria.ChangeForm != 0 ? "is still there" : null;
        });
        Task("only her whips hit, not her body", () => { Flat(); Together(200, 197, 100, order: "Off"); TurnCursed(); return saria.CanHitNPC(Creature(5, 201, 100)) == false ? null : "hits by touch"; });
        Task("nobody steers her, sleeps her or talks her down", () =>
        {
            Flat(); Together(200, 240, 100, order: "Off"); TurnCursed();
            Set(saria, "Sleep", true); saria.SariaTalking = true; Set(saria, "Eating", 4);
            Watch watch = Run(300, _ => OwnerKeys(0));
            return Apart > 30f ? Fail("stood still", watch) : null;
        });
    }

    // --- The whips ---

    private static readonly Type Whip = Inside("SariaCurseWhip");

    private static List<Vector2> SwingAt(Vector2 root, Vector2 toward, float time)
    {
        var points = new List<Vector2>();
        Whip.GetMethod("FillSwing", All).Invoke(null, new object[] { points, root, toward, time });
        return points;
    }

    private static Vector2[] Tips => (Vector2[])Whip.GetField("RestingTips", All).GetValue(null);

    private static void Whips()
    {
        Begin("whip", "Six whips move like the game's own, reach what they aim at, and always cost a fifth of her owner's life.");
        var root = new Vector2(1000f, 1000f);
        foreach (int degrees in new[] { 0, 45, 90, 135, 180, 225, 270, 315 })
            Task($"a swing at {degrees} degrees passes through its target and comes back", () =>
            {
                Vector2 toward = MathHelper.ToRadians(degrees).ToRotationVector2() * 120f;
                float nearest = float.MaxValue, longest = 0f;
                for (int tick = 7; tick < 28; tick++)
                    foreach (Vector2 point in SwingAt(root, toward, tick / 32f)) { nearest = Math.Min(nearest, Vector2.Distance(point, root + toward)); longest = Math.Max(longest, Vector2.Distance(point, root)); }
                float left = SwingAt(root, toward, 1f).Max(point => Vector2.Distance(point, root));
                return nearest > 16f ? $"misses it by {nearest:F0} px" : longest > 300f ? $"reaches {longest:F0} px" : left > 4f ? $"is still {left:F0} px long at the end" : null;
            });
        Task("she grows six of them, with six different places for their tips", () => (int)Whip.GetField("Count", All).GetRawConstantValue() == 6 && Tips.Distinct().Count() == 6 ? null : "not six");
        Task("two rise above her head, two reach to her sides, two down to her feet", () =>
        {
            float head = -45f, feet = 30f;
            return Tips.Count(t => t.Y < head) == 2 && Tips.Count(t => Math.Abs(t.Y) < 15f && Math.Abs(t.X) > 40f) == 2 && Tips.Count(t => t.Y > feet) == 2 && Tips.Sum(t => t.X) == 0f ? null : "in the wrong places";
        });
        foreach (int side in new[] { 1, -1 })
            foreach ((int frame, float x, float y) in new[] { (0, 72f, 33f), (2, 72f, 37f), (13, 72f, 35f), (36, 72f, 33f), (40, 76f, 37f), (42, 76f, 35f), (97, 74f, 37f) })
                Task($"frame {frame + 1}, facing {(side > 0 ? "right" : "left")}: they start at her horn", () =>
                {
                    // Where the horn's own pixels are in her 128 by 80 picture, which is drawn around her middle and one pixel lower.
                    Flat(); Together(200, 197, 100, facing: side); body.frame = frame; body.spriteDirection = side;
                    var horn = (Vector2)Inside("SariaHornComposite").GetMethod("PositionOn", All).Invoke(null, new object[] { body });
                    Vector2 expected = body.Center + new Vector2((x - 64f) * side, y - 40f + 1f);
                    return Vector2.Distance(horn, expected) > 0.5f ? $"starts {horn - body.Center} from her middle, the horn is at {expected - body.Center}" : null;
                });
        Task("they are drawn behind her, not over her", () =>
        {
            var whip = new SariaCurseWhip(); var projectile = new Projectile { whoAmI = 7 }; typeof(ModProjectile).GetProperty("Entity", All).SetValue(whip, projectile); whip.SetDefaults();
            var lists = Enumerable.Range(0, 5).Select(_ => new List<int>()).ToArray(); whip.DrawBehind(7, lists[0], lists[1], lists[2], lists[3], lists[4]);
            return projectile.hide && lists[2].SequenceEqual(new[] { 7 }) && lists.Sum(l => l.Count) == 1 ? null : "are drawn somewhere else";
        });
        foreach ((float endurance, int amount) in new[] { (0f, 20), (0.25f, 20), (0.5f, 200) })
            Task($"{amount} of life is what it costs, with {endurance:P0} damage reduction", () =>
            {
                // The game's own order: reduction comes after the exact damage.
                int damage = (int)Math.Ceiling(amount / Math.Max(0.1f, 1f - endurance)), taken = (int)((double)(1f - endurance) * damage);
                return Math.Abs(taken - amount) > 1 ? $"costs {taken}" : null;
            });
        Task("only during her whips does armor not count", () =>
        {
            Flat(); Together(200, 197, 100);
            bool Exact(int kind)
            {
                int damage = 20, direction = 1, slot = -1; bool crit = false, custom = false, sound = true, gore = true; GameMain.projectile[350] = new Projectile { whoAmI = 350, type = kind }; Terraria.DataStructures.PlayerDeathReason reason = Terraria.DataStructures.PlayerDeathReason.ByProjectile(0, 350);
                company.PreHurt(false, false, ref damage, ref direction, ref crit, ref custom, ref sound, ref gore, ref reason, ref slot); return custom;
            }
            return Exact(ProjectileID.WoodenArrowHostile) ? "always" : Exact(902) ? null : "not even then";
        });
    }

    // --- Her psychic pellets ---

    private static void Pellets()
    {
        Begin("pellets", "Her psychic pellets circle Saria while she is on her own, and do not wait for the Heal Ball where she fights without it.");
        Type group = Inside("PsychicPelletGroup");
        bool Ask(string what) => (bool)group.GetMethod(what, All).Invoke(null, new object[] { player, saria });
        void Hold(bool ball) { player.inventory[0].type = ball ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock; player.inventory[0].stack = 1; player.selectedItem = 0; }
        foreach ((string state, bool ball, bool circlesHer, bool stows) in new[]
        {
            ("Off", true, false, false), ("Off", false, true, true),          // following: at the cursor, and put away without the ball
            ("OnHerOwn", true, true, false), ("OnHerOwn", false, true, true), // roaming she only fights with the ball
            ("Guard", true, true, false), ("Guard", false, true, false),
            ("wounded", true, true, false), ("wounded", false, true, false),
        })
            Task($"{state}, {(ball ? "with" : "without")} the Heal Ball in hand: they circle {(circlesHer ? "Saria" : "the cursor")} and {(stows ? "are called back" : "stay out")}", () =>
            {
                Flat(); Together(200, 150, 100, order: state == "wounded" ? "Off" : state); if (state == "wounded") Wound(); Hold(ball);
                (GameMain.screenPosition, GameMain.mouseX, GameMain.mouseY) = (new Vector2(5000f, 900f), 300, 200);
                if (Ask("StaysWithSaria") != circlesHer) return "circle the wrong one"; if (Ask("ShouldStow") != stows) return stows ? "stay out" : "are called back";
                var center = (Vector2)group.GetMethod("GetDestination", All).Invoke(null, new object[] { player, saria });
                return center == body.Center == circlesHer ? null : $"their middle is at {center}, she is at {body.Center}";
            });
    }

    // --- Her barrier ---

    private static void Reflecting()
    {
        Begin("reflect", "With her barrier ready she lets shots come, but still gets out of the way of bodies.");
        void Barrier(float phase, float parent = 19f)
        {
            int type = ModContent.ProjectileType<SariaMod.Items.FlashBarrier>();
            var barrier = new Projectile { whoAmI = 300, active = true, type = type, owner = 0, width = 88, height = 88 };
            var mod = new SariaMod.Items.FlashBarrier(); typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, barrier); typeof(Projectile).GetProperty("ModProjectile", All).SetValue(barrier, mod);
            (barrier.ai[0], barrier.ai[1]) = (phase, parent); barrier.Center = body.Center; GameMain.projectile[300] = barrier;
        }
        (int Moved, bool Trusts) Under(float? phase)
        {
            Flat(); Together(200, 197, 100, order: "Guard"); ClearShots(); Run(60, _ => OwnerKeys(0));
            int moved = 0; bool trusts = true;
            for (int volley = 0; volley < 5; volley++)
            {
                Shoot(Middle + new Vector2(420f, 0f), new Vector2(-7f, 0f));
                Run(80, _ => { if (phase is float ready) Barrier(ready); OwnerKeys(0); trusts &= Get<bool>(saria, "ReflectsShots") == (phase >= 0f); }, _ => { MoveShots(); if (KeyX != 0 || !Footed) moved++; });
            }
            ClearShots(); GameMain.projectile[300].active = false;
            return (moved, trusts);
        }
        foreach ((float? phase, string name, bool calm) in new (float?, string, bool)[] { (0f, "saved up", true), (120f, "active", true), (-100f, "used up", false), (null, "not there", false) })
            Task($"barrier {name}: she {(calm ? "stays where she is" : "dodges")}", () =>
            {
                (int moved, bool trusts) = Under(phase);
                return !trusts ? "thinks something else of it" : calm ? moved > 0 ? $"moved for {moved} ticks" : null : moved < 20 ? "did not dodge" : null;
            });
        Task("with the barrier ready she still steps out of the way of a charging body", () =>
        {
            Flat(); Together(200, 197, 100, order: "Guard"); Run(60, _ => OwnerKeys(0));
            NPC npc = Creature(5, 240, 99, NPCID.EyeofCthulhu, 30, 40, 40); npc.noGravity = npc.boss = true; int moved = 0;
            Run(120, tick => { Barrier(0f); npc.velocity = tick < 20 ? Vector2.Zero : new Vector2(-9f, 0f); npc.position += npc.velocity; OwnerKeys(0); }, tick => { if (Trace && tick % 10 == 0) Console.WriteLine($"    {Describe()} npc {npc.Center} keys {KeyX}"); if (KeyX != 0 || !Footed) moved++; });
            GameMain.projectile[300].active = false;
            return moved < 5 ? "stood still" : null;
        });
        Task("a barrier protects her from the hit itself too", () =>
        {
            Flat(); Together(200, 197, 100, order: "Guard"); ClearShots(); Barrier(0f); Shoot(Middle, Vector2.Zero); Hits(); int with = saria.SicknessBar;
            GameMain.projectile[300].active = false; Hits(); ClearShots();
            return with != 12000 ? "was hurt behind it" : saria.SicknessBar == 12000 ? "was not hurt without it" : null;
        });
        Task("someone else's barrier is not hers", () => { Flat(); Together(200, 197, 100, order: "Guard"); Barrier(0f, 77f); bool trusts = Get<bool>(saria, "ReflectsShots"); GameMain.projectile[300].active = false; return trusts ? "trusts it" : null; });
        Task("following her owner it stays with them, on her own it goes with her", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off"); bool follows = (bool)Call(saria, "CarriesBarrier", player, fairy);
            Order("Guard"); return follows || !(bool)Call(saria, "CarriesBarrier", player, fairy) ? "is in the wrong place" : null;
        });
    }

    // --- By herself after a quiet time ---

    private static void Strolling()
    {
        Begin("stroll", "After a long quiet time she looks around by herself, and anything serious brings her back.");
        void Wait(int ticks, Action each = null) { for (int i = 0; i < ticks; i++) { NextTick(); each?.Invoke(); Call(saria, "UpdateStroll", player, fairy, true); } }
        bool Strolls() => Get<bool>(saria, "FreeRoaming");
        void Start() { Flat(); Together(200, 197, 100, order: "Off"); Call(company, "Fought"); }
        void Quiet() { Start(); Wait(60 * 60 * 3 + 60); }
        Task("not yet after two and a half minutes, but after three", () => { Start(); Wait(9000); if (Strolls()) return "too early"; Wait(1900); return Strolls() ? null : "did not start"; });
        Task("a weak enemy nearby does not keep her", () => { Start(); Wait(11000, () => Creature(5, 215, 100).damage = 10); return Strolls() ? null : "did not start"; });
        Task("a strong one does", () => { Start(); Wait(11000, () => Creature(5, 215, 100).damage = 90); return Strolls() ? "started" : null; });
        Task("an owner who keeps walking is followed", () => { Start(); Wait(12000, () => { if (GameMain.GameUpdateCount % 1200 == 0) PutOwner(player.Center.X < 240 * 16f ? 300 : 197, 100); }); return Strolls() ? "started" : null; });
        foreach (string why in new[] { "a fight", "a strong enemy", "her owner leaving", "a blood moon", "an order" })
            Task($"{why} ends it", () =>
            {
                Quiet(); if (!Strolls()) return "never started";
                if (why == "a fight") Call(company, "Fought");
                if (why == "a strong enemy") Creature(5, 230, 100).damage = 90;
                if (why == "her owner leaving") PutOwner(260, 100);
                if (why == "a blood moon") GameMain.bloodMoon = true;
                if (why == "an order") Order("Off"); else Wait(21);
                bool still = Strolls(); GameMain.bloodMoon = false;
                return still ? "went on" : null;
            });
    }

    // --- What fits her form ---

    private static void Tastes()
    {
        Begin("taste", "What she does about her surroundings makes sense for the form she is in, and she looks at what she looks at.");
        foreach ((int form, bool minds) in new[] { (0, true), (1, false), (2, true), (3, false), (4, true), (5, true) })
            Task($"form {form} {(minds ? "goes under a roof" : "does not mind")} when it rains", () =>
            {
                Day day = Spend(5400, form: form, rain: true);
                float covered = day.Covered / 5400f;
                return minds ? covered > 0.6f ? null : $"under a roof {covered:P0} of the time" : covered < 0.5f ? null : $"hid {covered:P0} of the time";
            });
        Task("water has no interest in a campfire, fire has a lot", () =>
        {
            Type taste = Inside("SariaRoamTaste"); float In(int tile, int form) => (float)taste.GetMethod("InterestIn", All).Invoke(null, new object[] { tile, form });
            return In(TileID.Campfire, 1) > 0f || In(TileID.Campfire, 2) <= In(TileID.Campfire, 0) || In(TileID.FishBowl, 1) <= In(TileID.FishBowl, 0) ? "wrong" : null;
        });
        Task("she stands before a thing with one arm up, legs proper, and her eyes on it", () =>
        {
            Meadow(); Together(240, 243, 120, form: 2, order: "OnHerOwn"); PutSaria(StandNear(240, 120) ?? new Point(240, 120));
            var animator = saria.IdleAnimator; animator.IsActive = true; int posed = 0, gazed = 0, seen = 0;
            Run(9000, _ => OwnerKeys(0), tick =>
            {
                animator.IsActive = body.velocity.LengthSquared() < 0.05f; body.frame = tick / 6 % 4; animator.Update(body, 2);
                if (!Get<bool>(Mind, "Observes")) { seen = 0; return; }
                if (++seen < 130) return;
                gazed++; if (animator.CurrentArmState == SariaIdleAnimator.ArmState.Up && animator.CurrentLegState == SariaIdleAnimator.LegState.Proper) posed++;
            });
            return gazed < 60 ? "never looked at anything for long" : posed < gazed * 0.9f ? $"in the pose for {posed} of {gazed} ticks" : null;
        });
        Task("her eyes follow what moves, not her owner", () =>
        {
            Flat(); Together(200, 180, 100); var animator = saria.IdleAnimator; animator.IsActive = true; NPC npc = Creature(5, 215, 100, NPCID.Bunny, 0, 18, 20);
            Call(animator, "Gaze", npc.Center, (short)5, true); for (int i = 0; i < 40; i++) animator.UpdateEyeOffsetVisual(body, 0);
            float right = Get<Vector2>(animator, "_eyeFreeOffset").X; npc.position.X -= 40 * 16f; for (int i = 0; i < 40; i++) animator.UpdateEyeOffsetVisual(body, 0);
            float left = Get<Vector2>(animator, "_eyeFreeOffset").X; return right < 0.5f || left > -0.5f ? $"looks {right:F1}, then {left:F1}" : animator.IsEyeFreeMode ? "counts as looking at her owner" : null;
        });
        Task("a sneeze that is due ends the pose", () =>
        {
            Flat(); Together(200, 180, 100); var animator = saria.IdleAnimator; animator.IsActive = true; Call(animator, "Gaze", Middle + new Vector2(200f, 0f), (short)-1, true);
            Set(animator, "_sneezeQueued", true); Call(animator, "Gaze", Middle + new Vector2(200f, 0f), (short)-1, true); return Get<bool>(animator, "_observes") ? "goes on posing" : null;
        });
        Task("what she looks at arrives in other games", () =>
        {
            Flat(); Together(200, 180, 100); var animator = saria.IdleAnimator; animator.IsActive = true; Call(animator, "Gaze", new Vector2(3000f, 1500f), (short)-1, true);
            var stream = new MemoryStream(); animator.Write(new BinaryWriter(stream)); var other = new SariaIdleAnimator(); stream.Position = 0; other.Read(new BinaryReader(stream));
            return stream.Position != stream.Length ? "left bytes unread" : !Get<bool>(other, "_observes") || Vector2.Distance(Get<Vector2>(other, "GazePoint"), new Vector2(3000f, 1500f)) > 16f ? "arrived wrong" : null;
        });
    }

    // --- Furniture ---

    private static void FurnitureTasks()
    {
        Begin("furniture", "Tables, benches and shelves are not a floor. Only where there is nothing else does she stand on them.");
        void Table(int left, int right, int top) { for (int x = left; x <= right; x++) { Block(x, top, x, top, TileID.Tables); } }
        void Bench(int left, int right, int top) { for (int x = left; x <= right; x++) { Block(x, top, x, top, TileID.WorkBenches); } }
        int OnTop() => GameMain.tile[At.X, At.Y].HasTile && GameMain.tileSolidTop[GameMain.tile[At.X, At.Y].TileType] && Footed && At.Y < 100 ? 1 : 0;
        Watch Walk(Action build, int from, int to, out int on, string order = "WithOwner", int ticks = 700)
        {
            Flat(); build(); Together(from, to, 100, order: order); int count = 0;
            Watch watch = Run(ticks, _ => OwnerKeys(0), _ => { int top = OnTop(); if (top > 0 && Trace && count % 20 == 0) Console.WriteLine($"    on it: {Wish} {Describe()} place {Get<Point>(Get<object>(Mind, "travel"), "Place")}"); count += top; }); on = count; return watch;
        }
        foreach (int length in new[] { 3, 6, 12 })
            Task($"she walks past a row of tables {length} long, not over it", () => { Watch watch = Walk(() => Table(205, 204 + length, 98), 198, 230, out int on); return on > 0 ? Fail($"stood on them for {on} ticks", watch) : watch.Jumps > 0 ? Fail("jumped", watch) : Apart > 9f ? Fail("did not get past", watch) : null; });
        Task("nor over workbenches", () => { Watch watch = Walk(() => Bench(205, 212, 99), 198, 230, out int on); return on > 0 ? Fail($"stood on them for {on} ticks", watch) : watch.Jumps > 0 ? Fail("jumped", watch) : null; });
        Task("roaming a furnished room for five minutes she never gets on anything", () => { Watch watch = Walk(() => { Table(190, 192, 98); Table(204, 206, 98); Bench(196, 197, 99); Table(212, 220, 98); }, 200, 260, out int on, "OnHerOwn", 18000); return on > 0 ? Fail($"stood on it for {on} ticks", watch) : null; });
        Task("over lava, with only tables to stand on, she uses them", () =>
        {
            Flat(); Open(205, 100, 225, 108); Liquid(205, 104, 225, 108, LiquidID.Lava); Table(209, 212, 100); Table(217, 220, 100);
            Together(200, 232, 100); Watch watch = Run(900, _ => OwnerKeys(0)); return Apart > 9f ? Fail("did not get across", watch) : null;
        });
    }
}
