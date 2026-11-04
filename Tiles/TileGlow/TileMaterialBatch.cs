using System;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.Graphics;
using Terraria.ModLoader;
using Terraria;

namespace SariaMod.TileGlow
{
    public sealed class TileMaterialBatch : ModSystem
    {
        private delegate void QueueQuad(TileBatch batch, Texture2D texture, Vector4 destination, Rectangle source, VertexColors colors, float z);
        private static QueueQuad queue;
        private static bool initialized;

        private static void Initialize()
        {
            if (initialized) return;
            initialized = true;
            try
            {
                var batch = Expression.Parameter(typeof(TileBatch));
                var texture = Expression.Parameter(typeof(Texture2D));
                var destination = Expression.Parameter(typeof(Vector4));
                var source = Expression.Parameter(typeof(Rectangle));
                var colors = Expression.Parameter(typeof(VertexColors));
                var z = Expression.Parameter(typeof(float));
                var groups = Expression.Field(batch, "_batchDrawGroups");
                var current = Expression.Property(groups, "Item", Expression.Field(batch, "_lastBatchDrawGroupIndex"));
                if (current.Type.IsValueType) return;
                var group = Expression.Variable(current.Type);
                var count = Expression.Field(group, "SpriteCount");
                var update = typeof(TileBatch).GetMethod("UpdateCurrentBatchDraw", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new[] { typeof(Texture2D) }, null);
                var fill = typeof(TileMaterialBatch).GetMethod(nameof(FillQuad), BindingFlags.Static | BindingFlags.NonPublic);
                queue = Expression.Lambda<QueueQuad>(Expression.Block(new[] { group },
                    Expression.Call(batch, update, texture),
                    Expression.Assign(group, current),
                    Expression.Call(fill, Expression.Field(group, "VertexArray"), Expression.Multiply(count, Expression.Constant(4)),
                        texture, destination, source, colors, z),
                    Expression.PostIncrementAssign(count), Expression.Empty()), batch, texture, destination, source, colors, z).Compile();
            }
            catch (ArgumentException) { queue = null; }
            catch (MemberAccessException) { queue = null; }
        }

        internal static void Draw(TileBatch batch, Texture2D texture, Vector4 destination, Rectangle source, VertexColors colors)
        {
            Initialize();
            if (queue == null) { batch.Draw(texture, destination, source, colors); return; }
            queue(batch, texture, destination, source, colors, 0f);
        }

        internal static bool CanDrawTagged { get { Initialize(); return queue != null; } }

        // One color quad with a shader tag in its depth. Check CanDrawTagged first:
        // the native fallback has no way to carry the tag.
        internal static void DrawTagged(TileBatch batch, Texture2D texture, Vector4 destination, Rectangle source, Color color, float tag)
            => queue(batch, texture, destination, source, new VertexColors(color), tag);

        private static void FillQuad(VertexPositionColorTexture[] vertices, int index, Texture2D texture,
            Vector4 destination, Rectangle source, VertexColors colors, float z)
        {
            // Same corner order and float divisions as native TileBatch.QueueSprite.
            // Native UpdateCurrentBatchDraw still owns texture groups and capacity.
            float left = source.X / (float)texture.Width, top = source.Y / (float)texture.Height;
            float right = ((float)source.X + source.Width) / texture.Width;
            float bottom = ((float)source.Y + source.Height) / texture.Height;
            float x = destination.X, y = destination.Y, farX = x + destination.Z, farY = y + destination.W;
            vertices[index] = new VertexPositionColorTexture(new Vector3(x, y, z), colors.TopLeftColor, new Vector2(left, top));
            vertices[index + 1] = new VertexPositionColorTexture(new Vector3(farX, y, z), colors.TopRightColor, new Vector2(right, top));
            vertices[index + 2] = new VertexPositionColorTexture(new Vector3(x, farY, z), colors.BottomLeftColor, new Vector2(left, bottom));
            vertices[index + 3] = new VertexPositionColorTexture(new Vector3(farX, farY, z), colors.BottomRightColor, new Vector2(right, bottom));
        }

        public override void Unload() { queue = null; initialized = false; }
        public override void PostSetupContent() { if (!Main.dedServ) Initialize(); }
    }
}
