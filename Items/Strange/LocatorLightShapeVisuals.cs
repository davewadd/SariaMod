using System;
using Microsoft.Xna.Framework;
using Terraria;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using SariaMod.Dusts;

namespace SariaMod.Items.Strange
{
    internal static class LocatorLightShapeVisuals
    {
        public static void SpawnSmallDustTriangle(Vector2 position, Vector2 velocity, float rotation, float size, Color color)
            => LocatorVisualDiagnostics.RecordShapeDust(
                LocatorLightShapeDust.SpawnTriangle(position, velocity, rotation, size, color), false);

        internal static void SpawnPelletTriangle(Projectile projectile, Vector2 position, Vector2 velocity,
            float rotation, float size, Color color)
        {
            bool admitted = LocatorPelletVisualBudget.Admit(projectile, false);
            Dust dust = LocatorLightShapeDust.SpawnTriangle(position, velocity, rotation, size, color);
            FinishPelletShape(dust, admitted, false);
        }

        internal static void SpawnPelletLightning(Projectile projectile, Vector2 start, Vector2 velocity,
            float direction, float size, int segments, bool doublePrecisionAngles = false)
        {
            bool admitted = LocatorPelletVisualBudget.Admit(projectile, true);
            Dust dust = LocatorLightShapeDust.SpawnLightning(start, velocity, direction, size, segments, doublePrecisionAngles);
            FinishPelletShape(dust, admitted, true);
        }

        // Swarm pellets (PsychicPelletSwarm.cs): the same shapes and budget,
        // keyed by the swarm slot and handle instead of a projectile. Separate
        // names, so lookups of the projectile versions by name stay unambiguous.
        // A refused swarm shape is not made at all. The projectile versions
        // create it and retire it at once so Main.rand stays in step with the
        // original pellets (Tests/LocatorPelletDensityTests.cs); nothing reads
        // that order for swarm pellets, and with 999 pellets nine of ten shapes
        // are refused, each a search of the dust pool for a free slot.
        // Admitted swarm shapes draw in one batch (LocatorLightShapeDust.DrawInBatch).
        internal static void SpawnSwarmPelletTriangle(int swarmSlot, int swarmHandle, Vector2 pelletPosition,
            Vector2 position, Vector2 velocity, float rotation, float size, Color color)
        {
            if (!LocatorPelletVisualBudget.AdmitSwarm(swarmSlot, swarmHandle, pelletPosition, false))
            {
                LocatorVisualDiagnostics.RecordPelletShapeSuppressed(false);
                return;
            }
            Dust dust = LocatorLightShapeDust.SpawnTriangle(position, velocity, rotation, size, color);
            LocatorLightShapeDust.DrawInBatch(dust);
            LocatorVisualDiagnostics.RecordShapeDust(dust, false);
        }

        internal static void SpawnSwarmPelletLightning(int swarmSlot, int swarmHandle, Vector2 pelletPosition,
            Vector2 start, Vector2 velocity, float direction, float size, int segments, bool doublePrecisionAngles = false)
        {
            if (!LocatorPelletVisualBudget.AdmitSwarm(swarmSlot, swarmHandle, pelletPosition, true))
            {
                LocatorVisualDiagnostics.RecordPelletShapeSuppressed(true);
                return;
            }
            Dust dust = LocatorLightShapeDust.SpawnLightning(start, velocity, direction, size, segments, doublePrecisionAngles);
            LocatorLightShapeDust.DrawInBatch(dust);
            LocatorVisualDiagnostics.RecordShapeDust(dust, true);
        }

        private static void FinishPelletShape(Dust dust, bool admitted, bool lightning)
        {
            // Complete native initialization before retiring a new carrier, so
            // admission does not skip random draws used by later gameplay.
            if (!admitted)
            {
                if (dust != null) dust.active = false;
                LocatorVisualDiagnostics.RecordPelletShapeSuppressed(lightning);
                return;
            }
            LocatorVisualDiagnostics.RecordShapeDust(dust, lightning);
        }

        internal static Dust SpawnGuidedDustTriangle(Vector2 position, float rotation,
            float size, Color color, object guide)
        {
            Dust dust = LocatorLightShapeDust.SpawnTriangle(position, Vector2.Zero, rotation, size, color);
            LocatorVisualDiagnostics.RecordShapeDust(dust, false);
            return LocatorLightShapeDust.BeginTriangleGuidance(dust, guide, position) ? dust : null;
        }

        internal static void SpawnLightningDust(Vector2 start, Vector2 velocity, float direction, float size,
            int segments, bool doublePrecisionAngles = false)
            => LocatorVisualDiagnostics.RecordShapeDust(LocatorLightShapeDust.SpawnLightning(
                start, velocity, direction, size, segments, doublePrecisionAngles), true);

    }
}
