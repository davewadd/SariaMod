namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        internal int ChargingArmFrame { get; private set; } = 9;

        internal bool HasReleasedChargingArm => ChannelAttack == 1
            && (Projectile.ai[0] == 1f || Projectile.ai[0] == 2f && Projectile.frame == 43);

        private void UpdateChargingArmVisual()
        {
            int frame = Projectile.frame;
            if (ChannelState > 0 && (frame >= 4 && frame <= 11
                || frame >= 36 && frame <= 42 || frame == 97 || frame == 98))
                ChargingArmFrame = frame;
        }
    }
}
