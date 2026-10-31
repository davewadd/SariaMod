using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void EnvironmentBuff<T>(T buff, int id) where T : ModBuff
    {
        typeof(ModBuff).GetProperty("Type", All).SetValue(buff, id);
        Register(buff);
    }

    private static void CheckLinkCableEnvironmentBuffs()
    {
        EnvironmentBuff(new StatLower(), 301);
        EnvironmentBuff(new StatRaise(), 302);
        EnvironmentBuff(new Extinguished(), 303);
        EnvironmentBuff(new PassiveHealing(), 304);
        EnvironmentBuff(new Frostburn2(), 305);
        EnvironmentBuff(new Veil(), 306);
        EnvironmentBuff(new Burning2(), 307);
        int projectileType = 800;
        foreach (string name in new[] { "LightningCloud", "WaterBarrier3", "WaterBarrier" })
        {
            Type type = Array.Find(typeof(Saria).Assembly.GetTypes(), t => t.Name == name);
            var content = (ModProjectile)Activator.CreateInstance(type);
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(content, new Projectile { type = projectileType++ });
            typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1").MakeGenericType(type)
                .GetProperty("Instance", All).SetValue(null, content);
        }
        var owner = NewOwner();
        var saria = NewSaria();
        GameMain.projectile[0] = saria.Projectile;
        bool savedMenu = GameMain.gameMenu;
        GameMain.gameMenu = false;
        var buffHook = (On.Terraria.Player.hook_AddBuff)Delegate.CreateDelegate(
            typeof(On.Terraria.Player.hook_AddBuff), typeof(SariaPerceptionSystem).GetMethod("Hook_AddBuff", All));
        // Normal mod loading supplies an empty hook array when no GlobalBuffs
        // are installed. This fixture does not run the graphical mod loader.
        FieldInfo reapplyHooks = typeof(BuffLoader).GetField("HookReApplyPlayer", All);
        object savedReapplyHooks = reapplyHooks.GetValue(null);
        reapplyHooks.SetValue(null, Array.Empty<Func<int, Player, int, int, bool>>());
        On.Terraria.Player.AddBuff += buffHook;
        try
        {
            foreach (int type in new[] { 303, 304, 305, 307, BuffID.Gills, BuffID.Warmth, BuffID.Electrified, BuffID.Ironskin })
            {
                owner.Player.ClearBuff(type);
                owner.Player.AddBuff(type, 60);
                Console.WriteLine($"Environment buff with Saria camera: type={type}, applied={owner.Player.HasBuff(type)}");
                Check(owner.Player.HasBuff(type), "camera mode must allow a new form effect or ordinary buff without switching items");
                owner.Player.AddBuff(type, 120);
                Check(owner.Player.buffTime[owner.Player.FindBuffIndex(type)] == 120, "ordinary buff refresh remains native");
            }

            ResetTiles();
            for (int x = 23; x < 30; x++)
            for (int y = 23; y < 32; y++)
            {
                Terraria.Tile tile = GameMain.tile[x, y];
                tile.LiquidType = LiquidID.Water;
                tile.LiquidAmount = 255;
            }
            owner.Player.ClearBuff(303);
            SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 2);
            Check(owner.Player.HasBuff(303), "Ruby's existing water routine applies Extinguished while camera stays on Saria");
            owner.Player.ClearBuff(304);
            SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 1);
            Check(owner.Player.HasBuff(304), "Sapphire's existing water routine applies PassiveHealing while camera stays on Saria");

            CheckWaterSubmersionParity(owner.Player, saria);
            CheckSurfaceExtinguishGrace(owner.Player, saria);

            FieldInfo context = typeof(SariaPerceptionSystem).GetField("InSariaContextScan", All);
            context.SetValue(null, true);
            owner.Player.ClearBuff(BuffID.WaterCandle);
            owner.Player.AddBuff(BuffID.WaterCandle, 100);
            Check(!owner.Player.HasBuff(BuffID.WaterCandle), "borrowed tile scan cannot grant the player Saria's ambient buff");
            owner.Player.AddBuff(BuffID.Ironskin, 200);
            Check(owner.Player.buffTime[owner.Player.FindBuffIndex(BuffID.Ironskin)] == 120,
                "borrowed scans cannot refresh a real player buff either");
            context.SetValue(null, false);
            owner.Player.AddBuff(BuffID.WaterCandle, 100);
            Check(owner.Player.HasBuff(BuffID.WaterCandle), "buffs work immediately after the borrowed scan ends");

            CheckPerceptionContextRestore(owner.Player, saria.Projectile, context);
        }
        finally
        {
            On.Terraria.Player.AddBuff -= buffHook;
            reapplyHooks.SetValue(null, savedReapplyHooks);
            typeof(SariaPerceptionSystem).GetField("InSariaContextScan", All).SetValue(null, false);
            GameMain.gameMenu = savedMenu;
            GameMain.projectile[0] = new Projectile();
            ResetTiles();
        }
        Console.WriteLine("PASS: native AddBuff, Ruby/Sapphire water effects, buff refreshes and scoped perception isolation.");
    }

    private static void CheckPerceptionContextRestore(Player owner, Projectile saria, FieldInfo context)
    {
        CheckPlayerBiomeIsolation(owner, saria, context);
    }

    private static void CheckSurfaceExtinguishGrace(Player owner, Saria saria)
    {
        ResetTiles();
        for (int x = 23; x < 30; x++)
        for (int y = 27; y < 40; y++)
        {
            Tile tile = GameMain.tile[x, y];
            tile.LiquidType = LiquidID.Water;
            tile.LiquidAmount = 255;
        }
        Vector2 originalPosition = saria.Projectile.position;
        uint originalTick = GameMain.GameUpdateCount;
        saria.Projectile.position = new Vector2(400, 400.25f);
        Set(saria, "_linkCableManual", true);
        Set(saria, "_waterSurfaceHeld", true);
        Set(saria, "_waterSurfaceCatchTick", originalTick);
        bool oldRain = saria.SariaZoneRain;
        saria.SariaZoneRain = true;
        try
        {
            owner.ClearBuff(303);
            SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 2);
            Check(!owner.HasBuff(303), "surface settling prevents Extinguished during the temporary catch grace");
            Tick(originalTick + 90);
            SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 2);
            Check(owner.HasBuff(303), "normal Extinguished rules resume when the surface bob finishes");
            owner.ClearBuff(303);
            Tick(originalTick + 1);
            Set(saria, "_waterSurfaceHeld", false);
            saria.Projectile.position.Y += 40;
            SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 2);
            Check(owner.HasBuff(303), "diving immediately restores normal head-immersion Extinguished behavior");
        }
        finally
        {
            saria.SariaZoneRain = oldRain;
            saria.Projectile.position = originalPosition;
            Set(saria, "_waterSurfaceHeld", false);
            Set(saria, "_linkCableManual", false);
            Tick(originalTick);
            ResetTiles();
        }
    }

    private static (float speed, int ticks, float gravity, float fall) LocalJumpPhysics(Player owner, Rectangle body)
    {
        object[] args = { owner, body, 0f, 0, 0f, 0f };
        Motion.GetMethod("GetJumpPhysics", All).Invoke(null, args);
        return ((float)args[2], (int)args[3], (float)args[4], (float)args[5]);
    }

    private static void CheckLinkCableLocalPhysics()
    {
        ResetTiles();
        double savedSurface = GameMain.worldSurface;
        float savedSpeed = Player.jumpSpeed;
        int savedHeight = Player.jumpHeight;
        bool savedHoney = Collision.honey;
        GameMain.worldSurface = 0;
        var owner = NewOwner().Player;
        Rectangle body = new Rectangle(400, 400, 22, 40);
        try
        {
            foreach (bool wet in new[] { false, true })
            foreach (bool honey in new[] { false, true })
            foreach (float ownerGravity in new[] { 0f, 0.1f, 0.2f, 0.4f })
            {
                owner.wet = wet;
                owner.honeyWet = honey;
                owner.gravity = ownerGravity;
                owner.maxFallSpeed = honey ? 3f : 5f;
                owner.position = wet ? new Vector2(16f) : new Vector2(2000f);
                Player.jumpSpeed = 99f;
                Player.jumpHeight = 99;
                var physics = LocalJumpPhysics(owner, body);
                Near(physics.speed, 5.01f, "dry Saria jump ignores owner's water and global jump speed");
                Check(physics.ticks == 15, "dry Saria hold time ignores owner's water");
                Near(physics.gravity, 0.4f, "dry Saria gravity ignores owner's water and altitude");
                Near(physics.fall, 10.01f, "dry Saria fall cap ignores owner's water");
                Near(owner.gravity, ownerGravity, "sampling Saria does not mutate the owner");
                Near(Player.jumpSpeed, 99f, "sampling Saria does not mutate static player jump state");
            }
            foreach (int liquid in new[] { LiquidID.Water, LiquidID.Honey, LiquidID.Lava })
            {
                ResetTiles();
                for (int x = 24; x < 28; x++)
                for (int y = 24; y < 29; y++)
                {
                    Terraria.Tile tile = GameMain.tile[x, y];
                    tile.LiquidType = liquid;
                    tile.LiquidAmount = 255;
                }
                Collision.honey = !savedHoney;
                owner.wet = owner.honeyWet = false;
                var physics = LocalJumpPhysics(owner, body);
                Near(physics.gravity, liquid == LiquidID.Honey ? 0.1f : 0.2f, "liquid at Saria's body sets her gravity");
                Near(physics.fall, liquid == LiquidID.Honey ? 3.01f : 5.01f, "liquid at Saria's body sets her fall cap");
                Check(Collision.honey == !savedHoney, "wet query restores the engine's shared honey flag");
            }
            ResetTiles();
            GameMain.worldSurface = 100;
            Near(LocalJumpPhysics(owner, body).gravity, 0.1f, "Saria's own altitude gives space gravity");
            Near(LocalJumpPhysics(owner, new Rectangle(400, 2000, 22, 40)).gravity, 0.4f,
                "Saria below space keeps full gravity even if owner is high up");

            GameMain.worldSurface = 0;
            foreach (bool jumpBoost in new[] { false, true })
            foreach (bool wolf in new[] { false, true })
            foreach (bool moonLegs in new[] { false, true })
            {
                owner.jumpBoost = jumpBoost;
                owner.wereWolf = wolf;
                owner.moonLordLegs = moonLegs;
                owner.jumpSpeedBoost = 1.25f;
                Player.jumpSpeed = 5.01f;
                Player.jumpHeight = 15;
                owner.UpdateJumpHeight();
                var physics = LocalJumpPhysics(owner, body);
                Near(physics.speed, Player.jumpSpeed, "equipment jump bonus matches installed Player.UpdateJumpHeight");
                Check(physics.ticks == Player.jumpHeight, "equipment hold bonus matches installed Player.UpdateJumpHeight");
            }
        }
        finally
        {
            GameMain.worldSurface = savedSurface;
            Player.jumpSpeed = savedSpeed;
            Player.jumpHeight = savedHeight;
            Collision.honey = savedHoney;
            ResetTiles();
        }
        Console.WriteLine("PASS: Saria-local liquid/altitude physics, native equipment jump bonuses and unchanged player state.");
    }
}
