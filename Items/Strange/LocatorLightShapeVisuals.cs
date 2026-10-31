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
        internal static void SpawnSwarmPelletTriangle(int swarmSlot, int swarmHandle, Vector2 pelletPosition,
            Vector2 position, Vector2 velocity, float rotation, float size, Color color)
        {
            bool admitted = LocatorPelletVisualBudget.AdmitSwarm(swarmSlot, swarmHandle, pelletPosition, false);
            Dust dust = LocatorLightShapeDust.SpawnTriangle(position, velocity, rotation, size, color);
            FinishPelletShape(dust, admitted, false);
        }

        internal static void SpawnSwarmPelletLightning(int swarmSlot, int swarmHandle, Vector2 pelletPosition,
            Vector2 start, Vector2 velocity, float direction, float size, int segments, bool doublePrecisionAngles = false)
        {
            bool admitted = LocatorPelletVisualBudget.AdmitSwarm(swarmSlot, swarmHandle, pelletPosition, true);
            Dust dust = LocatorLightShapeDust.SpawnLightning(start, velocity, direction, size, segments, doublePrecisionAngles);
            FinishPelletShape(dust, admitted, true);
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
