using System;
using SariaMod.Performance;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using Terraria.Graphics;
using Terraria.UI;

namespace SariaMod.TileGlow
{
    // Procedural terrain frost and separate faint mist. No intercepted sprites
    // or reconstructed native tile artwork.
    public sealed partial class IceTileSpriteRenderer : ModSystem
    {
        private const int TextureSize = 64;
        private const float HazeSize = 96f;
        private static readonly float VignetteBlend = 1f - MathF.Exp(-1f / 18f);
        private Texture2D kernelTexture;
        private Texture2D frostTexture;
        private Texture2D vignetteTexture;
        private LegacyGameInterfaceLayer vignetteLayer;
        private LegacyGameInterfaceLayer mistLayer;
        private float vignetteStrength;

        public override void PostDrawTiles()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            var tiles = TileGlowManager.VisibleTiles;
            if (tiles == null || tiles.Count == 0)
                return;

            DrawFrostMaterial(tiles);
        }

        private bool DrawMist()
        {
            if (Main.dedServ || Main.gameMenu || Main.mapFullscreen) return true;
            var sources = TileGlowManager.FogSources;
            var previousSources = TileGlowManager.PreviousFogSources;
            if (sources.Count == 0 && previousSources.Count == 0) return true;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostMistDraw);
            int submitted = 0;
            // Texture creation and upload happen only in the graphics draw callback.
            if (kernelTexture == null)
                kernelTexture = CreateTexture(false);

