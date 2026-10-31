using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class RovaTargetingRuntimeTests
{
    private static (bool Hit, float Distance, Vector2 Point, Vector2 Normal, int X, int Y) LiquidScan(
        RovaBeam beam, Vector2 origin, Vector2 direction)
    {
        beam.Projectile.rotation = direction.ToRotation();
        object[] args = { origin, direction, 2000f, 0f, Vector2.Zero, Vector2.Zero, 0, 0 };
        bool hit = (bool)Call(beam, "TryScanForSurfaceContact", args);
        return (hit, (float)args[3], (Vector2)args[4], (Vector2)args[5], (int)args[6], (int)args[7]);
    }

    private static void CheckLiquidBlocking()
    {
        GameMain.maxTilesX = GameMain.maxTilesY = 256;
        GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
            new object[] { (ushort)256, (ushort)256 }, null);
        var liquidSystem = new WaterBallLiquidSystem();
        liquidSystem.OnWorldLoad();
        var beam = Attach<RovaBeam>(20, 0, 502);
        Vector2 origin = new Vector2(1000, 1000);
        beam.Projectile.Center = origin;
        Tile liquid = GameMain.tile[70, 62];
        liquid.LiquidAmount = 255;
        foreach (int type in new[] { LiquidID.Water, LiquidID.Honey })
        {
            liquid.LiquidType = type;
            var hit = LiquidScan(beam, origin, Vector2.UnitX);
            Check(hit.Hit && Math.Abs(hit.Distance - 120) < .01f && Get<bool>(beam, "SurfaceContactIsLiquid"),
                "beam's flat hitbox end reaches the exact edge of extinguishing liquid type " + type);
            Check(hit.Normal == -Vector2.UnitX && hit.X == -1 && hit.Y == -1,
                "liquid contact has an outward normal and cannot become a heated tile");
            Check(Get<Vector2>(beam, "LiquidContactPosition") == new Vector2(1120, 1000),
                "red glow attaches to the actual water boundary");
            Set(beam, "BeamTravelLength", hit.Distance - 1);
            Call(beam, "UpdateSurfaceContactState", true, hit.Distance, hit.Point, hit.Normal, hit.X, hit.Y, Vector2.UnitX);
            Check(!(bool)typeof(RovaBeam).GetProperty("HasLiquidContact", All).GetValue(beam),
                "distant water does not sizzle before the beam reaches it");
            Set(beam, "BeamTravelLength", hit.Distance);
            Call(beam, "UpdateSurfaceContactState", true, hit.Distance, hit.Point, hit.Normal, hit.X, hit.Y, Vector2.UnitX);
            Check((bool)typeof(RovaBeam).GetProperty("HasLiquidContact", All).GetValue(beam)
                && !(bool)Call(beam, "HasSurfaceContact") && (bool)Call(beam, "HasVisualSurfaceContact"),
                "liquid contact enables the shared impact visuals without becoming solid terrain contact");
            Vector2 visualEnd = (Vector2)Call(beam, "GetBeamEndpointPosition");
            Check(visualEnd == new Vector2(1128, 1000) && hit.Point == new Vector2(1120, 1000),
                "the molten impact is eight pixels inside liquid while the damage endpoint stays at its edge");
            Check(beam.Colliding(default, new Rectangle(1050, 995, 10, 10)) == true
                && beam.Colliding(default, new Rectangle(1118, 997, 1, 6)) == true
                && beam.Colliding(default, new Rectangle(1120, 995, 20, 20)) == false
                && beam.Colliding(default, new Rectangle(1300, 995, 20, 20)) == false,
                "beam damages along its dry segment but cannot hit in or beyond the water");
        }
        liquid.LiquidType = LiquidID.Lava;
        Check(!LiquidScan(beam, origin, Vector2.UnitX).Hit, "lava does not extinguish or block RovaBeam");
        liquid.LiquidType = LiquidID.Water;
        liquid.LiquidAmount = 128;
        var partial = LiquidScan(beam, new Vector2(1128, 900), Vector2.UnitY);
        Check(partial.Hit && Math.Abs(partial.Distance - 100) < .01f
            && Get<Vector2>(beam, "LiquidContactPosition").Y == 1000,
            "partial liquid uses its actual fill height from above");
        var below = LiquidScan(beam, new Vector2(1128, 1100), -Vector2.UnitY);
        Check(below.Hit && below.Normal == Vector2.UnitY && Math.Abs(below.Distance - 92) < .01f,
            "upward beams stop at the underside of suspended liquid");
        liquid.LiquidAmount = 1;
        Check(LiquidScan(beam, new Vector2(1128, 900), Vector2.UnitY).Hit,
            "ray traversal cannot skip even the thinnest liquid fill");
        liquid.LiquidAmount = 255;
        Check(LiquidScan(beam, new Vector2(1124, 1000), Vector2.UnitX).Distance == 0,
            "a beam source inside water has no outgoing segment");
        Set(beam, "BeamTravelLength", 0f);
        Check(beam.Colliding(default, new Rectangle(990, 990, 30, 30)) == false,
            "a submerged beam source does not damage with a zero-length line");
        Check(LiquidScan(beam, new Vector2(1000, 990), Vector2.UnitX).Hit,
            "the beam's width cannot graze through water above a tile");
        Check(!LiquidScan(beam, new Vector2(1000, 970), Vector2.UnitX).Hit,
            "nearby liquid does not block a beam that clears it");

        Tile wall = GameMain.tile[66, 62]; wall.HasTile = true; wall.TileType = TileID.Stone;
        GameMain.tileSolid[TileID.Stone] = true;
        var stone = LiquidScan(beam, origin, Vector2.UnitX);
        Check(stone.Hit && stone.Distance == 56 && !Get<bool>(beam, "SurfaceContactIsLiquid"),
            "a nearer solid wall retains the original molten impact");
        wall.HasTile = false;
        liquid.LiquidAmount = 0;

        var ball = Attach<WaterBall>(21, 0, 503);
        ball.Projectile.Center = new Vector2(1400, 1000); ball.Projectile.scale = 5;
        liquidSystem.OnWorldLoad();
        foreach (Vector2 direction in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY,
            Vector2.Normalize(Vector2.One), Vector2.Normalize(new Vector2(-2, 1)) })
        {
            Vector2 from = ball.Projectile.Center - direction * 400;
            var hit = LiquidScan(beam, from, direction);
            Check(hit.Hit && Math.Abs(hit.Distance - 260) < .01f,
                "circular projectile water blocks from direction " + direction);
            Vector2 contact = Get<Vector2>(beam, "LiquidContactPosition");
            Check(Math.Abs(Vector2.Distance(contact, ball.Projectile.Center) - 140) < .01f
                && Vector2.Dot(hit.Normal, direction) < -.999f, "spherical clash follows the true water surface");
        }
        var grazing = LiquidScan(beam, new Vector2(1000, 1148), Vector2.UnitX);
        Check(grazing.Hit, "beam width catches the edge even when its center ray misses the sphere");
        var clear = LiquidScan(beam, new Vector2(1000, 1150), Vector2.UnitX);
        Console.WriteLine($"Beam width diagnostic: 8px beyond water={grazing.Hit}, 10px beyond water={clear.Hit}");
        Check(!clear.Hit, "water collision uses the same scaled seventeen-pixel width as the damaging beam");
        foreach (Vector2 sourceOffset in new[] { Vector2.Zero, new Vector2(55, -35) })
        foreach (Vector2 direction in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY,
            Vector2.Normalize(new Vector2(2, -1)) })
        {
            Vector2 submergedOrigin = ball.Projectile.Center + sourceOffset;
            beam.Projectile.Center = submergedOrigin;
            var hit = LiquidScan(beam, submergedOrigin, direction);
            Check(hit.Hit && hit.Distance == 0 && hit.Point == submergedOrigin
                && Get<Vector2>(beam, "LiquidContactPosition") == submergedOrigin
                && Vector2.Distance(hit.Normal, -direction) < .001f,
                "a submerged source keeps contact at its core while aiming " + direction);
            Set(beam, "BeamTravelLength", 0f);
            Call(beam, "UpdateSurfaceContactState", true, hit.Distance, hit.Point, hit.Normal, hit.X, hit.Y, direction);
            Check(Vector2.Distance((Vector2)Call(beam, "GetBeamEndpointPosition"), submergedOrigin + direction * 8) < .001f,
                "submerged impact stays eight pixels from the core instead of jumping to the water edge");
            Check(beam.Colliding(default, new Rectangle((int)submergedOrigin.X - 15, (int)submergedOrigin.Y - 15, 30, 30)) == false,
                "the submerged impact remains visual without an outgoing damage segment");
        }
        beam.Projectile.Center = origin;
        ball.Projectile.active = false;
        Check(!LiquidScan(beam, origin, Vector2.UnitX).Hit, "removed projectile water releases a previously blocked beam immediately");
        ball.Projectile.active = true;
        ball.Projectile.scale = 0;
        Check(!LiquidScan(beam, origin, Vector2.UnitX).Hit, "empty formation cannot block a beam");
        ball.Projectile.scale = 5;

        beam.Projectile.rotation = 0;
        Set(beam, "BeamTravelLength", 1900f);
        GameMain.netMode = NetmodeID.Server;
        Call(beam, "UpdateBeamFadeState");
        GameMain.netMode = NetmodeID.SinglePlayer;
        Check(Math.Abs(Get<float>(beam, "BeamTravelLength") - 260) < .01f,
            "the fading beam also rechecks and stops at newly encountered water");
        var observer = Attach<RovaBeam>(22, 0, 502);
        using (var stream = new MemoryStream())
        {
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            beam.SendExtraAI(writer);
            stream.Position = 0;
            observer.ReceiveExtraAI(new BinaryReader(stream));
            Check(stream.Position == stream.Length && Get<bool>(observer, "SurfaceContactIsLiquid")
                && Get<Vector2>(observer, "LiquidContactPosition") == Get<Vector2>(beam, "LiquidContactPosition")
                && Get<float>(observer, "BeamTravelLength") == Get<float>(beam, "BeamTravelLength"),
                "observer synchronization preserves liquid contact and the clipped beam length");
        }
        ball.Projectile.active = false;
        liquidSystem.OnWorldUnload();
        Console.WriteLine("Rova liquid coverage used real tilemap, circle queries, beam collision, taper update and serialization. Mod MVID=" + typeof(RovaBeam).Module.ModuleVersionId);
    }
}
