using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Performance;
using SariaMod.Tiles.TerrainRedraw;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-21: "the ice effect needs to be really optimized
    // because right now it does not mix well with the other effects at all"). The
    // 2026-11-20 recording had the frost on terrain costing about 1.9 ms on every
    // frame: the CPU blended each frosted tile's nine opacities between the last two
    // frost pictures and submitted its quads, every frame. Here the quads are made
    // once per frost picture (every 6 ticks) with both pictures' opacities at each
    // corner, kept on the graphics card, and Effects/IceFrostTerrain.fx blends them.
    // Per frame the CPU sets two numbers and draws. A tile whose frost picture is
    // smooth in both pictures is one quad, otherwise its four; the psychic tint is
    // the one at the picture's build, not each frame's.
    public sealed partial class IceTileSpriteRenderer
    {
        private struct FrostGpuVertex : IVertexType
        {
            internal Vector2 Position;
            internal Color Color;
            internal Vector2 TextureCoordinate;
            internal Vector2 Opacity;

            internal static readonly VertexDeclaration Declaration = new VertexDeclaration(
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Color, VertexElementUsage.Color, 0),
                new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(20, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1));
            VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        private const int FrostGpuQuadsPerDraw = 16384;
        private static Effect frostGpuEffect;
        private static bool frostGpuFailed;
        private static IndexBuffer frostGpuIndices;
        private static DynamicVertexBuffer frostGpuBuffer;
        private static FrostGpuVertex[] frostGpuVertices = Array.Empty<FrostGpuVertex>();
        private static int frostGpuQuads, frostGpuBuiltVersion = int.MinValue;

        // For the regression harness, which has a device but no game instance or mod content.
        private static GraphicsDevice frostGpuTestDevice;
        private static GraphicsDevice FrostDevice => frostGpuTestDevice ?? Main.instance?.GraphicsDevice;
        internal static void UseFrostGpuEffect(Effect effect, GraphicsDevice device)
        {
            frostGpuEffect = effect; frostGpuFailed = effect == null; frostGpuTestDevice = device; frostGpuBuiltVersion = int.MinValue;
        }

        private static bool FrostGpuReady
        {
            get
            {
                if (frostGpuFailed || Main.dedServ || FrostDevice == null) return false;
                if (frostGpuEffect != null && !frostGpuEffect.IsDisposed) return true;
                try
                {
                    frostGpuEffect = ModContent.Request<Effect>("SariaMod/Effects/IceFrostTerrain", AssetRequestMode.ImmediateLoad).Value;
                    return frostGpuEffect != null;
                }
                catch (Exception error)
                {
                    frostGpuFailed = true;
                    ModContent.GetInstance<SariaMod>().Logger.Warn("Frost terrain shader could not load; the CPU frost is used: " + error.Message);
                    return false;
                }
            }
        }

        private static void AddFrostGpuQuad(ref int at, float x, float y, float size, Rectangle source, Color tint,
            float previousTopLeft, float currentTopLeft, float previousTopRight, float currentTopRight,
            float previousBottomLeft, float currentBottomLeft, float previousBottomRight, float currentBottomRight)
        {
            const float inset = IceObjectFrostMath.SheetInset;
            float left = (source.X + inset) / IceFrostMaterial.AtlasWidth, top = (source.Y + inset) / IceFrostMaterial.AtlasHeight;
            float right = (source.X + source.Width - inset) / IceFrostMaterial.AtlasWidth;
            float bottom = (source.Y + source.Height - inset) / IceFrostMaterial.AtlasHeight;
            FrostGpuVertex[] v = frostGpuVertices;
            v[at++] = new FrostGpuVertex { Position = new Vector2(x, y), Color = tint, TextureCoordinate = new Vector2(left, top),
                Opacity = new Vector2(previousTopLeft, currentTopLeft) };
            v[at++] = new FrostGpuVertex { Position = new Vector2(x + size, y), Color = tint, TextureCoordinate = new Vector2(right, top),
                Opacity = new Vector2(previousTopRight, currentTopRight) };
            v[at++] = new FrostGpuVertex { Position = new Vector2(x, y + size), Color = tint, TextureCoordinate = new Vector2(left, bottom),
                Opacity = new Vector2(previousBottomLeft, currentBottomLeft) };
            v[at++] = new FrostGpuVertex { Position = new Vector2(x + size, y + size), Color = tint, TextureCoordinate = new Vector2(right, bottom),
                Opacity = new Vector2(previousBottomRight, currentBottomRight) };
        }

        private static bool ShowsFrost(in TileGlowManager.FrostDrawTile tile)
            => tile.MaterialShape >= 0 && (tile.PreviousMaterial.Center > 1f / 255f || tile.CurrentMaterial.Center > 1f / 255f);

        private static void AddFrostGpuTile(ref int at, in TileGlowManager.FrostDrawTile tile, Color tint)
        {
            IceFrostMaterial.Grid previous = tile.PreviousMaterial, current = tile.CurrentMaterial;
            float worldX = tile.X * 16f, worldY = tile.Y * 16f;
            Rectangle source = tile.MaterialSource;
            if (tile.MaterialShape == 0 && Smooth(in previous) && Smooth(in current))
            {
                AddFrostGpuQuad(ref at, worldX, worldY, 16f, new Rectangle(source.X, source.Y, 16, 16), tint,
                    previous.At(0, 0), current.At(0, 0), previous.At(2, 0), current.At(2, 0),
                    previous.At(0, 2), current.At(0, 2), previous.At(2, 2), current.At(2, 2));
                return;
            }
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
            {
                if (!TileMaterialDraw.HasArtwork(tile.MaterialShape, x, y)) continue;
                AddFrostGpuQuad(ref at, worldX + x * 8, worldY + y * 8, 8f,
                    new Rectangle(source.X + x * 8, source.Y + y * 8, 8, 8), tint,
                    previous.At(x, y), current.At(x, y), previous.At(x + 1, y), current.At(x + 1, y),
                    previous.At(x, y + 1), current.At(x, y + 1), previous.At(x + 1, y + 1), current.At(x + 1, y + 1));
            }
        }

        private const int MostVerticesPerTile = 16;
        private static Color[] frostGpuTints = Array.Empty<Color>();
        private static readonly List<(int First, int End)> frostGpuParts = new();

        // DEBUG (2026-12-22): the same quads in the same order, shared between processor
        // cores. Each part writes where its first tile's quads could start at the
        // earliest, and the parts are then moved together. Returns the vertices written.
        private static int AddFrostGpuTilesShared(List<TileGlowManager.FrostDrawTile> tiles)
        {
            if (frostGpuTints.Length < tiles.Count) frostGpuTints = new Color[Math.Max(tiles.Count, frostGpuTints.Length * 2)];
            Span<TileGlowManager.FrostDrawTile> all = CollectionsMarshal.AsSpan(tiles);
            for (int i = 0; i < all.Length; i++)
                if (ShowsFrost(all[i])) frostGpuTints[i] = PsychicFieldTileVisuals.FrostTint(all[i].X, all[i].Y);
            frostGpuParts.Clear();
            SharedLoop.Run(tiles.Count, 1024, (first, end) =>
            {
                Span<TileGlowManager.FrostDrawTile> part = CollectionsMarshal.AsSpan(tiles);
                int at = first * MostVerticesPerTile;
                for (int i = first; i < end; i++)
                    if (ShowsFrost(part[i])) AddFrostGpuTile(ref at, part[i], frostGpuTints[i]);
                lock (frostGpuParts) frostGpuParts.Add((first * MostVerticesPerTile, at));
            });
            frostGpuParts.Sort();
            int written = 0;
            foreach ((int first, int end) in frostGpuParts)
            {
                if (first != written) Array.Copy(frostGpuVertices, first, frostGpuVertices, written, end - first);
                written += end - first;
            }
            return written;
        }

        // The quads DrawFrostMaterial submits for this picture, for any blend between
        // its previous and current frost.
        private static void BuildFrostGpu(GraphicsDevice device, IReadOnlyList<TileGlowManager.FrostDrawTile> tiles)
        {
            int needed = tiles.Count * MostVerticesPerTile;
            if (frostGpuVertices.Length < needed) frostGpuVertices = new FrostGpuVertex[Math.Max(needed, frostGpuVertices.Length * 2)];
            int at = 0;
            if (Diagnostics.ThermalRework.Debug && tiles is List<TileGlowManager.FrostDrawTile> list) at = AddFrostGpuTilesShared(list);
            else for (int i = 0; i < tiles.Count; i++)
            {
                TileGlowManager.FrostDrawTile tile = tiles[i];
                if (ShowsFrost(tile)) AddFrostGpuTile(ref at, tile, PsychicFieldTileVisuals.FrostTint(tile.X, tile.Y));
            }
            frostGpuQuads = at / 4;
            if (at == 0) return;
            if (frostGpuBuffer == null || frostGpuBuffer.IsDisposed || frostGpuBuffer.VertexCount < at)
            {
                frostGpuBuffer?.Dispose();
                frostGpuBuffer = new DynamicVertexBuffer(device, FrostGpuVertex.Declaration, Math.Max(at, 4096) * 5 / 4, BufferUsage.WriteOnly);
            }
            frostGpuBuffer.SetData(frostGpuVertices, 0, at, SetDataOptions.Discard);
        }

        private static void EnsureFrostGpuIndices(GraphicsDevice device)
        {
            if (frostGpuIndices != null && !frostGpuIndices.IsDisposed) return;
            var indices = new short[FrostGpuQuadsPerDraw * 6];
            for (int quad = 0; quad < FrostGpuQuadsPerDraw; quad++)
            {
                int vertex = quad * 4, index = quad * 6;
                indices[index] = (short)vertex; indices[index + 1] = (short)(vertex + 1); indices[index + 2] = (short)(vertex + 2);
                indices[index + 3] = (short)(vertex + 1); indices[index + 4] = (short)(vertex + 3); indices[index + 5] = (short)(vertex + 2);
            }
            frostGpuIndices = new IndexBuffer(device, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
            frostGpuIndices.SetData(indices);
        }

        // In place of DrawFrostMaterial's per frame quads, with the DEBUG button on.
        private bool TryDrawFrostGpu(IReadOnlyList<TileGlowManager.FrostDrawTile> tiles)
        {
            if (!Diagnostics.ThermalRework.Third || !FrostGpuReady) return false;
            GraphicsDevice device = FrostDevice;
            EnsureFrostGpuIndices(device);
            if (frostGpuBuiltVersion != TileGlowManager.VisualVersion || frostGpuBuffer == null || frostGpuBuffer.IsContentLost)
            {
                BuildFrostGpu(device, tiles);
                frostGpuBuiltVersion = TileGlowManager.VisualVersion;
            }
            if (frostGpuQuads == 0) return true;
            Effect effect = frostGpuEffect;
            Viewport view = device.Viewport;
            effect.Parameters["MatrixTransform"].SetValue(IceObjectFrostMath.Projection(
                Matrix.CreateTranslation(-Main.screenPosition.X, -Main.screenPosition.Y, 0f) * Main.GameViewMatrix.TransformationMatrix,
                view.Width, view.Height));
            effect.Parameters["Blend"].SetValue(TileGlowManager.VisualFrameBlend);
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            device.SetVertexBuffer(frostGpuBuffer);
            device.Indices = frostGpuIndices;
            using (PerformanceProfiler.Measure(PerformanceCategory.FrostMaterialFlush))
            {
                effect.CurrentTechnique.Passes[0].Apply();
                device.Textures[0] = frostTexture;
                device.SamplerStates[0] = SamplerState.PointClamp;
                for (int first = 0; first < frostGpuQuads; first += FrostGpuQuadsPerDraw)
                {
                    int count = Math.Min(FrostGpuQuadsPerDraw, frostGpuQuads - first);
                    device.DrawIndexedPrimitives(PrimitiveType.TriangleList, first * 4, 0, count * 4, 0, count * 2);
                }
            }
            device.SetVertexBuffer(null);
            TileGlowManager.FrostMaterialDrawCount += frostGpuQuads;
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostMaterialDraws, frostGpuQuads);
            return true;
        }

        private static void UnloadFrostGpu()
        {
            IndexBuffer indices = frostGpuIndices;
            DynamicVertexBuffer buffer = frostGpuBuffer;
            frostGpuIndices = null; frostGpuBuffer = null; frostGpuEffect = null;
            frostGpuBuiltVersion = int.MinValue; frostGpuQuads = 0;
            if (indices != null || buffer != null)
                Main.QueueMainThreadAction(() => { indices?.Dispose(); buffer?.Dispose(); });
        }
    }
}
