using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    public sealed partial class LocatorTrailRenderer
    {
        // These values depend only on the sample count, not the projectile or
        // camera. Keep a bounded set for curves whose lengths change each frame.
        private sealed class TrailProfile
        {
            internal int Count;
            internal ulong LastUse;
            internal readonly float[] Tapers;
            // Per-sample fade (before band strength), used by the GPU tails.
            internal readonly float[] Fades;
            internal readonly Color[] Colors;

            internal TrailProfile(int capacity = MaxSamples)
            {
                Tapers = new float[capacity];
                Fades = new float[capacity];
                Colors = new Color[capacity * 9];
            }

            internal void Fill(int count)
            {
                Count = count;
                for (int i = 0; i < count; i++)
                {
                    float progress = i / (float)(count - 1);
                    float fade = MathF.Pow(1f - progress, 1.3f);
                    Tapers[i] = MathHelper.Lerp(1f, .12f, progress);
                    Fades[i] = fade;
                    for (int band = 0; band < bandOffsets.Length; band++)
                        Colors[i * 9 + band] = BandColor(band) * (bandStrengths[band] * fade);
                }
            }
        }

        private static readonly TrailProfile[] profiles = new TrailProfile[16];
        // The pellet's 30 history positions produce at most 361 samples.
        // Keep each of those profiles so a large mixed volley cannot evict
        // another pellet's colors every frame. Longer Locator trails retain
        // the existing bounded cache.
        private const int PelletProfileLimit = 30 * 12 + 1;
        private static readonly TrailProfile[] pelletProfiles = new TrailProfile[PelletProfileLimit + 1];
        private static ulong profileUse;

        private static TrailProfile GetProfile(int count)
        {
            if (count <= PelletProfileLimit)
            {
                TrailProfile profile = pelletProfiles[count];
                if (profile == null)
                {
                    profile = new TrailProfile(count);
                    profile.Fill(count);
                    pelletProfiles[count] = profile;
                }
                return profile;
            }
            int oldest = 0;
            for (int i = 0; i < profiles.Length; i++)
            {
                TrailProfile profile = profiles[i];
                if (profile == null)
                {
                    oldest = i;
                    break;
                }
                if (profile.Count == count)
                {
                    profile.LastUse = ++profileUse;
                    return profile;
                }
                if (profile.LastUse < profiles[oldest].LastUse) oldest = i;
            }
            TrailProfile result = profiles[oldest] ??= new TrailProfile();
            result.Fill(count);
            result.LastUse = ++profileUse;
            return result;
        }
    }
}
