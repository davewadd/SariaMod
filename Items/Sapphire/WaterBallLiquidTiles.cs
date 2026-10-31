using System;
using Microsoft.Xna.Framework;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class WaterBallLiquidSystem
    {
        private static void WaterCampfireEffects(ILContext context)
        {
            var cursor = new ILCursor(context);
            int xLocal = -1, yLocal = -1;
            if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchLdloc(out xLocal),
                instruction => instruction.MatchLdloc(out yLocal), instruction => instruction.MatchCall<Tilemap>("get_Item")))
                throw new InvalidOperationException("The native nearby tile scan coordinates were not found.");
            int replacements = 0;
            while (cursor.TryGotoNext(MoveType.Before, instruction => instruction.MatchCall<SceneMetrics>("set_HasCampfire")))
            {
                cursor.Remove();
                cursor.Emit(OpCodes.Ldloc, xLocal);
                cursor.Emit(OpCodes.Ldloc, yLocal);
                cursor.EmitDelegate<Action<SceneMetrics, bool, int, int>>((scene, active, x, y) =>
                {
                    if (active && !Tiles.WaterBallTileLighting.IsExtinguished(x, y)) scene.HasCampfire = true;
                });
                replacements++;
            }
            if (replacements != 2) throw new InvalidOperationException("The native campfire/fireplace effects were not found.");
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || Main.GameUpdateCount % 6 != 0) return;
            Refresh();
            int remaining = 32;
            foreach (WaterBall ball in candidates)
            {
                if (!IsActive(ball)) continue;
                Vector2 center = ball.Projectile.Center;
                float radius = WaterBall.HitboxRadius * ball.Projectile.scale;
                int left = Math.Max(1, (int)((center.X - radius) / 16));
                int right = Math.Min(Main.maxTilesX - 2, (int)((center.X + radius) / 16));
                int top = Math.Max(1, (int)((center.Y - radius) / 16));
                int bottom = Math.Min(Main.maxTilesY - 2, (int)((center.Y + radius) / 16));
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile || tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Honey) continue;
                    Vector2 liquidTop = new Vector2(x * 16, y * 16 + (256 - tile.LiquidAmount) / 16f);
                    Vector2 nearest = Vector2.Clamp(center, liquidTop, new Vector2(x * 16 + 16, y * 16 + 16));
                    if (Vector2.DistanceSquared(center, nearest) >= radius * radius) continue;
                    if (ReactWithLiquid(x, y) && --remaining == 0) return;
                }
            }
        }

        private static bool ReactWithLiquid(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            if (tile.HasTile || tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Honey) return false;
            WorldGen.PlaceTile(x, y, TileID.HoneyBlock, mute: true, forced: true);
            if (!tile.HasTile || tile.TileType != TileID.HoneyBlock) return false;
            tile.LiquidAmount = 0;
            tile.LiquidType = LiquidID.Water;
            WorldGen.SquareTileFrame(x, y);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, x - 1, y - 1, 3,
                    TileChangeType.HoneyWater);
            WaterBallLiquidDiagnostics.ObserveReaction(x, y, LiquidID.Honey, TileID.HoneyBlock);
            return true;
        }
    }
}
