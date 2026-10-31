using System;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour;
using SariaMod;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaTargetingRuntimeTests
{
    private static void CheckCommittedCharge()
    {
        void Register<T>(T instance) => typeof(ModContent).Assembly
            .GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(typeof(T))
            .GetProperty("Instance", All).SetValue(null, instance);

        var player = GameMain.player[0];
        var fairy = new FairyPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(fairy, player);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { fairy });
        Register(fairy);
        var healBall = new HealBall();
        typeof(ModItem).GetProperty("Entity", All).SetValue(healBall, new Item { type = ItemID.Wood });
        Register(healBall);
        player.inventory[0].type = ItemID.DirtBlock;
        player.Center = new Vector2(100, 100);
        player.MinionAttackTargetNPC = -1;
        GameMain.mouseLeft = GameMain.mouseRight = false;

        int launches = 0;
        RovaBeam launchedBeam = null;
        // Exercise the real center AI and aim logic. Replace only native projectile
        // allocation and world heat submission, which require a loaded mod/world.
        using var launchFixture = new Hook(typeof(RovaCenter).GetMethod("FireBeam", All),
            (Func<RovaCenter, bool>)(center =>
            {
                launches++;
                launchedBeam = Attach<RovaBeam>(32, 0, 502);
                launchedBeam.Projectile.Center = center.Projectile.Center;
                launchedBeam.Projectile.rotation = Get<float>(center, "CurrentAngle");
                launchedBeam.Projectile.ai[0] = center.Projectile.whoAmI;
                launchedBeam.Projectile.ai[1] = Get<bool>(center, "NextBeamAutoRotates") ? 6.8067847f : 0f;
                return true;
            }));
        using var heatFixture = new Hook(typeof(TileHeatManager).GetMethod("ApplyHeatInRadius", All),
            (Action<Vector2, float, int, int, int>)((point, radius, duration, owner, damage) => { }));
        Console.WriteLine("Charge fixture: native allocation and terrain heat are isolated; center AI, targeting and beam sweep run normally.");

        RovaCenter NewCenter()
        {
            foreach (Projectile projectile in GameMain.projectile) projectile.active = false;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            GameMain.tile = (Tilemap)Activator.CreateInstance(typeof(Tilemap), All, null,
                new object[] { (ushort)256, (ushort)256 }, null);
            var saria = Attach<Saria>(29, 0, 504);
            var center = Attach<RovaCenter>(30, 0, 503);
            center.Projectile.ai[1] = saria.Projectile.whoAmI;
            center.Projectile.timeLeft = 6000;
            Set(center, "InitialAimSet", true);
            Set(center, "CurrentAngle", 0.37f);
            Set(center, "TargetAngle", 0.37f);
            launches = 0;
            launchedBeam = null;
            return center;
        }

        void TickCenter(RovaCenter center)
        {
            // Presentation is tested separately by the core visual harness.
            Set(center, "ChargeFire1PresentationStarted", true);
            Set(center, "ChargeFire2SoundPlayed", true);
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)(GameMain.GameUpdateCount + 1));
            center.AI();
        }

        foreach (string loss in new[] { "enemy dies", "enemy leaves range", "enemy becomes obstructed" })
        {
            var center = NewCenter();
            var target = new NPC { active = true, whoAmI = 0, type = NPCID.TargetDummy, width = 32, height = 48 };
            target.Center = center.Projectile.Center + new Vector2(500, 0);
            GameMain.npc[0] = target;
            Set(center, "BeamFired", true);
            Set(center, "BeamShotSequence", 1);
            Set(center, "BeamCooldownTimer", 371);
            TickCenter(center);
            Check(!Get<bool>(center, "BeamFired") && Get<int>(center, "StateTimer") == 0
                && Get<bool>(center, "NextBeamAutoRotates"), "an eligible enemy starts the next charge: " + loss);
            float committedAngle = Get<float>(center, "CurrentAngle");
            if (loss == "enemy dies") target.active = false;
            else if (loss == "enemy leaves range") target.Center += new Vector2(2200, 0);
            else
            {
                for (int y = 45; y <= 85; y++)
                {
                    var tile = GameMain.tile[75, y];
                    tile.HasTile = true;
                    tile.TileType = TileID.Stone;
                }
            }

            Set(center, "StateTimer", 160);
            TickCenter(center);
            Check(!Get<bool>(center, "ChargeFire2Started") && launches == 0,
                "losing a target does not fire early or skip the first charge: " + loss);
            TickCenter(center);
            Check(Get<bool>(center, "ChargeFire2Started") && launches == 0,
                "the second charge starts at its original time: " + loss);
            Set(center, "StateTimer", 227);
            TickCenter(center);
            Check(launches == 0, "the complete startup delay is preserved: " + loss);
            TickCenter(center);
            Check(launches == 1 && Get<bool>(center, "BeamFired") && Get<int>(center, "BeamShotSequence") == 2,
                "the committed charge fires on schedule after the " + loss);
            Check(Math.Abs(launchedBeam.Projectile.rotation - committedAngle) < 0.00001f
                && launchedBeam.Projectile.ai[1] > 0f,
                "target loss retains the last launch angle and normal sweep: " + loss);
            TickCenter(center);
            Check(launches == 1 && Get<int>(center, "BeamCooldownTimer") == 0,
                "an active committed shot is not duplicated and does not start cooldown: " + loss);

            bool completed = false;
            for (int tick = 0; tick < 600 && !completed; tick++)
            {
                Set(launchedBeam, "BeamActiveTimer", tick + 1);
                completed = (bool)Call(launchedBeam, "UpdateAim", player);
            }
            Check(completed && launchedBeam.Projectile.ai[1] == 0f,
                "the beam finishes its full sweep without needing a target: " + loss);
            launchedBeam.Projectile.active = false;
            target.active = false;
            Set(center, "BeamCooldownTimer", 371);
            TickCenter(center);
            Check(Get<bool>(center, "BeamFired") && launches == 1,
                "no new automatic charge begins without an eligible target: " + loss);
        }

        foreach (string mode in new[] { "released guide", "released red marker", "initial targetless charge", "previously stalled charge", "retained guide" })
        {
            var center = NewCenter();
            Projectile marker = null;
            if (mode.Contains("guide") || mode.Contains("marker"))
            {
                marker = mode.Contains("guide") ? Attach<ZtargetReal>(1, 0, 501).Projectile
                    : Attach<Ztarget4>(2, 0, 505).Projectile;
                marker.Center = center.Projectile.Center + new Vector2(-100, -300);
                Set(center, "StateTimer", 100);
                TickCenter(center);
                if (mode != "retained guide") marker.active = false;
            }
            float angle = Get<float>(center, "CurrentAngle");
            Set(center, "StateTimer", mode == "previously stalled charge" ? 600 : 228);
            TickCenter(center);
            Check(launches == 1 && Get<bool>(center, "BeamFired"), mode + " completes its shot");
            Check(Math.Abs(launchedBeam.Projectile.rotation - angle) < 0.00001f,
                mode + " retains its established launch direction");
            Check((launchedBeam.Projectile.ai[1] == 0f) == (mode == "retained guide"),
                mode + " uses manual guidance when present and the existing sweep fallback otherwise");
        }
    }
}
