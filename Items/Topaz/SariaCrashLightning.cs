using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Utilities;

namespace SariaMod.Items.Topaz
{
    /// <summary>
    /// The lightning of a crash: one thick bolt comes from where the ball came from and hits
    /// the player. From there a sphere of electricity spreads over the whole area that is hurt.
    /// It flashes up again and again, each time larger and in another shape, like the sparks on
    /// her body. Tiles stop all of it. Calculation only.
    /// </summary>
    internal static class SariaCrashLightning
    {
        internal const float Radius = 168f;
        internal const int StrikeRunTicks = 6;
        private const int StrikeFadeTicks = 10;

        // Every flash is there for three ticks, then nothing for two.
        internal const int FlashCount = 5;
        internal const int FlashPeriod = 5;
        private const int FlashTicks = 4;
        internal const int SpreadTicks = (FlashCount - 1) * FlashPeriod + 1;
        internal const int LifetimeTicks = StrikeRunTicks + SpreadTicks + FlashTicks;
        // The first flash is this large already, and the layers inside a flash start at this part of it.
        private const float FirstFlash = 0.3f;
        private const float InnermostLayer = 0.45f;
        private const int LayersPerFlash = 4;
        private const float PieceLength = 62f;
        private const int FewestPieces = 3;
        private const float OuterThickness = 0.46f;
        private const float InnerThickness = 0.28f;

        private const float StrikeLength = 260f;
        private const float StrikeThickness = 1.8f;
        private const float StrikeJagStep = 18f;
        private const float StrikeJagWidth = 14f;
        // It leans aside when it would be shorter than this, and has to start outside the player at least.
        private const float EnoughLength = 48f;
        private const float LeastLength = 28f;
        private const float WidestLean = 75f;

        /// <summary>
        /// Where the bolt starts: straight behind the player if there is room, or else as little to
        /// the side as possible. False when tiles are so close all around that it cannot reach them.
        /// </summary>
        internal static bool TryFindStart(Vector2 center, Vector2 heading, out Vector2 start)
        {
            start = SariaLightningPlanner.LeanClear(center, -heading, StrikeLength, EnoughLength, WidestLean);
            return Vector2.Distance(center, start) >= LeastLength;
        }

        internal static SariaLightningArc Strike(Vector2 start, Vector2 center, UnifiedRandom random)
            => new SariaLightningArc(SariaLightningArc.Jag(new[] { start, center }, random, StrikeJagStep, StrikeJagWidth),
                StrikeThickness, 0f, StrikeRunTicks, StrikeRunTicks + StrikeFadeTicks) { FadesIn = true };

        /// <summary>All flashes. They start when the bolt has hit the player.</summary>
        internal static List<SariaLightningArc> Flashes(Vector2 center, UnifiedRandom random)
        {
            var flashes = new List<SariaLightningArc>();
            for (int flash = 0; flash < FlashCount; flash++)
            {
                for (int layer = 0; layer < LayersPerFlash; layer++)
                {
                    float depth = layer / (LayersPerFlash - 1f), radius = Radius * SizeOf(flash) * MathHelper.Lerp(InnermostLayer, 1f, depth);
                    int pieces = Math.Max(FewestPieces, (int)(MathHelper.TwoPi * radius / PieceLength));
                    foreach (Vector2[] piece in SariaElectricShell.Layer(radius, pieces, random))
                    foreach (Vector2[] visible in SariaElectricShell.Visible(center, piece))
                        flashes.Add(new SariaLightningArc(visible, MathHelper.Lerp(InnerThickness, OuterThickness, depth), StrikeRunTicks + flash * FlashPeriod, 1, FlashTicks));
                }
            }
            return flashes;
        }

        private static float SizeOf(int flash) => MathHelper.Lerp(FirstFlash, 1f, flash / (FlashCount - 1f));

        /// <summary>Whether the flashes are large enough by this age to hurt an enemy. Tiles protect it.</summary>
        internal static bool HasReached(Vector2 center, Rectangle hitbox, float age)
        {
            if (age <= StrikeRunTicks) return false;
            int flash = Math.Min(FlashCount - 1, (int)(age - StrikeRunTicks - 1f) / FlashPeriod);
            Vector2 nearest = Vector2.Clamp(center, hitbox.TopLeft(), hitbox.BottomRight());
            if (Vector2.Distance(center, nearest) > Radius * SizeOf(flash)) return false;
            return SariaLightningPlanner.HasSight(center, nearest) || SariaLightningPlanner.HasSight(center, hitbox.Center.ToVector2());
        }
    }
}
