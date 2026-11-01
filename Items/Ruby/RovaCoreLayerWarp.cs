using System;
using System.Linq.Expressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    internal static class RovaCoreLayerWarp
    {
        private static Asset<Effect> warpEffect;

        internal static void PrepareAssets()
        {
            warpEffect ??= ModContent.Request<Effect>("SariaMod/Effects/RovaCoreWarp", AssetRequestMode.ImmediateLoad);
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(BatchState).TypeHandle);
        }

        internal static void Draw(SpriteBatch batch, Texture2D texture, Vector2 center,
            RovaCoreLayerAnimation.LayerPose pose, int age, int layer)
            => DrawLayers(batch, texture, center, stackalloc[] { pose }, age, layer);

        internal static void DrawOuterRing(SpriteBatch batch, Texture2D texture, Vector2 center,
            RovaCoreLayerAnimation.LayerPose pose, int age)
            => DrawActiveOuterRing(batch, texture, center, pose, age, age, RovaCoreLayerAnimation.OuterRingExitGrowth);

        // ringAge drives the ring copies, which may run faster than the warp flow.
        internal static void DrawActiveOuterRing(SpriteBatch batch, Texture2D texture, Vector2 center,
            RovaCoreLayerAnimation.LayerPose pose, int age, int ringAge, float exitGrowth)
        {
            var transition = RovaCoreLayerAnimation.GetGrowingOuterRingTransition(ringAge, pose, exitGrowth);
            DrawLayers(batch, texture, center, stackalloc[]
            {
                RovaCoreLayerAnimation.GetOuterRingBackdrop(pose), transition.Outgoing, transition.Incoming
            }, age, 0);
        }

        private static void DrawLayers(SpriteBatch batch, Texture2D texture, Vector2 center,
            ReadOnlySpan<RovaCoreLayerAnimation.LayerPose> poses, int age, int layer)
        {
            Effect effect = (warpEffect ??= ModContent.Request<Effect>(
                "SariaMod/Effects/RovaCoreWarp", AssetRequestMode.ImmediateLoad)).Value;
            BatchState previous = new BatchState(batch);
            batch.End();
            bool drawing = false;
            try
            {
                Viewport viewport = batch.GraphicsDevice.Viewport;
                Matrix projection = new Matrix(2f / viewport.Width, 0, 0, 0,
                    0, -2f / viewport.Height, 0, 0, 0, 0, 1, 0, -1, 1, 0, 1);
                effect.Parameters["MatrixTransform"].SetValue(previous.Transform * projection);
                effect.Parameters["TextureSize"].SetValue(new Vector2(texture.Width, texture.Height));
                effect.Parameters["FlowTime"].SetValue(age * 0.027f + layer * 2.1f);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, previous.Rasterizer, effect, previous.Transform);
                drawing = true;
                // These copies share every shader parameter. Preserve their submission
                // order and blending while flushing the shader batch only once.
                foreach (var pose in poses)
                    if (pose.Opacity > 0f)
                        batch.Draw(texture, center, null, Color.White * pose.Opacity, pose.Rotation,
                            new Vector2(texture.Width, texture.Height) * 0.5f, pose.Scale, SpriteEffects.None, 0f);
            }
            finally
            {
                try { if (drawing) batch.End(); }
                finally { previous.Restore(batch); }
            }
        }

        internal static void Unload() => warpEffect = null;

        internal readonly struct BatchState
        {
            private static Func<SpriteBatch, T> Getter<T>(string field)
            {
                var batch = Expression.Parameter(typeof(SpriteBatch));
                return Expression.Lambda<Func<SpriteBatch, T>>(Expression.Field(batch, field), batch).Compile();
            }

            private static readonly Func<SpriteBatch, SpriteSortMode> ReadSort = Getter<SpriteSortMode>("sortMode");
            private static readonly Func<SpriteBatch, BlendState> ReadBlend = Getter<BlendState>("blendState");
            private static readonly Func<SpriteBatch, SamplerState> ReadSampler = Getter<SamplerState>("samplerState");
            private static readonly Func<SpriteBatch, DepthStencilState> ReadDepth = Getter<DepthStencilState>("depthStencilState");
            private static readonly Func<SpriteBatch, RasterizerState> ReadRasterizer = Getter<RasterizerState>("rasterizerState");
            private static readonly Func<SpriteBatch, Effect> ReadEffect = Getter<Effect>("customEffect");
            private static readonly Func<SpriteBatch, Matrix> ReadTransform = Getter<Matrix>("transformMatrix");
            private readonly SpriteSortMode sort;
            private readonly BlendState blend;
            private readonly SamplerState sampler;
            private readonly DepthStencilState depth;
            private readonly Effect effect;
            internal readonly RasterizerState Rasterizer;
            internal readonly Matrix Transform;

            internal BatchState(SpriteBatch batch)
            {
                sort = ReadSort(batch);
                blend = ReadBlend(batch);
                sampler = ReadSampler(batch);
                depth = ReadDepth(batch);
                Rasterizer = ReadRasterizer(batch);
                effect = ReadEffect(batch);
                Transform = ReadTransform(batch);
            }

            internal void Restore(SpriteBatch batch)
                => batch.Begin(sort, blend, sampler, depth, Rasterizer, effect, Transform);
        }
    }
}
