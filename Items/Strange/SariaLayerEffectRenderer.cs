using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Describes an animated texture that can be clipped to Saria's silhouette.
    /// </summary>
    public sealed class SariaLayerEffectDefinition
    {
        public string TexturePath { get; init; }
        public int FrameCount { get; init; } = 1;
        public int TicksPerFrame { get; init; } = 1;
        public Color Tint { get; init; } = Color.White;
        public float Opacity { get; init; } = 1f;
        public float TextureScale { get; init; } = 1f;
        public bool FlipWithSaria { get; init; } = true;
        public bool PointSample { get; init; } = true;

        public Texture2D GetTexture()
        {
            if (string.IsNullOrWhiteSpace(TexturePath))
                return null;

            return ModContent.Request<Texture2D>(TexturePath, AssetRequestMode.ImmediateLoad).Value;
        }

        public Rectangle GetFrame(Texture2D texture, ulong animationTick)
        {
            if (texture == null || FrameCount <= 0)
                return Rectangle.Empty;

            int frameHeight = texture.Height / FrameCount;
            int frame = TicksPerFrame <= 0
                ? 0
                : (int)(animationTick / (ulong)TicksPerFrame) % FrameCount;

            return new Rectangle(0, frame * frameHeight, texture.Width, frameHeight);
        }

        public Color GetDrawColor()
        {
            return Tint * MathHelper.Clamp(Opacity, 0f, 1f);
        }
    }

    /// <summary>
    /// Shared helpers for the GPU-backed Saria layer effect renderer.
    /// </summary>
    public static class SariaLayerEffectRenderer
    {
        public static Texture2D GetEffectTexture(SariaLayerEffectDefinition definition)
        {
            return definition?.GetTexture();
        }

        public static Rectangle GetEffectFrame(SariaLayerEffectDefinition definition, ulong animationTick)
        {
            Texture2D texture = definition?.GetTexture();
            return definition?.GetFrame(texture, animationTick) ?? Rectangle.Empty;
        }

        public static bool HasActiveLinkedProjectile(int projectileType, int ownerWhoAmI, int parentIdentity)
        {
            if (projectileType <= 0 || ownerWhoAmI < 0 || parentIdentity < 0)
                return false;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active
                    || projectile.type != projectileType
                    || projectile.owner != ownerWhoAmI
                    || (int)projectile.ai[0] != ownerWhoAmI
                    || (int)projectile.ai[1] != parentIdentity)
                {
                    continue;
                }

                return projectile.timeLeft > 0;
            }

            return false;
        }

        public static Texture2D BuildSilhouetteMask(int width, int height, Func<Color[]> buildMaskPixels)
        {
            if (width <= 0 || height <= 0 || buildMaskPixels == null)
                return null;

            Color[] pixels = buildMaskPixels();
            if (!HasUsableMask(pixels, width, height))
                return null;

            Texture2D mask = new Texture2D(
                Main.graphics.GraphicsDevice,
                width,
                height,
                false,
                SurfaceFormat.Color);
            mask.SetData(pixels);
            return mask;
        }

        public static void DrawSilhouetteSprite(
            Texture2D texture,
            Rectangle sourceRectangle,
            Vector2 position,
            Vector2 origin,
            float rotation,
            Vector2 scale,
            SpriteEffects spriteEffects)
        {
            // Retained for callers that build other reusable masks. The CPU
            // builder no longer calls this method while composing StatLower.
            if (texture == null || sourceRectangle == Rectangle.Empty)
                return;

            Main.spriteBatch.Draw(
                texture,
                position,
                sourceRectangle,
                Color.White,
                rotation,
                origin,
                scale,
                spriteEffects,
                0f);
        }

        public static bool DrawGpuMasked(
            Effect effect,
            Texture2D effectTexture,
            Rectangle effectSource,
            Texture2D silhouetteMask,
            Vector2 position,
            Color color,
            float rotation,
            Vector2 origin,
            float scale,
            SpriteEffects spriteEffects,
            bool pointSample = true,
            float colorBoost = 1f)
        {
            if (effect == null
                || effectTexture == null
                || silhouetteMask == null
                || effectSource == Rectangle.Empty)
            {
                return false;
            }

            int width = effectSource.Width;
            int height = effectSource.Height;
            if (width <= 0 || height <= 0)
                return false;

            try
            {
                effect.Parameters["PatternFrameOffset"]?.SetValue(
                    effectSource.Y / (float)effectTexture.Height);
                effect.Parameters["PatternFrameScale"]?.SetValue(
                    effectSource.Height / (float)effectTexture.Height);
                Vector4 patternTint = color.ToVector4();
                float safeColorBoost = MathHelper.Max(0f, colorBoost);
                patternTint.X *= safeColorBoost;
                patternTint.Y *= safeColorBoost;
                patternTint.Z *= safeColorBoost;
                effect.Parameters["PatternTint"]?.SetValue(patternTint);

                GraphicsDevice graphicsDevice = Main.graphics.GraphicsDevice;
                Texture previousPattern = graphicsDevice.Textures[1];
                graphicsDevice.Textures[1] = effectTexture;
                bool spriteBatchEnded = false;
                try
                {
                    Main.spriteBatch.End();
                    spriteBatchEnded = true;
                    Main.spriteBatch.Begin(
                        SpriteSortMode.Immediate,
                        // SariaPowerDownPattern.fxb premultiplies its RGB by alpha,
                        // so AlphaBlend preserves the intended low-opacity color.
                        BlendState.AlphaBlend,
                        pointSample ? SamplerState.PointClamp : Main.DefaultSamplerState,
                        DepthStencilState.None,
                        Main.Rasterizer,
                        effect,
                        Main.GameViewMatrix.TransformationMatrix);
                    Main.spriteBatch.Draw(
                        silhouetteMask,
                        position,
                        silhouetteMask.Bounds,
                        Color.White,
                        rotation,
                        origin,
                        scale,
                        spriteEffects,
                        0f);
                    Main.spriteBatch.End();
                    spriteBatchEnded = false;
                    Main.spriteBatch.Begin(
                        SpriteSortMode.Deferred,
                        BlendState.AlphaBlend,
                        Main.DefaultSamplerState,
                        DepthStencilState.None,
                        Main.Rasterizer,
                        null,
                        Main.GameViewMatrix.TransformationMatrix);
                }
                catch
                {
                    if (spriteBatchEnded)
                    {
                        try
                        {
                            Main.spriteBatch.End();
                        }
                        catch
                        {
                        }
                    }

                    try
                    {
                        Main.spriteBatch.Begin(
                            SpriteSortMode.Deferred,
                            BlendState.AlphaBlend,
                            Main.DefaultSamplerState,
                            DepthStencilState.None,
                            Main.Rasterizer,
                            null,
                            Main.GameViewMatrix.TransformationMatrix);
                    }
                    catch
                    {
                    }

                    throw;
                }
                finally
                {
                    graphicsDevice.Textures[1] = previousPattern;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasUsableMask(Color[] pixels, int width, int height)
        {
            if (pixels == null || pixels.Length != width * height)
                return false;

            bool hasVisiblePixel = false;
            bool hasTransparentPixel = false;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A > 0)
                    hasVisiblePixel = true;
                else
                    hasTransparentPixel = true;

                if (hasVisiblePixel && hasTransparentPixel)
                    return true;
            }

            // A full opaque rectangle is never a valid Saria silhouette.
            return false;
        }

    }
}
