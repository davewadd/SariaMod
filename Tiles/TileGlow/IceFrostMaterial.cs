using System;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    // A material for ordinary solid terrain, not a copy of native tile artwork.
    // Six occupancy shapes and sixteen world phases. Boundary opacity is vertex
    // data, not a binary texture choice, so neighbor changes can fade continuously.
    internal static class IceFrostMaterial
    {
        internal const int ShapeCount = 6;
        internal const int PhaseCount = 16;
        internal const int FrameSize = 18; //16 pixels with a transparent one-pixel gutter.
        internal const int AtlasColumns = 16;
        internal const int AtlasWidth = AtlasColumns * FrameSize;
        internal const int AtlasHeight = ShapeCount * PhaseCount / AtlasColumns * FrameSize;

        internal struct Grid
        {
            public float Center;
            public Vector4 Edges; //Left,right,top,bottom.
            public Vector4 Corners; //Top-left,top-right,bottom-left,bottom-right.

            public float At(int x, int y) => y == 1
                ? x == 1 ? Center : x == 0 ? Edges.X : Edges.Y
                : x == 1 ? y == 0 ? Edges.Z : Edges.W
                : y == 0 ? x == 0 ? Corners.X : Corners.Y
                : x == 0 ? Corners.Z : Corners.W;

            internal static Grid Lerp(Grid a, Grid b, float blend) => new Grid
            {
                Center = MathHelper.Lerp(a.Center, b.Center, blend),
                Edges = Vector4.Lerp(a.Edges, b.Edges, blend),
                Corners = Vector4.Lerp(a.Corners, b.Corners, blend)
            };
        }

        internal static float Opacity(float strength, float crest) =>
            MathHelper.Clamp(strength, 0f, 1f) * MathHelper.Lerp(0.38f, 0.66f, MathHelper.Clamp(crest, 0f, 1f));

        internal static Rectangle Source(int tileX, int tileY, int shape)
        {
            int phase = (tileX & 3) + (tileY & 3) * 4;
            int index = shape * PhaseCount + phase;
            return new Rectangle(index % AtlasColumns * FrameSize + 1,
                index / AtlasColumns * FrameSize + 1, 16, 16);
        }

        internal static bool Contains(int shape, int x, int y)
        {
            if ((uint)x >= 16 || (uint)y >= 16) return false;
            // The installed native slope renderer uses two-pixel-wide strips.
            // Match those silhouettes rather than guessing a source-frame sprite.
            return shape switch
            {
                0 => true,
                1 => y >= (x / 2) * 2,
                2 => y >= ((15 - x) / 2) * 2,
                3 => y < 16 - (x / 2) * 2,
                4 => y < 16 - ((15 - x) / 2) * 2,
                5 => y >= 8,
                _ => false
            };
        }

        private static uint Grain(int x, int y)
        {
            uint hash = (uint)(x & 63) * 374761393u + (uint)(y & 63) * 668265263u;
            hash = (hash ^ (hash >> 13)) * 1274126177u;
            return hash ^ (hash >> 16);
        }

        internal static Color Pattern(int worldX, int worldY)
        {
            // Fine ice grain and short branching facets. Coordinates span a4x4tile
            // repeat, so neither noise nor facets restart on each tile boundary.
            int x = worldX & 63, y = worldY & 63;
            float grain = (Grain(x, y) & 255) / 255f;
            bool facet = ((x + y * 2) & 15) <= 1 && ((x / 8 + y / 8) & 1) == 0;
            bool branch = ((x * 2 - y) & 15) == 0 && ((x + y) & 7) < 3;
            bool crystal = facet || branch;
            Color ice = crystal ? new Color(226, 248, 255)
                : Color.Lerp(new Color(92, 163, 219), new Color(157, 207, 244), grain);
            // White is reserved for sparse branches. Blue recesses and lower body
            // opacity keep native texture contrast even at the traveling crest.
            return ice * (crystal ? 0.95f : 0.60f + grain * 0.25f);
        }

        internal static Color Pixel(int tileX, int tileY, int shape, int x, int y) =>
            Contains(shape, x, y) ? Pattern(tileX * 16 + x, tileY * 16 + y)
                : Color.Transparent;

        internal static Color[] CreatePixels()
        {
            var pixels = new Color[AtlasWidth * AtlasHeight];
            for (int shape = 0; shape < ShapeCount; shape++)
            for (int phaseY = 0; phaseY < 4; phaseY++)
            for (int phaseX = 0; phaseX < 4; phaseX++)
            {
                Rectangle source = Source(phaseX, phaseY, shape);
                for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    pixels[(source.Y + y) * AtlasWidth + source.X + x] = Pixel(phaseX, phaseY, shape, x, y);
            }
            return pixels;
        }
    }
}
