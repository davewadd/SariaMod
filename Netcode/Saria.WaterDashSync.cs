using System.IO;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private void WriteWaterDashState(BinaryWriter writer)
        {
            writer.Write(waterDashVisual);
            writer.Write(waterDashSequence);
        }

        private void ReadWaterDashState(BinaryReader reader)
        {
            byte visual = reader.ReadByte();
            ushort sequence = reader.ReadUInt16();
            if (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer == Projectile.owner) return;
            int phase = visual & 56;
            if ((visual & 7) > 4 || (visual & 7) == 0 || (visual & ~63) != 0
                || (phase != 0 && phase != WaterDashThrust && phase != WaterDashBrake && phase != WaterDashLaunch)) visual = 0;
            if (sequence != waterDashSequence && (visual & 56) != 0)
                waterDashBubbleBurstPending = true;
            else if ((visual & 56) == 0) waterDashBubbleBurstPending = false;
            waterDashVisual = visual;
            waterDashSequence = sequence;
        }
    }
}
