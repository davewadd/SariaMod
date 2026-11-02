using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckWaterShotTileEdges()
    {
        // The DEBUG planner and eased ball must agree with each other the same way.
        foreach (bool debug in new[] { false, true })
        {
            bool saved = SetWaterDebug(debug);
            try { CheckWaterShotTileEdges(debug); }
            finally { SetWaterDebug(saved); }
        }
    }

    private static void CheckWaterShotTileEdges(bool debug)
    {
        ResetTiles(); ClearAimEnemies();
        Type planner = typeof(Saria).Assembly.GetType("SariaMod.Items.Sapphire.SariaWaterShotPlanner", true);
        MethodInfo planMethod = planner.GetMethod("TryPlan", All);
        bool savedDedicated = GameMain.dedServ;
        GameMain.dedServ = true;
        int directPlans = 0, mismatches = 0;
        try
        {
            Tile(106, 100);
            Tile slopeTile = GameMain.tile[106, 100];
            slopeTile.Slope = (SlopeType)1;
            NPC enemy = AimEnemy(0, new Vector2(1724, 1600), Vector2.Zero, true);
            foreach (int direction in new[] { -1, 1 })
            for (float originY = 1544.375f; originY < 1656; originY += 2f)
            for (int targetY = 1552; targetY < 1664; targetY += 2)
            {
                slopeTile.Slope = (SlopeType)(1 + ((targetY - 1552) / 2) % 4);
                Vector2 origin = new Vector2(direction > 0 ? 1600.375f : 1807.625f, originY);
                enemy.Center = new Vector2(direction > 0 ? 1724 : 1684, targetY);
                object[] args = { origin, origin, 108, 1f, null };
                bool valid = (bool)planMethod.Invoke(null, args);
                object plan = args[4];
                if (!valid || Get<int>(plan, "DirectHits") == 0) continue;
                directPlans++;
                Vector2 destination = Get<Vector2>(plan, "Destination");
                IceImbuedWaterBall ball = PlannedBall();
                ball.Projectile.width = ball.Projectile.height = 88;
                ball.Projectile.Center = origin;
                Call(ball, "SetPlannedDestination", destination);
                Set(ball, "sariaManaged", true);
                Set(ball, "releaseCommitted", true);
                Set(ball, "lifecycleInitialized", true);
                bool physicalHit = false;
                Vector2 stopped = origin;
                for (int tick = 0; tick <= 106; tick++)
                {
                    Call(ball, "UpdatePlannedDestination");
                    bool tile = (bool)Call(ball, "TryHandleActiveFlightTileContact");
                    if (!tile) Call(ball, "TryHandleInnerNpcTouch");
                    if (tile || tick == 106 || (bool)typeof(WaterBall).GetProperty("IsExpiring", All).GetValue(ball))
                    {
                        stopped = ball.Projectile.Center;
                        break;
                    }
                    ball.Projectile.position += ball.Projectile.velocity;
                    physicalHit |= ball.Colliding(ball.Projectile.Hitbox, enemy.Hitbox) == true;
                    ball.Projectile.timeLeft--;
                }
                if (physicalHit) continue;
                mismatches++;
                if (mismatches <= 8)
                    Console.WriteLine($"Water tile-edge false direct: origin={origin}, target={enemy.Hitbox}, destination={destination}, predictedStop={Get<Vector2>(plan, "BurstCenter")}, actualStop={stopped}");
            }
            Console.WriteLine($"Water tile-edge scan (DEBUG {(debug ? "on" : "off")}): directPlans={directPlans}, falseDirectPlans={mismatches}");
            Check(directPlans > 0 && mismatches == 0,
                "every predicted frozen-enemy direct hit near a slope edge reaches the actual damage hitbox before tile expiration, DEBUG "
                    + (debug ? "on" : "off"));
        }
        finally
        {
            GameMain.dedServ = savedDedicated;
            ResetTiles(); ClearAimEnemies();
        }
    }
}
