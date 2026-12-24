using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.Items.zPearls;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// What she notices, what she does about enemies, how she spends time alone, her special states and other players' games.
internal static partial class SariaFreeRoamRuntimeTests
{
    // --- Other creatures, moved here in the simplest way ---

    private static NPC Creature(int slot, int x, int y, int type = NPCID.Zombie, int damage = 20, int width = 24, int height = 42, bool town = false)
    {
        var npc = new NPC { whoAmI = slot, active = true, type = type, damage = damage, life = 200, lifeMax = 200, width = width, height = height, friendly = town, townNPC = town };
        npc.position = new Vector2(x * 16f - width / 2f, y * 16f - height);
        return GameMain.npc[slot] = npc;
    }

    private static void Hunts(NPC npc, float speed, bool flies = false)
    {
        if (!npc.active) return;
        Vector2 to = Middle - npc.Center;
        if (flies)
        {
            // Flying enemies turn off after a hit and come back.
            if (npc.localAI[3] > 0f) npc.localAI[3]--;
            else if (Touches(npc)) { npc.localAI[3] = 50f; npc.velocity = new Vector2(-Math.Sign(to.X) * speed, -speed * 0.7f); }
            else npc.velocity = to.Length() < 4f ? Vector2.Zero : Vector2.Normalize(to) * speed;
        }
        else
        {
            npc.velocity.X = Math.Abs(to.X) < 4f ? 0f : Math.Sign(to.X) * speed;
            npc.velocity.Y = Math.Min(10f, npc.velocity.Y + 0.4f);
            npc.velocity = Collision.TileCollision(npc.position, npc.velocity, npc.width, npc.height);
        }
        npc.position += npc.velocity;
    }

    private static bool Touches(NPC npc) => npc.active && npc.Hitbox.Intersects(new Rectangle((int)Feet.X - 11, (int)Feet.Y - 40, 22, 40));
    private static bool Notices(int npc) => ((Array)Get<object>(Get<object>(Mind, "senses"), "known")).Cast<object>().Any(s => Get<object>(s, "Kind").ToString() != "None" && Get<short>(s, "Npc") == npc && Get<bool>(s, "Noticed"));
    private static bool Knows(int npc) => ((Array)Get<object>(Get<object>(Mind, "senses"), "known")).Cast<object>().Any(s => Get<object>(s, "Kind").ToString() != "None" && Get<short>(s, "Npc") == npc);

    // --- What she notices ---

    private static void SensesTasks()
    {
        Begin("senses", "She only knows what she can see or hear: no reaction to hidden enemies, a short moment to notice new ones, and a real search when her owner is out of sight.");
        int NoticedAfter(int limit)
        {
            // Counted from the moment she sees it: a glimpse is not yet noticing.
            int seen = 0;
            for (int tick = 1; tick <= limit; tick++) { Live(); if (seen == 0 && Knows(5)) seen = tick; if (Notices(5)) return seen == tick ? 0 : tick; }
            return -1;
        }
        foreach (int side in new[] { -1, 1 })
        {
            Task($"an enemy in front, 14 tiles to the {(side < 0 ? "left" : "right")}, is noticed after a short moment", () =>
            {
                Flat(); Together(200, 200 - side * 3, 100, facing: side); Run(10);
                Creature(5, 200 + side * 14, 100);
                int after = NoticedAfter(120);
                return after is >= 12 and <= 45 ? null : $"noticed after {after} ticks";
            });
            Task($"the same enemy behind her back to the {(side < 0 ? "left" : "right")} is not", () =>
            {
                Flat(); Together(200, 200 - side * 3, 100, facing: -side); Run(10);
                Creature(5, 200 + side * 14, 100);
                int after = NoticedAfter(45);
                return after < 0 ? null : $"noticed it after {after} ticks without turning around";
            });
        }
        Task("an enemy five tiles behind her is heard", () =>
        {
            Flat(); Together(200, 204, 100); Run(10);
            Creature(5, 195, 100);
            int after = NoticedAfter(120);
            return after is >= 12 and <= 45 ? null : $"noticed after {after} ticks";
        });
        Task("an enemy walking up and down behind a wall leaves her calm", () =>
        {
            Flat(); Block(205, 60, 206, 99); Together(200, 197, 100);
            NPC npc = Creature(5, 212, 100);
            Watch watch = Run(400, tick => npc.position.X += tick / 60 % 2 == 0 ? -1.2f : 1.2f);
            return Knows(5) ? Fail("knows about it", watch) : Clumsy(watch);
        });
        Task("an enemy 60 tiles away is too far to bother her", () =>
        {
            Flat(); Together(200, 197, 100); Creature(5, 262, 100);
            return NoticedAfter(200) is var after && after < 0 ? null : $"noticed after {after} ticks";
        });
        Task("it goes behind a wall: she still minds it for a moment, and has forgotten it ten seconds later", () =>
        {
            Flat(); Block(216, 60, 217, 99); Together(200, 197, 100);
            NPC npc = Creature(5, 212, 100);
            Run(60);
            if (!Notices(5)) return "never noticed it";
            npc.position.X = 230 * 16f;
            Run(60);
            if (!Knows(5)) return "forgot it within a second";
            Run(560);
            return Knows(5) ? "still minds it after ten seconds" : null;
        });
        Task("it dies where she cannot see it: she does not know that", () =>
        {
            Flat(); Block(216, 60, 217, 99); Together(200, 197, 100);
            NPC npc = Creature(5, 212, 100);
            Run(60);
            npc.position.X = 230 * 16f;
            Run(20);
            for (int y = 60; y < 100; y++) for (int x = 206; x < 216; x++) Block(x, y, x, y);  // and the place where it was is hidden as well
            npc.active = false;
            Run(30);
            return Knows(5) ? null : "knew at once that it was gone";
        });
        Task("a rabbit and a town person are looked at, not run from", () =>
        {
            Flat(); Together(200, 197, 100);
            Creature(5, 206, 100, NPCID.Bunny, 0, 18, 20); Creature(6, 209, 100, NPCID.Guide, 0, 18, 40, town: true);
            var wishes = new HashSet<string>();
            Run(400, _ => wishes.Add(Wish));
            return wishes.Contains("GetAway") ? "ran away" : Notices(5) && Notices(6) ? null : "did not notice them";
        });
        foreach (int side in new[] { -1, 1 })
            Task($"her owner disappears behind a wall on the {(side < 0 ? "left" : "right")}: she goes where she last saw them, then finds them", () =>
            {
                // A hall with a wall across it. The only way past is a passage under the wall.
                Flat();
                Block(140, 70, 260, 84);
                Block(200 + Math.Min(side * 10, side * 11), 85, 200 + Math.Max(side * 10, side * 11), 99);
                Open(200 + Math.Min(side * 7, side * 14), 100, 200 + Math.Max(side * 7, side * 14), 104);
                Block(200 + Math.Min(side * 10, side * 11), 100, 200 + Math.Max(side * 10, side * 11), 100);
                Together(200, 200 + side * 3, 100, facing: side);
                Run(60);
                PutOwner(200 + side * 6, 100); Run(20);
                Run(18, _ => { player.velocity = new Vector2(side * 16f, 0f); player.position += player.velocity; });
                player.velocity = Vector2.Zero;
                var wishes = new HashSet<string>();
                bool wentThere = false;
                Watch watch = Run(900, _ => { wishes.Add(Wish); if (Wish == "LookForOwner" && Math.Abs(At.X - (200 + side * 8)) <= 5) wentThere = true; });
                if (!wishes.Contains("LookForOwner")) return Fail("did not look for them", watch);
                if (!wentThere) return Fail("did not go where she last saw them", watch);
                return Apart > 8f ? Fail("did not find them", watch) : Clumsy(watch, 1, 1, 2);
            });
        Task("her owner works behind a wall within earshot: she knows where they are and does not search", () =>
        {
            Flat(); Block(204, 60, 206, 99); Together(196, 199, 100); Run(40);
            PutOwner(216, 100);
            var wishes = new HashSet<string>();
            Run(200, _ => { player.itemAnimation = 5; wishes.Add(Wish); });
            return wishes.Contains("LookForOwner") ? "searched" : null;
        });
        Task("her owner comes back while she searches, and she goes to them right away", () =>
        {
            Flat(); Block(140, 70, 260, 84); Block(210, 85, 211, 99); Together(200, 203, 100); Run(40);
            PutOwner(207, 100); Run(20);
            Run(18, _ => { player.velocity = new Vector2(16f, 0f); player.position += player.velocity; });
            player.velocity = Vector2.Zero;
            int searched = 0;
            bool looks = false;
            Run(300, _ => { }, tick => { if (Wish == "LookForOwner") looks = true; if (!looks) searched = tick + 1; });
            PutOwner(190, 100);
            Watch watch = Run(260);
            return searched >= 300 ? "never searched" : Apart > 8f ? Fail("did not come", watch) : null;
        });
    }

