using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal static Rectangle GetDetectorBodyRect(Vector2 position, int spriteWidth, int direction)
        {
            // Both side boundaries must reach the inner green faces. A right
            // inset left the wall pink zone and right-facing head/feet outside
            // the body, embedding them at wall contact and preventing jumps.
            // Keep the existing vertical foot inset.
            SariaDetector.GetProbeRects(in _detectorConfigs[0], position, 0, 1,
                out _, out Rectangle feet, out _, spriteWidth, direction);
            SariaDetector.GetProbeRects(in _detectorConfigs[2], position, -1, 0,
                out _, out Rectangle left, out _, spriteWidth, direction);
            SariaDetector.GetProbeRects(in _detectorConfigs[3], position, 1, 0,
                out _, out Rectangle right, out _, spriteWidth, direction);
            return new Rectangle(left.Right, Math.Min(left.Top, right.Top),
                right.Left - left.Right, feet.Bottom - 2 - Math.Min(left.Top, right.Top));
        }

        internal static Vector2 RecoverLinkCableWallOverlap(Vector2 position, int spriteWidth, int direction)
        {
            Rectangle body = GetDetectorBodyRect(Vector2.Zero, spriteWidth, direction);
            if (!Collision.SolidCollision(position + body.TopLeft(), body.Width, body.Height))
                return position;

            bool left = SariaDetector.EvaluateForMovement(in _detectorConfigs[2], position,
                0f, spriteWidth, direction, false).Pink;
            bool right = SariaDetector.EvaluateForMovement(in _detectorConfigs[3], position,
                0f, spriteWidth, direction, false).Pink;
            if (left == right)
                return position;

            // Only on manual entry: clear a shallow overlap left by following
            // or the former two-pixel width inset. Never push through a wall,
            // move vertically, or choose an obstructed destination.
            for (int pixels = 1; pixels <= 2; pixels++)
            {
                Vector2 candidate = position + new Vector2(left ? pixels : -pixels, 0f);
                if (Collision.SolidCollision(candidate + body.TopLeft(), body.Width, body.Height))
                    continue;
                GetLinkCableContactRects(candidate, spriteWidth, direction, out _, out Rectangle head, out _);
                if (!HasLinkCableFootContact(candidate, spriteWidth, direction, false)
                    && !SariaLinkCableMotion.IsInLowPassage(candidate, spriteWidth, direction, false)
                    && Collision.SolidCollision(candidate + new Vector2(head.X - (int)candidate.X,
                        head.Y - (int)candidate.Y), head.Width, head.Height))
                    continue;
                return candidate;
            }
            return position;
        }

        internal static bool HasLinkCableFootContact(Vector2 position, int spriteWidth,
            int direction, bool fallThrough, float velocityX = 0f)
        {
            SariaDetectorResult feet = SariaDetector.EvaluateForMovement(
                in _detectorConfigs[0], position, velocityX, spriteWidth, direction, fallThrough);
            return feet.Pink || feet.Green;
        }

        private void RefreshLinkCableProbeContacts()
        {
            // Read-only: the native owner movement pass has already resolved
            // motion. Running Apply here would apply a second set of forces.
            for (int i = 0; i < _detectorConfigs.Length; i++)
                _detectorResults[i] = SariaDetector.EvaluateForMovement(in _detectorConfigs[i],
                    Projectile.position, Projectile.velocity.X, Projectile.width,
                    Projectile.spriteDirection, _linkCableLastInput.Y > 0f);
            _detectorResults[1].Suppressed = _detectorResults[0].IsActive
                || SariaLinkCableMotion.IsInLowPassage(Projectile.position, Projectile.width,
                    Projectile.spriteDirection, _linkCableLastInput.Y > 0f)
                || Projectile.velocity.Y < 0f && SariaLinkCableMotion.CanRiseIntoLowPassage(
                    Projectile.position, Projectile.width, Projectile.spriteDirection, _linkCableLastInput.Y > 0f);
            _dbgHitboxInTile = _detectorResults[0].Pink;
            _dbgGroundTouching = _detectorResults[0].Green;
            _dbgTileBelow = _detectorResults[0].Yellow;
            _dbgWallLeft = _detectorResults[2].Pink;
            _dbgWallRight = _detectorResults[3].Pink;
        }

        internal static void GetLinkCableContactRects(Vector2 position, int spriteWidth,
            int direction, out Rectangle feet, out Rectangle head, out Rectangle headEmbedded)
        {
            // Share the node geometry, not the normal detector's movement pass.
            SariaDetector.GetProbeRects(in _detectorConfigs[0], position, 0, 1,
                out Rectangle footPink, out Rectangle footGreen, out _, spriteWidth, direction);
            SariaDetector.GetProbeRects(in _detectorConfigs[1], position, 0, -1,
                out headEmbedded, out Rectangle headGreen, out _, spriteWidth, direction);
            feet = Rectangle.Union(footPink, footGreen);
            head = Rectangle.Union(headEmbedded, headGreen);
        }
    }

    internal static partial class SariaLinkCableMotion
    {
        internal static bool CanRiseIntoLowPassage(Vector2 spritePosition, int spriteWidth,
            int direction, bool fallThrough)
        {
            Saria.GetLinkCableContactRects(spritePosition, spriteWidth, direction,
                out _, out Rectangle head, out _);
            if (!Collision.SolidCollision(head.TopLeft(), head.Width, head.Height))
                return false;

            Rectangle body = Saria.GetDetectorBodyRect(Vector2.Zero, spriteWidth, direction);
            int riseLimit = body.Top - (head.Top - (int)spritePosition.Y);
            if (riseLimit <= 0)
                return false;

            bool previousUp = Collision.up;
            bool previousDown = Collision.down;
            bool previousStair = Collision.stair;
            bool previousStairFall = Collision.stairFall;
            bool previousSloping = Collision.sloping;
            try
            {
                // Look only as far as the head extends above the physical body.
                // A nearby sill can then qualify the opening before the feet
                // clear it. This query never moves Saria into that future pose.
                float rise = GetPassageClearance(spritePosition + body.TopLeft(),
                    -riseLimit, body.Width, body.Height, true);
                return rise < -0.02f && IsInLowPassage(spritePosition + new Vector2(0f, rise),
                    spriteWidth, direction, fallThrough);
            }
            finally
            {
                Collision.up = previousUp;
                Collision.down = previousDown;
                Collision.stair = previousStair;
                Collision.stairFall = previousStairFall;
                Collision.sloping = previousSloping;
            }
        }

        internal static bool IsInLowPassage(Vector2 spritePosition, int spriteWidth,
            int direction, bool fallThrough)
        {
            Rectangle body = Saria.GetDetectorBodyRect(Vector2.Zero, spriteWidth, direction);
            Vector2 position = spritePosition + body.TopLeft();
            const float passageHeight = 4f * 16f;
            float clearance = passageHeight - body.Height;
            if (clearance < 0f)
                return false;

            // Find actual ceiling clearance, then reachable support at the same
            // walking height. A sill may be ahead of the feet, or the supporting
            // post may be behind them while crossing air under a stepped roof.
            // A floor directly underneath is not required, nor is a continuous
            // floor. Isolated obstacles in open air retain the tall head node.
            float scan = clearance + 0.1f;
            bool previousUp = Collision.up;
            bool previousDown = Collision.down;
            bool previousStair = Collision.stair;
            bool previousStairFall = Collision.stairFall;
            bool previousSloping = Collision.sloping;
            try
            {
                // The caller has already resolved the body. SolidCollision's
                // rectangle-only occupancy check would reject the empty half
                // of a sloped tile, so use the same sweep and slope resolution
                // as movement for both clearance directions.
                float above = GetPassageClearance(position, -scan, body.Width, body.Height, true);
                if (above <= -scan || above > 0.02f)
                    return false;
                float below = GetPassageClearance(position, scan, body.Width, body.Height, fallThrough);
                if (FitsPassageClearance(above, below, scan, clearance))
                    return true;

                // Bound the search to one sprite width on either side, and
                // sweep every candidate through native body collision. Support
                // across a blocking wall or at another elevation cannot qualify.
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 candidate = position;
                    for (int distance = 0; distance < spriteWidth; distance += 16)
                    {
                        float travel = Math.Min(16, spriteWidth - distance) * side;
                        Vector2 allowed = CollideWithBodyTiles(candidate, new Vector2(travel, 0f),
                            body.Width, body.Height, fallThrough);
                        Vector4 slope = Collision.SlopeCollision(candidate + allowed, allowed,
                            body.Width, body.Height, 0f, fallThrough);
                        if (Math.Abs(slope.X - candidate.X - travel) > 0.02f
                            || Math.Abs(slope.Y - position.Y) > 0.02f)
                            break;
                        candidate = new Vector2(slope.X, slope.Y);
                        below = GetPassageClearance(candidate, scan, body.Width, body.Height, fallThrough);
                        if (FitsPassageClearance(above, below, scan, clearance))
                            return true;
                    }
                }
                return false;
            }
            finally
            {
                // Clearance queries are observational, including the debug view.
                Collision.up = previousUp;
                Collision.down = previousDown;
                Collision.stair = previousStair;
                Collision.stairFall = previousStairFall;
                Collision.sloping = previousSloping;
            }
        }

        private static bool FitsPassageClearance(float above, float below, float scan, float clearance)
        {
            return below < scan && below >= -0.02f
                && Math.Max(0f, -above) + Math.Max(0f, below) <= clearance + 0.02f;
        }

        private static float GetPassageClearance(Vector2 position, float travel,
            int width, int height, bool fallThrough)
        {
            Vector2 candidate = position;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(travel) / 16f));
            float step = travel / steps;
            for (int i = 0; i < steps; i++)
            {
                // Native tile scans cover the starting bounds plus adjacent
                // tiles, so clearance casts need the same <=16px subdivision
                // as actual movement. A single 24px cast can miss the ceiling.
                Vector2 allowed = CollideWithBodyTiles(candidate, new Vector2(0f, step),
                    width, height, fallThrough);
                Vector4 slope = Collision.SlopeCollision(candidate + allowed, allowed,
                    width, height, 0f, fallThrough);
                float moved = slope.Y - candidate.Y;
                candidate = new Vector2(slope.X, slope.Y);
                if (Math.Abs(moved - step) > 0.001f)
                    break;
            }
            return candidate.Y - position.Y;
        }

        private static Vector2 LimitHeadMovement(Vector2 start, Vector2 target, Vector2 requested,
            int spriteWidth, int direction, bool fallThrough)
        {
            // The native body sweep already protects this passage's ceiling and
            // floor. The higher cosmetic head node must not make the effective
            // height larger than the player-sized body while traversing it.
            if (IsInLowPassage(target, spriteWidth, direction, fallThrough)
                || requested.Y < 0f && CanRiseIntoLowPassage(target, spriteWidth, direction, fallThrough))
                return target;

            Saria.GetLinkCableContactRects(start, spriteWidth, direction,
                out _, out Rectangle head, out Rectangle headEmbedded);
            bool embedded = Collision.SolidCollision(new Vector2(headEmbedded.X, headEmbedded.Y),
                headEmbedded.Width, headEmbedded.Height);

            // Like the ordinary probes, foot pink/green contact suppresses the
            // head's position correction. Yellow proximity does not. This keeps
            // the probe-derived body usable in three-tile passages.
            if (Saria.HasLinkCableFootContact(target, spriteWidth, direction, fallThrough, requested.X))
            {
                // A suppressed embedded head still stops upward velocity in the
                // normal probe logic. Do not climb farther into a low ceiling.
                if (embedded && requested.Y < 0f && target.Y < start.Y)
                    target.Y = start.Y;
                return target;
            }

            if (embedded)
            {
                // A mode/facing change can start with the node already inside a
                // tile. Match the normal probe's gentle downward recovery, with
                // body collision retained so recovery cannot enter the floor.
                if (target.Y < start.Y && requested.Y < 0f)
                    target.Y = start.Y;
                Saria.GetLinkCableContactRects(target, spriteWidth, direction,
                    out _, out _, out Rectangle nextEmbedded);
                if (Collision.SolidCollision(new Vector2(nextEmbedded.X, nextEmbedded.Y),
                    nextEmbedded.Width, nextEmbedded.Height))
                {
                    Rectangle bodyRect = Saria.GetDetectorBodyRect(Vector2.Zero, spriteWidth, direction);
                    Vector2 body = target + bodyRect.TopLeft();
                    Vector2 recovery = CollideWithBodyTiles(body, Vector2.UnitY, bodyRect.Width, bodyRect.Height,
                        fallThrough);
                    target.Y += Math.Max(0f, recovery.Y);
                }
                return target;
            }

            // Sweep the actual head node on every body substep, including lateral
            // flight. Keep fractional positions rather than rounding movement to
            // the integer rectangles used for debug drawing and contact scans.
            Vector2 headPosition = start + new Vector2(head.X - (int)start.X, head.Y - (int)start.Y);
            Vector2 travel = target - start;
            Vector2 allowed = Collision.TileCollision(headPosition, travel, head.Width, head.Height,
                true, true);
            Vector2 nextHead = headPosition + allowed;
            Vector4 slope = Collision.SlopeCollision(nextHead, allowed, head.Width, head.Height, 0f, true);
            if (allowed.X != travel.X) target.X = start.X + allowed.X;
            if (allowed.Y != travel.Y) target.Y = start.Y + allowed.Y;
            if (slope.X != nextHead.X) target.X += slope.X - nextHead.X;
            if (slope.Y != nextHead.Y) target.Y += slope.Y - nextHead.Y;
            return target;
        }

    }
}
