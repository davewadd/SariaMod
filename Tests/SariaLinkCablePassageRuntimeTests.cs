using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckAirGapPassages()
    {
        var failures = new List<string>();
        foreach (int direction in new[] { 1, -1 })
        foreach (float speed in new[] { 0.19f, 3.25f, 120f })
        foreach (float hover in new[] { 0f, 0.01f })
        {
            ResetTiles();
            // Screenshot 450: ###### / ...### / ....## / four air rows /
            // ..#... (single post). Mirroring keeps the same physical spacing.
            int X(int column) => direction > 0 ? 30 + column : 45 - column;
            for (int c = 0; c < 6; c++) Tile(X(c), 30);
            for (int c = 3; c < 6; c++) Tile(X(c), 31);
            for (int c = 4; c < 6; c++) Tile(X(c), 32);
            for (int row = 37; row < 41; row++) Tile(X(2), row);
            float bodyX = direction > 0 ? X(2) * 16 - 7 : (X(2) + 1) * 16 - 15;
            Vector2 start = new Vector2(bodyX, 37 * 16 - 40 - hover);
            CheckPassageTravel("screenshot stepped overhang", start, direction, speed, failures);

            ResetTiles();
            // Airborne approach to a wall-top doorway. A one-tile roof lip
            // reaches farther into the air than the wall and its upper sill.
            for (int c = 4; c < 9; c++)
            {
                Tile(X(c), 30);
                for (int row = 34; row < 43; row++) Tile(X(c), row);
            }
            Tile(X(3), 30);
            float approachX = direction > 0 ? X(2) * 16 - 7 : (X(2) + 1) * 16 - 15;
            CheckPassageTravel("airborne doorway with roof lip", new Vector2(approachX, 501f - hover),
                direction, speed, failures);
        }
        Check(failures.Count == 0, string.Join("\n", failures));
        CheckGapPassageGuards();
        CheckNativeSpriteSupport();
        CheckRaisedSillManualApproach();
        Console.WriteLine("PASS: screenshot stepped overhang and airborne wall-top doorway, both facings and fractional/high speeds.");
    }

    private static void CheckRaisedSillManualApproach()
    {
        var failures = new List<string>();
        foreach (int facing in new[] { -1, 1 })
        foreach (int gap in new[] { 2, 3, 4 })
        foreach (float fraction in new[] { 0f, 0.25f })
        foreach (bool jump in new[] { false, true })
        {
            ResetTiles();
            for (int x = 30; x < 91; x++) Tile(x, 40);
            for (int y = 41 + gap; y < 60; y++) Tile(60, y);
            float sill = (41 + gap) * 16;
            float startX = facing > 0 ? 60 * 16 - 22 - 2 : 61 * 16 + 2;
            var saria = NewSaria(); saria.Projectile.spriteDirection = facing;
            saria.Projectile.position = new Vector2(startX + facing * fraction, sill - 40 + 24 + fraction) - new Vector2(13, 36);
            var owner = NewOwner();
            saria.SariaTalking = true;
            bool sawRaisedHeadClearance = false;
            bool crossed = false;
            for (uint tick = 0; tick < 150; tick++)
            {
                Tick(67000 + tick * 2);
                bool up = saria.Projectile.position.Y + 76 > sill - 1;
                Capture(owner, left: facing < 0, right: facing > 0, up: up && !jump, jump: up && jump);
                Tick(67001 + tick * 2);
                Call(saria, "UpdateLinkCableManualControl", owner, true);
                Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                Call(saria, "RefreshLinkCableProbeContacts");
                var contacts = Get<SariaDetectorResult[]>(saria, "_detectorResults");
                if (contacts[1].Suppressed && !contacts[0].IsActive && saria.Projectile.position.Y + 76 > sill)
                    sawRaisedHeadClearance = true;
                Vector2 currentBody = saria.Projectile.position + new Vector2(13, 36);
                if ((facing > 0 ? currentBody.X > 61 * 16 : currentBody.X + 22 < 60 * 16)
                    && currentBody.Y >= 41 * 16 - 0.02f && currentBody.Y + 40 <= sill + 0.02f)
                    crossed = true;
                Check(!Collision.SolidCollision(saria.Projectile.position + new Vector2(13, 36), 22, 40),
                    "rising into a low opening never pushes the body into the sill or ceiling");
                Check(saria.SariaTalking, "raised-sill movement preserves normal conversation");
            }
            float bodyX = saria.Projectile.position.X + 13;
            var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
            Console.WriteLine($"MANUAL RAISED SILL: gap={gap}, facing={facing}, fraction={fraction}, jump={jump}, crossed={crossed}, body={saria.Projectile.position + new Vector2(13, 36)}, feetY={saria.Projectile.position.Y + 76}, sillY={sill}, head={probes[1].Pink}/{probes[1].Green}, suppressed={probes[1].Suppressed}");
            if (crossed != (gap >= 3)) failures.Add($"unsupported raised-sill gap={gap}, facing={facing}, fraction={fraction}, jump={jump}, crossed={crossed}");
            if (gap == 3)
                Check(sawRaisedHeadClearance, "head probe display matches passage entry before the feet clear the sill");
            if (gap == 3)
            {
                saria.Projectile.position = new Vector2(startX, sill - 40) - new Vector2(13, 36);
                saria.Projectile.velocity = Vector2.Zero;
                for (uint tick = 0; tick < 150; tick++)
                {
                    Tick(67500 + tick * 2);
                    Capture(owner, left: facing < 0, right: facing > 0);
                    Tick(67501 + tick * 2);
                    Call(saria, "UpdateLinkCableManualControl", owner, true);
                    Call(saria, "ApplyLinkCableManualMovement", owner.Player, owner, true);
                }
                bodyX = saria.Projectile.position.X + 13;
                crossed = facing > 0 ? bodyX > 61 * 16 : bodyX + 22 < 60 * 16;
                if (!crossed) failures.Add($"level three-tile entrance, facing={facing}, bodyX={bodyX}");
            }
        }
        Check(failures.Count == 0, string.Join("; ", failures));
    }

    private static void CheckGapPassageGuards()
    {
        bool Compact(Vector2 body) => (bool)Motion.GetMethod("IsInLowPassage", All)
            .Invoke(null, new object[] { body - new Vector2(13, 36), 48, 1, false });
        ResetTiles();
        for (int x = 34; x < 37; x++) Tile(x, 32);
        for (int y = 37; y < 41; y++) Tile(32, y);
        Vector2 overGap = new Vector2(550, 552);
        Check(Compact(overGap), "support behind the feet allows traversing air beneath the screenshot overhang");
        var saria = NewSaria();
        saria.Projectile.position = overGap - new Vector2(13, 36);
        var owner = NewOwner();
        Set(saria, "_linkCableJumpsUsed", 3);
        Call(saria, "UpdateLinkCableVerticalMovement", owner.Player, owner, Vector2.Zero);
        Check(Get<int>(saria, "_linkCableJumpsUsed") == 3, "passage clearance across air does not count as landing or refill jumps");
        Call(saria, "RefreshLinkCableProbeContacts");
        var probes = Get<SariaDetectorResult[]>(saria, "_detectorResults");
        Check(probes[1].Suppressed && !probes[0].IsActive, "head suppression can span a gap without falsely showing foot contact");

        ResetTiles();
        for (int x = 37; x < 41; x++) Tile(x, 32);
        Tile(32, 37);
        Check(!Compact(new Vector2(600, 552)), "distant support beyond a sprite width cannot suppress the head");
        Tile(34, 37);
        for (int y = 32; y <= 40; y++) Tile(36, y);
        Check(!Compact(new Vector2(600, 552)), "a blocking wall prevents qualifying support on its far side");
        ResetTiles();
        for (int x = 34; x < 37; x++) Tile(x, 32);
        Tile(32, 37);
        var support = GameMain.tile[32, 37]; support.IsActuated = true;
        Check(!Compact(overGap), "actuated support does not qualify a passage across air");
        support.IsActuated = false;
        var wall = Move(overGap, new Vector2(0, -80), headDirection: 1);
        Check(wall.position.Y >= 527.99f, "the compact physical body still cannot pass through the overhang ceiling");

        ResetTiles();
        for (int x = 30; x < 91; x++) Tile(x, 40);
        for (int y = 44; y < 60; y++) Tile(60, y);
        var rising = new Vector2(938, 681.5f) - new Vector2(13, 36);
        bool RisingClearance() => (bool)Motion.GetMethod("CanRiseIntoLowPassage", All)
            .Invoke(null, new object[] { rising, 48, 1, false });
        Collision.up = true; Collision.down = false;
        Collision.stair = true; Collision.stairFall = true; Collision.sloping = false;
        Check(RisingClearance(), "reachable raised sill qualifies before the head can stop upward movement");
        Check(Collision.up && !Collision.down && Collision.stair && Collision.stairFall && !Collision.sloping,
            "raised entry clearance preserves native collision flags");
        var roof = GameMain.tile[59, 40]; roof.IsActuated = true;
        Check(!RisingClearance(), "an actuated tile at the head does not suppress ordinary head collision");
        roof.IsActuated = false;
        Tile(60, 43);
        Check(!RisingClearance(), "a two-tile opening cannot qualify the raised entry");
        ResetTiles();
        for (int x = 30; x < 91; x++) Tile(x, 40);
        Check(!RisingClearance(), "a ceiling without reachable passage support retains head collision");
    }

    private static void CheckNativeSpriteSupport()
    {
        foreach (ushort type in new ushort[] { TileID.Tables, TileID.WorkBenches, 400 })
        foreach (int direction in new[] { -1, 1 })
        {
            ResetTiles();
            GameMain.tileSolid[type] = false;
            GameMain.tileSolidTop[type] = true;
            for (int x = 38; x <= 42; x++) Tile(x, 40, type);
            var landed = Move(new Vector2(630, 550), new Vector2(0, 100), headDirection: direction);
            Near(landed.position.Y, 600, "native standable sprite tops stop downward movement");
            var saria = NewSaria();
            saria.Projectile.position = landed.position - new Vector2(13, 36);
            saria.Projectile.spriteDirection = direction;
            Call(saria, "RefreshLinkCableProbeContacts");
            Check(Get<SariaDetectorResult[]>(saria, "_detectorResults")[0].IsActive,
                "feet report real support on standable sprites in both facings");
            var owner = NewOwner();
            Set(saria, "_linkCableJumpsUsed", 3);
            Call(saria, "UpdateLinkCableVerticalMovement", owner.Player, owner, Vector2.Zero);
            Check(Get<int>(saria, "_linkCableJumpsUsed") == 0, "landing on a standable sprite restores jumps");
            var drop = Move(landed.position, new Vector2(0, 5), true, direction);
            Near(drop.position.Y, 605, "Down drops through native standable sprite tops");
            var rise = Move(new Vector2(630, 660), new Vector2(0, -100), headDirection: direction);
            Near(rise.position.Y, 560, "one-way sprite tops remain passable from below");
            var side = Move(new Vector2(570, 650), new Vector2(130, 0), headDirection: direction);
            Near(side.position.X, 700, "standable sprite tops do not become horizontal walls");
            if (type != 400)
            {
                var configs = (SariaDetectorConfig[])typeof(Saria).GetField("_detectorConfigs", All).GetValue(null);
                var normal = SariaDetector.Evaluate(in configs[0], saria.Projectile.position, true,
                    0f, 48, direction);
                Check(!normal.IsActive, "ordinary following retains its existing furniture rules");
            }
            for (int x = 38; x <= 42; x++) { var tile = GameMain.tile[x, 40]; tile.IsActuated = true; }
            var actuated = Move(new Vector2(630, 550), new Vector2(0, 100), headDirection: direction);
            Near(actuated.position.Y, 650, "actuated standable sprites do not block movement");
            for (int x = 38; x <= 42; x++) { var tile = GameMain.tile[x, 40]; tile.IsActuated = false; tile.TileFrameY = 18; }
            var belowTop = Move(new Vector2(630, 550), new Vector2(0, 100), headDirection: direction);
            Near(belowTop.position.Y, 650, "non-top furniture frames do not form extra floors");
            GameMain.tileSolidTop[type] = false;
            var decorative = Move(new Vector2(630, 550), new Vector2(0, 100), headDirection: direction);
            Near(decorative.position.Y, 650, "decorative non-standable sprites remain passable");
        }
        Console.WriteLine("PASS: native table/workbench/custom sprite support, drop-through, sides, jump reset, actuation and unchanged ordinary probes.");
    }

    private static void CheckPassageTravel(string fixture, Vector2 start, int direction,
        float speed, List<string> failures)
    {
        Vector2 position = start;
        float remaining = 120f;
        while (remaining > 0f)
        {
            float step = Math.Min(speed, remaining);
            var body = Move(position, new Vector2(direction * step, 0f));
            var head = Move(position, new Vector2(direction * step, 0f), headDirection: direction);
            if (Vector2.DistanceSquared(body.position, head.position) > 0.001f)
            {
                string detail = $"{fixture}: direction={direction}, speed={speed}, start={start}, "
                    + $"at={position}, body={body.position}, withHead={head.position}";
                Console.WriteLine("PASSAGE BLOCK: " + detail);
                var cast = Motion.GetMethod("GetPassageClearance", All);
                float full = (float)cast.Invoke(null, new object[] { body.position, -24.1f, 22, 40, true });
                float first = (float)cast.Invoke(null, new object[] { body.position, -12.05f, 22, 40, true });
                float second = (float)cast.Invoke(null, new object[] { body.position + new Vector2(0, first), -12.05f, 22, 40, true });
                Console.WriteLine($"PASSAGE CAST: full={full}, split={first + second}");
                failures.Add(detail);
                return;
            }
            Near(head.position.X - position.X, direction * step, fixture + " retains every horizontal step");
            Near(head.position.Y, start.Y, fixture + " does not force vertical displacement");
            position = head.position;
            remaining -= step;
        }
    }
}
