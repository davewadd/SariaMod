using System;
using Microsoft.Xna.Framework;

namespace SariaMod.TileGlow
{
    internal static class IceObjectFrostMath
    {
        // How far inside its frame, in texels, a quad drawn straight to the screen reads a
        // tile sheet or atlas (the fire, buried tile, psychic and frost quads). Zoomed in on
        // a view an odd number of pixels tall, the zoom shifts the screen by half a pixel,
        // so samples land exactly on frame edges and rounding read the transparent gap
        // between frames: one dark line per tile row (the user's screenshot, 2026-12-16).
        // Point sampling reads the same texels everywhere else.
        internal const float SheetInset = 1f / 64f;

        internal static float EncodeDepth(float depth) => depth == 0f ? -2f : -depth;
        internal static float DecodeDepth(float depth) => depth == -2f ? 0f : -depth;

        // Matches installed FNA PrepRenderState, including its 0..1 Z range.
        internal static Matrix Projection(Matrix transform, int width, int height) => transform * new Matrix(
            (float)(2.0 / width), 0, 0, 0,
            0, (float)(-2.0 / height), 0, 0,
            0, 0, 1, 0,
            -1, 1, 0, 1);

        internal static bool Native2D(Matrix m) => m.M13 == 0 && m.M14 == 0
            && m.M23 == 0 && m.M24 == 0 && m.M31 == 0 && m.M32 == 0
            && m.M33 == 1 && m.M34 == 0 && m.M43 == 0 && m.M44 == 1;

        // CPU counterpart used for compositing regressions against the shader.
        internal static Vector4 Shade(Vector4 source, Vector4 color, bool frost) =>
            ShadeAt(source, color, frost, Vector2.Zero);

        private static float Fraction(float value) => value - MathF.Floor(value);

        internal static Vector2 TextureCoordinates(Vector2 uv, Vector2 positionDx, Vector2 positionDy,
            Vector2 uvDx, Vector2 uvDy)
        {
            float determinant = positionDx.X * positionDy.Y - positionDx.Y * positionDy.X;
            float inverse = (determinant < 0f ? -1f : 1f) / Math.Max(Math.Abs(determinant), 0.000001f);
            Vector2 perX = (uvDx * positionDy.Y - uvDy * positionDx.Y) * inverse;
            Vector2 perY = (uvDy * positionDx.X - uvDx * positionDy.X) * inverse;
            Vector2 squares = perX * perX + perY * perY;
            return uv * new Vector2(1f / MathF.Sqrt(Math.Max(squares.X, 0.000000000001f)),
                1f / MathF.Sqrt(Math.Max(squares.Y, 0.000000000001f)));
        }

        internal static Vector4 ShadeAt(Vector4 source, Vector4 color, bool frost, Vector2 texturePosition)
        {
            if (!frost) return source * color;
            Vector2 p = new Vector2(MathF.Floor(texturePosition.X * 0.5f), MathF.Floor(texturePosition.Y * 0.5f));
            float grain = Fraction(Fraction(Vector2.Dot(p, new Vector2(0.06711056f, 0.00583715f))) * 52.9829189f);
            bool facet = Fraction((p.X + p.Y * 2f) / 16f) < 0.0625f
                && Fraction((MathF.Floor(p.X / 8f) + MathF.Floor(p.Y / 8f)) / 2f) < 0.5f;
            bool branch = Fraction((p.X * 2f - p.Y) / 16f) < 0.0625f
                && Fraction((p.X + p.Y) / 8f) < 0.375f;
            float luminance = source.X * 0.2126f + source.Y * 0.7152f + source.Z * 0.0722f;
            float relief = MathHelper.Clamp(luminance / Math.Max(source.W, 0.001f), 0f, 1f);
            Vector3 ice = facet || branch ? new Vector3(0.88f, 0.96f, 1f)
                : new Vector3(0.23f, 0.49f, 0.77f) + new Vector3(0.43f, 0.34f, 0.20f) * relief
                    + new Vector3(0.08f, 0.05f, 0.025f) * (grain - 0.5f);
            float coverage = facet || branch ? 0.96f : 0.64f + grain * 0.20f;
            Vector3 emission = Vector3.Max(new Vector3(source.X, source.Y, source.Z) - new Vector3(source.W), Vector3.Zero)
                * new Vector3(0.45f, 0.75f, 1f);
            return new Vector4(ice * source.W * coverage + emission, source.W * coverage) * color;
        }
    }
}
