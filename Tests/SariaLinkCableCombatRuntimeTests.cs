using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using ReLogic.Utilities;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckLinkCableAutomaticAttacks()
    {
        CheckLinkCableAttackFacing();
        // Keep unused engine NPC slots out of the form-six aura range.
        foreach (NPC npc in GameMain.npc) npc.position = new Vector2(3000f);
        // Psychic also needs a live enemy on screen (CanBeginPsychicAttack, checked
        // in PsychicAttackRuntimeTests) and fire a planned seeker route to one
        // (PrepareFireSeekerAttack), as electric needs a line to one
        // (PrepareLightningAttack). Stand all three in here so forms 0, 2 and 3 test
        // only the Link Cable and Heal Ball entry rule.
        MethodInfo psychicGate = typeof(Saria).GetMethod("CanBeginPsychicAttack", All);
        MethodInfo fireGate = typeof(Saria).GetMethod("PrepareFireSeekerAttack", All);
        MethodInfo lightningGate = typeof(Saria).GetMethod("PrepareLightningAttack", All);
        Func<Saria, bool> attackReady = _ => true;
        HookEndpointManager.Add(psychicGate, attackReady);
        HookEndpointManager.Add(fireGate, attackReady);
        HookEndpointManager.Add(lightningGate, attackReady);
        try
        {
            foreach (bool linked in new[] { false, true })
            foreach (bool held in new[] { true, false })
            foreach (int form in new[] { 0, 1, 2, 3, 4, 5, 6 })
            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient, NetmodeID.Server })
            foreach (bool observer in new[] { false, true })
            {
                var owner = NewOwner();
                owner.LinkCable = linked;
                owner.Player.inventory[0].type = held ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
                owner.Player.statLife = owner.Player.statLifeMax2;
                var saria = NewSaria();
                GameMain.netMode = mode;
                GameMain.myPlayer = observer ? 1 : 0;
                bool authority = mode == NetmodeID.SinglePlayer || (mode == NetmodeID.MultiplayerClient && !observer);
                bool allowed = linked ? !held : held;
                saria.Projectile.SariaAI(form, 0, true, true, false, held, 0, 0, 0, true);
                Check(saria.Projectile.ai[0] == (authority && allowed ? 1f : 0f),
                    $"automatic start policy: link={linked}, healBall={held}, form={form}, mode={mode}, observer={observer}, state={saria.Projectile.ai[0]}");
                Check(saria.Projectile.netUpdate == (authority && allowed), "automatic start keeps existing owner synchronization");
                foreach (int restriction in new[] { 0, 1, 2, 3, 4 })
                {
                    saria.Projectile.ai[0] = 0f;
                    saria.Projectile.SariaAI(form, 0, true, restriction != 1, restriction == 2,
                        held, restriction == 0 ? 10 : 0, restriction == 3 ? 1 : 0, restriction == 4 ? 1 : 0, true);
                    Check(saria.Projectile.ai[0] == 0f, "cooldown, target, sleep, charging and eating restrictions still block automatic combat");
                }
            }
        }
        finally
        {
            HookEndpointManager.Remove(psychicGate, attackReady);
            HookEndpointManager.Remove(fireGate, attackReady);
            HookEndpointManager.Remove(lightningGate, attackReady);
        }
        GameMain.netMode = NetmodeID.SinglePlayer;
        GameMain.myPlayer = 0;
        var healerOwner = NewOwner();
        healerOwner.Player.statLife = 10;
        healerOwner.Player.statLifeMax2 = 100;
        var healer = NewSaria();
        healerOwner.Player.Center = healer.Projectile.Center;
        healer.Projectile.SariaAI(1, 0, true, false, false, true, 0, 0, 0, true);
        Check(healer.Projectile.ai[0] == 1, "the enemy attack gate does not block Sapphire's support healing");
        CheckLinkCableAttackEmission();
        CheckLinkCableContactDamage();
        foreach (NPC npc in GameMain.npc) npc.position = Vector2.Zero;
        Console.WriteLine("PASS: only new enemy attack entry is blocked with Link Cable and Heal Ball; support healing and owner authority remain intact.");
    }

    private static void CheckLinkCableAttackFacing()
    {
        foreach (bool linked in new[] { false, true })
        foreach (bool held in new[] { false, true })
        foreach (bool stationary in new[] { false, true })
        foreach (bool foundTarget in new[] { false, true })
        foreach (int phase in new[] { 0, 1, 2, 3, 4 })
        foreach (int targetDirection in new[] { -1, 1 })
        {
            var owner = NewOwner();
            owner.LinkCable = linked;
            owner.Player.velocity = stationary ? Vector2.Zero : new Vector2(6f, 0f);
            owner.Player.inventory[0].type = held ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
            var saria = NewSaria();
            saria.Projectile.spriteDirection = -targetDirection;
            saria.Projectile.ai[0] = phase;
            Call(saria, "BeginAttackSequence");
            Vector2 target = saria.Projectile.Center + new Vector2(targetDirection * 150f, 0f);
            Call(saria, "UpdateAttackFacing", owner, stationary, held, foundTarget, target);
            bool expected = (stationary || linked && !held) && (held || linked)
                && foundTarget && (phase == 1 || phase == 2);
            Check(saria.Projectile.spriteDirection == (expected ? targetDirection : -targetDirection),
                $"attack facing: linked={linked}, healBall={held}, stationary={stationary}, target={foundTarget}, phase={phase}, direction={targetDirection}");
            Check(Get<int>(saria, "AttackFacingLockTimer") == (expected ? 90 : 0),
                "autonomous facing uses the existing attack lock duration");
        }

        var controls = NewOwner();
        foreach (int direction in new[] { -1, 1 })
        {
            var saria = NewSaria();
            saria.Projectile.ai[0] = 2;
            saria.Projectile.spriteDirection = direction;
            Call(saria, "BeginAttackSequence");
            Call(saria, "UpdateAttackFacing", controls, false, false, true,
                saria.Projectile.Center + Vector2.UnitX * direction * 150f);
            Call(saria, "TrySetSariaDirection", -direction);
            Check(saria.Projectile.spriteDirection == direction,
                "an autonomous attack already facing its target locks against movement turning it away");
        }

        foreach (string restriction in new[] { "Sleep", "IsPlayerAsleep", "Sneezing", "Eating", "ChannelState", "TransformTimer", "SariaTalking", "_linkCableManual" })
        {
            var saria = NewSaria();
            saria.Projectile.ai[0] = 2;
            saria.Projectile.spriteDirection = -1;
            Call(saria, "BeginAttackSequence");
            if (restriction == "Eating" || restriction == "ChannelState" || restriction == "TransformTimer") Set(saria, restriction, 1);
            else Set(saria, restriction, true);
            if (restriction == "_linkCableManual") Set(saria, "_linkCableLastInput", -Vector2.UnitX);
            Call(saria, "UpdateAttackFacing", controls, false, false, true, saria.Projectile.Center + Vector2.UnitX * 150f);
            Check(saria.Projectile.spriteDirection == -1 && Get<int>(saria, "AttackFacingLockTimer") == 0,
                $"autonomous attack facing respects {restriction}");
        }

        var delayed = NewSaria();
        delayed.Projectile.ai[0] = 2;
        Call(delayed, "BeginAttackSequence");
        Set(delayed, "UniversalDirectionFlipCooldownTimer", 1);
        Vector2 leftTarget = delayed.Projectile.Center - Vector2.UnitX * 150f;
        Call(delayed, "UpdateAttackFacing", controls, false, false, true, leftTarget);
        Check(delayed.Projectile.spriteDirection == 1, "attack facing respects the existing flip cooldown");
        Call(delayed, "TickUniversalDirectionFlipCooldown");
        Call(delayed, "UpdateAttackFacing", controls, false, false, true, leftTarget);
        Check(delayed.Projectile.spriteDirection == -1, "autonomous attack retries facing after the cooldown");
        Call(delayed, "TrySetSariaDirection", 1);
        Check(delayed.Projectile.spriteDirection == -1, "movement cannot override a locked attack facing");
        Call(delayed, "UpdateAttackFacing", controls, false, false, false, leftTarget);
        Check(Get<int>(delayed, "AttackFacingLockTimer") == 0, "losing the target releases the attack facing lock");
        Console.WriteLine("PASS: autonomous Link Cable faces enemies on both sides while the player is still or moving; ordinary facing, state locks and flip cooldown remain intact.");
    }

    private static void CheckLinkCableContactDamage()
    {
        foreach (bool linked in new[] { false, true })
        foreach (bool held in new[] { false, true })
        {
            var owner = NewOwner();
            owner.LinkCable = linked;
            owner.Player.inventory[0].type = held ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
            var saria = NewSaria();
            var target = new NPC { whoAmI = 0, active = true, life = 100, lifeMax = 100,
                damage = 10, position = saria.Projectile.Center, width = 16, height = 16 };
            GameMain.npc[0] = target;
            // Saria's touch rule lives in CanHitNPC (MinionContactDamage is only read
            // for pets); it caches its enemy search once per tick.
            Check(saria.CanHitNPC(target) == true, "holding the Heal Ball while linked must not block contact with a valid enemy");
            target.friendly = true;
            Check(saria.CanHitNPC(target) == false, "normal friendly NPC contact exclusions remain intact");
            target.friendly = false;
            saria.Sleep = true;
            typeof(GameMain).GetField("_gameUpdateCount", All).SetValue(null, (uint)GameMain.GameUpdateCount + 1);
            Check(saria.CanHitNPC(target) == false, "sleep still blocks contact damage when automatic combat is allowed");
        }
        GameMain.npc[0] = new NPC();
    }

    private static void CheckLinkCableAttackEmission()
    {
        var ids = new Dictionary<string, int>();
        foreach (string name in new[] { "IceBarrier", "IceBarrierDummy", "IceImbuedWaterBall",
            "RubyPsychicSeeker", "Locator", "Locator2", "SariaLightningStrike", "Shadowmelt", "RupeeXNeutral", "RupeeXNeutral2", "RupeeXNeutral3" })
        {
            Type type = Array.Find(typeof(Saria).Assembly.GetTypes(), t => t.Name == name);
            var content = (ModProjectile)Activator.CreateInstance(type);
            int id = 500 + ids.Count;
            ids[name] = id;
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(content, new Projectile { type = id });
            typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1").MakeGenericType(type)
                .GetProperty("Instance", All).SetValue(null, content);
        }
        var healBuff = new SariaMod.Buffs.HealpulseBuff();
        typeof(ModBuff).GetProperty("Type", All).SetValue(healBuff, 310);
        Register(healBuff);
        var emeraldBuff = new SariaMod.Buffs.EmeraldBuff();
        typeof(ModBuff).GetProperty("Type", All).SetValue(emeraldBuff, 311);
        Register(emeraldBuff);
        var emitted = new List<int>();
        MethodInfo vectorSpawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        MethodInfo scalarSpawn = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(float), typeof(float), typeof(float), typeof(float), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> vectorRecord =
            (source, p, v, type, damage, kb, owner, ai0, ai1) => { emitted.Add(type); return 900; };
        Func<IEntitySource, float, float, float, float, int, int, float, int, float, float, int> scalarRecord =
            (source, x, y, vx, vy, type, damage, kb, owner, ai0, ai1) => { emitted.Add(type); return 900; };
        MethodInfo attachmentSpawn = typeof(Saria).Assembly.GetType("SariaMod.Items.Strange.SariaAttackAttachment")
            .GetMethod("SpawnFollowingProjectile", All);
        Func<Projectile, Vector2, Vector2, int, int, float, int, int, int, float, float, int> attachmentRecord =
            (parent, p, v, type, damage, kb, owner, first, last, ai0, ai1) => { emitted.Add(type); return GameMain.maxProjectiles + 1; };
        MethodInfo sound = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        VisualSound silent = (in SoundStyle style, Vector2? position) => default(SlotId);
        // Psychic casts, fire seekers and lightning aim at a real enemy (checked in their own
        // tests); here they only record that the started attack reached its shot.
        // Lightning has two such frames: the line at 44 and the strike at 50.
        MethodInfo psychicCast = typeof(Saria).GetMethod("BeginPsychicAttack", All);
        MethodInfo fireShot = typeof(Saria).GetMethod("TryFireRubySeeker", All);
        MethodInfo lightning = typeof(Saria).GetMethod("LaunchLightning", All);
        MethodInfo lightningStrike = typeof(Saria).GetMethod("StrikeLightning", All);
        Action<Saria> psychicRecord = _ => emitted.Add(ModContent.ProjectileType<Psychic>());
        Func<Saria, bool> fireRecord = _ => { emitted.Add(ids["RubyPsychicSeeker"]); return true; };
        Action<Saria> lightningRecord = _ => emitted.Add(ids["SariaLightningStrike"]);
        HookEndpointManager.Add(vectorSpawn, vectorRecord);
        HookEndpointManager.Add(scalarSpawn, scalarRecord);
        HookEndpointManager.Add(attachmentSpawn, attachmentRecord);
        HookEndpointManager.Add(sound, silent);
        HookEndpointManager.Add(psychicCast, psychicRecord);
        HookEndpointManager.Add(fireShot, fireRecord);
        HookEndpointManager.Add(lightning, lightningRecord);
        HookEndpointManager.Add(lightningStrike, lightningRecord);
        try
        {
            foreach (bool linked in new[] { false, true })
            foreach (bool held in new[] { false, true })
            foreach (var attack in new (int form, int frame)[] { (0, 47), (1, 44), (2, 47), (3, 43), (3, 49), (4, 43), (6, 49) })
            {
                var owner = NewOwner();
                owner.LinkCable = linked;
                owner.Player.inventory[0].type = held ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
                // Isolate the offensive Sapphire shot from its support barrier.
                owner.Player.ownedProjectileCounts[ids["IceBarrier"]] = 1;
                var saria = NewSaria();
                GameMain.projectile[0] = saria.Projectile;
                saria.Projectile.whoAmI = 0;
                saria.Projectile.ai[0] = 2;
                saria.Projectile.frame = attack.frame;
                emitted.Clear();
                saria.Projectile.SariaAttacks(attack.form, 0, 0, true, new Vector2(600f));
                // Sapphire's original held-item rule remains outside Link Cable.
                // Linked automatic shots must also finish with another item held.
                bool allowed = attack.form != 1 || held || linked;
                Check((emitted.Count > 0) == allowed,
                    $"shot emission: link={linked}, healBall={held}, form={attack.form}, frame={attack.frame + 1}, emitted={emitted.Count}");
                Check(saria.Projectile.frame == attack.frame + 1, "manual and previously started attacks keep their animation timing");
                saria.Projectile.frame = 56;
                saria.Projectile.SariaAttacks(attack.form, 0, 0, true, new Vector2(600f));
                Check(saria.Projectile.frame == 0 && saria.Projectile.ai[0] == 3, "a started sequence finishes normally");
                saria.Projectile.SariaAttacks(attack.form, 0, 0, true, new Vector2(600f));
                Check(saria.Projectile.ai[0] == 4, "the existing recovery timer still starts after a completed sequence");
            }
            var controls = NewOwner();
            var manual = NewSaria();
            GameMain.projectile[0] = manual.Projectile;
            manual.Projectile.ai[0] = 2;
            manual.Projectile.frame = 48;
            manual.Projectile.SariaAttacks(2, 0, 1, true, new Vector2(600f));
            Check(manual.CantAttackTimer == 200, "explicit charged release still runs while linked and holding Heal Ball");
            emitted.Clear();
            manual.Projectile.frame = 44;
            manual.Projectile.SariaAttacks(1, 0, 0, true, new Vector2(600f));
            Check(emitted.Contains(ids["IceBarrier"]) && emitted.Contains(ids["IceImbuedWaterBall"]),
                "a manually started Sapphire attack retains both its barrier and water ball while holding Heal Ball");
            CheckPendingLinkCableShotRelease();
        }
        finally
        {
            HookEndpointManager.Remove(vectorSpawn, vectorRecord);
            HookEndpointManager.Remove(scalarSpawn, scalarRecord);
            HookEndpointManager.Remove(attachmentSpawn, attachmentRecord);
            HookEndpointManager.Remove(sound, silent);
            HookEndpointManager.Remove(psychicCast, psychicRecord);
            HookEndpointManager.Remove(fireShot, fireRecord);
            HookEndpointManager.Remove(lightning, lightningRecord);
            HookEndpointManager.Remove(lightningStrike, lightningRecord);
            GameMain.projectile[0] = new Projectile();
        }
        Console.WriteLine("PASS: per-form started attack emissions, item switches, natural recovery, contact damage and explicit charged attacks.");
    }

    private static void CheckPendingLinkCableShotRelease()
    {
        int killed = 0;
        var packets = new List<(int identity, int owner)>();
        MethodInfo preKill = typeof(ProjectileLoader).GetMethod("PreKill", All);
        MethodInfo kill = typeof(ProjectileLoader).GetMethod("Kill", All);
        MethodInfo send = typeof(NetMessage).GetMethod("SendData", All);
        Func<Projectile, int, bool> preKillMod = (p, timeLeft) =>
        {
            bool result = p.ModProjectile.PreKill(timeLeft);
            Check(timeLeft >= 2 && result, "pending cancellation bypasses the offensive timed-expiration burst");
            return result;
        };
        Action<Projectile, int> killMod = (p, timeLeft) => { p.ModProjectile.Kill(timeLeft); killed++; };
        Action<int, int, int, NetworkText, int, float, float, float, int, int, int> capturePacket =
            (type, remote, ignore, text, number, number2, number3, number4, number5, number6, number7) =>
            { Check(type == MessageID.KillProjectile, "cancellation uses the normal Terraria removal packet"); packets.Add((number, (int)number2)); };
        // Run the installed Projectile.Kill. Dispatch only this fixture's real
        // mod hooks and capture the wire send, since no live world is loaded.
        HookEndpointManager.Add(preKill, preKillMod);
        HookEndpointManager.Add(kill, killMod);
        HookEndpointManager.Add(send, capturePacket);
        try
        {
            foreach (bool linked in new[] { false, true })
            foreach (bool held in new[] { false, true })
            foreach (bool released in new[] { false, true })
            foreach (bool observer in new[] { false, true })
            foreach (int frame in new[] { 45, 46, 47, 48, 49, 50, 51 })
            {
                var owner = NewOwner();
                owner.LinkCable = linked;
                owner.Player.inventory[0].type = held ? ModContent.ItemType<HealBall>() : ItemID.DirtBlock;
                var saria = NewSaria();
                saria.Projectile.frame = frame;
                var water = new IceImbuedWaterBall();
                var p = new Projectile { active = true, owner = 0, whoAmI = 10, identity = 27, timeLeft = 1, width = 88, height = 88 };
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(water, p);
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, water);
                var attachment = new SariaAttackAttachmentGlobalProjectile();
                Register(attachment);
                FieldInfo phase = typeof(SariaAttackAttachmentGlobalProjectile).GetField("phase", All);
                phase.SetValue(attachment, Enum.ToObject(phase.FieldType, 1));
                FieldInfo globals = typeof(Projectile).GetField("globalProjectiles", All);
                Type entryType = globals.FieldType.GetElementType();
                Array entries = Array.CreateInstance(entryType, 1);
                entries.SetValue(Activator.CreateInstance(entryType, All, null,
                    new object[] { (ushort)0, attachment }, null), 0);
                globals.SetValue(p, entries);
                Check(p.GetGlobalProjectile<SariaAttackAttachmentGlobalProjectile>() == attachment,
                    "pending-shot fixture registers the real native attachment instance");
                Set(water, "releaseCommitted", released);
                GameMain.projectile[10] = p;
                GameMain.netMode = NetmodeID.MultiplayerClient;
                GameMain.myPlayer = observer ? 1 : 0;
                killed = 0;
                packets.Clear();
                typeof(SariaResources).GetMethod("TryReleasePendingIceWaterBall", All)
                    .Invoke(null, new object[] { saria.Projectile, saria, 1, 0, true, new Vector2(600f) });
                Check(killed == 0, "holding Heal Ball must not kill a manually started or already pending water ball");
                Check(Get<bool>(water, "releaseCommitted") == (released || (!observer && frame == 51)),
                    "existing flight is preserved and eligible pending shots still release");
                Check(packets.Count == 0 && p.active, "held-item changes do not send removal packets for valid pending shots");
            }
        }
        finally
        {
            HookEndpointManager.Remove(preKill, preKillMod);
            HookEndpointManager.Remove(kill, killMod);
            HookEndpointManager.Remove(send, capturePacket);
            GameMain.projectile[10] = new Projectile();
            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
        }
    }
}
