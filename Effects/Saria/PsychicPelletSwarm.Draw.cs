using System;
using System.Collections.Generic;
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

        // Stacked pellets (the user, 2026-11-01: the hitch at the start of a 999
        // volley). A volley starts as one clump: 999 tails and heads drawn over
        // the same pixels made the graphics card stall for 17-22 ms
        // (LocatorTrailSubmit) on top of building 999 identical tails. Pellets
        // whose head and tail (6 history steps back) fall in the same 4 px cells
        // look the same, so only the first StackKeep of such a clump draw; their
        // tails stand for the rest (LocatorTrailRenderer.TailStackWeight, N layers
        // of strength s blend to 1 - (1 - s)^N). Their lights land on the same
        // tiles and merge by maximum, so the lighting does not change either.
        private const int StackKeep = 4;
        private const float StackCell = 4f;
        private static readonly Dictionary<ulong, int> stackTotals = new();
        private static readonly Dictionary<ulong, int> stackDrawn = new();
        private static readonly ulong[] stackKeys = new ulong[Capacity];

        private static ulong StackKey(int slot)
        {
            Vector2 head = positions[slot], tail = OldPosition(slot, 6);
            if (tail == Vector2.Zero) tail = head;
            return ((ulong)(ushort)(int)(head.X / StackCell) << 48) | ((ulong)(ushort)(int)(head.Y / StackCell) << 32)
                | ((ulong)(ushort)(int)(tail.X / StackCell) << 16) | (ushort)(int)(tail.Y / StackCell);
        }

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
            stackTotals.Clear();
            stackDrawn.Clear();
            for (int slot = 0; slot < highWater; slot++)
            {
                stackKeys[slot] = 0;
                if (!alive[slot] || !Drawable(slot, camera)) continue;
                ulong key = StackKey(slot);
                stackKeys[slot] = key;
                stackTotals[key] = stackTotals.TryGetValue(key, out int total) ? total + 1 : 1;
            }
            projectile.active = true;
            try
            {
                for (int slot = 0; slot < highWater; slot++)
                {
                    if (!alive[slot] || !Drawable(slot, camera)) continue;
                    ulong key = stackKeys[slot];
                    int total = stackTotals[key];
                    stackDrawn.TryGetValue(key, out int drawn);
                    if (drawn >= StackKeep) continue;
                    stackDrawn[key] = drawn + 1;
                    LocatorTrailRenderer.TailStackWeight = total / (float)Math.Min(total, StackKeep);
                    LoadDrawStandIn(projectile, slot);
                    LocatorShimmerVisuals tail = visuals[slot];
                    if (LocatorTrailRenderer.TryDrawFlightPellet(pellet, tail)) continue;
                    tail.Draw(projectile);
                    pellet.DrawFlightHead();
                }
            }
            finally
            {
                projectile.active = false;
                LocatorTrailRenderer.TailStackWeight = 1f;
            }
        }

        private static bool Drawable(int slot, Rectangle camera)
        {
            Vector2 position = positions[slot];
            if (!camera.Intersects(new Rectangle((int)position.X, (int)position.Y, PelletWidth, PelletHeight)))
                return false;
            // LocatorPellet.PreDraw: nothing of an off-screen pellet can be seen or lit.
            return NearView(slot, LocatorPelletFastPath.DrawMargin);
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
