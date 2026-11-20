using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.Graphics;

namespace SariaMod.TileGlow
{
    internal static class TileMaterialDraw
    {
        private static readonly byte[] quadrants = BuildQuadrants();
        private static byte[] BuildQuadrants()
        {
            var result = new byte[IceFrostMaterial.ShapeCount];
            for (int shape = 0; shape < result.Length; shape++)
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                if (IceFrostMaterial.Contains(shape, x, y)) result[shape] |= (byte)(1 << (x / 8 + y / 8 * 2));
            return result;
        }
        internal static bool HasArtwork(int shape, int x, int y) => (uint)shape < quadrants.Length
            && (quadrants[shape] & (1 << (x + y * 2))) != 0;
        internal static bool HasColor(in VertexColors colors) => (colors.TopLeftColor.PackedValue
            | colors.TopRightColor.PackedValue | colors.BottomLeftColor.PackedValue | colors.BottomRightColor.PackedValue) != 0;

        // DEBUG (2026-11-19): a full tile whose nine colors are within 2 of 255 of
        // what its four corners blend to is drawn as one quad with those corners,
        // instead of four. Most of a smooth glow is; its edges keep the four quads.
        internal static bool TryDrawSmooth(TileBatch batch, Texture2D texture, Vector2 position,
            Rectangle frame, int shape, ReadOnlySpan<Color> colors, out int submitted)
        {
            submitted = 0;
            if (shape != 0) return false;
            Color tl = colors[0], tr = colors[2], bl = colors[6], br = colors[8];
            if (!Between(colors[1], tl, tr) || !Between(colors[7], bl, br) || !Between(colors[3], tl, bl)
                || !Between(colors[5], tr, br) || !Between(colors[4], tl, br) || !Between(colors[4], tr, bl)) return false;
            var tint = new VertexColors(tl, tr, br, bl);
            if (!HasColor(in tint)) return true;
            TileMaterialBatch.Draw(batch, texture, new Vector4(position.X, position.Y, 16, 16), frame, tint);
            submitted = 1;
            return true;
        }

        // Whether middle is within 2 of halfway between the two ends, in every channel.
        private static bool Between(Color middle, Color a, Color b)
            => Math.Abs(middle.R * 2 - a.R - b.R) <= 4 && Math.Abs(middle.G * 2 - a.G - b.G) <= 4
                && Math.Abs(middle.B * 2 - a.B - b.B) <= 4 && Math.Abs(middle.A * 2 - a.A - b.A) <= 4;

        internal static bool TryDrawUniform(TileBatch batch, Texture2D texture, Vector2 position,
            Rectangle frame, int shape, bool nativeFrame, ReadOnlySpan<Color> colors, out int submitted)
        {
            submitted = 0;
            if (shape != 0 && shape != 5) return false;
            int start = shape == 0 ? 0 : 3;
            Color color = colors[start];
            bool uniform = true;
            for (int i = start + 1; i < 9; i++) if (colors[i] != color) { uniform = false; break; }
            if (!uniform)
            {
                bool rows = colors[3] == colors[4] && colors[4] == colors[5]
                    && colors[6] == colors[7] && colors[7] == colors[8]
                    && (shape == 5 || colors[0] == colors[1] && colors[1] == colors[2]);
                if (rows)
                {
                    for (int row = shape == 5 ? 1 : 0; row < 2; row++)
                    {
                        var tint = new VertexColors(colors[row * 3], colors[row * 3], colors[(row + 1) * 3], colors[(row + 1) * 3]);
                        if (!HasColor(in tint)) continue;
                        Rectangle part = nativeFrame ? new Rectangle(frame.X, frame.Y + row * 8, 16, 8) : frame;
                        TileMaterialBatch.Draw(batch, texture, new Vector4(position.X, position.Y + row * 8, 16, 8), part, tint);
                        submitted++;
                    }
                    return true;
                }
                bool columns = shape == 0 && colors[0] == colors[3] && colors[3] == colors[6]
                    && colors[1] == colors[4] && colors[4] == colors[7] && colors[2] == colors[5] && colors[5] == colors[8];
                if (!columns) return false;
                for (int column = 0; column < 2; column++)
                {
                    var tint = new VertexColors(colors[column], colors[column + 1], colors[column + 1], colors[column]);
                    if (!HasColor(in tint)) continue;
                    Rectangle part = nativeFrame ? new Rectangle(frame.X + column * 8, frame.Y, 8, 16) : frame;
                    TileMaterialBatch.Draw(batch, texture, new Vector4(position.X + column * 8, position.Y, 8, 16), part, tint);
                    submitted++;
                }
                return true;
            }
            if (color.PackedValue == 0) return true;
            int top = shape == 0 ? 0 : 8;
            Rectangle source = nativeFrame ? new Rectangle(frame.X, frame.Y + top, 16, 16 - top) : frame;
            TileMaterialBatch.Draw(batch, texture, new Vector4(position.X, position.Y + top, 16, 16 - top), source, new VertexColors(color));
            submitted = 1;
            return true;
        }
    }
}