    // --- Enemies ---

    private sealed record Hunter(int X, int Y, float Speed, bool Flies = false, int Width = 24, int Height = 42);

    private static Watch Hunted(int ticks, Hunter[] hunters, Action scene, Action<int> also, out int touched, bool countHits = false)
    {
        scene();
        NPC[] npcs = hunters.Select((h, i) => Creature(5 + i, h.X, h.Y, h.Flies ? NPCID.DemonEye : NPCID.Zombie, 20, h.Width, h.Height)).ToArray();
        int count = 0;
        bool before = false;
        Watch watch = Run(ticks, tick =>
        {
            also?.Invoke(tick);
            for (int i = 0; i < npcs.Length; i++) Hunts(npcs[i], hunters[i].Speed, hunters[i].Flies);
        }, _ => { bool now = npcs.Any(Touches); if (now && !(countHits && before)) count++; before = now; });
        touched = count;
        return watch;
    }

    /// <summary>How long enemies touch her, against how long they would if she just stood there.</summary>
    private static string Escapes(float share, Hunter[] hunters, Action scene, int ticks = 600, Func<Watch, string> more = null, Action<int> also = null)
    {
        // One that turns off after a hit is counted by hits, one that stays on her by time.
        bool hits = hunters.All(h => h.Flies);
        Hunted(ticks, hunters, () => { scene(); thinkingPaused = true; }, null, out int standing, hits);
        Watch watch = Hunted(ticks, hunters, scene, also, out int touched, hits);
        thinkingPaused = false;
        string numbers = $"touched {touched} {(hits ? "times" : "ticks")}, {standing} if she stood still";
        if (Details) Console.WriteLine($"    {numbers}; {watch}");
        if (standing < (hits ? 4 : 60)) return "the enemy never reaches her, this proves nothing: " + numbers;
        if (touched > standing * share) return Fail(numbers, watch);
        return more?.Invoke(watch) ?? (watch.Farthest > 28f * 16f ? Fail("left her owner", watch) : watch.Teleports > 0 ? Fail("teleported away from an enemy", watch) : watch.InBlocks > 0 ? Fail("was inside tiles", watch) : watch.QuickFaces > 2 ? Fail("flips her direction", watch) : null);
    }

