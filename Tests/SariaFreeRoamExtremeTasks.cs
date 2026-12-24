using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// The hard part: bosses that charge, volleys of shots, ground that breaks away under her, and ways where every jump counts.
internal static partial class SariaFreeRoamRuntimeTests
{
    // --- Shots ---

    private static readonly Dictionary<int, float> shotGravity = new();
    private static int nextShot;

    private static void ClearShots()
    {
        for (int i = 1; i < GameMain.maxProjectiles; i++) GameMain.projectile[i].active = false;
        shotGravity.Clear();
        nextShot = 0;
    }

    private static void Shoot(Vector2 from, Vector2 speed, float gravity = 0f, int size = 12)
    {
        int slot = 400 + nextShot++ % 400;
        var shot = new Projectile { whoAmI = slot, identity = slot, active = true, hostile = true, friendly = false, type = ProjectileID.WoodenArrowHostile, damage = 20, width = size, height = size, owner = 255, timeLeft = 300 };
        shot.Center = from;
        shot.velocity = speed;
        GameMain.projectile[slot] = shot;
        shotGravity[slot] = gravity;
    }

    private static Vector2 Aim(Vector2 from, float speed) => Vector2.Normalize(Middle - from) * speed;
    private static Rectangle HerBody => new((int)Feet.X - 11, (int)Feet.Y - 40, 22, 40);

    /// <summary>Moves every shot one tick and counts those that hit her. A shot is gone when it hits her or a wall.</summary>
    private static int MoveShots()
    {
        int hits = 0;
        foreach (int slot in shotGravity.Keys.ToArray())
        {
            Projectile shot = GameMain.projectile[slot];
            if (!shot.active) { shotGravity.Remove(slot); continue; }
            shot.velocity.Y += shotGravity[slot];
            shot.position += shot.velocity;
            if (shot.Hitbox.Intersects(HerBody)) { hits++; shot.active = false; }
            else if (--shot.timeLeft <= 0 || !WorldGen.InWorld((int)(shot.Center.X / 16f), (int)(shot.Center.Y / 16f), 3) || IsWall((int)(shot.Center.X / 16f), (int)(shot.Center.Y / 16f))) shot.active = false;
        }
        return hits;
    }

    // --- A boss that charges, the way the Eye of Cthulhu, the Twins and Duke Fishron do ---

    private sealed class Charger
    {
        internal NPC Npc;
        internal float Speed = 11f;
        internal int Wait = 50, Dashes = 3;
        internal Vector2 Side = new(0f, -300f);
        internal Func<int, Vector2> Sides;
        /// <summary>How far she was from the line of each charge when it came past her.</summary>
        internal readonly List<float> Cleared = new();
        private Vector2 from, along;
        private bool passed = true;
        private int timer = 70, dash, round;
        internal void Act()
        {
            if (timer-- <= 0)
            {
                // Like the real ones it shoots well past her before it turns.
                if (dash < Dashes) { Vector2 to = Middle - Npc.Center; Npc.velocity = Vector2.Normalize(to) * Speed; timer = (int)((to.Length() + 270f) / Speed) + 10; dash++; from = Npc.Center; along = Vector2.Normalize(to); passed = false; }
                else { dash = 0; round++; timer = Wait; if (Sides != null) Side = Sides(round); }
            }
            if (dash == 0)
            {
                Vector2 to = Middle + Side - Npc.Center;
                Npc.velocity = to.Length() < 8f ? Vector2.Zero : Vector2.Normalize(to) * Math.Min(9f, to.Length() * 0.1f);
            }
            else if (timer < 12) Npc.velocity *= 0.93f;
            Npc.position += Npc.velocity;
            Vector2 her = Middle - from;
            if (passed || dash == 0 || Vector2.Dot(Npc.Center - from, along) < Vector2.Dot(her, along)) return;
            passed = true;
            Cleared.Add(Math.Abs(her.X * along.Y - her.Y * along.X));
        }
    }

