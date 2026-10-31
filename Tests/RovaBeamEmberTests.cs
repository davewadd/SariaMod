using System;
using System.Collections.Generic;
using System.IO;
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
        bool Enhanced(RovaEmber ember) => (bool)typeof(RovaEmber).GetProperty("IsBeamEmber", All).GetValue(ember);
        var endpoint = Attach<RovaBeamEndpoint>(0);
        fairy.SariaUpgrade10 = false;
        var ordinary = Attach<RovaEmber>(805); ordinary.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
        Check(!Enhanced(ordinary) && ordinary.Projectile.timeLeft == 90, "unupgraded surface embers keep their original lifetime and behavior");
        fairy.SariaUpgrade10 = true;
        var ember = Attach<RovaEmber>(805); ember.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
        Check(Enhanced(ember) && ember.Projectile.timeLeft == 960 && ember.Projectile.aiStyle == 1,
            "upgraded ceiling embers use eight seconds of life and the original gravity AI");
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) ember.SendExtraAI(writer);
        stream.Position = 0;
        var replica = Attach<RovaEmber>(805);
        using (var reader = new BinaryReader(stream)) replica.ReceiveExtraAI(reader);
        Check(Enhanced(replica) && replica.Projectile.timeLeft == 960
            && Convert.ToInt32(typeof(RovaEmber).GetProperty("SourceKind", All).GetValue(replica)) == 0,
            "beam ember status survives the first network sync without entering either heated-tile count");
        ordinary.Projectile.velocity = new Vector2(2, 3);
        Check(!ordinary.OnTileCollide(new Vector2(2, 3)) && ordinary.Projectile.velocity == new Vector2(0, 3)
            && ordinary.Projectile.active, "ordinary embers still stop horizontally on tiles without dying on contact");
        ember.Projectile.velocity = new Vector2((float)Math.Sin(0.12f) * 5.2f, -7.2f);
        float sideways = 0;
        for (int tick = 0; tick < 960; tick++)
        {
            typeof(RovaEmber).GetMethod("ApplyBeamEmberDrift", All).Invoke(ember, null);
            sideways += ember.Projectile.velocity.X;
        }
        Check(sideways < 42f && ember.Projectile.velocity.Y == -7.2f,
            "the widest upward ember launch drifts less than forty-two pixels sideways without modifying gravity");
        ordinary.Projectile.velocity = new Vector2(2, 3);
        typeof(RovaEmber).GetMethod("ApplyBeamEmberDrift", All).Invoke(ordinary, null);
        Check(ordinary.Projectile.velocity == new Vector2(2, 3), "ordinary embers have no added sideways drag");
        int before = spawned.Count;
        ember.Projectile.damage = 37; ember.Kill(0); ember.Kill(0);
        Check(spawned.Count == before + 2 && spawned[before].type == 803 && spawned[before].kind == -1f
            && spawned[before+1].type == 804 && spawned[before+1].damage == 37
            && spawned[before+1].marker == -2f && spawned[before+1].position == ember.Projectile.Center,
            "a beam ember's death leaves one short-lived Flame and one stationary Explosion3 with that ember's damage");

        foreach (string contact in new[] { "floor", "wall", "ceiling", "enemy" })
        {
            var impactEmber = Attach<RovaEmber>(805);
            // Synthetic content ID 805 is also a vanilla type with unrelated death dust.
            // Keep the attached ModProjectile and use the same inert native ID as Pulse().
            impactEmber.Projectile.type = 0;
            impactEmber.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
            impactEmber.Projectile.whoAmI = 4; GameMain.projectile[4] = impactEmber.Projectile;
            impactEmber.Projectile.damage = 43;
            int count = spawned.Count;
            if (contact == "enemy") impactEmber.OnHitNPC(new NPC(), 43, 0, false);
            else impactEmber.OnTileCollide(contact == "floor" ? new Vector2(0, 6)
                : contact == "ceiling" ? new Vector2(0, -6) : new Vector2(6, 0));
            Check(!impactEmber.Projectile.active && !impactEmber.Projectile.friendly
                && spawned.Count == count + 2 && spawned[count].type == 803 && spawned[count].kind == -1f
                && spawned[count+1].type == 804 && spawned[count+1].damage == 43,
                "beam ember erupts immediately through the installed Kill lifecycle on " + contact + " contact");
            impactEmber.OnHitNPC(new NPC(), 43, 0, false); impactEmber.OnTileCollide(Vector2.One); impactEmber.Kill(0);
            Check(spawned.Count == count + 2, "repeated contact/death callbacks do not duplicate the " + contact + " eruption or flame");
        }
        var surfaceTile = GameMain.tile[50,50];
        bool wasStoneSolid = GameMain.tileSolid[TileID.Stone];
        surfaceTile.HasTile = true; surfaceTile.TileType = TileID.Stone;
        GameMain.tileSolid[TileID.Stone] = true;
        try
        {
            foreach (Vector2 position in new[] { new Vector2(808,793), new Vector2(793,808), new Vector2(808,823) })
            {
                var contactEmber = Attach<RovaEmber>(805); contactEmber.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
                contactEmber.Projectile.Center = position;
                int count = spawned.Count; contactEmber.Kill(0);
                Check(spawned.Count == count+2 && spawned[count].type == 803
                    && Vector2.Distance(spawned[count].position,position) <= 6.01f
                    && !Collision.SolidCollision(spawned[count].position-new Vector2(10f),20,20)
                    && spawned[count+1].position == position,
                    "a tile-contact ember leaves its larger Flame clear of the surface while its explosion stays at impact");
            }
            var embedded = Attach<RovaEmber>(805); embedded.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
            embedded.Projectile.Center = new Vector2(808,808);
            int beforeEmbedded = spawned.Count; embedded.Kill(0);
            Check(spawned.Count == beforeEmbedded+1 && spawned[beforeEmbedded].type == 804,
                "a fully embedded ember still explodes but cannot place a Flame inside solid terrain");
            var fallRoom = typeof(RovaBeamEndpoint).GetMethod("HasCeilingEmberFallRoom", All);
            bool Room(Vector2 position) => (bool)fallRoom.Invoke(null, new object[] { position });
            Check(Room(new Vector2(808,740)) && !Room(new Vector2(808,760)) && !Room(new Vector2(808,808)),
                "upgraded ceiling embers need three open tiles to fall and never spawn from inside solid terrain");
        }
        finally { surfaceTile.HasTile = false; GameMain.tileSolid[TileID.Stone] = wasStoneSolid; }
        bool wasServer = GameMain.dedServ;
        GameMain.dedServ = true;
        try
        {
            var water = GameMain.tile[50, 50]; water.LiquidType = LiquidID.Water; water.LiquidAmount = 255;
            var wetEmber = Attach<RovaEmber>(805); wetEmber.OnSpawn(new EntitySource_Parent(endpoint.Projectile));
            wetEmber.Projectile.type = 0;
            wetEmber.Projectile.whoAmI = 4; GameMain.projectile[4] = wetEmber.Projectile; wetEmber.Projectile.damage = 29;
            int count = spawned.Count; wetEmber.AI();
            Check(!wetEmber.Projectile.active && spawned.Count == count,
                "water extinguishes a beam meteor without an explosion or remaining flame");
            count = spawned.Count;
            var wetOrdinary = Attach<RovaEmber>(0); wetOrdinary.AI();
            Check(!wetOrdinary.Projectile.active && spawned.Count == count, "ordinary embers still extinguish in water without an eruption");
        }
        finally { var water = GameMain.tile[50, 50]; water.LiquidAmount = 0; GameMain.dedServ = wasServer; }
        before = spawned.Count; ordinary.OnHitNPC(new NPC(), 43, 0, false);
        Check(ordinary.Projectile.active && spawned.Count == before, "ordinary embers do not gain an enemy-contact eruption");
        before = spawned.Count; ordinary.Kill(0);
        Check(spawned.Count == before, "ordinary ember death does not gain an explosion");
        foreach (int mode in new[] { NetmodeID.Server, NetmodeID.MultiplayerClient })
        {
            GameMain.netMode = mode; GameMain.myPlayer = 1;
            replica = Attach<RovaEmber>(805); replica.OnSpawn(new EntitySource_Parent(endpoint.Projectile)); replica.Kill(0);
        }
        GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        Check(spawned.Count == before, "replicas never duplicate the owning client's ember explosion");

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
                "Explosion3 keeps the ember damage and impact position throughout its actual damage AI");
            var normal = Attach<Explosion3>(804); normal.Projectile.ai[0] = -1f; normal.Projectile.timeLeft = 100; normal.AI();
            Check(normal.Projectile.damage == 200 && rescaled == 1, "ordinary Explosion3 still uses its original Saria damage scaling");
        }
        finally { GameMain.dedServ = server; HookEndpointManager.Remove(damageMethod, baseDamage); }
    }
}
