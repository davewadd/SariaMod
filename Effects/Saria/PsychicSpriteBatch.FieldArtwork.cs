using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        internal const int Soft3 = 20, Soft4 = 21, Soft6 = 22, Soft7 = 23, SoftLeft9 = 24, SoftRight10 = 25;

        private static void CopySoftFieldArtwork(Color[] data)
        {
            ReadOnlySpan<int> sources = stackalloc int[] { 3, 4, 6, 7, Left9, Right10 };
            ReadOnlySpan<int> weights = stackalloc int[] { 1, 8, 28, 56, 70, 56, 28, 8, 1 };
            const int size = 88;
            var horizontal = new Color[size * size];
            for (int variant = 0; variant < sources.Length; variant++)
            {
                int source = sources[variant], id = Soft3 + variant;
                int sx = (source - 1) % 4 * Cell + 12, sy = (source - 1) / 4 * Cell + 12;
                int dx = (id - 1) % 4 * Cell + 12, dy = (id - 1) / 4 * Cell + 12;
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    int r = 0, g = 0, b = 0, a = 0;
                    for (int tap = -4; tap <= 4; tap++)
                    {
                        if ((uint)(x + tap) >= size) continue;
                        Color c = data[(sy + y) * AtlasWidth + sx + x + tap]; int w = weights[tap + 4];
                        r += c.R * w; g += c.G * w; b += c.B * w; a += c.A * w;
                    }
                    horizontal[y * size + x] = new Color((r + 128) >> 8, (g + 128) >> 8, (b + 128) >> 8, (a + 128) >> 8);
                }
                int minX = size, minY = size, maxX = -1, maxY = -1;
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    int r = 0, g = 0, b = 0, a = 0;
                    for (int tap = -4; tap <= 4; tap++)
                    {
                        if ((uint)(y + tap) >= size) continue;
                        Color c = horizontal[(y + tap) * size + x]; int w = weights[tap + 4];
                        r += c.R * w; g += c.G * w; b += c.B * w; a += c.A * w;
                    }
                    Color pixel = new((r + 128) >> 8, (g + 128) >> 8, (b + 128) >> 8, (a + 128) >> 8);
                    data[(dy + y) * AtlasWidth + dx + x] = pixel;
                    if (pixel.A == 0) continue;
                    minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                }
                dimensions[id] = new Vector2(size);
                bounds[id] = new Vector4(dx / (float)AtlasWidth, dy / (float)AtlasHeight, size / (float)AtlasWidth, size / (float)AtlasHeight);
                artworkBounds[id] = maxX < 0 ? new Vector4(0, 0, 1, 1) : new Vector4(Math.Max(0, minX - 1) / (float)size,
                    Math.Max(0, minY - 1) / (float)size, Math.Min(size, maxX + 2) / (float)size, Math.Min(size, maxY + 2) / (float)size);
            }
        }
    }
}
