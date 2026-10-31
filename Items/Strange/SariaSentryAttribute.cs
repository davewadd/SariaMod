using System;

namespace SariaMod.Items.Strange
{
    /// <summary>Marks a summon controller for the Saria Sentries panel. Tag only the main body.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SariaSentryAttribute : Attribute
    {
        public string DisplayName { get; }
        public string IconTexture { get; }
        public int IconFrames { get; }
        public SariaSentryMarkerColor MarkerColor { get; set; } = SariaSentryMarkerColor.Psychic;

        public SariaSentryAttribute(string displayName, string iconTexture = null, int iconFrames = 1)
        {
            DisplayName = displayName;
            IconTexture = iconTexture;
            IconFrames = Math.Max(1, iconFrames);
        }
    }
}
