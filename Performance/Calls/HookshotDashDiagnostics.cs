using SariaMod.Items.Bands;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    // Probe for the Hookshot/Longshot dash hitbox (Items/Bands/BaseHookshotDashHitbox.cs).
    // Recording 20261030-140050 showed single dash-hitbox updates of 14 to 22 ms
    // with almost nothing inside its named timings. This measures its native
    // damage pass (eligibility checks, strikes, hit sounds/text, deaths, loot
    // and every mod's hit hooks) and counts the hits and kills it makes.
    // Hits are read from the hitbox's own local immunity timers, so gameplay
    // code is untouched. Only runs while the profiler is enabled.
    public sealed class HookshotDashDiagnostics : ModSystem
    {
        private static readonly int[] immunityBefore = new int[Main.maxNPCs + 1];
        private static readonly bool[] activeBefore = new bool[Main.maxNPCs + 1];

        public override void Load() => On.Terraria.Projectile.Damage += MeasureDamage;
        public override void Unload() => On.Terraria.Projectile.Damage -= MeasureDamage;

        private static void MeasureDamage(On.Terraria.Projectile.orig_Damage orig, Projectile projectile)
        {
            if (!PerformanceProfiler.Enabled || projectile.ModProjectile is not BaseHookshotDashHitbox)
            {
                orig(projectile);
                return;
            }
            int count = System.Math.Min(Main.maxNPCs, projectile.localNPCImmunity.Length);
            for (int i = 0; i < count; i++)
            {
                immunityBefore[i] = projectile.localNPCImmunity[i];
                activeBefore[i] = Main.npc[i].active;
            }
            using (PerformanceProfiler.Measure(PerformanceCategory.HookshotDashDamage))
                orig(projectile);
            int hits = 0, kills = 0;
            for (int i = 0; i < count; i++)
            {
                if (projectile.localNPCImmunity[i] <= immunityBefore[i]) continue;
                hits++;
                if (activeBefore[i] && (!Main.npc[i].active || Main.npc[i].life <= 0)) kills++;
            }
            if (hits > 0) PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotDashHits, hits);
            if (kills > 0) PerformanceProfiler.IncrementCounter(PerformanceCounter.HookshotDashKills, kills);
        }
    }
}
