using System;
using System.Linq.Expressions;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod.Items.Strange
{
    internal static partial class PsychicSpriteBatch
    {
        private const int StreamVertices = 65536, StreamIndices = 262128, VertexStride = 60;
        private static DynamicVertexBuffer streamVertices;
        private static DynamicIndexBuffer streamIndices;
        private static int streamVertexCursor, streamIndexCursor;
        private static bool useStream = true;

        private static class StreamState
        {
            internal static readonly Func<GraphicsDevice, VertexBufferBinding[]> ReadBindings;
            internal static readonly Func<GraphicsDevice, int> ReadCount;
            internal static readonly VertexBufferBinding[][] Saved = CreateSaved();

            static StreamState()
            {
                try
                {
                    ReadBindings = Getter<VertexBufferBinding[]>("vertexBufferBindings");
                    ReadCount = Getter<int>("vertexBufferCount");
                }
                catch (ArgumentException) { ReadBindings = null; ReadCount = null; }
                catch (MemberAccessException) { ReadBindings = null; ReadCount = null; }
            }
            private static Func<GraphicsDevice, T> Getter<T>(string name)
            {
                var device = Expression.Parameter(typeof(GraphicsDevice));
                return Expression.Lambda<Func<GraphicsDevice, T>>(Expression.Field(device, name), device).Compile();
            }
            private static VertexBufferBinding[][] CreateSaved()
            {
                var saved = new VertexBufferBinding[17][];
                for (int i = 0; i < saved.Length; i++) saved[i] = new VertexBufferBinding[i];
                return saved;
            }
        }

        private static bool TryDrawStream(GraphicsDevice device)
        {
            if (!useStream || StreamState.ReadBindings == null) return false;
            int bindingCount = StreamState.ReadCount(device);
            if ((uint)bindingCount >= StreamState.Saved.Length) return false;
            VertexBufferBinding[] source = StreamState.ReadBindings(device);
            if (bindingCount > 0 && (source == null || source.Length < bindingCount)) return false;
            if (streamVertices == null || streamVertices.IsDisposed || streamIndices == null || streamIndices.IsDisposed)
            {
                DisposeStream();
                streamVertices = new DynamicVertexBuffer(device, vertices[0].VertexDeclaration, StreamVertices, BufferUsage.WriteOnly);
                streamIndices = new DynamicIndexBuffer(device, IndexElementSize.SixteenBits, StreamIndices, BufferUsage.WriteOnly);
            }
            VertexBufferBinding[] saved = StreamState.Saved[bindingCount];
            if (bindingCount > 0) Array.Copy(source, saved, bindingCount);
            IndexBuffer priorIndices = device.Indices;
            if (streamVertexCursor + vertexCount > StreamVertices || streamIndexCursor + indexCount > StreamIndices)
                streamVertexCursor = streamIndexCursor = 0;
            SetDataOptions options = streamVertexCursor == 0 ? SetDataOptions.Discard : SetDataOptions.NoOverwrite;
            try
            {
                streamVertices.SetData(streamVertexCursor * VertexStride, vertices, 0, vertexCount, VertexStride, options);
                streamIndices.SetData(streamIndexCursor * sizeof(short), indices, 0, indexCount, options);
                device.SetVertexBuffer(streamVertices); device.Indices = streamIndices;
                device.DrawIndexedPrimitives(PrimitiveType.TriangleList, streamVertexCursor, 0, vertexCount, streamIndexCursor, indexCount / 3);
                streamVertexCursor += vertexCount; streamIndexCursor += indexCount;
            }
            catch
            {
                streamVertexCursor = streamIndexCursor = 0;
                throw;
            }
            finally
            {
                if (bindingCount == 0) device.SetVertexBuffer(null);
                else device.SetVertexBuffers(saved);
                device.Indices = priorIndices;
                Array.Clear(saved, 0, saved.Length);
            }
            return true;
        }

        private static void DisposeStream()
        {
            streamVertices?.Dispose(); streamVertices = null;
            streamIndices?.Dispose(); streamIndices = null;
            streamVertexCursor = streamIndexCursor = 0;
        }
    }
}
