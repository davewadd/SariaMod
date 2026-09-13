using System;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Graphics-independent math used by the reusable Saria layer mask system.
    /// Keeping these operations free of XNA types makes direction and alpha
    /// regressions testable without launching tModLoader.
    /// </summary>
    public static class SariaLayerMaskMath
    {
        public static int GetFrameIndex(ulong animationTick, int ticksPerFrame, int frameCount)
        {
            if (frameCount <= 0 || ticksPerFrame <= 0)
                return 0;

            return (int)(animationTick / (ulong)ticksPerFrame) % frameCount;
        }

        public static bool IsValidMask(byte[] alpha)
        {
            if (alpha == null || alpha.Length == 0)
                return false;

            bool hasVisible = false;
            bool hasTransparent = false;
            for (int i = 0; i < alpha.Length; i++)
            {
                if (alpha[i] > 0)
                    hasVisible = true;
                else
                    hasTransparent = true;

                if (hasVisible && hasTransparent)
                    return true;
            }

            return false;
        }

        public static byte[] BuildUnionMask(
            byte[] sourceAlpha,
            int sourceWidth,
            int sourceHeight,
            int maskWidth,
            int maskHeight,
            float scaleX,
            float scaleY,
            float offsetX,
            float offsetY,
            bool flipHorizontally)
        {
            if (sourceAlpha == null
                || sourceWidth <= 0
                || sourceHeight <= 0
                || sourceAlpha.Length != sourceWidth * sourceHeight
                || maskWidth <= 0
                || maskHeight <= 0)
            {
                return Array.Empty<byte>();
            }

            byte[] maskAlpha = new byte[maskWidth * maskHeight];
            float centerX = maskWidth * 0.5f + offsetX * scaleX;
            float centerY = maskHeight * 0.5f + offsetY * scaleY;

            for (int y = 0; y < sourceHeight; y++)
            {
                for (int x = 0; x < sourceWidth; x++)
                {
                    int sourceX = flipHorizontally ? sourceWidth - 1 - x : x;
                    byte sourceValue = sourceAlpha[y * sourceWidth + sourceX];
                    if (sourceValue == 0)
                        continue;

                    int maskX = (int)MathF.Floor(
                        centerX + ((x + 0.5f) - sourceWidth * 0.5f) * scaleX);
                    int maskY = (int)MathF.Floor(
                        centerY + ((y + 0.5f) - sourceHeight * 0.5f) * scaleY);
                    if (maskX < 0 || maskX >= maskWidth || maskY < 0 || maskY >= maskHeight)
                        continue;

                    int index = maskY * maskWidth + maskX;
                    int existing = maskAlpha[index];
                    int combined = existing + ((255 - existing) * sourceValue + 127) / 255;
                    maskAlpha[index] = (byte)combined;
                }
            }

            return maskAlpha;
        }

        public static byte[] ComposeAlpha(
            byte[] effectAlpha,
            byte[] maskAlpha,
            byte tintAlpha)
        {
            if (effectAlpha == null
                || maskAlpha == null
                || effectAlpha.Length != maskAlpha.Length)
            {
                return Array.Empty<byte>();
            }

            byte[] result = new byte[effectAlpha.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = (byte)(effectAlpha[i] * tintAlpha / 255 * maskAlpha[i] / 255);

            return result;
        }
    }
}
