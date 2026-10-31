using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SariaMod
{
    // Cache placement and ordering, not rotated pixels. The native sprite batch
    // samples the original artwork after the body's and camera's transforms.
    internal sealed class NpcFrozenBodySprites
    {
        private readonly struct Piece
        {
            internal readonly Vector2 RelativePosition;
            internal readonly float Scale, Rotation;
            internal readonly bool Large;
            internal readonly SpriteEffects Effects;

            internal Piece(NpcIceBodyLayout.Attachment attachment, Vector2 sourceSize, int npcIndex)
            {
                RelativePosition = attachment.Position / sourceSize;
                Large = attachment.Large;
                BurningBodyFlameVisuals.GetIceGoreTransform(attachment.Scale,
                    npcIndex * 23 + attachment.Slot * 37, (npcIndex + attachment.Slot) % 2 == 0,
                    out float scale, out float rotation, out SpriteEffects effects);
                Scale = scale;
                Rotation = attachment.Coherent ? attachment.FrozenRotation : rotation;
                Effects = attachment.Coherent ? attachment.FrozenEffects : effects;
            }
        }

        private readonly Piece[] pieces;
        private readonly Vector2 originalBodySize;
        internal int Count => pieces.Length;

        private NpcFrozenBodySprites(Piece[] pieces, Vector2 originalBodySize)
        {
            this.pieces = pieces;
            this.originalBodySize = originalBodySize;
        }

        internal static NpcFrozenBodySprites Create(NpcIceBodyLayout.Attachment[] attachments,
            int sourceWidth, int sourceHeight, Vector2 bodyScale, int npcIndex)
        {
            if (attachments == null || attachments.Length == 0
                || attachments.Length > NpcFrozenBodyLayout.MaximumPieces
                || sourceWidth <= 0 || sourceHeight <= 0
                || !float.IsFinite(bodyScale.X) || !float.IsFinite(bodyScale.Y)
                || bodyScale.X == 0f || bodyScale.Y == 0f) return null;
            var ordered = new Piece[attachments.Length];
            var sourceSize = new Vector2(sourceWidth, sourceHeight);
            int next = 0;
            for (int layer = 0; layer < 2; layer++)
            for (int i = attachments.Length - 1; i >= 0; i--)
            {
                var attachment = attachments[i];
                // Small gap fillers and later Large fillers tuck behind the outline.
                int pieceLayer = attachment.Large ? 1 : 0;
                if (pieceLayer == layer) ordered[next++] = new Piece(attachment, sourceSize, npcIndex);
            }
            return new NpcFrozenBodySprites(ordered,
                sourceSize * new Vector2(Math.Abs(bodyScale.X), Math.Abs(bodyScale.Y)));
        }

        internal void Draw(SpriteBatch batch, NpcBodySpriteCapture.SpriteData body, Vector2 screenPosition,
            Texture2D large, Texture2D small, Color color)
        {
            if (large == null || small == null || large.IsDisposed || small.IsDisposed) return;
            float sizeMultiplier = Math.Min(Math.Abs(body.Width) / originalBodySize.X,
                Math.Abs(body.Height) / originalBodySize.Y);
            if (!float.IsFinite(sizeMultiplier) || sizeMultiplier <= 0f) return;
            var sourceSize = new Vector2(body.Source.Width, body.Source.Height);
            foreach (Piece piece in pieces)
            {
                Texture2D texture = piece.Large ? large : small;
                Vector2 position = body.WorldPoint(piece.RelativePosition * sourceSize) - screenPosition;
                body.TransformAttachment(piece.Rotation, piece.Effects, out float rotation, out SpriteEffects effects);
                batch.Draw(texture, position, null, color, rotation,
                    new Vector2(texture.Width * 0.5f, texture.Height * 0.5f),
                    piece.Scale * sizeMultiplier, effects, 0f);
            }
        }
    }
}
