using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal const int PsychicHeadFlashTicks = 84;
        // Authored face centers in the 128x80 poses, including the idle overlay.
        // Shifted two pixels back and six up to surround the head, not the eyes.
        private static readonly Vector2[] PsychicHeadOffsets =
        {
            new(6.5f, -24f), new(6.5f, -22f), new(6.5f, -20f),
            new(6.5f, -22f), new(6.5f, -24f), new(6.5f, -22f),
            new(6.5f, -20f), new(6.5f, -22f), new(6.5f, -24f),
            new(6.5f, -22f), new(6.5f, -20f), new(6.5f, -22f),
            new(6.5f, -24f), new(6.5f, -22f), new(6.5f, -19f),
            new(6.5f, -21f), new(6.5f, -23f), new(6.5f, -21f),
            new(6.5f, -19f), new(6.5f, -19f), new(6f, -21f),
            new(6f, -21f), new(6.5f, -11.5f), new(6.5f, -11.5f),
            new(7.5f, -9f), new(6f, -15f), new(6f, -13f),
            new(6f, -15f), new(6.5f, -18.5f), new(6.5f, -17f),
            new(6.5f, -15.5f), new(6.5f, -16.5f), new(6.5f, -19f),
            new(6f, -19f), new(6f, -20f), new(6.5f, -21f),
            new(6.5f, -24f), new(6.5f, -20f), new(6.5f, -22f),
            new(8.5f, -20f), new(10.5f, -20f), new(10.5f, -22f),
            new(10.5f, -22f), new(2.5f, -22f),
            new(-5.5f, -24f), new(-7.5f, -28f), new(-3.5f, -24f), new(-1.5f, -18f),
            new(6.5f, -14f), new(12.5f, -16f), new(16.5f, -22f),
            new(18.5f, -26f), new(16.5f, -28f), new(14.5f, -28f),
            new(12.5f, -28f), new(10.5f, -26f), new(8.5f, -22f)
        };
        private int psychicHeadAge = PsychicHeadFlashTicks;
        private int psychicHeadSequence = -1;

        internal void UpdatePsychicHeadVisual()
        {
            if (Main.dedServ) return;
            if (psychicHeadAge < PsychicHeadFlashTicks) psychicHeadAge++;
            bool casting = Transform == 0 && Projectile.ai[0] == 2
                && Projectile.frame >= 44 && Projectile.frame <= 56
                && !Sleep && !Cursed && Eating <= 0 && IsCharging <= 0 && ChannelState <= 0;
            if (casting && psychicHeadSequence != AttackSequenceId)
            {
                psychicHeadSequence = AttackSequenceId;
                psychicHeadAge = 0;
            }
        }

        internal Vector2 PsychicHeadCenter
        {
            get
            {
                int frame = System.Math.Clamp(Projectile.frame, 0, PsychicHeadOffsets.Length - 1);
                Vector2 offset = PsychicHeadOffsets[frame];
                if (Projectile.spriteDirection == -1) offset.X = -offset.X;
                return Projectile.Center + new Vector2(0f, Projectile.gfxOffY + 1f)
                    + (offset * Projectile.scale).RotatedBy(Projectile.rotation);
            }
        }

        private void DrawPsychicHeadVisual(bool front)
        {
            if (psychicHeadAge >= PsychicHeadFlashTicks || Transform != 0 || Sleep || Cursed || Eating > 0) return;
            PsychicVisuals.DrawHeadFlash(PsychicHeadCenter - Main.screenPosition,
                psychicHeadAge / (float)PsychicHeadFlashTicks, Projectile.scale,
                1f - Projectile.alpha / 255f, Projectile.rotation, front);
        }
    }
}
