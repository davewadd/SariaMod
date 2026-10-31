using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private static void CheckNativeWater(WaterSummonField field, Player player)
    {
        var system = new WaterBallLiquidSystem();
        system.Load();
        system.OnWorldLoad();
        try
        {
            Vector2 center = field.Projectile.Center;
            float radius = field.Projectile.scale * 28f;
            player.Center = center;
            Check(Collision.WetCollision(player.position, player.width, player.height), "native wet query detects the field");
            Check(!Collision.honey && !Collision.LavaCollision(player.position, player.width, player.height), "field is ordinary water, not honey or lava");
            Check(!Collision.WetCollision(center + new Vector2(radius + 20, 0), 10, 10), "native wet query ends at the circular field");
            Check(!Collision.WetCollision(center + new Vector2(radius * .8f), 10, 10), "native wet query excludes bounding-box corners");
            player.gravDir = 1;
            player.breath = 100; player.breathCD = 0;
            player.CheckDrowning();
            Check(player.breath == 100 && player.breathCD == 1, "native CheckDrowning consumes breath inside projectile water");
            for (int i = 0; i < player.breathCDMax - 1; i++) player.CheckDrowning();
            Check(player.breath == 99 && player.breathCD == 0, "native breathing cooldown controls breath loss exactly once");
            player.gills = true; player.CheckDrowning();
            Check(player.breath == 102 && player.breathCD == 0, "native gills prevent drowning and restore breath");
            player.gills = false; player.accMerman = true; player.merman = false;
            player.CheckDrowning();
            Check(player.merman && player.breath == 105, "native Neptune accessory transforms the player in field water");
            player.accMerman = player.merman = false;
            player.inventory[player.selectedItem].type = ItemID.BreathingReed;
            player.breathCD = 0;
            player.CheckDrowning();
            Console.WriteLine($"Reed diagnostic: cooldown={player.breathCD}, breath={player.breath}, gills={player.gills}, merman={player.merman}, item={player.inventory[player.selectedItem].type}, animation={player.itemAnimation}, head={Collision.DrownCollision(player.position, player.width, player.height, player.gravDir)}.");
            Check(player.breathCD == 1, "breathing reed cannot draw air through a tip submerged in the field");
            player.position = center + new Vector2(-10, -radius + 20);
            player.CheckDrowning();
            Check(player.breathCD == 0, "breathing reed can draw air when its tip clears the field");
            player.inventory[player.selectedItem].type = 0;
            player.position = center + new Vector2(-10, -radius - 14);
            Check(Collision.WetCollision(player.position, 20, 42)
                && !Collision.DrownCollision(player.position, 20, 42, 1), "feet can be submerged while the head still breathes");
            Check(Collision.DrownCollision(player.position, 20, 42, -1), "inverted gravity uses Terraria's head collision position");
            player.Center = center;

            Vector2 above = center + new Vector2(-10, -radius - 42 - 2);
            Vector2 walk = Collision.WaterCollision(above, new Vector2(0, 6), 20, 42);
            Check(Math.Abs(walk.Y - 2f) < .01f, "water walking lands on the actual curved surface");
            Check(Collision.WaterCollision(above, new Vector2(0, 6), 20, 42, true).Y == 6,
                "holding down passes through the surface");
            Check(Collision.WaterCollision(center, new Vector2(0, -6), 20, 42).Y == -6,
                "submerged movement is not blocked by the water-walking surface");
            Check(Collision.GetWaterLineIterate(center.ToTileCoordinates(), out float surface)
                && Math.Abs(surface - (center.Y - radius)) < 1, "native surface lookup can find the top from inside the field");

            var npc = new NPC { active = true, type = NPCID.BlueSlime, width = 20, height = 20,
                position = center, wetCount = 10, onFire = true };
            npc.buffType[0] = BuffID.OnFire; npc.buffTime[0] = 120;
            MethodInfo npcWater = typeof(NPC).GetMethod("Collision_WaterCollision", All);
            npcWater.Invoke(npc, new object[] { false });
            Check(npc.wet && !npc.HasBuff(BuffID.OnFire), "native NPC water update sets wet state and extinguishes fire");
            npc.position = center + new Vector2(radius + 40, 0);
            npcWater.Invoke(npc, new object[] { false });
            Check(!npc.wet, "native NPC water update clears wet state on exit");

            var item = new Item { active = true, type = ItemID.DirtBlock, stack = 1, width = 10, height = 10,
                position = center, velocity = new Vector2(4, 2), wetCount = 10 };
            object[] itemArgs = { .1f, 10f, Vector2.Zero };
            typeof(Item).GetMethod("MoveInWorld", All).Invoke(item, itemArgs);
            Check(item.wet && !item.honeyWet && !item.lavaWet, "native dropped-item movement recognizes the field");
            Check(((Vector2)itemArgs[2]).LengthSquared() < item.velocity.LengthSquared(), "native dropped-item water drag is applied");

            var shot = new Projectile { active = true, type = ProjectileID.FireArrow, aiStyle = -1,
                position = center, velocity = new Vector2(4, 0), width = 10, height = 10,
                owner = 0, whoAmI = 950, timeLeft = 100, penetrate = -1, wetCount = 10, tileCollide = false };
            GameMain.projectile[950] = shot;
            shot.Update(950);
            Check(shot.active && shot.wet, "real projectile update sees water without a global wet override");
            shot.Update(950);
            Console.WriteLine($"Arrow diagnostic: type={shot.type}, wet={shot.wet}, ignoreWater={shot.ignoreWater}, lava={shot.lavaWet}, active={shot.active}, updates={shot.numUpdates}, timeLeft={shot.timeLeft}, position={shot.position}.");
            Check(shot.type == ProjectileID.WoodenArrowFriendly, "native water extinguishes a flaming arrow");
            shot.wet = false; shot.ignoreWater = true; shot.Update(950);
            Check(!shot.wet, "native ignoreWater projectiles retain their exemption");
            shot.active = false;

            player.AdjTiles();
            Check(player.adjWater && !player.adjHoney && !player.adjLava, "native crafting adjacency exposes a water source");
            var bobber = new Projectile { width = 10, height = 10, position = center };
            float bobberSurface = (float)typeof(Projectile).GetMethod("AI_061_FishingBobber_GetWaterLine", All)
                .Invoke(bobber, new object[] { (int)center.X / 16, (int)center.Y / 16 });
            Check(Math.Abs(bobberSurface - (center.Y - radius)) < 1, "native fishing bobber rises to the field surface");
            object[] pond = { (int)center.X / 16, (int)center.Y / 16, false, false, 0, 0 };
            typeof(Projectile).GetMethod("GetFishingPondState", All).Invoke(null, pond);
            Check(!(bool)pond[2] && !(bool)pond[3] && (int)pond[4] > 300, "native fishing query counts the water volume");

            Tile tile = GameMain.tile[30, 30]; tile.LiquidAmount = 255; tile.LiquidType = 2;
            Check(Collision.WetCollision(new Vector2(480, 480), 10, 10) && Collision.honey,
                "real honey retains its native classification outside fields");
            tile.LiquidType = 1;
            Check(Collision.LavaCollision(new Vector2(480, 480), 10, 10), "real lava retains its native hazard");
            tile.LiquidAmount = 0;
            Check(GameMain.tile[(int)center.X / 16, (int)center.Y / 16].LiquidAmount == 0,
                "virtual water never writes liquid into world tiles");

            field.Projectile.active = false;
            player.Center = center + new Vector2(radius / 2, 0);
            Check(!Collision.WetCollision(player.position, 20, 42), "cached field stops supplying water immediately on removal");
            player.AdjTiles();
            Check(!player.adjWater, "water crafting source disappears with the field");
            field.Projectile.active = true;
            float oldScale = field.Projectile.scale;
            field.Projectile.scale = 0;
            Check(!Collision.WetCollision(player.position, 20, 42), "empty formation has no phantom water");
            field.Projectile.scale = oldScale;
            Projectile core = GameMain.projectile[7];
            core.active = false;
            Check(!Collision.WetCollision(player.position, 20, 42), "orphaned field stops supplying water even before its next AI tick");
            core.active = true;
            player.Center = center;
        }
        finally { system.Unload(); }
    }
}




