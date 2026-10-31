using System;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckActuatedTileProbes()
    {
        CheckActuatedProbeContacts();
        CheckActuatedFollowingCorrections();
        CheckActuatedNativeMovement();
        CheckActuatedNavigationSupport();
        Console.WriteLine("PASS: inactive actuated tiles match empty space for following probes, head/body movement, wall clearance and route support.");
    }

    private static void CheckActuatedProbeContacts()
    {
        var configs = Get<SariaDetectorConfig[]>(NewSaria(), "_detectorConfigs");
        var movement = typeof(SariaDetector).GetMethod("EvaluateForMovement", All);
        var dropping = typeof(SariaDetector).GetMethod("EvaluateForPlatformDrop", All);
        var fixtures = new[]
        {
            (Type: TileID.Stone, Half: false, Slope: SlopeType.Solid),
            (Type: TileID.Stone, Half: true, Slope: SlopeType.Solid),
            (Type: TileID.Stone, Half: false, Slope: SlopeType.SlopeDownLeft),
            (Type: TileID.Stone, Half: false, Slope: SlopeType.SlopeDownRight),
            (Type: TileID.Stone, Half: false, Slope: SlopeType.SlopeUpLeft),
            (Type: TileID.Stone, Half: false, Slope: SlopeType.SlopeUpRight),
            (Type: TileID.Platforms, Half: false, Slope: SlopeType.Solid),
            (Type: TileID.Platforms, Half: true, Slope: SlopeType.Solid),
            (Type: TileID.Platforms, Half: false, Slope: SlopeType.SlopeDownLeft),
            (Type: TileID.Platforms, Half: false, Slope: SlopeType.SlopeDownRight),
            (Type: TileID.Tables, Half: false, Slope: SlopeType.Solid)
        };
        foreach (var fixture in fixtures)
        {
            ResetTiles();
            Tile(40, 40, fixture.Type);
            var tile = GameMain.tile[40, 40];
            tile.HasActuator = true;
            tile.IsHalfBlock = fixture.Half;
            tile.Slope = fixture.Slope;
            int activeHits = 0;
            foreach (int direction in new[] { -1, 1 })
            foreach (float speed in new[] { -3f, 0f, 3f })
            foreach (SariaDetectorConfig config in configs)
            {
                SariaDetector.GetFacingDir(config.RotationDegrees, out int x, out int y);
                SariaDetector.GetProbeRects(in config, Vector2.Zero, x, y,
                    out Rectangle pink, out Rectangle green, out Rectangle yellow, 48, direction);
                foreach (Rectangle zone in new[] { pink, green, yellow })
                {
                    Vector2 sprite = new Vector2(641, fixture.Half ? 647 : 639) - zone.TopLeft();
                    for (int mode = 0; mode < 3; mode++)
                    {
                        SariaDetectorResult Read() => mode == 0
                            ? SariaDetector.Evaluate(in config, sprite, true, speed, 48, direction)
                            : mode == 1
                                ? (SariaDetectorResult)movement.Invoke(null, new object[] { config, sprite, speed, 48, direction, false })
                                : (SariaDetectorResult)dropping.Invoke(null, new object[] { config, sprite, true, speed, 48, direction, -1 });
                        tile.IsActuated = false;
                        SariaDetectorResult active = Read();
                        if (active.Pink || active.Green || active.Yellow || active.GreenPaused) activeHits++;
                        tile.IsActuated = true;
                        SariaDetectorResult inactive = Read();
                        Check(!inactive.Pink && !inactive.Green && !inactive.Yellow
                            && !inactive.IsActive && !inactive.GreenPaused,
                            $"actuated probe ignores type={fixture.Type}, half={fixture.Half}, slope={fixture.Slope}, direction={direction}, mode={mode}");
                        tile.IsActuated = false;
                        SariaDetectorResult restored = Read();
                        Check(active.Pink == restored.Pink && active.Green == restored.Green
                            && active.Yellow == restored.Yellow && active.IsActive == restored.IsActive
                            && active.GreenPaused == restored.GreenPaused,
                            "reactivating a tile immediately restores its existing probe behavior");
                    }
                }
            }
            Check(activeHits > 0, $"actuator fixture exercises active tile contacts for type={fixture.Type}, half={fixture.Half}, slope={fixture.Slope}");
        }
    }

    private static void CheckActuatedFollowingCorrections()
    {
        var configs = Get<SariaDetectorConfig[]>(NewSaria(), "_detectorConfigs");
        foreach (int direction in new[] { -1, 1 })
        foreach (bool ceiling in new[] { false, true })
        {
            ResetTiles();
            Vector2 sprite = new Vector2(direction > 0 ? 620 : 626, ceiling ? 564 : 550);
            if (ceiling) Tile(40, 36);
            (Vector2 Position, Vector2 Velocity, SariaDetectorResult[] Probes) Apply()
            {
                Vector2 position = sprite, velocity = new Vector2(1, 1);
                var probes = new SariaDetectorResult[configs.Length];
                SariaDetector.Apply(configs, probes, sprite, true, false,
                    ref position, ref velocity, 48, direction);
                return (position, velocity, probes);
            }
            var empty = Apply();
            Tile(40, 40);
            var floor = GameMain.tile[40, 40];
            floor.HasActuator = true;
            var active = Apply();
            Check(ceiling ? active.Probes[0].IsActive && active.Probes[1].Suppressed : active.Probes[0].Yellow,
                "active floor retains normal following support or settle-down detection");
            floor.IsActuated = true;
            var inactive = Apply();
            Check(inactive.Position == empty.Position && inactive.Velocity == empty.Velocity,
                "actuated floor applies no following position or velocity correction beyond empty space");
            Check(!inactive.Probes[0].Pink && !inactive.Probes[0].Green && !inactive.Probes[0].Yellow,
                "inactive foot support cannot pull Saria toward an actuated floor");
            if (ceiling)
                Check(inactive.Probes[1].Pink && !inactive.Probes[1].Suppressed,
                    "actuated floor cannot suppress a real head collision through false foot contact");
        }
    }

    private static void CheckActuatedNativeMovement()
    {
        foreach (int direction in new[] { -1, 1 })
        {
            ResetTiles();
            Vector2 start = new Vector2(direction > 0 ? 455 : 565, 436);
            Vector2 velocity = new Vector2(direction * 120, 0);
            var emptyHead = Move(start, velocity, headDirection: direction);
            Tile(32, 25);
            var obstacle = GameMain.tile[32, 25];
            obstacle.HasActuator = true;
            var activeHead = Move(start, velocity, headDirection: direction);
            Check(activeHead.position.X != emptyHead.position.X, "active tile still blocks lateral movement at the head node");
            obstacle.IsActuated = true;
            var inactiveHead = Move(start, velocity, headDirection: direction);
            Check(inactiveHead == emptyHead, "native head sweep passes through actuated tile exactly like empty space");

            foreach (ushort type in new[] { TileID.Stone, TileID.Platforms })
            {
                ResetTiles();
                Vector2 falling = new Vector2(638, 560);
                var emptyBody = Move(falling, new Vector2(0, 100), headDirection: direction);
                for (int x = 35; x <= 45; x++)
                {
                    Tile(x, 40, type);
                    var support = GameMain.tile[x, 40];
                    support.HasActuator = true;
                }
                var activeBody = Move(falling, new Vector2(0, 100), headDirection: direction);
                Check(activeBody.position.Y < emptyBody.position.Y, "active full block or platform retains native support");
                for (int x = 35; x <= 45; x++) { var support = GameMain.tile[x, 40]; support.IsActuated = true; }
                var inactiveBody = Move(falling, new Vector2(0, 100), headDirection: direction);
                Check(inactiveBody == emptyBody, "native body sweep falls through actuated blocks and platforms");
            }
        }
    }

    private static void CheckActuatedNavigationSupport()
    {
        var penalty = typeof(SariaPathfinder).GetMethod("GetSupportPenalty", All);
        foreach (ushort type in new[] { TileID.Stone, TileID.Platforms, TileID.Tables })
        {
            ResetTiles();
            float empty = (float)penalty.Invoke(null, new object[] { 40, 37, 2, 3, false });
            for (int x = 40; x <= 41; x++) Tile(x, 40, type);
            float active = (float)penalty.Invoke(null, new object[] { 40, 37, 2, 3, false });
            Check(active < empty, "active native support retains its pathfinding preference");
            for (int x = 40; x <= 41; x++) { var tile = GameMain.tile[x, 40]; tile.IsActuated = true; }
            Near((float)penalty.Invoke(null, new object[] { 40, 37, 2, 3, false }), empty,
                "actuated ground and platforms receive the same route-support cost as air");
            Check(SariaPathfinder.FootprintFits(40, 40, 2, 3), "path occupancy agrees that actuated tiles are passable");
        }
        foreach (int direction in new[] { -1, 1 })
        {
            ResetTiles();
            var owner = NewOwner();
            owner.Player.direction = direction;
            owner.Player.Center = new Vector2(direction > 0 ? 600 : 700, 650);
            var saria = NewSaria();
            float empty = SariaMovementExtensions.CalcWallSafeClose(saria.Projectile, 128);
            for (int y = 39; y <= 41; y++) Tile(40, y);
            float active = SariaMovementExtensions.CalcWallSafeClose(saria.Projectile, 128);
            Check(active < empty, "active wall column still limits the nearby idle position");
            for (int y = 39; y <= 41; y++) { var tile = GameMain.tile[40, y]; tile.IsActuated = true; }
            Near(SariaMovementExtensions.CalcWallSafeClose(saria.Projectile, 128), empty,
                "actuated wall cannot shorten the nearby idle distance");
        }
        ResetTiles();
    }
}
