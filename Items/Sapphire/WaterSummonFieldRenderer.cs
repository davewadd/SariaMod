using System;
using System.Linq.Expressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent.Liquid;
using Terraria.ModLoader;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonFieldRenderer : ModSystem
    {
        private static Asset<Texture2D> caustics;
        private static Asset<Texture2D> bodyTexture;
        private static Asset<Effect> fieldEffect;
        private static readonly Vector4[] quietSurface = new Vector4[WaterSummonFieldRipples.Capacity];
        private static readonly Vector4[] quietAccents = new Vector4[WaterSummonFieldLights.Capacity];

        public override void Load()
        {
            if (Main.dedServ) return;
            caustics = ModContent.Request<Texture2D>("SariaMod/Items/Sapphire/CausticWater", AssetRequestMode.AsyncLoad);
            bodyTexture = ModContent.Request<Texture2D>("SariaMod/Items/Sapphire/WaterBall", AssetRequestMode.AsyncLoad);
            fieldEffect = ModContent.Request<Effect>("SariaMod/Effects/WaterSummonField", AssetRequestMode.AsyncLoad);
        }

        public override void OnWorldLoad()
        {
            if (Main.dedServ) return;
            WaterSummonStartupDiagnostics.Reset();
            Main.QueueMainThreadAction(() =>
            {
                long started = WaterSummonStartupDiagnostics.Start();
                WarmGraphics(Main.instance.GraphicsDevice, GetFieldEffect(), GetWaterTexture(), GetCausticTexture(), GetBodyTexture());
                WaterSummonPulseRipples.PrepareGraphics();
                WaterSummonStartupDiagnostics.Record("world graphics preparation", started);
            });
        }

        internal static void WarmGraphics(GraphicsDevice device, Effect effect, Texture2D water, Texture2D caustic, Texture2D body)
        {
            RenderTargetBinding[] targets = device.GetRenderTargets();
            Viewport viewport = device.Viewport;
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            SamplerState sampler = device.SamplerStates[0];
            using var target = new RenderTarget2D(device, 64, 64, false, SurfaceFormat.Color, DepthFormat.None);
            using var batch = new SpriteBatch(device);
            try
            {
                device.SetRenderTarget(target);
                device.Clear(Color.Transparent);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, RasterizerState.CullNone);
                DrawSurface(batch, effect, water, caustic, body, new Vector2(32), 28f, 0, false, 1f, null);
                DrawSurface(batch, effect, water, caustic, body, new Vector2(32), 28f, 0, true, 1f, null);
                batch.End();
                device.SetRenderTarget(null);
                // Force deferred driver compilation to finish while the world is loading.
                var pixels = new Color[64 * 64];
                target.GetData(pixels);
                RenderTarget2D mask = WaterSummonWaterRipples.BuildMask(batch, target, Vector2.Zero,
                    new[] { new Vector4(32, 32, 28, 1) });
                mask.GetData(pixels);
                if (Main.waterTarget != null && !Main.waterTarget.IsDisposed)
                    WaterSummonWaterRipples.PrepareMask(Main.waterTarget);
            }
            finally
            {
                device.SetRenderTargets(targets);
                device.Viewport = viewport;
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
                device.SamplerStates[0] = sampler;
            }
        }

        internal static int GetWaterFrame(ulong tick) => (int)(tick / 10 % 16);

        internal static Rectangle GetWaterSource(int frame) => new Rectangle(16, 48 + frame * 80, 16, 16);

        internal static Rectangle GetWaterEdgeSource(int frame) => new Rectangle(16, frame * 80, 16, 16);

        internal static Texture2D GetWaterTexture()
            => WaterSummonFieldTextures.GetWaterTexture(LiquidRenderer.Instance._liquidTextures[0].Value);

        internal static Texture2D GetCausticTexture()
            => (caustics ??= ModContent.Request<Texture2D>("SariaMod/Items/Sapphire/CausticWater", AssetRequestMode.ImmediateLoad)).Value;

        internal static Texture2D GetBodyTexture()
            => (bodyTexture ??= ModContent.Request<Texture2D>("SariaMod/Items/Sapphire/WaterBall", AssetRequestMode.ImmediateLoad)).Value;

        internal static Effect GetFieldEffect()
            => (fieldEffect ??= ModContent.Request<Effect>("SariaMod/Effects/WaterSummonField", AssetRequestMode.ImmediateLoad)).Value;

        internal static void Draw(Projectile field, SpriteBatch batch, Color lightColor, bool foreground)
        {
            if (Main.dedServ || field.scale <= 0f) return;
            float opacity = field.ModProjectile is WaterSummonField waterField && waterField.IsExpiring
                ? waterField.ExpirationVisualOpacity : 1f;
            if (opacity <= 0f) return;
            float radius = WaterSummonPulseVisuals.FieldVisualRadius(WaterBall.HitboxRadius * field.scale);
            Vector2 center = field.Center - Main.screenPosition;
            if (center.X + radius < -32f || center.X - radius > Main.screenWidth + 32f
                || center.Y + radius < -32f || center.Y - radius > Main.screenHeight + 32f) return;

            long started = WaterSummonStartupDiagnostics.StartField();
            DrawSurface(batch, GetFieldEffect(), GetWaterTexture(), GetCausticTexture(), GetBodyTexture(), center, radius,
                Main.GameUpdateCount, foreground, opacity, (field.ModProjectile as WaterSummonField)?.SurfaceRipples, field);
            WaterSummonStartupDiagnostics.FinishField(started);
            WaterSummonDiagnostics.RecordContinuousField(field, foreground);
        }

        internal static void DrawSurface(SpriteBatch batch, Effect effect, Texture2D water, Texture2D caustic, Texture2D body,
            Vector2 center, float radius, ulong tick, bool foreground, float opacity, Vector4[] ripples, Projectile source = null)
        {
            BatchState previous = new BatchState(batch);
            batch.End();
            bool drawing = false;
            try
            {
                Vector4 overlapUv = Vector4.Zero;
                Texture2D overlap = source == null ? null
                    : WaterSummonFieldOverlap.GetMask(batch.GraphicsDevice, source, radius, tick, out overlapUv);
                effect.Parameters["OverlapTexture"].SetValue(overlap ?? water);
                effect.Parameters["OverlapUv"].SetValue(overlapUv);
                effect.Parameters["HasOverlap"].SetValue(overlap == null ? 0f : 1f);
                Viewport viewport = batch.GraphicsDevice.Viewport;
                Matrix projection = new Matrix(2f / viewport.Width, 0, 0, 0,
                    0, -2f / viewport.Height, 0, 0, 0, 0, 1, 0, -1, 1, 0, 1);
                effect.Parameters["MatrixTransform"].SetValue(previous.Transform * projection);
                effect.Parameters["FieldRadius"].SetValue(radius);
                effect.Parameters["FlowTime"].SetValue((float)(tick / 60.0));
                effect.Parameters["Foreground"].SetValue(foreground ? 1f : 0f);
                effect.Parameters["SurfaceRipples"].SetValue(ripples ?? quietSurface);
                WaterSummonField field = source?.ModProjectile as WaterSummonField;
                field?.AccentLights.Prepare(field);
                effect.Parameters["AccentPositions"].SetValue(field?.AccentLights.Positions ?? quietAccents);
                effect.Parameters["AccentColors"].SetValue(field?.AccentLights.Colors ?? quietAccents);
                effect.Parameters["InnerAuroraIntensity"].SetValue(source?.active == true ? field?.AccentLights.CenterIntensity ?? 0f : 0f);
                effect.Parameters["WaterTexture"].SetValue(water);
                effect.Parameters["BodyTexture"].SetValue(body);
                effect.Parameters["BodyFrame"].SetValue((tick % 240) / 60f);
                Rectangle frame = GetWaterSource(GetWaterFrame(tick));
                effect.Parameters["WaterFrame"].SetValue(new Vector4(
                    (frame.X + 1.5f) / water.Width, (frame.Y + 1.5f) / water.Height,
                    13f / water.Width, 13f / water.Height));
                Rectangle edge = GetWaterEdgeSource(GetWaterFrame(tick));
                effect.Parameters["WaterEdgeFrame"].SetValue(new Vector4(
                    (edge.X + 0.5f) / water.Width, (edge.Y + 0.5f) / water.Height,
                    15f / water.Width, 15f / water.Height));
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, previous.Rasterizer, effect, previous.Transform);
                drawing = true;
                batch.Draw(caustic, center, null, Color.White * opacity, 0f,
                    new Vector2(caustic.Width, caustic.Height) * 0.5f,
                    new Vector2(radius * 2f / caustic.Width, radius * 2f / caustic.Height), SpriteEffects.None, 0f);
            }
            finally
            {
                try { if (drawing) batch.End(); }
                finally { previous.Restore(batch); }
            }
        }

        private readonly struct BatchState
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

        public override void Unload()
        {
            caustics = null;
            bodyTexture = null;
            fieldEffect = null;
        }
    }
}
