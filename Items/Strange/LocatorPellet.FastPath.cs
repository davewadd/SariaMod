using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SariaMod.Items.Strange
{
    // Per-pellet state for the shared helpers in LocatorPelletFastPath.cs.
    public partial class LocatorPellet
    {
        // Target reuse for large volleys, see LocatorPelletFastPath.ChaseTarget.
        private int fastTarget = LocatorPelletFastPath.NeverSearched;

        // Aggressive mode: the head of DrawHexagonHeadWithSparks from the pre-drawn
        // pieces in LocatorPelletHeadAtlas. Same pieces, colors, alpha calls,
        // rotation, expanding size and lights, in the same order. Returns false
        // (line version used) until the atlas texture exists.
        private bool DrawAtlasHead()
        {
            Texture2D atlas = LocatorPelletHeadAtlas.Texture;
            if (atlas == null) return false;
            float t = Main.GlobalTimeWrappedHourly;
            Vector2 hexCenter = Projectile.Center;
            float polyRotation = t * 4.5f;
            float pieceScale = Projectile.scale / LocatorPelletHeadAtlas.ReferenceScale / LocatorPelletHeadAtlas.Resolution;
            Vector2 screen = hexCenter - Main.screenPosition + new Vector2(0f, Projectile.gfxOffY);
            bool visible = 8f * Projectile.scale > .001f;

            Color hexColor = Color.Lerp(Color.DeepPink, Color.HotPink, (float)Math.Sin(t * 2.2f) * 0.5f + 0.5f);
            Color filledColor = Color.MediumPurple * 0.7f;
            Color innerColor = Color.Lerp(hexColor, Color.White, 0.5f) * 0.9f;
            if (visible)
            {
                DrawHeadPiece(atlas, LocatorPelletHeadAtlas.Fill, screen,
                    LocatorTrailRenderer.ApplyAlpha(Projectile, filledColor * 0.5f), polyRotation, pieceScale);
                DrawHeadPiece(atlas, LocatorPelletHeadAtlas.Outer, screen,
                    LocatorTrailRenderer.ApplyAlpha(Projectile, hexColor), polyRotation, pieceScale);
                DrawHeadPiece(atlas, LocatorPelletHeadAtlas.Inner, screen,
                    LocatorTrailRenderer.ApplyAlpha(Projectile, innerColor), polyRotation, pieceScale);
            }
            if (!SkipDrawLights) LocatorPelletLights.Add(hexCenter, hexColor.ToVector3() * 0.65f);

            float animationTime = (PelletLifetime - Projectile.timeLeft) * 0.01f;
            float expandProgress = animationTime % 1.5f;
            float expandingAlpha = MathHelper.Clamp(1f - (expandProgress * 0.8f), 0f, 1f);
            Color expandingColor;
            if (expandProgress < 0.5f)
            {
                float colorT = expandProgress * 2f;
                Color startColor = Color.Lerp(Color.DeepPink, Color.HotPink, (float)Math.Sin(t * 2.2f) * 0.5f + 0.5f);
                expandingColor = Color.Lerp(startColor, Color.White, colorT);
            }
            else
            {
                float colorT = (expandProgress - 0.5f) * 2f;
                expandingColor = Color.Lerp(Color.White, Color.MediumPurple, colorT);
            }
            expandingColor *= expandingAlpha;
            Color innerExpanding = Color.Lerp(expandingColor, Color.White, 0.4f) * (expandingAlpha * 0.6f);
            if (visible)
            {
                int frame = LocatorPelletHeadAtlas.ExpandingFrame(expandProgress);
                DrawHeadPiece(atlas, LocatorPelletHeadAtlas.ExpandingOuter(frame), screen,
                    LocatorTrailRenderer.ApplyAlpha(Projectile, expandingColor), polyRotation, pieceScale);
                DrawHeadPiece(atlas, LocatorPelletHeadAtlas.ExpandingInner(frame), screen,
                    LocatorTrailRenderer.ApplyAlpha(Projectile, innerExpanding), polyRotation, pieceScale);
            }
            if (!SkipDrawLights) LocatorPelletLights.Add(hexCenter, expandingColor.ToVector3() * expandingAlpha * 0.4f);
            return true;
        }

        private static void DrawHeadPiece(Texture2D atlas, int frame, Vector2 position, Color color, float rotation, float scale)
        {
            Rectangle source = LocatorPelletHeadAtlas.Source(frame);
            if (LocatorTrailRenderer.TryQueueFlightHeadSprite(source, position, color, rotation, scale)) return;
            Main.spriteBatch.Draw(atlas, position, source, color, rotation, LocatorPelletHeadAtlas.Origin, scale,
                SpriteEffects.None, 0f);
        }
    }
}
