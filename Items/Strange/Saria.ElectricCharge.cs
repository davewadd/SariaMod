using System;
using SariaMod.Items.Topaz;
using Terraria;

namespace SariaMod.Items.Strange
{
    // The charge of her electric form. It goes up by one with every sparkle, which shows how
    // much she has: red at first, purple when she is full.
    public partial class Saria
    {
        internal const int MaxElectricCharge = 6;
        // What starting a dash takes. A dash never needs it.
        internal const int ElectricDashCharge = 3;
        private const float ContactBoltLength = 80f;
        private const float ContactBoltLengthPerCharge = 40f;

        private uint contactBoltTick = uint.MaxValue;

        // 0 until her first sparkle. The owner decides it, the others get it with the rest of her.
        internal int ElectricCharge { get; private set; }

        private void RaiseElectricCharge()
        {
            if (Transform == 3) ElectricCharge = Math.Min(MaxElectricCharge, ElectricCharge + 1);
        }

        private void SpendElectricCharge(int amount) => ElectricCharge = Math.Max(0, ElectricCharge - amount);

        // Her touch in this form. In the ball of her dash she leaves enemies to it, or she would stop the ones it throws.
        private void TouchWithElectricity(NPC target)
        {
            if (IsInElectricBall) return;
            SariaElectricity.Stop(target);
            if (!Main.player[Projectile.owner].Fairy().HasContactBoltUpgrade || contactBoltTick == Main.GameUpdateCount) return;
            // One bolt is enough for everybody she touches at the same time.
            contactBoltTick = Main.GameUpdateCount;
            SariaContactBolt.Launch(Projectile, target, ContactBoltLength + ContactBoltLengthPerCharge * ElectricCharge);
        }
    }
}
