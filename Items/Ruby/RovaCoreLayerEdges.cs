using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;

namespace SariaMod.Items.Ruby
{
    internal static class RovaCoreLayerEdges
    {
        internal static Texture2D CreateTexture(Texture2D source)
        {
            Color[] pixels = new Color[source.Width * source.Height];
            source.GetData(pixels);
            SoftenEdges(pixels, source.Width, source.Height);
            // Leave room for the live edge displacement beyond the original sprite rectangle.
            const int padding = 4;
            int width = source.Width + padding * 2;
            int height = source.Height + padding * 2;
            Color[] padded = new Color[width * height];
            for (int y = 0; y < source.Height; y++)
                Array.Copy(pixels, y * source.Width, padded, (y + padding) * width + padding, source.Width);
            Texture2D texture = new Texture2D(source.GraphicsDevice, width, height);
            texture.SetData(padded);
            return texture;
        }

        // Cache a narrow opacity feather in memory; the editable PNG stays untouched.
        internal static void SoftenEdges(Color[] pixels, int width, int height)
        {
            int[] distance = new int[pixels.Length];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                distance[index] = pixels[index].A == 0 ? 0
                    : x == 0 || y == 0 || x == width - 1 || y == height - 1 ? 1 : 3;
                if (x > 0) distance[index] = Math.Min(distance[index], distance[index - 1] + 1);
                if (y > 0) distance[index] = Math.Min(distance[index], distance[index - width] + 1);
            }

            for (int y = height - 1; y >= 0; y--)
            for (int x = width - 1; x >= 0; x--)
            {
                int index = y * width + x;
                if (x < width - 1) distance[index] = Math.Min(distance[index], distance[index + 1] + 1);
                if (y < height - 1) distance[index] = Math.Min(distance[index], distance[index + width] + 1);
                if (distance[index] > 0 && distance[index] < 3)
                    pixels[index] *= distance[index] == 1 ? 0.65f : 0.85f;
            }
        }
    }
}
