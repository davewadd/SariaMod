using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ReLogic.Graphics;
using SariaMod.SubWorlds;
using SariaMod.UI;
using Terraria;
using Terraria.GameContent;

namespace SariaMod.Performance
{
    public sealed partial class TrainingDimensionOverlay
    {
        private static DynamicSpriteFont labelFont;
        private static readonly Dictionary<(string Text, int Width, float Scale), (string Text, Rectangle Ink)> labelLayouts = new();

        private static (string Text, Rectangle Ink) SingleLineLayout(string text, int width, float scale)
        {
            var font = FontAssets.MouseText.Value;
            if (!ReferenceEquals(labelFont, font)) { labelLayouts.Clear(); labelFont = font; }
            var key = (text ?? string.Empty, width, scale);
            if (labelLayouts.TryGetValue(key, out var cached)) return cached;
            string label = key.Item1;
            if (font.MeasureString(label).X * scale > width)
            {
                int length = label.Length;
                while (length > 0 && font.MeasureString(label.Substring(0, length) + "...").X * scale > width) length--;
                label = length > 0 ? label.Substring(0, length).TrimEnd() + "..." : string.Empty;
            }
            var layout = (label, SariaSentryTitleLayout.MeasureVisibleBounds(font, label));
            if (labelLayouts.Count >= 512) labelLayouts.Clear();
            labelLayouts[key] = layout;
            return layout;
        }

        private static void DrawSingleLineText(string text, Rectangle bounds, Color color, float scale)
        {
            var layout = SingleLineLayout(text, bounds.Width - 2, scale);
            Vector2 origin = new(layout.Ink.X + layout.Ink.Width * 0.5f, layout.Ink.Y + layout.Ink.Height * 0.5f);
            Utils.DrawBorderString(Main.spriteBatch, layout.Text, bounds.Center.ToVector2() - origin * scale, color, scale);
            if (layout.Text != text && bounds.Contains(Mouse)) Main.hoverItemName = text;
        }

    }
}
