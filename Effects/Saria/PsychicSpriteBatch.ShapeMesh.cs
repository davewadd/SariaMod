using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    // Large sprites drawn as a ring or disc shaped mesh instead of a square
    // (permanent since 2026-10-31; tested behind DEBUG first).
    // The graphics card runs the pixel shader for every pixel a triangle
    // covers, even where the texture is empty and the result is "add nothing".
    // Many psychic textures are rings or discs, so a square wastes a quarter to
    // half of its pixels, and the barrier eruption ripple (mask 4) only shows
    // in a moving ring of its square. The mesh covers only the pixels that can
    // change: everything it leaves out had exactly zero output, so the picture
    // is identical. Each mesh vertex carries the same texture position the
    // square would give that spot, so every covered pixel gets the same value.
    internal static partial class PsychicSpriteBatch
    {
        private const int ShapeSegments = 32;
        private const float ShapeMinimumPixels = 160f, ShapeMaximumShare = .8f;
        private static readonly float shapeOuterScale = 1f / MathF.Cos(MathHelper.Pi / ShapeSegments);
        private static readonly Vector2[] shapeDirections = CreateShapeDirections();
        // Radii of each texture's visible (alpha > 0) texels around the texture
        // centre, in texture units (0..1 across), widened by the bilinear
        // filter's reach. Zero outer radius: no mesh for that texture.
        private static readonly float[] contentInner = new float[26];
        private static readonly float[] contentOuter = new float[26];

        private static Vector2[] CreateShapeDirections()
        {
            var result = new Vector2[ShapeSegments];
            for (int i = 0; i < ShapeSegments; i++)
                result[i] = (MathHelper.TwoPi * i / ShapeSegments).ToRotationVector2();
            return result;
        }

        // How far a cropped sprite (crop: true) reaches from its centre at scale 1,
        // in pixels, at any rotation. Used by the barrier glow layer to size its cells.
        internal static float CroppedRadius(int texture)
        {
            Vector4 crop = artworkBounds[texture];
            float x = Math.Max(.5f - crop.X, crop.Z - .5f), y = Math.Max(.5f - crop.Y, crop.W - .5f);
            return MathF.Sqrt(x * x + y * y) * dimensions[texture].X;
        }

        // Once, after the atlas is built.
        private static void MeasureContentRadii(Color[] data)
        {
            Array.Clear(contentInner, 0, contentInner.Length);
            Array.Clear(contentOuter, 0, contentOuter.Length);
            for (int id = 1; id < dimensions.Length; id++)
            {
                int width = (int)dimensions[id].X, height = (int)dimensions[id].Y;
                if (width <= 0 || width != height) continue;
                int x0 = (int)MathF.Round(bounds[id].X * AtlasWidth), y0 = (int)MathF.Round(bounds[id].Y * AtlasHeight);
                float nearest = float.MaxValue, farthest = -1f;
                bool edge = false;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        if (data[(y0 + y) * AtlasWidth + x0 + x].A == 0) continue;
                        float dx = (x + .5f) / width - .5f, dy = (y + .5f) / height - .5f;
                        float distance = MathF.Sqrt(dx * dx + dy * dy);
                        nearest = Math.Min(nearest, distance); farthest = Math.Max(farthest, distance);
                        edge |= x == 0 || y == 0 || x == width - 1 || y == height - 1;
                    }
                // Texture edges that are not empty repeat outside the square
                // (clamped sampling), so those textures keep their square.
                if (farthest < 0f || edge) continue;
                float reach = 1.5f / width; // bilinear filtering reaches one texel (diagonal), plus a margin
                contentOuter[id] = Math.Min(.5f, farthest + reach);
                contentInner[id] = Math.Max(0f, nearest - reach);
            }
        }

        // Called from Quad for a sprite that is not blurred and has no mask, or the
        // eruption mask. False: draw the usual square.
        private static bool TryAppendShapeMesh(int texture, Vector2 center, Vector2 extent, float cosine, float sine,
            Color color, Vector4 parameters, int mask, float parameter, float squareArea)
        {
            if (!indexed) return false;
            float outer = contentOuter[texture], inner = contentInner[texture];
            if (outer <= 0f) return false;
            float zoom = MathF.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12);
            float pixelsAcross = Math.Min(Math.Abs(extent.X), Math.Abs(extent.Y)) * zoom;
            if (pixelsAcross < ShapeMinimumPixels) return false;
            if (mask == 4)
            {
                // The eruption ripple (PsychicSprites.fx, Parameters.x > 3.5) is zero
                // outside |p| in [R - 0.397 - aa, R + 0.132 + aa], with
                // p = (texture position - 0.5) * 88 / 27, R = lerp(0.06, 1.28, phase),
                // 0.077 the most its bend moves the ring, and aa its edge softening
                // (at most 0.2 plus about 1.3 pixels, including the bend's steps).
                float pixelsPerUnit = pixelsAcross * 27f / 88f;
                float margin = .21f + 2.5f / Math.Max(1f, pixelsPerUnit);
                float ring = MathHelper.Lerp(.06f, 1.28f, parameter);
                outer = Math.Min(outer, (ring + .132f + margin) * (27f / 88f));
                inner = Math.Max(inner, (ring - .397f - margin) * (27f / 88f));
                if (outer <= inner) return true; // nothing visible this frame
            }
            // Not worth extra vertices unless it saves a real share of the square
            // (squareArea: the square's size in texture units, smaller when cropped).
            float share = MathHelper.Pi * (outer * outer * shapeOuterScale * shapeOuterScale - inner * inner);
            if (share > ShapeMaximumShare * squareArea) return false;

            bool disc = inner <= 0f;
            int vertexNeed = disc ? ShapeSegments + 1 : ShapeSegments * 2;
            int indexNeed = ShapeSegments * (disc ? 3 : 6);
            if (vertexCount + vertexNeed > vertices.Length || indexCount + indexNeed > indices.Length) Flush();
            SelectUnblurredShader(false);
            int first = vertexCount;
            float outerRadius = outer * shapeOuterScale;
            if (disc) vertices[vertexCount++] = ShapeVertex(new Vector2(.5f), center, extent, cosine, sine, color, texture, parameters);
            for (int i = 0; i < ShapeSegments; i++)
            {
                Vector2 direction = shapeDirections[i];
                vertices[vertexCount++] = ShapeVertex(new Vector2(.5f) + direction * outerRadius, center, extent, cosine, sine, color, texture, parameters);
                if (!disc)
                    vertices[vertexCount++] = ShapeVertex(new Vector2(.5f) + direction * inner, center, extent, cosine, sine, color, texture, parameters);
            }
            for (int i = 0; i < ShapeSegments; i++)
            {
                int next = (i + 1) % ShapeSegments;
                if (disc)
                {
                    indices[indexCount++] = (short)first;
                    indices[indexCount++] = (short)(first + 1 + i);
                    indices[indexCount++] = (short)(first + 1 + next);
                }
                else
                {
                    int outerA = first + i * 2, innerA = outerA + 1, outerB = first + next * 2, innerB = outerB + 1;
                    AppendIndices(outerA, outerB, innerB, innerA);
                }
            }
            return true;
        }

        // Same position and texture mapping as Quad's corners.
        private static PsychicVertex ShapeVertex(Vector2 local, Vector2 center, Vector2 extent, float cosine, float sine,
            Color color, int texture, Vector4 parameters)
        {
            Vector2 p = (local - new Vector2(.5f)) * extent;
            return new PsychicVertex
            {
                Position = center + new Vector2(p.X * cosine - p.Y * sine, p.X * sine + p.Y * cosine),
                Color = color, Local = local, Bounds = bounds[texture], Parameters = parameters, Blur = Vector2.Zero
            };
        }
    }
}
