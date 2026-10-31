namespace SariaMod.Items.Strange
{
    internal static class TestingStaffSceneOptions
    {
        internal static bool Visible => TestingStaffUISystem.SelectedProjectileIndex == 20;
        internal static int Water = 1, Fields = 6, Rova = 1;
        internal static void Preset(bool triple)
        {
            Water = Rova = triple ? 3 : 1;
            Fields = 6;
            TestingStaffFieldOptions.Spirits = 160;
            TestingStaffFieldOptions.Spacing = 900;
        }
    }
}
