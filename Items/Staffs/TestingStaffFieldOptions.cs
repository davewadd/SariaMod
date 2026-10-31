namespace SariaMod.Items.Strange
{
    internal static class TestingStaffFieldOptions
    {
        internal static bool Visible => TestingStaffUISystem.SelectedProjectileIndex is 19 or 20;
        internal static int Spirits = 240;
        internal static byte Team;
        internal static int Spacing = 900;
        internal static readonly string[] TeamNames = { "Neutral", "Red", "Green", "Blue", "Yellow", "Pink" };
    }
}
