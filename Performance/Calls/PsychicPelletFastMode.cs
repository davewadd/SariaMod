namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // What it switched before is permanent now, on both sides of the button:
    // the work of 2026-11-04 to 11-07 since 11-19 (ThermalRework.Enabled), the
    // work of 2026-11-19 and 11-20 since 11-21 (ThermalRework.Second), and the
    // work of 2026-11-21 since that day's recordings (ThermalRework.Third; the
    // user: "keep the parts we need"). See ThermalRework.cs, and Learning/Performance
    // for the earlier pellet, barrier and water work.
    // The switch covers nothing new yet: new work goes behind ThermalRework.Debug.
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
