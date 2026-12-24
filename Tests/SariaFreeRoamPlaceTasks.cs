using System;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;
using GameMain = Terraria.Main;

// Places a player takes her to: houses, caves and water, and what would hurt a person there.
internal static partial class SariaFreeRoamRuntimeTests
{
    // --- Houses ---

    private const int Ground = 150;

    private static void Door(int x, int floor)
    {
        Open(x, floor - 3, x, floor - 1);
        WorldGen.PlaceTile(x, floor - 1, TileID.ClosedDoor, true);
    }

    /// <summary>Walls, a door on both sides, and storeys of six rows joined by a platform opening that changes sides.</summary>
    private static void House(int left, int right, int storeys, bool doors = true)
    {
        int top = Ground - storeys * 6;
        Block(left, top, left, Ground - 1, TileID.WoodBlock);
        Block(right, top, right, Ground - 1, TileID.WoodBlock);
        for (int storey = 1; storey <= storeys; storey++)
        {
            int y = Ground - storey * 6;
            Block(left, y, right, y, TileID.WoodBlock);
            if (storey == storeys) continue;
            if (storey % 2 == 1) Platform(right - 6, right - 2, y); else Platform(left + 2, left + 6, y);
        }
        if (!doors) return;
        Door(left, Ground);
        Door(right, Ground);
    }

