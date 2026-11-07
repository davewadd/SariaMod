using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Performance
{
    // The camera with every recorded frame, whatever is on screen, so a
    // recording shows how much of the world the effects had to cover.
    internal static class PerformanceCameraDiagnostics
    {
        internal static void Record()
        {
            if (Main.dedServ || Main.GameViewMatrix == null) return;
            Vector2 zoom = Main.GameViewMatrix.Zoom;
            float zoomX = Math.Max(0.001f, Math.Abs(zoom.X)), zoomY = Math.Max(0.001f, Math.Abs(zoom.Y));
            PerformanceProfiler.SetCounter(PerformanceCounter.CameraZoomPermille, (long)Math.Round(zoomX * 1000f));
            PerformanceProfiler.SetCounter(PerformanceCounter.CameraViewTilesWide, (long)Math.Ceiling(Main.screenWidth / zoomX / 16f));
            PerformanceProfiler.SetCounter(PerformanceCounter.CameraViewTilesHigh, (long)Math.Ceiling(Main.screenHeight / zoomY / 16f));
        }
    }
}
