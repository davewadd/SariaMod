using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.GameContent.Liquid;
using Terraria.GameContent.Shaders;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonWaterRipples : ModSystem
    {
        private const int Segments = 128;
        private static readonly List<Vector4> fields = new();
        private static readonly VertexPositionColor[] vertices = new VertexPositionColor[Segments * 9];
        private static RenderTarget2D waterMask;
        private static BasicEffect maskEffect;
        private static LiquidRenderer liquidRenderer;
        private static bool maskReady;

        public override void Load()
        {
            if (Main.dedServ) return;
            On.Terraria.Graphics.Effects.FilterManager.BeginCapture += BeginCapture;
            IL.Terraria.GameContent.Shaders.WaterShaderData.Apply += PatchWaterMask;
        }

        public override void PostSetupContent() => AttachWaveFilter();

        public override void Unload()
        {
            if (Main.dedServ) return;
            On.Terraria.Graphics.Effects.FilterManager.BeginCapture -= BeginCapture;
            IL.Terraria.GameContent.Shaders.WaterShaderData.Apply -= PatchWaterMask;
            if (liquidRenderer != null) liquidRenderer.WaveFilters -= FilterWaves;
            liquidRenderer = null;
            Release();
        }

        public override void OnWorldUnload() => Release();

        private static void Release()
        {
            maskReady = false;
            fields.Clear();
            RenderTarget2D oldMask = waterMask;
            BasicEffect oldEffect = maskEffect;
            waterMask = null;
            maskEffect = null;
            Main.QueueMainThreadAction(() => { oldMask?.Dispose(); oldEffect?.Dispose(); });
        }

        private static void AttachWaveFilter()
        {
            if (Main.dedServ || ReferenceEquals(liquidRenderer, LiquidRenderer.Instance)) return;
            if (liquidRenderer != null) liquidRenderer.WaveFilters -= FilterWaves;
            liquidRenderer = LiquidRenderer.Instance;
            if (liquidRenderer != null) liquidRenderer.WaveFilters += FilterWaves;
        }

        private static void PatchWaterMask(ILContext il)
        {
            var cursor = new ILCursor(il);
            if (!cursor.TryGotoNext(MoveType.After, instruction => instruction.MatchLdsfld<Main>(nameof(Main.waterTarget))))
                throw new InvalidOperationException("The native water distortion mask was not found.");
            cursor.EmitDelegate<Func<RenderTarget2D, RenderTarget2D>>(SelectWaterMask);
            WaterSummonDiagnostics.RecordRippleHook();
        }

        private static RenderTarget2D SelectWaterMask(RenderTarget2D native)
            => maskReady && waterMask != null && !waterMask.IsDisposed ? waterMask : native;

        private static void CollectFields()
        {
            fields.Clear();
            foreach (Projectile projectile in Main.projectile)
            {
                if (projectile == null || !projectile.active || projectile.scale <= 0f
                    || projectile.ModProjectile is not WaterSummonField field
                    || !ReferenceEquals(field.Projectile, projectile)
                    || (!field.IsExpiring && !field.IsWaterActive)) continue;
                float opacity = field.IsExpiring ? field.ExpirationVisualOpacity : 1f;
                float radius = WaterBall.HitboxRadius * projectile.scale - 5f;
                if (opacity > 0f && radius > 0f)
                    fields.Add(new Vector4(projectile.Center, radius, opacity));
            }
        }

        private static void BeginCapture(On.Terraria.Graphics.Effects.FilterManager.orig_BeginCapture orig,
            FilterManager self, RenderTarget2D screenTarget, Color clearColor)
        {
            if (!ReferenceEquals(self, Filters.Scene))
            {
                orig(self, screenTarget, clearColor);
                return;
            }
            maskReady = false;
            AttachWaveFilter();
            if (!Main.gameMenu && !Main.drawToScreen && Main.WaveQuality > 0
                && Main.waterTarget != null && !Main.waterTarget.IsDisposed)
            {
                PrepareMask(Main.waterTarget);
                CollectFields();
                WaterSummonPulseRipples.AppendMasks(fields);
                if (fields.Count > 0)
                {
                    // RenderWater and sceneWaterPos have both been updated here, and world drawing
                    // has not begun. Never switch render targets inside the screen shader's Apply.
                    BuildMask(Main.spriteBatch, Main.waterTarget, Main.sceneWaterPos, fields);
                    maskReady = true;
                    WaterSummonDiagnostics.RecordRippleMask(fields.Count, waterMask.Width, waterMask.Height);
                }
            }
            orig(self, screenTarget, clearColor);
        }

        internal static void PrepareMask(RenderTarget2D native)
        {
            GraphicsDevice device = native.GraphicsDevice;
            if (waterMask == null || waterMask.IsDisposed || waterMask.IsContentLost
                || waterMask.Width != native.Width || waterMask.Height != native.Height)
            {
                waterMask?.Dispose();
                waterMask = new RenderTarget2D(device, native.Width, native.Height, false,
                    SurfaceFormat.Color, DepthFormat.None);
            }
            maskEffect ??= new BasicEffect(device) { VertexColorEnabled = true };
        }

        internal static RenderTarget2D BuildMask(SpriteBatch batch, RenderTarget2D native,
            Vector2 origin, IReadOnlyList<Vector4> circles)
        {
            PrepareMask(native);
            GraphicsDevice device = native.GraphicsDevice;
            RenderTargetBinding[] targets = device.GetRenderTargets();
            Viewport viewport = device.Viewport;
            BlendState blend = device.BlendState;
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState;
            try
            {
                device.SetRenderTarget(waterMask);
                device.Clear(Color.Transparent);
                batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone);
                batch.Draw(native, Vector2.Zero, Color.White);
                batch.End();
                device.BlendState = BlendState.AlphaBlend;
                device.DepthStencilState = DepthStencilState.None;
                device.RasterizerState = RasterizerState.CullNone;
                maskEffect.Projection = Matrix.CreateOrthographicOffCenter(0, native.Width, native.Height, 0, 0, 1);
                foreach (Vector4 circle in circles)
                {
                    Vector2 center = new Vector2(circle.X, circle.Y) - origin;
                    float radius = circle.Z;
                    if (center.X + radius < 0 || center.Y + radius < 0
                        || center.X - radius > native.Width || center.Y - radius > native.Height) continue;
                    FillCircle(center, radius, circle.W);
                    foreach (EffectPass pass in maskEffect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, Segments * 3);
                    }
                }
            }
            finally
            {
                device.SetRenderTargets(targets);
                device.Viewport = viewport;
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = rasterizer;
            }
            return waterMask;
        }

        private static void FillCircle(Vector2 center, float radius, float opacity)
        {
            float inner = Math.Max(0f, radius - 24f);
            Color color = Color.White * (0.6f * opacity);
            var middle = new VertexPositionColor(new Vector3(center, 0), color);
            for (int i = 0; i < Segments; i++)
            {
                Vector2 a = (MathHelper.TwoPi * i / Segments).ToRotationVector2();
                Vector2 b = (MathHelper.TwoPi * (i + 1) / Segments).ToRotationVector2();
                var innerA = new VertexPositionColor(new Vector3(center + a * inner, 0), color);
                var innerB = new VertexPositionColor(new Vector3(center + b * inner, 0), color);
                var outerA = new VertexPositionColor(new Vector3(center + a * radius, 0), Color.Transparent);
                var outerB = new VertexPositionColor(new Vector3(center + b * radius, 0), Color.Transparent);
                int index = i * 9;
                vertices[index] = middle; vertices[index + 1] = innerA; vertices[index + 2] = innerB;
                vertices[index + 3] = innerA; vertices[index + 4] = outerA; vertices[index + 5] = outerB;
                vertices[index + 6] = innerA; vertices[index + 7] = outerB; vertices[index + 8] = innerB;
            }
        }

        private static void FilterWaves(Color[] mask, Rectangle area)
        {
            if (Main.WaveQuality < 3) return;
            CollectFields();
            foreach (Vector4 field in fields)
            {
                Vector2 center = new Vector2(field.X, field.Y);
                int left = Math.Max(area.Left, (int)MathF.Floor((center.X - field.Z) / 16f));
                int right = Math.Min(area.Right - 1, (int)MathF.Floor((center.X + field.Z) / 16f));
                int top = Math.Max(area.Top, (int)MathF.Floor((center.Y - field.Z) / 16f));
                int bottom = Math.Min(area.Bottom - 1, (int)MathF.Floor((center.Y + field.Z) / 16f));
                for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                {
                    float depth = field.Z - Vector2.Distance(center, new Vector2(x * 16 + 8, y * 16 + 8));
                    float coverage = MathHelper.Clamp(depth / 24f, 0f, 1f) * field.W;
                    // Terraria's wave mask is column-major. Transparent means water viscosity;
                    // the field also covers solid tiles, which would otherwise stop its waves.
                    int index = (x - area.X) * area.Height + y - area.Y;
                    mask[index] = Color.Lerp(mask[index], Color.Transparent, coverage);
                }
            }
        }

        internal static void QueueRipple(Vector2 point, Vector2 normal, float width, float strength)
        {
            if (Main.dedServ || Main.drawToScreen || Main.WaveQuality < 2) return;
            if (Filters.Scene["WaterDistortion"]?.GetShader() is WaterShaderData shader)
                shader.QueueRipple(point - normal * 8f, MathHelper.Clamp(strength, 0.1f, 1f),
                    new Vector2(MathHelper.Clamp(width, 16f, 96f), 12f), RippleShape.Circle, normal.ToRotation());
        }
    }
}
