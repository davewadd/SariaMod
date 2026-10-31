using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void RelaxedTick(Saria saria, FairyPlayer owner, Vector2 idle, uint tick)
    {
        Tick(tick);
        Call(saria, "UpdateFollowTrail", owner.Player.Center);
        Vector2 direction = Get<List<Vector2>>(saria, "_followPath").Count > 0
            ? (Vector2)Call(saria, "GetFollowPathDirection") : idle - saria.Projectile.Center;
        saria.Projectile.velocity = (saria.Projectile.velocity * 11f + direction) / 20f;
        saria.Projectile.velocity.X = Math.Clamp(saria.Projectile.velocity.X, -2.5f, 2.5f);
        saria.Projectile.velocity.Y = Math.Clamp(saria.Projectile.velocity.Y, -4.5f, 4.5f);
        Call(saria, "ApplyOrdinaryFollowWaterTravel", true);
        if (saria.ShouldUpdatePosition()) saria.Projectile.position += saria.Projectile.velocity;
    }

    private static void CheckRelaxedFollow()
    {
        ResetTiles();
        var owner = NewOwner(); owner.LinkCable = false;
        var relaxed = NewSaria();
        Set(relaxed, "MoveTimer", 1200);
        Call(relaxed, "ToggleRelaxedFollow");
        Check(relaxed.RelaxedFollowEnabled && relaxed.Follow && Get<int>(relaxed, "MoveTimer") == 1200,
            "Relaxed activates existing Follow without replacing its movement or rest timer");
        Check((bool)typeof(Saria).GetMethod("IsIndependentWorldAnchor", All).Invoke(null, new object[] { relaxed.Projectile, owner.Player }),
            "Relaxed uses the shared enemy targeting and spawn anchor eligibility");
        Check(relaxed.ShouldUpdatePosition(), "Relaxed uses normal Follow position integration rather than manual physics");
        Set(relaxed, "_linkCableManual", true);
        Check(!(bool)typeof(Saria).GetProperty("RelaxedFollowing", All).GetValue(relaxed), "manual Link Cable takes precedence over Relaxed");
        Set(relaxed, "_linkCableManual", false);
        var normal = NewSaria(); normal.Follow = true;
        Vector2[] goals = { new(490, 460), new(900, 460), new(2500, 460), new(3900, 460) };
        foreach (Vector2 goal in goals)
        {
            Call(normal, "UpdateFollowTrail", goal);
            Call(relaxed, "UpdateFollowTrail", goal);
            Check(Get<Vector2>(normal, "_followMarkedPosition") == Get<Vector2>(relaxed, "_followMarkedPosition")
                && Get<int>(normal, "_followMarkedNumber") == Get<int>(relaxed, "_followMarkedNumber")
                && Get<List<Vector2>>(normal, "_followPath").SequenceEqual(Get<List<Vector2>>(relaxed, "_followPath")),
                "Relaxed and established Follow select identical dots and routes as the target moves out of sight");
        }
        Vector2 selected = Get<Vector2>(relaxed, "_followMarkedPosition");
        int timer = Get<int>(relaxed, "_followPathTimer");
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 120; i++) Call(relaxed, "UpdateFollowTrail", new Vector2(3900, 460 + i * 0.01f));
        watch.Stop();
        Check(Get<Vector2>(relaxed, "_followMarkedPosition") == selected,
            "distant player motion does not replace the selected trail dot with a moving direct goal");
        Console.WriteLine($"Follow distant-target fixture: 120 updates in {watch.Elapsed.TotalMilliseconds:F2}ms; "
            + Call(relaxed, "DescribeRelaxedFollow", 120));
        Call(relaxed, "ToggleRelaxedFollow");
        Check(!relaxed.RelaxedFollowEnabled && !relaxed.Follow && Get<int>(relaxed, "MoveTimer") == 1200,
            "second toggle releases Relaxed and preserves the existing rest timer");
        Check(typeof(Saria).GetMethod("ApplyRelaxedFollowMovement", All) == null
            && typeof(Saria).GetMethod("UpdateRelaxedFollowDestination", All) == null,
            "separate Relaxed steering and long direct-goal planner are removed");
        ResetTiles();
    }


}
