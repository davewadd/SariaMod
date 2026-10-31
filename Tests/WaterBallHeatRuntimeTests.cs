using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private static Burning2 RegisterBurning()
    {
        var burning = new Burning2();
        typeof(ModBuff).GetProperty("Type", All).SetValue(burning, 307);
        Register(burning);
        return burning;
    }

    private static void CheckLiquidHeatProtection(WaterSummonField field, Player player)
    {
        Burning2 burning = RegisterBurning();
        const int burningType = 307;
        var hooks = new List<(FieldInfo Field, object Value)>();
        foreach (FieldInfo info in typeof(BuffLoader).GetFields(All))
            if (info.IsStatic && info.FieldType.IsArray && typeof(Delegate).IsAssignableFrom(info.FieldType.GetElementType()))
            {
                hooks.Add((info, info.GetValue(null)));
                info.SetValue(null, Array.CreateInstance(info.FieldType.GetElementType(), 0));
            }
        var system = new WaterBallLiquidSystem(); system.Load(); system.OnWorldLoad();
        Vector2 oldPosition = player.position;
        var fairy = player.GetModPlayer<FairyPlayer>();
        var npc = new NPC { active = true, width = 20, height = 42, whoAmI = 50 };
        bool oldHoney = Collision.honey;
        Tile tile = GameMain.tile[30, 30];
        try
        {
            player.Center = npc.Center = field.Projectile.Center;
            player.wet = npc.wet = false;
            for (int tick = 0; tick < 600; tick++)
            {
                // Environmental routines and attacks may explicitly clear immunity.
                player.buffImmune[burningType] = npc.buffImmune[burningType] = false;
                player.AddBuff(burningType, 2, quiet: false);
                npc.AddBuff(burningType, 300);
            }
            Check(!player.HasBuff(burningType) && !npc.HasBuff(burningType),
                "shared liquid protection blocks repeated Burning2 from heat and attacks despite immunity resets and stale wet flags");
            player.buffType[0] = burningType; player.buffTime[0] = 300;
            fairy.Burning2 = false;
            int index = 0; burning.Update(player, ref index);
            Check(!player.HasBuff(burningType) && !fairy.Burning2 && index == -1,
                "entering water removes existing Burning2 before it enables damage or fire visuals");
            npc.buffType[0] = burningType; npc.buffTime[0] = 300;
            index = 0; burning.Update(npc, ref index);
            Check(!npc.HasBuff(burningType) && index == -1, "existing NPC Burning2 is also extinguished by the shared liquid rule");

            player.AddBuff(BuffID.Poisoned, 120);
            Check(player.HasBuff(BuffID.Poisoned), "cooling water does not block unrelated debuffs");
            player.ClearBuff(BuffID.Poisoned);
            Vector2 center = field.Projectile.Center;
            float radius = field.Projectile.scale * 28f;
            player.position = new Vector2(center.X - player.width / 2, center.Y - radius - player.height + 1);
            player.AddBuff(burningType, 2);
            Check(player.HasBuff(burningType), "one pixel of body contact does not bypass the normal submersion threshold");
            player.ClearBuff(burningType);
            player.Center = center;
            field.Projectile.active = false;
            player.Center = center + new Vector2(radius / 2, 0);
            player.AddBuff(burningType, 2);
            Check(player.HasBuff(burningType), "heat can burn again as soon as the field is dismissed");
            player.ClearBuff(burningType); field.Projectile.active = true;

            player.position = npc.position = new Vector2(480, 480);
            player.width = npc.width = 10; player.height = npc.height = 10;
            foreach (int liquid in new[] { LiquidID.Water, LiquidID.Honey, LiquidID.Lava })
            {
                tile.ClearEverything(); tile.LiquidType = liquid; tile.LiquidAmount = 255;
                Collision.honey = true;
                player.AddBuff(burningType, 2); npc.AddBuff(burningType, 300);
                bool expected = liquid == LiquidID.Lava;
                Check(player.HasBuff(burningType) == expected && npc.HasBuff(burningType) == expected,
                    "ordinary tile liquid follows the same cooling rule, liquid=" + liquid);
                Check(Collision.honey, "heat queries preserve the caller's shared honey state");
                player.ClearBuff(burningType);
                int buff = npc.FindBuffIndex(burningType); if (buff >= 0) npc.DelBuff(buff);
            }
            tile.ClearEverything();
            player.AddBuff(burningType, 2);
            Check(player.HasBuff(burningType), "leaving ordinary liquid restores heat vulnerability without persistent immunity");
            Console.WriteLine("Heat protection diagnostic: 600 repeated player/NPC applications blocked; existing burns clear before effects; shallow contact, dismissal, dry air and lava preserve vulnerability.");
        }
        finally
        {
            player.ClearBuff(burningType); player.position = oldPosition; player.width = 20; player.height = 42;
            tile.ClearEverything(); field.Projectile.active = true; Collision.honey = oldHoney;
            system.Unload(); foreach (var hook in hooks) hook.Field.SetValue(null, hook.Value);
        }
    }
}
