namespace SariaMod.Items.Strange
{
    internal enum SariaMovementHealthBand : byte
    {
        Full = 0,
        NearFull = 1,
        Injured = 2
    }

    internal static class SariaMovementHealthPolicy
    {
        internal const float NearFullCloseDistance = 30f;
        internal const float InjuredCloseDistance = 60f;

        internal static SariaMovementHealthBand DetermineBand(int currentLife, int maximumLife)
        {
            if (currentLife >= maximumLife)
                return SariaMovementHealthBand.Full;

            int nearFullThreshold = maximumLife - maximumLife / 12;
            return currentLife >= nearFullThreshold
                ? SariaMovementHealthBand.NearFull
                : SariaMovementHealthBand.Injured;
        }

        internal static SariaMovementHealthBand Normalize(byte value)
        {
            return value <= (byte)SariaMovementHealthBand.Injured
                ? (SariaMovementHealthBand)value
                : SariaMovementHealthBand.Injured;
        }

        internal static float GetIdleCloseDistance(SariaMovementHealthBand band)
        {
            return band == SariaMovementHealthBand.Injured
                ? InjuredCloseDistance
                : NearFullCloseDistance;
        }

        internal static bool IsFullForIdleStop(SariaMovementHealthBand band)
        {
            return band == SariaMovementHealthBand.Full;
        }
    }
}
