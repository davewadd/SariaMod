using SariaMod.SubWorlds;

namespace SariaMod.Performance
{
    internal static class TrainingDimensionImportDiagnostics
    {
        internal static void Restored(int previousVersion, int cabinCells, int castleCells, int slopes)
        {
            string message = $"TrainingDimension course upgrade {previousVersion} to {TrainingDimensionCourse.Version}: "
                + $"restored {cabinCells} cabin cells, {castleCells} castle cells and {slopes} ground slopes. "
                + "Only cells matching the previous generated layout were eligible; changed furniture groups were preserved.";
            if (Terraria.ModLoader.ModLoader.TryGetMod("SariaMod", out Terraria.ModLoader.Mod mod))
                mod.Logger.Info(message);
        }
    }
}
