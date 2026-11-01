using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static void CheckBeamEmbers(RovaBeam beam, FairyPlayer fairy,
        List<(int type, int damage, float marker, Vector2 position, float kind)> spawned)
    {
        T Attach<T>(int type) where T : ModProjectile, new()
        {
            var value = new T();
            var projectile = new Projectile { owner = 0, active = true, type = type };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(value, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, value);
            value.SetDefaults(); projectile.Center = new Vector2(800); return value;
        }
        bool Upgraded(RovaEmber ember) => (bool)typeof(RovaEmber).GetProperty("IsUpgradedCeilingDrip", All).GetValue(ember);
        int chance = Constant<int>(typeof(RovaEmber), "CeilingDripFlameChance");
        var endpoint = Attach<RovaBeamEndpoint>(0);
        RovaEmber Drip()
        {
            // Synthetic content ID 805 is also a vanilla type with unrelated death dust.
            var drip = Attach<RovaEmber>(805); drip.Projectile.type = 0;
            drip.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
            drip.Projectile.damage = 25;
            return drip;
        }
        // A landing: falling velocity stopped by a floor.
        void Land(RovaEmber drip) { drip.Projectile.velocity = new Vector2(1, 0); drip.OnTileCollide(new Vector2(1, 3)); }
        int Flames(int start) => spawned.Skip(start).Count(p => p.type == 803);

        fairy.SariaUpgrade10 = false;
        var ordinary = Drip();
        Check(!Upgraded(ordinary) && ordinary.Projectile.timeLeft == 90 && ordinary.Projectile.aiStyle == 1,
            "unupgraded ceiling drips keep their original lifetime and behavior");
        fairy.SariaUpgrade10 = true;
        var upgraded = Drip();
        Check(Upgraded(upgraded) && upgraded.Projectile.timeLeft == 90 && upgraded.Projectile.aiStyle == 1
            && upgraded.Projectile.penetrate == 2,
            "upgraded ceiling drips now fall exactly like the base drips instead of erupting");
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) upgraded.SendExtraAI(writer);
            stream.Position = 0;
            var replica = Attach<RovaEmber>(805);
            bool readAll;
            using (var reader = new BinaryReader(stream)) { replica.ReceiveExtraAI(reader); readAll = stream.Position == stream.Length; }
            Check(replica.Projectile.timeLeft == 90 && readAll
                && Convert.ToInt32(typeof(RovaEmber).GetProperty("SourceKind", All).GetValue(replica)) == 0,
                "drip sync keeps Endpoint metadata outside the heated-tile ember counts");
        }
        upgraded.Projectile.velocity = new Vector2(2, 3);
        Check(!upgraded.OnTileCollide(new Vector2(2, 3)) && upgraded.Projectile.velocity == new Vector2(0, 3)
            && upgraded.Projectile.active, "drips still stop horizontally on tiles without dying on contact");

        int start = spawned.Count, landings = 400;
        for (int i = 0; i < landings; i++) Land(Drip());
        var flames = spawned.Skip(start).Where(p => p.type == 803).ToArray();
        Console.WriteLine($"Ceiling drip flames: {flames.Length} of {landings} landings, chance one in {chance}");
        Check(chance == 10 && flames.Length >= 20 && flames.Length <= 70 && spawned.Skip(start).All(p => p.type == 803)
            && flames.All(p => p.damage == 25 && p.kind == -1f),
            "about one in ten upgraded drips that land leaves a short Flame with the drip's damage, and nothing explodes");

        start = spawned.Count;
        var repeated = Drip();
        for (int i = 0; i < 60; i++) Land(repeated);
        Check(Flames(start) <= 1, "a drip rolls for its Flame only on its first landing");

        start = spawned.Count;
        for (int i = 0; i < 200; i++) { var drip = Drip(); drip.OnHitNPC(new NPC(), 25, 0, false); Land(drip); }
        Check(Flames(start) == 0, "a drip that already hit an enemy never leaves a Flame");

        start = spawned.Count;
        for (int i = 0; i < 200; i++)
        {
            var wall = Drip(); wall.Projectile.velocity = new Vector2(0, 3); wall.OnTileCollide(new Vector2(3, 3));
            var ceiling = Drip(); ceiling.Projectile.velocity = Vector2.Zero; ceiling.OnTileCollide(new Vector2(0, -3));
        }
        Check(Flames(start) == 0, "touching a wall or ceiling is not a landing");

        fairy.SariaUpgrade10 = false; start = spawned.Count;
        for (int i = 0; i < 200; i++) Land(Drip());
        Check(Flames(start) == 0, "unupgraded drips never leave a Flame");
        fairy.SariaUpgrade10 = true;

        foreach (int mode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
        {
            start = spawned.Count;
            for (int i = 0; i < 100; i++) { var drip = Drip(); GameMain.netMode = mode; GameMain.myPlayer = 1; Land(drip); GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; }
            Check(Flames(start) == 0, "only the owner rolls for a drip's Flame, mode " + mode);
        }

        start = spawned.Count;
        for (int i = 0; i < 20; i++) { var drip = Drip(); drip.Kill(0); }
        Check(spawned.Count == start, "drip deaths no longer spawn an explosion or Flame");

        bool wasServer = GameMain.dedServ;
        GameMain.dedServ = true;
        try
        {
            var water = GameMain.tile[50, 50]; water.LiquidType = LiquidID.Water; water.LiquidAmount = 255;
            start = spawned.Count;
            for (int i = 0; i < 100; i++) Land(Drip());
            var wet = Drip(); wet.Projectile.whoAmI = 4; GameMain.projectile[4] = wet.Projectile; wet.AI();
            Check(!wet.Projectile.active && Flames(start) == 0 && spawned.Count == start,
                "drips in water go out without leaving a Flame");
        }
        finally { var water = GameMain.tile[50, 50]; water.LiquidAmount = 0; GameMain.dedServ = wasServer; }

        var damageMethod = typeof(SariaCombatExtensions).GetMethod("SariaBaseDamage", All);
        int rescaled = 0;
        Action<Projectile> baseDamage = p => { p.damage = 1000; rescaled++; };
        HookEndpointManager.Add(damageMethod, baseDamage);
        bool server = GameMain.dedServ; GameMain.dedServ = true;
        try
        {
            GameMain.projFrames[804] = 5;
            var explosion = Attach<Explosion3>(804); explosion.Projectile.ai[0] = -2f;
            explosion.Projectile.damage = 37; explosion.Projectile.timeLeft = 100;
            Vector2 origin = explosion.Projectile.Center;
            for (int tick = 0; tick < 12; tick++) explosion.AI();
            Check(explosion.Projectile.damage == 37 && explosion.Projectile.Center == origin && rescaled == 0,
                "a meteor's Explosion3 keeps the meteor damage and impact position throughout its actual damage AI");
            var normal = Attach<Explosion3>(804); normal.Projectile.ai[0] = -1f; normal.Projectile.timeLeft = 100; normal.AI();
            Check(normal.Projectile.damage == 200 && rescaled == 1, "ordinary Explosion3 still uses its original Saria damage scaling");
        }
        finally { GameMain.dedServ = server; HookEndpointManager.Remove(damageMethod, baseDamage); }
    }
}
