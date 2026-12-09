using System;
using System.IO;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        // The eating counter travels with the frame snapshot it was taken with,
        // so remote clients always get a matching body frame and counter.
        private void WriteEatingState(BinaryWriter writer)
        {
            writer.Write((byte)Math.Clamp(eatingFrameToSync, 0, EatingFrameCount));
        }

        private void ReadEatingState(BinaryReader reader)
        {
            int eatingFrame = Math.Clamp((int)reader.ReadByte(), 0, EatingFrameCount);
            // The owner advances the counter; an echo must never rewind it.
            if (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer == Projectile.owner) return;
            eatingFrameToSync = eatingFrame;
            EatingFrame = eatingFrame;
        }
    }
}
