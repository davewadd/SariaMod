using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckWaterWalkingAnimation()
    {
        int type = ModContent.ProjectileType<Saria>();
        int oldFrameCount = GameMain.projFrames[type];
        GameMain.projFrames[type] = 99;
        uint tick = 70000;
        void FillLiquid(int liquid, int firstRow = 24)
        {
            for (int x = 24; x <= 29; x++)
            for (int y = firstRow; y <= 31; y++)
            {
                var tile = GameMain.tile[x, y];
                tile.LiquidType = liquid;
                tile.LiquidAmount = 255;
            }
        }
        void Advance(Saria saria, int expected, string context)
        {
            int previous = saria.Projectile.frame;
            for (int i = 0; i < 15; i++)
            {
                Tick(++tick);
                AdvanceWaterWalkingFixture(saria);
                int expectedNow = i < 14 ? previous : expected;
                Check(saria.Projectile.frame == expectedNow,
                    $"{context}: tick={i}, previous={previous}, expected={expectedNow}, actual={saria.Projectile.frame}, timer={saria.Projectile.frameCounter}");
            }
        }
        void CompareOriginalTiming(Saria saria, string context)
        {
            Saria original = NewSaria();
            original.Projectile.frame = saria.Projectile.frame;
            original.Projectile.frameCounter = saria.Projectile.frameCounter;
            original.Projectile.velocity = saria.Projectile.velocity;
            Vector2 position = saria.Projectile.position;
            var walkingFrames = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < 90; i++)
            {
                Tick(++tick);
                AdvanceOriginalWalkingFixture(original);
                AdvanceWaterWalkingFixture(saria);
                Check(saria.Projectile.frame == original.Projectile.frame && saria.Projectile.frameCounter == original.Projectile.frameCounter,
                    $"{context}: tick={i}, original={original.Projectile.frame}/{original.Projectile.frameCounter}, actual={saria.Projectile.frame}/{saria.Projectile.frameCounter}");
                Check(saria.Projectile.position == position && saria.Projectile.velocity == original.Projectile.velocity,
                    "frame adjustment does not alter physical movement");
                if (saria.Projectile.frame >= 36 && saria.Projectile.frame <= 39) walkingFrames.Add(saria.Projectile.frame);
            }
            Check(walkingFrames.SetEquals(new[] { 36, 37, 38, 39 }), "original ground/dry walking visits all four frames");
        }
        try
        {
            NewOwner();
            foreach (int liquid in new[] { LiquidID.Water, LiquidID.Honey, LiquidID.Lava })
            foreach (int direction in new[] { -1, 1 })
            foreach (bool manual in new[] { false, true })
            foreach (bool talking in new[] { false, true })
            {
                ResetTiles();
                FillLiquid(liquid);
                Saria saria = NewSaria();
                saria.Projectile.position = new Vector2(400, 404);
                saria.Projectile.wet = true;
                saria.Projectile.spriteDirection = direction;
                saria.Projectile.velocity = new Vector2(direction, 0);
                saria.SariaTalking = talking;
                Set(saria, "_linkCableManual", manual);
                foreach (int frame in new[] { 36, 40, 41, 42, 40, 41, 42, 40 })
                    Advance(saria, frame, $"submerged walking liquid={liquid}, manual={manual}, talking={talking}");

                for (int x = 24; x <= 29; x++) Tile(x, 30);
                CompareOriginalTiming(saria, "contact with liquid bed returns original walking and timing");

                ResetTiles();
                saria.Projectile.wet = false;
                CompareOriginalTiming(saria, "leaving liquid retains the original walking clock");
            }

            ResetTiles();
            Saria threshold = NewSaria();
            threshold.Projectile.wet = true;
            FillLiquid(LiquidID.Water, 28);
            Check(!(bool)Call(threshold, "IsSubmergedToShoulders"), "liquid below the shoulders does not enable swimming");
            FillLiquid(LiquidID.Water, 27); // Surface 432, foot anchor 478, head remains dry.
            foreach (int facing in new[] { -1, 1 })
            {
                threshold.Projectile.spriteDirection = facing;
                Check((bool)Call(threshold, "IsSubmergedToShoulders"), "shoulder immersion enables swimming with the head above water in both directions");
            }
            threshold.Projectile.velocity = Vector2.UnitX;
            Advance(threshold, 36, "shoulder-deep walking starts at the original first frame");
            Advance(threshold, 40, "shoulder-deep walking continues into the existing swimming frames");
            threshold.Projectile.position.Y = 404; // Shoulder Y=436 in a partially filled tile.
            for (int x = 24; x <= 29; x++) GameMain.tile[x, 27].LiquidAmount = 191;
            Check(!(bool)Call(threshold, "IsSubmergedToShoulders"), "actual partial surface just below shoulders does not enable swimming");
            for (int x = 24; x <= 29; x++) GameMain.tile[x, 27].LiquidAmount = 192;
            Check((bool)Call(threshold, "IsSubmergedToShoulders"), "actual partial surface just above shoulders enables swimming");
            threshold.Projectile.height = 100;
            Check((bool)Call(threshold, "IsSubmergedToShoulders"), "sprite height padding does not move the foot-anchored threshold");

            ResetTiles();
            FillLiquid(LiquidID.Water);
            foreach (Action<Saria> block in new Action<Saria>[] {
                s => s.Sleep = true, s => Set(s, "IsPlayerAsleep", true),
                s => s.Eating = 1, s => Set(s, "Sneezing", true),
                s => s.ChannelState = 1, s => s.TransformTimer = 1,
                s => s.Projectile.velocity.Y = -2 })
            {
                Saria saria = NewSaria();
                saria.Projectile.wet = true;
                saria.Projectile.frame = 18;
                saria.Projectile.frameCounter = 11;
                block(saria);
                Call(saria, "ApplySubmergedWalkingFrame", 36);
                Check(saria.Projectile.frame == 18 && saria.Projectile.frameCounter == 11,
                    "water walking cannot take over another action or rising animation");
            }

            foreach (bool wet in new[] { false, true })
            foreach (int state in new[] { 0, 1, 2, 3, 4 })
            foreach (Vector2 velocity in new[] { Vector2.Zero, new Vector2(.1f, 0), new Vector2(5, 0), new Vector2(1, -2), new Vector2(1, 6) })
            {
                Saria before = NewSaria(), after = NewSaria();
                before.Projectile.wet = after.Projectile.wet = wet;
                before.Projectile.ai[0] = after.Projectile.ai[0] = state;
                before.Projectile.velocity = after.Projectile.velocity = velocity;
                before.Projectile.frame = after.Projectile.frame = 36;
                before.SariaTalking = after.SariaTalking = true;
                for (int i = 0; i < 90; i++)
                {
                    Tick(++tick);
                    AdvanceOriginalWalkingFixture(before);
                    AdvanceWaterWalkingFixture(after);
                    Check(before.Projectile.frame == after.Projectile.frame && before.Projectile.frameCounter == after.Projectile.frameCounter,
                        $"non-walking/rising/action flow matches confirmed rollback: wet={wet}, ai={state}, velocity={velocity}, tick={i}");
                }
            }

            Saria source = NewSaria(), observer = NewSaria();
            int packetLength = Send(source).Length;
            foreach (int frame in new[] { 36, 40, 41, 42, 40, 36, 37 })
            {
                source.frameToSync = frame;
                source.syncedFrameCounter = 0;
                byte[] packet = Send(source);
                Check(packet.Length == packetLength, "water frames use the unchanged animation packet");
                GameMain.myPlayer = 1;
                Receive(observer, packet, source.Projectile.position, Vector2.UnitX);
                Check(observer.Projectile.frame == frame, "observing client receives the water walking/flying frame");
                GameMain.myPlayer = 0;
            }
            Console.WriteLine("PASS: water-only walking transition, original frame timing, bottom support, shoulder-level liquid surface, protected actions, unchanged dry/rise/fall/run flow and frame serialization.");
        }
        finally { GameMain.projFrames[type] = oldFrameCount; GameMain.myPlayer = 0; ResetTiles(); }
    }
}
