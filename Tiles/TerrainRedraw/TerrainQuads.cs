using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.TileGlow;
using Terraria;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace SariaMod.Tiles.TerrainRedraw
{
    // Pieces of terrain art gathered into one vertex buffer and drawn one run of the
    // same texture at a time, unrotated and unscaled, as SpriteBatch would draw them.
    internal sealed class TerrainQuads : IDisposable
    {
        private const int QuadsPerDraw = 16384;

        private struct Run
        {
            internal Texture2D Texture;
            internal int First, Count;
        }

        private readonly GraphicsDevice device = Main.instance.GraphicsDevice;
        private readonly Effect effect;
        private readonly IndexBuffer indices;
        private readonly List<Run> runs = new();
        private DynamicVertexBuffer buffer;
        private VertexPositionColorTexture[] vertices = Array.Empty<VertexPositionColorTexture>();
        private int quads;

        internal TerrainQuads()
        {
            // Its Native pass is a texture times the vertex color.
            effect = ModContent.Request<Effect>("SariaMod/Effects/HeatMoltenTerrain", AssetRequestMode.ImmediateLoad).Value;
            var corners = new ushort[QuadsPerDraw * 6];
            for (int quad = 0; quad < QuadsPerDraw; quad++)
            {
                int vertex = quad * 4, index = quad * 6;
                corners[index] = (ushort)vertex; corners[index + 1] = (ushort)(vertex + 1); corners[index + 2] = (ushort)(vertex + 2);
                corners[index + 3] = (ushort)(vertex + 1); corners[index + 4] = (ushort)(vertex + 3); corners[index + 5] = (ushort)(vertex + 2);
            }
            indices = new IndexBuffer(device, IndexElementSize.SixteenBits, corners.Length, BufferUsage.WriteOnly);
            indices.SetData(corners);
        }

        internal void Begin(int maximumQuads)
        {
            quads = 0;
            runs.Clear();
            if (vertices.Length < maximumQuads * 4) vertices = new VertexPositionColorTexture[maximumQuads * 4];
        }

        // Room for this many pieces of one texture. Returns the first, to fill with SetQuad.
        internal int AddRun(Texture2D texture, int count)
        {
            runs.Add(new Run { Texture = texture, First = quads, Count = count });
            quads += count;
            return quads - count;
        }

        // Room for one more piece after the last, for art whose order matters.
        internal int Append(Texture2D texture)
        {
            Span<Run> added = CollectionsMarshal.AsSpan(runs);
            if (added.Length == 0 || added[^1].Texture != texture) return AddRun(texture, 1);
            added[^1].Count++;
            return quads++;
        }

        // The depth only matters to effects that read it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetQuad(int quad, Rectangle area, float left, float top, float right, float bottom, in VertexColors colors, float depth = 0f)
        {
            Span<VertexPositionColorTexture> corners = vertices.AsSpan(quad * 4, 4);
            float x = area.X, y = area.Y, farX = area.X + area.Width, farY = area.Y + area.Height;
            Set(ref corners[0], x, y, depth, left, top, colors.TopLeftColor);
            Set(ref corners[1], farX, y, depth, right, top, colors.TopRightColor);
            Set(ref corners[2], x, farY, depth, left, bottom, colors.BottomLeftColor);
            Set(ref corners[3], farX, farY, depth, right, bottom, colors.BottomRightColor);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Set(ref VertexPositionColorTexture vertex, float x, float y, float z, float u, float v, Color color)
        {
            vertex.Position.X = x; vertex.Position.Y = y; vertex.Position.Z = z;
            vertex.Color = color;
            vertex.TextureCoordinate.X = u; vertex.TextureCoordinate.Y = v;
        }

        // Sends the filled quads to the card and readies it to draw them into the
        // current target, moved by this many pixels, as they are or through an effect.
        internal void Upload(int left, int top, Effect through = null) => Upload(Matrix.CreateTranslation(left, top, 0f), through);

        internal void Upload(Matrix transform, Effect through = null)
        {
            if (quads == 0) return;
            if (buffer == null || buffer.VertexCount < quads * 4)
            {
                buffer?.Dispose();
                buffer = new DynamicVertexBuffer(device, typeof(VertexPositionColorTexture), quads * 5, BufferUsage.WriteOnly);
            }
            buffer.SetData(vertices, 0, quads * 4, SetDataOptions.Discard);
            Viewport view = device.Viewport;
            Effect used = through ?? effect;
            used.Parameters["MatrixTransform"].SetValue(IceObjectFrostMath.Projection(transform, view.Width, view.Height));
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            device.SetVertexBuffer(buffer);
            device.Indices = indices;
            (through == null ? used.CurrentTechnique.Passes["Native"] : used.CurrentTechnique.Passes[0]).Apply();
        }

        internal void DrawRuns(BlendState blend, SamplerState sampler) => DrawRuns(0, runs.Count, blend, sampler);

        internal void DrawRuns(int first, int count, BlendState blend, SamplerState sampler)
        {
            device.BlendState = blend;
            device.SamplerStates[0] = sampler;
            foreach (Run run in CollectionsMarshal.AsSpan(runs).Slice(first, count))
            {
                device.Textures[0] = run.Texture;
                for (int quad = run.First, left = run.Count; left > 0; quad += QuadsPerDraw, left -= QuadsPerDraw)
                {
                    int drawn = Math.Min(left, QuadsPerDraw);
                    device.DrawIndexedPrimitives(PrimitiveType.TriangleList, quad * 4, 0, drawn * 4, 0, drawn * 2);
                }
            }
        }

        internal int RunCount => runs.Count;
        internal int Count => quads;

        public void Dispose()
        {
            buffer?.Dispose(); indices.Dispose();
        }
    }
}
