using System;
using System.Collections.Generic;
using System.Linq;
using MonoMod.RuntimeDetour.HookGen;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static void CheckImpactDeathPaths(RovaBeam beam,
        List<(int type, int damage, float marker, Vector2 position, float kind)> spawned)
    {
        foreach (string reason in new[] { "external removal", "expiration", "beam ending", "missing beam", "water contact" })
        {
            var pulse = Pulse(beam);
            pulse.Projectile.Center = new Vector2(900, 800);
            int before = spawned.Count;
            switch (reason)
            {
                case "external removal": pulse.Projectile.Kill(); break;
                case "expiration": pulse.Projectile.timeLeft = 0; pulse.Projectile.Kill(); break;
                case "beam ending": Set(beam, "BeamEnding", true); pulse.AI(); Set(beam, "BeamEnding", false); break;
                case "missing beam":
                    beam.Projectile.active = false;
                    for (int i = 0; i < 16; i++) pulse.AI();
                    beam.Projectile.active = true;
                    break;
                case "water contact":
                    Set(beam, "SurfaceContactReached", true); Set(beam, "SurfaceContactIsLiquid", true);
                    Set(beam, "LiquidContactPosition", new Vector2(920, 800)); Set(beam, "SurfaceNormal", -Vector2.UnitX);
                    pulse.Projectile.ai[1] = 105f; pulse.AI();
                    Set(beam, "SurfaceContactReached", false); Set(beam, "SurfaceContactIsLiquid", false);
                    break;
            }
            pulse.Kill(0); pulse.Projectile.Kill();
            Console.WriteLine($"Impact death diagnostic: reason={reason}, active={pulse.Projectile.active}, newSpawns={spawned.Count - before}");
            Check(!pulse.Projectile.active && spawned.Count == before + 1 && spawned[before].type == 804,
                reason + " runs the death eruption exactly once, including repeated kill callbacks");
        }

        Set(beam, "BeamTravelLength", 600f);
        foreach (float angle in new[] { -0.7f, -0.001f, 0.001f, 0.7f })
        {
            for (int y = 40; y <= 60; y++) { var tile = GameMain.tile[56, y]; tile.HasTile = true; tile.TileType = TileID.Stone; }
            beam.Projectile.rotation = angle;
            var pulse = Pulse(beam); int before = spawned.Count;
            for (int tick = 0; tick < 20 && pulse.Projectile.active; tick++) pulse.AI();
            Check(!pulse.Projectile.active && spawned.Count == before + 1 && spawned[before].type == 804
                && Math.Abs(spawned[before].position.X - 896) < 0.1f,
                "an angled tile strike erupts once at its contact face (angle " + angle + ")");
            for (int y = 40; y <= 60; y++) { var tile = GameMain.tile[56, y]; tile.HasTile = false; }
        }
        beam.Projectile.rotation = 0;

        int observerBefore = spawned.Count;
        foreach (int mode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
        {
            GameMain.netMode = mode; GameMain.myPlayer = 1;
            var replica = Pulse(beam); replica.Kill(0); replica.Kill(0); replica.Projectile.active = false;
        }
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        Check(spawned.Count == observerBefore, "server and remote replicas never duplicate the owner's death explosion");

        for (int i = 10; i < 20; i++)
            GameMain.projectile[i] = new Projectile { active = true, owner = 0, whoAmI = i, type = 804, timeLeft = 50 + i };
        var foreign = new Projectile { active = true, owner = 1, whoAmI = 20, type = 804, timeLeft = 1 };
        GameMain.projectile[20] = foreign;
        // These fixtures use synthetic type registrations. Retire a budget slot
        // without running unrelated vanilla death effects for that numeric ID.
        var kill = typeof(Projectile).GetMethod("Kill", All);
        Action<Action<Projectile>, Projectile> retireFixture = (original, projectile) =>
        {
            if (projectile.type == 804) projectile.active = false;
            else original(projectile);
        };
        HookEndpointManager.Add(kill, retireFixture);
        try
        {
            var pulse = Pulse(beam); int before = spawned.Count; pulse.Projectile.Kill();
            Check(spawned.Count == before + 1 && spawned[before].type == 804
                && !GameMain.projectile[10].active && GameMain.projectile.Skip(11).Take(9).All(p => p.active) && foreign.active,
                "a full eruption budget replaces only the owner's oldest Explosion3 and still erupts on impact death");
        }
        finally
        {
            HookEndpointManager.Remove(kill, retireFixture);
            for (int i = 10; i <= 20; i++) GameMain.projectile[i].active = false;
        }
    }
}
