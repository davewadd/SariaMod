using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckUnderwaterSleep()
    {
        bool oldDay = GameMain.dayTime;
        foreach (Projectile projectile in GameMain.projectile) projectile.active = false;
        NewOwner();
        try
        {
            foreach (int form in new[] { 0, 1, 2, 3, 4, 5, 6 })
            foreach (int liquid in new[] { -1, LiquidID.Water, LiquidID.Honey, LiquidID.Lava })
            foreach (int climate in new[] { 0, 1, 2, 3, 4 })
            foreach (bool holding in new[] { false, true })
            foreach (bool bed in new[] { false, true })
            {
                ResetTiles();
                Saria saria = NewSaria();
                saria.Transform = form;
                saria.SariaZoneSnow = climate == 1;
                saria.SariaZoneSpace = climate == 2;
                saria.SariaZoneDesert = climate >= 3;
                GameMain.dayTime = climate != 3;
                // Owner climate deliberately disagrees with Saria's local climate.
                GameMain.player[0].ZoneSnow = climate == 0;
                GameMain.player[0].sleeping.isSleeping = bed;
                Vector2 head = new Vector2(saria.Projectile.Center.X, saria.Projectile.position.Y + 6f);
                if (liquid >= 0)
                {
                    Tile tile = GameMain.tile[(int)head.X / 16, (int)head.Y / 16];
                    tile.LiquidAmount = 255;
                    tile.LiquidType = liquid;
                }
                bool allowed = liquid < 0 || (form == 1 && liquid != LiquidID.Lava
                    && (climate == 0 || climate == 4));
                Check((bool)Call(saria, "CanFallAsleepInCurrentLiquid") == allowed,
                    $"sleep environment: form={form}, liquid={liquid}, climate={climate}");
                Set(saria, "MoveTimer", 4999);
                Set(saria, "IsPlayerAsleep", bed);
                saria.Projectile.frame = 19;
                saria.Projectile.frameCounter = 13;
                for (int i = 0; i < 12; i++) AdvanceUnderwaterSleepFixture(saria, holding);
                Check(saria.Sleep == allowed, "safe conditions retain sleep; unsafe conditions never reach sleep");
                if (!allowed)
                {
                    Check(saria.MoveTimerValue == 4999 && !Get<bool>(saria, "IsPlayerAsleep"),
                        "unsafe submerged head caps timer and cancels the bed shortcut");
                    Set(saria, "MoveTimer", 6000);
                    AdvanceUnderwaterSleepFixture(saria, holding);
                    Check(!saria.Sleep && saria.MoveTimerValue == 4999,
                        "entering unsafe liquid with a charged timer cannot start sleep");
                    AdvanceUnderwaterSleepFixture(saria, holding, talking: true);
                    Check(saria.MoveTimerValue == 276, "dialogue retains its existing timer cap");
                    saria.Projectile.velocity = new Vector2(1, 0);
                    AdvanceUnderwaterSleepFixture(saria, holding);
                    Check(saria.MoveTimerValue == 0, "movement retains its existing timer reset");
                    saria.Projectile.velocity = Vector2.Zero;
                    ResetTiles();
                    Set(saria, "MoveTimer", 4999);
                    GameMain.player[0].sleeping.isSleeping = false;
                    AdvanceUnderwaterSleepFixture(saria, holding);
                    Check(saria.Sleep, "head leaving liquid restores sleep without an extra cooldown");
                }
                Check(saria.Projectile.frame == 19 && saria.Projectile.frameCounter == 13,
                    "new restriction does not force animation frames or clock changes");
            }
            ResetTiles();
            Saria boundary = NewSaria();
            Tile partial = GameMain.tile[26, 25];
            partial.LiquidType = LiquidID.Water;
            partial.LiquidAmount = 127; // Surface below the head, body submerged.
            Check((bool)Call(boundary, "CanFallAsleepInCurrentLiquid"), "body-only liquid does not block sleep");
            partial.LiquidAmount = 191; // Surface above the head.
            Check(!(bool)Call(boundary, "CanFallAsleepInCurrentLiquid"), "actual liquid surface crossing blocks sleep");
            Console.WriteLine("PASS: underwater sleep, seven forms, water/honey/lava, five climates, both timer speeds, bed shortcut, dialogue, movement and liquid surface.");
        }
        finally
        {
            ResetTiles();
            GameMain.dayTime = oldDay;
            GameMain.player[0].sleeping.isSleeping = false;
        }
    }
}
