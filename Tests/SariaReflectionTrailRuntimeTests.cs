using System;
using System.Collections.Generic;
using System.Linq;
using MonoMod.RuntimeDetour.HookGen;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Dusts;
using SariaMod.Items;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private sealed class ReflectionTickComplete : Exception { }

    private static void CheckNativeReflectionTrail(PsychicShimmerDust shimmer, List<Dust> spawned)
    {
        bool savedServer = GameMain.dedServ;
        FairyProjectile effects = null;
        var updateIndices = new List<int>();
        int failures = 0;
        Action<Projectile> ai = projectile =>
        {
            updateIndices.Add(projectile.numUpdates);
            effects.AI(projectile);
            // Preserve the actual engine's AI scheduling. Stop only after its
            // last AI entry, before unrelated native damage/graphics work.
            if (projectile.numUpdates < 0) throw new ReflectionTickComplete();
        };
        var aiMethod = typeof(Projectile).GetMethod("AI", All);
        HookEndpointManager.Add(aiMethod, ai);
        try
        {
            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient, NetmodeID.Server })
            foreach (int extra in new[] { 0, 1, 2 })
            {
                foreach (Projectile p in GameMain.projectile) p.active = false;
                foreach (Dust d in spawned) d.active = false;
                spawned.Clear(); updateIndices.Clear();
                GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.MultiplayerClient ? 1 : 0;
                GameMain.dedServ = mode == NetmodeID.Server;
                NewOwner(); ResetTiles();
                var shot = new Projectile { active = true, position = new Vector2(800, 800),
                    width = 10, height = 10, type = ProjectileID.WoodenArrowFriendly, owner = 0,
                    friendly = true, hostile = false, damage = 0, velocity = new Vector2(3, 0),
                    timeLeft = 2000, penetrate = -1, ignoreWater = true, tileCollide = false,
                    extraUpdates = extra };
                GameMain.projectile[0] = shot;
                effects = new FairyProjectile();
                Set(effects, "FlashBarrierReflected", true);
                Tick((uint)(GameMain.GameUpdateCount + 1));
                typeof(FlashBarrier).GetMethod("PlayReflectionFeedback", All)
                    .Invoke(null, new object[] { shot, effects });
                int initialCloud = spawned.Count;
                for (int tick = 0; tick < 240; tick++)
                {
                    Tick((uint)(GameMain.GameUpdateCount + 1));
                    bool completed = false;
                    try { shot.Update(0); }
                    catch (ReflectionTickComplete) { completed = true; }
                    Check(completed, "installed engine reaches the final reflected-projectile AI entry");
                    shot.position += shot.velocity;
                }
                int remaining = Get<int>(effects, "FlashBarrierTrailTicks");
                Console.WriteLine($"Native reflection trail: mode={mode}, extraUpdates={extra}, AI indices={string.Join(",", updateIndices.Take(extra + 1))}, initial={initialCloud}, total={spawned.Count}, remainingTicks={remaining}");
                Check(updateIndices.Count == 240 * (extra + 1) && updateIndices[extra] == -1,
                    "reflection fixture uses the installed engine update order");
                bool visible = mode == NetmodeID.Server ? spawned.Count == 0
                    : spawned.Count > initialCloud + 40
                        && spawned.All(d => Get<bool>(d.customData, "Loose")
                            && shimmer.GetAlpha(d, Color.Black).Value.R > 0);
                if (remaining != 0 || !visible) failures++;
            }
            Check(failures == 0, "native reflected shots produce ongoing visible shimmer and consume exactly four seconds on clients/server");
        }
        finally
        {
            HookEndpointManager.Remove(aiMethod, ai);
            foreach (Projectile p in GameMain.projectile) p.active = false;
            foreach (Dust d in spawned) d.active = false;
            spawned.Clear();
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = savedServer;
            ResetTiles();
        }
    }
}
