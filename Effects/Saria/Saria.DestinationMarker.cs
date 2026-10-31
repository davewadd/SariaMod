using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // Owner-local presentation only. The navigation target remains intact after arrival.
        private Vector2 visibleLinkCableDestination;

        internal void ShowLinkCableDestinationMarker(Vector2 destination)
        {
            visibleLinkCableDestination = destination;
        }

        private bool ShouldDrawLinkCableDestinationMarker =>
            Main.myPlayer == Projectile.owner && _linkCableFollow
            && visibleLinkCableDestination != Vector2.Zero
            && visibleLinkCableDestination == _followMarkedPosition
            && !(SariaDebugUISystem.DebugEnabled && SariaDebugUISystem.HitboxVisible);

        private void UpdateLinkCableDestinationMarker()
        {
            if (Main.myPlayer != Projectile.owner || visibleLinkCableDestination == Vector2.Zero)
                return;

            if (!_linkCableFollow || visibleLinkCableDestination != _followMarkedPosition
                || (_followPath.Count == 0 && Vector2.DistanceSquared(SariaNavRef, _followMarkedPosition)
                    <= LinkCableArrivalDeadzone * LinkCableArrivalDeadzone))
            {
                visibleLinkCableDestination = Vector2.Zero;
            }
        }
    }
}
