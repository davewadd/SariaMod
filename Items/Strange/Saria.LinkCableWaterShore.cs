using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private int _waterShoreBlockedDirection;
        private int _waterShorePreviousInput;
        private int _waterShoreExitDirection;
        private float _waterShoreExitY;

        private bool TryGetWaterShore(int direction, out float exitY)
        {
            exitY = Projectile.position.Y;
            if (direction == 0) return false;
            bool oldUp = Collision.up, oldDown = Collision.down, oldStair = Collision.stair,
                oldFall = Collision.stairFall, oldSlope = Collision.sloping;
            try
            {
                Vector2 probe = Projectile.position, forward = new Vector2(direction * 4f, 0f);
                SariaLinkCableMotion.MoveWithCollision(ref probe, ref forward,
                    Projectile.width, false, Projectile.spriteDirection);
                if ((probe.X - Projectile.position.X) * direction >= 3.9f) return false;
                Rectangle body = GetDetectorBodyRect(Projectile.position, Projectile.width, Projectile.spriteDirection);
                float climb = body.Bottom - SwimmingShoulderPoint(Projectile.position).Y + 16f;
                // Only a nearby walkable bank qualifies. Sweep upward first,
                // then toward it, using her existing body/head/step collision.
                for (int rise = 4; rise <= Math.Ceiling(climb / 4f) * 4f; rise += 4)
                {
                    Vector2 position = Projectile.position;
                    Vector2 travel = new Vector2(0, -rise);
                    SariaLinkCableMotion.MoveWithCollision(ref position, ref travel,
                        Projectile.width, false, Projectile.spriteDirection);
                    if (position.Y > Projectile.position.Y - rise + .1f) return false;
                    travel = new Vector2(direction * 8f, 0);
                    SariaLinkCableMotion.MoveWithCollision(ref position, ref travel,
                        Projectile.width, false, Projectile.spriteDirection);
                    if ((position.X - Projectile.position.X) * direction < 2f
                        || !SariaLinkCableMotion.HasStepDownSupport(position, Projectile.width, Projectile.spriteDirection)) continue;
                    exitY = position.Y;
                    return true;
                }
                return false;
            }
            finally
            {
                Collision.up = oldUp; Collision.down = oldDown; Collision.stair = oldStair;
                Collision.stairFall = oldFall; Collision.sloping = oldSlope;
            }
        }

        private void PrepareWaterShoreExit(ref Vector2 input, ref bool upHeld)
        {
            int horizontal = Math.Sign(input.X);
            if (_waterShoreExitDirection != 0)
            {
                if (horizontal != _waterShoreExitDirection || input.Y > 0
                    || Projectile.position.Y <= _waterShoreExitY + .1f)
                {
                    if (!upHeld && input.Y >= 0f && Projectile.velocity.Y < 0f)
                        Projectile.velocity.Y = 0f;
                    _waterShoreExitDirection = 0;
                }
                else
                {
                    upHeld = true;
                    input.Y = -1;
                    return;
                }
            }
            if (!_waterSurfaceHeld && !IsAtSwimmingSurface(Projectile.position))
            {
                _waterShoreBlockedDirection = 0;
                return;
            }
            if (horizontal == 0) return;
            if (!TryGetWaterShore(horizontal, out float exitY))
            {
                _waterShoreBlockedDirection = 0;
                return;
            }
            bool freshPress = _waterShorePreviousInput != horizontal;
            if (freshPress && _waterShoreBlockedDirection == horizontal && input.Y == 0)
            {
                _waterShoreExitDirection = horizontal;
                _waterShoreExitY = exitY;
                _waterSurfaceHeld = false;
                _waterSurfaceReleaseDirection = -1;
                _waterSurfaceReleaseY = Projectile.position.Y;
                upHeld = true;
                input.Y = -1;
            }
            _waterShoreBlockedDirection = horizontal;
        }

        private void LimitWaterShoreExit(ref Vector2 velocity)
        {
            if (_waterShoreExitDirection != 0 && velocity.Y < 0f)
                velocity.Y = Math.Max(velocity.Y, Math.Min(0f, _waterShoreExitY - Projectile.position.Y));
        }
    }
}
