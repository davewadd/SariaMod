using Terraria;
using Terraria.ID;

namespace SariaMod.Netcode
{
    internal static class WaterSummonNetworking
    {
        internal static void PublishUnsummon(Projectile projectile)
        {
            projectile.netUpdate = true;
            if (Main.netMode == NetmodeID.Server
                || (Main.netMode == NetmodeID.MultiplayerClient && projectile.owner == Main.myPlayer))
                NetMessage.SendData(MessageID.SyncProjectile, number: projectile.whoAmI);
        }
    }
}
