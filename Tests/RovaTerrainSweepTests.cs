using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class RovaTargetingRuntimeTests
{
    private static void CheckTerrainSweep()
    {
        float Speed(int tick) => (float)typeof(RovaBeam).GetMethod("GetExtensionSpeed", All).Invoke(null, new object[] { tick });
        float Turn(int tick) => (float)typeof(RovaBeam).GetMethod("GetAutoTurnSpeedForTick", All).Invoke(null, new object[] { tick });
        bool CanSweep(Vector2 point, NPC npc) => (bool)typeof(RovaBeam).GetMethod("CanAutomaticallySweepTarget", All)
            .Invoke(null, new object[] { point, npc });
        float last = Speed(0); bool smooth = true;
        for (int tick = 1; tick < 240; tick++)
        {
            float current = Speed(tick); smooth &= current >= last && current - last <= 0.51f && current <= 32f; last = current;
        }
        Check(smooth && Speed(120) == 12f, "beam extension accelerates continuously without the old twelve-to-one-hundred-pixel jump");
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i].active = false;
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i].active = false;
        GameMain.player[0].MinionAttackTargetNPC = -1;
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        GameMain.tileSolid[TileID.Stone] = true;
        for (int x = 143; x <= 170; x++)
        {
            var tile = GameMain.tile[x, 76]; tile.HasTile = true; tile.TileType = TileID.Stone;
        }
        Vector2 origin = new Vector2(2800, 1000);
        int rejected = 0;
        foreach (Vector2 offset in new[] { new Vector2(-1300, 350), new Vector2(-1700, 150), new Vector2(-1200, 0) })
        {
            var target = new NPC { active = true, type = NPCID.TargetDummy, width = 32, height = 48, whoAmI = 0 };
            target.Center = origin + offset; GameMain.npc[0] = target;
            bool Run()
            {
                var center = Attach<RovaCenter>(30, 0, 503); center.Projectile.Center = origin;
                Set(center, "AutoTargetNpcIndex", 0);
                var beam = Attach<RovaBeam>(31, 0, 502); beam.Projectile.Center = origin; beam.Projectile.ai[0] = 30;
                object[] arguments = { origin, target.Center, Vector2.Zero, 24f, Vector2.Zero, 0, 0f };
                typeof(RovaBeam).GetMethod("FindAutomaticIntercept", All).Invoke(null, arguments);
                beam.Projectile.rotation = offset.ToRotation() - (float)arguments[6]; beam.Projectile.ai[1] = 6.8067847f;
                float length = 0f; int terrainTicks = 0; bool hit = false, followsSchedule = true;
                for (int tick = 0; tick < 180; tick++)
                {
                    float oldAngle = beam.Projectile.rotation;
                    Set(beam, "BeamActiveTimer", tick + 1); Call(beam, "UpdateAim", GameMain.player[0]);
                    followsSchedule &= Math.Abs(beam.Projectile.rotation - oldAngle - Turn(tick)) < 0.000001f;
                    var scan = LiquidScan(beam, origin, beam.Projectile.rotation.ToRotationVector2());
                    if (scan.Hit) terrainTicks++;
                    length = Math.Min(scan.Hit ? scan.Distance : 2000f, length + Speed(tick));
                    Set(beam, "BeamTravelLength", length);
                    hit |= beam.Colliding(default, target.Hitbox) == true;
                }
                beam.Projectile.active = center.Projectile.active = false;
                Check(terrainTicks > 0 && followsSchedule, "the sweep follows its exact smooth speed schedule while terrain shortens the beam at " + offset);
                return hit;
            }
            bool hit = Run();
            long start = Stopwatch.GetTimestamp();
            bool eligible = CanSweep(origin, target);
            Console.WriteLine($"Sweep eligibility: target={offset}, actualHit={hit}, eligible={eligible}, checkMs={(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency:F3}");
            Check(eligible == hit, "preflight eligibility agrees with the real uninterrupted sweep at " + offset);
            if (!hit)
            {
                rejected++;
                var center = Attach<RovaCenter>(30, 0, 503); center.Projectile.Center = origin;
                Set(center, "AutoTargetNpcIndex", 0);
                Check(!(bool)Call(center, "TryPrepareAutomaticShot") && Get<int>(center, "AutoTargetNpcIndex") == -1,
                    "a visible target requiring a straight shot cannot arm an automatic beam");
                center.Projectile.active = false;
            }
        }
        Check(rejected > 0, "the regression includes an enemy the old reach correction would have slowed down for");
        var selection = Attach<RovaCenter>(30, 0, 503); selection.Projectile.Center = origin;
        GameMain.npc[0].Center = origin + new Vector2(-1300, 350);
        Set(selection, "AutoTargetNpcIndex", 0);
        var nearby = new NPC { active = true, type = NPCID.TargetDummy, width = 32, height = 48, whoAmI = 1 };
        nearby.Center = origin + new Vector2(1000, 1200); GameMain.npc[1] = nearby;
        Check((bool)Call(selection, "TryPrepareAutomaticShot") && Get<int>(selection, "AutoTargetNpcIndex") == 1,
            "automatic fire skips the nearer unsuitable target and chooses a farther reachable enemy");
        nearby.active = false;
        for (int x = 143; x <= 170; x++) { var tile = GameMain.tile[x, 76]; tile.HasTile = false; }
        Check((bool)Call(selection, "TryPrepareAutomaticShot"), "a previously rejected enemy becomes eligible when the obstruction is removed");
        var liquidTarget = GameMain.npc[0]; liquidTarget.Center = origin + new Vector2(500, 0);
        for (int y = 35; y < 100; y++)
        {
            var tile = GameMain.tile[190, y]; tile.LiquidAmount = 255; tile.LiquidType = LiquidID.Water;
        }
        Check(!CanSweep(origin, liquidTarget), "the preflight also rejects a target behind extinguishing liquid");
        for (int y = 35; y < 100; y++) { var tile = GameMain.tile[190, y]; tile.LiquidAmount = 0; }
        int reachable = 0;
        foreach (float distance in new[] { 48f, 500f, 1200f, 1800f, 1999f })
        foreach (Vector2 velocity in new[] { Vector2.Zero, new Vector2(-8, 0), new Vector2(0, 3) })
        {
            liquidTarget.Center = new Vector2(1000) + new Vector2(distance, 0); liquidTarget.velocity = velocity;
            if (CanSweep(new Vector2(1000), liquidTarget)) reachable++;
        }
        Check(reachable >= 14, "open-air near, distant and moving targets retain automatic sweep eligibility");
        selection.Projectile.active = false;
        GameMain.npc[0].active = false;
    }
}
