using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool _waterSurfaceHeld;
        private bool _waterSurfaceDownHeld;
        private bool _waterSurfaceUpHeld;
        private bool _waterSurfaceResumeGravity;
        private int _waterSurfaceReleaseDirection;
        private float _waterSurfaceCandidateY;
        private float _waterSurfaceReleaseY;
        private int _waterSurfaceUpHoldTicks;
        private uint _waterSurfaceCatchTick;
        private const int WaterSurfaceSettleTicks = 90;

        internal bool HasWaterSurfaceExtinguishGrace => _linkCableManual && _waterSurfaceHeld
            && unchecked(Main.GameUpdateCount - _waterSurfaceCatchTick) < WaterSurfaceSettleTicks
            && IsAtSwimmingSurface(Projectile.position);

        private static bool IsWater(Vector2 point) =>
            WaterBallLiquidSystem.TryGetLiquidAtPoint(point, out int type) && type == LiquidID.Water;

        private Vector2 SwimmingShoulderPoint(Vector2 position) =>
            position + new Vector2(Projectile.width * 0.5f, SwimmingShoulderOffsetY);

        private bool IsSwimmingDepth(Vector2 position) => IsWater(SwimmingShoulderPoint(position));

        private bool IsAtSwimmingSurface(Vector2 position)
        {
            Vector2 shoulder = SwimmingShoulderPoint(position);
            return IsWater(shoulder) && !IsWater(shoulder - new Vector2(0, 2f));
        }

        private static bool TryWaterSurfaceTop(float x, float nearY, out float top)
        {
            bool Water(float y) => IsWater(new Vector2(x, y));
            top = nearY;
            float dry = nearY - 8f, wet = nearY + 8f;
            if (Water(dry) || !Water(wet)) return false;
            for (int i = 0; i < 9; i++)
            {
                float middle = (dry + wet) * 0.5f;
                if (Water(middle)) wet = middle; else dry = middle;
            }
            top = wet;
            return true;
        }

        private static bool TryNearbySwimmingSurface(Vector2 shoulder, out float surface)
        {
            // Neighboring partial tiles can differ by nearly one tile in
            // height. Read their actual liquid boundary, not the tile top.
            if (TryWaterSurfaceTop(shoulder.X, shoulder.Y, out surface)) return true;
            return TryWaterSurfaceTop(shoulder.X, shoulder.Y - 8f, out surface)
                || TryWaterSurfaceTop(shoulder.X, shoulder.Y + 8f, out surface);
        }

        private void ResetLinkCableWaterSurface()
        {
            _waterSurfaceHeld = _waterSurfaceDownHeld = _waterSurfaceUpHeld = false;
            _waterSurfaceReleaseDirection = 0;
            _waterSurfaceResumeGravity = false;
            _waterSurfaceUpHoldTicks = 0;
            _waterShoreBlockedDirection = _waterShorePreviousInput = _waterShoreExitDirection = 0;
        }

        private void PrepareLinkCableWaterSurface(ref Vector2 input, bool jumpPressed, ref bool upHeld)
        {
            if (_waterSurfaceHeld && !TryNearbySwimmingSurface(SwimmingShoulderPoint(Projectile.position), out _))
                _waterSurfaceHeld = false;
            if (!_waterSurfaceHeld) return;
            bool downPressed = input.Y > 0f;
            bool upPressed = upHeld && !_waterSurfaceUpHeld;
            _waterSurfaceUpHoldTicks = upHeld ? _waterSurfaceUpHoldTicks + 1 : 0;
            if (jumpPressed || downPressed || upPressed || _waterSurfaceUpHoldTicks >= 60)
            {
                _waterSurfaceHeld = false;
                _waterSurfaceReleaseDirection = jumpPressed || upHeld ? -1 : 1;
                _waterSurfaceReleaseY = Projectile.position.Y;
                if (downPressed) _linkCableGravity = _waterSurfaceResumeGravity;
                if (jumpPressed) upHeld = false;
                return;
            }
            input.Y = 0f;
            upHeld = false;
            _linkCableGravity = false;
            _linkCableJumpHoldRemaining = 0;
            Projectile.velocity.Y = 0f;
        }

        private bool LimitLinkCableWaterSurface(Vector2 position, ref Vector2 velocity, out float targetY, bool downHeld)
        {
            targetY = position.Y;
            if (downHeld) return false;
            if (_waterSurfaceHeld)
            {
                if (TryNearbySwimmingSurface(SwimmingShoulderPoint(position + new Vector2(velocity.X, 0f)), out float surface))
                {
                    targetY = surface + 0.25f - SwimmingShoulderOffsetY;
                    velocity.Y = targetY - position.Y;
                    return true;
                }
                velocity.Y = 0f;
                return false;
            }
            float travel = velocity.Y;
            if (Math.Abs(travel) < 0.0001f) return false;
            // Space-driven ascent and dash launches pass through. Up flight
            // catches until a fresh press or one second of continued holding.
            if (travel < 0f && (_linkCableGravity || waterDashLaunching || waterDashDirection != 0))
                return false;
            if (_waterSurfaceReleaseDirection != 0)
            {
                bool leaving = Math.Sign(travel) == _waterSurfaceReleaseDirection;
                if (leaving && Math.Abs(position.Y - _waterSurfaceReleaseY) < 4f) return false;
                _waterSurfaceReleaseDirection = 0;
            }

            Vector2 nextColumn = position + new Vector2(velocity.X, 0f);
            Vector2 start = SwimmingShoulderPoint(nextColumn);
            bool previousWet = IsWater(start);
            int steps = Math.Clamp((int)Math.Ceiling(Math.Abs(travel) / 2f), 1, 256);
            float previous = 0f;
            for (int step = 1; step <= steps; step++)
            {
                float next = step / (float)steps;
                bool wet = IsWater(start + new Vector2(0, travel * next));
                bool crossing = travel > 0f ? !previousWet && wet : previousWet && !wet;
                if (!crossing) { previous = next; previousWet = wet; continue; }
                float low = previous, high = next;
                for (int refine = 0; refine < 8; refine++)
                {
                    float middle = (low + high) * 0.5f;
                    if (IsWater(start + new Vector2(0, travel * middle)) == previousWet) low = middle;
                    else high = middle;
                }
                targetY = position.Y + travel * (travel > 0f ? high : low) + 0.25f;
                // Reuse the fire form's actual wet-check rectangle so the stop
                // cannot count as head immersion at a sloping/custom water edge.
                bool honey = Collision.honey;
                bool headWet;
                try { headWet = Collision.WetCollision(new Vector2(nextColumn.X, targetY),
                    Projectile.width / 2, Projectile.height / 2); }
                finally { Collision.honey = honey; }
                if (headWet) return false;
                velocity.Y = targetY - position.Y;
                return true;
            }
            return false;
        }

        private bool CatchWaterSurfaceAfterCollision(Vector2 previousPosition, ref Vector2 position,
            ref Vector2 velocity, bool downHeld)
        {
            if (downHeld || _waterSurfaceReleaseDirection > 0 || waterDashDirection != 0 || waterDashLaunching
                || (velocity.Y < 0f && _linkCableGravity)
                || (!_waterSurfaceHeld && IsSwimmingDepth(previousPosition) && !IsAtSwimmingSurface(previousPosition))
                || !IsSwimmingDepth(position)) return false;
            // A native step/slope correction can enter water after the proposed
            // motion was checked. Find only the nearby top edge at the final X.
            Vector2 shoulder = SwimmingShoulderPoint(position);
            float range = Math.Clamp(Math.Max(SwimmingShoulderOffsetY,
                position.Y - previousPosition.Y + 2f), 16f, 48f);
            for (float rise = 1f; rise <= range; rise++)
            {
                if (IsWater(shoulder - new Vector2(0, rise))) continue;
                float dry = rise, wet = rise - 1f;
                for (int refine = 0; refine < 8; refine++)
                {
                    float middle = (dry + wet) * 0.5f;
                    if (IsWater(shoulder - new Vector2(0, middle))) wet = middle;
                    else dry = middle;
                }
                Vector2 target = new Vector2(position.X, position.Y - wet + 0.25f);
                Vector2 resolved = previousPosition, travel = target - previousPosition;
                SariaLinkCableMotion.MoveWithCollision(ref resolved, ref travel, Projectile.width, false, Projectile.spriteDirection);
                if (Vector2.DistanceSquared(resolved, target) > 0.04f)
                {
                    // At a bank, a diagonal correction can meet the tile side
                    // before clearing its top. Try the same native clearance
                    // upward first, then across, without skipping either test.
                    resolved = previousPosition;
                    travel = new Vector2(0f, target.Y - previousPosition.Y);
                    SariaLinkCableMotion.MoveWithCollision(ref resolved, ref travel, Projectile.width, false, Projectile.spriteDirection);
                    travel = new Vector2(target.X - resolved.X, 0f);
                    SariaLinkCableMotion.MoveWithCollision(ref resolved, ref travel, Projectile.width, false, Projectile.spriteDirection);
                }
                if (Vector2.DistanceSquared(resolved, target) > 0.04f || !IsAtSwimmingSurface(resolved)) return false;
                bool honey = Collision.honey;
                bool headWet;
                try { headWet = Collision.WetCollision(resolved, Projectile.width / 2, Projectile.height / 2); }
                finally { Collision.honey = honey; }
                if (headWet) return false;
                position = resolved;
                velocity.Y = 0f;
                _waterSurfaceCandidateY = resolved.Y;
                return true;
            }
            return false;
        }

        private void FinishLinkCableWaterSurface(bool reachedSurface)
        {
            if (!reachedSurface || Math.Abs(Projectile.position.Y - _waterSurfaceCandidateY) > 0.1f
                || !IsAtSwimmingSurface(Projectile.position))
            {
                _waterSurfaceHeld = false;
                return;
            }
            bool changed = !_waterSurfaceHeld;
            _waterSurfaceHeld = true;
            if (changed)
            {
                _waterSurfaceResumeGravity = _linkCableGravity;
                _waterSurfaceCatchTick = Main.GameUpdateCount;
                _waterSurfaceUpHoldTicks = 0;
            }
            _linkCableGravity = false;
            _linkCableJumpHoldRemaining = 0;
            _linkCableJumpsUsed = 0;
            Projectile.velocity.Y = 0f;
            if (changed) Projectile.netUpdate = true;
        }
    }
}
