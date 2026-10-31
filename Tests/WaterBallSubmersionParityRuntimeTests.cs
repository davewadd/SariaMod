using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckWaterSubmersionParity(Player owner, Saria saria)
    {
        ResetTiles();
        Vector2 savedPosition = saria.Projectile.position;
        var ball = new WaterBall();
        var volume = new Projectile { whoAmI = 90, active = false, owner = 0, type = 804,
            width = 56, height = 56, scale = 304f / 28f, Center = new Vector2(800, 624.0625f) };
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(ball, volume);
        typeof(Projectile).GetProperty("ModProjectile", All).SetValue(volume, ball);
        GameMain.projectile[90] = volume;
        Register(ball);
        var system = new WaterBallLiquidSystem(); system.Load(); system.OnWorldLoad();
        void NativeWater(byte amount)
        {
            for (int x = 44; x <= 56; x++)
            for (int y = 20; y <= 42; y++)
            {
                Terraria.Tile tile = GameMain.tile[x, y];
                tile.LiquidAmount = amount; tile.LiquidType = LiquidID.Water;
            }
        }
        try
        {
            const float surface = 320.0625f;
            var samples = new List<(Vector2 Position, int Width, int Height, bool Wet)>();
            NativeWater(255);
            foreach (int width in new[] { 2, 10, 20, 48, 88 })
            foreach (int height in new[] { 2, 16, 39, 42, 78 })
            for (int depth = -height - 2; depth <= 2; depth++)
            {
                Vector2 position = new Vector2(800 - width / 2, surface + depth);
                samples.Add((position, width, height, Collision.WetCollision(position, width, height)));
            }
            var effects = new List<(Vector2 Position, bool Fire, bool Healing)>();
            for (int depth = -saria.Projectile.height - 2; depth <= 2; depth++)
            {
                saria.Projectile.position = new Vector2(800 - saria.Projectile.width / 4, surface + depth);
                owner.ClearBuff(303); owner.ClearBuff(304);
                SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 2);
                SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 1);
                effects.Add((saria.Projectile.position, owner.HasBuff(303), owner.HasBuff(304)));
            }
            NativeWater(0); volume.active = true; system.OnWorldLoad();
            foreach (var sample in samples)
                Check(Collision.WetCollision(sample.Position, sample.Width, sample.Height) == sample.Wet,
                    $"shared wet probe matches native surface depth: size={sample.Width}x{sample.Height}, y={sample.Position.Y}");
            Console.WriteLine($"Native submersion parity: {samples.Count} probes at 25 entity sizes match the real water line.");
            foreach (var sample in effects)
            {
                saria.Projectile.position = sample.Position;
                owner.ClearBuff(303); owner.ClearBuff(304);
                SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 2);
                SariaCombatExtensions.SariaBiomeEffectivness(saria.Projectile, 0, 1);
                bool fire = owner.HasBuff(303), healing = owner.HasBuff(304);
                if (fire != sample.Fire || healing != sample.Healing)
                    Console.WriteLine($"Liquid consumer depth mismatch: y={sample.Position.Y}, nativeFire={sample.Fire}, fieldFire={fire}, nativeHealing={sample.Healing}, fieldHealing={healing}, wet={Collision.WetCollision(sample.Position, saria.Projectile.width / 2, saria.Projectile.height / 2)}.");
                Check(fire == sample.Fire && healing == sample.Healing,
                    "existing form effects use identical submersion depth for ordinary water and the field");
            }
            Console.WriteLine($"Native effect parity: {effects.Count} surface depths match for fire extinguishing and passive healing.");
        }
        finally
        {
            volume.active = false; system.Unload(); ResetTiles();
            saria.Projectile.position = savedPosition;
            owner.ClearBuff(303); owner.ClearBuff(304);
        }
    }
}
