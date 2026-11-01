using System;

namespace SariaMod.Items.Strange
{
    internal static class PsychicFieldRules
    {
        internal const int MaximumOwnedFields = 3;
        internal const int MaximumLinkedFields = 6;
        // Barrier and psychic bonus pellets one player may have out at once: 10,
        // plus 2 for each barrier they own, so 12, 14 or 16 (the user, 2026-11-01).
        internal const int BaseExtraCapacity = 10;
        internal const int ExtraCapacityPerField = 2;
        internal const int HardExtraCapacity = BaseExtraCapacity + ExtraCapacityPerField * MaximumOwnedFields;
        // Barrier pellets one hit may make, one per covering barrier of a team.
        // It was the old base capacity (6); kept apart so it does not grow with it.
        internal const int MaximumHitPower = 6;
        // Natural limit: barrier field-hit and psychic bonus pellets at once, world-wide.
        internal const int WorldPelletCapacity = 700;
        // Testing Staff pellets have their own allowance, so the staff can fill
        // the native projectile pool (Main.maxProjectiles, 1000) for stress tests.
        // Staff pellets never use or block the natural allowance. Hit pellets
        // from barriers placed by the Testing Staff share this allowance.
        internal const int StaffPelletCapacity = 1000;
        internal const int TotalPelletCapacity = WorldPelletCapacity + StaffPelletCapacity;
        internal const int BaseStoredPower = 50;
        internal const int StoredPowerPerField = 10;
        internal const int MaximumStoredPower = 80;
        internal const int MaximumFieldContributors = 1000;
        internal const int MaximumMarkedTeams = 3;
        internal const int TeamCount = 6;
        internal const uint MarkLifetime = 240;
        internal const uint ReservationLifetime = 300;

        internal static int ExtraCapacity(int ownedFields)
            => BaseExtraCapacity + ExtraCapacityPerField * Math.Clamp(ownedFields, 0, MaximumOwnedFields);

        internal static int StorageCapacity(int ownedFields)
            => BaseStoredPower + StoredPowerPerField * Math.Clamp(ownedFields, 0, MaximumOwnedFields);

        internal static bool CanUseTeam(int playerTeam, int fieldTeam)
            => (uint)playerTeam < TeamCount && (uint)fieldTeam < TeamCount
                && (playerTeam == 0 || fieldTeam == 0 || playerTeam == fieldTeam);

        internal static bool CanLinkTeams(int first, int second)
            => (uint)first < TeamCount && first == second;

        internal static int AddStoredPower(int current, int amount, int ownedFields)
        {
            current = Math.Max(0, current);
            int room = Math.Max(0, StorageCapacity(ownedFields) - current);
            return current + Math.Min(room, Math.Max(0, amount));
        }

        internal static int StoredPowerAfterBatch(int current, int produced, int spawned, int ownedFields)
        {
            current = Math.Max(0, current); produced = Math.Max(0, produced); spawned = Math.Max(0, spawned);
            int remaining = Math.Max(0, current - Math.Max(0, spawned - produced));
            return AddStoredPower(remaining, Math.Max(0, produced - spawned), ownedFields);
        }
    }
}