    private static Charger Boss(int slot, Vector2 side, float speed = 11f, int size = 90, int wait = 50, int dashes = 3)
    {
        Point at = At;
        NPC npc = Creature(slot, at.X, at.Y - 20, NPCID.EyeofCthulhu, 30, size, size);
        npc.noGravity = npc.noTileCollide = npc.boss = true;
        npc.Center = Middle + side;
        // Everybody wears boots by the time they meet the first boss.
        player.accRunSpeed = 6.75f;
        return new Charger { Npc = npc, Side = side, Speed = speed, Wait = wait, Dashes = dashes };
    }

    /// <summary>
    /// The same attack twice: once she stands still, once she may do what she wants. The share says how many of the hits are left.
    /// Everything is aimed at her, so running out of a fixed pattern does not help.
    /// </summary>
    private static string Survives(float share, Action scene, Func<Action<int>> attack, int ticks = 900, float leash = 34f, int atLeast = 6, bool ground = true)
    {
        int Hits(bool still, out Watch watch)
        {
            ClearShots();
            for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC { whoAmI = i };
            hurtTicks = 0;
            scene();
            thinkingPaused = still;
            body.ai[0] = 0f; enemyInAim = false;
            Action<int> script = attack();
            if (Trace && !still) { Action<int> plain = script; script = tick => { plain(tick); if (tick % TraceEvery == 0) Fight(tick); }; }
            int hits = 0;
            bool[] inside = new bool[GameMain.maxNPCs];
            watch = Run(ticks, script, _ =>
            {
                hits += MoveShots();
                for (int i = 0; i < 60; i++)
                {
                    bool touches = GameMain.npc[i].active && GameMain.npc[i].damage > 0 && Touches(GameMain.npc[i]);
                    if (touches && !inside[i]) { hits++; if (Trace && !still) Console.WriteLine($"    HIT by {i}"); }
                    inside[i] = touches;
                }
                SeeHarm();
            });
            thinkingPaused = false;
            return hits;
        }
        int standing = Hits(true, out _), hits = Hits(false, out Watch lived);
        ClearShots();
        string numbers = $"hit {hits} times, {standing} if she stood still";
        if (Details) Console.WriteLine($"    {numbers}, lava {hurtTicks}; {lived}");
        if (standing < atLeast) return "the attack does not reach her, this proves nothing: " + numbers;
        if (hits > standing * share) return Fail(numbers, lived);
        if (hurtTicks > 0) return Fail($"{hurtTicks} ticks in lava or spikes, {numbers}", lived);
        if (lived.Teleports > 0) return Fail("teleported out of the fight", lived);
        if (lived.InBlocks > 0) return Fail("was inside tiles", lived);
        return lived.Farthest > leash * 16f ? Fail("left her owner", lived) : null;
    }

    // One line of a fight: where the boss is from her, how fast it comes, and what she does about it.
    private static void Fight(int tick)
    {
        object reflexes = Mind == null ? null : Get<object>(Mind, "reflexes");
        if (reflexes == null) return;
        object chosen = Get<object>(reflexes, "chosen");
        NPC npc = GameMain.npc[5];
        Vector2 away = npc.Center - Middle;
        Console.WriteLine($"    {tick,4} {(Get<bool>(reflexes, "Active") ? $"{Get<object>(chosen, "Kind")} {Get<sbyte>(chosen, "X")},{Get<sbyte>(chosen, "FlyY")} for {Get<int>(reflexes, "ticks")}" : Wish),-22} at {Feet.X:F0}:{Feet.Y:F0} speed {body.velocity.X:F1}:{body.velocity.Y:F1} {(Footed ? "foot" : "air")} boss {away.X:F0}:{away.Y:F0} speed {npc.velocity.X:F1}:{npc.velocity.Y:F1}");
    }

