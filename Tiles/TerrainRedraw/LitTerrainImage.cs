using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics;

namespace SariaMod.Tiles.TerrainRedraw
{
    // Tile sized pieces of art and their light. Terraria lights a tile by drawing it as
    // up to nine tinted sprites (4, 8 and 4 pixels wide and tall), about 100,000 sprites
    // for a full screen. Here each tile is one untinted quad, and the tints are a small
    // image with four by four pixels per tile, multiplied with the art in one go: art
    // times tint is what each of Terraria's sprites comes to.
    internal sealed class LitTerrainImage : IDisposable
    {
        private const int PixelsPerTile = 4;
        private static readonly VertexColors untinted = new(Color.White);
        // What is drawn times what is there.
        private static readonly BlendState multiply = new()
        {
            ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.Zero,
            AlphaSourceBlend = Blend.DestinationAlpha, AlphaDestinationBlend = Blend.Zero
        };

        private readonly TerrainQuads quads = new();
        private Texture2D light;
        private uint[] lights = Array.Empty<uint>();
        private int columns, rows;

        private int Pitch => columns * PixelsPerTile;

        internal void Begin(int columns, int rows, int maximumTiles)
        {
            this.columns = columns; this.rows = rows;
            quads.Begin(maximumTiles + 1);
            int pixels = columns * rows * PixelsPerTile * PixelsPerTile;
            if (lights.Length < pixels) lights = new uint[pixels];
        }

        internal int AddRun(Texture2D texture, int count) => quads.AddRun(texture, count);

        // This piece of the run's texture on this tile. A texel is one over the texture's size.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetTile(int quad, int column, int row, int sourceX, int sourceY, float texelX, float texelY)
            => quads.SetQuad(quad, new Rectangle(column * 16, row * 16, 16, 16), sourceX * texelX, sourceY * texelY,
                (sourceX + 16) * texelX, (sourceY + 16) * texelY, untinted);

        // The tints of one tile, a row of four pixels at a time.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetLight(int column, int row, Vector128<uint> first, Vector128<uint> second, Vector128<uint> third, Vector128<uint> fourth)
        {
            int pitch = Pitch, start = row * PixelsPerTile * pitch + column * PixelsPerTile;
            Span<uint> tile = lights.AsSpan(start, 3 * pitch + PixelsPerTile);
            Write(tile, 0, first); Write(tile, pitch, second); Write(tile, 2 * pitch, third); Write(tile, 3 * pitch, fourth);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Write(Span<uint> pixels, int start, Vector128<uint> four)
            => Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref pixels.Slice(start, PixelsPerTile)[0]), four);

        // For art with holes: the art, then its light over the whole area, which must
        // still be empty in the current target. A light of zero erases its tile.
        internal void DrawArtThenLight(int left, int top)
        {
            int art = Finish(left, top);
            quads.DrawRuns(0, art, BlendState.AlphaBlend, SamplerState.PointClamp);
            quads.DrawRuns(art, 1, multiply, SamplerState.PointClamp);
        }

        // For art with no holes, over anything: the light first, then the art on it. A
        // light of zero leaves what is there, and its tile must have no art.
        internal void DrawLightThenArt(int left, int top)
        {
            int art = Finish(left, top);
            quads.DrawRuns(art, 1, BlendState.AlphaBlend, SamplerState.PointClamp);
            quads.DrawRuns(0, art, multiply, SamplerState.PointClamp);
        }

        // Adds the light as the last run. Returns how many runs of art come before it.
        private int Finish(int left, int top)
        {
            int height = rows * PixelsPerTile;
            if (light == null || light.Width < Pitch || light.Height < height)
            {
                light?.Dispose();
                // A few tiles to spare: the view is a tile wider or taller at some camera positions.
                light = new Texture2D(Main.instance.GraphicsDevice, Pitch + PixelsPerTile * 8, height + PixelsPerTile * 8, false, SurfaceFormat.Color);
            }
            light.SetData(0, new Rectangle(0, 0, Pitch, height), lights, 0, Pitch * height);
            int art = quads.RunCount;
            quads.SetQuad(quads.AddRun(light, 1), new Rectangle(0, 0, columns * 16, rows * 16), 0f, 0f,
                Pitch / (float)light.Width, height / (float)light.Height, untinted);
            quads.Upload(left, top);
            return art;
        }

        public void Dispose()
        {
            quads.Dispose(); light?.Dispose();
        }
    }
}
