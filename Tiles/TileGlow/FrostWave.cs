using System;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    // One world-space phase for every tile. Attacks and camera motion never restart it.
    internal static class FrostWave
    {
        internal const int PeriodTicks = 360;
        internal const float WavelengthTiles = 24f;

        internal static float Crest(int tileX, int tileY, int tick)
        {
            float position = (tileX + tileY * 0.35f) % WavelengthTiles;
            float phase = (position / WavelengthTiles - (tick % PeriodTicks) / (float)PeriodTicks)
                * MathHelper.TwoPi;
            float wave = 0.5f + 0.5f * MathF.Sin(phase);
            float crest = MathHelper.Clamp((wave - 0.25f) / 0.6f, 0f, 1f);
            return crest * crest * (3f - 2f * crest);
        }

        internal static float HazeStrength(float crest) =>
            // Baseline stays unchanged; selected spatial bins add denser patches.
            MathHelper.Lerp(0.23f, 0.345f, MathHelper.Clamp(crest, 0f, 1f));

        internal static float HazeDensity(int tileX, int tileY)
        {
            // Bin identity, not its representative tile or camera, selects the
            // heavier quarter. Whole-field overlap remains bounded by 0.483.
            uint hash = unchecked((uint)(tileX >> 2) * 0x9E3779B9u ^ (uint)(tileY >> 2) * 0x85EBCA6Bu);
            hash ^= hash >> 16;
            return (hash & 3) == 0 ? 1.4f : 1f;
        }

        internal static Vector2 HazeDrift(int tick)
        {
            float phase = (tick % PeriodTicks) / (float)PeriodTicks * MathHelper.TwoPi;
            // Shared displacement preserves source spacing and the overlap bound.
            return new Vector2(5f * MathF.Sin(phase), -3f * MathF.Cos(phase));
        }

        internal static Vector3 FrostColor(Vector4 visual, float crest)
        {
            // Atmosphere has a cold tint of its own, never a pure-white crest.
            return Vector3.Lerp(new Vector3(0.62f, 0.82f, 1f), new Vector3(0.78f, 0.91f, 1f),
                MathHelper.Clamp(crest, 0f, 1f)) * visual.W;
        }

    }
}
