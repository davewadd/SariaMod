using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using SariaMod;
using SariaMod.Items.Amber;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static void SapphireColdStatusCoverage()
    {
        Type policy = typeof(FairyGlobalNPC).Assembly.GetType("SariaMod.Items.Sapphire.SapphireColdStatus", true);
        var isCold = (Func<Projectile, bool>)policy.GetMethod("IsIceAttack", All).CreateDelegate(typeof(Func<Projectile, bool>));
        var preserves = (Func<Projectile, bool>)policy.GetMethod("PreservesHardFreeze", All).CreateDelegate(typeof(Func<Projectile, bool>));
        var starts = (Func<Projectile, NPC, bool>)policy.GetMethod("CanStartHardFreeze", All).CreateDelegate(typeof(Func<Projectile, NPC, bool>));
        var freezesDeath = (Func<Projectile, bool>)policy.GetMethod("FreezesOnDeath", All).CreateDelegate(typeof(Func<Projectile, bool>));
        var apply = (Action<Projectile, NPC>)policy.GetMethod("ApplyFromProjectileHit", All).CreateDelegate(typeof(Action<Projectile, NPC>));
        Type holder = typeof(ModContent).Assembly.GetType("Terraria.ModLoader.ContentInstance`1", true).MakeGenericType(typeof(FairyPlayer));
        PropertyInfo instance = holder.GetProperty("Instance", All);
        object oldInstance = instance.GetValue(null);
        Player[] oldPlayers = GameMain.player;
        int oldPlayerIndex = GameMain.myPlayer;
        using var fixture = new ThermalFixture();
        try
        {
            FairyPlayer upgrades = Fake<FairyPlayer>();
            Player player = Fake<Player>();
            player.active = true;
            player.whoAmI = 0;
            // Installed TryGetModPlayer reads the prototype Index and this array.
            instance.SetValue(null, upgrades);
            typeof(Player).GetField("modPlayers", All).SetValue(player, new ModPlayer[] { upgrades });
            GameMain.player = new Player[GameMain.maxPlayers + 1];
            GameMain.player[0] = player;
            GameMain.myPlayer = 0;
            Check(player.TryGetModPlayer(out FairyPlayer found) && ReferenceEquals(found, upgrades),
                "cold-policy fixture uses the installed player mod lookup");

            NPC target = fixture.Spawn();
            Projectile iceBall = ColdPolicyProjectile(typeof(IceImbuedWaterBall));
            Check(freezesDeath(iceBall) && !starts(iceBall, target),
                "ice Water Ball leaves frozen corpses without hard-freezing survivors");
            Check(!freezesDeath(ColdPolicyProjectile(typeof(WaterBall))),
                "ordinary Water Ball retains normal deaths");
            Projectile burst = ColdPolicyProjectile(typeof(IceBurst));
            Check(!starts(burst, target), "Ice Burst without Water upgrade 1 remains chilled-only");
            upgrades.SariaUpgrade1 = upgrades.SariaUpgrade4 = upgrades.SariaUpgrade10 = true;
            Check(!starts(burst, target), "unrelated form upgrades do not enable Ice Burst freeze");
            upgrades.SariaUpgrade7 = true;
            Check(starts(burst, target), "saved upgrade slot 7 enables Ice Burst hard freeze");
            // The server applies the same player snapshot used for joining and
            // buying upgrades. Its freeze policy must agree with the owner.
            MethodInfo progression = typeof(FairyPlayer).GetMethod("ApplySariaProgressionSnapshot", All);
            progression.Invoke(upgrades, new object[] { 3, 100, 1, false, true, true, false, false, null });
            Check(upgrades.SariaUpgrade7 && upgrades.SariaUpgrade9 && starts(burst, target),
                "received water upgrades enable the server's Ice Burst policy and freeze bubbles");
            target.boss = true;
            Check(!starts(burst, target), "upgraded Ice Burst still cannot hard-freeze a boss");
            target.boss = false;
            burst.owner = Main.maxPlayers;
            Check(!starts(burst, target), "unowned Ice Burst cannot borrow the local player's upgrade");
            burst.owner = -1;
            Check(!starts(burst, target), "negative Ice Burst owner is rejected");
            burst.owner = 0;
            player.active = false;
            Check(!starts(burst, target), "inactive owners cannot authorize upgraded hard freeze");
            player.active = true;

            Projectile wave = ColdPolicyProjectile(typeof(ColdWaveHitBox));
            wave.timeLeft = 200;
            Check(starts(wave, target), "Cold Wave keeps its existing first-phase hard freeze");
            wave.timeLeft = 199;
            Check(!starts(wave, target), "late Cold Wave hits remain chilled-only");
            Check(starts(ColdPolicyProjectile(typeof(HealBubble)), target), "healing bubbles keep their non-boss hard freeze");
            Check(starts(ColdPolicyProjectile(typeof(IceBarrier)), target), "Ice Barrier keeps its non-boss hard freeze");

            var sources = new List<Projectile>();
            foreach (Type type in new[] { typeof(Bubble), typeof(Bubble2), typeof(ColdWaveCenter),
                typeof(ColdWaveHitBox), typeof(IceBurst), typeof(IceImbuedWaterBall), typeof(IceBarrier), typeof(HealBubble), typeof(ReturnBallDusk) })
                sources.Add(ColdPolicyProjectile(type));
            Projectile waterSaria = ColdPolicyProjectile(typeof(global::SariaMod.Items.Strange.Saria));
            ((global::SariaMod.Items.Strange.Saria)waterSaria.ModProjectile).Transform = 1;
            Check(!starts(waterSaria, target) && freezesDeath(waterSaria),
                "Saria water-form contact freezes only on a killing blow");
            apply(waterSaria, target);
            Check(!target.HasBuff(fixture.Frozen)
                && global::SariaMod.Gores.FrozenNPCVisualManager.HasChilledGoreEffect(target.whoAmI),
                "surviving Saria water-form contact applies chilled without EnemyFrozen");
            ((global::SariaMod.Items.Strange.Saria)waterSaria.ModProjectile).Transform = 0;
            Check(!starts(waterSaria, target), "Saria other forms retain their existing contact status");
            ((global::SariaMod.Items.Strange.Saria)waterSaria.ModProjectile).Transform = 1;
            sources.Add(waterSaria);

            bool testFilePresent = typeof(FairyGlobalNPC).Assembly.GetType("SariaMod.TestItemRecipes") != null;
            Projectile javelin = ColdPolicyProjectile(null);
            javelin.type = ProjectileID.JavelinFriendly;
            Check(isCold(javelin) == testFilePresent && starts(javelin, target) == testFilePresent
                && preserves(javelin) == testFilePresent,
                "all temporary Javelin cold behavior exists exactly when TestItemRecipes is compiled");
            target.boss = true;
            Check(!starts(javelin, target), "test Javelin cannot hard-freeze bosses");
            target.boss = false;
            if (testFilePresent) sources.Add(javelin);

            foreach (Projectile source in sources)
            {
                target = fixture.Spawn();
                target.AddBuff(fixture.Frozen, 900, quiet: true);
                string label = source.ModProjectile?.GetType().Name ?? "test Javelin";
                Check(isCold(source) && preserves(source), label + " shares cold application and preservation classification");
                Check(new FrozenCorpseNPC().CanBeHitByProjectile(source) == false, label + " cannot hit icy remains");
                int before = thermalShatters;
                apply(source, target);
                target.GetGlobalNPC<FairyGlobalNPC>().OnHitByProjectile(target, source, 1, 0f, false);
                Check(target.HasBuff(fixture.Frozen) && thermalShatters == before,
                    label + " retains EnemyFrozen through before-hit application and after-hit handling");
            }

            foreach (Type type in new[] { typeof(WaterBarrier), typeof(WaterBarrier3) })
            {
                Projectile pulse = ColdPolicyProjectile(type);
                target = fixture.Spawn();
                target.AddBuff(fixture.Frozen, 900, true);
                int shattersBefore = thermalShatters;
                apply(pulse, target);
                target.GetGlobalNPC<FairyGlobalNPC>().OnHitByProjectile(target, pulse, 25, 0, false);
                Check(target.HasBuff(fixture.Frozen) && thermalShatters == shattersBefore,
                    type.Name + " preserves living enemies' freeze through the full hit callbacks");
                Check(preserves(pulse) && !isCold(pulse) && !starts(pulse, target) && !freezesDeath(pulse),
                    type.Name + " preserves freeze without becoming an ice or freezing attack");
                Check(new FrozenCorpseNPC().CanBeHitByProjectile(pulse) == false,
                    type.Name + " cannot hit frozen remains");
                Check(new FairyProjectile().CanHitNPC(pulse, target) == null,
                    type.Name + " keeps normal hit eligibility against living frozen enemies");
            }

            Projectile ordinary = ColdPolicyProjectile(null);
            Check(new FrozenCorpseNPC().CanBeHitByProjectile(ordinary) == null, "ordinary attacks can still break icy remains");
            Check(!isCold(ordinary) && !preserves(ordinary), "ordinary damage remains outside cold preservation");
            int beforeOrdinary = thermalShatters;
            target.GetGlobalNPC<FairyGlobalNPC>().OnHitByProjectile(target, ordinary, 1, 0f, false);
            Check(!target.HasBuff(fixture.Frozen) && thermalShatters == beforeOrdinary + 1,
                "ordinary damage still removes EnemyFrozen and emits the existing shatter");
            Console.WriteLine("PASS: Water upgrade 1 gating, " + sources.Count +
                " cold-source hit preservation paths, boss exclusion, and removable Javelin behavior (test file=" + testFilePresent + ").");
        }
        finally
        {
            GameMain.player = oldPlayers;
            GameMain.myPlayer = oldPlayerIndex;
            instance.SetValue(null, oldInstance);
        }
    }

    private static Projectile ColdPolicyProjectile(Type type)
    {
        Projectile projectile = Fake<Projectile>();
        projectile.owner = 0;
        projectile.type = ProjectileID.WoodenArrowFriendly;
        projectile.damage = 1;
        projectile.timeLeft = 300;
        projectile.active = true;
        projectile.ai = new float[2];
        if (type != null)
        {
            var mod = (ModProjectile)FormatterServices.GetUninitializedObject(type);
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(mod, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, mod);
        }
        return projectile;
    }
}
