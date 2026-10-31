using System;
using System.Collections;
using System.Reflection;
using Microsoft.Xna.Framework;
using ReLogic.Graphics;

namespace SariaMod.UI
{
    internal static class SariaSentryTitleLayout
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo CharactersField = typeof(DynamicSpriteFont).GetField("_spriteCharacters", Fields);
        private static readonly Type CharacterType = typeof(DynamicSpriteFont).GetNestedType("SpriteCharacterData", BindingFlags.NonPublic);
        private static readonly FieldInfo GlyphField = CharacterType?.GetField("Glyph", Fields);
        private static readonly FieldInfo PaddingField = CharacterType?.GetField("Padding", Fields);
        private static readonly FieldInfo KerningField = CharacterType?.GetField("Kerning", Fields);
        private static DynamicSpriteFont cachedFont;
        private static string cachedText;
        private static Rectangle cachedBounds;

        // The brown interior of the source artwork is offset by its right/bottom shadow.
        internal static Rectangle ContentBounds(Rectangle bounds) => new Rectangle(
            bounds.X + 8, bounds.Y + 7, Math.Max(0, bounds.Width - 18), Math.Max(0, bounds.Height - 15));

        internal static Rectangle MeasureVisibleBounds(DynamicSpriteFont font, string text)
        {
            if (ReferenceEquals(font, cachedFont) && text == cachedText) return cachedBounds;

            // ReLogic exposes line measurements publicly, but stores cropped glyph bounds privately.
            // Read these once per font/title, using the same pen advance as DynamicSpriteFont.InternalDraw.
            Vector2 measured = font.MeasureString(text);
            Rectangle bounds = new Rectangle(0, 0, (int)Math.Ceiling(measured.X), (int)Math.Ceiling(measured.Y));
            if (CharactersField?.GetValue(font) is IDictionary characters
                && GlyphField != null && PaddingField != null && KerningField != null)
            {
                float pen = 0f, left = float.MaxValue, right = float.MinValue;
                int top = int.MaxValue, bottom = int.MinValue;
                bool complete = true;
                for (int i = 0; i < text.Length; i++)
                {
                    object data = characters[text[i]];
                    if (data == null) { complete = false; break; }
                    Rectangle glyph = (Rectangle)GlyphField.GetValue(data);
                    Rectangle padding = (Rectangle)PaddingField.GetValue(data);
                    Vector3 kerning = (Vector3)KerningField.GetValue(data);
                    pen += i == 0 ? Math.Max(0f, kerning.X) : font.CharacterSpacing + kerning.X;
                    if (!char.IsWhiteSpace(text[i]) && glyph.Width > 0 && glyph.Height > 0)
                    {
                        left = Math.Min(left, pen + padding.X);
                        right = Math.Max(right, pen + padding.X + glyph.Width);
                        top = Math.Min(top, padding.Y);
                        bottom = Math.Max(bottom, padding.Y + glyph.Height);
                    }
                    pen += kerning.Y + kerning.Z;
                }
                if (complete && right > left && bottom > top)
                    bounds = new Rectangle((int)Math.Floor(left), top,
                        (int)Math.Ceiling(right) - (int)Math.Floor(left), bottom - top);
            }
            cachedFont = font;
            cachedText = text;
            cachedBounds = bounds;
            return bounds;
        }
    }
}
