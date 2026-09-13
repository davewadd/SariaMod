using System;
using SariaMod.Items.Strange;

namespace SariaMod.Tests
{
    internal static class SariaLayerMaskMathTests
    {
        private static int _passed;

        private static void Assert(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("FAILED: " + name);

            _passed++;
            Console.WriteLine("PASS: " + name);
        }

        public static int Main()
        {
            Assert(
                SariaLayerMaskMath.GetFrameIndex(0, 6, 4) == 0
                    && SariaLayerMaskMath.GetFrameIndex(5, 6, 4) == 0
                    && SariaLayerMaskMath.GetFrameIndex(6, 6, 4) == 1
                    && SariaLayerMaskMath.GetFrameIndex(23, 6, 4) == 3
                    && SariaLayerMaskMath.GetFrameIndex(24, 6, 4) == 0,
                "four-frame StatLower timing loops correctly");

            Assert(
                SariaLayerMaskMath.GetFrameIndex(99, 0, 4) == 0
                    && SariaLayerMaskMath.GetFrameIndex(99, 6, 0) == 0,
                "invalid frame timing fails closed");

            byte[] singleLeftPixel =
            {
                255, 0, 0, 0,
                0, 0, 0, 0,
                0, 0, 0, 0,
                0, 0, 0, 0
            };
            byte[] rightMask = SariaLayerMaskMath.BuildUnionMask(
                singleLeftPixel,
                4,
                4,
                4,
                4,
                1f,
                1f,
                0f,
                0f,
                false);
            byte[] flippedMask = SariaLayerMaskMath.BuildUnionMask(
                singleLeftPixel,
                4,
                4,
                4,
                4,
                1f,
                1f,
                0f,
                0f,
                true);
            Assert(rightMask[0] == 255, "right-facing source keeps its left pixel");
            Assert(flippedMask[3] == 255, "left-facing source mirrors its pixel");

            byte[] offsetMask = SariaLayerMaskMath.BuildUnionMask(
                new byte[] { 255 },
                1,
                1,
                4,
                4,
                1f,
                1f,
                1f,
                -1f,
                false);
            Assert(offsetMask[1 * 4 + 3] == 255, "layer offsets land in the expected mask pixel");

            Assert(
                SariaLayerMaskMath.IsValidMask(new byte[] { 0, 255 })
                    && !SariaLayerMaskMath.IsValidMask(new byte[] { 255, 255 })
                    && !SariaLayerMaskMath.IsValidMask(new byte[] { 0, 0 }),
                "empty and full rectangles are rejected while partial silhouettes pass");

            byte[] composed = SariaLayerMaskMath.ComposeAlpha(
                new byte[] { 255, 255, 255 },
                new byte[] { 0, 255, 128 },
                255);
            Assert(
                composed[0] == 0 && composed[1] == 255 && composed[2] == 128,
                "effect alpha is multiplied by silhouette alpha");

            Console.WriteLine($"PASS: {_passed} Saria layer-mask math checks");
            return 0;
        }
    }
}
