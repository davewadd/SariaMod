using Terraria;

namespace SariaMod.Dusts
{
    public sealed partial class LocatorLightShapeDust
    {
        internal static int CapturePointCount(Dust dust)
        {
            if (dust is not { active: true } || dust.customData is not Shape shape
                || !ReferenceEquals(shape.Owner, dust)) return 0;
            int count = 0;
            for (int i = 0; i < shape.Count; i++)
                if (shape.Points[i].Active) count++;
            return count;
        }
    }
}
