using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SariaMod.Dusts;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallPlayer : ModPlayer
    {
        public override void PostUpdate()
        {
            if (!Player.active || Player.dead || Main.dedServ
                || !WaterBall.IsPlayerHeadInsideAnyWaterBall(Player)
                || !Main.rand.NextBool(25) || !VisualDustLimiter.TryReserveColdDustSlot()) return;

            Vector2 spawnPosition = new Vector2(
                Player.Center.X + Main.rand.NextFloat(-2f, 2f),
                Player.position.Y + 6f + Main.rand.NextFloat(-2f, 2f));
            Dust bubble = Dust.NewDustPerfect(spawnPosition,
                ModContent.DustType<WaterBallAirBubbleDust>(),
                new Vector2(Main.rand.NextFloat(-0.1f, 0.1f), Main.rand.NextFloat(-0.4f, -0.15f)));
            bubble.noGravity = true;
        }
    }
}