    private static bool AnyDoorOpen(int left, int top, int right, int bottom)
    {
        for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++) if (GameMain.tile[x, y].HasTile && GameMain.tile[x, y].TileType == TileID.OpenDoor) return true;
        return false;
    }

    private static string Followed(Watch watch, float within = 8f, int quickTurns = 1) =>
        Apart > within ? Fail($"is still {Apart:F1} tiles away", watch) : Footed || body.velocity.Y == 0f ? Clumsy(watch, quickTurns) : Fail("does not stand", watch);

    private static void Houses()
    {
        Begin("house", "Going into a house with her owner, to every floor and out again, using doors like a visitor.");
        foreach (int side in new[] { -1, 1 })
            Task($"in through the {(side < 0 ? "left" : "right")} door, and closes it behind her", () =>
            {
                Flat(400, Ground);
                House(190, 214, 1);
                int outside = side < 0 ? 180 : 225;
                Together(outside + side * 3, outside, Ground, facing: -side);
                Watch watch = RunUntilNear(300, Lead(new Point(202, Ground)));
                if (Feet.X < 191 * 16 || Feet.X > 214 * 16) return Fail("stayed outside", watch);
                if (AnyDoorOpen(188, Ground - 4, 217, Ground)) return Fail("left a door open", watch);
                return watch.Jumps > 0 || watch.Flying > 0 ? Fail("jumped through a door", watch) : Followed(watch);
            });
        Task("in one door and out of the other without stopping", () =>
        {
            Flat(400, Ground);
            House(190, 214, 1);
            Together(177, 180, Ground);
            Watch watch = RunUntilNear(700, Lead(new Point(240, Ground)));
            return Followed(watch) ?? (watch.Turns > 1 ? Fail("turned around inside", watch) : null);
        });
        foreach (int storey in new[] { 1, 2, 3 })
        {
            Task($"up to floor {storey} from outside", () =>
            {
                Flat(400, Ground);
                House(190, 214, 4);
                Together(177, 180, Ground);
                Watch watch = RunUntilNear(420 + storey * 110, Lead(new Point(202, Ground - storey * 6)));
                return Math.Abs(At.Y - (Ground - storey * 6)) > 1 ? Fail("is on another floor", watch) : watch.Flying > 60 ? Fail("flew where stairs lead up", watch) : Followed(watch);
            });
            Task($"down from floor {storey} and outside", () =>
            {
                Flat(400, Ground);
                House(190, 214, 4);
                Together(205, 202, Ground - storey * 6);
                Watch watch = RunUntilNear(420 + storey * 110, Lead(new Point(178, Ground)));
                return watch.Flying > 60 ? Fail("flew down instead of dropping through platforms", watch) : Followed(watch);
            });
        }
        Task("past tables and chairs without climbing over them", () =>
        {
            Flat(400, Ground);
            House(190, 220, 1);
            foreach (int x in new[] { 198, 206 }) { WorldGen.PlaceTile(x, Ground - 1, TileID.Tables, true); WorldGen.PlaceTile(x + 3, Ground - 1, TileID.Chairs, true); }
            Together(192, 195, Ground);
            Watch watch = RunUntilNear(500, Lead(new Point(217, Ground)));
            return watch.Jumps > 0 ? Fail("jumped", watch) : Followed(watch);
        });
        Task("her owner walls themselves in, and she waits calmly outside", () =>
        {
            Flat(400, Ground);
            House(190, 200, 1, doors: false);
            Together(184, 195, Ground);
            Watch watch = Run(1500, _ => OwnerKeys(0));
            Watch later = Run(900, _ => OwnerKeys(0));
            if (later.Turns > 8) return Fail("ran up and down in front of the wall", later);
            return Apart > 20f ? Fail("went away", later) : Clumsy(watch, 1) ?? Clumsy(later, 1);
        });
    }

    // --- Caves ---

    private static void NaturalCave(int seed)
    {
        NewWorld(260, 160);
        var random = new UnifiedRandom(seed);
        var solid = new bool[260, 160];
        for (int x = 0; x < 260; x++) for (int y = 0; y < 160; y++) solid[x, y] = x < 8 || x > 251 || y < 40 || y > 125 || random.NextFloat() < 0.43f;
        for (int round = 0; round < 5; round++)
        {
            var next = new bool[260, 160];
            for (int x = 1; x < 259; x++) for (int y = 1; y < 159; y++)
            {
                int around = 0;
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) if (solid[x + dx, y + dy]) around++;
                next[x, y] = around >= 5 || x < 8 || x > 251 || y < 40 || y > 125;
            }
            solid = next;
        }
        for (int x = 0; x < 260; x++) for (int y = 0; y < 160; y++) if (solid[x, y]) Block(x, y, x, y);
    }

    private static Point? StandNear(int x, int y)
    {
        object tiles = Activator.CreateInstance(Inside("SariaRoamTiles"), true);
        Call(tiles, "Begin", x, y, false);
        for (int off = 0; off < 30; off++)
            for (int dx = -off; dx <= off; dx++)
                for (int dy = -off; dy <= off; dy++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == off && (bool)Call(tiles, "CanStand", x + dx, y + dy)) return new Point(x + dx, y + dy);
        return null;
    }

    private static void Caves()
    {
        Begin("cave", "Underground with her owner: low passages, shafts, natural caves, dead ends and a tunnel dug right now.");
        foreach (int height in new[] { 3, 4, 5 })
            Task($"a passage {height} tiles high and 30 long", () =>
            {
                Flat(400, Ground);
                Block(190, 100, 219, Ground - height - 1);
                Together(177, 180, Ground);
                Watch watch = RunUntilNear(620, Lead(new Point(232, Ground)));
                return watch.Jumps > 1 || watch.Flying > 0 ? Fail("hopped around in it", watch) : Followed(watch);
            });
        Task("a crack of two tiles she does not fit through: she stays out of it", () =>
        {
            Flat(400, Ground);
            Block(190, 60, 395, Ground - 3);
            Together(180, 184, Ground);
            Watch watch = Run(900, tick => { if (tick < 150) { player.position.X += 1f; player.velocity = new Vector2(1f, 0f); } else player.velocity = Vector2.Zero; });
            return watch.Turns > 8 ? Fail("ran back and forth in front of it", watch) : Clumsy(watch, 1);
        });
        foreach (int width in new[] { 2, 3, 5 })
            Task($"up a shaft {width} tiles wide and 14 high", () =>
            {
                Flat(400, Ground);
                Block(200, Ground - 14, 300, Ground - 1);
                Open(212, Ground - 14, 211 + width, Ground - 1);
                Open(200, Ground - 4, 211 + width, Ground - 1);
                Together(200, 204, Ground);
                Watch watch = RunUntilNear(620, Lead(new Point(222 + width, Ground - 14)));
                return Followed(watch);
            });
        foreach (int side in new[] { -1, 1 })
            Task($"a dead end lies between them, the way leads around {(side < 0 ? "below" : "above")}", () =>
            {
                Flat(400, Ground);
                Block(180, 110, 240, Ground - 1);
                Open(181, 130, 239, 133);                        // the hall, cut in two
                Block(210, 130, 212, 133);
                int other = side < 0 ? 138 : 122;                // the way around
                Open(196, other, 226, other + 3);
                Open(196, Math.Min(130, other), 199, Math.Max(133, other + 3));
                Open(223, Math.Min(130, other), 226, Math.Max(133, other + 3));
                Together(205, 216, 134);
                Watch watch = Run(1500, _ => OwnerKeys(0));
                return Followed(watch, 9f);
            });
        for (int seed = 1; seed <= 6; seed++)
        {
            int cave = seed;
            Task($"natural cave {seed}, {(cave % 2 == 0 ? "leftward" : "rightward")}", () =>
            {
                for (int attempt = 0; ; attempt++)
                {
                    NaturalCave(cave * 100 + attempt);
                    int way = cave % 2 == 0 ? -1 : 1;
                    if (StandNear(130 - way * 55, 80) is not { } start || StandNear(130 + way * 55, 90) is not { } end) continue;
                    if (SariaPathfinder.FindPath(new Vector2(start.X * 16f, start.Y * 16f - 24f), new Vector2(end.X * 16f, end.Y * 16f - 24f), 2, 3, 400, true) == null) { if (attempt > 60) return "no cave with a way through"; continue; }
                    Together(start.X, start.X, start.Y);
                    // They look back and wait when she is a screen half away, as anyone would.
                    Watch watch = RunUntilNear(3600, Lead(end, 2.4f, 24f));
                    return leaderWaited > 900 ? Fail($"kept them waiting for {leaderWaited} ticks", watch) : Apart > 10f ? Fail($"is still {Apart:F1} tiles away", watch) : Clumsy(watch, 5, 3, 2);
                }
            });
        }
        Task("a tunnel her owner digs right now", () =>
        {
            Flat(400, Ground);
            Block(200, 90, 395, Ground - 1);
            Together(193, 197, Ground);
            Watch watch = Run(1500, tick =>
            {
                int edge = (int)((player.Center.X + 14f) / 16f);
                bool open = !GameMain.tile[edge, Ground - 1].HasTile;
                if (!open && tick % 24 == 0) Open(edge, Ground - 3, edge, Ground - 1);
                player.itemAnimation = 10;
                OwnerKeys(tick < 1300 ? 1 : 0, speed: 1.5f);
            });
            return Followed(watch) ?? (watch.Farthest > 13f * 16f ? Fail("fell behind", watch) : null);
        });
    }

    // --- Water ---

    /// <summary>Her owner crosses at the height of the shore, by boat or with water walking.</summary>
    private static Action<int> Cross(int toX, float speed = 3f) => _ =>
    {
        int way = Math.Sign(toX * 16f - player.Center.X);
        player.velocity = Math.Abs(toX * 16f - player.Center.X) > speed ? new Vector2(way * speed, 0f) : Vector2.Zero;
        player.position += player.velocity;
        if (way != 0) player.direction = way;
    };

    private static int wetTicks, underTicks, overTicks;
    private static void SeeWater()
    {
        if (Get<bool>(Get<object>(saria, "roamKeys"), "Flying") && GameMain.tile[(int)(Feet.X / 16f), (int)((Feet.Y - 6f) / 16f)].LiquidAmount == 0) overTicks++;
        bool Wet(float up) => GameMain.tile[(int)(Feet.X / 16f), (int)((Feet.Y - up) / 16f)].LiquidAmount > 100;
        if (Wet(6f)) wetTicks++;
        if (Wet(52f)) underTicks++;
    }

    private static void Pond(int left, int right, int depth) { Open(left, Ground, right, Ground + depth - 1); Liquid(left, Ground, right, Ground + depth - 1); }

    private static void Waters()
    {
        Begin("water", "Ponds and lakes: her first form gets across, the water form is at home in it, the fire form stays dry.");
        string[] forms = { "first form", "water form", "fire form" };
        foreach (int form in new[] { 0, 1, 2 })
        {
            foreach (int width in new[] { 14, 50 })
                Task($"{forms[form]} crosses {width} tiles of deep water behind her owner", () =>
                {
                    Flat(400, Ground);
                    Pond(180, 179 + width, 9);
                    Together(166, 170, Ground, form);
                    wetTicks = underTicks = overTicks = 0;
                    Watch watch = RunUntilNear(700 + width * 12, Cross(190 + width), _ => SeeWater());
                    if (form == 2 && wetTicks > 0) return Fail($"was in the water for {wetTicks} ticks", watch);
                    if (form == 0 && underTicks > 200) return Fail($"was under water for {underTicks} ticks", watch);
                    if (form == 1 && overTicks > 60) return Fail($"flew over the water she likes for {overTicks} ticks", watch);
                    return Followed(watch, 9f, 2);
                });
            Task($"{forms[form]} while her owner dives to the ground of a pond and stays", () =>
            {
                Flat(400, Ground);
                Pond(180, 205, 12);
                Together(170, 174, Ground, form);
                wetTicks = underTicks = overTicks = 0;
                Watch watch = RunUntilNear(1100, Lead(new Point(192, Ground + 12)), _ => SeeWater());
                if (form == 2) return wetTicks > 0 ? Fail($"was in the water for {wetTicks} ticks", watch) : Math.Abs(Feet.X / 16f - 192f) > 24f ? Fail("did not wait at the shore", watch) : Clumsy(watch, 2);
                if (form == 1) return Apart > 8f ? Fail($"did not dive after them, {Apart:F1} tiles away", watch) : Clumsy(watch, 2);
                return Math.Abs(Feet.X / 16f - 192f) > 24f ? Fail("went away", watch) : Clumsy(watch, 2);
            });
            Task($"{forms[form]} and a puddle one tile deep", () =>
            {
                Flat(400, Ground);
                Pond(180, 187, 1);
                Together(166, 170, Ground, form);
                wetTicks = underTicks = overTicks = 0;
                Watch watch = RunUntilNear(420, Cross(200), _ => SeeWater());
                if (form == 2 && wetTicks > 0) return Fail($"stepped into it for {wetTicks} ticks", watch);
                return form != 2 && overTicks > 0 ? Fail("flew over a puddle", watch) : Followed(watch);
            });
        }
        foreach (int bank in new[] { 1, 3 })
            Task($"out of the water over a bank {bank} tiles high", () =>
            {
                Flat(400, Ground);
                Pond(180, 200, 9);
                Open(180, Ground, 200, Ground + bank - 1);
                Together(192, 196, Ground + 7);
                PutOwner(212, Ground);
                Watch watch = RunUntilNear(700, _ => OwnerKeys(0));
                return Followed(watch, 9f, 2);
            });
        Task("water form through a flooded tunnel", () =>
        {
            Flat(400, Ground);
            Pond(180, 190, 12);
            Pond(215, 225, 12);
            Open(191, Ground + 7, 214, Ground + 11);
            Liquid(191, Ground + 7, 214, Ground + 11);
            Block(191, Ground - 14, 214, Ground - 1);
            Together(170, 174, Ground, 1);
            Watch watch = RunUntilNear(1500, Lead(new Point(235, Ground)));
            return Followed(watch, 9f, 2);
        });
    }

    // --- What hurts ---

    private static int hurtTicks, plateTicks;
    private static void SeeHarm()
    {
        bool hurt = false;
        for (int x = (int)((Feet.X - 10f) / 16f); x <= (int)((Feet.X + 10f) / 16f); x++)
        {
            for (int y = (int)((Feet.Y - 38f) / 16f); y <= (int)((Feet.Y - 1f) / 16f); y++)
                if (GameMain.tile[x, y] is { LiquidAmount: > 60 } tile && tile.LiquidType == LiquidID.Lava) hurt = true;
            Tile under = GameMain.tile[x, (int)((Feet.Y + 2f) / 16f)];
            if (body.velocity.Y >= 0f && under.HasTile && under.TileType == TileID.Spikes) hurt = true;
            Tile feet = GameMain.tile[x, (int)((Feet.Y - 2f) / 16f)];
            if (Footed && feet.HasTile && feet.TileType == TileID.PressurePlates) plateTicks++;
        }
        if (hurt) hurtTicks++;
    }

    private static void Hazards()
    {
        Begin("hazard", "Lava, spikes, pressure plates and locked doors on the way: she gets past them the way a careful player does.");
        foreach (int width in new[] { 3, 8, 30 })
            foreach (int way in new[] { 1, -1 })
                Task($"{width} tiles of lava to the {(way > 0 ? "right" : "left")}", () =>
                {
                    Flat(400, Ground);
                    int left = 200 - width / 2;
                    Open(left, Ground, left + width - 1, Ground + 3);
                    Liquid(left, Ground + 1, left + width - 1, Ground + 3, LiquidID.Lava);
                    Together(200 - way * (width / 2 + 15), 200 - way * (width / 2 + 12), Ground, facing: way);
                    hurtTicks = 0;
                    Watch watch = RunUntilNear(600 + width * 14, Lead(new Point(200 + way * (width / 2 + 12), Ground)), _ => SeeHarm());
                    return hurtTicks > 0 ? Fail($"touched lava for {hurtTicks} ticks", watch) : Followed(watch, 9f, 2);
                });
        foreach (int width in new[] { 2, 6 })
            Task($"{width} tiles of spikes on the ground", () =>
            {
                Flat(400, Ground);
                Block(200, Ground, 199 + width, Ground, TileID.Spikes);
                Together(186, 190, Ground);
                hurtTicks = 0;
                Watch watch = RunUntilNear(520, Lead(new Point(214 + width, Ground)), _ => SeeHarm());
                return hurtTicks > 0 ? Fail($"stood on spikes for {hurtTicks} ticks", watch) : Followed(watch, 9f, 2);
            });
        Task("spikes at the bottom of a pit she could drop into", () =>
        {
            Flat(400, Ground);
            Open(200, Ground, 205, Ground + 8);
            Block(200, Ground + 9, 205, Ground + 9, TileID.Spikes);
            Together(186, 190, Ground);
            hurtTicks = 0;
            Watch watch = RunUntilNear(520, Lead(new Point(222, Ground)), _ => SeeHarm());
            return hurtTicks > 0 || Feet.Y > Ground * 16 + 20 ? Fail("went into the pit", watch) : Followed(watch, 9f, 2);
        });
        foreach (int plates in new[] { 1, 4 })
            Task($"{plates} pressure plate{(plates > 1 ? "s" : "")} on the way: she jumps over", () =>
            {
                Flat(400, Ground);
                for (int i = 0; i < plates; i++) Block(200 + i, Ground - 1, 200 + i, Ground - 1, TileID.PressurePlates);
                Together(186, 190, Ground);
                plateTicks = 0;
                Watch watch = RunUntilNear(520, Lead(new Point(214, Ground)), _ => SeeHarm());
                return plateTicks > 0 ? Fail($"stepped on it for {plateTicks} ticks", watch) : Followed(watch);
            });
        Task("a pressure plate in a passage too low to jump: she goes on rather than staying behind", () =>
        {
            Flat(400, Ground);
            Block(192, 100, 210, Ground - 4);
            Block(200, Ground - 1, 200, Ground - 1, TileID.PressurePlates);
            Together(183, 187, Ground);
            return Followed(RunUntilNear(600, Lead(new Point(224, Ground))));
        });
        foreach (bool locked in new[] { true, false })
            Task(locked ? "a locked door stays closed, and she finds the way over the wall" : "the same door unlocked is simply used", () =>
            {
                Flat(400, Ground);
                Block(200, Ground - 9, 200, Ground - 1, TileID.WoodBlock);
                Door(200, Ground);
                if (locked) for (int y = 0; y < 3; y++) GameMain.tile[200, Ground - 3 + y].TileFrameY = (short)(11 * 54 + y * 18);
                Together(186, 190, Ground);
                PutOwner(212, Ground);
                bool opened = false;
                Watch watch = RunUntilNear(700, _ => OwnerKeys(0), _ => opened |= AnyDoorOpen(198, Ground - 4, 202, Ground));
                if (opened == locked) return Fail(locked ? "opened it" : "did not use it", watch);
                return !locked && watch.Jumps > 0 ? Fail("jumped", watch) : Followed(watch, 9f);
            });
        Task("a wall switched off by an actuator is no wall", () =>
        {
            Flat(400, Ground);
            Block(200, Ground - 12, 203, Ground - 1);
            for (int x = 200; x <= 203; x++) for (int y = Ground - 12; y < Ground; y++) { Tile tile = GameMain.tile[x, y]; tile.IsActuated = true; }
            Together(186, 190, Ground);
            Watch watch = RunUntilNear(500, Lead(new Point(216, Ground)));
            return watch.Jumps > 0 || watch.Flying > 0 ? Fail("went over it", watch) : Followed(watch);
        });
    }
}
