using System.Collections.Generic;

namespace SariaMod.Diagnostics
{
    internal static class SariaEatingCompositeDiagnostics
    {
        private static readonly HashSet<string> ReportedSheets = new();

        // Called once per failed build; each form and sheet is written to the log only once.
        internal static void RecordBadSheet(int formNumber, string sheetPath, int width, int height, int expectedSlots)
        {
            if (!ReportedSheets.Add($"{formNumber}:{sheetPath}"))
                return;

            string found = width < 0 ? "the asset is missing" : $"it is {width}x{height}";
            global::SariaMod.SariaMod.Instance?.Logger.Warn(
                $"Saria eating animation for form {formNumber} could not be built: {sheetPath} must be 128 wide "
                + $"with at least {expectedSlots} slots of 80 pixels (128x{expectedSlots * 80}), but {found}. "
                + "The eating layers built from it will not be drawn for that form.");
        }
    }
}
