using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterBallDrawSystem : ModSystem
    {
        public override void Load()
        {
            if (!Main.dedServ)
            {
                IL.Terraria.Main.DoDraw += InjectWaterBallWorldStages;
                SariaDebug.LogSilent(
                    "WaterBallDrawLayer",
                    $"Loaded world-stage compositor build={typeof(WaterBallDrawSystem).Assembly.GetName().Version}.");
            }
        }

        public override void Unload()
        {
            if (!Main.dedServ)
                IL.Terraria.Main.DoDraw -= InjectWaterBallWorldStages;
        }

        private static void InjectWaterBallWorldStages(ILContext il)
        {
            ILCursor beforeTiles = new ILCursor(il);
            if (!beforeTiles.TryGotoNext(
                MoveType.Before,
                    instruction => instruction.MatchCall(
                        "Terraria.Main",
                        "DoDraw_WallsTilesNPCs")))
            {
                SariaDebug.LogSilent(
                    "WaterBallDrawLayer",
                    "World-stage injection failed: DoDraw_WallsTilesNPCs call was not found.");
                return;
            }

            beforeTiles.EmitDelegate(DrawWaterBallBehindTilesStage);

            ILCursor afterOverPlayerCache = new ILCursor(il);
            int cachedProjectileCalls = 0;
            while (afterOverPlayerCache.TryGotoNext(
                MoveType.After,
                instruction => instruction.MatchCall(
                    "Terraria.Main",
                    "DrawCachedProjs")))
            {
                cachedProjectileCalls++;
                if (cachedProjectileCalls == 2)
                    break;
            }

            if (cachedProjectileCalls != 2)
            {
                SariaDebug.LogSilent(
                    "WaterBallDrawLayer",
                    "World-stage injection failed: over-player DrawCachedProjs call was not found.");
                return;
            }

            afterOverPlayerCache.EmitDelegate(DrawWaterBallOverPlayersStage);
            SariaDebug.LogSilent(
                "WaterBallDrawLayer",
                "World-stage injection installed before tiles and after over-player projectiles.");
        }

        private static void DrawWaterBallBehindTilesStage()
        {
            if (Main.dedServ)
                return;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active
                    || projectile.ModProjectile is not WaterBall waterBall
                    || waterBall.IsExpiring)
                {
                    continue;
                }

                Color lightColor = Lighting.GetColor(
                    (int)(projectile.Center.X / 16f),
                    (int)(projectile.Center.Y / 16f));
                waterBall.DrawWorldBaseLayer(lightColor, Main.spriteBatch);
            }
        }

        private static void DrawWaterBallOverPlayersStage()
        {
            if (Main.dedServ)
                return;

            bool hasWaterBallToDraw = false;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (Main.projectile[i].active
                    && Main.projectile[i].ModProjectile is WaterBall)
                {
                    hasWaterBallToDraw = true;
                    break;
                }
            }

            if (!hasWaterBallToDraw)
                return;

            Main.spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                Main.DefaultSamplerState,
                DepthStencilState.None,
                Main.Rasterizer,
                null,
                Main.GameViewMatrix.TransformationMatrix);

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active
                    || projectile.ModProjectile is not WaterBall waterBall)
                {
                    continue;
                }

                Color lightColor = Lighting.GetColor(
                    (int)(projectile.Center.X / 16f),
                    (int)(projectile.Center.Y / 16f));
                waterBall.DrawWorldForegroundLayers(lightColor, Main.spriteBatch);
            }

            Main.spriteBatch.End();
        }
    }
}
