namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // What it switched before is permanent now, on both sides of the button:
    // the work of 2026-11-04 to 11-07 since 11-19 (ThermalRework.Enabled), and
    // the work of 2026-11-19 and 11-20 since 11-21 (ThermalRework.Second; the
    // user, after the 11-20 recording: "if they are [better] then lets keep
    // these"). See ThermalRework.cs, and Learning/Performance for the earlier
    // pellet, barrier and water work.
    // The switch now covers (2026-11-21, all through ThermalRework.Debug): nothing yet.
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
