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
        // Meteors start above every nearby player's view, but never higher
        // than this. Drops up to the reference keep their 60 to 90 tick flight;
        // higher ones take longer by the square root of the extra height, like
        // a longer free fall, so they look the same once they reach the screen.
        internal const float MaximumSkyFallDrop = 2200f;
        internal const float SkyFallReferenceDrop = 1100f;
        internal const int SkyFallLongestTicks = 130;
        // A meteor still inside a player's view where it starts fades in.
        internal const int SkyFallFadeInTicks = 24;
        // Room for the meteor's flame above its center.
        internal const float SkyFallViewMargin = 96f;
        // Other players' screens are unknown, so assume at least a 1080p view.
        private static readonly Vector2 MinimumViewSize = new Vector2(1920f, 1080f);
        // A falling meteor starts looking for open air this far above its
        // landing (24 tiles), so a hill or ledge on its slanted path stops it
        // on the surface. The eruption embers keep their short 56 px window.
        internal const float SkyFallArmHeight = 384f;
        // A meteor that somehow misses every surface still erupts shortly after
        // its planned landing instead of sinking for the full flight time.
        private const int SkyFallOvershootTicks = 90;
        internal const float MaximumExplosionPitchOffset = 0.15f;
        private bool skyFall;
        private bool skyFallFadeChecked;
        private int skyFallFadeStartAge = -1;

        internal bool IsSkyFall => skyFall;

        internal void ConfigureSkyFall(Vector2 landing)
        {
            if (flightConfigured || Main.myPlayer != Projectile.owner) return;
            skyFall = true;
            Vector2 offset = landing - Projectile.Center;
            float drop = Math.Max(1f, offset.Y);
            float timeStretch = MathF.Sqrt(Math.Max(1f, drop / SkyFallReferenceDrop));
            returnTicks = Math.Min(SkyFallLongestTicks,
                (int)MathF.Round(Main.rand.Next(SkyFallMinimumTicks, SkyFallMaximumTicks + 1) * timeStretch));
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

        private static float LocalViewZoom => Math.Max(1f, Main.GameViewMatrix?.Zoom.Y ?? 1f);

        // Half the world area a player is assumed to see around their center.
        internal static Vector2 AssumedViewHalfSize()
        {
            Vector2 local = new Vector2(Main.screenWidth, Main.screenHeight) / LocalViewZoom;
            return Vector2.Max(local, MinimumViewSize) * 0.5f;
        }

        // Whether this client's own view shows the point (with flame room).
        private static bool IsInLocalView(Vector2 point)
        {
            Vector2 screen = new Vector2(Main.screenWidth, Main.screenHeight);
            Vector2 offset = point - (Main.screenPosition + screen * 0.5f);
            Vector2 half = screen / (2f * LocalViewZoom) + new Vector2(SkyFallViewMargin);
            return Math.Abs(offset.X) <= half.X && Math.Abs(offset.Y) <= half.Y;
        }

        // Each client checks once, on the meteor's first flight tick there:
        // a meteor that appears inside this player's view fades in as it falls.
        private void UpdateSkyFallFade()
        {
            if (!skyFall || Main.dedServ) return;
            if (!skyFallFadeChecked)
            {
                skyFallFadeChecked = true;
                if (IsInLocalView(Projectile.Center)) skyFallFadeStartAge = age;
            }
            Projectile.Opacity = skyFallFadeStartAge < 0 ? 1f
                : Math.Min(1f, (age - skyFallFadeStartAge) / (float)SkyFallFadeInTicks);
        }

        // Explosion3 only reads its second AI slot for beam impacts, so a meteor
        // eruption can carry its own pitch there to every client.
        private float CreateExplosionPitchOffset()
            => skyFall ? Main.rand.NextFloat(-MaximumExplosionPitchOffset, MaximumExplosionPitchOffset) : 0f;
    }
}
