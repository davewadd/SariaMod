using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.Graphics;

namespace SariaMod.TileGlow
{
    // The pink tile surface is drawn into a cached image at the start of
    // every other frame and composited in
    // PostDrawTiles on every frame. Refreshes skip the frame Terraria rebuilds
    // its solid tiles, so the two costs never land together. Both passes use
    // the same premultiplied AlphaBlend, so compositing the image gives the
    // same colors as drawing the quads directly. The molten shimmer advances
    // at 30 refreshes a second instead of 60. The direct path in
    // PsychicFieldTileVisuals.cs remains the fallback for zoom below 1 and
    // large camera jumps.
    public sealed partial class PsychicFieldTileVisuals
    {
        // UpdateSamples only keeps samples within 48 pixels of the view.
        private const int SurfaceSampleMargin = 48;
        // Image border around the screen; larger than the sample margin.
        private const int SurfaceImageMargin = 64;
        // Camera travel since the last refresh that forces a new image.
        private const float SurfaceRefreshDistance = 40f;

        private static RenderTarget2D surfaceCache;
        private static Vector2 surfaceOrigin, surfaceScreen, surfaceZoom;
        private static bool surfaceCacheValid;
        private static int surfaceQuads;
        private static ulong drawFrame, lastSolidTileRebuild;

        private static void LoadSurfaceCache()
        {
            if (Main.dedServ) return;
            Main.OnPreDraw += RefreshSurfaceCache;
            On.Terraria.Main.RenderTiles += ObserveSolidTileRebuild;
        }

        private static void UnloadSurfaceCache()
        {
            if (Main.dedServ) return;
            Main.OnPreDraw -= RefreshSurfaceCache;
            On.Terraria.Main.RenderTiles -= ObserveSolidTileRebuild;
            surfaceCacheValid = false;
            UnloadPsychicGpu();
            RenderTarget2D owned = surfaceCache;
            surfaceCache = null;
            if (owned != null) Main.QueueMainThreadAction(owned.Dispose);
        }

        private static void ObserveSolidTileRebuild(On.Terraria.Main.orig_RenderTiles orig, Main self)
        {
            orig(self);
            lastSolidTileRebuild = drawFrame;
        }

        private static bool surfaceEmpty;
        private static bool SurfaceCacheAllowed => Main.GameViewMatrix != null && Main.GameViewMatrix.Zoom.X >= 1f && Main.GameViewMatrix.Zoom.Y >= 1f;

        private static bool SurfaceImageUsable => surfaceCache != null && !surfaceCache.IsDisposed && !surfaceCache.IsContentLost
            && surfaceCache.Width == Math.Max(1, Main.screenWidth) + SurfaceImageMargin * 2
            && surfaceCache.Height == Math.Max(1, Main.screenHeight) + SurfaceImageMargin * 2;

        private static void RefreshSurfaceCache(GameTime gameTime)
        {
            drawFrame++;
            if (!active || Main.dedServ || Main.gameMenu) { surfaceCacheValid = psychicGpuValid = false; return; }
            // DEBUG (2026-11-21): quads for the graphics card on the same refresh, at any zoom
            // (PsychicFieldTileVisuals.Gpu.cs). Without the shader, the image as before.
            if (ThermalRework.Third && TileHeatManager.SharedHeatGpuReady)
            {
                Vector2 moved = Main.screenPosition - surfaceScreen;
                bool old = !psychicGpuValid || Main.GameViewMatrix.Zoom != surfaceZoom
                    || Math.Abs(moved.X) > SurfaceRefreshDistance || Math.Abs(moved.Y) > SurfaceRefreshDistance;
                // Still two refreshes in four frames, on offsets 2 and 3: offset 1 is the
                // frame Terraria redraws its walls (2026-11-21 recording, 5 to 6 ms).
                if (!old && (drawFrame - lastSolidTileRebuild) % 4 < 2) return;
                if (TryRefreshPsychicGpu()) return;
            }
            psychicGpuValid = false;
            if (!SurfaceCacheAllowed) { surfaceCacheValid = false; return; }
            Vector2 travel = Main.screenPosition - surfaceScreen;
            bool stale = !surfaceCacheValid || !SurfaceImageUsable
                || Main.GameViewMatrix.Zoom != surfaceZoom
                || Math.Abs(travel.X) > SurfaceRefreshDistance || Math.Abs(travel.Y) > SurfaceRefreshDistance;
            // Solid tiles rebuild every 4th frame (offset 0). Refresh on offsets 1 and 3.
            if (!stale && (drawFrame - lastSolidTileRebuild) % 2 == 0) return;
            RenderSurfaceCache();
        }

        private static void RenderSurfaceCache()
        {
            using var measurement = PsychicReserveDiagnostics.MeasureTileDraw();
            GraphicsDevice device = Main.instance.GraphicsDevice;
            int width = Math.Max(1, Main.screenWidth) + SurfaceImageMargin * 2;
            int height = Math.Max(1, Main.screenHeight) + SurfaceImageMargin * 2;
            if (!SurfaceImageUsable)
            {
                surfaceCache?.Dispose();
                surfaceCache = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                    DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }
            surfaceCacheValid = false;
            surfaceScreen = Main.screenPosition;
            surfaceZoom = Main.GameViewMatrix.Zoom;
            // Whole-pixel origin keeps the image aligned to the tile grid.
            surfaceOrigin = new Vector2((float)Math.Floor(Main.screenPosition.X) - SurfaceImageMargin,
                (float)Math.Floor(Main.screenPosition.Y) - SurfaceImageMargin);
            // DEBUG (2026-11-19): with nothing to draw (fire or ice has taken every
            // psychic tile in view) the image is left alone and not composited.
            surfaceEmpty = false;
            bool prepared = ThermalRework.Second;
            if (prepared)
            {
                PrepareMaterial(SurfaceSampleMargin);
                if (materialCells.Count == 0) { surfaceEmpty = surfaceCacheValid = true; surfaceQuads = 0; return; }
            }
            RenderTargetBinding[] previous = device.GetRenderTargets();
            TileBatch batch = Main.tileBatch;
            quads = 0;
            try
            {
                device.SetRenderTarget(surfaceCache);
                device.Clear(Color.Transparent);
                if (!prepared) PrepareMaterial(SurfaceSampleMargin);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
                try { DrawMaterial(batch, false, surfaceOrigin); DrawMaterial(batch, true, surfaceOrigin); }
                finally { using var flush = PsychicReserveDiagnostics.MeasureTileFlush(); batch.End(); }
                surfaceCacheValid = true;
            }
            finally
            {
                device.SetRenderTargets(previous);
                materialCells.Clear();
                surfaceQuads = quads;
            }
        }

        private static bool TryDrawSurfaceCache()
        {
            if (!surfaceCacheValid) return false;
            Vector2 travel = Main.screenPosition - surfaceScreen;
            // The image only holds samples within 48 pixels of the view it was made for.
            if (!SurfaceCacheAllowed || !SurfaceImageUsable
                || Main.GameViewMatrix.Zoom != surfaceZoom
                || Math.Abs(travel.X) > SurfaceSampleMargin || Math.Abs(travel.Y) > SurfaceSampleMargin)
            {
                surfaceCacheValid = false;
                return false;
            }
            if (surfaceEmpty) { PsychicReserveDiagnostics.RecordTileQuads(0); return true; }
            SpriteBatch batch = Main.spriteBatch;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            batch.Draw(surfaceCache, surfaceOrigin - Main.screenPosition, Color.White);
            batch.End();
            PsychicReserveDiagnostics.RecordTileQuads(surfaceQuads);
            return true;
        }
    }
}