    private static void Danger()
    {
        Begin("danger", "Enemies: she makes room, jumps over what gets too close, keeps an eye on it, and goes back to her owner afterwards.");
        void Scene(int facing) { Flat(); Together(200, 197, 100, facing: facing); }
        foreach (float speed in new[] { 1.2f, 4f })
        {
            string pace = speed < 2f ? "slow" : "fast";
            // Nobody shakes off something faster for good. She has to do clearly better than standing still, and not run out on her owner.
            float share = speed < 2f ? 0.05f : 0.6f;
            Task($"a {pace} one from the front", () => Escapes(share, new[] { new Hunter(218, 100, speed) }, () => Scene(1)));
            Task($"a {pace} one from behind", () => Escapes(share, new[] { new Hunter(182, 100, speed) }, () => Scene(1)));
            Task($"{pace} ones from both sides", () => Escapes(share + 0.1f, new[] { new Hunter(218, 100, speed), new Hunter(180, 100, speed) }, () => Scene(1)));
            Task($"a {pace} one flying at her from above", () => Escapes(share + 0.1f, new[] { new Hunter(208, 84, speed * 0.8f, true, 30, 24) }, () => Scene(1)));
        }
        Task("a slow one while she stands with her back to a wall", () => Escapes(0.15f, new[] { new Hunter(184, 100, 1.2f) }, () => { Flat(); Block(203, 60, 240, 99); Together(200, 198, 100, facing: -1); }));
        Task("one too tall to jump over, with the wall behind her", () => Escapes(0.5f, new[] { new Hunter(182, 100, 1f, false, 40, 96) }, () => { Flat(); Block(203, 60, 240, 99); Together(200, 198, 100, facing: -1); }));
        Task("on a platform of 14 tiles", () => Escapes(0.35f, new[] { new Hunter(192, 100, 1.2f) }, () => { Flat(400, 140); Platform(190, 203, 100); Together(200, 198, 100, facing: -1); }));
        Task("she backs off, but not into the lava behind her", () =>
        {
            hurtTicks = 0;
            return Escapes(0.35f, new[] { new Hunter(184, 100, 1.4f) }, () =>
            {
                Flat(); Open(206, 100, 212, 104); Liquid(206, 101, 212, 104, LiquidID.Lava); Together(200, 198, 100, facing: -1);
            }, 600, watch => hurtTicks > 0 ? Fail($"touched lava for {hurtTicks} ticks", watch) : null, _ => SeeHarm());
        });
        Task("twelve at once from both sides", () => Escapes(0.6f, Enumerable.Range(0, 12).Select(i => new Hunter(i % 2 == 0 ? 218 + i * 2 : 182 - i * 2, 100, 1f + i * 0.12f)).ToArray(), () => Scene(1)));
        Task("one that only stands in the way: she gets past it to her owner", () =>
        {
            Flat(); Together(190, 192, 100);
            NPC npc = Creature(5, 212, 100);
            PutOwner(228, 100);
            int touched = 0;
            Watch watch = Run(900, _ => OwnerKeys(0), _ => { if (Touches(npc)) touched++; });
            return Apart > 9f ? Fail("did not get past", watch) : touched > 12 ? Fail($"walked through it for {touched} ticks", watch) : null;
        });
        Task("one 38 tiles away in sight: she does not run yet", () =>
        {
            Flat(); Together(200, 197, 100); NPC npc = Creature(5, 238, 100);
            Watch watch = Run(300);
            return watch.Farthest > 9f * 16f || Wish == "GetAway" ? Fail("ran", watch) : Clumsy(watch);
        });
        Task("it goes away, and she comes back to her owner", () =>
        {
            Flat(); Together(200, 197, 100); NPC npc = Creature(5, 214, 100);
            Run(260, _ => Hunts(npc, 1.4f));
            Watch watch = Run(600, _ => { npc.velocity = new Vector2(3f, 0f); npc.position.X += 3f; });
            return Wish == "GetAway" || Apart > 9f ? Fail("did not come back", watch) : Clumsy(watch, 1, 1);
        });
        Task("it dies in front of her, and she is calm again within four seconds", () =>
        {
            Flat(); Together(200, 197, 100); NPC npc = Creature(5, 214, 100);
            Run(200, _ => Hunts(npc, 1.4f));
            npc.active = false;
            Watch watch = Run(240);
            return Wish == "GetAway" || Knows(5) ? Fail("still runs from it", watch) : null;
        });
        Task("she runs, but not away from her owner for good", () =>
        {
            Watch watch = Hunted(1200, new[] { new Hunter(216, 100, 1.6f) }, () => Scene(1), null, out _);
            return watch.Farthest > 26f * 16f ? Fail("left them alone", watch) : null;
        });
        Task("her owner holds the Heal Ball: she keeps her distance and a clear line to the enemy", () =>
        {
            Flat(); Together(200, 197, 100); NPC npc = Creature(5, 216, 100);
            int clear = 0, near = 0;
            Watch watch = Run(600, _ => { enemyInAim = true; enemyAim = npc.Center; Hunts(npc, 0.9f); },
                _ => { if (Collision.CanHitLine(Middle, 1, 1, npc.Center, 1, 1)) clear++; if (Vector2.Distance(Middle, npc.Center) < 48f) near++; });
            return clear < 420 ? Fail($"had a clear line only {clear} of 600 ticks", watch) : near > 60 ? Fail($"was right beside it for {near} ticks", watch) : null;
        });
        Task("she casts: she stands still for it and faces the enemy", () =>
        {
            Flat(); Together(200, 197, 100, facing: -1); NPC npc = Creature(5, 224, 100); Run(60);
            Vector2 before = Feet;
            body.ai[0] = 2f;
            Watch watch = Run(50, _ => { enemyInAim = true; enemyAim = npc.Center; });
            body.ai[0] = 0f;
            return Vector2.Distance(before, Feet) > 12f ? Fail("walked while casting", watch) : body.spriteDirection != 1 ? Fail("faces the other way", watch) : null;
        });
        Task("in her cursed form she does not run from anything and stays on her owner", () =>
        {
            Flat(); Together(200, 197, 100); TurnCursed(); NPC npc = Creature(5, 214, 100);
            var wishes = new HashSet<string>();
            Watch watch = Run(500, _ => { Hunts(npc, 1.2f); wishes.Add(Wish); });
            return wishes.Any(wish => wish is not ("Hunt" or "none")) ? Fail("wanted " + string.Join(", ", wishes), watch) : watch.Farthest > 13f * 16f ? Fail("left", watch) : null;
        });
        Task("wounded, she makes room earlier than when healthy", () =>
        {
            float Starts(bool wounded)
            {
                Flat(); Together(200, 197, 100); Wound(wounded);
                NPC npc = Creature(5, 230, 100);
                for (int tick = 0; tick < 900; tick++) { Hunts(npc, 0.8f); Live(); if (Wish == "GetAway") return Vector2.Distance(npc.Center, Middle) / 16f; }
                return 0f;
            }
            float healthy = Starts(false), hurt = Starts(true);
            return hurt > healthy + 3f && healthy > 2f ? null : $"healthy at {healthy:F1} tiles, wounded at {hurt:F1}";
        });
        Encounters();
    }

