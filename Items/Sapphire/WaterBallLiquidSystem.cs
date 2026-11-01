using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class WaterBallLiquidSystem : ModSystem
    {
        private static WaterBall[] candidates = Array.Empty<WaterBall>();
        private static readonly List<WaterBall> candidateBuffer = new();
        private static readonly object candidateLock = new();
        private static Projectile[] cachedProjectiles;
        private static ulong cachedTick = ulong.MaxValue;

        public override void Load()
        {
            On.Terraria.Player.AddBuff += AddPlayerBuff;
            On.Terraria.NPC.AddBuff += AddNpcBuff;
            On.Terraria.Collision.WetCollision += WetCollision;
            On.Terraria.Collision.DrownCollision += DrownCollision;
            On.Terraria.Collision.WaterCollision += WaterCollision;
            On.Terraria.Collision.GetWaterLine_int_int_refSingle += GetWaterLine;
            On.Terraria.Collision.GetWaterLineIterate_int_int_refSingle += GetWaterLineIterate;
            On.Terraria.Projectile.AI_061_FishingBobber_GetWaterLine += BobberWaterLine;
            On.Terraria.Projectile.GetFishingPondState += FishingPondState;
            IL.Terraria.Player.AdjTiles += WaterCraftingSource;
            IL.Terraria.Player.CheckDrowning += BreathingReedWater;
            IL.Terraria.SceneMetrics.ScanAndExportToMain += WaterCampfireEffects;
        }

        public override void Unload()
        {
            On.Terraria.Player.AddBuff -= AddPlayerBuff;
            On.Terraria.NPC.AddBuff -= AddNpcBuff;
            On.Terraria.Collision.WetCollision -= WetCollision;
            On.Terraria.Collision.DrownCollision -= DrownCollision;
            On.Terraria.Collision.WaterCollision -= WaterCollision;
            On.Terraria.Collision.GetWaterLine_int_int_refSingle -= GetWaterLine;
            On.Terraria.Collision.GetWaterLineIterate_int_int_refSingle -= GetWaterLineIterate;
            On.Terraria.Projectile.AI_061_FishingBobber_GetWaterLine -= BobberWaterLine;
            On.Terraria.Projectile.GetFishingPondState -= FishingPondState;
            IL.Terraria.Player.AdjTiles -= WaterCraftingSource;
            IL.Terraria.Player.CheckDrowning -= BreathingReedWater;
            IL.Terraria.SceneMetrics.ScanAndExportToMain -= WaterCampfireEffects;
            Reset();
        }

        public override void OnWorldLoad() => Reset();
        public override void OnWorldUnload() => Reset();

        internal static void Invalidate()
        {
            cachedTick = ulong.MaxValue;
            WaterBallLiquidReads.Invalidate();
        }

        private static void Reset()
        {
            lock (candidateLock)
            {
                candidates = Array.Empty<WaterBall>();
                candidateBuffer.Clear();
                cachedProjectiles = null;
                Invalidate();
            }
        }

        // Per-tile callers reach this thousands of times a frame; only the
        // first call each tick takes the rebuild path.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Refresh()
        {
            if (cachedTick != Main.GameUpdateCount || !ReferenceEquals(cachedProjectiles, Main.projectile)) RebuildCandidates();
        }

        private static void RebuildCandidates()
        {
            lock (candidateLock)
            {
                if (cachedTick == Main.GameUpdateCount && ReferenceEquals(cachedProjectiles, Main.projectile)) return;
                candidateBuffer.Clear();
                for (int i = 0; i < Main.maxProjectiles; i++)
                    if (Main.projectile[i]?.active == true && Main.projectile[i].ModProjectile is WaterBall ball)
                        candidateBuffer.Add(ball);
                candidates = candidateBuffer.Count == 0 ? Array.Empty<WaterBall>() : candidateBuffer.ToArray();
                cachedProjectiles = Main.projectile;
                cachedTick = Main.GameUpdateCount;
            }
        }

        private static bool IsActive(WaterBall ball)
        {
            Projectile projectile = ball.Projectile;
            return projectile.active && ReferenceEquals(projectile.ModProjectile, ball)
                && ReferenceEquals(Main.projectile[projectile.whoAmI], projectile) && ball.IsWaterActive;
        }

        // False only when no Water Ball projectile exists at all, letting
        // per-tile callers skip their checks. Intersects decides the rest.
        internal static bool MayHaveWaterBodies
        {
            get { Refresh(); return candidates.Length != 0; }
        }

        internal static bool Intersects(Vector2 position, float width, float height)
            => IntersectsWaterBodies(position, width, height, false);

        internal static bool IntersectsSummonField(Vector2 position, float width, float height)
            => IntersectsWaterBodies(position, width, height, true);

        internal static bool TryGetSummonField(Vector2 position, out WaterSummonField field, out float depth)
            => TryGetSummonFieldExcept(position, null, out field, out depth);

        internal static bool TryGetSummonFieldExcept(Vector2 position, Projectile excluded, out WaterSummonField field, out float depth)
        {
            Refresh();
            field = null;
            depth = 0f;
            foreach (WaterBall ball in candidates)
            {
                if (ball is not WaterSummonField candidate || ReferenceEquals(ball.Projectile, excluded) || !IsActive(ball)) continue;
                float inside = WaterBall.HitboxRadius * ball.Projectile.scale
                    - Vector2.Distance(position, ball.Projectile.Center);
                if (inside <= depth) continue;
                field = candidate;
                depth = inside;
            }
            return field != null;
        }

        private static bool IntersectsWaterBodies(Vector2 position, float width, float height, bool summonFieldOnly)
        {
            Refresh();
            foreach (WaterBall ball in candidates)
            {
                if (summonFieldOnly && ball is not WaterSummonField) continue;
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float x = MathHelper.Clamp(center.X, position.X, position.X + width);
                float y = MathHelper.Clamp(center.Y, position.Y, position.Y + height);
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                if (Vector2.DistanceSquared(center, new Vector2(x, y)) < radius * radius) return true;
            }
            return false;
        }

        internal static void FindBuoyantSurface(Vector2 position, int width, int height, float offsetY,
            ref bool inLiquid, ref float targetY)
        {
            Refresh();
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                float x = MathHelper.Clamp(center.X, position.X, position.X + width);
                float dx = x - center.X;
                if (Math.Abs(dx) >= radius) continue;
                float halfDepth = MathF.Sqrt(radius * radius - dx * dx);
                float surface = center.Y - halfDepth;
                if (position.Y >= center.Y + halfDepth || position.Y + height + 12 < surface) continue;
                inLiquid |= position.Y + height > surface;
                targetY = Math.Min(targetY, surface - height * .75f - offsetY);
            }
        }

        private static bool WetCollision(On.Terraria.Collision.orig_WetCollision original, Vector2 position, int width, int height)
        {
            if (original(position, width, height)) return true;
            int wetWidth = Math.Min(10, width), wetHeight = height / 2;
            return Intersects(position + new Vector2(width / 2 - wetWidth / 2, height / 2 - wetHeight / 2), wetWidth, wetHeight);
        }

        private static bool DrownCollision(On.Terraria.Collision.orig_DrownCollision original,
            Vector2 position, int width, int height, float gravity, bool includeSlopes)
        {
            if (original(position, width, height, gravity, includeSlopes)) return true;
            int headWidth = Math.Min(10, width), headHeight = Math.Min(12, height);
            Vector2 head = position + new Vector2(width / 2 - headWidth / 2, -2 + (gravity == -1f ? height / 2 - 6 : 0));
            return Intersects(head, headWidth, headHeight);
        }

        private static Vector2 WaterCollision(On.Terraria.Collision.orig_WaterCollision original,
            Vector2 position, Vector2 velocity, int width, int height, bool fallThrough, bool fall2, bool lavaWalk)
        {
            Vector2 result = original(position, velocity, width, height, fallThrough, fall2, lavaWalk);
            if (fallThrough || result.Y < 0f) return result;
            Refresh();
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                float x = MathHelper.Clamp(center.X, position.X + result.X, position.X + result.X + width);
                float dx = x - center.X;
                if (Math.Abs(dx) >= radius) continue;
                float surface = center.Y - MathF.Sqrt(radius * radius - dx * dx);
                float distance = surface - (position.Y + height);
                if (distance >= -0.01f && distance <= result.Y) result.Y = Math.Max(0f, distance);
            }
            return result;
        }

        private static bool TrySurface(float x, float y, float aboveTolerance, out float surface)
        {
            Refresh();
            surface = float.MaxValue;
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                float dx = x - center.X;
                if (Math.Abs(dx) >= radius) continue;
                float halfDepth = MathF.Sqrt(radius * radius - dx * dx);
                float top = center.Y - halfDepth;
                if (y >= top - aboveTolerance && y <= center.Y + halfDepth)
                    surface = Math.Min(surface, top);
            }
            return surface != float.MaxValue;
        }

        private static bool GetWaterLine(On.Terraria.Collision.orig_GetWaterLine_int_int_refSingle original, int x, int y, out float surface)
        {
            bool native = original(x, y, out surface);
            if (!TrySurface(x * 16f + 8f, y * 16f + 8f, 24f, out float water) || Math.Abs(water - y * 16f) > 32f) return native;
            surface = native ? Math.Min(surface, water) : water;
            return true;
        }

        private static bool GetWaterLineIterate(On.Terraria.Collision.orig_GetWaterLineIterate_int_int_refSingle original, int x, int y, out float surface)
        {
            bool native = original(x, y, out surface);
            if (!TrySurface(x * 16f + 8f, y * 16f + 8f, 16f, out float water)) return native;
            surface = native ? Math.Min(surface, water) : water;
            return true;
        }

        private static float BobberWaterLine(On.Terraria.Projectile.orig_AI_061_FishingBobber_GetWaterLine original, Projectile projectile, int x, int y)
        {
            if (TrySurface(projectile.Center.X, projectile.Center.Y, 16f, out float water)) return water;
            return original(projectile, x, y);
        }

        private static void FishingPondState(On.Terraria.Projectile.orig_GetFishingPondState original,
            int x, int y, out bool lava, out bool honey, out int waterCount, out int chumCount)
        {
            original(x, y, out lava, out honey, out waterCount, out chumCount);
            if (lava || honey) return;
            Refresh();
            // Use the connected ball's actual volume, excluding solid terrain.
            // Taking the larger count avoids double counting overlapping fields.
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                if (Vector2.DistanceSquared(new Vector2(x * 16 + 8, y * 16 + 8), center) > (radius + 16) * (radius + 16)) continue;
                int count = 0;
                int left = Math.Max(1, (int)((center.X - radius) / 16));
                int right = Math.Min(Main.maxTilesX - 2, (int)((center.X + radius) / 16));
                int top = Math.Max(1, (int)((center.Y - radius) / 16));
                int bottom = Math.Min(Main.maxTilesY - 2, (int)((center.Y + radius) / 16));
                for (int tx = left; tx <= right; tx++)
                for (int ty = top; ty <= bottom; ty++)
                    if (!WorldGen.SolidTile(tx, ty)
                        && Vector2.DistanceSquared(new Vector2(tx * 16 + 8, ty * 16 + 8), center) < radius * radius) count++;
                waterCount = Math.Max(waterCount, count);
            }
        }

        private static void WaterCraftingSource(ILContext context)
        {
            var cursor = new ILCursor(context);
            if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchStfld<Player>(nameof(Player.adjWater))))
                throw new InvalidOperationException("Terraria's water crafting adjacency reset was not found.");
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<Player>>(player =>
            {
                int x = (int)(player.Center.X / 16), y = (int)((player.position.Y + player.height) / 16);
                player.adjWater = Intersects(new Vector2((x - 4) * 16, (y - 3) * 16), 9 * 16, 6 * 16);
            });
        }

        private static void BreathingReedWater(ILContext context)
        {
            var cursor = new ILCursor(context);
            int submergedLocal = -1;
            if (!cursor.TryGotoNext(MoveType.After,
                instruction => instruction.MatchCall<Collision>(nameof(Collision.DrownCollision)),
                instruction => instruction.MatchStloc(out submergedLocal))
                || !cursor.TryGotoNext(MoveType.After,
                    instruction => instruction.MatchLdarg(0), instruction => instruction.MatchLdfld<Player>(nameof(Player.gills))))
                throw new InvalidOperationException("Terraria's breathing reed water check was not found.");
            cursor.Emit(OpCodes.Ldloc, submergedLocal);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<bool, Player, bool>>((submerged, player) =>
            {
                if (submerged || player.inventory[player.selectedItem].type != Terraria.ID.ItemID.BreathingReed
                    || player.itemAnimation != 0) return submerged;
                Vector2 tip = new Vector2(player.Center.X + 6 * player.direction,
                    player.position.Y + (player.gravDir == -1f ? player.height : 0) - 44 * player.gravDir);
                return Intersects(tip, 0, 0)
                    && Collision.DrownCollision(player.position, player.width, player.height, player.gravDir);
            });
            cursor.Emit(OpCodes.Stloc, submergedLocal);
        }
    }
}

