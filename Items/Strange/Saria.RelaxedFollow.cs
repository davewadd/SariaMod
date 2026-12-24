using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal static bool IsIndependentWorldAnchor(Projectile projectile, Player owner) =>
            owner.TryGetModPlayer(out FairyPlayer controls)
            && (controls.LinkCable || projectile.ModProjectile is Saria saria && (saria.RelaxedFollowing || saria.FreeRoaming));

        public bool RelaxedFollowEnabled { get; private set; }
        internal bool RelaxedFollowing => RelaxedFollowEnabled && !Cursed && !_linkCableManual && !_linkCableFollow && !FreeRoaming;

        internal void ToggleRelaxedFollow()
        {
            if (Main.myPlayer != Projectile.owner) return;
            if (!RelaxedFollowEnabled && !Cursed)
            {
                Main.player[Projectile.owner].Fairy().LinkCableTarget = Vector2.Zero;
                _linkCableFollow = _linkCableManual = false;
            }
            if (!RelaxedFollowEnabled) SetRoamOrder(SariaRoamOrder.Off);
            SetRelaxedFollow(!RelaxedFollowEnabled);
        }

        private void SetRelaxedFollow(bool enabled)
        {
            if (RelaxedFollowEnabled == enabled) return;
            RelaxedFollowEnabled = enabled;
            ResetFollowTrail();
            Follow = Cursed || RelaxedFollowing;
            Projectile.netUpdate = true;
        }

        private void ResetFollowTrail()
        {
            _followTrailDots.Clear();
            _followTrailDistAccum = 0f;
            _followTrailLastPos = Vector2.Zero;
            _followTrailNextNumber = 1;
            _playerVisibleToSaria = false;
            _followPath.Clear();
            _followPathIndex = _followPathTimer = 0;
            _followPathLastGoal = _followMarkedPosition = Vector2.Zero;
            _followMarkedNumber = -1;
            _followSight = false;
            _pathTeleportTimer = _idleTeleportTimer = _inWallTeleportTimer = 0;
            _pathTeleportTarget = _idleTeleportTarget = _inWallEscapeTarget = Vector2.Zero;
            _inWallStuckTimer = _tpActiveDuration = 0;
            SetFollowPlatformDrop(-1);
        }
    }
}