    private static void Extreme()
    {
        void Arena() { Flat(); Together(200, 196, 100); }
        // Three rows of platforms, what players build for a boss.
        void Platforms() { Flat(); for (int row = 86; row <= 93; row += 7) Platform(165, 235, row); Together(200, 196, 100); }
        // Islands over lava: a step too far is as bad as a hit.
        void Islands()
        {
            Flat(400, 112);
            Open(150, 112, 250, 118); Liquid(150, 113, 250, 118, LiquidID.Lava);
            for (int x = 152; x <= 246; x += 11) Block(x, 100 + x / 11 % 3, x + 5, 101 + x / 11 % 3);
            Point island = new(200, 0);
            for (int y = 90; y < 112; y++) if (Holds(200, y)) { island.Y = y; break; }
            Together(200, 198, island.Y);
        }

        Begin("bullets", "Shots. She has to see one, judge where it goes, and be somewhere else in time.");
        Action<int> Every(int ticks, Action<int> shoot) => tick => { if (tick >= 60 && tick % ticks == 0) shoot(tick / ticks); };
        foreach (int side in new[] { -1, 1 })
            Task($"bolts aimed at her from the {(side < 0 ? "left" : "right")}, one every 45 ticks", () =>
                Survives(0.2f, Arena, () => Every(45, _ => { Vector2 from = Middle + new Vector2(side * 480f, -10f); Shoot(from, Aim(from, 9f)); })));
        Task("fast bolts, 14 pixels a tick", () => Survives(0.35f, Arena, () => Every(50, n => { Vector2 from = Middle + new Vector2(n % 2 == 0 ? 600f : -600f, -40f); Shoot(from, Aim(from, 14f)); })));
        Task("bolts from high above", () => Survives(0.35f, Arena, () => Every(50, n => { Vector2 from = Middle + new Vector2(n % 3 * 120f - 120f, -460f); Shoot(from, Aim(from, 8f)); })));
        Task("from both sides at the same time, one high and one low", () => Survives(0.35f, Arena, () => Every(80, _ =>
        {
            foreach (int side in new[] { -1, 1 }) { Vector2 from = Middle + new Vector2(side * 460f, side * 14f - 14f); Shoot(from, Aim(from, 8f)); }
        })));
        Task("a fan of five", () => Survives(0.35f, Arena, () => Every(90, n =>
        {
            Vector2 from = Middle + new Vector2(n % 2 == 0 ? 440f : -440f, -200f), aim = Aim(from, 8f);
            for (int i = -2; i <= 2; i++) Shoot(from, aim.RotatedBy(i * 0.16f));
        })));
        Task("shots thrown in an arc", () => Survives(0.35f, Arena, () => Every(55, n =>
        {
            float side = n % 2 == 0 ? 1f : -1f;
            Vector2 from = Middle + new Vector2(side * 420f, -60f);
            const float flight = 56f, gravity = 0.18f;
            Shoot(from, new Vector2(-side * 420f / flight, (60f - 0.5f * gravity * flight * flight) / flight), gravity);
        })));
        Task("rain of shots over the whole place", () => Survives(0.5f, Arena, () =>
        {
            var dice = new Random(5);
            return tick => { if (tick >= 60 && tick % 5 == 0) Shoot(Middle + new Vector2(dice.Next(-260, 261), -480f), new Vector2(dice.Next(-10, 11) * 0.1f, 8f)); };
        }));
        Task("shots that come while she is in the middle of a jump", () =>
        {
            // She goes up and down a ledge after her owner, and every time she is in the air one is aimed at where she will be.
            Flat(); Block(206, 97, 300, 99); Together(196, 192, 100); ClearShots();
            int fired = 0, hits = 0, since = 0;
            Watch watch = Run(3000, tick =>
            {
                PutOwner(tick / 150 % 2 == 0 ? 216 : 192, tick / 150 % 2 == 0 ? 97 : 100);
                since++;
                if (Footed || since < 60 || body.velocity.Y > 0f) return;
                since = 0; fired++;
                Vector2 from = Middle + new Vector2(fired % 2 == 0 ? 260f : -260f, -30f), meets = Middle + new Vector2(body.velocity.X, body.velocity.Y * 0.5f) * 26f;
                Shoot(from, (meets - from) / 26f);
            }, _ => hits += MoveShots());
            return fired < 6 ? Fail($"only {fired} shots, this proves nothing", watch) : hits > fired * 0.5f ? Fail($"hit {hits} times by {fired} shots", watch) : null;
        });
        Task("under fire while she casts: she keeps moving, most shots miss her without a jump", () =>
        {
            Arena(); ClearShots(); player.accRunSpeed = 6.75f;
            int hits = 0, fired = 0, still = 0;
            Watch watch = Run(1800, tick =>
            {
                body.ai[0] = 1f; enemyInAim = true; enemyAim = Middle + new Vector2(500f, -100f);
                if (tick < 60 || tick % 34 != 0) return;
                fired++;
                Vector2 from = Middle + new Vector2(fired % 2 == 0 ? 520f : -520f, -160f);
                Shoot(from, Aim(from, 9f));
            }, tick => { hits += MoveShots(); if (tick > 200 && body.velocity.Length() < 0.5f) still++; });
            enemyInAim = false; body.ai[0] = 0f;
            return hits > fired * 0.15f ? Fail($"hit by {hits} of {fired}", watch) : still > 1600 * 0.25f ? Fail($"stood still for {still} of 1600 ticks", watch) : null;
        });
        Task("one that will miss her does not make her jump", () =>
        {
            Arena(); ClearShots(); Run(120);
            Watch watch = Run(500, tick => { if (tick % 50 == 0) Shoot(Middle + new Vector2(460f, -150f), new Vector2(-9f, 0f)); }, _ => MoveShots());
            return watch.Jumps > 1 ? Fail($"jumped {watch.Jumps} times", watch) : null;
        });
        Task("one fired behind a wall: she does not know about it before it comes into sight", () =>
        {
            Flat(); Block(214, 60, 216, 97); Together(200, 197, 100); ClearShots(); Run(60);
            int moved = -1, seen = -1;
            Vector2 stood = Feet;
            Shoot(new Vector2(240 * 16f, Middle.Y), new Vector2(-9f, 0f));
            Projectile shot = GameMain.projectile[400 + (nextShot - 1) % 400];
            Run(70, null, tick =>
            {
                MoveShots();
                if (seen < 0 && Collision.CanHitLine(new Vector2(Feet.X, Feet.Y - 48f), 1, 1, shot.Center, 1, 1)) seen = tick;
                if (moved < 0 && Vector2.Distance(stood, Feet) > 6f) moved = tick;
            });
            return moved >= 0 && moved < seen + 6 ? $"moved at {moved}, could see it from {seen} on" : null;
        });

        Begin("boss", "Bosses that charge at her, alone, together, and with shots in between. A good player takes a hit now and then, a helpless one takes them all.");
        Vector2[] around = { new(-340f, -120f), new(340f, -120f), new(0f, -340f), new(-260f, -260f), new(260f, -260f), new(-360f, 0f), new(360f, 0f) };
        foreach ((string name, Vector2 side) in new[] { ("from the left", around[0]), ("from the right", around[1]), ("diving from straight above", around[2]) })
            Task($"three charges in a row {name}", () => Survives(0.4f, Arena, () => { Charger boss = Boss(5, side); return _ => boss.Act(); }, 1200));
        Task("three charges in a row coming up from below", () => Survives(0.35f, Platforms, () => { Charger boss = Boss(5, new Vector2(0f, 340f)); return _ => boss.Act(); }, 1200));
        Task("she casts the whole time and still gets away: attacking is no reason to stand still in front of a boss", () => Survives(0.4f, Arena, () =>
        {
            Charger boss = Boss(5, around[0]);
            boss.Sides = n => around[n % around.Length];
            return _ => { body.ai[0] = 1f; enemyInAim = true; enemyAim = boss.Npc.Center; boss.Act(); };
        }, 1500));
        foreach ((string name, Vector2 side) in new[] { ("from below", new Vector2(0f, 340f)), ("from above", new Vector2(0f, -340f)), ("from the side", new Vector2(360f, -30f)) })
            Task($"a charge {name}: she gets out of its line, not just further along it", () =>
            {
                Platforms(); ClearShots(); for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC { whoAmI = i };
                Charger boss = Boss(5, side);
                Watch watch = Run(2400, _ => boss.Act());
                int clear = boss.Cleared.Count(c => c > 66f);   // half of it and half of her
                return boss.Cleared.Count < 12 ? Fail($"only {boss.Cleared.Count} charges", watch) : clear < boss.Cleared.Count * 0.7f ? Fail($"out of the line of {clear} of {boss.Cleared.Count} charges", watch) : null;
            });
        Task("charges from every side by turns", () => Survives(0.4f, Arena, () => { Charger boss = Boss(5, around[0]); boss.Sides = n => around[n % around.Length]; return _ => boss.Act(); }, 1500));
        Task("a quick one, 15 pixels a tick", () => Survives(0.5f, Arena, () => { Charger boss = Boss(5, around[3], 15f, 70, 40, 4); boss.Sides = n => around[n % around.Length]; return _ => boss.Act(); }, 1500));
        Task("on rows of platforms", () => Survives(0.4f, Platforms, () => { Charger boss = Boss(5, around[0]); boss.Sides = n => around[n % around.Length]; return _ => boss.Act(); }, 1500));
        Task("two that take turns", () => Survives(0.45f, Arena, () =>
        {
            Charger one = Boss(5, around[0], 11f, 80, 100, 2), two = Boss(6, around[1], 11f, 80, 160, 2);
            one.Sides = n => around[n % 3]; two.Sides = n => around[(n + 1) % 3];
            return _ => { one.Act(); two.Act(); };
        }, 1500));
        Task("a charging boss that also shoots", () => Survives(0.45f, Arena, () =>
        {
            Charger boss = Boss(5, around[3], 11f, 90, 110, 2);
            boss.Sides = n => around[n % around.Length];
            return tick => { boss.Act(); if (tick % 60 == 30) Shoot(boss.Npc.Center, Aim(boss.Npc.Center, 8f)); };
        }, 1500));
        Task("a boss with six small ones around it", () => Survives(0.5f, Arena, () =>
        {
            Charger boss = Boss(5, around[3], 11f, 90, 90, 2);
            NPC[] small = Enumerable.Range(0, 6).Select(i => { NPC npc = Creature(10 + i, 200 + i * 5 - 12, 80, NPCID.ServantofCthulhu, 12, 20, 20); npc.noGravity = true; return npc; }).ToArray();
            return _ => { boss.Act(); foreach (NPC npc in small) Hunts(npc, 3.4f, true); };
        }, 1500));
        Task("on islands over lava", () => Survives(0.5f, Islands, () => { Charger boss = Boss(5, around[0], 10f, 80, 80, 2); boss.Sides = n => around[n % 5]; return _ => boss.Act(); }, 1500));
        Task("shots from both sides on islands over lava", () => Survives(0.4f, Islands, () => Every(50, n => { Vector2 from = Middle + new Vector2(n % 2 == 0 ? 460f : -460f, -40f); Shoot(from, Aim(from, 8f)); }), 1200));

        Begin("ruin", "The world changes while she moves through it: bridges break, walls appear, landing places vanish. A fixed route is worth nothing here.");
        // A bridge over lava from 180 to 240. The owner waits on the far side.
        void Bridge()
        {
            Flat(400, 100); Open(180, 100, 240, 112); Liquid(180, 104, 240, 112, LiquidID.Lava);
            Block(180, 100, 240, 100);
            Together(172, 248, 100);
            hurtTicks = 0;
        }
        string Crosses(Action scene, Action<int> change, int ticks = 1500, float mayFly = 1f)
        {
            scene();
            hurtTicks = 0;
            int arrived = -1;
            Watch watch = Run(ticks, tick => { OwnerKeys(0); change(tick); }, tick => { SeeHarm(); if (arrived < 0 && Apart < 9f) arrived = tick; });
            if (Details) Console.WriteLine($"    arrived {arrived}, lava {hurtTicks}; {watch}");
            return hurtTicks > 0 ? Fail($"{hurtTicks} ticks in lava", watch) : arrived < 0 ? Fail("did not arrive", watch) : watch.Teleports > 0 ? Fail("teleported", watch)
                : watch.Flying > arrived * mayFly ? Fail($"flew for {watch.Flying} of {arrived} ticks instead of jumping", watch) : null;
        }
        foreach (int ahead in new[] { 2, 4, 7 })
            foreach (int hole in new[] { 4, 9 })
                Task($"a hole of {hole} tiles opens in the bridge {ahead} tiles in front of her", () =>
                {
                    bool broken = false;
                    return Crosses(Bridge, _ => { if (!broken && At.X >= 200) { broken = true; Open(At.X + ahead, 100, At.X + ahead + hole - 1, 100); } });
                });
        Task("the bridge breaks right under her feet", () =>
        {
            bool broken = false;
            return Crosses(Bridge, _ => { if (!broken && At.X >= 205) { broken = true; Open(At.X - 3, 100, At.X + 3, 100); } });
        });
        Task("the bridge crumbles behind her, as fast as she runs", () => Crosses(Bridge, tick => { if (tick > 40) { int edge = 180 + (int)((tick - 40) / 4.4f); if (edge <= 240) Open(180, 100, edge, 100); } }));
        Task("only every third stretch of the bridge stays", () => Crosses(Bridge, tick => { if (tick == 70) for (int x = 184; x < 238; x += 9) Open(x, 100, x + 5, 100); }));
        Task("the place she jumps to vanishes while she is in the air", () =>
        {
            int vanished = 0;
            return Crosses(() => { Bridge(); Open(180, 100, 240, 100); for (int x = 184; x < 240; x += 10) Block(x, 100, x + 4, 100); }, _ =>
            {
                if (vanished >= 2 || Footed || body.velocity.Y < 0f) return;
                int next = At.X + 2;
                while (next < 236 && !Holds(next, 100)) next++;
                if (next >= 236 || next - At.X > 6) return;
                vanished++;
                for (int x = next; Holds(x, 100) && x < 236; x++) Open(x, 100, x, 100);
            });
        });
        Task("a wall rises in front of her", () =>
        {
            int walls = 0;
            return Crosses(() => { Flat(); Together(172, 248, 100); }, _ => { if (walls < 3 && At.X >= 185 + walls * 18) { Block(At.X + 4, 92, At.X + 5, 99); walls++; } });
        });
        Task("her way out is walled up, and another one opens", () =>
        {
            bool shut = false;
            return Crosses(() => { Flat(); Block(170, 70, 225, 90); Block(170, 91, 171, 99); Block(224, 91, 225, 96); Together(180, 240, 100); },
                _ => { if (!shut && At.X >= 216) { shut = true; Block(224, 91, 225, 99); Open(170, 91, 171, 99); } }, 2400);
        });

        Begin("gauntlet", "Ways where every jump counts, from start to end without a fall.");
        for (int seed = 1; seed <= 8; seed++)
        {
            int dice = seed;
            Task($"islands of two to four tiles over lava, layout {dice}", () => Crosses(() =>
            {
                var random = new Random(dice);
                Flat(400, 100); Open(180, 80, 260, 116); Liquid(180, 108, 260, 116, LiquidID.Lava);
                int x = 180, y = 100;
                while (true)
                {
                    x += random.Next(4, 9);
                    if (x > 250) break;
                    y = Math.Clamp(y + random.Next(-5, 5), 88, 103);
                    int width = random.Next(2, 5);
                    Block(x, y, x + width - 1, y);
                    x += width;
                }
                Together(172, 268, 100);
                hurtTicks = 0;
            }, _ => { }, 2000, 0.2f));
        }
        Task("running toward the edge of a cliff with her owner far away is no alarm while she can still stop", () =>
        {
            // In the real game being far away counted as danger by itself, and she took off from level ground.
            Flat(400, 100); Open(200, 80, 284, 125); Liquid(200, 114, 284, 125, LiquidID.Lava);
            Together(190, 187, 100); Run(20);
            PutSaria(new Point(196, 100)); body.velocity = new Vector2(3f, 0f);
            object keys = Activator.CreateInstance(Inside("RoamButtons")); Set(keys, "X", 1);
            object legs = Call(Call(saria, "ReadRoamLegs", player, fairy), "For", Get<object>(saria, "RoamNature"));
            var arguments = new object[] { (uint)GameMain.GameUpdateCount, Get<object>(Mind, "senses"), Call(saria, "ReadRoamBody"), legs, keys, Activator.CreateInstance(Inside("SariaRoamHands"), true), true, false, new Vector2(291 * 16f, 1579f), null };
            object reflexes = Activator.CreateInstance(Inside("SariaRoamReflexes"), true);
            return (bool)Call(reflexes, "Update", arguments) ? $"chose {Get<object>(Get<object>(reflexes, "chosen"), "Kind")}" : null;
        });
        foreach (int layout in new[] { 11, 12, 13, 14 })
            Task($"a long row of islands with one jump that is too far, layout {layout}: that one is flown and the others are jumped", () => Crosses(() =>
            {
                var random = new UnifiedRandom(layout);
                Flat(400, 100); Open(180, 70, 264, 125); Liquid(180, 114, 264, 125, LiquidID.Lava);
                int x = 0, y = 100;
                while (true)
                {
                    x += random.Next(5, 9);
                    if (x > 78) break;
                    y = Math.Clamp(y + random.Next(-6, 6), 88, 104);
                    int width = random.Next(2, 5);
                    Block(180 + x, y, 180 + x + width - 1, y);
                    if (width > 2) Block(181 + x, y + 1, 180 + x + width - 2, y + 1);
                    x += width;
                }
                Together(172, 272, 100);
            }, _ => { }, 2000, 0.45f));
        for (int seed = 1; seed <= 6; seed++)
        {
            int dice = seed;
            Task($"a maze of tunnels, layout {dice}", () => Crosses(() => Maze(dice), _ => { }, 5000));
        }
    }

