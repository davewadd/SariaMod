using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Performance;
using SariaMod.Tiles.TerrainRedraw;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-19: the tile effects "need to be progressed further
    // with optimizations"). With a cave heated, the heat lights make Terraria draw
    // every tile in view on each of its tile redraws: about 10,000 tiles and 12 ms
    // on every fourth frame in the 2026-11-20 recording, against about 1,200 tiles
    // in the same cave unheated. A plain, deeply buried heated tile is drawn by the
    // graphics card instead (HeatMoltenTerrain.Gpu.cs): its texture times the light
    // at its four corners, and Terraria is told to skip it.
    //
    // The two must never disagree, or a tile is drawn by neither. So the tiles to
    // skip and the quads drawn in their place are made together, when Terraria
    // starts its redraw, and both stay as they are until its next redraw:
    //  - only tiles this file knows Terraria draws in the plain way are taken:
    //    whole, unpainted natural ground with nothing shiny, glowing or
    //    animated, no liquid, buried at least two tiles deep;
    //  - the quads are drawn on every frame right after Terraria's solid tiles,
    //    whatever the DEBUG button says, for as long as that redraw's skips stand.
    public partial class TileHeatManager
    {
        private static bool[] moltenNativeTypes;
        private static byte[] moltenSkipMask = Array.Empty<byte>();
        private static Rectangle moltenSkipArea;
        private static int moltenNativeCount;
        private static bool moltenSolidRebuild;
        private static DynamicVertexBuffer heatGpuNativeBuffer;
        private static HeatGpuVertex[] heatGpuNativeVertices = Array.Empty<HeatGpuVertex>();
        private static readonly System.Collections.Generic.List<HeatGpuGroup> heatGpuNativeGroups = new();
        private static readonly System.Collections.Generic.Dictionary<Texture2D, System.Collections.Generic.List<HeatGpuVertex>> heatGpuNativeByTexture = new();

        internal static bool HasMoltenSkip => moltenSkipArea.Width != 0;

        private static bool IsMoltenNativeType(int type)
        {
            bool[] types = moltenNativeTypes ??= BuildMoltenNativeTypes();
            return (uint)type < (uint)types.Length && types[type];
        }

        private static bool[] BuildMoltenNativeTypes()
        {
            var types = new bool[TileID.Count];
            foreach (int type in new int[] { TileID.Dirt, TileID.Stone, TileID.Grass, TileID.CorruptGrass, TileID.Ebonstone,
                TileID.ClayBlock, TileID.Sand, TileID.Ash, TileID.Mud, TileID.JungleGrass, TileID.HallowedGrass, TileID.Ebonsand,
                TileID.Pearlsand, TileID.Pearlstone, TileID.Silt, TileID.SnowBlock, TileID.IceBlock, TileID.CorruptIce,
                TileID.HallowedIce, TileID.CrimsonGrass, TileID.FleshIce, TileID.Crimstone, TileID.Slush, TileID.Crimsand,
                TileID.Marble, TileID.Granite, TileID.Sandstone, TileID.HardenedSand, TileID.CorruptHardenedSand,
                TileID.CrimsonHardenedSand, TileID.CorruptSandstone, TileID.CrimsonSandstone, TileID.HallowHardenedSand,
                TileID.HallowSandstone, TileID.GreenMoss, TileID.BrownMoss, TileID.RedMoss, TileID.BlueMoss, TileID.PurpleMoss })
            {
                // Named natural ground, and still nothing Terraria treats specially.
                types[type] = Main.tileSolid[type] && !Main.tileSolidTop[type] && !Main.tileFrameImportant[type]
                    && Main.tileBlockLight[type] && !Main.tileShine2[type] && Main.tileShine[type] == 0
                    && !Main.tileSpelunker[type] && Main.tileOreFinderPriority[type] == 0 && !Main.tileLighted[type]
                    && Main.tileGlowMask[type] <= 0 && !TileID.Sets.NotReallySolid[type];
            }
            return types;
        }

        // Whether this material cell is one the graphics card can stand in for.
        private static bool IsMoltenNativeTile(Tile tile, int x, int y)
            => tile.HasTile && !tile.IsActuated && !tile.IsHalfBlock && (int)tile.Slope == 0 && tile.TileColor == 0
                && tile.LiquidAmount == 0
                && IsMoltenNativeType(tile.TileType) && HeatRouteDepth(x, y) >= 2;

        // Burial depth of a heated tile the last walk saw, or -1.
        private static int HeatRouteDepth(int x, int y)
        {
            uint column = unchecked((uint)(x - heatRouteLeft)), row = unchecked((uint)(y - heatRouteTop));
            if (column >= (uint)heatRouteWidth || row >= (uint)heatRouteHeight) return -1;
            return heatRouteMask[(int)row * heatRouteWidth + (int)column] - 1;
        }

        // Asked by the tile redraw hook for every tile (IceObjectSpriteRenderer.Pre).
        internal static bool SkipsNativeTile(int x, int y) => moltenSolidRebuild && InMoltenSkip(x, y);

        private static bool InMoltenSkip(int x, int y)
        {
            Rectangle area = moltenSkipArea;
            uint column = unchecked((uint)(x - area.Left)), row = unchecked((uint)(y - area.Top));
            return column < (uint)area.Width && row < (uint)area.Height && moltenSkipMask[(int)row * area.Width + (int)column] != 0;
        }

        // What Terraria tints a one piece tile with: the light at its corners, and
        // under psychic the tint IceTileLighting gives a heated tile.
        private static Color MoltenNativeLight(Color light, float pinkTurn)
        {
            if (pinkTurn > 0f)
            {
                Vector3 original = light.ToVector3();
                light = new Color(Vector3.Lerp(original, Vector3.Max(original, new Vector3(.9f, .35f, .78f)), pinkTurn * .35f));
            }
            light.A = 255;
            return light;
        }

        // Terraria is about to redraw its solid tile image: the tiles it will skip
        // and the quads drawn in their place, made together.
        private static void BeginMoltenSolidRebuild()
        {
            moltenSolidRebuild = false;
            moltenSkipArea = Rectangle.Empty;
            moltenNativeCount = 0;
            if (!Diagnostics.ThermalRework.Second || Main.drawToScreen || !HeatGpuGlowActive || heatMaterialCells.Count == 0)
            {
                PerformanceProfiler.SetCounter(PerformanceCounter.HeatTilesDrawnInImage, 0);
                return;
            }
            Rectangle area = heatGlowCurrentArea;
            int cells = area.Width * area.Height;
            if (moltenSkipMask.Length < cells) moltenSkipMask = new byte[cells];
            else Array.Clear(moltenSkipMask, 0, cells);
            int count = Diagnostics.ThermalRework.Debug && TerrainLight.Available ? BuildMoltenNativesShared(area) : BuildMoltenNatives(area);
            if (count == 0)
            {
                PerformanceProfiler.SetCounter(PerformanceCounter.HeatTilesDrawnInImage, 0);
                return;
            }
            UploadHeatGpuVertices(HeatGpuDevice, ref heatGpuNativeBuffer, heatGpuNativeVertices, count * 4);
            moltenNativeCount = count;
            moltenSkipArea = area;
            moltenSolidRebuild = true;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatTilesDrawnInImage, count);
        }

        private static int BuildMoltenNatives(Rectangle area)
        {
            foreach (var list in heatGpuNativeByTexture.Values) list.Clear();
            bool pink = PsychicFieldTileVisuals.ThermalTakesOver;
            int count = 0;
            foreach (HeatMaterialCell cell in heatMaterialCells)
            {
                if (!cell.Native || !area.Contains(cell.X, cell.Y)) continue;
                Tile tile = Main.tile[cell.X, cell.Y];
                if (!IsMoltenNativeTile(tile, cell.X, cell.Y) || !CanDrawHeatAt(cell.X, cell.Y)
                    || !TryGetMoltenTerrainTexture(tile, cell.X, cell.Y, out Texture2D texture, out Rectangle frame)) continue;
                if (!heatGpuNativeByTexture.TryGetValue(texture, out var list))
                    heatGpuNativeByTexture[texture] = list = new System.Collections.Generic.List<HeatGpuVertex>(4096);
                Lighting.GetCornerColors(cell.X, cell.Y, out VertexColors light, 1f);
                float turn = pink ? PsychicFieldTileVisuals.ThermalPink(cell.X, cell.Y) : 0f;
                AddHeatNativeQuad(list, cell.X, cell.Y, frame, texture, light, turn);
                moltenSkipMask[(cell.Y - area.Top) * area.Width + cell.X - area.Left] = 1;
                count++;
            }
            int vertices = count * 4;
            if (heatGpuNativeVertices.Length < vertices) heatGpuNativeVertices = new HeatGpuVertex[Math.Max(vertices, heatGpuNativeVertices.Length * 2)];
            heatGpuNativeGroups.Clear();
            int at = 0;
            foreach (var pair in heatGpuNativeByTexture)
            {
                if (pair.Value.Count == 0) continue;
                pair.Value.CopyTo(heatGpuNativeVertices, at);
                heatGpuNativeGroups.Add(new HeatGpuGroup { Texture = pair.Key, FirstQuad = at / 4, Quads = pair.Value.Count / 4 });
                at += pair.Value.Count;
            }
            return count;
        }

        private static void AddHeatNativeQuad(System.Collections.Generic.List<HeatGpuVertex> list, int x, int y, Rectangle frame,
            Texture2D texture, VertexColors light, float turn)
        {
            const float inset = IceObjectFrostMath.SheetInset;
            float left = (frame.X + inset) / texture.Width, top = (frame.Y + inset) / texture.Height;
            float right = (frame.X + 16 - inset) / texture.Width, bottom = (frame.Y + 16 - inset) / texture.Height;
            float worldX = x * 16, worldY = y * 16;
            list.Add(new HeatGpuVertex { Position = new Vector2(worldX, worldY), Color = MoltenNativeLight(light.TopLeftColor, turn), TextureCoordinate = new Vector2(left, top) });
            list.Add(new HeatGpuVertex { Position = new Vector2(worldX + 16, worldY), Color = MoltenNativeLight(light.TopRightColor, turn), TextureCoordinate = new Vector2(right, top) });
            list.Add(new HeatGpuVertex { Position = new Vector2(worldX, worldY + 16), Color = MoltenNativeLight(light.BottomLeftColor, turn), TextureCoordinate = new Vector2(left, bottom) });
            list.Add(new HeatGpuVertex { Position = new Vector2(worldX + 16, worldY + 16), Color = MoltenNativeLight(light.BottomRightColor, turn), TextureCoordinate = new Vector2(right, bottom) });
        }

        private static void EndMoltenSolidRebuild() => moltenSolidRebuild = false;

        // Right after Terraria draws its solid tiles: the tiles its last redraw skipped.
        private static void DrawHeatGpuNatives()
        {
            if (!HasMoltenSkip || moltenNativeCount == 0 || heatGpuEffect == null || heatGpuNativeBuffer == null) return;
            GraphicsDevice device = HeatGpuDevice;
            // A lost buffer is filled again from the copy the redraw made.
            if (heatGpuNativeBuffer.IsContentLost)
                heatGpuNativeBuffer.SetData(heatGpuNativeVertices, 0, moltenNativeCount * 4, SetDataOptions.Discard);
            EnsureHeatGpuShared(device);
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainDraw);
            heatGpuEffect.Parameters["MatrixTransform"].SetValue(HeatGpuTransform(device));
            device.BlendState = BlendState.AlphaBlend;
            device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            device.SetVertexBuffer(heatGpuNativeBuffer);
            device.Indices = heatGpuIndices;
            heatGpuEffect.CurrentTechnique.Passes["Native"].Apply();
            foreach (HeatGpuGroup group in heatGpuNativeGroups)
            {
                device.Textures[0] = group.Texture; device.SamplerStates[0] = SamplerState.PointClamp;
                DrawHeatGpuQuads(device, group.FirstQuad, group.Quads);
            }
            device.SetVertexBuffer(null);
        }

        private static void ClearMoltenNative()
        {
            moltenSkipArea = Rectangle.Empty;
            moltenNativeCount = 0;
            moltenSolidRebuild = false;
            PerformanceProfiler.SetCounter(PerformanceCounter.HeatTilesDrawnInImage, 0);
        }
    }
}
