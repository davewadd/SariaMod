using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class DerpyRodMovementRuntimeTests
{
    private static void CheckBehaviourCombat()
    {
        CombatText[] savedText = GameMain.combatText;
        // Occupied text slots avoid font/GPU dependencies while still executing
        // the real StrikeNPCNoInteraction damage path in single-player mode.
        GameMain.combatText = new CombatText[100];
        for (int i = 0; i < 100; i++) GameMain.combatText[i] = new CombatText { active = true };
        try
        {
            CheckBossContactCombat();
            CheckFeralCombat();
            CheckCombatTargetStability();
        }
        finally
        {
            Call("RestoreRedirectedPlayer", null);
            GameMain.combatText = savedText;
        }
    }

    private static NPC CombatVictim(int slot, Vector2 center, bool friendly)
    {
        // Type zero has no native hit dust or death transformation. Keep hits
        // nonlethal; eligibility and damage still use the installed engine.
        NPC victim = Spawn(slot, NPCID.None, 0);
        victim.width = 86;
        victim.height = 58;
        victim.Center = center;
        victim.friendly = friendly;
        victim.damage = 0;
        victim.defense = 0;
        return victim;
    }

    private static void CheckBossContactCombat()
    {
        (int type, int style)[] bosses = {
            (NPCID.KingSlime, 15), (NPCID.QueenSlimeBoss, 121), (NPCID.QueenBee, 43),
            (NPCID.DukeFishron, 69), (NPCID.TheDestroyer, 37), (NPCID.EaterofWorldsHead, 6),
            (NPCID.EyeofCthulhu, 4), (NPCID.SkeletronHead, 11), (NPCID.SkeletronPrime, 32),
            (NPCID.Plantera, 51)
        };
        foreach (var boss in bosses)
        foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Follow, DerpyRodAIMode.AttackAndDefend,
            DerpyRodAIMode.Ignore, DerpyRodAIMode.Feral })
        {
            ResetNPCs();
            NPC attacker = Spawn(10, boss.type, boss.style);
            Global(attacker).Configure(attacker, 0, mode, DerpyRodCondition.None, 0);
            attacker.ai[0] = 1f;
            attacker.localAI[0] = 2f;
            attacker.damage = 40;
            NPC victim = CombatVictim(30, attacker.Center, mode == DerpyRodAIMode.Ignore);
            victim.velocity = new Vector2(1.25f, -0.5f);
            Player proxy = GameMain.player[0];
            Vector2 playerPosition = proxy.position, playerVelocity = proxy.velocity;
            int playerWidth = proxy.width, playerHeight = proxy.height;
            try
            {
                Check(Global(attacker).PreAI(attacker), mode + " boss " + boss.type + " runs native combat AI");
                Check(Call("GetCombatTarget", Global(attacker), attacker) == victim,
                    mode + " boss " + boss.type + " selects an eligible NPC");
                InvokeGuard("RunControlledBossAI", attacker, _ => Check(proxy.Hitbox == victim.Hitbox
                    && proxy.velocity == victim.velocity && attacker.targetRect == victim.Hitbox,
                    mode + " boss receives NPC position, dimensions and velocity for native aim"));
            }
            finally { Global(attacker).PostAI(attacker); }
            Check(proxy.position == playerPosition && proxy.velocity == playerVelocity
                && proxy.width == playerWidth && proxy.height == playerHeight,
                mode + " boss restores the player after native aiming");
            Check(victim.life < 1000 && victim.life > 900 && victim.immune[255] == 30,
                mode + " boss " + boss.type + " applies real contact damage and shared native immunity");
            int lifeAfterHit = victim.life;
            Call("ApplyFriendlyContactDamage", Global(attacker), attacker);
            Check(victim.life == lifeAfterHit, mode + " contact cannot damage twice during cooldown");
            int cooldown = 0;
            Check(!Global(attacker).CanHitPlayer(attacker, proxy, ref cooldown), mode + " boss ignores player contact");
            Projectile shot = NewProjectileSource(attacker);
            DerpyRodGlobalProjectile shotGlobal = shot.GetGlobalProjectile<DerpyRodGlobalProjectile>();
            Check(shot.friendly && !shot.hostile && !shotGlobal.CanHitPlayer(shot, proxy)
                && shotGlobal.CanHitNPC(shot, victim) == true, mode + " boss projectiles target the same NPC allegiance");
            Console.WriteLine($"DIAG combat type={boss.type} mode={mode} victimLife={victim.life} immunity={victim.immune[255]}");
        }
    }

    private static void CheckFeralCombat()
    {
        ResetNPCs();
        NPC first = CombatVictim(10, new Vector2(2048, 2048), false);
        NPC second = CombatVictim(20, first.Center, false);
        Global(first).Configure(first, 0, DerpyRodAIMode.Feral, DerpyRodCondition.None, 0);
        Global(second).Configure(second, 0, DerpyRodAIMode.Feral, DerpyRodCondition.None, 0);
        first.damage = 40;
        second.damage = 35;
        foreach (NPC npc in new[] { first, second })
        {
            try { Global(npc).PreAI(npc); }
            finally { Global(npc).PostAI(npc); }
        }
        Check(first.life < 1000 && second.life < 1000, "separate Feral NPCs actually damage each other");
        NPC child = Spawn(11, NPCID.None, 0);
        Global(child).OnSpawn(child, new Terraria.DataStructures.EntitySource_Parent(first));
        child.Center = first.Center;
        Check(Global(first).CanHitNPC(first, child) == false && Global(child).CanHitNPC(child, first) == false,
            "Feral cannot attack its own attached family");
        Projectile shot = NewProjectileSource(first);
        var shotGlobal = shot.GetGlobalProjectile<DerpyRodGlobalProjectile>();
        Check(shotGlobal.CanHitNPC(shot, second) == true && shotGlobal.CanHitNPC(shot, child) == false,
            "Feral projectiles hit other Feral families and protect their own");

        ResetNPCs();
        NPC hunter = CombatVictim(10, new Vector2(2048, 2048), false);
        Global(hunter).Configure(hunter, 0, DerpyRodAIMode.Feral, DerpyRodCondition.None, 0);
        hunter.damage = 40;
        NPC friendly = CombatVictim(30, hunter.Center, true);
        try { Global(hunter).PreAI(hunter); }
        finally { Global(hunter).PostAI(hunter); }
        Check(friendly.life < 1000, "Feral also damages friendly NPCs");
        int friendlyLife = friendly.life;
        int savedNetMode = GameMain.netMode;
        try
        {
            GameMain.netMode = NetmodeID.MultiplayerClient;
            Rod.GetField("friendlyContactAttackCooldown", All).SetValue(Global(hunter), 0);
            friendly.immune[255] = 0;
            Call("ApplyFriendlyContactDamage", Global(hunter), hunter);
            Check(friendly.life == friendlyLife, "multiplayer clients do not apply duplicate contact damage");
        }
        finally { GameMain.netMode = savedNetMode; }
    }

    private static void CheckCombatTargetStability()
    {
        foreach (DerpyRodAIMode mode in new[] { DerpyRodAIMode.Follow, DerpyRodAIMode.AttackAndDefend,
            DerpyRodAIMode.Ignore, DerpyRodAIMode.Feral })
        {
            ResetNPCs();
            NPC hunter = Spawn(10, NPCID.SkeletronHead, 11);
            Global(hunter).Configure(hunter, 0, mode, DerpyRodCondition.None, 0);
            hunter.ai[0] = 1;
            NPC selected = CombatVictim(30, hunter.Center + new Vector2(200, 0), mode == DerpyRodAIMode.Ignore);
            try { Global(hunter).PreAI(hunter); }
            finally { Global(hunter).PostAI(hunter); }
            NPC nearer = CombatVictim(31, hunter.Center + new Vector2(80, 0), mode == DerpyRodAIMode.Ignore);
            try
            {
                Global(hunter).PreAI(hunter);
                Check(Call("GetCombatTarget", Global(hunter), hunter) == selected,
                    mode + " keeps a living eligible target instead of switching every tick");
            }
            finally { Global(hunter).PostAI(hunter); }
            selected.dontTakeDamage = true;
            try
            {
                Global(hunter).PreAI(hunter);
                Check(Call("GetCombatTarget", Global(hunter), hunter) == nearer,
                    mode + " replaces a target that becomes invulnerable");
            }
            finally { Global(hunter).PostAI(hunter); }
        }
    }
}
