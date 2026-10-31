using System;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        private static readonly short[] indices = new short[65532];
        private static int indexCount;
        private static bool indexed;
        private static bool originalRequiredInBatch;

        private static bool NeedsOriginalShader(PsychicVertex vertex)
        {
            float mask = vertex.Parameters.X;
            return vertex.Blur.X > 0f || (mask != 0f && mask != 3f && mask != 4f);
        }

        private static bool SelectUnblurredShader(bool requiresOriginal)
        {
            // Once a sensitive sprite joins a blend batch, keep that batch on the
            // original shader instead of switching back and forth for nearby lights.
            bool next = indexed && !requiresOriginal && !originalRequiredInBatch;
            if (next == unblurred)
            {
                originalRequiredInBatch |= indexed && requiresOriginal;
                return false;
            }
            Flush();
            unblurred = next;
            originalRequiredInBatch = indexed && requiresOriginal;
            return true;
        }

        internal static void UseIndexedGeometry()
        {
            Flush();
            indexed = true;
        }

        private static void AppendQuad(PsychicVertex a, PsychicVertex b, PsychicVertex c, PsychicVertex d)
        {
            if (!indexed)
            {
                if (vertexCount + 6 > vertices.Length) Flush();
                vertices[vertexCount++] = a; vertices[vertexCount++] = b; vertices[vertexCount++] = c;
                vertices[vertexCount++] = a; vertices[vertexCount++] = c; vertices[vertexCount++] = d;
                return;
            }
            if (vertexCount + 4 > vertices.Length || indexCount + 6 > indices.Length) Flush();
            SelectUnblurredShader(NeedsOriginalShader(a) || NeedsOriginalShader(b) || NeedsOriginalShader(c) || NeedsOriginalShader(d));
            int first = vertexCount;
            vertices[vertexCount++] = a; vertices[vertexCount++] = b;
            vertices[vertexCount++] = c; vertices[vertexCount++] = d;
            AppendIndices(first, first + 1, first + 2, first + 3);
        }

        private static void AppendIndices(int a, int b, int c, int d)
        {
            indices[indexCount++] = (short)a; indices[indexCount++] = (short)b; indices[indexCount++] = (short)c;
            indices[indexCount++] = (short)a; indices[indexCount++] = (short)c; indices[indexCount++] = (short)d;
        }

        private static void AppendStrip(ReadOnlySpan<PsychicVertex> previous, ReadOnlySpan<PsychicVertex> current,
            ref int previousRow)
        {
            int bands = current.Length;
            if (!indexed)
            {
                for (int band = 0; band < bands - 1; band++)
                    AppendQuad(previous[band], current[band], current[band + 1], previous[band + 1]);
                return;
            }
            int needed = previousRow < 0 ? bands * 2 : bands;
            if (vertexCount + needed > vertices.Length || indexCount + (bands - 1) * 6 > indices.Length)
            {
                Flush();
                previousRow = -1;
            }
            if (SelectUnblurredShader(false)) previousRow = -1;
            if (previousRow < 0)
            {
                previousRow = vertexCount;
                previous.CopyTo(vertices.AsSpan(vertexCount)); vertexCount += bands;
            }
            int currentRow = vertexCount;
            current.CopyTo(vertices.AsSpan(vertexCount)); vertexCount += bands;
            for (int band = 0; band < bands - 1; band++)
                AppendIndices(previousRow + band, currentRow + band, currentRow + band + 1, previousRow + band + 1);
            previousRow = currentRow;
        }
    }
}
