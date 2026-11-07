using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Terraria;

namespace SariaMod.TileGlow
{
    // DEBUG (the user, 2026-11-07: "the heat did not effect those like say how the
    // ice does ... dont forget about walls for the heated visual as well"). Heat
    // reaches trees, crates and the other objects in its radius, and the walls of
    // open spaces, the way frost does, instead of only through the broad artwork
    // tint. Looks only: these never burn, cool frost or drop embers, and they are
    // never part of heatedTiles.
    public partial class TileHeatManager
    {
        private struct HeatCoat
        {
            internal TileHeatData Heat;
            internal int FirstTick;
        }

        // As strongly as frost coats them (TileGlowManager.TryGetObjectFrost, TryGetWallFrost).
        private const float WallHeatCoatStrength = .65f;
        private const int HeatCoatRiseTicks = 20, HeatCoatPruneTicks = 60;
        private static readonly Dictionary<(int x, int y), HeatCoat> heatedObjects = new(), heatedWalls = new();
        private static readonly List<(int x, int y)> heatCoatsToRemove = new();
        private static int lastHeatCoatPruneTick = int.MinValue;

        internal static bool HasHeatCoats => HasRetainedArtwork || heatedObjects.Count != 0 || heatedWalls.Count != 0;
        private static bool CoatsObjectsAndWalls => !Main.dedServ && Diagnostics.PsychicPelletFastMode.Enabled;

        private static bool IsHeatObjectTile(Tile tile) => tile.HasTile && !tile.IsActuated && tile.LiquidAmount == 0
            && !IsHeatSurfaceTile(tile) && !IsDoorHeatSurfaceTile(tile) && !IsHeatMaterialTile(tile);

        // For every tile a radius or band of heat covers.
        private static void CoatObjectAndWall(int x, int y, Tile tile, int tick, int duration, float distance, float radius)
        {
            if (IsHeatObjectTile(tile)) RefreshHeatCoat(heatedObjects, x, y, tick, duration, distance, radius);
            if (TileGlowManager.EligibleWall(x, y, out _)) RefreshHeatCoat(heatedWalls, x, y, tick, duration, distance, radius);
        }

        private static void RefreshHeatCoat(Dictionary<(int x, int y), HeatCoat> coats, int x, int y,
            int tick, int duration, float distance, float radius)
        {
            var incoming = new TileHeatData(tick, duration, distance, radius);
            ref HeatCoat coat = ref CollectionsMarshal.GetValueRefOrAddDefault(coats, (x, y), out bool had);
            if (!had || coat.Heat.IsExpired(tick)) { coat = new HeatCoat { Heat = incoming, FirstTick = tick }; return; }
            // The closer source's hotter profile stays; the coat lasts as long as the later one.
            TileHeatData strongest = incoming.NormalizedDistance < coat.Heat.NormalizedDistance ? incoming : coat.Heat;
            int remaining = Math.Max(0, coat.Heat.Duration - (tick - coat.Heat.StartTick));
            coat.Heat = new TileHeatData(tick, Math.Max(remaining, duration), strongest.DistanceFromCenter, strongest.MaxRadius);
        }

        // The heated terrain's own look: molten opacity, faded toward the edge of
        // the radius, easing in over the first third of a second.
        private static float HeatCoatOpacity(Dictionary<(int x, int y), HeatCoat> coats, int x, int y)
        {
            if (coats.Count == 0 || !coats.TryGetValue((x, y), out HeatCoat coat)) return 0f;
            int tick = (int)Main.GameUpdateCount;
            float rise = Math.Clamp((tick - coat.FirstTick) / (float)HeatCoatRiseTicks, 0f, 1f);
            return GetMoltenVisualOpacity(GetHeatIntensity(coat.Heat, tick))
                * GetSpatialVisualFade(coat.Heat.NormalizedDistance) * rise;
        }

        internal static float ObjectHeatCoat(int x, int y) => HeatCoatOpacity(heatedObjects, x, y);
        internal static float WallHeatCoat(int x, int y) => HeatCoatOpacity(heatedWalls, x, y) * WallHeatCoatStrength;

        // Coats that have run out, or whose object or wall is gone, leave once a second.
        private static void PruneHeatCoats()
        {
            if (heatedObjects.Count == 0 && heatedWalls.Count == 0) return;
            int tick = (int)Main.GameUpdateCount;
            if (lastHeatCoatPruneTick != int.MinValue && tick >= lastHeatCoatPruneTick
                && tick - lastHeatCoatPruneTick < HeatCoatPruneTicks) return;
            lastHeatCoatPruneTick = tick;
            PruneHeatCoats(heatedObjects, tick, false);
            PruneHeatCoats(heatedWalls, tick, true);
        }

        private static void PruneHeatCoats(Dictionary<(int x, int y), HeatCoat> coats, int tick, bool walls)
        {
            heatCoatsToRemove.Clear();
            foreach (var entry in coats)
            {
                int x = entry.Key.x, y = entry.Key.y;
                bool gone = entry.Value.Heat.IsExpired(tick) || !InHeatVisualWorld(x, y)
                    || (walls ? !TileGlowManager.EligibleWall(x, y, out _) : !IsHeatObjectTile(Main.tile[x, y]));
                if (gone) heatCoatsToRemove.Add(entry.Key);
            }
            foreach (var key in heatCoatsToRemove) coats.Remove(key);
        }

        private static void ClearHeatCoats()
        {
            heatedObjects.Clear(); heatedWalls.Clear(); heatCoatsToRemove.Clear();
            lastHeatCoatPruneTick = int.MinValue;
        }
    }
}
