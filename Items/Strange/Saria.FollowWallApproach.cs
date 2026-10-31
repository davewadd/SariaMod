using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void StopWetFollowWallContact()
        {
            if (!Projectile.wet || _followPath.Count != 0)
                return;

            int direction = Math.Sign(Projectile.velocity.X);
            if ((direction < 0 && _detectorResults[2].GreenPaused)
                || (direction > 0 && _detectorResults[3].GreenPaused))
            {
                // Steering gates remove the target's X force, but retain
                // momentum. Wet native integration can carry that old momentum
                // past this contact, so stop and mark only the wall-facing X.
                Projectile.velocity.X = 0f;
                _nativeWallBlockedDirection = direction;
            }
        }

        private void StopDescendingFollowWallApproach(Vector2 idlePosition, bool probesEnabled, int platformRow)
        {
            if (!probesEnabled || _linkCableManual || _linkCableFollow || Follow
                || _followPath.Count != 0 || _followSight || _inWall || _cursedSeparated || Cursed
                || CanMove <= 0 || Sleep || IsPlayerAsleep || Eating > 0 || Sneezing
                || ChannelState > 0 || IsTransforming
                || _idleTeleportTimer > 0 || _inWallTeleportTimer > 0 || _pathTeleportTimer > 0
                || Projectile.velocity.Y <= 0f || Math.Abs(Projectile.velocity.X) <= 0.001f
                || idlePosition.Y - Projectile.Center.Y < 16f)
                return;

            SariaDetectorResult feet = SariaDetector.EvaluateForPlatformDrop(in _detectorConfigs[0],
                Projectile.position, true, Projectile.velocity.X, Projectile.width, Projectile.spriteDirection, platformRow);
            if (feet.Pink || feet.Green)
                return;

            int wallIndex = Projectile.velocity.X < 0f ? 2 : 3;
            Vector2 nextSidePosition = Projectile.position + new Vector2(Projectile.velocity.X, 0f);
            SariaDetectorResult wall = SariaDetector.Evaluate(in _detectorConfigs[wallIndex],
                nextSidePosition, true, Projectile.velocity.X, Projectile.width, Projectile.spriteDirection);
            // Use the same side probe as ordinary contact. Wait outside its
            // inner face while descending, rather than entering pink and being
            // pushed back on the next tick. The vertical motion is unchanged.
            if (wall.Pink || wall.GreenPaused)
                Projectile.velocity.X = 0f;
        }
    }
}
