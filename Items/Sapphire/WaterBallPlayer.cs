using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SariaMod.Dusts;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallPlayer : ModPlayer
    {
        private bool waterBallBodyAtUpdateStart;
        private bool waterBallHeadAtUpdateStart;
        private bool wasInsideWaterBall;
        private bool alreadyDrowningInVanillaWater;
        private int breathAtUpdateStart;
        private int breathCooldownAtUpdateStart;

        public override void PreUpdate()
        {
            if (!Player.active || Player.dead)
            {
                waterBallBodyAtUpdateStart = false;
                waterBallHeadAtUpdateStart = false;
                alreadyDrowningInVanillaWater = false;
                wasInsideWaterBall = false;
                return;
            }

            waterBallBodyAtUpdateStart =
                WaterBall.IsInsideAnyWaterBall(Player.Hitbox);
            waterBallHeadAtUpdateStart =
                WaterBall.IsPlayerHeadInsideAnyWaterBall(Player);
            alreadyDrowningInVanillaWater = false;

            if (waterBallBodyAtUpdateStart && !wasInsideWaterBall)
            {
                WaterBall.PlayWaterEntryEffects(new Vector2(
                    Player.Center.X,
                    Player.position.Y + Player.height));
            }
            wasInsideWaterBall = waterBallBodyAtUpdateStart;

            if (!waterBallBodyAtUpdateStart)
                return;

            // Keep Terraria's normal wet transition state alive while the
            // player remains in the projectile water. This prevents the
            // vanilla entry/exit splash from retriggering every few frames.
            Player.wetCount = 10;

            if (!waterBallHeadAtUpdateStart)
                return;

            alreadyDrowningInVanillaWater = Collision.DrownCollision(
                Player.position,
                Player.width,
                Player.height,
                Player.gravDir,
                false);

            if (alreadyDrowningInVanillaWater
                || Player.gills
                || Player.merman
                || Player.accMerman
                || Player.forceMerman)
            {
                return;
            }

            breathAtUpdateStart = Player.breath;
            breathCooldownAtUpdateStart = Player.breathCD;
        }

        public override void PreUpdateMovement()
        {
            if (waterBallBodyAtUpdateStart)
                Player.wet = true;
        }

        public override void PostUpdate()
        {
            if (!waterBallHeadAtUpdateStart)
                return;

            if (!Main.dedServ
                && Main.rand.NextBool(25)
                && VisualDustLimiter.TryReserveColdDustSlot())
            {
                Vector2 spawnPosition = new Vector2(
                    Player.position.X + Player.width * 0.5f
                        + Main.rand.NextFloat(-2f, 2f),
                    Player.position.Y + 6f + Main.rand.NextFloat(-2f, 2f));
                Dust bubble = Dust.NewDustPerfect(
                    spawnPosition,
                    ModContent.DustType<WaterBallAirBubbleDust>(),
                    new Vector2(
                        Main.rand.NextFloat(-0.1f, 0.1f),
                        Main.rand.NextFloat(-0.4f, -0.15f)));
                bubble.noGravity = true;
            }

            if (alreadyDrowningInVanillaWater
                || Player.gills
                || Player.merman
                || Player.accMerman
                || Player.forceMerman)
            {
                return;
            }

            Player.breath = breathAtUpdateStart;
            Player.breathCD = breathCooldownAtUpdateStart;
            Player.breathCD++;
            if (Player.breathCD < Player.breathCDMax)
                return;

            Player.breathCD = 0;
            Player.breath--;
            if (Player.breath > 0)
                return;

            Player.breath = 0;
            Player.lifeRegenTime = 0;
            Player.statLife -= 2;
            if (Player.statLife > 0)
                return;

            Player.statLife = 0;
            Player.KillMe(
                PlayerDeathReason.ByOther(1),
                10,
                0,
                false);
        }
    }
}