    // David's three encounter exercises, with the same enemies at the same places and times.
    private static void Encounters()
    {
        BuildCourse();
        foreach (int index in new[] { 22, 23, 24 })
        {
            object exercise = Exercises[index];
            Task($"David's exercise {index}: {Get<string>(exercise, "Objective")}", () =>
            {
                foreach (NPC npc in GameMain.npc) npc.active = false;
                var place = (Vector2)Course.GetMethod("Point", All).Invoke(null, new object[] { Get<int>(exercise, "X"), Get<int>(exercise, "Y") });
                Point footing = Footing(place);
                Together(footing.X + 3, footing.X, footing.Y);
                object[] plan = ((System.Collections.IEnumerable)Course.GetMethod("EncounterPlan", All).Invoke(null, new object[] { index })).Cast<object>().ToArray();
                int touched = 0;
                Watch watch = Run(1100, tick =>
                {
                    OwnerKeys(0);
                    for (int i = 0; i < plan.Length; i++)
                    {
                        int type = Get<int>(plan[i], "Type");
                        bool flies = type is NPCID.Harpy or NPCID.Wraith;
                        if (tick == Get<int>(plan[i], "DelayTicks")) Creature(10 + i, Get<int>(plan[i], "X"), Get<int>(plan[i], "Y") + 2, type, 20, 30, flies ? 40 : 24);
                        if (tick > Get<int>(plan[i], "DelayTicks")) Hunts(GameMain.npc[10 + i], type == NPCID.Harpy ? 1.6f : 1.2f, flies);
                    }
                }, _ => { if (GameMain.npc.Any(n => n.active && Touches(n))) touched++; });
                if (touched > 90) return Fail($"was touched for {touched} ticks", watch);
                return watch.Farthest > 24f * 16f ? Fail("left her owner alone", watch) : watch.InBlocks > 0 ? Fail("was inside tiles", watch) : null;
            });
        }
        foreach (NPC npc in GameMain.npc) npc.active = false;
    }

    // --- On her own ---

    private sealed class Day
    {
        internal Watch Watch;
        internal readonly List<int> Places = new();             // where she stopped, in order
        internal readonly HashSet<int> Regions = new();
        internal int CampfireVisits, AnimalVisits, PersonVisits, LongestWalk, Covered, WetTicks, Ticks;
        internal double Distance;
        internal float FarthestLater;
    }

    /// <summary>Gentle hills with a pond, a small roofed house with a campfire, a rabbit and a town person.</summary>
    private static void Meadow()
    {
        NewWorld(520, 220);
        int Ground(int x) => 120 + (int)MathF.Round(3f * MathF.Sin(x / 17f) + 1.5f * MathF.Sin(x / 6f));
        for (int x = 5; x < 515; x++) Block(x, x is > 215 and < 262 ? 120 : Ground(x), x, 210);
        Block(285, 120, 304, 210); Open(285, 100, 304, 119); Open(287, 120, 302, 126); Liquid(287, 120, 302, 126);
        Block(220, 110, 236, 110, TileID.WoodBlock);
        Block(236, 111, 236, 116, TileID.WoodBlock);
        for (int x = 0; x < 3; x++) for (int y = 0; y < 2; y++) { Tile tile = GameMain.tile[228 + x, 118 + y]; tile.HasTile = true; tile.TileType = TileID.Campfire; tile.TileFrameX = (short)(x * 18); tile.TileFrameY = (short)(y * 18); }
    }

    private static Day Spend(int ticks, int form = 0, int seed = 5, bool night = false, bool rain = false, string order = "OnHerOwn", bool cursed = false, Action world = null, int x = 250)
    {
        GameMain.rand = new UnifiedRandom(seed);
        if (world == null) Meadow(); else world();
        int ground = 60; while (!GameMain.tile[x, ground].HasTile || GameMain.tileSolidTop[GameMain.tile[x, ground].TileType] && world == null) ground++;
        Together(x - 3, x, ground, form, order);
        PutSaria(StandNear(x - 3, ground) ?? new Point(x - 3, ground));
        if (cursed) TurnCursed();
        saria.SariaZoneRain = rain;
        GameMain.dayTime = !night;
        NPC rabbit = null, person = null;
        if (world == null)
        {
            rabbit = Creature(5, 262, 121, NPCID.Bunny, 0, 18, 20);
            person = Creature(6, 212, 119, NPCID.Guide, 0, 18, 40, town: true);
        }
        var day = new Day { Ticks = ticks };
        int still = 0, walk = 0;
        string visiting = "";
        wetTicks = underTicks = 0;
        day.Watch = Run(ticks, tick =>
        {
            if (rabbit != null) { rabbit.velocity.X = tick / 200 % 4 == 1 ? 0.6f : tick / 200 % 4 == 3 ? -0.6f : 0f; rabbit.position.X += rabbit.velocity.X; }
        }, tick =>
        {
            SeeWater();
            still = body.velocity.LengthSquared() < 0.04f ? still + 1 : 0;
            walk = still > 20 ? 0 : walk + 1;
            day.LongestWalk = Math.Max(day.LongestWalk, walk);
            if (still == 40 && (day.Places.Count == 0 || Math.Abs(day.Places[^1] - At.X) > 3)) day.Places.Add(At.X);
            day.Regions.Add(At.X / 10);
            day.Distance += Apart;
            if (tick > 3600) day.FarthestLater = Math.Max(day.FarthestLater, Apart);
            bool covered = false;
            for (int y = At.Y - 4; y > At.Y - 22; y--) if (GameMain.tile[At.X, y].HasTile && GameMain.tile[At.X - 1, y].HasTile) covered = true;
            if (covered) day.Covered++;
            string now = Wish == "Visit" && Get<bool>(Get<object>(Mind, "travel"), "arrived")
                ? Get<short>(Mind, "visitedNpc") is var npc && npc == 5 ? "animal" : npc == 6 ? "person" : "thing" : "";
            if (now != "" && now != visiting) { if (now == "animal") day.AnimalVisits++; else if (now == "person") day.PersonVisits++; else day.CampfireVisits++; }
            if (Wish != "Visit") visiting = ""; else if (now != "") visiting = now;
        });
        day.WetTicks = wetTicks;
        saria.SariaZoneRain = false;
        GameMain.dayTime = true;
        if (Details) Console.WriteLine($"    {day.Regions.Count} regions, stops {string.Join(' ', day.Places)}, visits {day.CampfireVisits}/{day.AnimalVisits}/{day.PersonVisits}, average {day.Distance / ticks:F1} tiles away, longest walk {day.LongestWalk}, covered {day.Covered * 100 / ticks}%; {day.Watch}");
        return day;
    }

