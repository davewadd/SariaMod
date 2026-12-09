using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public partial class RubyPsychicSeeker
    {
        internal const int BodySize = 30;
        internal const int LifetimeTicks = 200;
        private bool hasDestination;
        private bool detonateOnArrival = true;
        private Vector2 destination;
        private int directingSariaIdentity = -1;

        internal bool IsDirectedBy(Projectile saria) => saria.owner == Projectile.owner
            && (int)Projectile.ai[1] == saria.whoAmI && directingSariaIdentity == saria.identity;

        internal void SetDestination(Projectile saria, Vector2 point, bool burstOnArrival = true)
        {
            if (Main.myPlayer != Projectile.owner || saria.owner != Projectile.owner
                || !SariaFireShotPlanner.IsClear(point)
                || Vector2.DistanceSquared(SariaFireShotPlanner.VisibleDestination(Projectile.Center, point), point) > 0.01f) return;
            if (hasDestination && destination == point && IsDirectedBy(saria) && detonateOnArrival == burstOnArrival) return;
            destination = point;
            detonateOnArrival = burstOnArrival;
            directingSariaIdentity = saria.identity;
            Projectile.ai[1] = saria.whoAmI;
            hasDestination = true;
            Projectile.netUpdate = true;
            destinationSyncRequested = true;
        }

        // Saria sets the destination from her own update (when firing and while
        // steering). Terraria clears netUpdate at the start of the seeker's own
        // update and sends only what was flagged during it, so the request is
        // kept here and raised again in PostAI, where it is actually sent.
        private bool destinationSyncRequested;

        public override void PostAI()
        {
            if (!destinationSyncRequested) return;
            destinationSyncRequested = false;
            if (Main.myPlayer == Projectile.owner) Projectile.netUpdate = true;
        }

        internal static float GetSteeringSpeed(Player player)
        {
            if (player.HasBuff(ModContent.BuffType<StatLower>())) return 5f;
            return player.HasBuff(ModContent.BuffType<StatRaise>()) ? 10f : 8f;
        }

        private void UpdateDirectedMovement(Player player)
        {
            if (!SariaFireShotPlanner.IsClear(Projectile.Center)
                || Collision.SolidCollision(Projectile.Center - new Vector2(BodySize * 0.5f + 1f),
                    BodySize + 2, BodySize + 2))
            {
                // A clipped manual destination sits just clear of the wall, so
                // it can stop before vanilla collision runs. Treat its one-pixel
                // contact border as impact even when it has stopped moving.
                if (Main.myPlayer == Projectile.owner) Projectile.Kill();
                return;
            }
            if (!hasDestination)
            {
                Projectile.velocity *= 0.9f;
                return;
            }
            if (Vector2.DistanceSquared(Projectile.Center, destination) <= 0.01f)
            {
                Projectile.velocity = Vector2.Zero;
                if (detonateOnArrival && Main.myPlayer == Projectile.owner) Projectile.Kill();
                return;
            }
            Projectile.velocity = SariaFireShotPlanner.SteeringVelocity(Projectile.Center,
                Projectile.velocity, destination, GetSteeringSpeed(player));
        }

        public override bool TileCollideStyle(ref int width, ref int height, ref bool fallThrough, ref Vector2 hitboxCenterFrac)
        {
            width = height = BodySize;
            fallThrough = true;
            return true;
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            Projectile.velocity = Vector2.Zero;
            return true; // The normal death path produces exactly one explosion.
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(hasDestination);
            writer.Write(destination.X);
            writer.Write(destination.Y);
            writer.Write(directingSariaIdentity);
            writer.Write(detonateOnArrival);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            bool assigned = reader.ReadBoolean();
            Vector2 point = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            directingSariaIdentity = reader.ReadInt32();
            detonateOnArrival = reader.ReadBoolean();
            hasDestination = assigned && float.IsFinite(point.X) && float.IsFinite(point.Y);
            destination = hasDestination ? point : Vector2.Zero;
        }
    }
}
