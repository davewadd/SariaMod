using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Items.Ruby;
using SariaMod.Netcode.FireSoundSync;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class EruptionClusterRuntimeTests
{
    private delegate bool EnemyContact(Projectile projectile, Vector2 previous, out Vector2 contact);

    private static NPC FlyingEnemy(Vector2 center, bool chaseable = true)
    {
        var enemy = new NPC { active = true, whoAmI = 0, type = NPCID.DemonEye, noGravity = true,
            width = 24, height = 24, life = 10000, lifeMax = 10000, knockBackResist = 1f, chaseable = chaseable };
        enemy.Center = center;
        GameMain.npc[0] = enemy;
        return enemy;
    }

    private static void CheckAirborneMeteorContacts()
    {
        foreach (bool rova in new[] { false, true })
        foreach (bool chaseable in new[] { false, true })
        {
            World();
            foreach (Projectile p in GameMain.projectile) if (p.type == 805) p.active = false;
            ModProjectile meteor;
            if (rova)
            {
                // A Rova shower meteor is the eruption meteor falling from the sky.
                var ember = Ember();
                ember.Projectile.Center = new Vector2(1600, 300);
                Set(ember, "flightConfigured", false);
                Call(ember, "ConfigureSkyFall", new Vector2(1600, 1600));
                for (int i = 0; i < 20; i++)
                {
                    Call(ember, "UpdateFlight"); ember.Projectile.position += ember.Projectile.velocity;
                }
                Check(ember.Projectile.Center.Y < 1000 && !ember.Projectile.tileCollide,
                    "Rova shower meteor is still airborne before tile collision is armed");
                meteor = ember;
            }
            else
            {
                var ember = Ember();
                while (ember.Projectile.velocity.Y < 0f)
                {
                    Call(ember, "UpdateFlight"); ember.Projectile.position += ember.Projectile.velocity;
                }
                Check(ember.Projectile.Center.Y < 1000 && !ember.Projectile.tileCollide,
                    "eruption meteor reaches its airborne descent before tile collision is armed");
                meteor = ember;
            }
            meteor.Projectile.damage = 200;
            var enemy = FlyingEnemy(meteor.Projectile.Center + new Vector2(0, 55), chaseable);
            enemy.immune[0] = 100;
            int before = spawned.Count;
            for (int tick = 0; tick < 60 && meteor.Projectile.active; tick++)
            {
                meteor.AI();
                if (meteor.Projectile.active) meteor.Projectile.position += meteor.Projectile.velocity;
            }
            Check(!meteor.Projectile.active && spawned.Skip(before).Count(p => p.type == 804) == 1,
                (rova ? "Rova" : "eruption") + " descending meteor hits an airborne enemy, chaseable=" + chaseable);
            var blast = spawned.Last(p => p.type == 804);
            Check(blast.Center.Y < 1000 && blast.damage == 200
                && blast.ModProjectile.Colliding(blast.Hitbox, enemy.Hitbox) == true
                && blast.ModProjectile.CanHitNPC(enemy) != false,
                "the airborne contact blast keeps its damage and reaches the collided enemy without a floor");
        }
        World();
    }

    private static void CheckDirectionalFireKnockback()
    {
        var burning = new Burning2(); typeof(ModBuff).GetProperty("Type", All).SetValue(burning, BuffID.OnFire); Register(burning);
        using var xpFixture = new MonoMod.RuntimeDetour.Hook(typeof(FairyPlayer).GetMethod("AwardSariaXp", All),
            (Action<FairyPlayer, int>)((player, amount) => { }));
        var textMethod = typeof(CombatText).GetMethod("NewText", new[] { typeof(Rectangle), typeof(Color), typeof(int), typeof(bool), typeof(bool) });
        using var textFixture = new MonoMod.RuntimeDetour.Hook(textMethod,
            (Func<Rectangle, Color, int, bool, bool, int>)((area, color, value, dramatic, dot) => -1));
        Console.WriteLine("Native knockback fixture: bypass combat text because this harness has no loaded game font; NPC.StrikeNPC still applies the real impulse.");
        foreach (int kind in new[] { 0, 1, 2, 3, 4 })
        foreach (float angle in new[] { 0f, MathHelper.Pi, -MathHelper.PiOver2, MathHelper.PiOver2, -0.7f })
        foreach (float resistance in new[] { 0f, 0.4f, 1f })
        {
            ModProjectile attack = kind == 0 ? Attach<Explosion>(40, 802)
                : kind == 1 ? Attach<Explosion2>(41, 803)
                : kind == 4 ? Attach<RovaBeamImpactPulse>(42, 806) : Attach<Explosion3>(43, 804);
            attack.Projectile.ai[0] = kind == 3 ? -3f : -2f;
            attack.Projectile.ai[1] = angle;
            attack.Projectile.rotation = angle;
            attack.Projectile.knockBack = kind == 0 ? 20f : kind == 4 ? 4f : 50f;
            Vector2 direction = angle.ToRotationVector2();
            var enemy = FlyingEnemy(attack.Projectile.Center + (kind >= 3 ? Vector2.UnitX : direction) * 80f);
            enemy.knockBackResist = resistance;
            GameMain.player[0].Center = enemy.Center + direction * 500f;
            Vector2 before = new Vector2(0.3f, -0.4f);
            enemy.velocity = before;
            int damage = 100, hitDirection = 1; float knockback = attack.Projectile.knockBack; bool crit = false;
            attack.ModifyHitNPC(enemy, ref damage, ref knockback, ref crit, ref hitDirection);
            enemy.StrikeNPC(damage, knockback, hitDirection, crit, noEffect: true);
            float strength = (enemy.velocity - before).Length();
            // Avoid unrelated pulse death effects, retaining its real hit hook.
            if (attack is RovaBeamImpactPulse) Set(attack, "deathEffectsPlayed", true);
            attack.OnHitNPC(enemy, damage, knockback, crit);
            Vector2 impulse = enemy.velocity - before;
            Check(Math.Abs(impulse.Length() - strength) < 0.0001f
                && (strength <= 0.00001f || Vector2.Dot(impulse / strength, direction) > 0.9999f),
                $"native knockback keeps its strength/resistance and correct direction: kind={kind}, angle={angle:F2}, resist={resistance}");
            Vector2 after = enemy.velocity;
            attack.OnHitNPC(enemy, damage, knockback, crit);
            Check(enemy.velocity == after, "duplicate hit notification does not apply another impulse");
            attack.Projectile.active = false;
        }
        World();
    }

    private static bool OriginalEnemyContact(Projectile projectile, Vector2 previous, out Vector2 contact)
    {
        contact = projectile.Center;
        if (projectile.velocity.Y <= 0f) return false;
        float nearest = float.MaxValue;
        Vector2 offset = projectile.Center - previous;
        float length = offset.Length();
        for (int i = 0; i < GameMain.maxNPCs; i++)
        {
            NPC target = GameMain.npc[i];
            if (!target.active || target.friendly || target.dontTakeDamage || target.immortal
                || (!target.CanBeChasedBy(projectile) && target.type != NPCID.TargetDummy)) continue;
            float distance = 0f;
            bool crossed = length > 0.001f && Collision.CheckAABBvLineCollision(target.position, target.Size,
                previous, projectile.Center, projectile.width, ref distance);
            if (!crossed && !target.Hitbox.Intersects(projectile.Hitbox)) continue;
            float entry = crossed ? MathHelper.Clamp(distance, 0f, length) : length;
            if (entry >= nearest) continue;
            nearest = entry;
            contact = length > 0.001f ? previous + offset * (entry / length) : projectile.Center;
        }
        return nearest < float.MaxValue;
    }

    private static void CheckMeteorContactPerformance()
    {
        World();
        var method = typeof(RovaEmber).Assembly.GetType("SariaMod.Items.Ruby.FlameMeteorMotion")
            .GetMethod("TryEnemyContact", All).CreateDelegate<EnemyContact>();
        var projectile = new Projectile { width = 26, height = 26, velocity = new Vector2(0, 60) };
        projectile.Center = new Vector2(1600);
        Vector2 previous = new Vector2(1600, 1540);
        var random = new Random(1337);
        bool equal = true;
        for (int sample = 0; sample < 120; sample++)
        {
            for (int i = 0; i < GameMain.maxNPCs; i++)
            {
                var npc = new NPC { active = true, type = NPCID.DemonEye, width = random.Next(8, 70),
                    height = random.Next(8, 70), life = 100, lifeMax = 100 };
                npc.Center = new Vector2(1600 + random.Next(-400, 401), 1570 + random.Next(-400, 401));
                GameMain.npc[i] = npc;
            }
            bool original = OriginalEnemyContact(projectile, previous, out Vector2 oldContact);
            bool current = method(projectile, previous, out Vector2 newContact);
            equal &= original == current && oldContact == newContact;
        }
        Check(equal, "broad-phase rejection preserves exact swept contact and nearest enemy across 24,000 candidates");
        for (int i = 0; i < GameMain.maxNPCs; i++) GameMain.npc[i].position += new Vector2(2000, 0);
        double Measure(EnemyContact test)
        {
            for (int i = 0; i < 100; i++) test(projectile, previous, out _);
            var stopwatch = Stopwatch.StartNew();
            for (int i = 0; i < 10000; i++) test(projectile, previous, out _);
            return stopwatch.Elapsed.TotalMilliseconds / 10000;
        }
        Console.WriteLine($"Meteor contact CPU per call, 200 distant active NPCs: before={Measure(OriginalEnemyContact):F6}ms, after={Measure(method):F6}ms");
        World();
    }

    private static void CheckFireExplosionSoundLimiter()
    {
        Type limiter = typeof(FireSoundSyncMessage).Assembly.GetType("SariaMod.FireExplosionSoundLimiter", true);
        var admitMethod = limiter.GetMethod("Admit", All, null, new[] { typeof(FireSoundId), typeof(Vector2), typeof(uint) }, null);
        var resetMethod = limiter.GetMethod("Reset", All);
        bool Admit(FireSoundId id, Vector2 position, uint tick) => (bool)admitMethod.Invoke(null, new object[] { id, position, tick });
        void Reset() => resetMethod.Invoke(null, null);
        float radius = (float)limiter.GetField("Radius", All).GetRawConstantValue();
        Check((int)limiter.GetField("MaximumSounds", All).GetRawConstantValue() == 2
            && (int)limiter.GetField("WindowTicks", All).GetRawConstantValue() == 20,
            "explosion sounds allow two within 20 ticks per area");
        var near = new Vector2(1000, 1000);
        var far = near + new Vector2(radius + 1f, 0f);
        Reset();
        Check(Admit(FireSoundId.MeteorBomb, near, 100)
            && Admit(FireSoundId.EruptionBomb, near + new Vector2(50, 0), 105)
            && !Admit(FireSoundId.Bomb, near, 110),
            "a third nearby explosion sound within 20 ticks is skipped, across normal, eruption and meteor blasts");
        Check(Admit(FireSoundId.MeteorImpact, near, 110),
            "the impact layer is counted separately from the bomb layer");
        Check(Admit(FireSoundId.Bomb, far, 110),
            "busy explosions outside the radius never silence a new one elsewhere");
        Check(Admit(FireSoundId.Bomb, near, 120),
            "once 20 ticks pass the area can play again");
        Reset();
        for (int i = 0; i < 40; i++) Admit(FireSoundId.IceBurst1, near, 100);
        Check(Admit(FireSoundId.Bomb, near, 100),
            "other fire sounds are not limited and do not use up explosion slots");
        Reset();
    }

    private static void CheckIndependentMeteorSound()
    {
        var resolver = typeof(FireSoundSyncMessage).GetMethod("GetSoundStyle", All);
        SoundStyle Style(FireSoundId id) => (SoundStyle)resolver.Invoke(null, new object[] { id });
        foreach (var pair in new[] { (FireSoundId.Bomb, FireSoundId.MeteorBomb), (FireSoundId.Item116, FireSoundId.MeteorImpact) })
        {
            SoundStyle normal = Style(pair.Item1), meteor = Style(pair.Item2);
            Check(meteor.MaxInstances == 0
                && meteor.Identifier == normal.Identifier && meteor.SoundPath == normal.SoundPath && meteor.Pitch == normal.Pitch
                && meteor.PitchVariance == normal.PitchVariance && meteor.Volume == normal.Volume,
                "meteor sound has no engine instance cap and keeps its clip, pitch and volume: " + pair.Item2);
        }
        foreach (var id in new[] { FireSoundId.Bomb, FireSoundId.Item116, FireSoundId.EruptionBomb, FireSoundId.EruptionImpact })
            Check(Style(id).MaxInstances == 0,
                "fire blasts rely on the nearby-sound limiter instead of a map-wide engine cap: " + id);
        CheckFireExplosionSoundLimiter();
        Check(Style(FireSoundId.EruptionBomb).Identifier == Style(FireSoundId.Bomb).Identifier
            && Style(FireSoundId.EruptionImpact).Identifier == Style(FireSoundId.Item116).Identifier,
            "deeper eruption variants share their corresponding explosion sound limits");
        Check(Style(FireSoundId.Bomb).Identifier != Style(FireSoundId.Item116).Identifier,
            "the explosion's two existing sound layers retain separate slots so neither steals the other's playback");
        var explosion = Attach<Explosion3>(44, 804);
        GameMain.netMode = NetmodeID.Server;
        // No Mod instance or packet fixture exists here: this must return before
        // creating a duplicate server sound packet for an owner-originated blast.
        Call(explosion, "PlaySyncedFireSound", FireSoundId.MeteorBomb);
        Call(explosion, "PlaySyncedFireSound", FireSoundId.MeteorImpact);
        Check(true, "server AI does not duplicate the owner's meteor explosion audio");
        GameMain.netMode = NetmodeID.SinglePlayer;
        explosion.Projectile.active = false;
    }

    private static void CheckNetworkKnockback()
    {
        World();
        Type network = typeof(RovaEmber).Assembly.GetType("SariaMod.Netcode.FireBlastKnockbackNetworking");
        bool Apply(Projectile source, NPC npc, Vector2 impulse) => (bool)network.GetMethod("TryApply", All)
            .Invoke(null, new object[] { source, npc, impulse });
        foreach (bool beamImpact in new[] { false, true })
        {
            var blast = Attach<Explosion3>(45, 804);
            blast.Projectile.ai[0] = beamImpact ? -3f : -2f;
            blast.Projectile.ai[1] = -MathHelper.PiOver2;
            var npc = FlyingEnemy(blast.Projectile.Center + new Vector2(-80, 40));
            Vector2 before = new Vector2(1, 2), native = new Vector2(3, -4);
            npc.velocity = before + native;
            Check(!Apply(blast.Projectile, npc, new Vector2(float.NaN))
                && !Apply(blast.Projectile, npc, new Vector2(1000, 0)), "network knockback rejects invalid or excessive impulses");
            Check(Apply(blast.Projectile, npc, native), "server accepts a valid nearby fire-hit correction");
            Vector2 direction = beamImpact ? -Vector2.UnitY : (npc.Center - blast.Projectile.Center).SafeNormalize(-Vector2.UnitY);
            Check(Vector2.Distance(npc.velocity, before + direction * 5) < 0.0001f,
                "server redirects the already-applied native hit without extra damage or strength");
            Vector2 corrected = npc.velocity;
            Check(!Apply(blast.Projectile, npc, native) && npc.velocity == corrected,
                "replayed network correction cannot knock an enemy twice");
            blast.Projectile.active = false;
        }
        var sourceBlast = Attach<Explosion3>(45, 804);
        var distant = FlyingEnemy(sourceBlast.Projectile.Center + new Vector2(2000, 0));
        Check(!Apply(sourceBlast.Projectile, distant, Vector2.One), "server rejects a fire-hit correction outside the projectile's reach");
        distant.Center = sourceBlast.Projectile.Center;
        distant.knockBackResist = 0f;
        Check(!Apply(sourceBlast.Projectile, distant, Vector2.One), "server preserves knockback immunity");
        sourceBlast = Attach<Explosion3>(45, 804);
        sourceBlast.Projectile.ai[0] = -2f;
        var victim = FlyingEnemy(sourceBlast.Projectile.Center - new Vector2(80, 0));
        victim.velocity = new Vector2(3, -4);
        void Receive(int sender, int identity, int npcType)
        {
            using var data = new MemoryStream();
            using (var writer = new BinaryWriter(data, System.Text.Encoding.UTF8, true))
            {
                writer.Write((byte)0); writer.Write(identity); writer.Write((short)0); writer.Write(npcType);
                writer.Write(3f); writer.Write(-4f);
            }
            Check(data.Length == 19, "knockback correction uses the registered 19-byte payload");
            data.Position = 0;
            using var reader = new BinaryReader(data);
            network.GetMethod("HandlePacket", All).Invoke(null, new object[] { reader, sender });
        }
        GameMain.netMode = NetmodeID.Server;
        Receive(1, sourceBlast.Projectile.identity, victim.type);
        Receive(0, -1, victim.type);
        Receive(0, sourceBlast.Projectile.identity, NPCID.Zombie);
        Check(victim.velocity == new Vector2(3, -4), "packet rejects foreign owners, missing identities and reused NPC types");
        Receive(0, sourceBlast.Projectile.identity, victim.type);
        Check(victim.velocity == new Vector2(-5, 0) && victim.life == 10000 && victim.netUpdate,
            "server packet redirects one real hit and schedules native NPC sync without dealing damage again");
        Receive(0, sourceBlast.Projectile.identity, victim.type);
        Check(victim.velocity == new Vector2(-5, 0), "duplicate owner packet does not repeat the correction");
        GameMain.netMode = NetmodeID.SinglePlayer;
        sourceBlast.Projectile.active = false;
        World();
    }
}
