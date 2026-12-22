using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Performance;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-20: "we need some more bold fixes"). The 2026-11-20
    // recording showed the fire image costing about 12 ms on every other frame
    // once the glow covered the whole screen: the CPU worked out nine colors and
    // four quads for each of about 15,000 heated tiles each time. Here the graphics
    // card does that work (Effects/HeatMoltenTerrain.fx):
    //  - once per heat publish (every 8 ticks) the heat becomes a small texture,
    //    one texel per 8 pixels, holding the previous and current heat, and the
    //    heated tiles become quads in a vertex buffer;
    //  - every frame the quads are drawn as they are, and the shader blends the
    //    two heats and colors each pixel from the same palette and waves;
    //  - the buried tiles Terraria skips (HeatMoltenTerrain.Native.cs) are quads
    //    in a second buffer, made when Terraria redraws its tiles.
    // Per frame the CPU only sets a few numbers. The colors are worked out per
    // pixel instead of per 8 pixel corner, so edges are slightly smoother.
    public partial class TileHeatManager
    {
        private struct HeatGpuVertex : IVertexType
        {
            internal Vector2 Position;
            internal Color Color;
            internal Vector2 TextureCoordinate;

            internal static readonly VertexDeclaration Declaration = new VertexDeclaration(
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Color, VertexElementUsage.Color, 0),
                new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));
            VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        private struct HeatGpuGroup
        {
            internal Texture2D Texture;
            internal int FirstQuad, Quads;
        }

        private const int HeatGpuQuadsPerDraw = 16384;
        private static Effect heatGpuEffect;
        private static bool heatGpuFailed;
        private static IndexBuffer heatGpuIndices;
        private static Texture2D heatGpuPalette, heatGpuCoverage;
        private static Color[] heatGpuCoverageData = Array.Empty<Color>();
        private static Vector2 heatGpuCoverageOrigin;
        private static DynamicVertexBuffer heatGpuGlowBuffer;
        private static HeatGpuVertex[] heatGpuGlowVertices = Array.Empty<HeatGpuVertex>();
        private static int heatGpuFoundationQuads, heatGpuGlowQuads;
        private static readonly List<HeatGpuGroup> heatGpuReliefGroups = new();
        private static int heatGpuBuiltTick = int.MinValue;
        // DEBUG: a rebuild waiting for a quiet frame, and how late the shown one was built.
        private const int MaximumHeatGpuBuildWaits = 2;
        private static int heatGpuBuildWaits, heatGpuStaleTick, heatGpuLag;
        // Whether the coverage texture holds one texel per tile (DEBUG) or per 8 px corner.
        private static bool heatGpuTileCoverage;
        // Relief quads gathered per texture while building, then laid out in groups.
        private static readonly Dictionary<Texture2D, List<HeatGpuVertex>> heatGpuReliefByTexture = new();

        // The glow is drawn here while the walk keeps the heat in its grid.
        internal static bool HeatGpuGlowActive => Diagnostics.ThermalRework.Second && heatGlowTick != int.MinValue
            && heatGlowCurrentArea.Width > 0 && HeatGpuReady;

        private static bool HeatGpuReady
        {
            get
            {
                if (heatGpuFailed || Main.dedServ || HeatGpuDevice == null) return false;
                if (heatGpuEffect != null && !heatGpuEffect.IsDisposed) return true;
                try
                {
                    heatGpuEffect = ModContent.Request<Effect>("SariaMod/Effects/HeatMoltenTerrain", AssetRequestMode.ImmediateLoad).Value;
                    return heatGpuEffect != null;
                }
                catch (Exception error)
                {
                    heatGpuFailed = true;
                    ModContent.GetInstance<SariaMod>().Logger.Warn("Heat glow shader could not load; the CPU glow is used: " + error.Message);
                    return false;
                }
            }
        }

        // For the regression harness, which has a device but no game instance or mod content.
        private static GraphicsDevice heatGpuTestDevice;
        private static GraphicsDevice HeatGpuDevice => heatGpuTestDevice ?? Main.instance?.GraphicsDevice;
        internal static void UseHeatGpuEffect(Effect effect, GraphicsDevice device)
        {
            heatGpuEffect = effect; heatGpuFailed = effect == null; heatGpuTestDevice = device; heatGpuBuiltTick = int.MinValue;
            heatGpuBuildWaits = heatGpuLag = 0;
        }

        private static void EnsureHeatGpuShared(GraphicsDevice device)
        {
            if (heatGpuIndices == null || heatGpuIndices.IsDisposed)
            {
                var indices = new short[HeatGpuQuadsPerDraw * 6];
                for (int quad = 0; quad < HeatGpuQuadsPerDraw; quad++)
                {
                    int vertex = quad * 4, index = quad * 6;
                    indices[index] = (short)vertex; indices[index + 1] = (short)(vertex + 1); indices[index + 2] = (short)(vertex + 2);
                    indices[index + 3] = (short)(vertex + 1); indices[index + 4] = (short)(vertex + 3); indices[index + 5] = (short)(vertex + 2);
                }
                heatGpuIndices = new IndexBuffer(device, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
                heatGpuIndices.SetData(indices);
            }
            if (heatGpuPalette == null || heatGpuPalette.IsDisposed)
            {
                heatGpuPalette = new Texture2D(device, 256, 4, false, SurfaceFormat.Color);
                heatGpuPalette.SetData(BuildHeatGpuPalette());
            }
        }

        // From the same functions the CPU glow uses, at 256 coverages.
        internal static Color[] BuildHeatGpuPalette()
        {
            var data = new Color[256 * 4];
            for (int i = 0; i < 256; i++)
            {
                float coverage = i / 255f;
                float hot = GetMoltenVisualStrength(MathHelper.Clamp(coverage / .80f, 0f, 1f));
                float melt = MathHelper.Clamp((hot - .52f) / .48f, 0f, 1f);
                melt = melt * melt * (3f - 2f * melt);
                data[i] = MoltenTerrainFoundationWithStrength(coverage, hot);
                Color relief = MoltenTerrainRelief(coverage);
                relief.A = (byte)Math.Round(hot * 255f);
                data[256 + i] = relief;
                Color emission = Color.Lerp(MoltenBodyRed, LavaRed, hot);
                emission.A = (byte)Math.Round(melt * 255f);
                data[512 + i] = emission;
            }
            return data;
        }

        private static byte HeatCoverageByte(float value) => (byte)Math.Round(Math.Clamp(value, 0f, 1f) * 255f);

        // The 8 pixel corner heat HeatGlowGrid gives a tile's nine anchors: 0.8 of
        // the tile at its center, 0.4 of the two tiles at an edge, 0.2 of the four
        // tiles at a corner.
        private static float HeatGlowAnchor(float[] field, Rectangle area, int vertexX, int vertexY)
        {
            int tileX = vertexX >> 1, tileY = vertexY >> 1;
            bool oddX = (vertexX & 1) != 0, oddY = (vertexY & 1) != 0;
            if (oddX && oddY) return HeatGlowAt(field, area, tileX, tileY) * .8f;
            if (oddY) return (HeatGlowAt(field, area, tileX - 1, tileY) + HeatGlowAt(field, area, tileX, tileY)) * .4f;
            if (oddX) return (HeatGlowAt(field, area, tileX, tileY - 1) + HeatGlowAt(field, area, tileX, tileY)) * .4f;
            return (HeatGlowAt(field, area, tileX - 1, tileY - 1) + HeatGlowAt(field, area, tileX, tileY - 1)
                + HeatGlowAt(field, area, tileX - 1, tileY) + HeatGlowAt(field, area, tileX, tileY)) * .2f;
        }

        private static float HeatGlowAt(float[] field, Rectangle area, int x, int y)
        {
            uint column = unchecked((uint)(x - area.Left)), row = unchecked((uint)(y - area.Top));
            return column < (uint)area.Width && row < (uint)area.Height ? field[(int)row * area.Width + (int)column] : 0f;
        }

        // DEBUG (2026-11-21): one texel per tile, 0.8 of its glow, with a border of
        // nothing. The card's blend between tile centers gives exactly the corner
        // values HeatGlowAnchor works out (0.8 of a tile at its center, 0.4 of the two
        // tiles at an edge, 0.2 of the four at a corner), so the CPU copies one value
        // per tile instead of working out four corner values from up to eight reads.
        private static void BuildHeatGpuTileCoverage(GraphicsDevice device)
        {
            Rectangle area = heatGlowCurrentArea, before = heatGlowPreviousArea;
            int width = area.Width + 2, height = area.Height + 2, texels = width * height;
            if (heatGpuCoverageData.Length < texels) heatGpuCoverageData = new Color[texels];
            Array.Fill(heatGpuCoverageData, new Color(0, 0, 0, 255), 0, texels);
            Rectangle overlap = before.Width == 0 ? Rectangle.Empty : Rectangle.Intersect(area, before);
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int row = (y - area.Top + 1) * width + 1 - area.Left;
                int current = (y - area.Top) * area.Width - area.Left;
                for (int x = area.Left; x < area.Right; x++)
                    heatGpuCoverageData[row + x].G = HeatCoverageByte(heatGlowCurrent[current + x] * .8f);
                if (y < overlap.Top || y >= overlap.Bottom) continue;
                int previous = (y - before.Top) * before.Width - before.Left;
                for (int x = overlap.Left; x < overlap.Right; x++)
                    heatGpuCoverageData[row + x].R = HeatCoverageByte(heatGlowPrevious[previous + x] * .8f);
            }
            if (heatGpuCoverage == null || heatGpuCoverage.IsDisposed || heatGpuCoverage.Width != width || heatGpuCoverage.Height != height)
            {
                heatGpuCoverage?.Dispose();
                heatGpuCoverage = new Texture2D(device, width, height, false, SurfaceFormat.Color);
            }
            heatGpuCoverage.SetData(heatGpuCoverageData, 0, texels);
            // Texel 0 is the border tile up and left of the area; this is its center.
            heatGpuCoverageOrigin = new Vector2((area.Left - 1) * 16 + 8, (area.Top - 1) * 16 + 8);
        }

        private static void BuildHeatGpuCoverage(GraphicsDevice device)
        {
            Rectangle area = heatGlowCurrentArea, before = heatGlowPreviousArea;
            int width = area.Width * 2 + 1, height = area.Height * 2 + 1, texels = width * height;
            if (heatGpuCoverageData.Length < texels) heatGpuCoverageData = new Color[texels];
            int left = area.Left * 2, top = area.Top * 2;
            for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
            {
                int vertexX = left + column, vertexY = top + row;
                float current = HeatGlowAnchor(heatGlowCurrent, area, vertexX, vertexY);
                float previous = before.Width == 0 ? 0f : HeatGlowAnchor(heatGlowPrevious, before, vertexX, vertexY);
                heatGpuCoverageData[row * width + column] = new Color(HeatCoverageByte(previous), HeatCoverageByte(current), (byte)0, (byte)255);
            }
            if (heatGpuCoverage == null || heatGpuCoverage.IsDisposed || heatGpuCoverage.Width != width || heatGpuCoverage.Height != height)
            {
                heatGpuCoverage?.Dispose();
                heatGpuCoverage = new Texture2D(device, width, height, false, SurfaceFormat.Color);
            }
            heatGpuCoverage.SetData(heatGpuCoverageData, 0, texels);
            heatGpuCoverageOrigin = new Vector2(area.Left * 16, area.Top * 16);
        }

        private static void AddHeatGpuQuad(List<HeatGpuVertex> list, Rectangle world, Rectangle source, Texture2D texture, Color color)
        {
            float left = 0f, top = 0f, right = 0f, bottom = 0f;
            if (texture != null)
            {
                const float inset = IceObjectFrostMath.SheetInset;
                left = (source.X + inset) / texture.Width; top = (source.Y + inset) / texture.Height;
                right = (source.X + source.Width - inset) / texture.Width; bottom = (source.Y + source.Height - inset) / texture.Height;
            }
            list.Add(new HeatGpuVertex { Position = new Vector2(world.Left, world.Top), Color = color, TextureCoordinate = new Vector2(left, top) });
            list.Add(new HeatGpuVertex { Position = new Vector2(world.Right, world.Top), Color = color, TextureCoordinate = new Vector2(right, top) });
            list.Add(new HeatGpuVertex { Position = new Vector2(world.Left, world.Bottom), Color = color, TextureCoordinate = new Vector2(left, bottom) });
            list.Add(new HeatGpuVertex { Position = new Vector2(world.Right, world.Bottom), Color = color, TextureCoordinate = new Vector2(right, bottom) });
        }

        private static readonly List<HeatGpuVertex> heatGpuFoundation = new();

        // The quads PrepareMoltenDraw and DrawMoltenTerrainPass would submit for
        // these cells: a full tile as one quad, any other shape by its runs.
        private static void BuildHeatGpuGlow(GraphicsDevice device)
        {
            if (Diagnostics.ThermalRework.Debug) { BuildHeatGpuGlowShared(device); return; }
            heatGpuFoundation.Clear();
            foreach (var list in heatGpuReliefByTexture.Values) list.Clear();
            bool pink = PsychicFieldTileVisuals.ThermalTakesOver;
            foreach (HeatMaterialCell cell in heatMaterialCells)
            {
                if (!CanDrawMoltenTerrainCell(cell.X, cell.Y)) continue;
                Tile tile = Main.tile[cell.X, cell.Y];
                int shape = tile.IsHalfBlock ? 5 : (int)tile.Slope;
                bool hasTexture = TryGetMoltenTerrainTexture(tile, cell.X, cell.Y, out Texture2D texture, out Rectangle frame);
                float turn = pink ? PsychicFieldTileVisuals.ThermalPink(cell.X, cell.Y) : 0f;
                var color = new Color((byte)Math.Round(Math.Clamp(turn, 0f, 1f) * 255f), (byte)0, (byte)0, (byte)255);
                List<HeatGpuVertex> relief = null;
                if (hasTexture && !heatGpuReliefByTexture.TryGetValue(texture, out relief))
                    heatGpuReliefByTexture[texture] = relief = new List<HeatGpuVertex>(1024);
                int worldX = cell.X * 16, worldY = cell.Y * 16;
                if (shape == 0)
                {
                    var whole = new Rectangle(worldX, worldY, 16, 16);
                    AddHeatGpuQuad(heatGpuFoundation, whole, default, null, color);
                    if (relief != null) AddHeatGpuQuad(relief, whole, frame, texture, color);
                    continue;
                }
                foreach (Rectangle run in MoltenTerrainRuns(shape))
                {
                    var world = new Rectangle(worldX + run.X, worldY + run.Y, run.Width, run.Height);
                    AddHeatGpuQuad(heatGpuFoundation, world, default, null, color);
                    if (relief != null)
                        AddHeatGpuQuad(relief, world, new Rectangle(frame.X + run.X, frame.Y + run.Y, run.Width, run.Height), texture, color);
                }
            }
            int vertices = heatGpuFoundation.Count;
            foreach (var list in heatGpuReliefByTexture.Values) vertices += list.Count;
            if (heatGpuGlowVertices.Length < vertices) heatGpuGlowVertices = new HeatGpuVertex[Math.Max(vertices, heatGpuGlowVertices.Length * 2)];
            heatGpuFoundation.CopyTo(heatGpuGlowVertices);
            heatGpuFoundationQuads = heatGpuFoundation.Count / 4;
            heatGpuReliefGroups.Clear();
            int at = heatGpuFoundation.Count;
            foreach (var pair in heatGpuReliefByTexture)
            {
                if (pair.Value.Count == 0) continue;
                pair.Value.CopyTo(heatGpuGlowVertices, at);
                heatGpuReliefGroups.Add(new HeatGpuGroup { Texture = pair.Key, FirstQuad = at / 4, Quads = pair.Value.Count / 4 });
                at += pair.Value.Count;
            }
            heatGpuGlowQuads = at / 4;
            UploadHeatGpuVertices(device, ref heatGpuGlowBuffer, heatGpuGlowVertices, at);
        }

        private static void UploadHeatGpuVertices(GraphicsDevice device, ref DynamicVertexBuffer buffer, HeatGpuVertex[] vertices, int count)
        {
            if (count == 0) return;
            if (buffer == null || buffer.IsDisposed || buffer.VertexCount < count)
            {
                buffer?.Dispose();
                buffer = new DynamicVertexBuffer(device, HeatGpuVertex.Declaration, Math.Max(count, 4096) * 5 / 4, BufferUsage.WriteOnly);
            }
            buffer.SetData(vertices, 0, count, SetDataOptions.Discard);
        }

        // World pixels to the render target, as SpriteBatch does with the game's view matrix.
        private static Matrix HeatGpuTransform(GraphicsDevice device)
            => IceObjectFrostMath.Projection(Matrix.CreateTranslation(-Main.screenPosition.X, -Main.screenPosition.Y, 0f)
                * Main.GameViewMatrix.TransformationMatrix, device.Viewport.Width, device.Viewport.Height);

        private static void DrawHeatGpuQuads(GraphicsDevice device, int firstQuad, int quads)
        {
            while (quads > 0)
            {
                int count = Math.Min(quads, HeatGpuQuadsPerDraw);
                device.DrawIndexedPrimitives(PrimitiveType.TriangleList, firstQuad * 4, 0, count * 4, 0, count * 2);
                firstQuad += count; quads -= count;
            }
        }

        // In place of the cached fire image and the direct path (HeatEnvironmentRenderer).
        internal static bool TryDrawHeatGpuGlow()
        {
            if (!HeatGpuGlowActive) return false;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainDraw);
            GraphicsDevice device = HeatGpuDevice;
            EnsureHeatGpuShared(device);
            bool lost = heatGpuGlowBuffer == null || heatGpuGlowBuffer.IsContentLost || heatGpuCoverage == null || heatGpuCoverage.IsDisposed;
            bool stale = heatGpuBuiltTick != heatGlowTick;
            // DEBUG (2026-11-21): a new publish waits up to two frames for a draw that does
            // not redraw Terraria's tiles or walls (TerrariaRedrawRhythm). Until then the
            // last one shows where it ended; afterwards its blend runs from the build, so
            // the picture moves on exactly as it would have, a frame or two later.
            bool waiting = stale && !lost && Diagnostics.ThermalRework.Third
                && heatGpuBuildWaits < MaximumHeatGpuBuildWaits && TerrariaRedrawRhythm.DrawIsBusy;
            if (waiting)
            {
                if (heatGpuBuildWaits++ == 0) heatGpuStaleTick = (int)Main.GameUpdateCount;
            }
            else if (stale || lost)
            {
                using var build = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainFoundation);
                if (stale) heatGpuLag = heatGpuBuildWaits > 0 ? (int)Main.GameUpdateCount - heatGpuStaleTick : 0;
                heatGpuBuildWaits = 0;
                heatGpuTileCoverage = Diagnostics.ThermalRework.Third;
                if (heatGpuTileCoverage) BuildHeatGpuTileCoverage(device);
                else BuildHeatGpuCoverage(device);
                BuildHeatGpuGlow(device);
                heatGpuBuiltTick = heatGlowTick;
            }
            if (heatGpuGlowQuads == 0) return true;
            Effect effect = heatGpuEffect;
            effect.Parameters["MatrixTransform"].SetValue(HeatGpuTransform(device));
            effect.Parameters["CoverageOrigin"].SetValue(heatGpuCoverageOrigin);
            effect.Parameters["CoverageTexel"].SetValue(new Vector2(1f / heatGpuCoverage.Width, 1f / heatGpuCoverage.Height));
            effect.Parameters["CoverageStep"].SetValue(heatGpuTileCoverage ? 1f / 16f : 1f / 8f);
            effect.Parameters["Blend"].SetValue(waiting ? 1f : heatVisualTick == int.MinValue ? 0f
                : MathHelper.Clamp(((int)Main.GameUpdateCount - heatVisualTick - heatGpuLag) / (float)HeatVisualRefreshInterval, 0f, 1f));
            effect.Parameters["Tick"].SetValue((float)Main.GameUpdateCount);
            effect.Parameters["HighlightRed"].SetValue(MoltenHighlightRed.ToVector3());
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            device.SetVertexBuffer(heatGpuGlowBuffer);
            device.Indices = heatGpuIndices;
            using (PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainFlush))
            {
                effect.CurrentTechnique.Passes["Foundation"].Apply();
                BindHeatGpuTextures(device, TextureAssets.MagicPixel.Value);
                DrawHeatGpuQuads(device, 0, heatGpuFoundationQuads);
                effect.CurrentTechnique.Passes["Relief"].Apply();
                foreach (HeatGpuGroup group in heatGpuReliefGroups)
                {
                    BindHeatGpuTextures(device, group.Texture);
                    DrawHeatGpuQuads(device, group.FirstQuad, group.Quads);
                }
            }
            device.SetVertexBuffer(null);
            if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.HeatTerrainDraws, heatGpuGlowQuads);
            return true;
        }

        private static void BindHeatGpuTextures(GraphicsDevice device, Texture2D tile)
        {
            device.Textures[0] = tile; device.SamplerStates[0] = SamplerState.PointClamp;
            device.Textures[1] = heatGpuCoverage; device.SamplerStates[1] = SamplerState.LinearClamp;
            device.Textures[2] = heatGpuPalette; device.SamplerStates[2] = SamplerState.LinearClamp;
        }

        // For the psychic surface (PsychicFieldTileVisuals.Gpu.cs), which draws with this
        // effect's psychic passes, its palette and its quad indices. Null without them.
        internal static Effect BeginSharedHeatGpu(out GraphicsDevice device)
        {
            device = HeatGpuDevice;
            if (!HeatGpuReady) return null;
            EnsureHeatGpuShared(device);
            Effect effect = heatGpuEffect;
            effect.Parameters["MatrixTransform"].SetValue(HeatGpuTransform(device));
            effect.Parameters["Tick"].SetValue((float)Main.GameUpdateCount);
            effect.Parameters["HighlightRed"].SetValue(MoltenHighlightRed.ToVector3());
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            device.Indices = heatGpuIndices;
            return effect;
        }

        internal static GraphicsDevice SharedHeatGpuDevice => HeatGpuDevice;
        internal static bool SharedHeatGpuReady => HeatGpuReady;
        internal static void BindSharedHeatGpu(GraphicsDevice device, Texture2D tile) => BindHeatGpuTextures(device, tile);
        internal static void DrawSharedHeatGpuQuads(GraphicsDevice device, int firstQuad, int quads) => DrawHeatGpuQuads(device, firstQuad, quads);

        private static void UnloadHeatGpu()
        {
            Texture2D palette = heatGpuPalette, coverage = heatGpuCoverage;
            IndexBuffer indices = heatGpuIndices;
            DynamicVertexBuffer glow = heatGpuGlowBuffer, native = heatGpuNativeBuffer;
            heatGpuPalette = heatGpuCoverage = null; heatGpuIndices = null; heatGpuGlowBuffer = heatGpuNativeBuffer = null;
            heatGpuEffect = null; heatGpuBuiltTick = int.MinValue;
            heatGpuBuildWaits = heatGpuLag = 0;
            heatGpuReliefByTexture.Clear(); heatGpuReliefGroups.Clear();
            Main.QueueMainThreadAction(() =>
            {
                palette?.Dispose(); coverage?.Dispose(); indices?.Dispose(); glow?.Dispose(); native?.Dispose();
            });
        }
    }
}
