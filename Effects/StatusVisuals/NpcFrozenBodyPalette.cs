using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod
{
    // Recolor source artwork instead of painting a flat silhouette over it. Each
    // native body command still draws once, retaining its exact alpha and pivot.
    internal static class NpcFrozenBodyPalette
    {
        private const int StrengthSteps = 32;
        private const int MaximumSourceBytes = 8 * 1024 * 1024;
        private const int MaximumTextureBytes = 16 * 1024 * 1024;
        private const int MaximumEntries = 64;
        private const int MaximumUploadBytesPerFrame = 2 * 1024 * 1024;
        private const int MaximumUploadsPerFrame = 8;
        private static readonly Dictionary<Texture2D, SourceEntry> sources = new();
        private static readonly Dictionary<(Texture2D, int), TextureEntry> textures = new();
        private static readonly List<Texture2D> retiredTextures = new();
        private static readonly HashSet<Texture2D> failedSources = new();
        private static long clock;
        private static int sourceBytes, textureBytes, retiredBytes, frameUploadBytes, frameUploads;
        private static bool reportedFailure;

        private sealed class SourceEntry
        {
            internal Color[] Pixels;
            internal long Used;
        }

        private sealed class TextureEntry
        {
            internal Texture2D Texture;
            internal int Bytes;
            internal long Used;
        }

        internal static int QuantizeStrength(float strength)
            => (int)MathF.Round(Math.Clamp(strength, 0f, 1f) * StrengthSteps);

        internal static Color RecolorPixel(Color source, float strength)
        {
            if (source.A == 0 || strength <= 0f) return source;
            float alpha = source.A / 255f;
            // Source textures use premultiplied alpha. Recover their pigment
            // before measuring shading, then premultiply the pale palette again.
            float luminance = Math.Clamp((0.2126f * source.R + 0.7152f * source.G
                + 0.0722f * source.B) / source.A, 0f, 1f);
            float red = 0.58f + luminance * 0.40f;
            float green = 0.70f + luminance * 0.29f;
            float blue = 0.79f + luminance * 0.21f;
            // Keep the darkest drawn outlines legible while lifting the body
            // midtones toward white. This is continuous, so adjacent shades stay
            // ordered instead of collapsing into a single white patch.
            float outline = 0.45f + 0.55f * Math.Clamp(luminance / 0.12f, 0f, 1f);
            Color frost = new Color(red * outline * alpha, green * outline * alpha,
                blue * outline * alpha, alpha);
            Color result = Color.Lerp(source, frost, Math.Clamp(strength, 0f, 1f));
            result.A = source.A;
            return result;
        }

        internal static Texture2D GetTexture(Texture2D source, float strength)
        {
            int level = QuantizeStrength(strength);
            if (source == null || source.IsDisposed || level == 0) return source;
            var key = (source, level);
            if (textures.TryGetValue(key, out TextureEntry existing))
            {
                existing.Used = ++clock;
                return existing.Texture;
            }

            long bytes = (long)source.Width * source.Height * 4;
            if (source.GraphicsDevice == null || source.Format != SurfaceFormat.Color
                || bytes <= 0 || bytes > MaximumSourceBytes || failedSources.Contains(source))
                return source;
            if (!TryReserveTextureSpace((int)bytes)) return GetNearestTexture(source, level);

            // Charge source readback and recoloring to the same frame allowance.
            // An isolated large NPC sheet can use one larger upload, but cannot
            // cause a stream of oversized uploads in the same frame.
            frameUploadBytes += (int)bytes;
            frameUploads++;
            Texture2D texture = null;
            try
            {
                if (!sources.TryGetValue(source, out SourceEntry original))
                {
                    while (sources.Count > 0 && (sources.Count >= MaximumEntries
                        || sourceBytes + bytes > MaximumSourceBytes)) EvictSource();
                    original = new SourceEntry { Pixels = new Color[source.Width * source.Height] };
                    source.GetData(original.Pixels);
                    sources.Add(source, original);
                    sourceBytes += (int)bytes;
                }
                original.Used = ++clock;
                Color[] pixels = new Color[original.Pixels.Length];
                float blend = level / (float)StrengthSteps;
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = RecolorPixel(original.Pixels[i], blend);

                texture = new Texture2D(source.GraphicsDevice, source.Width, source.Height);
                texture.SetData(pixels);
                textures.Add(key, new TextureEntry { Texture = texture, Bytes = (int)bytes, Used = ++clock });
                textureBytes += (int)bytes;
                return texture;
            }
            catch (Exception exception)
            {
                texture?.Dispose();
                failedSources.Add(source);
                if (!reportedFailure)
                {
                    reportedFailure = true;
                    SariaMod.Instance?.Logger.Warn($"NPC pale frost artwork could not be prepared ({source.Width}x{source.Height}); using original artwork. {exception}");
                }
                return source;
            }
        }

        private static bool TryReserveTextureSpace(int bytes)
        {
            if (frameUploads >= MaximumUploadsPerFrame
                || frameUploads > 0 && frameUploadBytes + bytes > MaximumUploadBytesPerFrame)
                return false;
            while (textures.Count > 0 && (textures.Count >= MaximumEntries
                || textureBytes + bytes > MaximumTextureBytes)) EvictTexture();
            // Evicted resources still belong to commands in the pending world
            // batch. Their space becomes available only after that batch ends.
            return textureBytes + retiredBytes + bytes <= MaximumTextureBytes;
        }

        private static Texture2D GetNearestTexture(Texture2D source, int level)
        {
            TextureEntry closest = null;
            int distance = int.MaxValue;
            foreach (var pair in textures)
            {
                if (!ReferenceEquals(pair.Key.Item1, source)) continue;
                int difference = Math.Abs(pair.Key.Item2 - level);
                if (difference < distance) { closest = pair.Value; distance = difference; }
            }
            if (closest == null) return source;
            closest.Used = ++clock;
            return closest.Texture;
        }

        private static void EvictSource()
        {
            Texture2D oldest = null;
            long oldestUse = long.MaxValue;
            foreach (var pair in sources)
                if (pair.Value.Used < oldestUse) { oldest = pair.Key; oldestUse = pair.Value.Used; }
            sourceBytes -= sources[oldest].Pixels.Length * 4;
            sources.Remove(oldest);
        }

        private static void EvictTexture()
        {
            (Texture2D, int) oldest = default;
            long oldestUse = long.MaxValue;
            foreach (var pair in textures)
                if (pair.Value.Used < oldestUse) { oldest = pair.Key; oldestUse = pair.Value.Used; }
            TextureEntry entry = textures[oldest];
            // SpriteBatch may still contain commands using this texture. Retire
            // after the world batches finish, never during a native body draw.
            retiredTextures.Add(entry.Texture);
            retiredBytes += entry.Bytes;
            textureBytes -= entry.Bytes;
            textures.Remove(oldest);
        }

        internal static void DisposeRetiredTextures()
        {
            foreach (Texture2D texture in retiredTextures) texture.Dispose();
            retiredTextures.Clear();
            retiredBytes = frameUploadBytes = frameUploads = 0;
        }

        internal static void Clear()
        {
            foreach (TextureEntry entry in textures.Values)
            {
                retiredTextures.Add(entry.Texture);
                retiredBytes += entry.Bytes;
            }
            textures.Clear();
            sources.Clear();
            failedSources.Clear();
            reportedFailure = false;
            sourceBytes = textureBytes = 0;
            clock = 0;
        }
    }
}
