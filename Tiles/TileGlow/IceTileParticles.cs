using System;
using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    public partial class TileGlowManager
    {
        private const int SnowfallInterval = 15;
        private const int ColdWispInterval = 30;
        private static int nextTileSnowTick, nextColdWispTick;
        private static int oldSnowSpawns, oldColdSpawns, tileSnowSpawns, snowNoAir, snowRejected;

        private static void ClearTileParticles()
        {
            nextTileSnowTick = nextColdWispTick = 0;
            oldSnowSpawns = oldColdSpawns = tileSnowSpawns = snowNoAir = snowRejected = 0;
        }

        private static bool ParticlesPaused => Main.dedServ || Main.netMode == Terraria.ID.NetmodeID.Server
            || Main.gameMenu || Main.gamePaused || WorldGen.gen;

        // Preserve the old ground twinkle and Cold4's real initial size/age/motion.
        // Sampling a fixed number of candidates replaces the old per-tile rolls.
        private static void SpawnFrostAccent(int tick)
        {
            if (ParticlesPaused || tick < nextFrostAccentTick || shimmerTiles.Count == 0) return;
            nextFrostAccentTick = tick + FrostAccentInterval;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                FrostDrawTile tile = visibleTiles[shimmerTiles[Main.rand.Next(shimmerTiles.Count)]];
                float blend = VisualFrameBlend;
                float strength = MathHelper.Lerp(tile.Previous.W, tile.Current.W, blend);
                if (strength < 0.3f || !EligibleTile(tile.X, tile.Y)) continue;
                // The original twinkle was not gated to the moving crest. Keep
                // scattered patches visible throughout the bright ground lifetime.
                if (!VisualDustLimiter.TryReserveColdDustSlot()) return;
                Vector2 position = new Vector2(tile.X * 16f + Main.rand.Next(16), tile.Y * 16f + Main.rand.Next(16));
                Dust snow = Dust.NewDustPerfect(position, ModContent.DustType<Snow2>(),
                    Vector2.Zero, 0, default, Main.rand.NextFloat(0.8f, 1.5f));
                if (snow.active && snow.type == ModContent.DustType<Snow2>())
                {
                    snow.noGravity = true;
                    snow.velocity = Vector2.Zero;
                    snow.fadeIn = 0.5f;
                    Lighting.AddLight(position, 0.5f, 0.55f, 0.6f);
                    oldSnowSpawns++;
                    frostAccentSpawns++;
                }

                Vector4 visual = Vector4.Lerp(tile.Previous, tile.Current, blend);
                if (tick >= nextColdWispTick && visual.X > 150f / 255f
                    && visual.Y > 150f / 255f && visual.Z > 150f / 255f)
                {
                    // Full old Cold4 lifetime, but at most two wisps per second
                    // globally so it cannot multiply with a large chilled field.
                    nextColdWispTick = tick + ColdWispInterval;
                    if (VisualDustLimiter.TryReserveColdDustSlot())
                    {
                        Dust cold = Dust.NewDustPerfect(position, ModContent.DustType<Cold4>(),
                            new Vector2(Main.rand.NextFloat(-0.5f, 0.5f), Main.rand.NextFloat(-1f, -0.3f)),
                            0, default, 1f);
                        if (cold.active && cold.type == ModContent.DustType<Cold4>())
                        {
                            cold.noGravity = true;
                            oldColdSpawns++;
                            frostAccentSpawns++;
                        }
                    }
                }
                return;
            }
        }

        private static void SpawnTileSnowfall(int tick)
        {
            if (ParticlesPaused || tick < nextTileSnowTick || shimmerTiles.Count == 0) return;
            nextTileSnowTick = tick + SnowfallInterval;
            // Up to four visible surface candidates, never a scan of the area above.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                FrostDrawTile tile = visibleTiles[shimmerTiles[Main.rand.Next(shimmerTiles.Count)]];
                float strength = MathHelper.Lerp(tile.Previous.W, tile.Current.W, VisualFrameBlend);
                if (strength < 0.3f || !EligibleTile(tile.X, tile.Y)) continue;
                if (!TryGetSnowOrigin(tile.X, tile.Y, out Vector2 origin))
                {
                    snowNoAir++;
                    continue;
                }
                // SnowfallDust owns its three real slots, two-thirds cap, hidden
                // colliding launch and visible descent. Do not add a one-slot bypass.
                if (SnowfallDust.TrySpawn(origin, out _, 40f)) tileSnowSpawns++;
                else snowRejected++;
                return;
            }
        }

        internal static bool TryGetSnowOrigin(int x, int y, out Vector2 origin)
        {
            // Prefer the air just above a floor, then either wall side, then under
            // a ceiling. Only immediately connected cells, never through a wall.
            for (int side = 0; side < 4; side++)
            {
                int dx = side == 1 ? -1 : side == 2 ? 1 : 0;
                int dy = side == 0 ? -1 : side == 3 ? 1 : 0;
                int airX = x + dx, airY = y + dy;
                if (airX < 2 || airY < 2 || airX >= Main.maxTilesX - 2 || airY >= Main.maxTilesY - 2)
                    continue;
                origin = new Vector2(airX * 16f + 2f, airY * 16f + 2f);
                // Eleven pixels covers the largest flake. Spawn coordinates are
                // top-lefts, not centers. Liquids are not snowfall source air.
                if (Main.tile[airX, airY].LiquidAmount == 0 && !Collision.SolidCollision(origin, 11, 11))
                    return true;
            }
            origin = Vector2.Zero;
            return false;
        }
    }
}
