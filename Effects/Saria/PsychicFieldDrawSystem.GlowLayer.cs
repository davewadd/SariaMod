using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Diagnostics;
using Terraria;

namespace SariaMod.Items.Strange
{
    // Low-resolution glow layer (permanent since 2026-10-31; tested behind DEBUG first).
    // Behind each barrier the rear pass draws four very large, very blurry glows
    // (BuildSprites: Soft4, Soft7, Soft6, Soft3), one after another. Each covers
    // most of the screen, so the graphics card fills about four screens of
    // pixels per barrier just for them. Here they are drawn instead, at the start
    // of the frame (Main.OnPreDraw, like the pink tile cache in
    // Tiles/TileGlow/PsychicFieldTileVisuals.Cache.cs), into one 256x256 cell of
    // a small hidden image, and the rear pass draws that cell as one stretched
    // image at the exact place in the order where the four glows were drawn.
    // Both passes use premultiplied AlphaBlend, and blending four layers into a
    // clear image then onto the screen gives the same colours as blending them
    // onto the screen one by one. The glows are already blurred to many screen
    // pixels per texel, so the lower resolution does not show.
    // Same colours, opacity, overlap coverage, thinning, opening scale and
    // layout as the direct path. Barriers without a cell (more than 16 on screen,
    // closing barriers, the item preview) use the direct path.
    public sealed partial class PsychicFieldDrawSystem
    {
        private const int GlowCell = 256, GlowColumns = 4, GlowRows = 4, GlowCells = GlowColumns * GlowRows;
        private const int GlowBorder = 2; // clear texels around each cell, so filtering never reads a neighbour
        private const float GlowViewMargin = 400f; // the camera can still move before this frame's draw

        private static RenderTarget2D glowTarget;
        private static readonly ulong[] glowCellField = new ulong[GlowCells];
        private static readonly Vector2[] glowCellCenter = new Vector2[GlowCells]; // region centre, relative to the barrier centre
        private static readonly float[] glowCellSize = new float[GlowCells];       // region size in screen pixels (before zoom)
        private static readonly int[] glowCellOf = new int[Main.maxProjectiles];
        private static readonly uint[] glowCellStamp = new uint[Main.maxProjectiles];
        private static uint glowStamp;
        private static int activeGlowCell = -1;

        private static void LoadGlowLayer() => Main.OnPreDraw += RenderGlowLayer;

        private static void UnloadGlowLayer()
        {
            Main.OnPreDraw -= RenderGlowLayer;
            RenderTarget2D owned = glowTarget;
            glowTarget = null;
            if (owned != null) Main.QueueMainThreadAction(owned.Dispose);
        }

        private static bool GlowTargetUsable => glowTarget != null && !glowTarget.IsDisposed && !glowTarget.IsContentLost;

