using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace SariaMod.UI
{
    internal static class SariaSentryTooltip
    {
        private static SariaSentryUISystem.Entry hoveredEntry;
        private static string namePrefix;

        internal static void Clear()
        {
            hoveredEntry = null;
            namePrefix = null;
        }

        internal static void Show(SariaSentryUISystem.Entry entry, string prefix = "")
        {
            hoveredEntry = entry;
            namePrefix = prefix;
        }

        internal static void Draw(SpriteBatch spriteBatch)
        {
            var entry = hoveredEntry;
            string prefix = namePrefix;
            Clear();
            if (!SariaSentryUISystem.IsCurrent(entry)) return;
            int index = SariaSentryUISystem.Entries.IndexOf(entry);
            if (index < 0) return;

            string name = prefix + entry.Definition.DisplayName;
            string number = (index + 1).ToString();
            var font = FontAssets.MouseText.Value;
            Vector2 nameSize = font.MeasureString(name);
            Vector2 numberSize = font.MeasureString(number);
            const float numberScale = 0.8f;
            const int gap = 8;
            int squareSize = Math.Max(24, (int)Math.Ceiling(numberSize.X * numberScale) + 8);
            Vector2 size = new Vector2(nameSize.X + gap + squareSize, Math.Max(nameSize.Y, squareSize));

            Matrix inverse = Matrix.Invert(Main.UIScaleMatrix);
            Rectangle viewport = spriteBatch.GraphicsDevice.Viewport.Bounds;
            Vector2 screenTopLeft = Vector2.Transform(viewport.TopLeft(), inverse) + new Vector2(4f);
            Vector2 screenBottomRight = Vector2.Transform(viewport.BottomRight(), inverse) - new Vector2(4f);
            Vector2 position = Vector2.Transform(new Vector2(PlayerInput.MouseX, PlayerInput.MouseY), inverse)
                + new Vector2(16f);
            position.X = Math.Clamp(position.X, screenTopLeft.X, Math.Max(screenTopLeft.X, screenBottomRight.X - size.X));
            position.Y = Math.Clamp(position.Y, screenTopLeft.Y, Math.Max(screenTopLeft.Y, screenBottomRight.Y - size.Y));
            position = new Vector2((float)Math.Floor(position.X), (float)Math.Floor(position.Y));

            Color textColor = new Color(239, 230, 216);
            Utils.DrawBorderString(spriteBatch, name, position, textColor);
            Rectangle square = new Rectangle((int)Math.Ceiling(position.X + nameSize.X + gap),
                (int)position.Y, squareSize, squareSize);
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, square, new Color(190, 169, 142));
            Rectangle inside = square;
            inside.Inflate(-1, -1);
            spriteBatch.Draw(pixel, inside, new Color(94, 66, 69));
            // Align the visible numerals rather than the font's extra line spacing.
            Vector2 numberPosition = square.Center.ToVector2() + new Vector2(0f, 4f * numberScale);
            Utils.DrawBorderString(spriteBatch, number, numberPosition, textColor, numberScale, 0.5f, 0.5f);
        }
    }
}
