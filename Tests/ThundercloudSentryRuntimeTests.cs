using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Items.Topaz;
using SariaMod.UI;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    internal static void CheckThundercloudSentry()
    {
        int firstCheck = checks;
        GameMain.dedServ = true; GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        foreach (Projectile p in GameMain.projectile) p.active = false;
        foreach (NPC npc in GameMain.npc) npc.active = false;
        for (int i = 1; i < GameMain.player.Length; i++) GameMain.player[i] = new Player();
        Player player = GameMain.player[0]; player.active = true; player.dead = false;
        Array.Clear(player.ownedProjectileCounts, 0, player.ownedProjectileCounts.Length);
        Array.Clear(player.buffType, 0, player.buffType.Length);
        player.statMana = player.statManaMax2 = 200;
        player.Center = new Vector2(1600, 1800);
        var mod = new global::SariaMod.SariaMod();
        PropertyInfo modFile = typeof(Mod).GetProperty("File", All);
        modFile.SetValue(mod, Activator.CreateInstance(modFile.PropertyType, All, null,
            new object[] { "SariaMod.tmod", "SariaMod", new Version(1, 0) }, null));
        typeof(Mod).GetProperty("Code").SetValue(mod, typeof(LightningCloud).Assembly);
        var global = new SariaSentryGlobalProjectile(); Register(global);
        LightningCloud Cloud(int slot, int owner = 0)
        {
            var cloud = Attach<LightningCloud>(slot, 110);
            cloud.Projectile.owner = owner;
            typeof(ModType).GetProperty("Mod", All).SetValue(cloud, mod);
            var state = new SariaSentryGlobalProjectile();
            FieldInfo globals = typeof(Projectile).GetField("globalProjectiles", All);
            Type entryType = globals.FieldType.GetElementType();
            Array entries = Array.CreateInstance(entryType, 1);
            entries.SetValue(Activator.CreateInstance(entryType, All, null, new object[] { (ushort)0, state }, null), 0);
            globals.SetValue(cloud.Projectile, entries);
            state.SetDefaults(cloud.Projectile); state.OnSpawn(cloud.Projectile, null);
            return cloud;
        }
        var oldCloud = Cloud(60);
        var foreignCloud = Cloud(61, 1);
        foreach (var p in new ModProjectile[] {
            Attach<LightningHead1>(62, 112), Attach<LightningBody1>(63, 113),
            Attach<LightningHead2>(64, 114), Attach<LightningBody2>(65, 115), Attach<LightningTail2>(66, 116) })
            p.Projectile.active = false;
        var charge = Attach<Ztarget5>(50, 111);
        charge.Projectile.damage = 321;
        charge.ChannelTimer = 201;
        int nextSlot = 70;
        var created = new List<Projectile>(); var removed = new List<Projectile>();
        Action<Projectile> kill = p => { removed.Add(p); p.active = false; };
        SpawnProjectile spawn = (source, x, y, vx, vy, type, damage, knockback, owner, ai0, ai1) =>
        {
            int slot = nextSlot++;
            Projectile p = type == 110 ? Cloud(slot, owner).Projectile : new Projectile
                { whoAmI = slot, identity = 1000 + slot, active = true, owner = owner, type = type };
            p.Center = new Vector2(x, y); p.velocity = new Vector2(vx, vy);
            p.damage = damage; p.knockBack = knockback; p.ai[0] = ai0; p.ai[1] = ai1;
            GameMain.projectile[slot] = p; created.Add(p); return slot;
        };
        MethodInfo killMethod = typeof(Projectile).GetMethod("Kill", Type.EmptyTypes);
        MethodInfo spawnMethod = typeof(Projectile).GetMethod("NewProjectile", new[] {
            typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float),
            typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) });
        MethodInfo lightMethod = typeof(Lighting).GetMethod("AddLight", new[] {
            typeof(int), typeof(int), typeof(float), typeof(float), typeof(float) });
        Action<int, int, float, float, float> light = (_, _, _, _, _) => { };
        HookEndpointManager.Add(killMethod, kill); HookEndpointManager.Add(spawnMethod, spawn);
        HookEndpointManager.Add(lightMethod, light);
        Type ui = typeof(SariaSentryUISystem);
        IList Entries() => (IList)ui.GetField("Entries", All).GetValue(null);
        void RefreshEntries() => ui.GetMethod("RefreshEntries", All).Invoke(null, null);
        void Dismiss(object entry) => ui.GetMethod("Dismiss", All).Invoke(null, new[] { entry });
        try
        {
            Check(typeof(LightningCloud).Assembly.GetType("SariaMod.Buffs.ThunderCloudBuff") == null,
                "obsolete thundercloud buff is absent from the compiled mod");
            var definition = (SariaSentryAttribute)Attribute.GetCustomAttribute(typeof(LightningCloud), typeof(SariaSentryAttribute));
            Check(definition?.DisplayName == "Thundercloud" && definition.MarkerColor == SariaSentryMarkerColor.Electric
                && definition.IconFrames == 4 && File.Exists("Items/Topaz/LightningCloud.png"),
                "thundercloud has its sentry name, electric map color and correctly framed existing cloud icon");
            RefreshEntries();
            Check(Entries().Count == 1, "sentry list includes the owner's cloud and excludes another player's cloud");
            object staleEntry = Entries()[0];
            charge.AI();
            Check(player.statMana == 100 && charge.Stage == 2 && created.Count == 1
                && !oldCloud.Projectile.active && foreignCloud.Projectile.active,
                "charged attack spends its original half-mana cost and replaces only the owner's cloud once");
            var cloud = (LightningCloud)created[0].ModProjectile;
            Check(cloud.Projectile.Center == charge.Projectile.position + new Vector2(40)
                && cloud.Projectile.damage == 321 && player.buffType.All(type => type == 0),
                "charged cloud keeps placement and damage without granting any buff");
            Dismiss(staleEntry);
            Check(cloud.Projectile.active, "a stale pre-recast sentry row cannot dismiss the replacement cloud");
            for (int i = 0; i < 5100; i++) { cloud.Projectile.timeLeft--; cloud.AI(); }
            Check(cloud.Projectile.active && cloud.Projectile.timeLeft == 4 && cloud.Projectile.netImportant,
                "cloud stays alive beyond its old default lifetime with no buff or active Saria and syncs to joining players");
            RefreshEntries();
            Check(Entries().Count == 1, "recast leaves exactly one current cloud entry");
            object entry = Entries()[0];
            string binding = (string)entry.GetType().GetField("BindingId", All).GetValue(entry);
            var settings = new SariaSentryPlayer(); settings.SetBinding(binding, Keys.K);
            Type serializer = typeof(TagCompound).Assembly.GetType("Terraria.ModLoader.IO.TagSerializer");
            Type booleanSerializer = serializer.Assembly.GetTypes().Single(type => !type.IsAbstract
                && serializer.IsAssignableFrom(type) && type.BaseType.IsGenericType
                && type.BaseType.GetGenericArguments()[0] == typeof(bool));
            Console.WriteLine("Native bool serialization fixture: " + booleanSerializer.FullName);
            serializer.GetMethod("AddSerializer", All).Invoke(null, new[] { Activator.CreateInstance(booleanSerializer, true) });
            var data = new TagCompound(); settings.SaveData(data);
            var loaded = new SariaSentryPlayer(); loaded.LoadData(data);
            Check(binding == "SariaMod/LightningCloud" && loaded.GetBinding(binding) == Keys.K,
                "thundercloud shortcut persists through existing sentry settings");
            cloud.Rotation = 1.25f; cloud.Rotation2 = -2.5f; cloud.Shoottime = 239;
            typeof(LightningCloud).GetField("Soundtimer", All).SetValue(cloud, 37.5f);
            var replica = Cloud(68); replica.Projectile.active = false;
            RoundTrip(cloud, replica);
            Check(replica.Rotation == 1.25f && replica.Rotation2 == -2.5f && replica.Shoottime == 239
                && (float)typeof(LightningCloud).GetField("Soundtimer", All).GetValue(replica) == 37.5f,
                "cloud packet roundtrip preserves animation floats and attack clock without changing packet layout");

            var target = new NPC { active = true, life = 100, lifeMax = 100, width = 20, height = 40,
                position = new Vector2(1600, 1800) };
            GameMain.npc[0] = target;
            typeof(LightningCloud).GetField("Find", All).SetValue(cloud, 1);
            cloud.Shoottime = 250;
            player.statMana = 200; created.Clear();
            cloud.AI();
            Check(created.Count(p => p.type == 114) == 1 && created.Count(p => p.type == 115) == 25
                && created.Count(p => p.type == 116) == 1 && player.statMana == 150 && player.manaRegenDelay == 110,
                "buff-free cloud still fires its lightning bolt and chain for the original quarter-mana cost");
            created.Clear(); player.statMana = 49; cloud.AI();
            Check(created.All(p => p.type != 114) && player.statMana == 49,
                "insufficient mana still prevents the paid lightning attack");
            GameMain.netMode = NetmodeID.MultiplayerClient; GameMain.myPlayer = 1;
            player.statMana = 200; created.Clear(); cloud.AI(); Dismiss(entry);
            charge.ChannelTimer = 201; charge.Stage = 0; charge.AI();
            Check(cloud.Projectile.active && created.Count == 0 && player.statMana == 200 && charge.Stage == 0,
                "observer cannot dismiss another owner's cloud, spend its mana or duplicate charged attacks");
            GameMain.netMode = NetmodeID.Server; GameMain.myPlayer = 255;
            cloud.AI(); Dismiss(entry);
            Check(cloud.Projectile.active && player.statMana == 200 && created.Count == 0,
                "server keeps persistent cloud without authoring duplicate attacks or owner dismissal");
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            Dismiss(entry); RefreshEntries();
            Check(!cloud.Projectile.active && foreignCloud.Projectile.active && Entries().Count == 0,
                "owner dismissal retires the chosen cloud and removes its sentry row");
            var head = Attach<LightningHead1>(62, 112); head.AI();
            Check(!head.Projectile.active, "attached lightning emitter cleans itself up after cloud dismissal");
            var dying = Cloud(69); player.dead = true; dying.AI();
            Check(!dying.Projectile.active, "cloud cleans up when its owner dies without needing a buff update");
            player.dead = false; dying.Projectile.active = true; player.active = false; dying.AI();
            Check(!dying.Projectile.active, "cloud cleans up when its owner disconnects");
            Console.WriteLine($"Passed {checks - firstCheck} thundercloud sentry checks. Mod MVID={typeof(LightningCloud).Module.ModuleVersionId}");
        }
        finally
        {
            HookEndpointManager.Remove(lightMethod, light); HookEndpointManager.Remove(spawnMethod, spawn);
            HookEndpointManager.Remove(killMethod, kill);
            player.active = true; player.dead = false; GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
            foreach (Projectile p in GameMain.projectile) p.active = false;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            ui.GetMethod("Reset", All).Invoke(new SariaSentryUISystem(), null);
        }
    }
}
