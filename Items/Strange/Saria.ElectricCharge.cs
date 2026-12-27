using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Topaz;
using SariaMod.Netcode.SariaSoundSync;
using Terraria;

namespace SariaMod.Items.Strange
{
    // The charge of her electric form. It goes up by one with every sparkle, which shows how
    // much she has: red at first, then yellow, green and light blue, purple when she is full.
    public partial class Saria
    {
        internal const int MaxElectricCharge = 6;
        // What starting a dash takes. A dash never needs it.
        internal const int ElectricDashCharge = 3;
        private const float ContactBoltLength = 80f;
        private const float ContactBoltLengthPerCharge = 40f;

        // Which part of the way to its new color her electricity goes in every tick. It takes about a second.
        private const float ColorPull = 0.05f;
        private const float ColorReached = 0.01f;

        private uint contactBoltTick = uint.MaxValue;
        private float shownElectricStep;
        private float shownElectricSnow;

        // 0 until her first sparkle. The owner decides it, the others get it with the rest of her.
        internal int ElectricCharge { get; private set; }

        internal SariaElectricColors ElectricColors => new SariaElectricColors(shownElectricStep, shownElectricSnow);
        // Her sparkles show the charge in snow too.
        internal Color ElectricChargeColor => new SariaElectricColors(shownElectricStep, 0f).Color;

        // Every machine does this for itself, with the charge and the biome it has been sent.
        private void UpdateElectricColors()
        {
            shownElectricStep = EaseColor(shownElectricStep, SariaElectricColors.StepOf(ElectricCharge));
            shownElectricSnow = EaseColor(shownElectricSnow, SariaZoneSnow ? 1f : 0f);
        }

        private static float EaseColor(float shown, float wanted)
            => Math.Abs(wanted - shown) < ColorReached ? wanted : MathHelper.Lerp(shown, wanted, ColorPull);

        private void RaiseElectricCharge()
        {
            if (Transform == 3) ElectricCharge = Math.Min(MaxElectricCharge, ElectricCharge + 1);
        }

        private void SpendElectricCharge(int amount) => ElectricCharge = Math.Max(0, ElectricCharge - amount);

        // Her touch in this form. In the ball of her dash she leaves enemies to it, or she would stop the ones it throws.
        private void TouchWithElectricity(NPC target)
        {
            PlaySyncedSariaSound(SariaSoundId.ElectricTouch);
            if (IsInElectricBall) return;
            SariaElectricity.Stop(target);
            if (!Main.player[Projectile.owner].Fairy().HasContactBoltUpgrade || contactBoltTick == Main.GameUpdateCount) return;
            // One bolt is enough for everybody she touches at the same time.
            contactBoltTick = Main.GameUpdateCount;
            SariaContactBolt.Launch(Projectile, target, ContactBoltLength + ContactBoltLengthPerCharge * ElectricCharge);
        }
    }
}
