using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// The legs sheet ({n}SariaLegs) holds 5 leg poses, then the 4 walking legs (slots 6 to 9), the
    /// running and flying up legs (slot 10) and the falling legs (slot 11). Slots 6 to 11 are read
    /// directly by SariaBodyComposite for the movement frames, not through here. The poses: apart, together,
    /// crossed, one leg with a bent foot, one leg. Each pose sits where it does in its main old
    /// frame (B1, B6, B7, B8, B11).
    /// Everything that picks a legs frame still uses the old frame numbers (B1 to B18, 0 based
    /// here): the idle leg states, the sneeze and charging rows and the eating Legs row. This turns
    /// an old frame into its pose and how far the pose is moved down (full size, negative is up),
    /// so every frame looks exactly like the old 18 frame sheet. SariaLegComposite uses it to rebuild
    /// the 18 frame sheet for the idle legs; the body and eating builds use it while they build.
    /// Nothing here is synced.
    /// See Learning/SariaEatingAnimationSetup.txt, "Legs sheet: 5 leg poses instead of 18 frames".
    /// </summary>
    internal static class SariaLegPoses
    {
        internal const int Poses = 5;
        internal const int Slots = 11;
        internal const int OldFrames = 18;   // the old legs frames B1 to B18 (SariaLegComposite rebuilds them)
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;

        private static readonly int[] PoseOf = { 0, 0, 0, 0, 0, 1, 2, 3, 3, 3, 4, 3, 3, 1, 0, 0, 3, 1 };
        private static readonly int[] DownOf = { 0, 2, 2, 2, 0, 0, 0, 0, -2, 0, 0, 0, -2, 0, 2, 2, 0, 0 };

        private static int Clamp(int frame) => Math.Clamp(frame, 0, PoseOf.Length - 1);

        /// <summary>The 0 based pose slot for an old legs frame.</summary>
        internal static int Pose(int frame) => PoseOf[Clamp(frame)];

        /// <summary>How far the pose is moved down for an old legs frame, in full size pixels.</summary>
        internal static int Down(int frame) => DownOf[Clamp(frame)];

        /// <summary>The pixel at x, y of an old legs frame, read from the pose sheet.</summary>
        internal static Color Sample(Color[] legs, int frame, int x, int y)
        {
            int sy = y - Down(frame);
            int slot = Pose(frame);
            if (legs == null || sy < 0 || sy >= FrameHeight || (slot + 1) * FramePixels > legs.Length)
                return Color.Transparent;
            return legs[slot * FramePixels + sy * FrameWidth + x];
        }

        /// <summary>The packed pixel at x, y of an old legs frame, read from the pose sheet.</summary>
        internal static uint Sample(uint[] legs, int frame, int x, int y)
        {
            int sy = y - Down(frame);
            int slot = Pose(frame);
            if (legs == null || sy < 0 || sy >= FrameHeight || (slot + 1) * FramePixels > legs.Length)
                return 0u;
            return legs[slot * FramePixels + sy * FrameWidth + x];
        }
    }
}
