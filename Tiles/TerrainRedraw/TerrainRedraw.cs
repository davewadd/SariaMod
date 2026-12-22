using System;
using SariaMod.Diagnostics;
using SariaMod.TileGlow;
using Terraria.ModLoader;

namespace SariaMod.Tiles.TerrainRedraw
{
    // Whether the terrain drawing in this folder stands in for Terraria's: solid tiles
    // (TerrainTileRedraw.cs), the cave background (CaveBackgroundRedraw.cs) and walls
    // (TileGlow/IceObjectSpriteRenderer.Walls.cs). Each hands back to Terraria for
    // anything it does not know, and all of them for good once one has failed.
    internal static class TerrainRedraw
    {
        private static bool failed;

        internal static bool Active => ThermalRework.Debug && !failed && IceTileLighting.HasPieceLimits && TerrainLight.Available;

        internal static void HandBack(string part, Exception exception)
        {
            failed = true;
            ModContent.GetInstance<global::SariaMod.SariaMod>().Logger.Warn($"The fast {part} drawing failed, so Terraria's own is used from here on.", exception);
        }

        internal static void Reset() => failed = false;
    }
}
