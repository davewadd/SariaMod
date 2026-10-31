using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{


    private static void CheckManualShoreGeometry()
    {
        foreach (int direction in new[] { -1, 1 })
        foreach (byte amount in new byte[] { 255, 192, 64, 16 })
        foreach (int shape in new[] { 0, 1, 2 })
        {
            ResetTiles();
            var owner = NewOwner();
            int boundary = 40;
            for (int x = 18; x < 65; x++)
            for (int y = 40; y < 80; y++)
            {
                bool land = direction > 0 ? x >= boundary : x < boundary;
                if (land)
                {
                    Tile(x, y);
                    if (y == 40)
                    {
                        Tile tile = GameMain.tile[x, y]; tile.IsHalfBlock = shape == 1;
                        if (shape == 2 && x == (direction > 0 ? boundary : boundary - 1))
                            tile.Slope = (SlopeType)(direction > 0 ? 2 : 1);
                    }
                }
                else { Tile tile = GameMain.tile[x, y]; tile.LiquidType = LiquidID.Water; tile.LiquidAmount = y == 40 ? amount : (byte)255; }
            }
            float surfaceY = 656f - amount * 16f / 255f;
            var saria = NewSaria(); Set(saria, "_linkCableManual", true);
            saria.Projectile.spriteDirection = direction;
            saria.Projectile.position = new Vector2(direction > 0 ? 584f : 646f, surfaceY + .25f - 32f);
            void Step(float input) => Call(saria, "ApplyControlledMovement", owner.Player, owner, true,
                new Vector2(input, 0), false, false, false, 0f);
            for (int i = 0; i < 90; i++) Step(direction);
            float waitingX = saria.Projectile.position.X;
            Step(0);
            for (int i = 0; i < 130; i++) Step(direction);
            Console.WriteLine($"Shore geometry dir={direction}, amount={amount}, shape={shape}, waitingX={waitingX}: "
                + $"position={saria.Projectile.position}, velocity={saria.Projectile.velocity}");
            Check((saria.Projectile.position.X - waitingX) * direction > 20
                && Math.Abs(saria.Projectile.position.Y - (shape == 1 ? 572f : 564f)) < .2f,
                "fresh shore press climbs full, half and sloped banks at actual partial water levels in both directions");
        }

        foreach (int direction in new[] { -1, 1 })
        foreach (byte amount in new byte[] { 255, 192, 64, 16 })
        {
            ResetTiles();
            for (int x = 18; x < 65; x++)
            for (int y = 40; y < 80; y++)
            {
                if (y >= 44) Tile(x, y);
                else if (direction > 0 ? x >= 40 : x < 40)
                {
                    Tile tile = GameMain.tile[x, y]; tile.LiquidType = LiquidID.Water;
                    tile.LiquidAmount = y == 40 ? amount : (byte)255;
                }
            }
            var owner = NewOwner(); var walker = NewSaria(); Set(walker, "_linkCableManual", true);
            walker.Projectile.spriteDirection = direction;
            walker.Projectile.position = new Vector2(direction > 0 ? 580 : 654, 628);
            bool caught = false;
            for (int i = 0; i < 120; i++)
            {
                Call(walker, "ApplyControlledMovement", owner.Player, owner, true, new Vector2(direction, 0), false, false, false, 0f);
                caught |= Get<bool>(walker, "_waterSurfaceHeld");
            }
            Console.WriteLine($"Walk into water dir={direction}, amount={amount}, caught={caught}: " + $"position={walker.Projectile.position}, velocity={walker.Projectile.velocity}");
            Check(caught && Get<bool>(walker, "_waterSurfaceHeld") && !Collision.WetCollision(walker.Projectile.position, walker.Projectile.width / 2, walker.Projectile.height / 2),
                "horizontal entry catches the actual surface before continuing onto the submerged floor");
        }

        ResetTiles();
        for (int x = 18; x < 65; x++)
        for (int y = 40; y < 80; y++)
        {
            Tile tile = GameMain.tile[x, y]; tile.LiquidType = LiquidID.Water;
            tile.LiquidAmount = y == 40 ? (byte)(x % 2 == 0 ? 32 : 240) : (byte)255;
        }
        var controls = NewOwner(); var swimmer = NewSaria(); Set(swimmer, "_linkCableManual", true);
        swimmer.Projectile.position = new Vector2(400, 656f - 32 * 16f / 255f + .25f - 32f);
        Set(swimmer, "_waterSurfaceHeld", true);
        int held = 0;
        for (int i = 0; i < 150; i++)
        {
            Call(swimmer, "ApplyControlledMovement", controls.Player, controls, true, Vector2.UnitX, false, false, false, 0f);
            if (Get<bool>(swimmer, "_waterSurfaceHeld")) held++;
        }
        Console.WriteLine($"Varying water heights: held={held}: " + $"position={swimmer.Projectile.position}, velocity={swimmer.Projectile.velocity}");
        Check(held > 140, "surface swimming follows varying neighboring liquid amounts without falling through the catch");
        ResetTiles();
    }
}
