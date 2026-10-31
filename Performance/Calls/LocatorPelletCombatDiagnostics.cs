using SariaMod.Items.Strange;
using SariaMod.Performance;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Diagnostics
{
    public sealed class LocatorPelletCombatDiagnostics : ModSystem
    {
        public override void Load() => On.Terraria.Projectile.Damage += MeasureDamage;
        public override void Unload() => On.Terraria.Projectile.Damage -= MeasureDamage;
        private static void MeasureDamage(On.Terraria.Projectile.orig_Damage original, Projectile projectile)
        {
            using var timing = projectile.ModProjectile is LocatorPellet
                ? PerformanceProfiler.Measure(PerformanceCategory.LocatorPelletDamage) : default;
            original(projectile);
        }
        internal static PerformanceScope MeasureFieldSpawn() => PerformanceProfiler.Measure(PerformanceCategory.FieldPelletSpawn);
        internal static void RecordSpawn(int slot)
        {
            LocatorVisualDiagnostics.Count(PerformanceCounter.FieldPelletSpawnAttempts);
            if (slot >= Main.maxProjectiles) LocatorVisualDiagnostics.Count(PerformanceCounter.FieldPelletSentinelSpawns);
        }
        internal static void Record(Mod mod) => mod.Logger.Info("Pellet collision eligibility: "
            + System.Text.Json.JsonSerializer.Serialize(CaptureState()));
        internal static void RecordDefaults(Mod mod) => mod.Logger.Info("Pellet spawn initialization: "
            + System.Text.Json.JsonSerializer.Serialize(CaptureDefaults()));
        internal static object CaptureDefaults() => new { enabled = LocatorPelletDefaults.Status == "Active",
            status = LocatorPelletDefaults.Status, verifiedConditions = LocatorPelletDefaults.VerifiedConditions,
            targetModule = typeof(Projectile).Module.ModuleVersionId.ToString() };
        internal static object CaptureState()
        {
            var result = new object[LocatorPelletCollision.TargetCount + 1];
            for (int i = 0; i < LocatorPelletCollision.TargetCount; i++)
            {
                string status = LocatorPelletCollision.Status(i);
                result[i] = new { method = LocatorPelletCollision.MethodName(i), enabled = status == "Active", status,
                    targetModule = typeof(Projectile).Module.ModuleVersionId.ToString() };
            }
            string dispatch = LocatorPelletCollision.DispatchStatus;
            result[^1] = new { method = "Projectile.Colliding", enabled = dispatch == "Active", status = dispatch,
                targetModule = typeof(Projectile).Module.ModuleVersionId.ToString() };
            return result;
        }
    }
}
