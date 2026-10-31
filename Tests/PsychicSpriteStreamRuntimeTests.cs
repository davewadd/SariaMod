using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using Mono.Cecil.Cil;

internal static partial class PsychicFieldRuntimeTests
{
    private static void FieldStreamRules(GraphicsDevice device, RenderTarget2D target, Type atlas)
    {
        var flush = (Action)atlas.GetMethod("Flush", All).CreateDelegate(typeof(Action));
        var dispose = (Action)atlas.GetMethod("DisposeStream", All).CreateDelegate(typeof(Action));
        FieldInfo vertexCursor = atlas.GetField("streamVertexCursor", All), indexCursor = atlas.GetField("streamIndexCursor", All);
        FieldInfo vertexBuffer = atlas.GetField("streamVertices", All), indexBuffer = atlas.GetField("streamIndices", All);
        int maxVertices = (int)atlas.GetField("StreamVertices", All).GetRawConstantValue();
        int maxIndices = (int)atlas.GetField("StreamIndices", All).GetRawConstantValue();
        var nativeBindings = typeof(GraphicsDevice).GetField("vertexBufferBindings", All);
        var nativeCount = typeof(GraphicsDevice).GetField("vertexBufferCount", All);
        var expected = new Color[target.Width * target.Height]; var actual = new Color[expected.Length];
        Color background = new(35, 53, 77);
        void Queue(int variant = 0)
        {
            Call(atlas, null, "Begin", Vector2.Zero, 1f, 1f);
            Call(atlas, null, "SetTransform", Matrix.Identity);
            Call(atlas, null, "UseIndexedGeometry");
            int sprites = variant == 2 ? 2 : 1;
            for (int i = 0; i < sprites; i++)
                Call(atlas, null, "Sprite", 4, new Vector2(400 + variant * 350 + i * 250, 400 + i * 150),
                    4f, variant == 0 ? Color.HotPink : variant == 1 ? Color.Red : i == 0 ? Color.Cyan : Color.Lime,
                    .7f, .3f, 1f, 0f, 0f, 0, 0f, false, false);
        }
        void CheckBindings(VertexBufferBinding[] bindings, IndexBuffer indices)
        {
            Check((int)nativeCount.GetValue(device) == bindings.Length, "stream restores native binding count");
            var restored = (VertexBufferBinding[])nativeBindings.GetValue(device);
            for (int i = 0; i < bindings.Length; i++)
                Check(restored[i].VertexBuffer == bindings[i].VertexBuffer
                    && restored[i].VertexOffset == bindings[i].VertexOffset
                    && restored[i].InstanceFrequency == bindings[i].InstanceFrequency,
                    "stream restores exact buffer, offset and instance frequency " + i);
            Check(device.Indices == indices, "stream restores caller's resident index buffer");
        }
        using var sentinelVertices = new VertexBuffer(device, typeof(VertexPositionColor), 8, BufferUsage.WriteOnly);
        using var sentinelIndices = new IndexBuffer(device, IndexElementSize.SixteenBits, 6, BufferUsage.WriteOnly);
        using var extra = new VertexBuffer(device, typeof(VertexTextureOnly), 8, BufferUsage.WriteOnly);
        using var basic = new BasicEffect(device) { VertexColorEnabled = true,
            Projection = Matrix.CreateOrthographicOffCenter(0, target.Width, target.Height, 0, 0, 1) };
        var resident = new VertexPositionColor[8];
        resident[3] = new(new Vector3(50, 50, 0), Color.Red);
        resident[4] = new(new Vector3(240, 50, 0), Color.Lime);
        resident[5] = new(new Vector3(50, 240, 0), Color.Blue);
        sentinelVertices.SetData(resident); sentinelIndices.SetData(new short[] { 0, 0, 0, 0, 1, 2 });
        var bindings = new[] {
            Array.Empty<VertexBufferBinding>(),
            new[] { new VertexBufferBinding(sentinelVertices, 2, 0) },
            new[] { new VertexBufferBinding(sentinelVertices, 2, 0), new VertexBufferBinding(extra, 1, 3) }
        };
        void Bind(VertexBufferBinding[] list)
        {
            if (list.Length == 0) device.SetVertexBuffer(null); else device.SetVertexBuffers(list);
            device.Indices = sentinelIndices;
        }
        void Sentinel()
        {
            device.BlendState = BlendState.Opaque; device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            basic.CurrentTechnique.Passes[0].Apply();
            device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 1, 0, 3, 3, 1);
        }
        try
        {
            atlas.GetField("useStream", All).SetValue(null, true);
            foreach (var list in bindings)
            {
                device.SetRenderTarget(target); device.Clear(background); Bind(list); Queue(); flush();
                CheckBindings(list, sentinelIndices);
                device.SetRenderTarget(null); target.GetData(actual);
                Check(actual.Any(p => p != background), "stream really draws with " + list.Length + " prior bindings");
            }
            foreach (bool runStream in new[] { false, true })
            {
                device.SetRenderTarget(target); device.Clear(background); Bind(bindings[1]);
                if (runStream) { Queue(); flush(); device.Clear(background); }
                Sentinel(); device.SetRenderTarget(null); target.GetData(runStream ? actual : expected);
            }
            Check(expected.Any(p => p != background) && expected.SequenceEqual(actual),
                "resident indexed sentinel draws identical pixels after stream without rebinding");
            foreach (bool runStream in new[] { false, true })
            {
                atlas.GetField("useStream", All).SetValue(null, runStream);
                device.SetRenderTarget(target); device.Clear(background); Queue(); flush();
                device.SetRenderTarget(null); target.GetData(runStream ? actual : expected);
            }
            Check(expected.SequenceEqual(actual), "stream and original indexed submission have exact pixels");
            var appendReference = new Color[expected.Length];
            foreach (bool runStream in new[] { false, true })
            {
                dispose(); atlas.GetField("useStream", All).SetValue(null, runStream);
                device.SetRenderTarget(target); device.Clear(background);
                Queue(1); flush(); Queue(2); flush();
                if (runStream)
                    Check((int)vertexCursor.GetValue(null) == 12 && (int)indexCursor.GetValue(null) == 18,
                        "Begin retains append offsets across unequal consecutive submissions");
                device.SetRenderTarget(null); target.GetData(runStream ? actual : appendReference);
            }
            Check(appendReference.Any(pixel => pixel != background) && appendReference.SequenceEqual(actual),
                "different consecutive NoOverwrite uploads preserve all three sprites without intervening readback");
            foreach (bool overflowVertices in new[] { true, false })
            {
                device.SetRenderTarget(target); device.Clear(background); Queue();
                int count = (int)atlas.GetField("vertexCount", All).GetValue(null);
                int indices = (int)atlas.GetField("indexCount", All).GetValue(null);
                vertexCursor.SetValue(null, overflowVertices ? maxVertices - count + 1 : 100);
                indexCursor.SetValue(null, overflowVertices ? 100 : maxIndices - indices + 1);
                flush(); device.SetRenderTarget(null); target.GetData(actual);
                Check((int)vertexCursor.GetValue(null) == count && (int)indexCursor.GetValue(null) == indices,
                    "either exhausted stream wraps both buffers together");
                Check(expected.SequenceEqual(actual), "wrapped upload retains exact pixels");
            }
            foreach (bool fillVertices in new[] { true, false })
            {
                device.SetRenderTarget(target); device.Clear(background); Queue();
                int count = (int)atlas.GetField("vertexCount", All).GetValue(null);
                int indices = (int)atlas.GetField("indexCount", All).GetValue(null);
                vertexCursor.SetValue(null, fillVertices ? maxVertices - count : 100);
                indexCursor.SetValue(null, fillVertices ? 100 : maxIndices - indices);
                flush();
                Check((int)vertexCursor.GetValue(null) == (fillVertices ? maxVertices : 100 + count)
                    && (int)indexCursor.GetValue(null) == (fillVertices ? 100 + indices : maxIndices),
                    "an exact fit uses the remaining buffer capacity before wrapping");
                device.SetRenderTarget(null); target.GetData(actual);
                Check(expected.SequenceEqual(actual), "exact-fit upload retains exact pixels");
                device.SetRenderTarget(target); device.Clear(background); Queue(); flush();
                Check((int)vertexCursor.GetValue(null) == count && (int)indexCursor.GetValue(null) == indices,
                    "submission after exact fit wraps both buffers");
                device.SetRenderTarget(null); target.GetData(actual);
                Check(expected.SequenceEqual(actual), "post-exact-fit wrap retains exact pixels");
            }
            foreach (bool releaseVertices in new[] { true, false })
            {
                var oldVertices = (DynamicVertexBuffer)vertexBuffer.GetValue(null);
                var oldIndices = (DynamicIndexBuffer)indexBuffer.GetValue(null);
                if (releaseVertices) oldVertices.Dispose(); else oldIndices.Dispose();
                device.SetRenderTarget(target); device.Clear(background); Bind(bindings[2]); Queue(); flush();
                CheckBindings(bindings[2], sentinelIndices); device.SetRenderTarget(null); target.GetData(actual);
                Check(oldVertices.IsDisposed && oldIndices.IsDisposed
                    && vertexBuffer.GetValue(null) != oldVertices && indexBuffer.GetValue(null) != oldIndices,
                    "a disposed stream buffer recreates the pair and releases its companion");
                Check(expected.SequenceEqual(actual), "recreated stream draws exact pixels");
            }
            device.SetRenderTarget(target); Bind(bindings[2]); Queue();
            bool reachedFailure = false;
            using var failure = new ILHook(atlas.GetMethod("TryDrawStream", All), il =>
            {
                var cursor = new ILCursor(il);
                Check(cursor.TryGotoNext(MoveType.Before, instruction => instruction.OpCode == OpCodes.Callvirt
                    && instruction.Operand is Mono.Cecil.MethodReference method && method.Name == "DrawIndexedPrimitives"),
                    "failure fixture finds draw after both uploads and bindings");
                cursor.EmitDelegate<Action>(() => { reachedFailure = true; throw new InvalidOperationException("stream fixture draw failure"); });
            });
            try
            {
                bool failed = false;
                try { flush(); } catch (InvalidOperationException e) when (e.Message == "stream fixture draw failure") { failed = true; }
                Console.WriteLine($"Stream injected failure: reached={reachedFailure}, caught={failed}, vertexOffset={vertexCursor.GetValue(null)}, indexOffset={indexCursor.GetValue(null)}");
                Check(reachedFailure && failed, "failure fixture reaches native draw after stream binding and uploads");
                CheckBindings(bindings[2], sentinelIndices);
                Check((int)vertexCursor.GetValue(null) == 0 && (int)indexCursor.GetValue(null) == 0,
                    "failed submission forces next upload to discard potentially submitted data");
            }
            finally { failure.Dispose(); device.SetRenderTarget(null); }
            device.SetRenderTarget(target); device.Clear(background); Queue(); flush();
            device.SetRenderTarget(null); target.GetData(actual);
            Check(expected.SequenceEqual(actual), "recovery after failed draw retains exact pixels");
            dispose();
            Check(vertexBuffer.GetValue(null) == null && indexBuffer.GetValue(null) == null
                && (int)vertexCursor.GetValue(null) == 0 && (int)indexCursor.GetValue(null) == 0,
                "stream cleanup releases both buffers and resets offsets");
            Console.WriteLine("Stream state: zero/one/two bindings, indexed sentinel, both wraps, both disposed buffers, failed draw and recovery verified.");
        }
        finally
        {
            device.SetRenderTarget(null); device.SetVertexBuffer(null); device.Indices = null;
            dispose(); atlas.GetField("useStream", All).SetValue(null, true);
        }
    }

    private struct VertexTextureOnly : IVertexType
    {
        public Vector2 TexCoord;
        public VertexDeclaration VertexDeclaration => Declaration;
        private static readonly VertexDeclaration Declaration = new(new VertexElement(0,
            VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));
    }
}
