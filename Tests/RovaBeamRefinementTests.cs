using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using SariaMod.Items.Ruby;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static void CheckCoreFirePulse(RovaBeam beam, List<Dust> flames)
    {
        var emit = typeof(RovaBeam).GetMethod("EmitCoreFirePulse", All);
        int before = flames.Count;
        Set(beam, "BeamEnding", false); Set(beam, "lastCoreFirePulse", 0);
        for (int age = 1; age <= 143; age++)
        {
            Set(beam, "BeamActiveTimer", age); emit.Invoke(beam, null); emit.Invoke(beam, null);
        }
        Check(flames.Count == before + 24, "the firing center shoots one full ring of twenty-four flames every 1.2 seconds without duplicates");
        var ring = flames.Skip(before).ToArray();
        for (int i = 0; i < ring.Length; i++)
            Check(Math.Abs(Vector2.Distance(ring[i].position, beam.Projectile.Center) - 42f) < 0.01f
                && Vector2.Dot(ring[i].velocity, ring[i].position - beam.Projectile.Center) > 0
                && ring[i].velocity.Length() >= 3.8f,
                "center ring flames shoot outward from the core edge");
        var angles = ring.Select(d => (d.position - beam.Projectile.Center).ToRotation()).OrderBy(a => a).ToArray();
        Check(angles.Zip(angles.Skip(1), (a, b) => b - a).All(gap => Math.Abs(gap - MathHelper.TwoPi / 24f) < 0.01f),
            "the ring is evenly spaced all the way around the core");
        Set(beam, "BeamActiveTimer", 144); emit.Invoke(beam, null);
        Check(flames.Count == before + 48, "the next ring follows 1.2 seconds later");
        Set(beam, "BeamEnding", true); Set(beam, "BeamActiveTimer", 216); emit.Invoke(beam, null);
        Check(flames.Count == before + 48, "the core stops its fire rings once the beam begins fading");
        Set(beam, "BeamEnding", false);
    }

    private static void CheckEmberExplosionVisuals()
    {
        Type smoke = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.EruptionSmokeVisuals");
        Type kind = typeof(RovaBeam).Assembly.GetType("SariaMod.Items.Ruby.EruptionSmokeKind");
        object NewSmoke(int count, bool independent)
        {
            object value = Activator.CreateInstance(smoke, new object[] { count });
            smoke.GetProperty("Independent", All).SetValue(value, independent);
            smoke.GetProperty("FadeStep", All).SetValue(value, independent ? 6 : 2);
            return value;
        }
        void Spawn(object value, int count)
        {
            for (int i = 0; i < count; i++) smoke.GetMethod("Spawn", All).Invoke(value,
                new object[] { new Vector2(800), Vector2.Zero, Enum.ToObject(kind, 0) });
        }
        IList Puffs(object value) => (IList)smoke.GetField("smokePuffs", All).GetValue(value);
        smoke.GetMethod("ResetGlobalState", All).Invoke(null, null);
        var first = NewSmoke(24, true); var second = NewSmoke(24, true); var normal = NewSmoke(512, false);
        Spawn(first, 24); object original = Puffs(first)[0]; Spawn(second, 24); Spawn(normal, 600); Spawn(first, 1);
        Check(Puffs(first).Count == 24 && Field<bool>(original, "Active") && Puffs(second).Count == 24,
            "ember explosion smoke cannot evict another eruption or replace its own existing particles when full");
        for (int i = 0; i < 43; i++)
        {
            smoke.GetMethod("Update", All).Invoke(first, null);
            smoke.GetMethod("Update", All).Invoke(normal, null);
        }
        Check(Puffs(first).Count == 0 && Puffs(normal).Count > 0 && Field<int>(Puffs(normal)[0], "Alpha") == 86,
            "ember explosion smoke fades naturally in forty-three ticks while ordinary eruption smoke keeps its original fade");
        smoke.GetMethod("Clear", All).Invoke(second, null); smoke.GetMethod("Clear", All).Invoke(normal, null);
        var limit = new EruptionProjectileLimitGlobal();
        var explosions = new List<Projectile>();
        for (int slot = 200; slot < 224; slot++)
        {
            var projectile = new Projectile { type = 804, owner = 0, whoAmI = slot, active = true };
            projectile.ai[0] = -2f; GameMain.projectile[slot] = projectile;
            limit.OnSpawn(projectile, new EntitySource_Misc("Rova refinement fixture")); explosions.Add(projectile);
        }
        Check(explosions.TrueForAll(p => p.active), "simultaneous ember explosions no longer kill older explosion projectiles");
        Check((bool)typeof(EruptionProjectileLimitGlobal).GetMethod("CanSpawn", All).Invoke(null, new object[] { 0, 804 }),
            "ember visual tails do not occupy the normal eruption projectile budget");
        foreach (var projectile in explosions) projectile.active = false;
        var dustBehavior = new RovaEmberExplosionDust();
        var dust = new Dust { active = true, alpha = 0, scale = 5f };
        for (int i = 0; i < 43; i++) dustBehavior.Update(dust);
        Check(!dust.active, "the ember explosion's accent dust also fades out within forty-three ticks");
    }
}
