using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Draw-only stand-in for the reserve pellets circling barriers
    // (Effects/Saria/PsychicFieldReserveVisuals.Draw.cs). Since 2026-10-31 they
    // draw through the free pellet renderer (LocatorTrailRenderer.TryDrawFlightPellet),
    // so they look exactly like free pellets: same tail, head and pulse. Before,
    // they had their own CPU tail and line heads (2.24 ms for about 200 visible).
    // The stand-in is made with new Projectile() + SetDefaults, never spawns and
    // is never in Main.projectile. Reserve lights already come from
    // PsychicFieldReserveVisuals.UpdateLighting (once per tick, merged per tile),
    // so the stand-in skips the draw-time lights.
    public partial class LocatorPellet
    {
        internal bool SkipDrawLights { get; private set; }

        // Null when the pellet type is not loaded (the reserves then keep their own renderer).
        internal static LocatorPellet CreateReserveStandIn()
        {
            var projectile = new Projectile();
            projectile.SetDefaults(ModContent.ProjectileType<LocatorPellet>());
            projectile.whoAmI = Main.maxProjectiles;
            projectile.active = false;
            if (projectile.ModProjectile is not LocatorPellet pellet) return null;
            pellet.SkipDrawLights = true;
            return pellet;
        }

        // The head's pulse is (PelletLifetime - timeLeft) * 0.01 repeating every
        // 1.5: 0.02 per tick at 2 updates per tick, the same clock as the reserve's
        // age (age * 0.02). timeLeft stays clear of the startup window.
        internal void LoadReserveStandIn(Vector2 center, Vector2 velocity, int age, float opacity)
        {
            Projectile.active = true;
            Projectile.whoAmI = Main.maxProjectiles;
            Projectile.owner = Main.myPlayer;
            Projectile.scale = .5f;
            Projectile.Center = center;
            Projectile.velocity = velocity;
            Projectile.rotation = velocity.ToRotation();
            Projectile.alpha = (int)(255f * (1f - MathHelper.Clamp(opacity, 0f, 1f)) + .5f);
            Projectile.timeLeft = PelletLifetime - 150 - 2 * (age % 75);
            Projectile.gfxOffY = 0f;
            Projectile.friendly = false;
            Projectile.hostile = false;
        }
    }
}
