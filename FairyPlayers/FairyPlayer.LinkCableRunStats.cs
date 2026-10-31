using Terraria;

namespace SariaMod
{
    public partial class FairyPlayer
    {
        private LinkCableRunStats linkCableRunStats;
        private uint linkCableRunStatsTick;
        private bool hasLinkCableRunStats;

        internal readonly struct LinkCableRunStats
        {
            internal readonly float Speed, AccessorySpeed, Acceleration, Slowdown;

            internal LinkCableRunStats(Player player)
            {
                Speed = player.maxRunSpeed;
                AccessorySpeed = player.accRunSpeed;
                Acceleration = player.runAcceleration;
                Slowdown = player.runSlowdown;
            }
        }

        internal void CaptureLinkCableRunStats()
        {
            hasLinkCableRunStats = Player.active && !Player.dead
                && LinkCableControlActive;
            if (!hasLinkCableRunStats) return;
            linkCableRunStats = new LinkCableRunStats(Player);
            linkCableRunStatsTick = (uint)Main.GameUpdateCount;
        }

        internal LinkCableRunStats GetLinkCableRunStats()
        {
            // Player equipment is resolved before this capture. Floor penalties
            // and the player's later jump/mount movement belong to the player.
            // The update counter advances once between players and projectiles.
            if (hasLinkCableRunStats && unchecked((uint)Main.GameUpdateCount - linkCableRunStatsTick) <= 1)
                return linkCableRunStats;
            return new LinkCableRunStats(Player);
        }
    }
}
