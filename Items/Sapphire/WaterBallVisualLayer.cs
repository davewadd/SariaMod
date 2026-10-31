using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    // ai[0] is the parent's network identity, scoped by this layer's owner.
    // Projectile array slots are local to each client and must never be sent as links.
    public abstract class WaterBallVisualLayer : ModProjectile
    {
        private const int ParentArrivalGraceTicks = 120;
        private int parentSlot = -1;
        private int missingParentTicks;
        private bool hasResolvedParent;
        private WaterBall boundParent;

        public override bool ShouldUpdatePosition() => false;

        protected bool TryGetParent(out Projectile parent)
        {
            parent = Main.projectile.IndexInRange(parentSlot) ? Main.projectile[parentSlot] : null;
            if (MatchesParent(parent)) return true;
            parent = null;

            // Once bound, a removed/reused parent slot ends this visual. Do not
            // give an orphan a second grace window in which to adopt another ball.
            if (!hasResolvedParent)
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile candidate = Main.projectile[i];
                    if (!MatchesParent(candidate)) continue;
                    parent = candidate;
                    return true;
                }
            }

            missingParentTicks++;
            if (hasResolvedParent || missingParentTicks > ParentArrivalGraceTicks)
            {
                LogLink(hasResolvedParent ? "ParentRemoved" : "ParentArrivalTimeout");
                Projectile.Kill();
            }
            else if (missingParentTicks == 1)
            {
                LogLink("WaitingForParent");
            }
            return false;
        }

        internal bool MatchesParent(Projectile parent) => parent != null && parent.active
            && parent.ModProjectile is WaterBall && parent.owner == Projectile.owner
            && parent.identity >= 0 && (float)parent.identity == Projectile.ai[0]
            && (!hasResolvedParent || ReferenceEquals(parent.ModProjectile, boundParent));

        internal void SynchronizeWithParent(Projectile parent)
        {
            if (!MatchesParent(parent)) return;
            // Called by AI and just before composition. No animation advancement,
            // lifetime decisions, spawning or packet writes occur in this method.
            parentSlot = parent.whoAmI;
            if (!hasResolvedParent)
            {
                hasResolvedParent = true;
                boundParent = (WaterBall)parent.ModProjectile;
                LogLink("Bound");
            }
            missingParentTicks = 0;
            Projectile.Center = parent.Center;
            Projectile.velocity = Vector2.Zero;
            Projectile.rotation = parent.rotation;
            Projectile.scale = parent.scale;
            Projectile.gfxOffY = parent.gfxOffY;
            Projectile.timeLeft = parent.timeLeft;
            ApplyParentAppearance(parent);
        }

        protected virtual void ApplyParentAppearance(Projectile parent) { }

        private void LogLink(string stage) => SariaDebug.LogSilent("WaterBallVisualLink",
            $"stage={stage}, layer={Projectile.type}, slot={Projectile.whoAmI}, owner={Projectile.owner}, "
                + $"parentIdentity={Projectile.ai[0]}, parentSlot={parentSlot}, wait={missingParentTicks}, netMode={Main.netMode}.");
    }
}
