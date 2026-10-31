using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private short _followPlatformDropRow = -1;
        private int _followPlatformDropTicks;
        private int _followPlatformDropRetryTicks;

        private int UpdateFollowPlatformDrop(Vector2 idlePosition, bool probesEnabled, bool ownerAuthority, bool movingToThreatSide)
        {
            bool allowed = probesEnabled && !_linkCableManual && !_linkCableFollow && !Follow
                && !Cursed && !_cursedSeparated && !_inWall && !_followSight && _followPath.Count == 0
                && CanMove > 0 && !Sleep && !IsPlayerAsleep && Eating <= 0 && !Sneezing
                && ChannelState <= 0 && !IsTransforming
                && _inWallTeleportTimer <= 0 && _idleTeleportTimer <= 0 && _pathTeleportTimer <= 0;
            if (!ownerAuthority)
                return allowed ? _followPlatformDropRow : -1;

            if (!allowed)
            {
                SetFollowPlatformDrop(-1);
                _followPlatformDropRetryTicks = 0;
                return -1;
            }

            if (_followPlatformDropRow >= 0)
            {
                // Finish crossing the selected support even after the route
                // becomes visible. Never ignore a lower platform in the shaft.
                if (++_followPlatformDropTicks > 60 || idlePosition.Y <= Projectile.Center.Y
                    || !HasFollowPlatformSupport(_followPlatformDropRow))
                    SetFollowPlatformDrop(-1);
                return _followPlatformDropRow;
            }

            if (_followPlatformDropRetryTicks > 0)
            {
                _followPlatformDropRetryTicks--;
                return -1;
            }
            if (idlePosition.Y - Projectile.Center.Y < 16f || Projectile.velocity.Y < 0f)
                return -1;

            _followPlatformDropRetryTicks = 8;
            int row = FindFollowPlatformSupport();
            if (row >= 0 && HasClearFollowDropRoute(idlePosition, movingToThreatSide))
                SetFollowPlatformDrop(row);
            return _followPlatformDropRow;
        }

        private void SetFollowPlatformDrop(int row)
        {
            if (_followPlatformDropRow == row)
                return;
            _followPlatformDropRow = (short)row;
            _followPlatformDropTicks = 0;
            Projectile.netUpdate = true;
        }

        private bool HasFollowPlatformSupport(int row)
        {
            SariaDetectorResult normal = SariaDetector.Evaluate(in _detectorConfigs[0],
                Projectile.position, true, Projectile.velocity.X, Projectile.width, Projectile.spriteDirection);
            SariaDetectorResult withoutRow = SariaDetector.EvaluateForPlatformDrop(in _detectorConfigs[0],
                Projectile.position, true, Projectile.velocity.X, Projectile.width, Projectile.spriteDirection, row);
            return (normal.Pink || normal.Green) && !withoutRow.Pink && !withoutRow.Green;
        }

        private int FindFollowPlatformSupport()
        {
            GetLinkCableContactRects(Projectile.position, Projectile.width, Projectile.spriteDirection,
                out Rectangle feet, out _, out _);
            for (int y = Math.Max(0, feet.Top / 16); y <= Math.Min(Main.maxTilesY - 1, (feet.Bottom - 1) / 16); y++)
            {
                for (int x = Math.Max(0, feet.Left / 16); x <= Math.Min(Main.maxTilesX - 1, (feet.Right - 1) / 16); x++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && !tile.IsActuated && TileID.Sets.Platforms[tile.TileType]
                        && HasFollowPlatformSupport(y))
                        return y;
                }
            }
            return -1;
        }

        private bool HasClearFollowDropRoute(Vector2 idlePosition, bool movingToThreatSide)
        {
            Vector2 start = Projectile.position;
            Vector2 goal = idlePosition - Projectile.Size * 0.5f;
            // This is a local platform decision, not a replacement pathfinder.
            if (Vector2.DistanceSquared(start, goal) > 160f * 160f)
                return false;
            Rectangle body = GetDetectorBodyRect(Vector2.Zero, Projectile.width, Projectile.spriteDirection);
            // Match the ordinary in-wall check's floor clearance. Its foot
            // probe settles at the surface with this small body overlap.
            body.Height -= 3;
            // The existing defensive side choice also needs to reach a lower
            // destination across an open platform. Peaceful height differences
            // still require the original blocked-route reason to drop.
            if (!IsFollowDropSegmentClear(start, start, body)
                || (!movingToThreatSide && IsFollowDropSegmentClear(start, goal, body)))
                return false;

            float maxDrop = Math.Min(128f, goal.Y - start.Y);
            Vector2 previous = start;
            for (float drop = 4f; drop <= maxDrop; drop += 4f)
            {
                Vector2 candidate = start + new Vector2(0f, drop);
                if (!IsFollowDropSegmentClear(previous, candidate, body))
                    return false;
                if (IsFollowDropSegmentClear(candidate, goal, body))
                    return true;
                previous = candidate;
            }
            return false;
        }

        private static bool IsFollowDropSegmentClear(Vector2 start, Vector2 end, Rectangle body)
        {
            Vector2 delta = end - start;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) / 4f));
            for (int step = 0; step <= steps; step++)
            {
                Vector2 position = start + delta * (step / (float)steps) + body.TopLeft();
                if (position.X < 16f || position.Y < 16f
                    || position.X + body.Width >= (Main.maxTilesX - 1) * 16f
                    || position.Y + body.Height >= (Main.maxTilesY - 1) * 16f
                    || Collision.SolidCollision(position, body.Width, body.Height))
                    return false;
            }
            return true;
        }
    }
}
