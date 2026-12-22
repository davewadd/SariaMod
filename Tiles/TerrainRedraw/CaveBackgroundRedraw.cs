using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace SariaMod.Tiles.TerrainRedraw
{
    // DEBUG (2026-12-22): one frame before each solid tile redraw Terraria redraws the
    // cave background, 7 to 11 ms underground: a 16 by 16 piece for every tile in view,
    // most of them behind solid ground, each lit as up to nine sprites. Its three large
    // layers (dirt, rock, above the underworld) are drawn here with the same pieces and
    // the same light. The rest of the background, and a background fading into another
    // for a few redraws, stays with Terraria.
    public sealed class CaveBackgroundRedraw : ModSystem
    {
        private const int Tile = 16, RowsPerPiece = 6;
        // Main.DrawBackground dims its layers by this.
        private const float Dim = .9f;
        private static readonly VertexColors unlit = new(Color.Black);

        // The layers' loops, in the order Main.DrawBackground has them.
        private enum Layer { Dirt, DirtFading, Rock, Lava }

        private static LitTerrainImage image;
        private static TerrainQuads dirt;
        private static readonly Dictionary<Texture2D, bool> hasHoles = new();
        private static Func<Main, int> startX, startY, loopsX, loopsY;
        private static Func<float> fade;

        public override void Load()
        {
            if (Main.dedServ) return;
            startX = TerrainLight.Read<Func<Main, int>>(typeof(Main), "bgStartX"); startY = TerrainLight.Read<Func<Main, int>>(typeof(Main), "bgStartY");
            loopsX = TerrainLight.Read<Func<Main, int>>(typeof(Main), "bgLoops"); loopsY = TerrainLight.Read<Func<Main, int>>(typeof(Main), "bgLoopsY");
            fade = TerrainLight.Read<Func<float>>(typeof(Main), "ugBackTransition");
            IL.Terraria.Main.DrawBackground += TakeLayers;
        }

        public override void Unload()
        {
            if (Main.dedServ) return;
            IL.Terraria.Main.DrawBackground -= TakeLayers;
            startX = startY = loopsX = loopsY = null; fade = null;
            hasHoles.Clear();
            (LitTerrainImage ownedImage, TerrainQuads ownedDirt) = (image, dirt);
            image = null; dirt = null;
            Main.QueueMainThreadAction(() => { ownedImage?.Dispose(); ownedDirt?.Dispose(); });
        }

        // Each layer's loop starts right after its sideways shift is worked out:
        // "if (shift == -8) shift = 8; for (int i = 0; i < bgLoops; i++)". There the loop
        // is skipped when DrawLayer has drawn the layer.
        private static void TakeLayers(ILContext context)
        {
            var cursor = new ILCursor(context);
            int styles = -1, oldStyles = -1;
            if (!cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(7), i => i.MatchNewarr<int>(), i => i.MatchStloc(out styles),
                    i => i.MatchLdcI4(7), i => i.MatchNewarr<int>(), i => i.MatchStloc(out oldStyles)))
                throw new InvalidOperationException("The native background styles were not found.");
            foreach (Layer layer in Enum.GetValues<Layer>())
            {
                int shift = -1, counter = -1;
                ILLabel condition = null;
                if (!cursor.TryGotoNext(MoveType.After, i => i.MatchLdcI4(-8), i => i.MatchBneUn(out _), i => i.MatchLdcI4(8), i => i.MatchStloc(out shift),
                        i => i.MatchLdcI4(0), i => i.MatchStloc(out counter), i => i.MatchBr(out condition)))
                    throw new InvalidOperationException($"The native {layer} background loop was not found.");
                ILCursor end = cursor.Clone().Goto(condition.Target);
                if (!end.TryGotoNext(MoveType.After, i => i.MatchLdloc(counter), i => i.MatchLdarg(0), i => i.MatchLdfld<Main>("bgLoops"), i => i.MatchBlt(out _)))
                    throw new InvalidOperationException($"The end of the native {layer} background loop was not found.");
                ILLabel done = end.MarkLabel();
                cursor.Index -= 3;
                cursor.MoveAfterLabels();
                cursor.Emit(OpCodes.Ldc_I4, (int)layer);
                cursor.Emit(OpCodes.Ldloc, shift); cursor.Emit(OpCodes.Ldloc, styles); cursor.Emit(OpCodes.Ldloc, oldStyles);
                cursor.Emit(OpCodes.Call, typeof(CaveBackgroundRedraw).GetMethod(nameof(DrawLayer)));
                cursor.Emit(OpCodes.Brtrue, done);
                cursor.Index += 3;
            }
        }

        // Called by the patched native method, with its own light brightness for the background set.
        public static bool DrawLayer(int layer, int shift, int[] styles, int[] oldStyles)
        {
            if (!TerrainRedraw.Active || fade() > 0f || !DrawsIntoBackgroundImage) return false;
            try { return TryDrawLayer((Layer)layer, shift, styles, oldStyles); }
            catch (Exception exception) { TerrainRedraw.HandBack("background", exception); return false; }
        }

        private static bool TryDrawLayer(Layer layer, int shift, int[] styles, int[] oldStyles)
        {
            switch (layer)
            {
                case Layer.Dirt:
                    DrawDirt(TextureAssets.Background[styles[1]].Value, shift, Main.backgroundHeight[oldStyles[1]]);
                    return true;
                case Layer.Rock:
                    return TryDrawRock(TextureAssets.Background[styles[3]].Value, shift, 0, Main.backgroundHeight[styles[3]], 1.0, int.MaxValue);
                case Layer.Lava:
                    int height = Main.backgroundHeight[2];
                    // Near the underworld unlit pieces are drawn too, in black.
                    return TryDrawRock(TextureAssets.Background[styles[5]].Value, shift, height * Main.magmaBGFrame, height, 1.5, Main.maxTilesY - 300);
                default:
                    return false;
            }
        }

        // The camera mode draws the background too, scaled and into its own batches.
        private static bool DrawsIntoBackgroundImage
        {
            get
            {
                RenderTargetBinding[] targets = Main.instance.GraphicsDevice.GetRenderTargets();
                return targets.Length == 1 && targets[0].RenderTarget == Main.instance.backgroundTarget;
            }
        }

        // The tiles a layer covers. A layer repeats its picture, and its pieces are
        // shifted to sit exactly on tiles.
        private static Rectangle Covered(int width)
        {
            int x = (int)((startX(Main.instance) + 8 + Main.screenPosition.X) / 16f), y = (int)((startY(Main.instance) + 8f + Main.screenPosition.Y) / 16f);
            return new Rectangle(x, y, loopsX(Main.instance) * (width / Tile), loopsY(Main.instance) * RowsPerPiece);
        }

        // Lit smoothly between the corners of each tile, black where unlit. Terraria draws this layer
        // before everything else in its background image, so it is drawn at once.
        private static void DrawDirt(Texture2D texture, int shift, int pieceHeight)
        {
            int width = texture.Width - 32, tilesPerPiece = width / Tile;
            Rectangle covered = Covered(width);
            if (covered.Width <= 0 || covered.Height <= 0) return;
            dirt ??= new TerrainQuads();
            dirt.Begin(covered.Width * covered.Height);
            ref Vector128<float> raw = ref TerrainLight.Copy(covered);
            int stride = TerrainLight.Stride, count = 0;
            Vector128<float> toBytes = Vector128.Create(TerrainLight.Brightness * 255f), quarterBytes = Vector128.Create(TerrainLight.Brightness * 63.75f);
            float texelX = 1f / texture.Width, texelY = 1f / texture.Height;
            for (int row = 0; row < covered.Height; row++)
            for (int column = 0; column < covered.Width; column++)
            {
                if (!WorldGen.InWorld(covered.X + column, covered.Y + row)) continue;
                ref Vector128<float> center = ref Unsafe.Add(ref raw, row * stride + column);
                VertexColors colors = unlit;
                if (TerrainLightMath.Brighter(TerrainLightMath.Bytes(center, toBytes), Vector128<int>.Zero))
                {
                    colors = TerrainLightMath.Corners(ref center, stride, quarterBytes);
                    // Terraria dims the lower corners only.
                    colors.BottomLeftColor = new Color(colors.BottomLeftColor.ToVector3() * Dim);
                    colors.BottomRightColor = new Color(colors.BottomRightColor.ToVector3() * Dim);
                }
                int sourceX = column % tilesPerPiece * Tile + shift + 16, sourceY = row % RowsPerPiece * Tile;
                dirt.SetQuad(count++, new Rectangle(column * Tile, row / RowsPerPiece * pieceHeight + sourceY, Tile, Tile),
                    sourceX * texelX, sourceY * texelY, (sourceX + Tile) * texelX, (sourceY + Tile) * texelY, colors);
            }
            if (count == 0) return;
            dirt.AddRun(texture, count);
            dirt.Upload(startX(Main.instance) + shift + Main.offScreenRange, startY(Main.instance) + Main.offScreenRange);
            dirt.DrawRuns(BlendState.AlphaBlend, SamplerState.PointClamp);
        }

        // Lit as up to nine sprites per tile, and only where a wall lets light through.
        private static bool TryDrawRock(Texture2D texture, int shift, int sourceTop, int pieceHeight, double limitScale, int unlitBelow)
        {
            const int width = 128;
            if (pieceHeight != RowsPerPiece * Tile || HasHoles(texture)) return false;
            Rectangle covered = Covered(width);
            if (covered.Width <= 0 || covered.Height <= 0) return true;
            image ??= new LitTerrainImage();
            image.Begin(covered.Width, covered.Height, covered.Width * covered.Height);
            int count = AddRock(covered, limitScale, unlitBelow, texture, shift, sourceTop);
            if (count == 0) return true;
            image.AddRun(texture, count);
            // Terraria has queued what lies under this layer; it goes first, as it would.
            Main.tileBatch.End();
            Main.spriteBatch.End();
            image.DrawLightThenArt(startX(Main.instance) + shift + Main.offScreenRange, startY(Main.instance) + Main.offScreenRange);
            Main.spriteBatch.Begin();
            Main.tileBatch.Begin();
            return true;
        }

        private static int AddRock(Rectangle covered, double limitScale, int unlitBelow, Texture2D texture, int shift, int sourceTop)
        {
            ref Vector128<float> raw = ref TerrainLight.Copy(covered);
            int stride = TerrainLight.Stride, count = 0;
            float brightness = TerrainLight.Brightness, texelX = 1f / texture.Width, texelY = 1f / texture.Height;
            Vector128<float> toBytes = Vector128.Create(brightness * 255f);
            Vector128<int> high = Limit((int)((int)(255f * (1f - Main.gfxQuality) + 140f * Main.gfxQuality) * limitScale));
            Vector128<int> medium = Limit((int)((int)(200f * (1f - Main.gfxQuality) + 40f * Main.gfxQuality) * limitScale));
            Vector128<int> flat = Vector128.Create(229);
            bool sidesShow = Main.caveParallax != 0f;
            for (int row = 0; row < covered.Height; row++)
            for (int column = 0; column < covered.Width; column++)
            {
                int x = covered.X + column, y = covered.Y + row;
                ref Vector128<float> center = ref Unsafe.Add(ref raw, row * stride + column);
                Vector128<int> light = TerrainLightMath.Bytes(center, toBytes);
                if (!WorldGen.InWorld(x, y, 1) || !Shows(x, y, light, sidesShow, y > unlitBelow))
                {
                    image.SetLight(column, row, default, default, default, default);
                    continue;
                }
                image.SetTile(count++, column, row, column % 8 * Tile + shift + 16, sourceTop + row % RowsPerPiece * Tile, texelX, texelY);
                if (TerrainLightMath.Brighter(light, flat)) LightWhole(column, row, light);
                else if (TerrainLightMath.Brighter(light, high) && !Main.tile[x, y].HasTile) LightNine(column, row, ref center, stride, light, brightness, x, y);
                else if (TerrainLightMath.Brighter(light, medium)) LightFour(column, row, ref center, stride, light, brightness);
                else LightWhole(column, row, light);
            }
            return count;
        }

        // Terraria compares green with 1.1 times the limit for red, and blue with 1.2 times.
        private static Vector128<int> Limit(int red)
            => TerrainLightMath.Unpack(new Color(Math.Min(red, 255), Math.Min((int)(red * 1.1), 255), Math.Min((int)(red * 1.2), 255)));

        private static bool Shows(int x, int y, Vector128<int> light, bool sidesShow, bool unlitToo)
        {
            bool lit = TerrainLightMath.Brighter(light, Vector128<int>.Zero);
            if (!lit && !unlitToo) return false;
            bool own = Main.wallLight[Main.tile[x, y].WallType];
            if (!sidesShow) return own;
            return own || Main.wallLight[Main.tile[x - 1, y].WallType] || Main.wallLight[Main.tile[x + 1, y].WallType]
                || light.GetElement(0) == 0 || light.GetElement(1) == 0 || light.GetElement(2) == 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> Dimmed(Vector128<int> color)
            => Sse2.ConvertToVector128Int32WithTruncation(Sse.Multiply(Sse2.ConvertToVector128Single(color), Vector128.Create(Dim)));

        private static void LightWhole(int column, int row, Vector128<int> light)
        {
            Vector128<int> color = Dimmed(light);
            Vector128<uint> four = TerrainLightMath.Pack(color, color, color, color);
            image.SetLight(column, row, four, four, four, four);
        }

        // A piece's tint: halfway between the tile's light and its neighbor's, both in bytes.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> Piece(Vector128<float> neighbor, Vector128<int> own, float brightness)
        {
            // GetColor9Slice and GetColor4Slice scale to bytes before the brightness, GetColor after.
            Vector128<int> other = TerrainLightMath.Bytes(Sse.Multiply(neighbor, Vector128.Create(255f)), Vector128.Create(brightness));
            return Dimmed(Sse2.ShiftRightArithmetic(Sse2.Add(own, other), 1));
        }

        // Only open neighbors take part.
        private static void LightNine(int column, int row, ref Vector128<float> center, int stride, Vector128<int> light, float brightness, int x, int y)
        {
            Vector128<int> own = Dimmed(light);
            Vector128<uint> above = Line(ref center, -1), middle = Line(ref center, 0), below = Line(ref center, 1);
            image.SetLight(column, row, above, middle, middle, below);

            Vector128<uint> Line(ref Vector128<float> center, int down)
            {
                ref Vector128<float> neighbor = ref Unsafe.Add(ref center, down * stride);
                Vector128<int> left = Main.tile[x - 1, y + down].HasTile ? own : Piece(Unsafe.Add(ref neighbor, -1), light, brightness);
                Vector128<int> wide = down == 0 || Main.tile[x, y + down].HasTile ? own : Piece(neighbor, light, brightness);
                Vector128<int> right = Main.tile[x + 1, y + down].HasTile ? own : Piece(Unsafe.Add(ref neighbor, 1), light, brightness);
                return TerrainLightMath.Pack(left, wide, wide, right);
            }
        }

        private static void LightFour(int column, int row, ref Vector128<float> center, int stride, Vector128<int> light, float brightness)
        {
            TerrainLightMath.DarkerNeighbors(ref center, stride, out var upLeft, out var upRight, out var downLeft, out var downRight);
            Vector128<int> a = Piece(upLeft, light, brightness), b = Piece(upRight, light, brightness);
            Vector128<int> c = Piece(downLeft, light, brightness), d = Piece(downRight, light, brightness);
            Vector128<uint> upper = TerrainLightMath.Pack(a, a, b, b), lower = TerrainLightMath.Pack(c, c, d, d);
            image.SetLight(column, row, upper, upper, lower, lower);
        }

        // Light under art only works where the art covers it. Terraria's backgrounds do;
        // another mod's or a texture pack's may not. Looked at once per texture.
        private static bool HasHoles(Texture2D texture)
        {
            if (hasHoles.TryGetValue(texture, out bool holes)) return holes;
            var pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            return hasHoles[texture] = Array.Exists(pixels, pixel => pixel.A != 255);
        }
    }
}
