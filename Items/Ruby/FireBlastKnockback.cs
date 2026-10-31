using Microsoft.Xna.Framework;
using Terraria;
using SariaMod.Netcode;

namespace SariaMod.Items.Ruby
{
    internal struct FireBlastKnockback
    {
        private NPC pendingTarget;
        private Vector2 velocityBeforeHit;
        private Vector2 direction;

        internal void Begin(NPC target, Vector2 away, ref int hitDirection)
        {
            pendingTarget = target;
            velocityBeforeHit = target.velocity;
            direction = away.SafeNormalize(-Vector2.UnitY);
            hitDirection = direction.X < 0f ? -1 : 1;
        }

        internal void Complete(Projectile source, NPC target)
        {
            if (!ReferenceEquals(target, pendingTarget)) return;
            pendingTarget = null;
            if (target.knockBackResist <= 0f) return;
            // Retain the native hit's strength, critical scaling and resistance.
            // Only redirect the impulse, preserving the enemy's previous motion.
            Vector2 nativeImpulse = target.velocity - velocityBeforeHit;
            float strength = nativeImpulse.Length();
            if (strength <= 0f) return;
            target.velocity = velocityBeforeHit + direction * strength;
            target.netUpdate = true;
            FireBlastKnockbackNetworking.Send(source, target, nativeImpulse);
        }
    }
}
