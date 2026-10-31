using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    internal static class RovaBeamHeatWarp
    {
        private static Asset<Effect> warpEffect;
        private const float CombinedWidth = 2.65f * 1.25f;
        private static readonly string[] ShimmerParameters = { "Shimmer0", "Shimmer1", "Shimmer2", "Shimmer3" };

        internal static void PrepareAssets()
            => warpEffect ??= ModContent.Request<Effect>("SariaMod/Effects/RovaBeamHeatWarp", AssetRequestMode.ImmediateLoad);

        internal static void DrawBody(int index, Vector2 origin, float angle, float from, float to,
            float widthScale, float alpha, float heatAlpha, float outerAlpha, int age, int flowAge, int identity)
        {
            if (to <= from || alpha + heatAlpha + outerAlpha <= 0f || widthScale <= 0f) return;
            Texture2D texture = RovaBeamSpriteVisual.BodyTexture(index);
            Vector2 direction = angle.ToRotationVector2();
            Effect effect = (warpEffect ??= ModContent.Request<Effect>(
                "SariaMod/Effects/RovaBeamHeatWarp", AssetRequestMode.ImmediateLoad)).Value;
            SpriteBatch batch = Main.spriteBatch;
            var previous = new RovaCoreLayerWarp.BatchState(batch);
            batch.End();
            bool drawing = false;
            try
            {
                Viewport viewport = batch.GraphicsDevice.Viewport;
                Matrix projection = new Matrix(2f / viewport.Width, 0, 0, 0,
                    0, -2f / viewport.Height, 0, 0, 0, 0, 1, 0, -1, 1, 0, 1);
                effect.Parameters["MatrixTransform"].SetValue(previous.Transform * projection);
                effect.Parameters["BeamOrigin"].SetValue(origin - Main.screenPosition);
                effect.Parameters["BeamDirection"].SetValue(direction);
                effect.Parameters["FlowTime"].SetValue(flowAge * 0.06f + (identity & 255) * 0.7f);
                effect.Parameters["TextureSize"].SetValue(texture.Size());
                effect.Parameters["BodyWidth"].SetValue(texture.Width * widthScale);
                effect.Parameters["BodyEnd"].SetValue(to);
                effect.Parameters["FadeConnector"].SetValue(index == 1 ? 1f : 0f);
                effect.Parameters["Opacities"].SetValue(new Vector3(alpha, heatAlpha, outerAlpha));
                ulong seed = (ulong)(age / 6) ^ (uint)identity ^ (uint)(6 * 397);
                Vector2 across = new Vector2(direction.Y, -direction.X);
                for (int copy = 0; copy < 4; copy++)
                {
                    Vector2 offset = new Vector2(Utils.RandomInt(ref seed, -10, 11) * 0.12f,
                        Utils.RandomInt(ref seed, -12, 5) * 0.15f);
                    effect.Parameters[ShimmerParameters[copy]].SetValue(new Vector2(Vector2.Dot(offset, direction), Vector2.Dot(offset, across)));
                }
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, previous.Rasterizer, effect, previous.Transform);
                drawing = true;
                batch.Draw(texture, origin + direction * from - Main.screenPosition, null, Color.White,
                    angle - MathHelper.PiOver2, new Vector2(texture.Width * 0.5f, 0f),
                    new Vector2(widthScale * CombinedWidth, (to - from) / texture.Height), SpriteEffects.None, 0f);
            }
            finally
            {
                try { if (drawing) batch.End(); }
                finally { previous.Restore(batch); }
            }
        }

        internal static void Unload() => warpEffect = null;
    }
}
