using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SariaMod
{
    // Shared source-alpha preparation for fitting. Compose below is a headless
    // geometry diagnostic only; live ice always draws the original sprites.
    internal static class NpcFrozenBodyCoating
    {
        internal const int MaximumCanvasDimension = 1024;
        private const int MaximumBuildsPerFrame = 4;
        private const int MaximumArtworkPixels = 256 * 256;
        private const int MaximumPieces = NpcFrozenBodyLayout.MaximumPieces;
        private static int frameLayouts;
        private static Texture2D largeSource, smallSource;
        private static NpcFrozenBodyLayout.Artwork largeFootprint, smallFootprint;
        private static bool artworkFailed, reportedFailure;
        internal static uint FrameSerial { get; private set; }

        internal static bool TryReserveLayout()
        {
            if (frameLayouts >= MaximumBuildsPerFrame) return false;
            frameLayouts++;
            return true;
        }

        internal static bool TryGetArtwork(Texture2D largeArtwork, Texture2D smallArtwork,
            out NpcFrozenBodyLayout.Artwork large, out NpcFrozenBodyLayout.Artwork small)
        {
            large = small = null;
            if (Main.dedServ || artworkFailed || largeArtwork == null || smallArtwork == null
                || largeArtwork.IsDisposed || smallArtwork.IsDisposed || largeArtwork.GraphicsDevice == null)
                return false;
            try
            {
                if (!ReferenceEquals(largeSource, largeArtwork) || !ReferenceEquals(smallSource, smallArtwork))
                {
                    if (largeArtwork.Format != SurfaceFormat.Color || smallArtwork.Format != SurfaceFormat.Color
                        || (long)largeArtwork.Width * largeArtwork.Height > MaximumArtworkPixels
                        || (long)smallArtwork.Width * smallArtwork.Height > MaximumArtworkPixels)
                    {
                        artworkFailed = true;
                        ReportFallback("ice artwork format or dimensions exceed preparation bounds");
                        return false;
                    }
                    var nextLarge = new Color[largeArtwork.Width * largeArtwork.Height];
                    var nextSmall = new Color[smallArtwork.Width * smallArtwork.Height];
                    largeArtwork.GetData(nextLarge);
                    smallArtwork.GetData(nextSmall);
                    largeFootprint = new NpcFrozenBodyLayout.Artwork(nextLarge, largeArtwork.Width, largeArtwork.Height);
                    smallFootprint = new NpcFrozenBodyLayout.Artwork(nextSmall, smallArtwork.Width, smallArtwork.Height);
                    largeSource = largeArtwork; smallSource = smallArtwork;
                }
                large = largeFootprint; small = smallFootprint;
                return true;
            }
            catch (Exception error)
            {
                artworkFailed = true;
                ReportFallback($"ice artwork could not be prepared: {error}");
                return false;
            }
        }

        internal sealed class Canvas
        {
            internal readonly Color[] Pixels;
            internal readonly int Width, Height;
            internal readonly Vector2 Origin, OriginalBodySize;

            internal Canvas(Color[] pixels, int width, int height, Vector2 origin, Vector2 originalBodySize)
            {
                Pixels = pixels; Width = width; Height = height;
                Origin = origin; OriginalBodySize = originalBodySize;
            }
        }

        private static void ReportFallback(string reason)
        {
            if (reportedFailure) return;
            reportedFailure = true;
            SariaMod.Instance?.Logger.Warn($"Frozen ice coating uses chilled-size fallback: {reason}.");
        }

        internal static Canvas Compose(NpcIceBodyLayout.Attachment[] pieces,
            int sourceWidth, int sourceHeight, Vector2 bodyScale, int npcIndex,
            Color[] largeArtwork, int largeWidth, int largeHeight,
            Color[] smallArtwork, int smallWidth, int smallHeight, byte[] bodyAlpha = null)
        {
            if (largeArtwork == null || smallArtwork == null
                || bodyAlpha != null && (long)sourceWidth * sourceHeight > bodyAlpha.Length
                || largeArtwork.Length > MaximumArtworkPixels || smallArtwork.Length > MaximumArtworkPixels
                || (long)largeWidth * largeHeight > largeArtwork.Length
                || (long)smallWidth * smallHeight > smallArtwork.Length
                || !TryGetCanvasBounds(pieces, sourceWidth, sourceHeight, bodyScale,
                    largeWidth, largeHeight, smallWidth, smallHeight,
                    out int width, out int height, out Vector2 origin, out Vector2 bodySize))
                return null;

            var output = new Color[width * height];
            Color[] paleLarge = PrepareArtwork(largeArtwork);
            Color[] paleSmall = PrepareArtwork(smallArtwork);
            Vector2 padding = origin - bodySize * 0.5f;
            // Diagnostic composition follows the native sprite ordering.
            for (int layer = 0; layer < 2; layer++)
            for (int i = pieces.Length - 1; i >= 0; i--)
            {
                NpcIceBodyLayout.Attachment piece = pieces[i];
                int pieceLayer = piece.Large ? 1 : 0;
                if (pieceLayer != layer) continue;
                int artworkWidth = piece.Large ? largeWidth : smallWidth;
                int artworkHeight = piece.Large ? largeHeight : smallHeight;
                Color[] artwork = piece.Large ? paleLarge : paleSmall;
                BurningBodyFlameVisuals.GetIceGoreTransform(piece.Scale,
                    npcIndex * 23 + piece.Slot * 37, (npcIndex + piece.Slot) % 2 == 0,
                    out float scale, out float rotation, out SpriteEffects effects);
                if (piece.Coherent)
                {
                    rotation = piece.FrozenRotation;
                    effects = piece.FrozenEffects;
                }
                Vector2 center = piece.Position * bodyScale + padding;
                float radius = MathF.Sqrt((float)artworkWidth * artworkWidth + (float)artworkHeight * artworkHeight) * scale * 0.5f;
                int left = Math.Max(0, (int)MathF.Floor(center.X - radius));
                int top = Math.Max(0, (int)MathF.Floor(center.Y - radius));
                int right = Math.Min(width - 1, (int)MathF.Ceiling(center.X + radius));
                int bottom = Math.Min(height - 1, (int)MathF.Ceiling(center.Y + radius));
                float sin = MathF.Sin(rotation), cos = MathF.Cos(rotation);
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    float dx = x + 0.5f - center.X, dy = y + 0.5f - center.Y;
                    float u = (cos * dx + sin * dy) / scale + artworkWidth * 0.5f;
                    float v = (-sin * dx + cos * dy) / scale + artworkHeight * 0.5f;
                    if ((effects & SpriteEffects.FlipHorizontally) != 0) u = artworkWidth - u;
                    if ((effects & SpriteEffects.FlipVertically) != 0) v = artworkHeight - v;
                    int sx = (int)MathF.Floor(u), sy = (int)MathF.Floor(v);
                    if (sx < 0 || sy < 0 || sx >= artworkWidth || sy >= artworkHeight) continue;
                    Color source = artwork[sx + sy * artworkWidth];
                    if (source.A == 0) continue;
                    int index = x + y * width;
                    output[index] = Over(source, output[index]);
                }
            }
            return new Canvas(output, width, height, origin, bodySize);
        }

        private static Color[] PrepareArtwork(Color[] artwork)
        {
            var result = new Color[artwork.Length];
            for (int i = 0; i < result.Length; i++) result[i] = NpcFrozenBodyPalette.RecolorPixel(artwork[i], 0.20f);
            return result;
        }

        private static Color Over(Color source, Color destination)
        {
            int inverseAlpha = 255 - source.A;
            return new Color(Math.Min(255, source.R + (destination.R * inverseAlpha + 127) / 255),
                Math.Min(255, source.G + (destination.G * inverseAlpha + 127) / 255),
                Math.Min(255, source.B + (destination.B * inverseAlpha + 127) / 255),
                Math.Min(255, source.A + (destination.A * inverseAlpha + 127) / 255));
        }

        private static bool TryGetCanvasBounds(NpcIceBodyLayout.Attachment[] pieces,
            int sourceWidth, int sourceHeight, Vector2 bodyScale,
            int largeWidth, int largeHeight, int smallWidth, int smallHeight,
            out int width, out int height, out Vector2 origin, out Vector2 bodySize)
        {
            width = height = 0; origin = bodySize = default;
            if (pieces == null || pieces.Length == 0 || pieces.Length > MaximumPieces
                || sourceWidth <= 0 || sourceHeight <= 0 || largeWidth <= 0 || largeHeight <= 0
                || smallWidth <= 0 || smallHeight <= 0 || !float.IsFinite(bodyScale.X)
                || !float.IsFinite(bodyScale.Y) || bodyScale.X <= 0f || bodyScale.Y <= 0f)
                return false;
            float padding = 1f;
            foreach (NpcIceBodyLayout.Attachment piece in pieces)
            {
                if (!float.IsFinite(piece.Scale) || piece.Scale <= 0f
                    || !float.IsFinite(piece.FrozenRotation)
                    || !float.IsFinite(piece.Position.X) || !float.IsFinite(piece.Position.Y)
                    || piece.Position.X < 0f || piece.Position.X > sourceWidth
                    || piece.Position.Y < 0f || piece.Position.Y > sourceHeight)
                    return false;
                float w = piece.Large ? largeWidth : smallWidth, h = piece.Large ? largeHeight : smallHeight;
                padding = Math.Max(padding, MathF.Sqrt(w * w + h * h) * piece.Scale * 0.5f + 1f);
            }
            padding = MathF.Ceiling(padding);
            bodySize = new Vector2(sourceWidth * bodyScale.X, sourceHeight * bodyScale.Y);
            float fullWidth = MathF.Ceiling(bodySize.X + padding * 2f);
            float fullHeight = MathF.Ceiling(bodySize.Y + padding * 2f);
            if (fullWidth > MaximumCanvasDimension || fullHeight > MaximumCanvasDimension
                || !float.IsFinite(fullWidth) || !float.IsFinite(fullHeight)) return false;
            width = (int)fullWidth; height = (int)fullHeight;
            // Symmetric padding keeps the body center invariant under flips.
            origin = new Vector2(width * 0.5f, height * 0.5f);
            return true;
        }

        internal static void Clear()
        {
            largeSource = smallSource = null;
            largeFootprint = smallFootprint = null;
            artworkFailed = reportedFailure = false;
            frameLayouts = 0;
        }

        internal static void EndFrame()
        {
            frameLayouts = 0;
            FrameSerial++;
        }
    }
}
