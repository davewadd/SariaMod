using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Drawing for PsychicPelletSwarm (Items/Strange/PsychicPelletSwarm.cs).
    // PsychicPelletSwarmCarrier calls Draw from its PreDraw, inside
    // Main.DrawProjectiles, so the flight renderer (LocatorTrailRenderer.
    // TryDrawFlightPellet) batches swarm pellets exactly as projectile pellets.
    // Each visible record is copied into one hidden LocatorPellet stand-in
    // (position, history as oldPos, scale, alpha, timeLeft, friendly) and drawn
    // with the record's own LocatorShimmerVisuals: same tail, same head (atlas in
    // aggressive mode), same lights and the same alpha hooks.
    //
    // Deliberate change: swarm pellets draw together at the carrier's slot in
    // the projectile draw order instead of each at its own slot.
    public sealed partial class PsychicPelletSwarm
    {
        private static LocatorPellet drawPellet;

        internal static void Draw(Projectile drawingCarrier)
        {
            if (count == 0 || Main.dedServ || !ReferenceEquals(drawingCarrier, carrier)) return;
            LocatorPellet pellet = drawPellet ??= CreateStandIn();
            Projectile projectile = pellet.Projectile;
            PrepareView();
            // Main.DrawProj skips a projectile whose hitbox is outside the camera
            // plus its fluff before PreDraw runs; the same test per record.
            int fluff = ProjectileID.Sets.DrawScreenCheckFluff[ModContent.ProjectileType<LocatorPellet>()];
            Vector2 cameraPosition = Main.Camera.ScaledPosition, cameraSize = Main.Camera.ScaledSize;
            var camera = new Rectangle((int)cameraPosition.X - fluff, (int)cameraPosition.Y - fluff,
                (int)cameraSize.X + fluff * 2, (int)cameraSize.Y + fluff * 2);
            projectile.active = true;
            try
            {
                for (int slot = 0; slot < highWater; slot++)
                {
                    if (!alive[slot]) continue;
                    Vector2 position = positions[slot];
                    if (!camera.Intersects(new Rectangle((int)position.X, (int)position.Y, PelletWidth, PelletHeight)))
                        continue;
                    // LocatorPellet.PreDraw: nothing of an off-screen pellet can be seen or lit.
                    if (!NearView(slot, LocatorPelletFastPath.DrawMargin)) continue;
                    LoadDrawStandIn(projectile, slot);
                    LocatorShimmerVisuals tail = visuals[slot];
                    if (LocatorTrailRenderer.TryDrawFlightPellet(pellet, tail)) continue;
                    tail.Draw(projectile);
                    pellet.DrawFlightHead();
                }
            }
            finally { projectile.active = false; }
        }

        // Every field the renderer reads from a pellet projectile.
        private static void LoadDrawStandIn(Projectile projectile, int slot)
        {
            projectile.whoAmI = Main.maxProjectiles;
            projectile.owner = accounts[slot].Owner;
            projectile.position = positions[slot];
            projectile.velocity = velocities[slot];
            projectile.scale = scales[slot];
            projectile.alpha = alphas[slot];
            projectile.timeLeft = timeLeft[slot];
            projectile.rotation = rotations[slot];
            projectile.gfxOffY = 0f;
            projectile.friendly = friendly[slot];
            projectile.hostile = false;
            Vector2[] oldPos = projectile.oldPos;
            for (int i = 0; i < oldPos.Length; i++) oldPos[i] = OldPosition(slot, i);
        }
    }
}