        private static void RenderGlowLayer(GameTime gameTime)
        {
            unchecked { glowStamp++; }
            if (Main.dedServ || Main.gameMenu || Main.GameViewMatrix == null) return;
            PsychicFieldSystem.CopyActiveFields(fields);
            if (fields.Count == 0) return;
            preview = false;
            SetView(Main.GameViewMatrix.TransformationMatrix);
            using var timing = PsychicReserveDiagnostics.MeasureFieldDraw();
            PsychicSpriteBatch.Prepare();
            BuildSprites(true, 1f);
            GraphicsDevice device = Main.instance.GraphicsDevice;
            RenderTargetBinding[] previous = null;
            BlendState blend = device.BlendState; DepthStencilState depth = device.DepthStencilState;
            RasterizerState rasterizer = device.RasterizerState; SamplerState sampler = device.SamplerStates[0];
            Texture texture = device.Textures[0];
            int cells = 0;
            try
            {
                foreach (Projectile p in fields)
                {
                    if (cells == GlowCells) break;
                    if (!p.active || p.ModProjectile is not PsychicFieldProjectile field
                        || !Visible(field.DrawingCenter, DrawPadding + GlowViewMargin)) continue;
                    // Same opacity, thinning and opening pose as DrawField.
                    PrepareNeighbors(field, false);
                    Vector2 center = field.DrawingCenter + new Vector2(0f, p.gfxOffY);
                    float opacity = 1f - p.alpha / 255f;
                    if (!ThinDenseField(field, center, ref opacity)) continue;
                    PsychicFieldLayout layout = PsychicFieldLayout.For(field.VisualLayout);
                    byte age = field.VisualAge;
                    opacity *= OpeningOpacity(age);
                    float scale = OpeningScale(age);
                    if (opacity <= .0001f) continue;

                    // The glows' reach around the barrier centre, in screen pixels before zoom.
                    Vector2 min = new(float.MaxValue), max = new(float.MinValue);
                    for (int i = 0; i < spriteCount; i++)
                    {
                        ref FieldSprite sprite = ref sprites[i];
                        Vector2 offset = layout.Transform(sprite.Position);
                        float reach = PsychicSpriteBatch.CroppedRadius(sprite.Texture) * sprite.Scale * Math.Max(1f, sprite.Aspect);
                        min = Vector2.Min(min, offset - new Vector2(reach));
                        max = Vector2.Max(max, offset + new Vector2(reach));
                    }
                    min *= scale; max *= scale;
                    float size = Math.Max(max.X - min.X, max.Y - min.Y);
                    if (!(size > 1f)) continue;

                    if (previous == null)
                    {
                        if (!GlowTargetUsable)
                        {
                            glowTarget?.Dispose();
                            glowTarget = new RenderTarget2D(device, GlowCell * GlowColumns, GlowCell * GlowRows, false,
                                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                        }
                        previous = device.GetRenderTargets();
                        device.Textures[0] = null;
                        device.SetRenderTarget(glowTarget);
                        device.Clear(Color.Transparent);
                        PsychicSpriteBatch.Begin(Vector2.Zero, 1f, 1f);
                        PsychicSpriteBatch.UseIndexedGeometry();
                        PsychicSpriteBatch.SetTransform(Matrix.Identity);
                        PsychicSpriteBatch.SetRasterizer(RasterizerState.CullNone);
                    }

                    int cell = cells++;
                    float pixels = (GlowCell - GlowBorder * 2) / size;
                    Vector2 regionCenter = (min + max) * .5f;
                    Vector2 cellCenter = new Vector2(cell % GlowColumns + .5f, cell / GlowColumns + .5f) * GlowCell;
                    using (new PsychicSpriteBatch.LocalSpace(cellCenter - regionCenter * pixels, scale * pixels, 1f))
                        for (int i = 0; i < spriteCount; i++)
                        {
                            ref FieldSprite sprite = ref sprites[i];
                            Vector2 offset = layout.Transform(sprite.Position);
                            PsychicSpriteBatch.Sprite(sprite.Texture, offset, sprite.Scale, sprite.Color,
                                sprite.Opacity * opacity * Coverage(center + offset, false), sprite.Rotation + layout.Rotation,
                                sprite.Aspect, crop: true);
                        }
                    glowCellField[cell] = field.FieldId;
                    glowCellCenter[cell] = regionCenter;
                    glowCellSize[cell] = size * GlowCell / (GlowCell - GlowBorder * 2);
                    glowCellOf[p.whoAmI] = cell;
                    glowCellStamp[p.whoAmI] = glowStamp;
                }
                if (previous != null) PsychicSpriteBatch.Flush();
            }
            finally
            {
                neighborCount = 0;
                if (previous != null) device.SetRenderTargets(previous);
                device.BlendState = blend; device.DepthStencilState = depth; device.RasterizerState = rasterizer;
                device.SamplerStates[0] = sampler; device.Textures[0] = texture;
            }
        }

        // DrawField: this barrier's glow cell for this frame, or -1.
        private static int GlowCellFor(PsychicFieldProjectile field)
        {
            if (preview || !GlowTargetUsable) return -1;
            int slot = field.Projectile.whoAmI;
            if (glowCellStamp[slot] != glowStamp) return -1;
            int cell = glowCellOf[slot];
            return glowCellField[cell] == field.FieldId ? cell : -1;
        }

        // In place of the four glow sprites. The sprite batch is flushed first so
        // everything drawn before this barrier's glows stays underneath them.
        private static void DrawGlowCell(int cell, Vector2 center, RasterizerState rasterizer)
        {
            PsychicSpriteBatch.Flush();
            float size = glowCellSize[cell];
            Vector2 topLeft = center - Main.screenPosition + glowCellCenter[cell] - new Vector2(size * .5f);
            var source = new Rectangle(cell % GlowColumns * GlowCell, cell / GlowColumns * GlowCell, GlowCell, GlowCell);
            SpriteBatch batch = Main.spriteBatch;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, rasterizer, null, transform);
            batch.Draw(glowTarget, topLeft, source, Color.White, 0f, Vector2.Zero, size / GlowCell, SpriteEffects.None, 0f);
            batch.End();
        }
    }
}
