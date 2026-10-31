using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Bands;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

internal static class HookshotGrabRadiusRuntimeTests
{
    public static void Run()
    {
        const BindingFlags all = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var savedItems = Main.item; int savedRole = Main.netMode, savedPlayer = Main.myPlayer;
        int checks = 0;
        try
        {
            Main.netMode = NetmodeID.SinglePlayer; Main.myPlayer = 0;
            foreach (BaseHookshotProjectile hook in new BaseHookshotProjectile[]
                { new HookshotProjectile(), new LongshotProjectile(), new MaxShotProjectile() })
            {
                Main.item = new Item[Main.maxItems + 1];
                for (int i = 0; i < Main.item.Length; i++) Main.item[i] = new Item();
                var projectile = new Projectile { owner = 1, width = 16, height = 16 };
                projectile.Center = new Vector2(1000f);
                typeof(ModProjectile).GetProperty("Entity", all).SetValue(hook, projectile);
                foreach ((int index, float distance) in new[] { (0, 27f), (1, 29f) })
                {
                    Item item = Main.item[index]; item.active = true; item.stack = 1; item.width = item.height = 16;
                    item.Center = projectile.Center + new Vector2(distance, 0f); item.velocity = Vector2.One;
                }
                Vector2 outside = Main.item[1].Center;
                typeof(BaseHookshotProjectile).GetMethod("UpdateCombatItemPickup", all).Invoke(hook, null);
                if (Main.item[0].Center != projectile.Center || Main.item[0].velocity != Vector2.Zero)
                    throw new InvalidOperationException("FAIL: new pickup annulus not used by " + hook.GetType().Name);
                checks++;
                if (Main.item[1].Center != outside || Main.item[1].velocity != Vector2.One)
                    throw new InvalidOperationException("FAIL: outside item grabbed by " + hook.GetType().Name);
                checks++;
            }
            Console.WriteLine($"Completed {checks} shared hookshot pickup checks (all three compiled variants).");
        }
        finally { Main.item = savedItems; Main.netMode = savedRole; Main.myPlayer = savedPlayer; }
    }
}