    /// <summary>A maze of 9 by 6 rooms, each 6 tiles wide and 7 high, with one way through. Her owner waits in the far corner.</summary>
    private static void Maze(int seed)
    {
        const int across = 9, down = 6, wide = 7, high = 8, left = 160, top = 60;
        var random = new Random(seed);
        NewWorld(400, 200);
        Block(left - 6, top - 6, left + across * wide + 6, top + down * high + 6);
        void Room(int x, int y) => Open(left + x * wide + 1, top + y * high + 1, left + x * wide + wide - 1, top + y * high + high - 1);
        bool[,] seen = new bool[across, down];
        var way = new Stack<Point>();
        way.Push(Point.Zero); seen[0, 0] = true; Room(0, 0);
        while (way.Count > 0)
        {
            Point at = way.Peek();
            Point[] next = new[] { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) }
                .Where(s => at.X + s.X is >= 0 and < across && at.Y + s.Y is >= 0 and < down && !seen[at.X + s.X, at.Y + s.Y]).ToArray();
            if (next.Length == 0) { way.Pop(); continue; }
            Point step = next[random.Next(next.Length)], to = new(at.X + step.X, at.Y + step.Y);
            seen[to.X, to.Y] = true; Room(to.X, to.Y);
            if (step.X != 0) { int wall = left + Math.Max(at.X, to.X) * wide; Open(wall, top + at.Y * high + 3, wall, top + at.Y * high + high - 1); }
            else { int floor = top + Math.Max(at.Y, to.Y) * high; Open(left + at.X * wide + 2, floor, left + at.X * wide + 5, floor); }
            way.Push(to);
        }
        Together(left + 4, left + across * wide - 3, top + high);
        PutOwner(left + across * wide - 3, top + down * high);
        hurtTicks = 0;
    }
}
