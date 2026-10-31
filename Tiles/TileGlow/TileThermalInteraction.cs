using System;
using Terraria;
using Terraria.ID;

namespace SariaMod.TileGlow
{
    public partial class TileHeatManager
    {
        internal static void FlushHeatBeforeFrost()
        {
            if (Main.netMode != NetmodeID.Server || pendingPlatformHeatTiles == null) return;
            // Platform hits are normally batched. Deliver already applied heat
            // before the frost packet so clients cannot replay that heat afterward.
            for (int i = 0; i < pendingPlatformHeatTiles.Length; i++)
                if (pendingPlatformHeatTiles[i]?.Count > 0) FlushPendingBeamPlatformTiles(i);
        }

        // Only called when an attack applies frost, not while either field ticks.
        // A ceiling rather than repeated subtraction makes tile/wall overlap and
        // repeated applications of the same soft rim safe and inexpensive.
        internal static void CoolByFrost(int x, int y, float chill)
        {
            var key = (x, y);
            if (heatedTiles == null || !heatedTiles.TryGetValue(key, out TileHeatData heat)) return;
            heat.Intensity = Math.Min(heat.Intensity, 1f - Math.Clamp(chill, 0f, 1f));
            if (heat.Intensity <= 0f)
                heatedTiles.Remove(key); // Gameplay ends now; the visual cache fades normally.
            else
                heatedTiles[key] = heat;
        }

        internal static float GetCurrentHeatStrength(int x, int y) =>
            heatedTiles != null && heatedTiles.TryGetValue((x, y), out TileHeatData heat)
                ? GetHeatIntensity(heat, (int)Main.GameUpdateCount) : 0f;
    }

    public partial class TileGlowManager
    {
        internal static void WarmByHeat(int x, int y, float heat)
        {
            var key = (x, y);
            int tick = (int)Main.GameUpdateCount;
            if (glowingTiles.TryGetValue(key, out TileGlowData glow))
            {
                glow.ReduceChillByHeat(heat, tick);
                glowingTiles[key] = glow;
            }
            if (wallGlows.TryGetValue(key, out WallGlowState wall))
            {
                wall.Glow.ReduceChillByHeat(heat, tick);
                wallGlows[key] = wall;
            }
        }
    }
}
