using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckUnderwaterSneeze()
    {
        Type dustType = typeof(Saria).Assembly.GetType("SariaMod.Dusts.SariaSneezeBubbleDust", true);
        ModDust bubbleDust = (ModDust)Activator.CreateInstance(dustType, true);
        typeof(ModDust).GetProperty("Type", All).SetValue(bubbleDust, 503);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(dustType).GetProperty("Instance", All).SetValue(null, bubbleDust);
        Register(new Sneeze());
        var bubbles = new List<Dust>();
        int dryEmissions = 0;
        Func<Vector2, int, Vector2?, int, Color, float, Dust> spawn = (p, type, v, alpha, color, scale) =>
        {
            Check(type == 503, "underwater sneeze emits only the new air-bubble motion variant");
            Dust dust = new Dust { active = true, position = p, type = type };
            bubbleDust.OnSpawn(dust);
            dust.position = p; dust.velocity = v ?? Vector2.Zero;
            bubbles.Add(dust);
            return dust;
        };
        Action<Projectile, int, int, int, int, int, int, bool> dry = (p, type, severity, range, y, right, left, cold) =>
        {
            Check(type == ModContent.DustType<Sneeze>() && severity == 1 && range == 1
                && y == -10 && right == 3 && left == -12 && !cold,
                "dry sneeze retains its exact existing dust arguments");
            dryEmissions++;
        };
        MethodInfo newDust = typeof(Dust).GetMethod("NewDustPerfect", All);
        MethodInfo sneezeDust = typeof(SariaCombatExtensions).GetMethod("SneezeDust", All);
        HookEndpointManager.Add(newDust, spawn);
        HookEndpointManager.Add(sneezeDust, dry);
        bool dedicated = GameMain.dedServ;
        uint tick = 95000;
        void Update(Saria saria, bool sneezeFrame)
        {
            Tick(++tick);
            Call(saria, "UpdateNormalSneezeVisuals", sneezeFrame);
        }
        try
        {
            GameMain.dedServ = false;
            foreach (Dust dust in GameMain.dust) dust.active = false;
            foreach (bool observer in new[] { false, true })
            foreach (int facing in new[] { -1, 1 })
            foreach (int form in new[] { 0, 2 })
            {
                ResetTiles();
                for (int x = 20; x <= 39; x++)
                for (int y = 14; y <= 33; y++)
                {
                    Tile tile = GameMain.tile[x, y];
                    tile.LiquidType = LiquidID.Water; tile.LiquidAmount = 255;
                }
                GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = observer ? 1 : 0;
                Saria saria = NewSaria(); saria.Transform = form; saria.Projectile.frame = 22; saria.Projectile.spriteDirection = facing;
                Vector2 position = saria.Projectile.position;
                Vector2 spot = saria.Projectile.Center + new Vector2(facing > 0 ? 3 : -12, -10);
                bubbles.Clear(); dryEmissions = 0;
                for (int i = 0; i < 30; i++) Update(saria, true);
                Check(bubbles.Count == 18 && dryEmissions == 0, "held/repeated sneeze frame emits one underwater burst per viewer");
                foreach (Dust dust in bubbles)
                {
                    Check(Vector2.Distance(dust.position, spot) <= 1.501f && dust.velocity.Y > 0,
                        "bubble burst starts at the mirrored sneeze spot with a slight downward launch");
                    Vector2 start = dust.position;
                    float maximumDip = 0f;
                    bool rose = false;
                    int age = 0;
                    float scale = dust.scale;
                    while (dust.active && age++ < 500)
                    {
                        bubbleDust.Update(dust);
                        maximumDip = Math.Max(maximumDip, dust.position.Y - start.Y);
                        rose |= dust.velocity.Y < 0f;
                    }
                    Check(maximumDip > 0 && maximumDip < 6.1f && rose,
                        "burst bubbles dip only a few pixels and then turn upward");
                    Check(!dust.active && dust.position.Y <= 230f && age > 150,
                        "sneeze bubbles reach the actual surface and disappear there");
                    Near(dust.scale, scale, "deep sneeze bubbles do not shrink away before reaching the surface");
                }
                Check(saria.Projectile.position == position && saria.Projectile.frame == 22
                    && saria.Projectile.frameCounter == 0 && !saria.Projectile.netUpdate,
                    "sneeze visuals do not alter movement, animation or network state");
                Console.WriteLine($"Underwater sneeze sample: observer={observer}, facing={facing}, bubbles={bubbles.Count}, dryDust={dryEmissions}, surfaceY=224");
                Update(saria, false); Update(saria, true);
                Check(bubbles.Count == 36, "a later sneeze can emit a new burst");
                ResetTiles(); saria.Transform = 0; Update(saria, false); Update(saria, true);
                Check(dryEmissions == 1 && bubbles.Count == 36, "sneeze point outside liquid restores ordinary dust");
            }
            GameMain.netMode = NetmodeID.Server; GameMain.dedServ = true;
            int before = bubbles.Count, beforeDry = dryEmissions;
            Update(NewSaria(), true);
            Check(bubbles.Count == before && dryEmissions == beforeDry, "server creates no sneeze particles");
            Console.WriteLine("PASS: underwater sneeze origin, single burst, downward spread/upward rise, surface lifetime, dry fallback and local observers.");
        }
        finally
        {
            HookEndpointManager.Remove(newDust, spawn);
            HookEndpointManager.Remove(sneezeDust, dry);
            GameMain.dedServ = dedicated; GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            ResetTiles();
        }
    }
}
