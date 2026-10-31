using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // One local projectile that draws every PsychicPelletSwarm pellet from its
    // PreDraw (Effects/Saria/PsychicPelletSwarm.Draw.cs). Single player only,
    // owned by the world (owner 255) so it is never a separation neighbour,
    // harmless, never synced. It is not a LocatorPellet, so no pellet count,
    // budget or damage path sees it. It ends when the swarm is empty.
    public sealed class PsychicPelletSwarmCarrier : ModProjectile
    {
        public override string Texture => "SariaMod/Items/Strange/LocatorPellet";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Psychic Pellet Swarm");
            // Vanilla skips drawing a projectile whose hitbox is outside the
            // camera plus this margin. A skipped frame would hide the whole
            // swarm, so the margin is far larger than any screen.
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = 32000;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 2;
            Projectile.friendly = Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.netImportant = false;
            Projectile.timeLeft = 2;
        }

        public override bool? CanDamage() => false;
        public override bool? CanHitNPC(NPC target) => false;
        public override bool? CanCutTiles() => false;
        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            if (!PsychicPelletSwarm.KeepsCarrier(Projectile)) { Projectile.Kill(); return; }
            Projectile.timeLeft = 2;
            // Kept at the middle of the screen as well, so the camera test passes.
            Projectile.Center = PsychicPelletSwarm.ScreenCenter;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            PsychicPelletSwarm.Draw(Projectile);
            return false;
        }
    }
}
