namespace SariaMod.Items.Strange
{
    // Testing Staff options shown under the panel while Locator Pellet is selected.
    // Local to this client, like TestingStaffFieldOptions; not saved.
    internal static class TestingStaffPelletOptions
    {
        internal static bool Visible
            => TestingStaffUISystem.GetProjectileName(TestingStaffUISystem.SelectedProjectileIndex) == nameof(LocatorPellet);
        // Pellets the staff created bounce off the edge of your screen
        // (LocatorPellet.StaffScreen.cs). Barrier and Saria pellets are unaffected.
        internal static bool KeepOnScreen;
    }
}
