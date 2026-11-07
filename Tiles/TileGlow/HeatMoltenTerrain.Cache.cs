using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Performance;
using Terraria;
using Terraria.Graphics;

namespace SariaMod.TileGlow
{
    // The molten foundation and relief are drawn into a cached image at the
    // start of every other frame, never on the frame Terraria rebuilds its
    // solid tiles, and composited in HeatEnvironmentRenderer.PostDrawTiles on
    // every frame, the way PsychicFieldTileVisuals.Cache.cs draws the pink
    // surface. Both passes use the same premultiplied AlphaBlend, so
    // compositing the image gives the same colors as drawing the quads
    // directly. The molten shimmer advances at 30 refreshes a second instead
    // of 60. The direct path stays the fallback for zoom below 1 and large
    // camera jumps.
    public partial class TileHeatManager
    {
        // Image border around the screen; the visual field is built 160 px past it.
        private const int MoltenImageMargin = 64;
        // Camera travel since the last refresh that forces a new image.
        private const float MoltenRefreshDistance = 40f;

        private static RenderTarget2D moltenCache;
        private static Vector2 moltenOrigin, moltenScreen, moltenZoom;
        private static bool moltenCacheValid;
        private static ulong moltenDrawFrame, moltenLastSolidRebuild;

        private static void LoadMoltenCache()
        {
            if (Main.dedServ) return;
            Main.OnPreDraw += RefreshMoltenCache;
            On.Terraria.Main.RenderTiles += ObserveMoltenSolidRebuild;
        }

        private static void UnloadMoltenCache()
        {
            if (Main.dedServ) return;
            Main.OnPreDraw -= RefreshMoltenCache;
            On.Terraria.Main.RenderTiles -= ObserveMoltenSolidRebuild;
            moltenCacheValid = false;
            RenderTarget2D owned = moltenCache;
            moltenCache = null;
            if (owned != null) Main.QueueMainThreadAction(owned.Dispose);
        }

        private static void ObserveMoltenSolidRebuild(On.Terraria.Main.orig_RenderTiles orig, Main self)
        {
            orig(self);
            moltenLastSolidRebuild = moltenDrawFrame;
        }

        private static bool MoltenCacheAllowed => Main.GameViewMatrix != null
            && Main.GameViewMatrix.Zoom.X >= 1f && Main.GameViewMatrix.Zoom.Y >= 1f;

        // The image is drawn in unzoomed screen pixels, so zooming changes only
        // how much of it shows. DEBUG draws only what the zoomed view shows
        // (PrepareMoltenDraw), so zooming in keeps it and zooming out redraws it.
        // Without DEBUG any zoom change redraws it, as before.
        private static bool MoltenZoomCovered => PsychicFieldTileVisuals.ThermalTakesOver
            ? Main.GameViewMatrix.Zoom.X >= moltenZoom.X && Main.GameViewMatrix.Zoom.Y >= moltenZoom.Y
            : Main.GameViewMatrix.Zoom == moltenZoom;

        private static bool MoltenImageUsable => moltenCache != null && !moltenCache.IsDisposed && !moltenCache.IsContentLost
            && moltenCache.Width == Math.Max(1, Main.screenWidth) + MoltenImageMargin * 2
            && moltenCache.Height == Math.Max(1, Main.screenHeight) + MoltenImageMargin * 2;

        // Solid tiles rebuild every 4th frame (offset 0). A fresh image is drawn
        // on offsets 1 and 3, or at once when the old one cannot be reused.
        internal static bool MoltenCacheRefreshDue(bool stale, ulong frame, ulong lastSolidRebuild)
            => stale || (frame - lastSolidRebuild) % 2 != 0;

        private static void RefreshMoltenCache(GameTime gameTime)
        {
            moltenDrawFrame++;
            if (Main.dedServ || Main.gameMenu || !MoltenCacheAllowed || Main.tileBatch == null || heatMaterialCells.Count == 0)
            { moltenCacheValid = false; return; }
            Vector2 travel = Main.screenPosition - moltenScreen;
            bool stale = !moltenCacheValid || !MoltenImageUsable
                || !MoltenZoomCovered
                || Math.Abs(travel.X) > MoltenRefreshDistance || Math.Abs(travel.Y) > MoltenRefreshDistance;
            if (!MoltenCacheRefreshDue(stale, moltenDrawFrame, moltenLastSolidRebuild)) return;
            RenderMoltenCache();
        }

        private static void RenderMoltenCache()
        {
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainDraw);
            GraphicsDevice device = Main.instance.GraphicsDevice;
            int width = Math.Max(1, Main.screenWidth) + MoltenImageMargin * 2;
            int height = Math.Max(1, Main.screenHeight) + MoltenImageMargin * 2;
            if (!MoltenImageUsable)
            {
                moltenCache?.Dispose();
                moltenCache = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                    DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }
            moltenCacheValid = false;
            moltenScreen = Main.screenPosition;
            moltenZoom = Main.GameViewMatrix.Zoom;
            // Whole-pixel origin keeps the image aligned to the tile grid.
            moltenOrigin = new Vector2((float)Math.Floor(Main.screenPosition.X) - MoltenImageMargin,
                (float)Math.Floor(Main.screenPosition.Y) - MoltenImageMargin);
            RenderTargetBinding[] previous = device.GetRenderTargets();
            TileBatch batch = Main.tileBatch;
            try
            {
                device.SetRenderTarget(moltenCache);
                device.Clear(Color.Transparent);
                using var prepared = PrepareMoltenDraw();
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
                try { DrawMoltenTerrainPass(batch, false, moltenOrigin); }
                finally
                {
                    using var flush = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainFlush);
                    batch.End();
                }
                batch.Begin(SpriteSortMode.Texture, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
                try { DrawMoltenTerrainPass(batch, true, moltenOrigin); }
                finally
                {
                    using var flush = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainFlush);
                    batch.End();
                }
                moltenCacheValid = true;
            }
            finally
            {
                device.SetRenderTargets(previous);
            }
        }

        // The composite for this frame, or false when the direct path must draw.
        internal static bool TryDrawMoltenCache()
        {
            if (!moltenCacheValid) return false;
            Vector2 travel = Main.screenPosition - moltenScreen;
            if (!MoltenCacheAllowed || !MoltenImageUsable
                || !MoltenZoomCovered
                || Math.Abs(travel.X) > MoltenImageMargin || Math.Abs(travel.Y) > MoltenImageMargin)
            {
                moltenCacheValid = false;
                return false;
            }
            using var measurement = PerformanceProfiler.Measure(PerformanceCategory.HeatTerrainDraw);
            SpriteBatch batch = Main.spriteBatch;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            batch.Draw(moltenCache, moltenOrigin - Main.screenPosition, Color.White);
            batch.End();
            return true;
        }
    }
}
