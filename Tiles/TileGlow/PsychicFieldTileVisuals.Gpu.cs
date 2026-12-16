using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using Terraria;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-21: "we still need it to be further optimized and
    // optimized with the psychic effects too"). In the 2026-11-20 recording the
    // psychic surface cost 0.5 to 1.3 ms a frame: every other frame the CPU worked
    // out nine molten colors for each psychic tile and drew them into a cached
    // image, which was then drawn over the screen every frame. With the button on,
    // the same refresh turns the tiles into quads with each tile's coverage at its
    // corners, kept on the graphics card, and the fire glow's shader colors them
    // every frame (Effects/HeatMoltenTerrain.fx, its psychic passes). There is no
    // cached image, any zoom works, and the shimmer moves every frame instead of
    // every other one. The colors are worked out per pixel instead of per 8 pixel
    // corner, so they are slightly smoother.
    public sealed partial class PsychicFieldTileVisuals
    {
        private struct PsychicGpuVertex : IVertexType
        {
            internal Vector2 Position;
            internal Vector2 TextureCoordinate;
            internal float Coverage;

            internal static readonly VertexDeclaration Declaration = new VertexDeclaration(
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(16, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 1));
            VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        private struct PsychicGpuGroup
        {
            internal Texture2D Texture;
            internal int FirstQuad, Quads;
        }

        private static DynamicVertexBuffer psychicGpuBuffer;
        private static PsychicGpuVertex[] psychicGpuVertices = Array.Empty<PsychicGpuVertex>();
        private static readonly List<PsychicGpuGroup> psychicGpuReliefGroups = new();
        private static int psychicGpuQuads;
        private static bool psychicGpuValid;

        // A full tile whose coverage at its edges and center is within half a shade
        // of what its corners give is one quad, as TileMaterialDraw.TryDrawSmooth does
        // with colors; checked on both diagonals, since a quad is two triangles.
        private static bool SmoothCoverage(in IceFrostMaterial.Grid grid)
        {
            const float limit = 2f / 255f;
            float tl = grid.Corners.X, tr = grid.Corners.Y, bl = grid.Corners.Z, br = grid.Corners.W, center = grid.Center * 2f;
            return Math.Abs(grid.Edges.Z * 2f - tl - tr) <= limit && Math.Abs(grid.Edges.W * 2f - bl - br) <= limit
                && Math.Abs(grid.Edges.X * 2f - tl - bl) <= limit && Math.Abs(grid.Edges.Y * 2f - tr - br) <= limit
                && Math.Abs(center - tl - br) <= limit && Math.Abs(center - tr - bl) <= limit;
        }

        // anchors: the tile's nine coverages, row by row (as Grid.At); corners: the
        // run's four, top left, top right, bottom left, bottom right.
        private static void PsychicRunCorners(ReadOnlySpan<float> anchors, Rectangle run, Span<float> corners)
        {
            corners[0] = AnchorBlend(anchors, run.Left, run.Top); corners[1] = AnchorBlend(anchors, run.Right, run.Top);
            corners[2] = AnchorBlend(anchors, run.Left, run.Bottom); corners[3] = AnchorBlend(anchors, run.Right, run.Bottom);
        }

        // The coverage at a point of the tile (0 to 16), between its nine anchors,
        // as SampleMoltenTerrainColor blends the colors at a run's corners.
        private static float AnchorBlend(ReadOnlySpan<float> anchors, int px, int py)
        {
            if ((px & 7) == 0 && (py & 7) == 0) return anchors[(py >> 3) * 3 + (px >> 3)];
            float fx = px / 8f, fy = py / 8f;
            int ax = Math.Min(1, (int)fx), ay = Math.Min(1, (int)fy);
            float tx = fx - ax, ty = fy - ay;
            int i = ay * 3 + ax;
            return MathHelper.Lerp(MathHelper.Lerp(anchors[i], anchors[i + 1], tx), MathHelper.Lerp(anchors[i + 3], anchors[i + 4], tx), ty);
        }

        private static void WritePsychicGpuQuad(int at, int worldX, int worldY, Rectangle run,
            Texture2D texture, Rectangle frame, ReadOnlySpan<float> corners)
        {
            float left = 0f, top = 0f, right = 0f, bottom = 0f;
            if (texture != null)
            {
                float width = texture.Width, height = texture.Height, inset = IceObjectFrostMath.SheetInset;
                left = (frame.X + run.X + inset) / width; top = (frame.Y + run.Y + inset) / height;
                right = (frame.X + run.Right - inset) / width; bottom = (frame.Y + run.Bottom - inset) / height;
            }
            Span<PsychicGpuVertex> v = psychicGpuVertices.AsSpan(at * 4, 4);
            v[0].Position = new Vector2(worldX + run.Left, worldY + run.Top); v[0].TextureCoordinate = new Vector2(left, top);
            v[1].Position = new Vector2(worldX + run.Right, worldY + run.Top); v[1].TextureCoordinate = new Vector2(right, top);
            v[2].Position = new Vector2(worldX + run.Left, worldY + run.Bottom); v[2].TextureCoordinate = new Vector2(left, bottom);
            v[3].Position = new Vector2(worldX + run.Right, worldY + run.Bottom); v[3].TextureCoordinate = new Vector2(right, bottom);
            v[0].Coverage = corners[0]; v[1].Coverage = corners[1]; v[2].Coverage = corners[2]; v[3].Coverage = corners[3];
        }

        private static readonly Rectangle WholePsychicTile = new(0, 0, 16, 16);
        private static bool[] psychicGpuSmooth = Array.Empty<bool>();
        private static readonly Dictionary<Texture2D, int> psychicGpuCursor = new();
        private static Texture2D psychicGpuClear;

        // Drawn with a tile that has no texture of its own: its relief adds nothing.
        private static Texture2D PsychicGpuClear(GraphicsDevice device)
        {
            if (psychicGpuClear == null || psychicGpuClear.IsDisposed)
            {
                psychicGpuClear = new Texture2D(device, 1, 1);
                psychicGpuClear.SetData(new[] { Color.Transparent });
            }
            return psychicGpuClear;
        }

        // The quads DrawMaterial submits for the prepared cells, each carrying both
        // the foundation and the relief, grouped by tile texture and written straight
        // into the array.
        private static void BuildPsychicGpu(GraphicsDevice device)
        {
            Span<MaterialCell> cells = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(materialCells);
            if (psychicGpuSmooth.Length < cells.Length) psychicGpuSmooth = new bool[Math.Max(cells.Length, psychicGpuSmooth.Length * 2)];
            Texture2D clear = PsychicGpuClear(device);
            psychicGpuCursor.Clear();
            for (int i = 0; i < cells.Length; i++)
            {
                ref MaterialCell cell = ref cells[i];
                bool smooth = psychicGpuSmooth[i] = cell.Shape == 0 && SmoothCoverage(in cell.Coverage);
                int count = smooth ? 1 : TileHeatManager.MoltenTerrainRuns(cell.Shape).Length;
                System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(psychicGpuCursor, cell.Texture ?? clear, out _) += count;
            }
            psychicGpuReliefGroups.Clear();
            int total = 0;
            foreach (var pair in psychicGpuCursor)
            {
                psychicGpuReliefGroups.Add(new PsychicGpuGroup { Texture = pair.Key, FirstQuad = total, Quads = pair.Value });
                total += pair.Value;
            }
            foreach (PsychicGpuGroup group in psychicGpuReliefGroups) psychicGpuCursor[group.Texture] = group.FirstQuad;
            if (psychicGpuVertices.Length < total * 4) psychicGpuVertices = new PsychicGpuVertex[Math.Max(total * 4, psychicGpuVertices.Length * 2)];
            Texture2D lastTexture = null; int at = 0;
            Span<float> anchors = stackalloc float[9];
            Span<float> corners = stackalloc float[4];
            for (int i = 0; i < cells.Length; i++)
            {
                ref MaterialCell cell = ref cells[i];
                int worldX = cell.X * 16, worldY = cell.Y * 16;
                Texture2D texture = cell.Texture ?? clear;
                if (texture != lastTexture)
                {
                    if (lastTexture != null) psychicGpuCursor[lastTexture] = at;
                    at = psychicGpuCursor[texture]; lastTexture = texture;
                }
                ref IceFrostMaterial.Grid grid = ref cell.Coverage;
                anchors[0] = grid.Corners.X; anchors[1] = grid.Edges.Z; anchors[2] = grid.Corners.Y;
                anchors[3] = grid.Edges.X; anchors[4] = grid.Center; anchors[5] = grid.Edges.Y;
                anchors[6] = grid.Corners.Z; anchors[7] = grid.Edges.W; anchors[8] = grid.Corners.W;
                if (psychicGpuSmooth[i])
                {
                    PsychicRunCorners(anchors, WholePsychicTile, corners);
                    WritePsychicGpuQuad(at++, worldX, worldY, WholePsychicTile, texture, cell.Frame, corners);
                    continue;
                }
                foreach (Rectangle run in TileHeatManager.MoltenTerrainRuns(cell.Shape))
                {
                    PsychicRunCorners(anchors, run, corners);
                    WritePsychicGpuQuad(at++, worldX, worldY, run, texture, cell.Frame, corners);
                }
            }
            psychicGpuQuads = total;
            at = total * 4;
            if (at == 0) return;
            if (psychicGpuBuffer == null || psychicGpuBuffer.IsDisposed || psychicGpuBuffer.VertexCount < at)
            {
                psychicGpuBuffer?.Dispose();
                psychicGpuBuffer = new DynamicVertexBuffer(device, PsychicGpuVertex.Declaration, Math.Max(at, 4096) * 5 / 4, BufferUsage.WriteOnly);
            }
            psychicGpuBuffer.SetData(psychicGpuVertices, 0, at, SetDataOptions.Discard);
        }

        // On the cached image's refresh: the tiles prepared and made into quads.
        private static bool TryRefreshPsychicGpu()
        {
            GraphicsDevice device = TileHeatManager.SharedHeatGpuDevice;
            if (!ThermalRework.Third || device == null || !TileHeatManager.SharedHeatGpuReady)
            { psychicGpuValid = false; return false; }
            using var measurement = PsychicReserveDiagnostics.MeasureTileDraw();
            surfaceScreen = Main.screenPosition;
            surfaceZoom = Main.GameViewMatrix.Zoom;
            surfaceCacheValid = false;
            try
            {
                PrepareMaterial(SurfaceSampleMargin);
                BuildPsychicGpu(device);
                psychicGpuValid = true;
            }
            finally { materialCells.Clear(); }
            return true;
        }

        // In place of the cached image and the direct path, with the button on.
        private static bool TryDrawPsychicGpu()
        {
            if (!psychicGpuValid) return false;
            Vector2 travel = Main.screenPosition - surfaceScreen;
            // The quads only cover samples within 48 pixels of the view they were made for.
            if (!ThermalRework.Third || Main.GameViewMatrix.Zoom != surfaceZoom
                || Math.Abs(travel.X) > SurfaceSampleMargin || Math.Abs(travel.Y) > SurfaceSampleMargin
                || psychicGpuQuads > 0 && (psychicGpuBuffer == null || psychicGpuBuffer.IsContentLost))
            { psychicGpuValid = false; return false; }
            if (psychicGpuQuads == 0) { PsychicReserveDiagnostics.RecordTileQuads(0); return true; }
            Effect effect = TileHeatManager.BeginSharedHeatGpu(out GraphicsDevice device);
            if (effect == null) { psychicGpuValid = false; return false; }
            device.SetVertexBuffer(psychicGpuBuffer);
            using (PsychicReserveDiagnostics.MeasureTileFlush())
            {
                effect.CurrentTechnique.Passes["Psychic"].Apply();
                foreach (PsychicGpuGroup group in psychicGpuReliefGroups)
                {
                    TileHeatManager.BindSharedHeatGpu(device, group.Texture);
                    TileHeatManager.DrawSharedHeatGpuQuads(device, group.FirstQuad, group.Quads);
                }
            }
            device.SetVertexBuffer(null);
            PsychicReserveDiagnostics.RecordTileQuads(psychicGpuQuads);
            return true;
        }

        private static void UnloadPsychicGpu()
        {
            DynamicVertexBuffer buffer = psychicGpuBuffer;
            Texture2D clear = psychicGpuClear;
            psychicGpuBuffer = null; psychicGpuClear = null; psychicGpuValid = false; psychicGpuQuads = 0;
            psychicGpuCursor.Clear(); psychicGpuReliefGroups.Clear();
            if (buffer != null || clear != null) Main.QueueMainThreadAction(() => { buffer?.Dispose(); clear?.Dispose(); });
        }
    }
}
