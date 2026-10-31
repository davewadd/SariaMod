using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.UI
{
    internal static class SariaSentryPreview
    {
        internal static bool TryDraw(SpriteBatch spriteBatch, Projectile projectile, Rectangle bounds,
            RasterizerState clipRasterizer)
        {
            float diameter;
            Vector2 drawCenter = projectile.Center - Main.screenPosition + new Vector2(0f, projectile.gfxOffY);
            switch (projectile.ModProjectile)
            {
                case WaterBall waterBall:
                    diameter = 100f * Math.Max(0.1f, waterBall.VisualScale);
                    break;
                case RovaCenter:
                    diameter = 80f;
                    // Draw the core in local coordinates so its glow's screen culling
                    // cannot remove parts when the actual summon is off screen.
                    drawCenter = new Vector2(64f, 64f);
                    break;
                case PsychicFieldProjectile:
                    diameter = PsychicFieldSystem.FieldRadius * 2f + 128f;
                    break;
                default:
                    return false;
            }

            float scale = Math.Max(1, Math.Min(bounds.Width, bounds.Height) - 2) / diameter;
            Matrix transform = Matrix.CreateTranslation(-drawCenter.X, -drawCenter.Y, 0f)
                * Matrix.CreateScale(scale, scale, 1f)
                * Matrix.CreateTranslation(bounds.Center.X, bounds.Center.Y, 0f)
                * Main.UIScaleMatrix;
            GraphicsDevice device = spriteBatch.GraphicsDevice;
            Rectangle previousClip = device.ScissorRectangle;
            Vector2 topLeft = Vector2.Transform(bounds.TopLeft(), Main.UIScaleMatrix);
            Vector2 bottomRight = Vector2.Transform(bounds.BottomRight(), Main.UIScaleMatrix);
            Rectangle clip = new Rectangle((int)Math.Floor(topLeft.X), (int)Math.Floor(topLeft.Y),
                (int)Math.Ceiling(bottomRight.X) - (int)Math.Floor(topLeft.X),
                (int)Math.Ceiling(bottomRight.Y) - (int)Math.Floor(topLeft.Y));
            clip = Rectangle.Intersect(Rectangle.Intersect(clip, previousClip), device.Viewport.Bounds);
            if (clip.Width <= 0 || clip.Height <= 0) return true;

            spriteBatch.End();
            device.ScissorRectangle = clip;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, clipRasterizer, null, transform);
            try
            {
                // Reuse the actual visual composition and current animation. This
                // does not run AI or move, spawn, or rescale the live controller.
                switch (projectile.ModProjectile)
                {
                    case WaterBall waterBall:
                        waterBall.DrawWorldBaseLayer(Color.White, spriteBatch);
                        waterBall.DrawWorldForegroundLayers(Color.White, spriteBatch);
                        break;
                    case RovaCenter:
                        RovaLavaCoreVisual.Draw(projectile, drawCenter);
                        break;
                    case PsychicFieldProjectile field:
                        // Keep the real rings visible at thumbnail size without
                        // including links that extend to other field instances.
                        field.DrawFieldBody(1f / scale);
                        break;
                }
                SariaSentryPreviewDiagnostics.RecordComposition(projectile);
            }
            finally
            {
                spriteBatch.End();
                device.ScissorRectangle = previousClip;
                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, clipRasterizer, null, Main.UIScaleMatrix);
            }
            return true;
        }
    }
}
