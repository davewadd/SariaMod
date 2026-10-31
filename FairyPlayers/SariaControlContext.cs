using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod
{
    // Shared spatial reference for player-owned projectiles. LinkCable already
    // syncs through FairyPlayer; resolving this context adds no network state.
    internal readonly struct SariaControlContext
    {
        private readonly Terraria.Entity fallback;
        internal Player Owner { get; }
        internal bool IsLinkCable { get; }
        internal Projectile Saria { get; }
        internal Terraria.Entity Subject => IsLinkCable && Saria != null ? (Terraria.Entity)Saria : fallback ?? Owner;
        internal Vector2 Center => Subject.Center;
        internal Rectangle Hitbox => Subject.Hitbox;

        private SariaControlContext(Player owner, bool isLinkCable, Projectile saria,
            Terraria.Entity fallback = null)
        {
            Owner = owner;
            IsLinkCable = isLinkCable;
            Saria = saria;
            this.fallback = fallback;
        }

        internal static SariaControlContext ForProjectile(Projectile projectile)
        {
            // Unowned/hostile projectiles have no player control context.
            if (projectile.owner < 0 || projectile.owner >= Main.maxPlayers)
                return new SariaControlContext(null, false, null, projectile);

            Player owner = Main.player[projectile.owner];
            return Resolve(owner, owner.GetModPlayer<FairyPlayer>(), projectile);
        }

        internal static SariaControlContext Resolve(Player owner, FairyPlayer controls,
            Projectile candidate = null)
        {
            if (!controls.LinkCable)
                return new SariaControlContext(owner, false, null);

            // A Saria caller can supply herself. Other projectiles find their
            // owner's Saria locally, since projectile slots differ across peers.
            if (candidate == null || !candidate.active || candidate.owner != owner.whoAmI
                || candidate.type != ModContent.ProjectileType<Saria>())
                controls.TryGetOwnedSaria(out _, out candidate);

            // Keep the Link Cable flag even if Saria has despawned or her spawn
            // packet has not arrived yet; use the owner as a safe spatial fallback.
            return new SariaControlContext(owner, true, candidate);
        }
    }
}
