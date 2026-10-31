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
        internal static bool LiquidImpactPassAvailable { get; private set; }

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
            LiquidImpactPassAvailable = false;
            if (!Main.dedServ)
                IL.Terraria.Main.DoDraw -= InjectWaterBallWorldStages;
        }

        private static void InjectWaterBallWorldStages(ILContext il)
        {
            LiquidImpactPassAvailable = false;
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
            LiquidImpactPassAvailable = afterOverPlayerCache.TryGotoNext(
                MoveType.After,
                instruction => instruction.MatchCall("Terraria.Main", "DrawCachedProjs"));
            if (LiquidImpactPassAvailable)
                afterOverPlayerCache.EmitDelegate(DrawRovaLiquidImpactsStage);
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
                if (projectile.active && WaterSummonChargeCore.For(projectile) is { Visible: true } chargeCore)
                    chargeCore.DrawBase(projectile, Main.spriteBatch);
                if (!projectile.active
                    || projectile.ModProjectile is not WaterBall waterBall
                    || (waterBall.IsExpiring && waterBall is not WaterSummonField))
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

            bool hasWaterBallToDraw = Items.Ruby.RovaLiquidContactVisuals.HasVisibleContacts;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (Main.projectile[i].active
                    && (Main.projectile[i].ModProjectile is WaterBall
                        || WaterSummonChargeCore.For(Main.projectile[i]) is { Visible: true }))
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
                if (projectile.active && WaterSummonChargeCore.For(projectile) is { Visible: true } chargeCore)
                    chargeCore.DrawForeground(projectile, Main.spriteBatch);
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

            Items.Ruby.RovaLiquidContactVisuals.Draw();
            Main.spriteBatch.End();
        }

        private static void DrawRovaLiquidImpactsStage()
        {
            // The over-wires pass follows both native water paths and keeps
            // the world sprite batch open. Reuse it for the molten contact.
            if (Main.dedServ) return;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active) continue;
                if (projectile.ModProjectile is Items.Ruby.RovaFirePillar pillar)
                    pillar.DrawAfterLiquids();
            }
        }
    }
}
