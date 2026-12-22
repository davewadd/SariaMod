using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Tiles.TerrainRedraw;
using Terraria;
using Terraria.Graphics;

namespace SariaMod.TileGlow
{
    // DEBUG (2026-12-22): with a screen of heated cave the fire's quads took about 4 ms
    // to build on every eighth frame and 2 ms on every tile redraw, one tile after the
    // other into a list per texture. Here a first pass over the tiles only works out
    // which quads each will have and where they go; writing them is then shared between
    // the processor's cores. The quads and their order are the same.
    public partial class TileHeatManager
    {
        private const int SharedHeatQuadsFrom = 1024;

        // A heated tile and the places its quads go to.
        private struct HeatGpuTile
        {
            internal int X, Y, FrameX, FrameY, Shape;
            // Its run in heatGpuTileRuns, or -1 without a texture, and its first quad there.
            internal int Run, Quad;
            internal int Foundation;
            internal float Turn;
        }

        private struct HeatGpuRun
        {
            internal Texture2D Texture;
            internal int First, Quads;
        }

        private static HeatGpuTile[] heatGpuTiles = Array.Empty<HeatGpuTile>();
        private static readonly List<HeatGpuRun> heatGpuTileRuns = new();
        private static readonly Dictionary<Texture2D, int> heatGpuRunOfTexture = new();

        private static void BeginHeatGpuTiles(int maximum)
        {
            if (heatGpuTiles.Length < maximum) heatGpuTiles = new HeatGpuTile[Math.Max(maximum, heatGpuTiles.Length * 2)];
            heatGpuTileRuns.Clear(); heatGpuRunOfTexture.Clear();
        }

        // Counts these quads to the texture's run. Returns the first one's place in it.
        private static int CountHeatGpuQuads(Texture2D texture, int quads, out int run)
        {
            if (!heatGpuRunOfTexture.TryGetValue(texture, out run))
            {
                heatGpuRunOfTexture[texture] = run = heatGpuTileRuns.Count;
                heatGpuTileRuns.Add(new HeatGpuRun { Texture = texture });
            }
            ref HeatGpuRun counted = ref CollectionsMarshal.AsSpan(heatGpuTileRuns)[run];
            counted.Quads += quads;
            return counted.Quads - quads;
        }

        // Lays the runs out one after the other from this quad on. Returns the end.
        private static int PlaceHeatGpuRuns(int from, List<HeatGpuGroup> groups)
        {
            groups.Clear();
            foreach (ref HeatGpuRun run in CollectionsMarshal.AsSpan(heatGpuTileRuns))
            {
                run.First = from;
                groups.Add(new HeatGpuGroup { Texture = run.Texture, FirstQuad = from, Quads = run.Quads });
                from += run.Quads;
            }
            return from;
        }

        // BuildHeatGpuGlow, shared.
        private static void BuildHeatGpuGlowShared(GraphicsDevice device)
        {
            BeginHeatGpuTiles(heatMaterialCells.Count);
            bool pink = PsychicFieldTileVisuals.ThermalTakesOver;
            int tiles = 0, foundation = 0;
            foreach (ref readonly HeatMaterialCell cell in CollectionsMarshal.AsSpan(heatMaterialCells))
            {
                if (!CanDrawMoltenTerrainCell(cell.X, cell.Y)) continue;
                Tile tile = Main.tile[cell.X, cell.Y];
                ref HeatGpuTile placed = ref heatGpuTiles[tiles++];
                placed.X = cell.X; placed.Y = cell.Y;
                placed.Shape = tile.IsHalfBlock ? 5 : (int)tile.Slope;
                placed.Turn = pink ? PsychicFieldTileVisuals.ThermalPink(cell.X, cell.Y) : 0f;
                int quads = placed.Shape == 0 ? 1 : MoltenTerrainRuns(placed.Shape).Length;
                placed.Foundation = foundation;
                foundation += quads;
                placed.Run = -1;
                if (!TryGetMoltenTerrainTexture(tile, cell.X, cell.Y, out Texture2D texture, out Rectangle frame)) continue;
                placed.FrameX = frame.X; placed.FrameY = frame.Y;
                placed.Quad = CountHeatGpuQuads(texture, quads, out placed.Run);
            }
            heatGpuFoundationQuads = foundation;
            heatGpuGlowQuads = PlaceHeatGpuRuns(foundation, heatGpuReliefGroups);
            int vertices = heatGpuGlowQuads * 4;
            if (heatGpuGlowVertices.Length < vertices) heatGpuGlowVertices = new HeatGpuVertex[Math.Max(vertices, heatGpuGlowVertices.Length * 2)];
            SharedLoop.Run(tiles, SharedHeatQuadsFrom, (first, end) =>
            {
                for (int i = first; i < end; i++) WriteHeatGlowTile(heatGpuTiles[i]);
            });
            UploadHeatGpuVertices(device, ref heatGpuGlowBuffer, heatGpuGlowVertices, vertices);
        }

        private static readonly Rectangle[] wholeTile = { new(0, 0, 16, 16) };

