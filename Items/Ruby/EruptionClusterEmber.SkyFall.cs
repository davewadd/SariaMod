using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Ruby
{
    // Rova beam shower: the same eruption meteor, falling from above the
    // screen onto a point near the tiles the beam hit.
    public sealed partial class EruptionClusterEmber
    {
        internal const int SkyFallMinimumTicks = 60;
        internal const int SkyFallMaximumTicks = 90;
        // A meteor that somehow misses every surface still erupts shortly after
        // its planned landing instead of sinking for the full flight time.
        private const int SkyFallOvershootTicks = 90;
        internal const float MaximumExplosionPitchOffset = 0.15f;
        private bool skyFall;

        internal bool IsSkyFall => skyFall;

        internal void ConfigureSkyFall(Vector2 landing)
        {
            if (flightConfigured || Main.myPlayer != Projectile.owner) return;
            skyFall = true;
            returnTicks = Main.rand.Next(SkyFallMinimumTicks, SkyFallMaximumTicks + 1);
            Vector2 offset = landing - Projectile.Center;
            float drop = Math.Max(1f, offset.Y);
            // Choose the starting fall speed, then the gravity that lands this
            // meteor at its own time. Velocity is added before each move.
            float startSpeed = Main.rand.NextFloat(1.5f, 3.5f);
            gravity = Math.Max(0f, 2f * (drop - returnTicks * startSpeed) / (returnTicks * (returnTicks + 1f)));
            if (gravity <= 0f) startSpeed = drop / returnTicks;
            rightwardAcceleration = 0f;
            Projectile.velocity = new Vector2(offset.X / returnTicks, startSpeed);
            // The landing time is exact, so the eruption descent retiming is skipped.
            descentRetimed = true;
            flightConfigured = true;
            Projectile.netUpdate = true;
        }

        private bool SkyFallOverdue => skyFall && age >= returnTicks + SkyFallOvershootTicks;

        // Explosion3 only reads its second AI slot for beam impacts, so a meteor
        // eruption can carry its own pitch there to every client.
        private float CreateExplosionPitchOffset()
            => skyFall ? Main.rand.NextFloat(-MaximumExplosionPitchOffset, MaximumExplosionPitchOffset) : 0f;
    }
}
