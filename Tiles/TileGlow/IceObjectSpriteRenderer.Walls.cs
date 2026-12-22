using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using SariaMod.Performance;
using SariaMod.Tiles.TerrainRedraw;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    // DEBUG (2026-12-22): Terraria redraws the walls in view every fourth frame. In an
    // open place with many walls that took 2 ms, and 13 ms with fire, ice and psychic on
    // them: four or five dictionary reads per wall for its coats, and each wall and coat
    // passed on through several calls. Here the coats are read first, on all processor
    // cores as Terraria reads its lights, and the walls and coats go straight into two
    // vertex buffers in Terraria's order. What Terraria draws as separate sprites over
    // them (outlines, walls with their own light) still goes through its sprite batch.
    public sealed partial class IceObjectSpriteRenderer
    {
        private delegate Texture2D WallTextureCall(WallDrawing self, Tile tile, int x, int y);

        private struct WallCoats
        {
            internal float Frost, Heat, Psychic, Pink;
            internal bool Any => Frost > 1f / 255f || Heat > 1f / 255f || Psychic > 1f / 255f;
        }

        private const int SharedWallsFrom = 1000;
        private static WallTextureCall wallTexture;
        private static bool otherModsDrawWalls;
        private static TerrainQuads wallQuads, coatQuads;
        private static WallCoats[] wallCoats = Array.Empty<WallCoats>();
        private static readonly Dictionary<int, Texture2D> wallTextures = new();
        private static readonly VertexColors illuminantWall = new(Color.White);

        private static void LoadWalls()
        {
            wallTexture = typeof(WallDrawing).GetMethod("GetTileDrawTexture", Methods).CreateDelegate<WallTextureCall>();
            // Another mod that looks at or draws on every wall must keep being asked in Terraria's order.
            otherModsDrawWalls = new[] { "HookPreDraw", "HookPostDraw" }.Any(name => ((Array)typeof(WallLoader).GetField(name, Methods).GetValue(null)).Length != 0);
        }

        private static void UnloadWalls()
        {
            wallTexture = null;
            wallTextures.Clear();
            (TerrainQuads walls, TerrainQuads coats) = (wallQuads, coatQuads);
            wallQuads = coatQuads = null;
            Main.QueueMainThreadAction(() => { walls?.Dispose(); coats?.Dispose(); });
        }

        // The walls Terraria's loop goes through, less those that end up outside of the
        // wall image: it adds the image's own margin of twelve tiles twice.
        private static Rectangle WallsInView()
        {
            Point zoomedOut = Main.GetScreenOverdrawOffset();
            (int left, int right) = InView(Main.screenPosition.X, Main.screenWidth, Main.maxTilesX, 2, zoomedOut.X);
            (int top, int bottom) = InView(Main.screenPosition.Y, Main.screenHeight, Main.maxTilesY, 5, zoomedOut.Y);
            return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

            static (int First, int End) InView(float screen, int size, int worldTiles, int extra, int hidden)
            {
                int margin = Main.offScreenRange, marginTiles = margin / 16;
                int first = Math.Max((int)((screen - margin) / 16f - 1f), marginTiles + 4) - marginTiles + hidden;
                int end = Math.Min((int)((screen + size + margin) / 16f) + extra, worldTiles - marginTiles - 4) + marginTiles - hidden;
                // A wall's picture is 32 pixels, from 8 before its tile to 8 after.
                return (Math.Max(first, ((int)screen - margin - 24) / 16), Math.Min(end, ((int)screen + size + margin + 8) / 16 + 1));
            }
        }

        private static bool TryDrawWalls(WallDrawing drawing)
        {
            if (!TerrainRedraw.Active || otherModsDrawWalls || Main.drawToScreen) return false;
            RenderTargetBinding[] targets = Main.instance.GraphicsDevice.GetRenderTargets();
            if (targets.Length != 1 || targets[0].RenderTarget != Main.instance.wallTarget) return false;
            try { DrawWalls(drawing, WallsInView()); }
            catch (Exception exception) { TerrainRedraw.HandBack("wall", exception); return false; }
            Main.instance.DrawTileCracks(2, Main.LocalPlayer.hitReplace);
            Main.instance.DrawTileCracks(2, Main.LocalPlayer.hitTile);
            return true;
        }

        private static void DrawWalls(WallDrawing drawing, Rectangle view)
        {
            wallQuads ??= new TerrainQuads(); coatQuads ??= new TerrainQuads();
            wallQuads.Begin(view.Width * view.Height);
            wallTextures.Clear();
            bool coated = shader != null && ReadWallCoats(view);
            coatQuads.Begin(coated ? view.Width * view.Height * 2 : 0);
            AddWalls(drawing, view, coated);
            wallQuads.Upload(0, 0);
            wallQuads.DrawRuns(BlendState.AlphaBlend, SamplerState.LinearClamp);
            if (coatQuads.Count == 0) return;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteFlush);
            coatQuads.Upload(0, 0, shader);
            coatQuads.DrawRuns(BlendState.AlphaBlend, SamplerState.LinearClamp);
            if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.ThermalCoatingFlushes);
        }

        // Every wall's coats for this redraw. Nothing they are read from changes while
        // Terraria draws. Returns whether any effect is on screen at all.
        private static bool ReadWallCoats(Rectangle view)
        {
            if (!TileGlowManager.HasRetainedWallVisuals && !TileHeatManager.HasHeatCoats && !PsychicFieldTileVisuals.HasRetainedVisuals) return false;
            int walls = CountWalls(view);
            if (walls == 0) return false;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.ThermalSpriteCoating);
            int cells = view.Width * view.Height;
            if (wallCoats.Length < cells) wallCoats = new WallCoats[cells];
            TileHeatManager.PrepareSharedWallHeat();
            // In the open there are few walls, and handing them out takes longer than reading them.
            int shareFrom = walls < SharedWallsFrom ? int.MaxValue : 0;
            SharedLoop.Run(view.Width, shareFrom, (first, end) =>
            {
                for (int column = first; column < end; column++)
                for (int row = 0; row < view.Height; row++)
                    wallCoats[row * view.Width + column] = Main.tile[view.X + column, view.Y + row].WallType == 0
                        ? default : ReadWallCoat(view.X + column, view.Y + row, true);
            });
            return true;
        }

        private static int CountWalls(Rectangle view)
        {
            int walls = 0;
            for (int x = view.Left; x < view.Right; x++)
            for (int y = view.Top; y < view.Bottom; y++)
                if (Main.tile[x, y].WallType != 0) walls++;
            return walls;
        }

        private static void AddWalls(WallDrawing drawing, Rectangle view, bool coated)
        {
            ref Vector128<float> raw = ref TerrainLight.Copy(view);
            int stride = TerrainLight.Stride;
            float limit = (int)(120f * (1f - Main.gfxQuality) + 40f * Main.gfxQuality);
            Vector128<float> toBytes = Vector128.Create(TerrainLight.Brightness * 255f), quarterBytes = Vector128.Create(TerrainLight.Brightness * 63.75f);
            var outlined = new Color((int)(limit * .4f), (int)(limit * .35f), (int)(limit * .3f));
            int moveX = Main.offScreenRange - (int)Main.screenPosition.X, moveY = Main.offScreenRange - (int)Main.screenPosition.Y;
            Context previous = context;
            context = new Context { Batch = Main.spriteBatch, IsWall = true };
            try
            {
                for (int column = 0; column < view.Width; column++)
                for (int row = 0; row < view.Height; row++)
                {
                    int x = view.X + column, y = view.Y + row;
                    Tile tile = Main.tile[x, y];
                    int type = tile.WallType;
                    if (type == 0 || HidesWall(x, y)) continue;
                    WallCoats coats = coated ? wallCoats[row * view.Width + column] : default;
                    context.Opacity = coats.Frost; context.HeatOpacity = coats.Heat; context.PsychicOpacity = coats.Psychic; context.Pink = coats.Pink;
                    if (coats.Any) wallMatches++;
                    wallCells++;
                    // Only modded walls have callbacks here: with any on all walls, Terraria's loop is used.
                    if (type >= WallID.Count && !WallLoader.PreDraw(x, y, type, Main.spriteBatch))
                    {
                        WallLoader.PostDraw(x, y, type, Main.spriteBatch);
                        continue;
                    }
                    ref Vector128<float> center = ref Unsafe.Add(ref raw, row * stride + column);
                    bool illuminant = tile.WallColor == PaintID.IlluminantPaint;
                    Color light = illuminant ? Color.White : TerrainLightMath.ToColor(TerrainLightMath.Bytes(center, toBytes));
                    if (light.R == 0 && light.G == 0 && light.B == 0 && y < Main.UnderworldLayer) continue;
                    var place = new Rectangle(x * 16 + moveX - 8, y * 16 + moveY - 8, 32, 32);
                    var source = new Rectangle(tile.WallFrameX, tile.WallFrameY + AnimationRow(type, x, y) * 180, 32, 32);
                    Texture2D texture = TextureOf(drawing, tile, x, y);
                    if (IsLitFlat(type) || WorldGen.SolidTile(tile))
                    {
                        Main.spriteBatch.Draw(texture, new Vector2(place.X, place.Y), source, type == WallID.RainbowBrick ? Main.DiscoColor : light,
                            0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
                    }
                    else
                    {
                        VertexColors colors;
                        if (type == WallID.RainbowBrick) colors = new VertexColors(Main.DiscoColor);
                        else if (illuminant) colors = illuminantWall;
                        else colors = TerrainLightMath.Corners(ref center, stride, quarterBytes);
                        nativeWallCommands++;
                        AddWallQuad(wallQuads, texture, place, source, colors, 0f);
                        if (coats.Any) AddWallCoats(texture, place, source, coats);
                    }
                    if (light.R > outlined.R || light.G > outlined.G || light.B > outlined.B) DrawWallOutlines(x, y, type, light, new Vector2(place.X + 8, place.Y + 8));
                    if (type >= WallID.Count) WallLoader.PostDraw(x, y, type, Main.spriteBatch);
                }
            }
            finally { context = previous; }
        }

        // Tinted by one light instead of smoothly between its corners.
        private static bool IsLitFlat(int type) => Main.wallLight[type] || type == WallID.OrangeStainedGlass
            || type is >= WallID.PurpleStainedGlass and <= WallID.RainbowStainedGlass;

        private static Texture2D TextureOf(WallDrawing drawing, Tile tile, int x, int y)
        {
            int key = tile.WallType << 5 | tile.WallColor;
            if (wallTextures.TryGetValue(key, out Texture2D texture)) return texture;
            Main.instance.LoadWall(tile.WallType);
            return wallTextures[key] = wallTexture(drawing, tile, x, y);
        }

        // The two starry glass walls are at a different frame from place to place.
        private static int AnimationRow(int type, int x, int y)
        {
            const int ticksPerFrame = 20;
            return type is WallID.GoldStarryGlassWall or WallID.BlueStarryGlassWall ? (Main.wallFrameCounter[type] + x * 11 + y * 27) % (ticksPerFrame * 8) / ticksPerFrame : Main.wallFrame[type];
        }

        private static void AddWallQuad(TerrainQuads quads, Texture2D texture, Rectangle area, Rectangle source, VertexColors colors, float depth)
            => quads.SetQuad(quads.Append(texture), area, source.X / (float)texture.Width, source.Y / (float)texture.Height,
                (source.X + source.Width) / (float)texture.Width, (source.Y + source.Height) / (float)texture.Height, colors, depth);

        // In WallTile's order and strengths: psychic, frost, heat.
        private static void AddWallCoats(Texture2D texture, Rectangle area, Rectangle source, in WallCoats coats)
        {
            bool thermal = coats.Frost > 1f / 255f || coats.Heat > 1f / 255f;
            if (coats.Psychic > 1f / 255f && (!thermal || PinkOverThermal)) AddWallCoat(texture, area, source, Color.White * coats.Psychic, EncodePsychicDepth(0f));
            if (coats.Frost > 1f / 255f) AddWallCoat(texture, area, source, ThermalCoat(false, coats.Frost, coats.Pink), IceObjectFrostMath.EncodeDepth(0f));
            if (coats.Heat > 1f / 255f) AddWallCoat(texture, area, source, ThermalCoat(true, coats.Heat, coats.Pink), EncodeHeatDepth(0f));
        }

        private static void AddWallCoat(Texture2D texture, Rectangle area, Rectangle source, Color coat, float depth)
        {
            if (coat == Color.Transparent) return;
            AddWallQuad(coatQuads, texture, area, source, new VertexColors(coat), depth);
            wallSprites++; coatedSprites++;
            if (depth == EncodePsychicDepth(0f)) { psychicSprites++; CountPsychicCoat(true); return; }
            bool heat = depth == EncodeHeatDepth(0f);
            if (heat) heatSprites++;
            CountThermalCoat(heat, true);
        }

        private static void DrawWallOutlines(int x, int y, int type, Color light, Vector2 corner)
        {
            if (Differs(x - 1, y)) Outline(0, 0, 2, 16);
            if (Differs(x + 1, y)) Outline(14, 0, 2, 16);
            if (Differs(x, y - 1)) Outline(0, 0, 16, 2);
            if (Differs(x, y + 1)) Outline(0, 14, 16, 2);

            bool Differs(int besideX, int besideY)
            {
                int beside = Main.tile[besideX, besideY].WallType;
                return beside > 0 && Main.wallBlend[beside] != Main.wallBlend[type];
            }

            void Outline(int left, int top, int width, int height)
                => Main.spriteBatch.Draw(TextureAssets.WallOutline.Value, corner + new Vector2(left, top), new Rectangle(left, top, width, height),
                    light, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
        }

        // WallDrawing.FullTile: a whole block with whole blocks at its sides covers the wall.
        private static bool HidesWall(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            if (Main.tile[x - 1, y].BlockType != BlockType.Solid || Main.tile[x + 1, y].BlockType != BlockType.Solid || !tile.HasTile) return false;
            int type = tile.TileType;
            if (type < TileID.Sets.DrawsWalls.Length && TileID.Sets.DrawsWalls[type] || !Main.tileSolid[type] || Main.tileSolidTop[type]) return false;
            int frameX = tile.TileFrameX, frameY = tile.TileFrameY;
            bool inner = frameX is (>= 18 and <= 54) or (>= 108 and <= 144);
            if (Main.tileLargeFrames[type] > 0) return inner && (frameY == 18 || frameY == 108);
            if (frameY == 18) return inner;
            return frameY >= 90 && frameY <= 196 && (frameX <= 70 || frameX >= 144 && frameX <= 232);
        }
    }
}