    private static int BackAndForth(List<int> places)
    {
        int most = 0, run = 0;
        for (int i = 2; i < places.Count; i++) { run = Math.Abs(places[i] - places[i - 2]) <= 4 ? run + 1 : 0; most = Math.Max(most, run); }
        return most;
    }

    private static void Alone()
    {
        Begin("alone", "On her own she has a day of her own: she explores, looks at things once, rests, takes cover from rain and does not get lost.");
        const int TenMinutes = 36000;
        foreach (int seed in new[] { 5, 77 })
        {
            Day day = null;
            Day Get() => day ??= Spend(TenMinutes, seed: seed);
            string run = seed == 5 ? "first day" : "second day";
            Task($"{run}: sees many different places in ten minutes", () => Get().Regions.Count >= 6 && Get().Places.Count >= 14 ? null : Fail($"{Get().Regions.Count} regions, {Get().Places.Count} stops", Get().Watch));
            Task($"{run}: does not walk back and forth between two places", () => BackAndForth(Get().Places) <= 3 ? null : Fail($"went back {BackAndForth(Get().Places)} times in a row: {string.Join(' ', Get().Places)}", Get().Watch));
            Task($"{run}: looks at the campfire, and not again and again", () => Get().CampfireVisits is >= 1 and <= 3 ? null : Fail($"{Get().CampfireVisits} visits", Get().Watch));
            Task($"{run}: says hello to the rabbit and the town person", () => Get().AnimalVisits is >= 1 and <= 3 && Get().PersonVisits is >= 1 and <= 3 ? null : Fail($"rabbit {Get().AnimalVisits}, person {Get().PersonVisits} visits", Get().Watch));
            Task($"{run}: stays within about a screen of her owner", () => Get().Watch.Farthest <= 62f * 16f ? null : Fail("went too far", Get().Watch));
            Task($"{run}: never stands around for more than 40 seconds, never walks for more than 40 without a stop", () => Get().Watch.LongestStill <= 2400 && Get().LongestWalk <= 2400 ? null : Fail($"stood {Get().Watch.LongestStill}, walked {Get().LongestWalk} ticks", Get().Watch));
            Task($"{run}: moves like a person", () => Get().Watch.InBlocks > 0 ? Fail("was inside tiles", Get().Watch) : Get().Watch.QuickFaces > 10 ? Fail("flips her direction", Get().Watch) : Get().Watch.QuickTurns > 6 ? Fail("wavers", Get().Watch) : null);
        }
        Task("two days are not the same", () => Spend(9000, seed: 11).Places.Take(6).SequenceEqual(Spend(9000, seed: 12).Places.Take(6)) ? "the same places in the same order" : null);
        Task("at night she keeps nearer than by day", () =>
        {
            Day dark = Spend(12000, seed: 9, night: true), light = Spend(12000, seed: 9);
            return dark.FarthestLater > 36f ? Fail($"was {dark.FarthestLater:F0} tiles away at night", dark.Watch) : dark.Distance > light.Distance * 0.9 ? $"on average {dark.Distance / 12000:F1} tiles away at night, {light.Distance / 12000:F1} by day" : null;
        });
        Task("rain: she goes under the roof and stays there", () =>
        {
            Day day = Spend(5400, seed: 3, rain: true);
            return day.Covered > 3300 ? null : Fail($"was under a roof {day.Covered * 100 / 5400}% of the time", day.Watch);
        });
        Task("rain: the water form enjoys it outside", () =>
        {
            Day day = Spend(5400, form: 1, seed: 3, rain: true);
            return day.Covered < 2700 ? null : Fail($"hid under the roof {day.Covered * 100 / 5400}% of the time", day.Watch);
        });
        Task("rain and no roof anywhere: she carries on instead of running around for one", () =>
        {
            Day day = Spend(5400, seed: 3, rain: true, world: () => Flat(500, 120));
            return day.Watch.Turns > 40 ? Fail("ran around", day.Watch) : null;
        });
        Task("the water form is drawn to the pond, the fire form never gets wet", () =>
        {
            Day water = Spend(18000, form: 1, seed: 8, x: 275), fire = Spend(18000, form: 2, seed: 8, x: 275);
            return fire.WetTicks > 0 ? Fail($"fire form in the water for {fire.WetTicks} ticks", fire.Watch) : water.WetTicks < 300 ? Fail($"water form in the water for only {water.WetTicks} ticks", water.Watch) : null;
        });
        Task("her owner leaves for a place 110 tiles away: she stays where she was told to roam", () =>
        {
            Spend(1200, seed: 2, x: 150);
            Watch watch = Run(3600, tick => { if (tick < 600) { player.position.X += 3f; player.velocity = new Vector2(3f, 0f); } else player.velocity = Vector2.Zero; });
            return watch.Teleports > 0 || Math.Abs(At.X - 147) > 45 ? Fail("went after them", watch) : null;
        });
        Task("locked in a room ten tiles wide she does not pace like a caged animal", () =>
        {
            Day day = Spend(7200, seed: 4, world: () => { Flat(400, 120); Block(194, 100, 206, 119); Open(195, 114, 205, 119); }, x: 201);
            return day.Watch.Turns > 40 ? Fail($"turned {day.Watch.Turns} times in two minutes", day.Watch) : day.Watch.InBlocks > 0 ? Fail("was inside tiles", day.Watch) : null;
        });
        Task("cursed she has no interest in anything", () =>
        {
            Day day = Spend(6000, seed: 6, cursed: true);
            return day.CampfireVisits + day.AnimalVisits + day.PersonVisits > 0 ? Fail("visited something", day.Watch) : null;
        });
        Task("beside an owner who rests for five minutes she looks around a little and stays near", () =>
        {
            Day day = Spend(18000, seed: 7, order: "WithOwner");
            if (day.Watch.Farthest > 18f * 16f) return Fail("went too far", day.Watch);
            if (day.Distance / day.Ticks > 9.0) return Fail($"was {day.Distance / day.Ticks:F1} tiles away on average", day.Watch);
            return day.Places.Count < 3 ? Fail("stood in one spot all the time", day.Watch) : null;
        });
    }