        private static void WriteHeatGlowTile(in HeatGpuTile tile)
        {
            var color = new Color((byte)Math.Round(Math.Clamp(tile.Turn, 0f, 1f) * 255f), (byte)0, (byte)0, (byte)255);
            HeatGpuRun run = tile.Run < 0 ? default : heatGpuTileRuns[tile.Run];
            ReadOnlySpan<Rectangle> pieces = tile.Shape == 0 ? wholeTile : MoltenTerrainRuns(tile.Shape);
            for (int i = 0; i < pieces.Length; i++)
            {
                Rectangle piece = pieces[i];
                var world = new Rectangle(tile.X * 16 + piece.X, tile.Y * 16 + piece.Y, piece.Width, piece.Height);
                WriteHeatGpuQuad(heatGpuGlowVertices, tile.Foundation + i, world, default, null, new VertexColors(color));
                if (run.Texture == null) continue;
                WriteHeatGpuQuad(heatGpuGlowVertices, run.First + tile.Quad + i, world,
                    new Rectangle(tile.FrameX + piece.X, tile.FrameY + piece.Y, piece.Width, piece.Height), run.Texture, new VertexColors(color));
            }
        }

        private static void WriteHeatGpuQuad(HeatGpuVertex[] vertices, int quad, Rectangle world, Rectangle source, Texture2D texture, in VertexColors colors)
        {
            float left = 0f, top = 0f, right = 0f, bottom = 0f;
            if (texture != null)
            {
                const float inset = IceObjectFrostMath.SheetInset;
                left = (source.X + inset) / texture.Width; top = (source.Y + inset) / texture.Height;
                right = (source.X + source.Width - inset) / texture.Width; bottom = (source.Y + source.Height - inset) / texture.Height;
            }
            Span<HeatGpuVertex> corners = vertices.AsSpan(quad * 4, 4);
            corners[0] = new HeatGpuVertex { Position = new Vector2(world.Left, world.Top), Color = colors.TopLeftColor, TextureCoordinate = new Vector2(left, top) };
            corners[1] = new HeatGpuVertex { Position = new Vector2(world.Right, world.Top), Color = colors.TopRightColor, TextureCoordinate = new Vector2(right, top) };
            corners[2] = new HeatGpuVertex { Position = new Vector2(world.Left, world.Bottom), Color = colors.BottomLeftColor, TextureCoordinate = new Vector2(left, bottom) };
            corners[3] = new HeatGpuVertex { Position = new Vector2(world.Right, world.Bottom), Color = colors.BottomRightColor, TextureCoordinate = new Vector2(right, bottom) };
        }

        // The quads and skipped tiles of BeginMoltenSolidRebuild, shared. Returns how many.
        private static int BuildMoltenNativesShared(Rectangle area)
        {
            BeginHeatGpuTiles(heatMaterialCells.Count);
            bool pink = PsychicFieldTileVisuals.ThermalTakesOver;
            int tiles = 0;
            foreach (ref readonly HeatMaterialCell cell in CollectionsMarshal.AsSpan(heatMaterialCells))
            {
                if (!cell.Native || !area.Contains(cell.X, cell.Y)) continue;
                Tile tile = Main.tile[cell.X, cell.Y];
                if (!IsMoltenNativeTile(tile, cell.X, cell.Y) || !CanDrawHeatAt(cell.X, cell.Y)
                    || !TryGetMoltenTerrainTexture(tile, cell.X, cell.Y, out Texture2D texture, out Rectangle frame)) continue;
                ref HeatGpuTile placed = ref heatGpuTiles[tiles++];
                placed.X = cell.X; placed.Y = cell.Y; placed.FrameX = frame.X; placed.FrameY = frame.Y;
                placed.Turn = pink ? PsychicFieldTileVisuals.ThermalPink(cell.X, cell.Y) : 0f;
                placed.Quad = CountHeatGpuQuads(texture, 1, out placed.Run);
                moltenSkipMask[(cell.Y - area.Top) * area.Width + cell.X - area.Left] = 1;
            }
            PlaceHeatGpuRuns(0, heatGpuNativeGroups);
            if (heatGpuNativeVertices.Length < tiles * 4) heatGpuNativeVertices = new HeatGpuVertex[Math.Max(tiles * 4, heatGpuNativeVertices.Length * 2)];
            TerrainLight.Copy(area);
            SharedLoop.Run(tiles, SharedHeatQuadsFrom, (first, end) =>
            {
                Vector128<float> quarterBytes = Vector128.Create(TerrainLight.Brightness * 63.75f);
                for (int i = first; i < end; i++)
                {
                    ref readonly HeatGpuTile tile = ref heatGpuTiles[i];
                    VertexColors light = TerrainLightMath.Corners(ref TerrainLight.At(tile.X - area.Left, tile.Y - area.Top), TerrainLight.Stride, quarterBytes);
                    light.TopLeftColor = MoltenNativeLight(light.TopLeftColor, tile.Turn); light.TopRightColor = MoltenNativeLight(light.TopRightColor, tile.Turn);
                    light.BottomLeftColor = MoltenNativeLight(light.BottomLeftColor, tile.Turn); light.BottomRightColor = MoltenNativeLight(light.BottomRightColor, tile.Turn);
                    HeatGpuRun run = heatGpuTileRuns[tile.Run];
                    WriteHeatGpuQuad(heatGpuNativeVertices, run.First + tile.Quad, new Rectangle(tile.X * 16, tile.Y * 16, 16, 16),
                        new Rectangle(tile.FrameX, tile.FrameY, 16, 16), run.Texture, light);
                }
            });
            return tiles;
        }
    }
}
