using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Permanent position data extracted from the global attack-arm marker sheets.
    /// The data is shared by every Saria form, including the bug form.
    /// </summary>
    internal static class SariaAttackMarkedSpot
    {
        private const int MarkerFrameCount = 99;
        private static readonly Vector2 MarkerSheetCenter = new Vector2(64f, 40f);

        // These are the exact centers of the authored 2x2 marker dots in each
        // 128x80 animation frame. A missing entry means that frame has no marker.
        private static readonly Vector2?[] LeftMarkerCenters = CreateMarkers(
            (45, new Vector2(82.5f, 28.5f)),
            (46, new Vector2(56.5f, 54.5f)),
            (47, new Vector2(42.5f, 52.5f)),
            (48, new Vector2(32.5f, 50.5f)),
            (49, new Vector2(18.5f, 44.5f)),
            (50, new Vector2(14.5f, 36.5f)),
            (51, new Vector2(16.5f, 40.5f)),
            (52, new Vector2(18.5f, 42.5f)));

        private static readonly Vector2?[] RightMarkerCenters = CreateMarkers(
            (45, new Vector2(44.5f, 28.5f)),
            (46, new Vector2(70.5f, 54.5f)),
            (47, new Vector2(84.5f, 52.5f)),
            (48, new Vector2(94.5f, 50.5f)),
            (49, new Vector2(108.5f, 44.5f)),
            (50, new Vector2(112.5f, 36.5f)),
            (51, new Vector2(110.5f, 40.5f)),
            (52, new Vector2(108.5f, 42.5f)));

        internal static bool TryGetMarkedSpotPosition(Projectile saria, out Vector2 position)
        {
            return TryGetMarkedSpotPosition(saria, saria?.frame ?? -1, out position);
        }

        internal static bool TryGetMarkedSpotPosition(
            Projectile saria,
            int frame,
            out Vector2 position)
        {
            position = default;
            if (!TryGetMarkerCenter(saria, frame, out Vector2 markerCenter))
                return false;

            position = ToWorldPosition(saria, markerCenter);
            return true;
        }

        internal static bool TryGetInterpolatedMarkedSpotPosition(
            Projectile saria,
            float framePosition,
            out Vector2 position)
        {
            position = default;
            if (saria == null || saria.ModProjectile is not Saria)
                return false;

            int lowerFrame = (int)MathF.Floor(framePosition);
            int upperFrame = (int)MathF.Ceiling(framePosition);
            if (!TryGetMarkerCenter(saria, lowerFrame, out Vector2 lowerMarker))
                return false;

            if (upperFrame == lowerFrame
                || !TryGetMarkerCenter(saria, upperFrame, out Vector2 upperMarker))
            {
                position = ToWorldPosition(saria, lowerMarker);
                return true;
            }

            float progress = MathHelper.Clamp(framePosition - lowerFrame, 0f, 1f);
            progress = progress * progress * (3f - 2f * progress);
            Vector2 lowerPosition = ToWorldPosition(saria, lowerMarker);
            Vector2 upperPosition = ToWorldPosition(saria, upperMarker);
            position = Vector2.Lerp(lowerPosition, upperPosition, progress);
            return true;
        }

        internal static bool TryGetLastMarkedFrame(
            Projectile saria,
            out int lastFrame)
        {
            lastFrame = -1;
            if (saria == null || saria.ModProjectile is not Saria)
                return false;

            Vector2?[] markers = saria.spriteDirection == 1
                ? RightMarkerCenters
                : LeftMarkerCenters;
            for (int frame = markers.Length - 1; frame >= 0; frame--)
            {
                if (markers[frame].HasValue)
                {
                    lastFrame = frame;
                    return true;
                }
            }

            return false;
        }

        internal static bool TryGetMarkedProjectileSpawnPosition(
            Projectile saria,
            out Vector2 position)
        {
            if (TryGetMarkedSpotPosition(saria, out Vector2 markedCenter))
            {
                position = markedCenter;
                return true;
            }

            position = default;
            return false;
        }

        internal static bool TryGetMarkedDustPosition(Projectile saria, out Vector2 position)
        {
            return TryGetMarkedSpotPosition(saria, out position);
        }

        private static Vector2?[] CreateMarkers(params (int frame, Vector2 center)[] entries)
        {
            Vector2?[] markers = new Vector2?[MarkerFrameCount];
            foreach ((int frame, Vector2 center) entry in entries)
            {
                if (entry.frame >= 0 && entry.frame < markers.Length)
                    markers[entry.frame] = entry.center;
            }

            return markers;
        }

        private static bool TryGetMarkerCenter(
            Projectile saria,
            int frame,
            out Vector2 markerCenter)
        {
            markerCenter = default;
            if (saria == null
                || saria.ModProjectile is not Saria
                || frame < 0
                || frame >= MarkerFrameCount)
            {
                return false;
            }

            Vector2? marker = (saria.spriteDirection == 1
                ? RightMarkerCenters
                : LeftMarkerCenters)[frame];
            if (!marker.HasValue)
                return false;

            markerCenter = marker.Value;
            return true;
        }

        private static Vector2 ToWorldPosition(
            Projectile saria,
            Vector2 markerCenter)
        {
            Vector2 offset = (markerCenter - MarkerSheetCenter) * saria.scale;
            return saria.Center
                + new Vector2(0f, saria.gfxOffY)
                + offset.RotatedBy(saria.rotation);
        }
    }
}