            float blend = MathHelper.Clamp(TileGlowManager.VisualFrameBlend, 0f, 1f);
            Vector2 origin = new Vector2(TextureSize * 0.5f);
            Vector2 drift = FrostWave.HazeDrift((int)Main.GameUpdateCount);
            SpriteBatch batch = Main.spriteBatch;
            // The Game-scaled layer owns the batch and zoom. Apply only the
            // remaining world flip here, after all foreground water and before UI.
            Matrix effects = Main.GameViewMatrix.EffectMatrix;
            for (int field = 0; field < 2; field++)
            {
                var snapshot = field == 0 ? previousSources : sources;
                float opacity = field == 0 ? 1f - blend : blend;
                if (opacity <= 0f) continue;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    var source = snapshot[i];
                    Color haze = new Color(source.Color * opacity);
                    if (haze.A == 0) continue;
                    Vector2 position = Vector2.Transform(source.Position - Main.screenPosition + drift, effects);
                    batch.Draw(kernelTexture, position, null, haze, source.Rotation, origin,
                        HazeSize / TextureSize, Main.GameViewMatrix.Effects, 0f);
                    TileGlowManager.FogDrawCount++;
                    submitted++;
                }
            }
            if (PerformanceProfiler.Enabled)
                PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostMistDraws, submitted);
            return true;
        }

        private static bool Smooth(in IceFrostMaterial.Grid grid)
        {
            const float limit = 4f / 255f;
            float tl = grid.At(0, 0), tr = grid.At(2, 0), bl = grid.At(0, 2), br = grid.At(2, 2), center = grid.At(1, 1) * 2f;
            return Math.Abs(grid.At(1, 0) * 2f - tl - tr) <= limit && Math.Abs(grid.At(1, 2) * 2f - bl - br) <= limit
                && Math.Abs(grid.At(0, 1) * 2f - tl - bl) <= limit && Math.Abs(grid.At(2, 1) * 2f - tr - br) <= limit
                && Math.Abs(center - tl - br) <= limit && Math.Abs(center - tr - bl) <= limit;
        }

        private void DrawFrostMaterial(IReadOnlyList<TileGlowManager.FrostDrawTile> tiles)
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostMaterialDraw);
            int submitted = 0;
            bool hasMaterial = false;
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i].MaterialShape >= 0) { hasMaterial = true; break; }
            if (!hasMaterial) return;
            if (frostTexture == null)
            {
                frostTexture = new Texture2D(FrostDevice,
                    IceFrostMaterial.AtlasWidth, IceFrostMaterial.AtlasHeight);
                try { frostTexture.SetData(IceFrostMaterial.CreatePixels()); }
                catch { frostTexture.Dispose(); frostTexture = null; throw; }
            }
            // DEBUG (2026-11-21): the graphics card blends and draws it (IceTileSpriteRenderer.Gpu.cs).
            if (TryDrawFrostGpu(tiles)) return;

            float blend = TileGlowManager.VisualFrameBlend;
            bool cheaper = Diagnostics.ThermalRework.Second;
            TileBatch batch = Main.tileBatch;
            // Point filtering keeps transparent slope/half-block pixels empty.
            // Normal premultiplied alpha changes already-bright terrain too.
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
                SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone,
                null, Main.GameViewMatrix.TransformationMatrix);
            try
            {
                for (int i = 0; i < tiles.Count; i++)
                {
                    var tile = tiles[i];
                    if (tile.MaterialShape < 0) continue;
                    IceFrostMaterial.Grid grid = IceFrostMaterial.Grid.Lerp(tile.PreviousMaterial, tile.CurrentMaterial, blend);
                    if (grid.Center <= 1f / 255f) continue;
                    Vector2 position = new Vector2(tile.X * 16f, tile.Y * 16f) - Main.screenPosition;
                    Color tint = PsychicFieldTileVisuals.FrostTint(tile.X, tile.Y);
                    // DEBUG (2026-11-19): a full tile whose frost is within 2 of 255 of
                    // what its corners blend to is one quad instead of four.
                    if (cheaper && tile.MaterialShape == 0 && Smooth(in grid))
                    {
                        var whole = new VertexColors(TileMaterialColorMath.Scale(tint, grid.At(0, 0)), TileMaterialColorMath.Scale(tint, grid.At(2, 0)),
                            TileMaterialColorMath.Scale(tint, grid.At(2, 2)), TileMaterialColorMath.Scale(tint, grid.At(0, 2)));
                        if (TileMaterialDraw.HasColor(in whole))
                        {
                            TileMaterialBatch.Draw(batch, frostTexture, new Vector4(position.X, position.Y, 16, 16),
                                new Rectangle(tile.MaterialSource.X, tile.MaterialSource.Y, 16, 16), whole);
                            TileGlowManager.FrostMaterialDrawCount++;
                            submitted++;
                        }
                        continue;
                    }
                    for (int y = 0; y < 2; y++)
                    for (int x = 0; x < 2; x++)
                    {
                        if (!TileMaterialDraw.HasArtwork(tile.MaterialShape, x, y)) continue;
                        var colors = new VertexColors(TileMaterialColorMath.Scale(tint, grid.At(x, y)), TileMaterialColorMath.Scale(tint, grid.At(x + 1, y)),
                            TileMaterialColorMath.Scale(tint, grid.At(x + 1, y + 1)), TileMaterialColorMath.Scale(tint, grid.At(x, y + 1)));
                        if (!TileMaterialDraw.HasColor(in colors)) continue;
                        var source = new Rectangle(tile.MaterialSource.X + x * 8, tile.MaterialSource.Y + y * 8, 8, 8);
                        TileMaterialBatch.Draw(batch, frostTexture, new Vector4(position.X + x * 8, position.Y + y * 8, 8, 8), source, colors);
                        TileGlowManager.FrostMaterialDrawCount++;
                        submitted++;
                    }
                }
            }
            finally
            {
                using var flush = PerformanceProfiler.Measure(PerformanceCategory.FrostMaterialFlush);
                batch.End();
                if (PerformanceProfiler.Enabled)
                    PerformanceProfiler.IncrementCounter(PerformanceCounter.FrostMaterialDraws, submitted);
            }
        }

        public override void PostUpdateEverything()
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostScreenUpdate);
            if (Main.dedServ || Main.gameMenu)
            {
                vignetteStrength = 0f;
                return;
            }

            float target = MathHelper.Clamp(TileGlowManager.NearbyFrost, 0f, 1f);
            vignetteStrength += (target - vignetteStrength) * VignetteBlend;
            if (target == 0f && vignetteStrength < 0.0001f)
                vignetteStrength = 0f;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.dedServ || Main.gameMenu || Main.mapFullscreen)
                return;

            // The interface system owns this batch; None makes the destination screen
            // pixels independent of UI scale. First places the fog behind interface art.
            if (vignetteStrength > 0f)
            {
                vignetteLayer ??= new LegacyGameInterfaceLayer("SariaMod: Frost Vignette",
                    DrawVignette, InterfaceScaleType.None);
                layers.Insert(0, vignetteLayer);
            }
            if (TileGlowManager.FogSources.Count > 0 || TileGlowManager.PreviousFogSources.Count > 0)
            {
                mistLayer ??= new LegacyGameInterfaceLayer("SariaMod: Frost Mist", DrawMist, InterfaceScaleType.Game);
                layers.Insert(0, mistLayer);
            }
        }

        private bool DrawVignette()
        {
            if (Main.dedServ || Main.gameMenu || vignetteStrength <= 0f)
                return true;
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.FrostVignetteDraw);

            if (vignetteTexture == null)
                vignetteTexture = CreateTexture(true);
            Main.spriteBatch.Draw(vignetteTexture,
                new Rectangle(0, 0, Main.screenWidth, Main.screenHeight),
                Color.White * vignetteStrength);
            return true;
        }

        private static Texture2D CreateTexture(bool vignette)
        {
            var pixels = new Color[TextureSize * TextureSize];
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float normalizedX = (x + 0.5f) * 2f / TextureSize - 1f;
                    float normalizedY = (y + 0.5f) * 2f / TextureSize - 1f;
                    pixels[y * TextureSize + x] = vignette
                        ? new Color(0.9f, 0.98f, 1f, 1f) * VignetteOpacity(normalizedX, normalizedY)
                        : MistPixel(x, y);
                }
            }

            var texture = new Texture2D(Main.instance.GraphicsDevice, TextureSize, TextureSize);
            try
            {
                texture.SetData(pixels);
                return texture;
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }

        // Circular compact kernel with zero first/second derivatives at its edge.
        // Unlike a square tent it has no square corners or cusp along the axes.
        internal static float EvaluateKernel(float offsetX, float offsetY, float radius)
        {
            if (radius <= 0f)
                return 0f;
            float q = Math.Max(0f, 1f - (offsetX * offsetX + offsetY * offsetY) / (radius * radius));
            return q * q * q;
        }

        internal static Color MistPixel(int x, int y)
        {
            // Transparent outer texels keep the filtered puff inside its48px
            // radius. Broad wisps and sparse facets share one immutable texture.
            if (x <= 0 || y <= 0 || x >= TextureSize - 1 || y >= TextureSize - 1) return Color.Transparent;
            float nx = (x + 0.5f) * 2f / TextureSize - 1f;
            float ny = (y + 0.5f) * 2f / TextureSize - 1f;
            float radiusSquared = nx * nx + ny * ny;
            float edge = Math.Max(0f, 1f - radiusSquared * radiusSquared);
            float envelope = edge * edge * edge;
            float cloud = 0.66f + 0.16f * MathF.Sin(nx * 5f + MathF.Sin(ny * 3f))
                + 0.12f * MathF.Cos(ny * 7f - nx * 3f);
            bool glitter = ((x + 2 * y) & 15) == 0 && ((x / 5 + y / 7) & 3) == 0;
            return (glitter ? new Color(224, 248, 255) : new Color(196, 230, 252))
                * (envelope * (glitter ? 1f : cloud * 0.85f));
        }

        // Coordinates span -1 to 1 across the screen. A superellipse preserves a
        // clear center and a broad soft edge, with at most seven percent opacity.
        internal static float VignetteOpacity(float normalizedX, float normalizedY)
        {
            float x2 = normalizedX * normalizedX;
            float y2 = normalizedY * normalizedY;
            float radius = MathF.Sqrt(MathF.Sqrt(x2 * x2 + y2 * y2));
            float edge = MathHelper.Clamp((radius - 0.48f) / 0.52f, 0f, 1f);
            return 0.07f * edge * edge * (3f - 2f * edge);
        }

        public override void OnWorldUnload() => vignetteStrength = 0f;

        public override void Unload()
        {
            UnloadFrostGpu();
            vignetteStrength = 0f;
            vignetteLayer = null;
            mistLayer = null;
            Texture2D kernel = kernelTexture;
            Texture2D frost = frostTexture;
            Texture2D vignette = vignetteTexture;
            kernelTexture = null;
            frostTexture = null;
            vignetteTexture = null;
            if (kernel != null || vignette != null || frost != null)
            {
                Main.QueueMainThreadAction(() =>
                {
                    kernel?.Dispose();
                    frost?.Dispose();
                    vignette?.Dispose();
                });
            }
        }
    }
}
