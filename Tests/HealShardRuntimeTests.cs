using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Utilities;
using SariaMod;
using SariaMod.Items.Emerald;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using GameMain = Terraria.Main;

internal static class HealShardRuntimeLoader
{
    public static int Main(string[] args)
    {
        string install = args.FirstOrDefault() ?? @"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(path => !path.Contains("runtimes") && !path.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Run(); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetTempPath());
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetTempPath());
        HealShardRuntimeTests.Run();
    }
}

internal static class HealShardRuntimeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private delegate SlotId SoundCall(in SoundStyle style, Vector2? position);
    private delegate bool PreKillCall(Player player, double damage, int direction, bool pvp,
        ref bool sound, ref bool gore, ref PlayerDeathReason reason);
    private delegate bool PreKillObserver(PreKillCall original, Player player, double damage, int direction, bool pvp,
        ref bool sound, ref bool gore, ref PlayerDeathReason reason);
    private static int checks;
    private static int rescueSounds;
    private static int deathChecks;
    private static double lethalDamage;
    private static int displayedDamage;

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        checks++;
    }

    private static FairyHealShardPlayer NewPlayer(int maximum = 400)
    {
        var player = new Player { active = true, whoAmI = 0, statLife = maximum,
            statLifeMax = maximum, statLifeMax2 = maximum, position = new Vector2(400f), width = 20, height = 42 };
        var shardPlayer = new FairyHealShardPlayer();
        typeof(ModPlayer).GetProperty("Entity", All).SetValue(shardPlayer, player);
        typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { shardPlayer });
        GameMain.player[0] = player;
        return shardPlayer;
    }

    public static void Run()
    {
        GameMain.dedServ = false;
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        GameMain.rand = new UnifiedRandom(17);
        for (int i = 0; i < GameMain.player.Length; i++) GameMain.player[i] = new Player();
        for (int i = 0; i < GameMain.npc.Length; i++) GameMain.npc[i] = new NPC();
        for (int i = 0; i < GameMain.projectile.Length; i++) GameMain.projectile[i] = new Projectile();
        for (int i = 0; i < GameMain.dust.Length; i++) GameMain.dust[i] = new Dust();
        for (int i = 0; i < GameMain.combatText.Length; i++) GameMain.combatText[i] = new CombatText();

        var template = new FairyHealShardPlayer();
        ((IList)typeof(PlayerLoader).GetField("players", All).GetValue(null)).Add(template);
        typeof(PlayerLoader).GetMethod("RebuildHooks", All).Invoke(null, null);
        typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true)
            .MakeGenericType(typeof(FairyHealShardPlayer)).GetProperty("Instance", All).SetValue(null, template);

        MethodInfo soundMethod = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        SoundCall soundRecorder = (in SoundStyle style, Vector2? position) =>
        {
            if (style.SoundPath == "SariaMod/Sounds/Healpulse") rescueSounds++;
            return default;
        };
        MethodInfo preKillMethod = typeof(PlayerLoader).GetMethod("PreKill", All);
        PreKillObserver deathObserver = (PreKillCall original, Player player, double damage, int direction, bool pvp,
            ref bool sound, ref bool gore, ref PlayerDeathReason reason) =>
        {
            Check(player.statLife == 0, "native damage has reached zero health before the save runs");
            deathChecks++;
            lethalDamage = damage;
            return original(player, damage, direction, pvp, ref sound, ref gore, ref reason);
        };
        MethodInfo combatTextMethod = typeof(CombatText).GetMethod("NewText", All, null,
            new[] { typeof(Rectangle), typeof(Color), typeof(int), typeof(bool), typeof(bool) }, null);
        Func<Rectangle, Color, int, bool, bool, int> combatTextRecorder = (bounds, color, amount, dramatic, dot) =>
        {
            displayedDamage = amount;
            return 100;
        };
        Console.WriteLine("Fixture diagnostic: capturing combat text because standalone tests have no loaded font assets.");
        MethodInfo notificationMethod = typeof(GameMain).GetMethod("NotifyOfEvent", All);
        Action<GameNotificationType> notificationRecorder = _ => { };
        Console.WriteLine("Fixture diagnostic: skipping window flash notifications because no game window is created.");
        HookEndpointManager.Add(notificationMethod, notificationRecorder);
        HookEndpointManager.Add(combatTextMethod, combatTextRecorder);
        HookEndpointManager.Add(soundMethod, soundRecorder);
        HookEndpointManager.Add(preKillMethod, deathObserver);
        try
        {
            CheckAccessoryLifecycle();
            CheckNativeDamage();
            Console.WriteLine($"Passed {checks} Heal Shard checks, including native Hurt/KillMe dispatch and rescue sound calls.");
        }
        finally
        {
            HookEndpointManager.Remove(soundMethod, soundRecorder);
            HookEndpointManager.Remove(preKillMethod, deathObserver);
            HookEndpointManager.Remove(combatTextMethod, combatTextRecorder);
            HookEndpointManager.Remove(notificationMethod, notificationRecorder);
        }
    }

    private static bool CanDie(FairyHealShardPlayer shard)
    {
        bool sound = true, gore = true;
        PlayerDeathReason reason = PlayerDeathReason.ByOther(0);
        return shard.PreKill(5000, 1, false, ref sound, ref gore, ref reason);
    }

    private static void CheckAccessoryLifecycle()
    {
        var item = new HealShard();
        var shard = NewPlayer();
        Check(CanDie(shard) && shard.Player.statLife == 400, "no death protection without the equipped accessory");
        item.UpdateAccessory(shard.Player, false);
        Check(shard.HealShardEquipped, "functional accessory enables protection");
        shard.ResetEffects();
        Check(CanDie(shard), "removing the accessory clears protection on the next equipment update");
        item.UpdateAccessory(shard.Player, true);
        Check(shard.HealShardEquipped, "hiding accessory visuals keeps protection");
        shard.UpdateDead();
        Check(!shard.HealShardEquipped, "dead-player updates clear the equipment flag");

        foreach (int maximum in new[] { 1, 100, 400, 401, 500 })
        {
            shard = NewPlayer(maximum);
            item.UpdateAccessory(shard.Player, false);
            shard.Player.statLife = -1000000;
            Check(!CanDie(shard), "large overkill is rescued");
            int restored = shard.Player.statLife;
            Check(restored == maximum / 2 + 1 && restored <= maximum, "restored health is valid and above the threshold");
            item.UpdateAccessory(shard.Player, false);
            Check(shard.Player.statLife == restored, "rescue does not immediately activate ordinary auto-heal");
        }
        shard = NewPlayer();
        shard.Player.statLife = 200;
        item.UpdateAccessory(shard.Player, false);
        Check(shard.Player.statLife == 200, "exactly half health retains the original strict threshold");
        shard.Player.statLife = 199;
        item.UpdateAccessory(shard.Player, false);
        Check(shard.Player.statLife == 400, "ordinary low-health healing still restores full health");
        shard.Player.dead = true;
        shard.Player.statLife = 0;
        item.UpdateAccessory(shard.Player, false);
        Check(CanDie(shard) && shard.Player.statLife == 0, "already dead players are not resurrected");
    }

    private static void CheckNativeDamage()
    {
        var item = new HealShard();
        foreach (int incoming in new[] { 400, 5000, 1000000 })
        {
            var shard = NewPlayer();
            item.UpdateAccessory(shard.Player, false);
            for (int repeat = 0; repeat < 2; repeat++)
            {
                shard.Player.immune = false;
                shard.Player.immuneTime = 0;
                deathChecks = rescueSounds = 0;
                double dealt = shard.Player.Hurt(PlayerDeathReason.ByOther(0), incoming, 1);
                Console.WriteLine($"Native fatal hit: incoming={incoming}, returned={dealt}, PreKill damage={lethalDamage}, life={shard.Player.statLife}, sounds={rescueSounds}");
                Check(dealt == incoming && lethalDamage == incoming, "native hit retains its full damage value");
                Check(displayedDamage == incoming, "native damage feedback retains the full hit value");
                Check(deathChecks == 1 && rescueSounds == 1, "each fatal hit invokes one rescue and one heal sound");
                Check(!shard.Player.dead && shard.Player.statLife == 201, "native death is prevented after damage");
                Check(shard.Player.immune && shard.Player.immuneTime > 0, "normal hit immunity remains in effect");
            }
        }

        var nonfatal = NewPlayer();
        item.UpdateAccessory(nonfatal.Player, false);
        deathChecks = rescueSounds = 0;
        double normalDamage = nonfatal.Player.Hurt(PlayerDeathReason.ByOther(0), 100, -1);
        Check(normalDamage == 100 && nonfatal.Player.statLife == 300, "nonfatal damage remains unchanged");
        Check(deathChecks == 0 && rescueSounds == 0, "nonfatal hits do not trigger rescue feedback");
    }
}