    /// <summary>Builds a place from letters: # full, _ half a block, / and \ slopes, anything else is air.</summary>
    private static void Terrain(int left, int top, string[] rows)
    {
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                char letter = rows[y][x];
                if (letter == '.') { Open(left + x, top + y, left + x, top + y); continue; }
                Block(left + x, top + y, left + x, top + y);
                Tile tile = GameMain.tile[left + x, top + y];
                if (letter == '_') tile.IsHalfBlock = true;
                else if (letter != '#') tile.Slope = letter == '/' ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
            }
    }

    // --- Her states ---

    private static void States()
    {
        Begin("state", "Sleep, sneezes, meals, charging, the Link Cable, the dash and teleports: free roam gives way and takes over again without a hitch.");
        Task("asleep beside a resting owner she sleeps on", () =>
        {
            Flat(); Together(200, 197, 100); Run(60);
            saria.Sleep = true; Set(saria, "MoveTimer", 6000);
            Vector2 before = Feet;
            for (int tick = 0; tick < 1800; tick++) { Live(); if (!saria.Sleep || Get<bool>(saria, "_linkCableWakeRequested")) return $"woke up after {tick} ticks, {Wish}"; Set(saria, "MoveTimer", 6000); }
            return Vector2.Distance(before, Feet) > 2f ? "moved in her sleep" : null;
        });
        Task("asleep, and her owner walks off: she gets up and follows", () =>
        {
            Flat(); Together(200, 197, 100); Run(60);
            saria.Sleep = true; Set(saria, "MoveTimer", 6000);
            bool asked = false;
            Watch watch = Run(900, tick => { OwnerKeys(tick < 500 ? 1 : 0); if (Get<bool>(saria, "_linkCableWakeRequested")) { asked = true; if (tick % 60 == 0) { saria.Sleep = false; Set(saria, "_linkCableWakeRequested", false); } } else if (saria.Sleep) Set(saria, "MoveTimer", 6000); });
            return !asked ? Fail("was not woken through the normal waking", watch) : Apart > 9f ? Fail("did not follow", watch) : null;
        });
        foreach (string state in new[] { "Sneezing", "Eating", "ChannelState", "IsPlayerAsleep" })
            Task($"{state}: she stays where she is, and goes on afterwards", () =>
            {
                Flat(); Together(200, 197, 100); Run(60);
                object on = state is "Eating" or "ChannelState" ? state == "Eating" ? 3 : 1 : true;
                Vector2 before = Feet;
                Watch during = Run(150, _ => { Set(saria, state, on); if (state == "Sneezing") Set(saria, "BloodSneeze", true); OwnerKeys(1); });
                float moved = Vector2.Distance(before, Feet);
                Watch after = Run(500, tick => { if (tick == 0) Set(saria, state, state is "Eating" or "ChannelState" ? 0 : false); OwnerKeys(0); });
                return moved > 8f ? Fail($"moved {moved:F0} px", during) : Apart > 9f ? Fail("did not go on", after) : null;
            });
        Task("a sneeze in the middle of a jump: she comes down first", () =>
        {
            Flat(); Block(206, 94, 240, 99); Together(196, 199, 100); PutOwner(215, 94);
            int tick = 0; for (; tick < 400 && !(body.velocity.Y < -3f); tick++) Live();
            if (tick == 400) return "never jumped";
            Watch watch = Run(90, _ => { Set(saria, "Sneezing", true); Set(saria, "BloodSneeze", true); });
            return Footed || body.velocity.Y == 0f && Collision.SolidCollision(Feet - new Vector2(11f, 0f), 22, 4, true) ? null : Fail("hangs in the air", watch);
        });
        Task("in her cursed form she walks right up to her owner and keeps looking at them", () =>
        {
            Flat(); Together(190, 197, 100); TurnCursed();
            Run(200, _ => OwnerKeys(0));
            Watch watch = Run(500, tick => OwnerKeys(tick < 300 ? 1 : 0));
            int looks = 0; Run(100, _ => OwnerKeys(0), _ => { if (body.spriteDirection == Math.Sign(player.Center.X - Feet.X)) looks++; });
            return Apart > 3f ? Fail($"{Apart:F1} tiles away", watch) : looks < 90 ? Fail("looks somewhere else", watch) : Clumsy(watch, 1, 1);
        });
        Task("wounded she is slow, stops for breath, and still arrives", () =>
        {
            Flat(); Together(170, 200, 100); Wound(true);
            float fastest = 0f;
            Watch watch = Run(2600, _ => OwnerKeys(0), _ => fastest = Math.Max(fastest, Math.Abs(body.velocity.X)));
            return fastest > 1.6f ? Fail($"ran at {fastest:F1}", watch) : watch.Starts < 4 ? Fail("never stopped for breath", watch) : Apart > 9f ? Fail("did not arrive", watch) : null;
        });
        // The foot of a hill as Terraria itself makes them, copied out of a world where she leapt over it wounded and then stood still in the slope.
        string[] hill =
        {
            "...........................#####",
            ".........................._#####",
            "..................._####\\.#####",
            ".................._#############",
            "..............._################",
            ".........../####################",
            "################################",
        };
        // The far side of the same hill.
        string[] farSide =
        {
            "####\\..........................",
            "#######.........................",
            "########_.......................",
            "##########_.....................",
            "############\\..................",
            "#############\\.................",
            "##############..................",
            "###############\\...............",
            "################................",
        };
        foreach (bool down in new[] { false, true })
            Task($"a healthy walk {(down ? "down" : "up")} a real hill has no leap at every slope", () =>
            {
                if (down) { Flat(); Block(150, 92, 200, 99); Terrain(200, 91, farSide); Block(150, 91, 200, 99); Together(190, 197, 91); }
                else { Flat(); Terrain(200, 94, hill); Block(231, 94, 260, 99); Together(180, 187, 100); }
                Run(60, _ => OwnerKeys(0));
                Watch watch = Run(420, tick => OwnerKeys(tick < 260 ? 1 : 0, !down && tick % 60 > 40));
                return Apart > 9f ? Fail("did not keep up", watch) : watch.Jumps > 2 ? Fail($"jumped {watch.Jumps} times", watch) : null;
            });
        Task("wounded she walks up a real hill instead of leaping over its steps", () =>
        {
            Flat(); Terrain(200, 94, hill); Together(190, 222, 96); PutSaria(new Point(190, 100)); Wound(true);
            int lost = 0;
            Watch watch = Run(1500, _ => OwnerKeys(0), _ => lost = Math.Max(lost, Get<int>(Get<object>(Mind, "travel"), "failures")));
            return Apart > 9f ? Fail("did not arrive", watch) : lost > 0 ? Fail("lost her way while she caught her breath", watch)
                : watch.Jumps > 0 ? Fail($"jumped {watch.Jumps} times", watch) : null;
        });
        Task("wounded she cannot jump, so she stays below a ledge and does not try", () =>
        {
            Flat(); Block(200, 97, 240, 99);
            Together(188, 208, 97); Wound(true);
            Watch watch = Run(2200, _ => OwnerKeys(0));
            return Feet.Y < 97 * 16 + 4 ? Fail("got up there", watch) : watch.Jumps > 0 ? Fail($"jumped {watch.Jumps} times", watch) : Clumsy(watch, 3, 3);
        });
        Task("in the ball of the electric dash she does nothing herself, and follows on afterwards", () =>
        {
            Flat(); Together(200, 197, 100); Run(60);
            thinkingPaused = true;
            for (int i = 0; i < 60; i++) { Live(); if (Get<bool>(Get<object>(saria, "roamKeys"), "Any")) return "pressed keys in the ball"; PutSaria(new Point(200 + i, 98)); PutOwner(198 + i, 100); }
            thinkingPaused = false;
            Watch watch = Run(300, _ => OwnerKeys(0));
            return Apart > 9f || !Footed ? Fail("did not go on", watch) : Clumsy(watch, 1, 1);
        });
        Task("the Link Cable takes over, and her own mind comes back when it is let go", () =>
        {
            Flat(); Together(200, 197, 100); Run(60);
            Set(saria, "_linkCableManual", true);
            if (Get<bool>(saria, "FreeRoaming")) return "still roams while her owner steers";
            Set(saria, "roamKeys", Activator.CreateInstance(Inside("RoamButtons")));
            Call(saria, "UpdateFreeRoam", player, followed, fairy, true, false, false, Vector2.Zero);
            if (Get<bool>(Get<object>(saria, "roamKeys"), "Any")) return "her mind pressed keys as well";
            PutSaria(new Point(240, 90));
            Set(saria, "_linkCableManual", false);
            Watch watch = Run(700, _ => OwnerKeys(0));
            return Apart > 9f ? Fail("did not come back", watch) : Clumsy(watch, 1, 1);
        });
        foreach (string order in new[] { "Off", "OnHerOwn" })
            Task($"the order changes to {order} while she is in the air", () =>
            {
                Flat(); Block(206, 94, 240, 99); Together(196, 199, 100); PutOwner(215, 94);
                int tick = 0; for (; tick < 400 && !(body.velocity.Y < -3f); tick++) Live();
                if (tick == 400) return "never jumped";
                Order(order);
                if (order == "Off") return Get<bool>(saria, "FreeRoaming") || Get<bool>(Get<object>(saria, "roamKeys"), "Any") || Get<bool>(saria, "_linkCableGravity") ? "something of free roam is left" : null;
                Watch watch = Run(120);
                return Footed || Get<bool>(Get<object>(saria, "roamKeys"), "Flying") ? watch.InBlocks > 0 ? Fail("inside tiles", watch) : null : Fail("does not land", watch);
            });
        foreach (int far in new[] { 100, 150 })
            Task(far > 125 ? "her owner is 150 tiles away: she teleports to them and stands on the ground" : "at 100 tiles she still walks", () =>
            {
                Flat(700); Together(200, 200 + far, 100);
                float longest = 0f; Vector2 before = Feet;
                Watch watch = Run(far > 125 ? 400 : 200, _ => OwnerKeys(0), _ => { longest = Math.Max(longest, Vector2.Distance(before, Feet)); before = Feet; });
                if (far < 125) return longest > 40f ? Fail("teleported", watch) : null;
                return longest < 1000f ? Fail("did not teleport", watch) : Apart > 9f || !Footed ? Fail("arrived badly", watch) : watch.InBlocks > 0 ? Fail("was inside tiles", watch) : null;
            });
        Task("free roam starts while she floats inside a wall: she gets out of it", () =>
        {
            Flat(); Block(204, 80, 215, 99); Together(209, 199, 100); PutSaria(new Point(209, 95));
            Watch watch = Run(400, _ => OwnerKeys(0));
            return InTiles || !Footed ? Fail("is still inside", watch) : watch.InBlocks > 70 ? Fail($"took {watch.InBlocks} ticks", watch) : null;
        });
        Task("her owner holds out frozen yogurt: she comes close enough to be fed", () =>
        {
            Flat(); Together(214, 200, 100, facing: -1);
            typeof(Item).GetProperty("ModItem", All).SetValue(player.inventory[0], new FrozenYogurt());
            player.inventory[0].stack = 1;
            Watch watch = Run(300, _ => OwnerKeys(0));
            Vector2 mouth = player.Center + new Vector2(20f * player.direction, -15f);
            return Vector2.Distance(body.Center, mouth) > 20f ? Fail($"stopped {Vector2.Distance(body.Center, mouth):F0} px from where she is fed, 20 is needed", watch) : null;
        });
        Task("after a long quiet time she still reacts at once", () =>
        {
            Flat(); Together(196, 199, 100); Run(400, _ => OwnerKeys(0));
            Set(saria, "MoveTimer", 3000); saria.CanMove = 0;
            Watch watch = Run(260, _ => OwnerKeys(1));
            return watch.Farthest > 17f * 16f || Math.Abs(body.velocity.X) < 2f ? Fail("came too late", watch) : null;
        });
        Task("high up in the sky, where jumps go higher, she lands where she means to", () =>
        {
            NewWorld(400, 1200); GameMain.worldSurface = 700;
            Block(150, 60, 199, 64); Block(206, 57, 260, 64);
            Together(186, 189, 60); PutOwner(220, 57);
            Watch watch = Run(700, _ => OwnerKeys(0));
            return Apart > 9f ? Fail("did not get there", watch) : Clumsy(watch, 2, 1, 2);
        });
        Task("switched off, nothing of it runs and normal following is as before", () =>
        {
            Flat(); Together(200, 197, 100, order: "Off");
            body.velocity = new Vector2(1.5f, -0.5f); Vector2 before = body.position;
            Call(saria, "UpdateFreeRoam", player, followed, fairy, true, false, false, Vector2.Zero);
            if (body.position != before || body.velocity != new Vector2(1.5f, -0.5f) || Mind != null) return "touched her";
            if (Get<bool>(saria, "MovesByKeys") || saria.Follow) return "changed how she is moved";
            Call(saria, "ToggleRelaxedFollow");
            if (!saria.RelaxedFollowEnabled || !saria.Follow) return "Relaxed no longer works";
            Order("WithOwner");
            if (saria.RelaxedFollowEnabled || saria.Follow) return "Relaxed and free roam are on together";
            Call(saria, "ToggleRelaxedFollow");
            return Get<bool>(saria, "FreeRoaming") || !saria.Follow ? "Relaxed does not take over from free roam" : null;
        });
    }

    // --- Other players' games ---

    private static void Network()
    {
        Begin("network", "In multiplayer only her owner's game thinks. The order arrives everywhere, and nobody else moves her.");
        foreach (string order in new[] { "Off", "WithOwner", "OnHerOwn" })
            Task($"the order {order} arrives", () =>
            {
                Flat(); Together(200, 197, 100, order: order);
                var stream = new MemoryStream();
                Call(saria, "WriteRoamState", new BinaryWriter(stream));
                NewSaria(new Point(200, 100));
                stream.Position = 0;
                Call(saria, "ReadRoamState", new BinaryReader(stream));
                return Get<object>(saria, "roamOrder").ToString() != order ? $"arrived as {Get<object>(saria, "roamOrder")}" : stream.Position != stream.Length ? "left bytes unread" : null;
            });
        Task("nonsense from another version does not break her", () =>
        {
            Flat(); Together(200, 197, 100);
            Call(saria, "ReadRoamState", new BinaryReader(new MemoryStream(new byte[] { 255 })));
            return Enum.IsDefined(Get<object>(saria, "Condition").GetType(), Get<object>(saria, "Condition")) && Enum.IsDefined(OrderType, Get<object>(saria, "roamOrder")) ? null : "is in a state that does not exist";
        });
        foreach (int mode in new[] { NetmodeID.MultiplayerClient, NetmodeID.Server })
            Task(mode == NetmodeID.Server ? "the server does not think or move her" : "another player's game does not think, move her or change her order", () =>
            {
                Flat(); Together(200, 197, 100); PutOwner(260, 100);
                try
                {
                    GameMain.netMode = mode;
                    GameMain.myPlayer = mode == NetmodeID.Server ? 255 : 3;
                    Vector2 before = body.position;
                    for (int i = 0; i < 60; i++) { NextTick(); Call(saria, "UpdateFreeRoam", player, followed, fairy, false, false, false, Vector2.Zero); Call(saria, "ApplyFreeRoamMovement", player, fairy, false); }
                    if (body.position != before || Mind != null) return "moved or thought";
                    if (saria.ShouldUpdatePosition()) return "the game would add her speed a second time";
                    Order("OnHerOwn");
                    return Get<object>(saria, "roamOrder").ToString() == "WithOwner" ? null : "changed the order";
                }
                finally { GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; }
            });
    }
}
