using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using GameMain = Terraria.Main;

internal static partial class RovaTargetingRuntimeTests
{
    private static void CheckAutomaticIntercept()
    {
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i].active = false;
        GameMain.player[0].MinionAttackTargetNPC = -1;
        foreach (float distance in new[] { 48f, 500f, 1200f, 1441f, 1800f, 1999f })
        foreach (Vector2 velocity in new[] { Vector2.Zero, new Vector2(-8f, 0f), new Vector2(0, 3f) })
        {
            Vector2 origin = new Vector2(1000);
            Vector2 target = origin + new Vector2(distance, 0);
            object[] arguments = { origin, target, velocity, 16f, Vector2.Zero, 0, 0f };
            typeof(RovaBeam).GetMethod("FindAutomaticIntercept", All).Invoke(null, arguments);
            Vector2 predicted = (Vector2)arguments[4]; int crossingTick = (int)arguments[5]; float lead = (float)arguments[6];
            var beam = Attach<RovaBeam>(0, 0, 502); beam.Projectile.Center = origin;
            beam.Projectile.rotation = (predicted - origin).ToRotation() - lead;
            beam.Projectile.ai[1] = 6.8067847f;
            float length = 0f;
            for (int tick = 0; tick < crossingTick; tick++)
            {
                Set(beam, "BeamActiveTimer", tick + 1);
                Call(beam, "UpdateAim", GameMain.player[0]);
                length = Math.Min(2000f, length + (float)typeof(RovaBeam).GetMethod("GetExtensionSpeed", All).Invoke(null, new object[] { tick }));
            }
            Vector2 actualTarget = target + velocity * crossingTick;
            float actualDistance = Vector2.Distance(origin, actualTarget);
            if (actualDistance <= 2000f)
            {
                Set(beam, "BeamTravelLength", length);
                var hitbox = new Rectangle((int)actualTarget.X - 16, (int)actualTarget.Y - 16, 32, 32);
                Console.WriteLine($"Intercept: distance={distance}, velocity={velocity}, tick={crossingTick}, reach={length}, targetDistance={actualDistance:F2}, lead={lead:F4}");
                Check(beam.Colliding(default, hitbox) == true,
                    "actual sweep reaches the predicted enemy at distance " + distance + " and velocity " + velocity);
                Check(length >= Math.Min(2000, actualDistance + 24) && lead > 0,
                    "automatic launch keeps a counterclockwise lead and reaches past the target before crossing");
            }
            else Check(predicted == target, "an enemy leaving beam range keeps a finite fallback instead of predicting an unreachable shot");
            beam.Projectile.active = false;
        }
    }
}
