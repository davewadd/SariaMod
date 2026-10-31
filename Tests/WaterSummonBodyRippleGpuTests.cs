using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Shaders;
using Terraria.ID;

internal static partial class WaterSummonFieldGpuTests
{
    private static void CheckBodyRippleGpu(GraphicsDevice device, ContentManager content, WaterShaderData water,
        Func<Color[]> step, Func<Texture2D, Asset<Texture2D>> asset)
    {
        Type type = typeof(WaterShaderData);
        void Set(string name, object value) => type.GetField(name, All).SetValue(water, value);
        long Energy(Color[] pixels)
        {
            Color neutral = pixels[0];
            return pixels.Sum(p => (long)Math.Abs(p.R - neutral.R) + Math.Abs(p.G - neutral.G) + Math.Abs(p.B - neutral.B));
        }
        var clock = typeof(Main).GetField("_gameUpdateCount", All);
        object oldClock = clock.GetValue(null);
        Color[] Tick() { clock.SetValue(null, (uint)(Main.GameUpdateCount + 1)); return step(); }
        Main.screenPosition = Vector2.Zero; Main.offScreenRange = 0;
        Main.screenWidth = 800; Main.screenHeight = 640;
        for (int i = 0; i < Main.projectile.Length; i++) Main.projectile[i] ??= new Projectile();
        foreach (Projectile p in Main.projectile) p.active = false;
        for (int i = 0; i < Main.player.Length; i++) Main.player[i] = new Player();
        for (int i = 0; i < Main.npc.Length; i++) Main.npc[i] = new NPC();
        Projectile core = Main.projectile[1], field = Main.projectile[2];
        using var pixel = new Texture2D(device, 1, 1); pixel.SetData(new[] { Color.White });
        var oldPixel = TextureAssets.MagicPixel; TextureAssets.MagicPixel = asset(pixel);
        bool oldCan = ProjectileID.Sets.CanDistortWater[1], oldNo = ProjectileID.Sets.NoLiquidDistortion[1];
        ProjectileID.Sets.CanDistortWater[1] = true; ProjectileID.Sets.NoLiquidDistortion[1] = false;
        var system = new WaterSummonBodyRipples();
        bool loaded = false;
        Terraria.Entity Spawn(string kind)
        {
            Terraria.Entity entity;
            if (kind == "player") entity = Main.player[0] = new Player { active = true, wet = true, width = 20, height = 42 };
            else if (kind == "npc") entity = Main.npc[0] = new NPC { active = true, wet = true, width = 30, height = 50 };
            else entity = Main.projectile[4] = new Projectile { active = true, type = 1, wet = true, width = 34, height = 62 };
            entity.Center = new Vector2(400, 310); entity.velocity = new Vector2(0, .15f);
            return entity;
        }
        void Deactivate(Terraria.Entity entity)
        {
            if (entity is Player p) p.active = false;
            else if (entity is NPC n) n.active = false;
            else ((Projectile)entity).active = false;
        }
        void Clear()
        {
            Set("_clearNextFrame", true); Set("_rippleQueueCount", 0); Set("_lastDistortionDrawOffset", Vector2.Zero);
        }
        try
        {
            Set("_usePlayerWaves", true); Set("_useProjectileWaves", true); Set("_useNPCWaves", true);
            Set("_useViscosityFilter", false); Set("_useCustomWaves", false); Set("_useRippleWaves", true);
            var native = new Color[3][];
            string[] kinds = { "player", "projectile", "npc" };
            for (int k = 0; k < kinds.Length; k++)
            {
                var entity = Spawn(kinds[k]); Clear();
                for (int tick = 0; tick < 120; tick++) native[k] = Tick();
                Check(Energy(native[k]) > 100, "native body stamping reproduces persistent idle distortion for " + kinds[k]);
                Deactivate(entity);
            }
            system.Load(); loaded = true;
            Check(true, "native body wave hook installs for player, NPC and projectile loops");
            for (int k = 0; k < kinds.Length; k++)
            {
                string kind = kinds[k];
                var entity = Spawn(kind); Clear(); Color[] last = null;
                for (int tick = 0; tick < 120; tick++) last = Tick();
                Check(last.SequenceEqual(native[k]), "native water outside the field remains pixel-identical for " + kind);
                core.active = field.active = true;
                Clear();
                for (int tick = 0; tick < 240; tick++) last = Tick();
                Check(Energy(last) == 0, "stationary body with nonzero velocity causes no fixed distortion in the field for " + kind);
                Check(entity.Center == new Vector2(400, 310) && entity.velocity == new Vector2(0, .15f)
                    && entity.wet && !entity.lavaWet && !entity.honeyWet, "body correction leaves gameplay movement and liquid flags untouched for " + kind);
                for (int tick = 0; tick < 120; tick++) { entity.position.Y += tick % 2 == 0 ? .2f : -.2f; last = Tick(); }
                Check(Energy(last) == 0, "small idle bob does not build a persistent pattern for " + kind);
                // Moving, bobbing and resting bodies cannot leave a stamped silhouette.
                for (int tick = 0; tick < 30; tick++) { entity.position.X += 2f; last = Tick(); }
                Check(Energy(last) == 0, "moving bodies do not add the rejected persistent silhouette for " + kind);
                for (int tick = 0; tick < 240; tick++) last = Tick();
                Check(Energy(last) == 0, "stopped bodies leave no residual body rings for " + kind);
                Console.WriteLine($"Body distortion GPU: kind={kind}, nativeIdle={Energy(native[k])}, fieldIdleAndStopped={Energy(last)}.");
                Clear(); entity.position += new Vector2(120, 0); last = Tick();
                entity.position -= new Vector2(120, 0); last = Tick();
                Check(Energy(last) == 0, "teleport does not create a body splash for " + kind);
                entity.Center = new Vector2(400, 310);
                // Existing splashes still enter the same native simulation with the entity present.
                Deactivate(entity); Clear();
                water.QueueRipple(entity.Center, .6f, new Vector2(40, 20), RippleShape.Circle);
                Color[] splash = Tick();
                entity.active = true; Clear();
                water.QueueRipple(entity.Center, .6f, new Vector2(40, 20), RippleShape.Circle);
                last = Tick();
                Check(Energy(last) > 0 && last.SequenceEqual(splash), "body correction preserves queued boundary splashes exactly for " + kind);
                field.active = false; core.active = true; Clear();
                for (int tick = 0; tick < 120; tick++) last = Tick();
                Check(last.SequenceEqual(native[k]), "field removal restores native body waves even with the center ball still active for " + kind);
                Deactivate(entity); core.active = field.active = false;
            }
            system.Unload(); loaded = false;
            var restored = Spawn("projectile"); Clear();
            core.active = field.active = true;
            Color[] unhooked = null;
            for (int tick = 0; tick < 120; tick++) unhooked = Tick();
            Check(unhooked.SequenceEqual(native[1]), "unload completely removes the native body wave hook");
            Deactivate(restored);
        }
        finally
        {
            if (loaded) system.Unload();
            core.active = field.active = false;
            clock.SetValue(null, oldClock);
            TextureAssets.MagicPixel = oldPixel;
            ProjectileID.Sets.CanDistortWater[1] = oldCan; ProjectileID.Sets.NoLiquidDistortion[1] = oldNo;
            Set("_usePlayerWaves", false); Set("_useProjectileWaves", false); Set("_useNPCWaves", false);
            Set("_useCustomWaves", true); Set("_clearNextFrame", true); Set("_rippleQueueCount", 0);
        }
    }
}
