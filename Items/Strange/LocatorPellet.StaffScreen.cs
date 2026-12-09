using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    // Testing Staff "Keep on screen" option (TestingStaffPelletOptions). While it
    // is on, pellets the staff created (Ordinary accounts) bounce off the edge
    // of the owner's screen instead of flying out of view. Barrier pellets,
    // Testing Staff barrier pellets and Saria's psychic pellets are unaffected.
    // Runs on the owner only; other clients get the owner's synced path.
    public partial class LocatorPellet
    {
        private const float StaffScreenInset = 8f;

        public override void PostAI()
        {
            RaiseRequestedSync();
            if (TestingStaffPelletOptions.KeepOnScreen) KeepStaffPelletOnScreen();
        }

        private void KeepStaffPelletOnScreen()
        {
            if (Main.dedServ || Projectile.owner != Main.myPlayer || !IsGoverned || ExtraRecalling
                || IsPsychicPellet || pelletAccount.Kind != PsychicPelletKind.Ordinary) return;
            // The visible world area at the current zoom, as the view culling uses.
            Vector2 screen = new Vector2(Main.screenWidth, Main.screenHeight);
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 size = screen / new Vector2(Math.Max(.01f, zoom.X), Math.Max(.01f, zoom.Y));
            float inset = Projectile.width * .5f + StaffScreenInset;
            Vector2 min = Main.screenPosition + (screen - size) * .5f + new Vector2(inset);
            Vector2 max = min + size - new Vector2(inset * 2f);
            if (max.X <= min.X || max.Y <= min.Y) return;

            Vector2 center = Projectile.Center, velocity = Projectile.velocity, next = center + velocity;
            bool changed = false;
            if ((next.X < min.X && velocity.X < 0f) || (next.X > max.X && velocity.X > 0f))
            { velocity.X = -velocity.X; changed = true; }
            if ((next.Y < min.Y && velocity.Y < 0f) || (next.Y > max.Y && velocity.Y > 0f))
            { velocity.Y = -velocity.Y; changed = true; }
            // Pellets left behind by a moving camera are brought back inside.
            Vector2 clamped = Vector2.Clamp(center, min, max);
            if (clamped != center) { Projectile.Center = clamped; changed = true; }
            if (!changed) return;
            Projectile.velocity = velocity;
            if (Main.netMode == NetmodeID.MultiplayerClient) Projectile.netUpdate = true;
        }
    }
}
